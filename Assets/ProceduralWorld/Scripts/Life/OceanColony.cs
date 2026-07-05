using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using ProceduralWorld;
using static ProceduralWorld.Life.TraitSchema;

namespace ProceduralWorld.Life
{
    // LOD life -- the DATA tier. Every creature is a plain record in a registry, advanced by a cheap
    // far-field tick: it moves toward its habitat's food (the photic depth for drifters, the home vent
    // for rifters) at a cached speed, eats / pays metabolism / breeds / dies, all as data. No
    // GameObjects, no physics here. Physics lives only in the near-field around the player (Phase 2),
    // where it overwrites the cached speed with the real thing. See 2026-06-21-lod-life-design.md.
    //
    // Two tribes, two niches, survival is the only score -- exactly as before, just off the rigidbodies.
    public class OceanColony : MonoBehaviour, IAvatarHost, IWarpHost, IInspectorHost, IColonyView
    {
        [Header("Population")]
        public int sites = 6, driftPerSite = 4, riftPerSite = 3, maxCount = 5000, seed = 20260621;

        [Header("Energy economy")]
        public float startEnergy = 6f, reproEnergy = 13f;
        public float carryingCap = 3000f;   // density-dependent reproduction brake: reproduction chance falls to 0 as pop -> carryingCap, so births can't run to maxCount no matter how weak/escaped predation is (route-independent fix for the population explosion). maxCount stays the hard safety ceiling.
        public float metabolicRate = 0.25f, mutationRate = 0.12f, energyCap = 16f, disperseBase = 0.12f, disperseCostPerM = 0.002f;
        // Task 13 (byte-neutral at these defaults): Kleiber sub-linear basal MASS exponent with a magnitude-preserving pivot.
        public float kleiberExp = 1f;         // basal MASS exponent (Kleiber 1932: metabolic rate ∝ M^0.75; fish 0.7-0.9). 1 -> linear (byte-identical); set ~0.75-0.9 to activate sub-linear allometry (giants pay less per kg -> size refuge).
        // FIX M1 (2026-07-05): kleiberRefMass is the magnitude-PRESERVING pivot and MUST equal the population's
        // characteristic body mass so the N=300 anchor (0.30 W/kg) is preserved WHERE it was calibrated. BasalMass =
        // refMass*(mass/refMass)^exp preserves magnitude only AT mass==refMass; the old refMass=1 (arbitrary) rescaled a
        // typical creature's basal by mass^(exp-1) the moment exp<1 was set (census mean c.mass ≈ 4 at seed 20260621),
        // drifting the whole budget off the anchor. Default now the characteristic mass. Byte-neutral: at exp=1,
        // refMass*(mass/refMass)==mass, and refMass=4 is a power of 2 so the /4,*4 scalings are bit-exact.
        public float kleiberRefMass = 4f;
        // larvalScatter: fraction of offspring that broadcast-scatter to a RANDOM vent column at a RANDOM depth (sampling
        // ANY niche) instead of their trophy zone. Makes the spatially-isolated vent niche reachable for live-crossing
        // (most scattered larvae die in the wrong zone; a seed-carrier that lands where a new food is abundant survives
        // and its line assimilates onto it). 0 = byte-identical (off). Live regime ~0.02-0.06.
        public float larvalScatter = 0f;

        [Header("Drifters (plankton grazers)")]
        public float photicTarget = 3f;             // metres below the surface the drifters graze
        public float grazeRate = 15f, planktonGrowth = 3.0f;   // NOTE: authoritative values live in LifeEconomyConfig (applied in Awake, overriding the scene). grazeRate = CALORIC DENSITY (energy per unit plankton biomass); planktonGrowth = logistic regrowth (0.3 only ever worked under the old 150:1 mint).
        public float assimGraze = 0.35f;   // assimilation efficiency (<1): energy credited = assimGraze * grazeRate * biomass INGESTED (Holling functional response below); the rest egests as snow via the fecal pump. assim<1 keeps feeding conserved (gain <= the biomass's caloric content).
        public float grazeMaxIngest = 0.25f, grazeHalfSat = 0.1f, grazeDeplete = 0.3f;   // FUNCTIONAL RESPONSE / CONCENTRATION MODEL (2026-07-03). `dens` is a CONCENTRATION (biomass per unit volume of a ~375m cell), not countable plankton. grazeMaxIngest = gut throughput (max intake per feeding-capacity per time); grazeHalfSat = half-saturation concentration (Holling type II). A grazer filters the concentration it swims through (INTAKE, intensive/per-individual -- no 1/N pshare needed), but clears only a small VOLUME of the cell -> grazeDeplete = filtered-volume/cell-volume = the small FRACTION of the concentration one grazer removes. One grazer can't strip the cell; N grazers collectively draw it down (density regulation EMERGES from crowding); and depletion ∝ intake ∝ dens, so it vanishes as the cell empties -> the cell is never stripped to zero.
        public float grazeStockCouple = 0f;   // Task 2 (byte-neutral behind this blend): 0 = today's grazeDeplete fraction (byte-identical). 1 = remove the full ingested biomass so energy banked == biomass removed (couples the soft first-law mint out).
        public float deepGraze = 0.6f;   // weight a F_Detritus microbe-grazer adds to plankton microbivory (eats co-located deep microbes via the photo branch); inert today because deep plankton biomass ~0 until the deep producers are switched on
        public float planktonRefuge = 0.1f;   // a low-density refuge grazers can't reach -> a patch never strips to zero -> no drifter boom-bust, so the surface supports a large STABLE guild
        // SP1 Wave 2: passive filter-intake. A body filters ambient plankton by its propArea (filter surface),
        // INDEPENDENT of mouth gape and travel -> a low-mouth / low-thrust filter-feeder can still eat without
        // swimming (spec §4 coupling 1). Default 0 => inert (the FarTick block is guarded off) -> byte-identical.
        // Ramp live in SP2 once shape-emergent sessility makes it load-bearing.
        public float filterGain = 0f;
        public int plantBands = 3;   // depth bands per plankton column (surface / mid / deep) -- the plant kingdom's vertical structure
        public float snowFromDeath = 0.05f;   // fraction of a corpse's mass that sinks as marine snow -- kept LOW so the corpse->snow->detritivore loop is strongly lossy (no sun-independent runaway); the real pump is plankton fallout
        public float corpseSnowDepthGain = 0f;   // Task 4b (byte-neutral at 0 -> ungated, today's SinkCorpse behavior exactly). Ramped toward 1, corpse-sink snow is depth-gated to the photic zone (CorpseSnowDepthWeight) so deep corpses stop leaking a bottom source into the surface-column snow field; faithful target 1.
        public float fecalToSnow = 0.12f;   // BIOLOGICAL PUMP: fraction of a grazer's ASSIMILATED intake egested as fecal detritus -> marine snow at its own column (sinks to the deep detritivores). Photo + chemo grazers only -- detritivores excluded (no same-trophic self-loop). Strictly lossy: a sub-1 fraction of already-eaten matter, added AFTER energy is banked so it is NEVER debited from the grazer -> D/R economics unchanged. Auto-scales with TOTAL consumption, so a healthy drifter colony genuinely feeds the snow guild.
        public float egestCouple = 0f;   // Task 15 (byte-neutral behind this blend): 0 = today's lossy fecal pump (0.12 of ASSIMILATED ENERGY, byte-identical). 1 = faithful egestion (1-AE) of the INGESTED/REMOVED BIOMASS routed to snow (fixes the wrong-quantity + energy-vs-biomass unit bug). Mirrored in LifeEconomyConfig.Apply alongside fecalToSnow.
        public float snowGrazeRate = 3.0f;   // detritivory CALORIC DENSITY: energy per unit marine-snow biomass (kept below plankton's -> detritus is a scarcity subsidy, not richer than sunlight)
        public float assimSnow = 0.3f;   // detritivore assimilation efficiency (<1): energy credited = assimSnow * snowGrazeRate * snow biomass INGESTED (Holling functional response below)
        public float snowMaxIngest = 1.0f, snowHalfSat = 0.1f, snowDeplete = 0.3f;   // CONCENTRATION MODEL (2026-07-03), mirroring plankton: detritivores filter the marine-snow CONCENTRATION (Holling intake, gut-limited, dark-gated) but clear only a small VOLUME -> snowDeplete = the small fraction of the concentration one grazer removes. One grazer can't strip a cell; N grazers collectively draw it down; depletion vanishes as snow -> 0 (never stripped to zero).
        public float snowStart = 0.5f;   // background standing marine snow at t=0 (a real ocean already holds accumulated detritus) so the detritivore guild can bootstrap instead of starving before any fallout has fallen. Kept modest so it doesn't seed a bloom.
        public float snowCap = 1.5f;   // max standing marine snow per column. LOW so detritus stays a SCARCE deep subsidy (a lean, food-limited detritivore guild) rather than an abundant food that lets detritivores out-mass the surface. The surface fallout saturates the field toward this cap; lower = scarcer = fewer detritivores. (Was hardcoded 4 in MarineSnowField.)
        public float detritusDepth = 130f;                      // the layer detritivores sink to (below the photic zone)
        public int detrPerSite = 2;                             // detritivore founders per site
        public float mouthRef = 0.4f, mouthCapMax = 3f;   // mouth gape that yields ~1x feeding; saturation ceiling
        public float carnivoryMut = 0.03f, predGain = 3f, predLethality = 0.5f, predHalf = 1.5f;   // predation: meat->energy, hunting->mortality. predHalf = half-saturation of the predation-MORTALITY term (type-II response): bounds runaway local predator pressure so over-predation can't crash prey then predator (boom-bust guardrail; behavior-neutral while carnivory~0)
        [Range(0f, 1f)] public float predConserve = 0f;   // 0 = TODAY: HUNT mints FREE crowd-proportional energy from preyMass (byte-identical). 1 = CONSERVED: this FRACTION of each hunter's bite is drawn from a FINITE per-cell prey-ENERGY pool (c.energy is the conserved currency; mass is immutable post-birth) and debited back to real prey one tick later, energy-weighted. Ramp 0->1 live to confirm the single ball DISPERSES and the colony does NOT collapse.
        public float predKillBoost = 0f;   // OPTIONAL lever (OFF by default -> byte-neutral). Amplifies the predation-DEATH roll so crowds become LETHAL, not just drained: risk *= (1 + predConserve*predKillBoost). Raise only AFTER predConserve is ramped, to restore visible cause-1 predation deaths or add lethal-crowd dispersal. 0 -> x1 -> identical kill rate.
        [Header("SP3 — persistent-pursuit predation (default 0 = byte-identical; smallWorld only)")]
        public float EncounterGain = 0f;   // 0 = legacy mean-field predation (bite + predPressure roll). >0 = contact-based pursuit/capture (Task 4).
        public float senseRadius   = 35f;  // MAX prey-detection / predator-alarm radius (XZ), reached only by a keen sensor; light-gated (live-tuned)
        public float senseRadiusPerModality = 0f;   // Task 17: 0 = detection reach uses the aggregate Perception=max(vision,smell) (byte-identical). >0 blends a per-modality reach (each modality scaled by its own reach multiplier).
        public float senseSightMul = 1f, senseSmellMul = 1f;   // Task 17 per-modality reach multipliers. Defaults 1 -> per-modality reduces EXACTLY to max(vision,smell).
        public float senseLateralMul = 0f, senseElectroMul = 0f;   // Task 17: lateral line / electroreception are SHORT-range: excluded from reach by default (0). Clamp01 (in SenseRadiusOf) keeps reach <= senseRadius == the hash cell for any multiplier.
        public float senseRangeFloor = 0.25f; // FAITHFUL detection coupling: effective range = senseRadius*(floor + (1-floor)*clamp01(Perception)). A near-blind creature detects at only floor*senseRadius; senses now EXTEND range (not just flip a binary gate) -> the sensory gene finally PAYS, on both sides (predator finds prey, prey flees sooner) -> the sensory + speed arms race can ignite. Capped at senseRadius so query radius <= hash cell (no candidate-set blowup).
        public float senseBilinear = 0f;   // Task 14: 0 = cell-quantized prey/snow sensing (byte-identical). >0 blends a smooth bilinear forage read so a sub-cell probe climbs a real gradient. Graze/deplete stays cell-quantized.
        public float gripRate      = 1f;   // grip gained per second while in strike range (live-tuned)
        public float releaseRate   = 2.5f; // grip decayed per second out of strike range (>> gripRate so a prey that breaks contact ESCAPES fast: net grip only rises while in-range >71% of the time)
        public float gripThreshold = 2.5f; // grip needed to convert (~ seconds of HELD contact): capture now demands sustained pursuit -> SPEED decides (live-tuned)
        public float seizeCarnBlend = 0f;  // 0 = flat seize (byte-identical). 1 = grip rate scaled by SeizeScale(carnivory) so only committed carnivores subdue prey.
        // Task 10 (byte-neutral behind gapeLimitGain): 0 = no prey rejected on size (gate skipped). >0 = a predator can
        // only acquire/hold prey whose body radius fits its gape (mouth*BodyRadius(pred)); an over-gape LOCK is dropped.
        public float gapeLimitGain = 0f;
        public float transferFrac  = 0.6f; // fraction of victim energy delivered to the predator on capture (economy knob, NOT the N anchor)
        // Task 9 (byte-neutral behind bodyEnergyBlend): 0 = take == transferFrac*prey.energy (today's reserve-based yield);
        // 1 = take == transferFrac*bodyEnergyPerMass*prey.mBodyEval (yield tracks prey BODY size, not its momentary reserve).
        public float bodyEnergyBlend = 0f;
        // bodyEnergyPerMass: capture yield per unit prey body-mass. LAW: predation yield = AE * body tissue calories,
        // which scale with structural mass (Lindeman 1942 trophic transfer; wet tissue ~6 kJ/g, Schmidt-Nielsen 1997).
        // FIX P1 (2026-07-05): the physically-exact density is 6e6 J/kg * KgPerSimMass(250) / JoulesPerSimEnergy(300)
        // = 5e6 sim-energy/sim-mass, but the sim's reserve currency is ABSTRACT (energyCap=16 is an avowedly-abstract
        // reservoir constant per SimUnits, NOT N-anchored), so 5e6*preyMass (>>16) made EVERY capture saturate the cap
        // -> the size-refuge signal Task 9 exists to create was ERASED by the energyCap clamp. APPROX: until Task 8
        // anchors reserves in real joules ∝ M, express body-energy in the reserve currency: ~energyCap/transferFrac so a
        // ~unit-mass prey just saturates the reserve and smaller (typical) prey yield a SIZE-GRADED amount BELOW the cap
        // (the refuge survives). Restore 5_000_000f once Task 8 lands. Byte-neutral: only the bodyEnergyBlend>0 path reads it.
        internal const float bodyEnergyPerMass = 30f;   // ≈ energyCap(16)/transferFrac(0.6) = 26.7, rounded up
        public float strikeReach   = 0.8f; // extra strike range beyond summed body radii (m): must stay close -> closing SPEED matters (live-tuned)
        public float bodyRadiusGeomGain = 0f;  // Task 18d: 0 == BodyRadius is the unit-density-cube half-side (byte-identical). 1 -> a geometry radius from girth+length so slender bodies aren't sized as compact cubes for strike reach.
        public float[] nicheCapFrac = { 0.60f, 0.12f, 0.30f };   // PER-GUILD carrying-cap fractions of carryingCap, by trophy [0=photo/drifters, 1=chemo/rifters, 2=detritus/snow]. The density brake is per-GUILD so the dominant guild can't crowd the small guilds out of one shared cap (each is bounded by its own resource share).
        [Range(0f, 1f)] public float densityBrake = 1f;   // ARTIFICIAL density brake strength. 1 = full (reproduction -> 0 as a guild fills its carryingCap share); 0 = REMOVED -> reproduction is purely energy/food-gated and the colony self-limits at the NATURAL food carrying capacity (no artificial governor; maxCount stays only as a hard perf safety ceiling).
        public float carnUpkeep = 0.6f;   // hunting apparatus + activity: predation is metabolically expensive -> a trophic pyramid, not all-apex
        // Metabolism fidelity (Task 11; byte-neutral at these defaults):
        public float metBaseFloor = 0f;      // Max floor on metBase=1/(1+0.5*F_Met). 0 -> Max(0,x)=x (byte-identical); >0 stops high F_Met driving basal to 0.
        public float aerobicScopeMax = 0f;   // ceiling on the FINAL burn = aerobicScopeMax*metabolicRate*mass*cDt. 0 -> disabled (byte-identical); e.g. 5 caps sustained burn at ~5x SMR.
        public float sizeDefense = 2.5f;   // how strongly mass protects against predation -- size is a BIG help, not an absolute shield
        public float carnCostLinearBlend = 0f;   // Task 12 (byte-neutral): 0 -> carnivory^2 upkeep (today's super-linear quadratic); 1 -> linear carnivory upkeep so dabblers pay proportionally more.
        public float crushMargin = 0.15f, crushRate = 2f, crushHeal = 0.4f;   // pressure CRUSH: structural damage past tolerance+margin, heals in safe water
        public float electroKill = 0.6f, lateralEvade = 0.7f;   // electroreception -> hunting bonus (pinpoint kill); lateral line -> evade the strike
        public float huntBase = 0.3f;   // hunt-acuity FLOOR (was a hardcoded 0.8): keep LOW so Perception/senses dominate acuity -- a near-blind carnivore hunts poorly, so senses get SELECTED and the blanket predation pressure falls (prey get room to evolve evasion). The detect-vs-evade arms race lives in this number.
        public float senseEvade = 0.6f;   // prey use their LONG-RANGE senses (sight/smell = Perception) to detect a predator and slip away -- senses pay off for PREY, not just hunters. Two-sided: senses now selected for BOTH hunting AND evading -> the sensory arms race actually ignites (and prey that can't sense get eaten).
        public float forageSense = 0.8f;   // senses find FOOD too: a keen forager (high Perception) locates + exploits richer patches -> more intake. This is the BASE payoff that lifts senses off the floor for everyone who eats; once senses are worth having, hunting-by-sense + evading-by-sense become viable on top (breaks the bootstrap deadlock without seeding predators).
        public float baroWobble = 18f;   // pressure SENSE: poor baroreception -> you can't hold your depth (drift off-layer, toward the crush)
        public float neutralDensity = 4f, buoyancyForce = 2.5f, densityCrushScale = 0.06f;   // density: buoyancy (gas floats, solid sinks) + crush resistance
        public float lightDepth = 80f;   // sunlight fades to dark by this depth -> vision dies below it, the deep must use other senses
        public float visionLux = 0f;   // Task 16: 0 = linear light ramp (byte-identical). >0 blends a Beer-Lambert exp(-depth/lightDepth) attenuation into LightAt so deep vision fades faster and Perception tilts toward smell.
        public float ventGrazeRate = 60f, ventGrazeImpact = 0.1f, matCap = 2.5f, matGrowth = 0.7f;   // vent yield high enough that a vent feeds a small COLONY (the share-split keeps total depletion constant regardless of grazer count, so no boom-bust)
        public float ventFluxCouple = 0f;   // Task 3 (byte-neutral behind this blend): 0 = today's ventGrazeRate*B chemo energy (byte-identical). 1 = flux-bounded conserved: assim * caloric * (biomass removed).
        public float assimChemo = 0.3f;     // chemo grazer assimilation efficiency (NONE existed before; only used when ventFluxCouple>0).
        public float ventCaloric = 60f;     // caloric density of grazed mat biomass (only used when ventFluxCouple>0).
        public float ventFecalSnowGain = 1f;   // Task 4b (byte-neutral at 1 -> today's rifter fecal->snow pump retained exactly). Ramped toward 0, this bottom-source leak into the surface-column snow field is cut (the vent chemo shock stops cascading into the detritus web); faithful target 0.
        public float effBenefit = 0.7f, effUpkeep = 0.12f, effMut = 0.04f, assimRate = 0f;   // efficiency payoff per point, upkeep per point, mutation
        // assimRate: per-birth Baldwin pull of the child's trophy alleles toward the parent's realized diet (c.inSrc). 0 = byte-identical pure jitter. Live regime 0.05-0.15, hard ceiling 0.25.
        public float pressDepth = 180f, pressPenalty = 1.5f;                 // depth->pressure; metabolic tax for living below your tolerance
        public float driftSpeed = 1.5f;             // far-field kinematic speed (m/s) until physics refines it
        public float currentSpeed = 1.5f;           // how fast the surface wind current carries a drifting near-field body
        public float deepSpeed = 0.6f, deepBlend = 180f;   // deep thermohaline conveyor: slower than the surface, takes over below ~deepBlend metres

        [Header("Rifters (vents / flux-sharing)")]
        public float ventEnergy = 8f;               // energy/sec a vent emits (the finite chemical flux), split between mat (Src.Bacteria) and direct symbiosis (Src.Chemo)
        public float ventDirectShare = 0.4f;        // 0..1 fraction of vent flux routed to direct symbiosis (Src.Chemo) vs the bacterial mat (Src.Bacteria). 0.4 = mostly mat-grazing + a direct-symbiosis path; the finite flux is shared. Knob: raise for more symbiotic Chemo, lower toward 0 for mat-only.
        public float ventMatYield = 0.08f;          // mat biomass produced per unit of mat-share flux; calibrated so ventMat.AvgBiomass() ≈ 0.67 (the historical equilibrium) at ventDirectShare=0
        public float riftSpeed = 2.0f;

        [Header("Snow")]
        public float snowYield = 0.6f;              // EMA target scale: snowYield * planktonColumn = steady-state snow
        public float lagTau = 8f;                   // EMA time constant (seconds); snow tracks plankton with this lag
        [Range(0, 1)] public float snowLagBlend = 0f;  // 0 = today's loss-supply (DEFAULT, byte-identical); 1 = pure EMA-of-column

        [Header("Senescence")]
        public float matureAge = 30f;    // seconds before the rising-hazard death clock starts
        public float senesceRate = 0f;   // rising per-tick death hazard slope (0 = disabled, byte-identical to pre-change)

        [Header("Form")]
        public float swimGain = 0f;       // ramp from 0; 0 == today's abstract speed exactly (byte-identical)
        public float swimBias = 1f;       // swimProxy scale at swimGain=1 (bias so swimProxy≈1 at neutral form is neutral)
        public float speedFloor = 0.8f;   // anti-collapse floor (preserves commit 93a4144); RAMPS IN with swimGain
        public float speedCeil = 2.8f;    // speed ceiling; RAMPS IN with swimGain (no clamp at swimGain=0)
        public float agilK = 0.5f;        // compactness contribution to agility
        public float swimGainMax = 1f;    // ramp denominator; swimGain01 = clamp01(swimGain / swimGainMax)
        public float massAgilK = 0.15f;   // mass (inertia) penalty on agility: heavier bodies turn slower
        public float agilFineSignGain = 0f;  // Task 18b: 0 == agility uses StreamlineOf (byte-identical). 1 -> agility DECREASES with fineness (AgilityFromFineness): slender bodies carry more longitudinal inertia + smaller control surfaces -> turn slower. Split from swim-speed's fineness response (which wants +fineness).
        // Leg A FarTick form-fitness dials (Task 12). ALL default to 0 = identity (byte-identical to pre-Task-12 behavior).
        public float swimCostK = 0f;       // A2: niche-gated propulsion drag-tax multiplier (sessile guilds gated to ≈0)
        public float escapeAgility = 0f;   // A3: agile-escape factor; multiplies (1+sizeDefense*bulk) -- armored OR fast
        public float huntAgility = 0f;     // A4: hunt-acuity bonus for streamlined predators
        public float reachFromSpeed = 0f;  // A1: opt-in speed-to-probe-radius coupling (default 0 = step-length only)

        [Header("Energy anchor — physical locomotion cost (Phase 0; default 0 = byte-identical live dragTax)")]
        // LocoCostGain blends the proxy dragTax burn toward the PHYSICAL locomotion debit
        // ΔE_loco = COT_eval·mBodyEval·|Δpos| / N (SI Joules via SwimEval, /N to sim-energy; SimUnits.JoulesPerSimEnergy(metabolicRate)).
        // HARD BRANCH: 0f -> the EXACT current dragTax float ops run (a non-swimmer's ΔE_loco is Inf, and
        // Lerp(x,Inf,0)=NaN, so the new term is NEVER computed/Lerped on the gain-0 path). >0 -> Lerp toward it.
        // FROZEN N is never tuned -- all locomotion balance is routed through THIS gain ramp.
        public float LocoCostGain = 0f;
        // OBSERVATIONAL [LOCO] instrumentation: emit the population P_mech / COT / cruiseSpeed / loco-vs-basal
        // distributions so the design's "~2–3× basal" magnitude is MEASURED, not assumed. Off by default (and the
        // census block also fires it whenever LocoCostGain>0). Pure reads; perturbs no sim state.
        public bool logLoco = false;

        [Header("Plant genes (P1 — byte-neutral until ramped)")]
        [Tooltip("0 = SessileGate uses today's hard-coded niche constants (byte-identical). 1 = SessileGate lerps fully from genome.sessility.")]
        public float sessileFromGene = 0f;
        [Tooltip("Reserved for P7 (currently unwired). The live P1 develop-time tilt control is BodyGraph CreatureBuilder.TropismAngle (also 0 = identity).")]
        public float tropismGain = 0f;

        [Header("Form selection")]
        public float formSelectionStrength = 0f;   // Leg B: 0 = identity (byte-identical); ramp in Task 14
        public float sigma = 0.5f;                  // morpho-distance scale for Gaussian fit (exp(-misfit/sigma))
        public float nicheMeanBlend = 0.1f;         // weak blend of T_niche toward survivor mean (fix H1 -- small keeps exogenous anchor dominant)
        public float nicheRecoveryFloor = 30f;      // don't apply formFit while a niche has fewer creatures than this (fix H2)

        [Header("Form — naming (Leg C)")]
        public float binHysteresis = 0.10f;     // deadband on a quantile crossing, RELATIVE to the cut spacing (anti-flicker, modeled on LOD 1.15x at line 238)
        public int   binSampleCap  = 512;       // cap the per-recompute sample (cheap sort), like PlantCensus's cells/512
        public bool  logBins       = true;      // [BINS] occupancy diagnostic each census tick (Phase-5 verify; gate off later)
        public bool  logTrophy     = true;      // [TROPHY] realized-diet + trait-vs-diet gap + parent->child transition matrix (trophic-mobility watch)
        public static float binHysteresisStatic = 0.10f;   // static mirror so Narrative.PlanCode (pure static) can read it without an instance handle
        // Leg C sticky bins: absolute per-axis re-bin margins (child re-bins only if it crosses a cut by this amount)
        public float binMarginParts = 16f;      // Frame axis: min absolute distance past cut to re-bin
        public float binMarginBuild = 2.5f;     // Build axis
        public float binMarginGait  = 4.0f;     // Gait axis
        public static float binMarginPartsStatic = 16f;
        public static float binMarginBuildStatic = 2.5f;
        public static float binMarginGaitStatic  = 4.0f;
        // Leg C coarse bins: minimum absolute bin width per axis (prevents hair-trigger cuts on tight clusters)
        public float binMinWidthParts = 10f;    // Frame axis: if tertile span < this, widen to this
        public float binMinWidthBuild = 1.5f;   // Build axis
        public float binMinWidthGait  = 3.0f;   // Gait axis
        // Leg C cosine speciation: a species is a cosine cluster in genome space. A child stays in its parent's
        // species while cosine(child, species centroid) >= speciesThreshold, and BUDS a daughter (a fresh cluster
        // seeded at the diverging genome) when it falls past it. Mirror-flip-robust: a single-axis jump (e.g.
        // asymmetry 0.49→0.51) barely moves the 34-D cosine. The centroid is the species' MOVING mean -- the
        // living members' fingerprint, recomputed each census in Taxonomy.EndCensus -- NOT a frozen founding
        // archetype: "different" is measured against what the species IS NOW, so uniform drift of the whole cloud
        // does not split it; a member pulling away from its CURRENT kin does (see the MOVING CENTROID note below).
        // OPEN-ENDED: clusters grow without bound; gradualness is governed ONLY by speciesThreshold + mutation.
        public float speciesThreshold = 0.90f;  // cosine cutoff on the genome fingerprint; HIGHER = stricter = more species. 0.90 = coarse/visible (starts at 3 guilds, slow budding); ~0.95 = fine (~75). Retune with speciesGeneWeight (signature is the 34-D whole-genome fingerprint, not the old 7-D morphology).
        public float genusThreshold  = 0.80f;  // coarser cosine cutoff: a species founds a new genus only when its centroid falls < genusThreshold from its genus centroid (genus budding, one rank above species).
        // Higher Linnaean-rank thresholds (coarsening upward), passed live into the taxonomy each census window.
        // A rank-(L-1) clade founds a new rank-L clade when its centroid drifts past thr[L] from its rank-L parent.
        // For the current animal-only colony these top ranks mostly sit at 1 until divergence deepens. TUNE-tab knobs.
        public float familyThreshold = 0.70f;
        public float orderThreshold  = 0.60f;
        public float classThreshold  = 0.50f;
        public float phylumThreshold = 0.40f;
        public float kingdomThreshold = 0.30f;
        // A species is a cluster in GENOME space. The fingerprint is the WHOLE genotype: the body-plan genes
        // (PartGene tree aggregates + swimFreq/swimWave/sessility/tropism scalars) at weight 1, plus the eff[]
        // trait genes (which CONTAIN the photo/chemo/detritus trophy genes -> trophy/omnivory/drift handled) and
        // carnivory at speciesGeneWeight so diet separates guilds (vent≠photo) instead of being diluted by the
        // body-plan genes. Cached per creature (genotype is fixed for life); each newborn is compared to its
        // species' MOVING CENTROID (mean fingerprint of living members) and buds only on real genetic divergence.
        public float speciesGeneWeight = 2.5f;   // weight on the trait/diet genes (eff[]+carnivory) in the fingerprint so trophy separates guilds; lower = diet matters less vs body genes
        const int GenoVecLen = 18 + F_Count + 1;   // 14 body-tree genes + 4 body scalar genes + 15 eff genes + carnivory = 34
        public int speciesMinPop = 8;   // establishment gate (knob): a cluster counts as a SPECIES only once it holds this many living members; smaller clusters are incipient buds that don't inflate the headline species count
        // The emergent Linnaean rank ladder (species..kingdom), OBSERVATIONAL ONLY — it names + counts the
        // population and drives NO selection/energy/movement/reproduction. Replaces the old parallel slot-indexed
        // Lists (clusterArch/clusterName/clusterGenus/clusterEstablished/clusterSerial + genusArch/genusName) and
        // their mint/nearest helpers. e.plan = the SPECIES clade id returned by _taxonomy.Place(...).
        readonly Taxonomy _taxonomy = new Taxonomy(7, "Animalia");   // 7 ranks: species·genus·family·order·class·phylum·kingdom
        // The eval -> data-tier re-tether: one memoized SwimEval per species (keyed by Clade.Serial), refreshed
        // at the census cadence. INERT in Phase 0 -- driven below but READ by nothing that affects sim state, and
        // SwimEval.Evaluate draws no RNG, so the seeded stream + the [LIFE]/[CAP] census stay byte-identical.
        readonly SpeciesSwimCache _swimCache = new SpeciesSwimCache();
        /// <summary>Live (non-null) genus count; updated in the 8s census window. OBSERVATIONAL.</summary>
        public int SpeciesGenera { get; private set; }
        // P0 plant scaffold: the species-mean-field registry (tens of records, not per-cell). Wired into
        // nothing yet -- memory-only until P2 evolution / P3 grazer adapter / P4 speciation read it.
        readonly List<PlantSpeciesState> plantSpecies = new List<PlantSpeciesState>();
        // Leg C churn tracking (gated by logBins): births per 8s window where child inherited parent's plan
        int _churnInherited, _churnTotal;
        // [LOCO] REALIZED-cost accumulator (gated by logLoco||LocoCostGain>0; OBSERVATIONAL, byte-neutral). Sums the
        // per-creature realized water-relative loco/basal ratio (un-scaled = gain-1) over the census window and counts
        // the contributing creature-ticks, so the [LOCO] log can report the cost the population ACTUALLY pays next to
        // the cruise-speed potential. Written ONLY in the gated PASS-2 loco block; reset each census window. Private ->
        // not Unity-serialized, not in any census/checksum -> byte-identical at the golden default (logLoco=false,gain=0).
        float _locoRealRatioSum;
        int   _locoRealCount;

        // the live tertile cut-points of the three bauplan axes (recomputed on the slow census timer)
        public struct BinQuantiles {
            public float partsLo, partsHi;     // Frame axis: PartCount tertiles
            public float buildLo, buildHi;     // Build axis: bulk/(area+eps) tertiles
            public float gaitLo,  gaitHi;      // Gait axis: swimProxy tertiles
            public bool  valid;                // false until first populated -> PlanCode returns a neutral mid code
            public float marginParts, marginBuild, marginGait;   // absolute re-bin margins (threaded from OceanColony dials)
        }
        BinQuantiles binQ;                      // current cuts; threaded into PlanCode
        readonly List<float> _qParts = new(), _qBuild = new(), _qGait = new();   // scratch, reused (no per-tick alloc)

        const float BuildEps = 1e-3f;

        // Leg B state: running accumulators reset each Log() tick; refreshed means + niche optima
        float meanRawFit = 1f;          // population mean of raw_i (Gaussian fitness); initialized 1 so formFit=1 before first refresh
        int[] nichePop;                 // count per trophy guild (size 3: photo/chemo/detritus)
        // trophTrans matrix relocated to ColonyAnalytics (SP2.6); fed via _analytics.RecordTrophTransition in Reproduce.

        // --- VIRUS snapshot (read by AnalyticsScreen MOBILITY tab; pure copy, byte-neutral to sim) ---
        public struct VirusStats
        {
            public float avgLoad;        // mean avLoad over cells with hostMass>0
            public float lysisPerSec;    // lysis deaths per second this window
            public float virulenceA;     // master dial copy (for display context)
        }
        /// <summary>Latest [VIRUS] window snapshot; updated each census pass. Read by AnalyticsScreen MOBILITY tab.</summary>
        public VirusStats Virus;

        // --- SPECIATION snapshot (read by AnalyticsScreen SPECIATION tab; pure copy, byte-neutral to sim) ---
        // Updated each logBins pass (~8s).  Zero-cost: just exposes already-computed locals from Log().
        /// <summary>Established species count (clusters with >= speciesMinPop members) from last census pass.</summary>
        public int SpeciesLiveClusters { get; private set; }
        /// <summary>Incipient lineages (1..speciesMinPop-1 members) — buds not yet established. From last census pass.</summary>
        public int SpeciesIncipient { get; private set; }
        /// <summary>Occupied bauplan count (distinct pop[i].plan) from last [BINS] pass.</summary>
        public int SpeciesOccupiedPlans { get; private set; }
        /// <summary>Lineage fidelity %: offspring that stayed in the parent's species, from last [CHURN] pass. 0–100.</summary>
        public float SpeciesInheritPct { get; private set; }
        /// <summary>New daughter species budded this 8s window (offspring that diverged past threshold from their lineage's archetype).</summary>
        public int SpeciesBudsWindow { get; private set; }
        /// <summary>Species that went extinct (lineage emptied) this 8s window.</summary>
        public int SpeciesExtinctWindow { get; private set; }

        // --- MOBILITY snapshot (TrophyStats struct + Trophy field relocated to ColonyAnalytics, SP2.6;
        // exposed below via the Trophy/TrophyEpoch pass-throughs so AnalyticsScreen keeps reading the same data) ---
        // T_niche[troph*2 + carnBand, component]: morphospace optimum per (trophy, carn/herb) x 4-component FormVec
        // Exogenous anchors (fix H1): photic=broad/low-fineness, vent=compact/dense, detritus=slender/mid, hunter=streamlined
        float[,] T_niche;              // [6 niches, 4 components]: niche optima in FormVec space
        // PASS-2 accumulators for meanRawFit (reset in Log())
        double rawFitSum;
        int rawFitCount;

        // Every function a creature performs has an evolvable efficiency (an "investment"); improvement
        // costs upkeep, so nobody is good at everything and lineages specialize. New functions add an index.
        // F_*/F_Count defined in TraitSchema (using static above); bare names resolve there.
        // F_Sense doubles as VISION (light-gated). The dark modalities: F_Smell (chemo, dark-ok, long), F_Lateral
        // (mechano, short omni), F_Electro (very short, pinpoint). Perception() = the best your conditions allow.

        // OBSERVATION-ONLY (byte-neutral): the food-source set for realized-diet instrumentation. EXTENSIBLE --
        // adding a future niche (e.g. land) is +1 enum value + SrcCount bump + 1 accumulate line at its intake site;
        // the census mix readout + diet-guild classification iterate by SrcCount and auto-cover it. Hunt is tracked
        // for the diet mix but is NOT a trophy niche (the diet-guild argmax is over {Photo+DeepMicrobe, Chemo, Snow}).
        enum Src { Photo = 0, Chemo = 1, Snow = 2, DeepMicrobe = 3, Hunt = 4, Bacteria = 5 }
        const int SrcCount = 6;
        // Maps each realized-diet Src to the trophy trait it should assimilate toward. The single land-extension seam:
        // a new niche = +1 Src enum value, +1 SrcCount, +1 intake-accumulate line at its feeding site, +1 entry here.
        // DeepMicrobe -> F_Photo to MATCH the diet-guild census (photoDiet = inSrc[Photo]+inSrc[DeepMicrobe]);
        // Snow -> F_Detritus; Hunt -> -1 (carnivory is a separate axis, excluded from trophy assimilation).
        // Bacteria (index 5) -> F_Chemo: mat-grazing is still a vent/chemo food source, so it assimilates toward chemo.
        static readonly int[] SrcToTrophyTrait = { F_Photo, F_Chemo, F_Detritus, F_Photo, -1, F_Chemo };

        readonly List<Ent> pop = new List<Ent>();
        // audit #15: pools to cut per-birth GC. Dead Ent records and eff[] arrays are returned here on
        // death and reused on birth. ResetEnt() zeroes EVERY field before reuse; id=nextId++ always.
        readonly Stack<Ent> entPool = new Stack<Ent>();
        readonly Stack<float[]> effPool = new Stack<float[]>();
        int nextId;
        System.Random rng;
        OceanFood food; WorldSampler sampler; float seaY;
        float _worldSize;   // cached at Start for the side-view accessor (sampler.Settings.worldSize)
        Atmosphere atmo;
        OceanField field; volatile bool fieldReady;
        PlanktonField plankton;
        MarineSnowField marineSnow;
        float[] preyMass, predPressure;   // per-cell: meat available + local hunting intensity (predation reuses the plankton grid)
        // CONSERVED PREDATION (predConserve>0): preyEnergy0 = start-of-tick cell prey-ENERGY snapshot (next tick's debit denominator); preyEnergyPool = a depleting COPY hunters eat from this tick (meat is finite); huntTake = energy actually pulled OUT of prey this tick. prev* are LAST tick's copies (ref-swapped each tick, O(1), zero per-frame GC) so the debit is applied one tick stale -> order-independent + conserving in aggregate.
        float[] preyEnergy0, prevPreyEnergy0, preyEnergyPool, huntTake, prevHuntTake;
        // Animal-virus field (Task 3 scaffold). virulenceA=0 is the master off-switch: nothing below runs.
        // Arrays sized [Cells] or [Cells*AV_H]; allocated in Start beside preyMass/predPressure.
        const int AV_H = 8;                     // L(c) identity dimension
        float[] avLoad;                          // [Cells] standing viral load per (x,z) cell
        float[] avHostMass;                      // [Cells] host mass accumulated this sweep (for density saturation)
        float[] avLysisAcc;                      // [Cells] realized-lysis burst fuel (cleared each sweep)
        float[] avKey;                           // [Cells*AV_H] coevolving virus key (starts all-zero)
        float[] avHostSum;                       // [Cells*AV_H] mass-weighted host-identity accumulator
        float[] _Lscratch;                       // [AV_H] reused L(c) buffer; no per-creature GC
        VentMat ventMat;                   // the chemosynthetic producer rifters graze, one mat per vent
        float[] sumProx;
        float logTimer;
        float[] _dietPull;   // reusable scratch for the assimilation aggregate (no per-birth GC)

        [Header("Animal-virus (Task 3 scaffold — virulenceA=0 is master off-switch, byte-neutral)")]
        // virulenceA=0: the gate short-circuits ALL virus machinery (accumulation + AdvanceAnimalVirus).
        // Nothing runs, no rng draw, no reads/writes — the sim is byte-identical to Task 2 at default.
        public float virulenceA    = 0f;     // master on/off; lysis scales with this (Task 4)
        public float vSeedRate     = 0.05f;  // tiny host-presence viral seed so avLoad bootstraps off zero (only active when virulenceA>0, inside AdvanceAnimalVirus)
        public float avHalf        = 2f;     // load half-saturation for lysis probability
        public float avDensHalf    = 8f;     // host-density half-saturation (sparse refuges)
        public float avBurst       = 0.5f;   // how much a lysis event feeds back into avLoad
        public float avDecay       = 0.12f;  // per-second decay of avLoad in the absence of hosts
        public float avLoadCap     = 50f;    // maximum avLoad per cell (avoidance of unbounded growth)
        public float trackRate     = 0.1f;   // how fast avKey lerps toward the dominant host genotype
        public float lysisP        = 2f;     // exponent on Cosine match (squashes cross-guild residual)
        public float trophyWeight  = 2f;     // L[0..2] trophy block multiplier (makes one-hot axes dominate)
        public float avDisperse    = 0.1f;   // fraction of avLoad that disperses to 4 neighbours per sweep

        [Header("Near-field (LOD)")]
        public float nearRadius = 110f;       // entities within this of the camera get a visible body
        public int maxAvatars = 150;          // safety cap on instantiated near-field bodies
        public int maxRender  = 40;           // SP1 W3: cap on near-camera RENDER rigs (smallWorld); far = undrawn -> the GPU win
        public bool useEbtBodies = false;     // SP0a: OFF -> SwimmerAvatar (PhysX render body). ON -> deterministic
                                              // SteerableEbtBody (EBT). Flip only for embodied runs (SP1+). Default
                                              // OFF keeps the golden byte-identical.
        public bool logEbt = false;           // [EBT] instrumentation: population cruise/turn-rate/|ω|-ratio, on the 8s log

        [Header("SP1 — small-world embodiment (default OFF: legacy golden stays byte-identical)")]
        public bool smallWorld = false;   // ON: apply the ~600 coupled tuple + embody everyone (see Start).
        // START-TIME LATCH -- read ONCE in Start(): it builds plankton at fieldRes and sets carryingCap/maxAvatars/
        // nearRadius/useEbtBodies. Live-toggling it mid-run does NOT re-apply the tuple (plankton is already built) and
        // strands creatures born under the old value (flip->true leaves them e.body-null + Move-forked-off = frozen;
        // flip->false leaves e.body un-stepped until death). To change it, set it while STOPPED and re-enter Play.
        // TEST env-forcing (null in production -> byte-neutral): a test sets this BEFORE loading the scene so Start()
        // latches exactly the env the test needs, independent of the serialized/disk smallWorld. Resolves the
        // oracle(needs true) vs golden(needs false) conflict where both load fresh from disk and can't share one value.
        internal static bool? ForcedSmallWorld;
        public int  fieldRes   = 256;     // plankton/snow grid resolution; smallWorld tuple sets 128. Was a hardcoded 256 literal.
        // SP1: independent TOGGLE — run the 0.5s analytics scan even when F3 is closed, so every F3 tab accumulates
        // from play start (not just after first open). Default OFF: the scan is O(N), so it stays gated at full scale.
        // Byte-neutral: ColonyAnalytics draws no RNG and mutates no Ent. Flip live via inspector / set_property.
        public bool alwaysScanAnalytics = false;
        ColonyAvatars _avatars;
        CreatureRender _render;   // SP1 W3: near-camera render overlay for the embodied (smallWorld) config
        Warper _warper;
        Transform viewer;

        [Header("Inspector")]
        public float pickRadius = 55f;          // hold Left Alt + point near a creature to inspect it
        ColonyInspector _inspector;
        ColonyAnalytics _analytics;

        void Awake()
        {
            // Feeding economy is CODE-AUTHORITATIVE (LifeEconomyConfig), applied here BEFORE Start() builds the plankton
            // field from planktonGrowth -- so a stale value serialized in SampleScene can't override it. The scene is
            // NOT the config store (it carries unrelated editor cruft + can't be committed cleanly). Runtime tuning
            // (set_property / the TUNE tab) still works: this sets the startup values, later writes override them.
            LifeEconomyConfig.Apply(this);
        }

        void Start()
        {
            // PERF: by default every Debug.Log captures a full managed stack trace (StackTraceUtility.ExtractStackTrace)
            // -> ~18KB GC + Console-render cost PER [LIFE]/[LOCO]/[PLANT]/[CAP] line, the dominant per-frame allocation
            // (440KB/frame) when instrumentation is on (profiler-confirmed). Drop stack traces for Log-level messages
            // (Warnings/Errors keep theirs) so the logs stay readable but cheap.
            Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
            rng = new System.Random(seed);
            navRng = new System.Random(99173);    // determinism: reset per run (static/persistent state otherwise carries across editor play sessions)
            ebtNavRng = new System.Random(99174); // determinism: reset the dedicated EBT-nav stream per run
            BodyGenome.ResetGeneRng();             // determinism: reset per run (static field persists under fast-enter-play-mode / disabled domain reload)
            if (!Mathf.Approximately(Time.fixedDeltaTime, 0.02f))
                Debug.LogWarning($"[EBT] Time.fixedDeltaTime={Time.fixedDeltaTime} != 0.02 -- the EBT substep accumulator (Dt=1/120) assumes 0.02; embodied determinism depends on it.");
            binHysteresisStatic    = binHysteresis;   // Leg C: mirror serialized dial into static so Narrative.PlanCode can read it
            binMarginPartsStatic   = binMarginParts;
            binMarginBuildStatic   = binMarginBuild;
            binMarginGaitStatic    = binMarginGait;
            food = FindFirstObjectByType<OceanFood>();
            var world = FindFirstObjectByType<InfiniteWorld>();
            if (world == null) { Debug.LogWarning("[LIFE] no InfiniteWorld; disabling"); enabled = false; return; }
            sampler = world.Sampler; seaY = world.seaLevelY;
            _worldSize = sampler.Settings.worldSize;
            Shader.SetGlobalFloat("_SeaLevelY", seaY);   // feeds CreatureLit's depth-fade water-depth term
            atmo = FindFirstObjectByType<Atmosphere>();
            if (ForcedSmallWorld.HasValue) smallWorld = ForcedSmallWorld.Value;   // TEST env-forcing (null in production -> no effect): override before the Start-latched tuple below
            if (smallWorld)
            {
                // SP1 coupled tuple (~600 pop). worldSize is a world-gen param (sampler.Settings) tuned separately;
                // this sets the colony-side knobs BEFORE field/factory construction below. Field res co-shrinks so
                // the plankton cell size stays ~physical at the smaller world. maxAvatars > carryingCap so EVERY
                // creature is embodied (the far Move fork short-circuits for all); nearRadius spans the small world.
                fieldRes     = 128;
                carryingCap  = 600f;
                maxAvatars   = 4000;
                nearRadius   = 1_000_000f;
                useEbtBodies = true;
            }
            System.Threading.Tasks.Task.Run(() => { var f = new OceanField(sampler, sampler.Settings); field = f; fieldReady = true; });
            plankton = new PlanktonField(sampler.Settings.worldSize, fieldRes, seed + 7, 1f,
                sampler.Settings.equatorZ, sampler.Settings.poleDistance, plantBands, seaY, sampler) { baseGrowth = planktonGrowth };
            marineSnow = new MarineSnowField(sampler.Settings.worldSize, fieldRes, snowStart);
            marineSnow.cap = snowCap;   // scarce standing snow -> detritus is a lean deep subsidy, not an abundant food
            preyMass = new float[plankton.Cells]; predPressure = new float[plankton.Cells];
            preyEnergy0    = new float[plankton.Cells]; prevPreyEnergy0 = new float[plankton.Cells];
            preyEnergyPool = new float[plankton.Cells];
            huntTake       = new float[plankton.Cells]; prevHuntTake    = new float[plankton.Cells];
            // Animal-virus scaffold (Task 3): allocate beside preyMass/predPressure.
            // avLoad/avKey start all-zero (default float[]); _Lscratch is the L(c) scratch buffer.
            int avCells = plankton.Cells;
            avLoad     = new float[avCells];
            avHostMass = new float[avCells];
            avLysisAcc = new float[avCells];
            avKey      = new float[avCells * AV_H];   // starts all-zero
            avHostSum  = new float[avCells * AV_H];
            _Lscratch  = new float[AV_H];
            // Leg B: allocate niche-optima state (Task 13)
            nichePop = new int[3];   // 3 trophy guilds: 0=photo, 1=chemo, 2=detritus
            T_niche  = new float[6, 4];   // 6 niches (troph 0-2 × carnBand 0-1), 4-component FormVec {fineness, bulk/area, propArea, asymmetry}
            // Exogenous anchors (fix H1): fixed morphospace targets per niche (do NOT move with the population).
            // FormVec = { fineness, bulk/area, propArea, asymmetry }
            // Photic herbivore (troph=0, carnBand=0): broad/flat, low fineness, low propArea (filter feeder)
            T_niche[0, 0] = 2.0f; T_niche[0, 1] = 0.3f; T_niche[0, 2] = 0.05f; T_niche[0, 3] = 0.1f;
            // Photic predator / pelagic hunter (troph=0, carnBand=1): streamlined, high fineness, high propArea, low asymmetry
            T_niche[1, 0] = 6.0f; T_niche[1, 1] = 0.5f; T_niche[1, 2] = 0.35f; T_niche[1, 3] = 0.05f;
            // Vent rifter herbivore (troph=1, carnBand=0): compact, dense, broad body, sessile (low propArea)
            T_niche[2, 0] = 2.5f; T_niche[2, 1] = 0.8f; T_niche[2, 2] = 0.05f; T_niche[2, 3] = 0.15f;
            // Vent rifter carnivore (troph=1, carnBand=1): slightly more streamlined, still dense
            T_niche[3, 0] = 3.5f; T_niche[3, 1] = 0.7f; T_niche[3, 2] = 0.15f; T_niche[3, 3] = 0.1f;
            // Detritus cruiser herbivore (troph=2, carnBand=0): slender, neutral, mid propArea
            T_niche[4, 0] = 4.5f; T_niche[4, 1] = 0.4f; T_niche[4, 2] = 0.15f; T_niche[4, 3] = 0.1f;
            // Detritus cruiser carnivore (troph=2, carnBand=1): more streamlined, higher propArea
            T_niche[5, 0] = 5.5f; T_niche[5, 1] = 0.45f; T_niche[5, 2] = 0.25f; T_niche[5, 3] = 0.05f;
            // --- P0 plant scaffold (byte-neutral): seed ONE mean-field species, wired into nothing ---
            {
                _ = PlantSpeciesNames.Names.Length;                 // force the static ctor -> boot assert runs
                var pg   = BodyGenome.Random(rng);                  // reuse the shared body-plan grammar
                var pm   = pg.Measure();                            // reuse Measure() -- area/bulk/length already cover plant form
                var pfv  = BodyVecM(pm, pg.PartCount());            // freeze the formVec (float[7]); real part count (I6: BodyVecM[0]=parts/8, NOT 1)
                var peff = new float[PlanktonField.P_Count];        // mean alleles, P_*-indexed; all 0 this phase
                plantSpecies.Add(new PlantSpeciesState(pg, peff, pfv) { name = "Phyton-seed" });
                Debug.Log($"[PLANTSCAFFOLD] species {plantSpecies.Count} | P_Count {PlanktonField.P_Count} | formVec.len {pfv.Length} | assert OK");
            }
            IAvatarFactory avatarFactory = useEbtBodies
                ? (IAvatarFactory)new EbtAvatarFactory(transform)
                : new SwimmerAvatarFactory(transform);
            _avatars = new ColonyAvatars(transform, this, avatarFactory);   // owns the near-field bodies + haze (builds the haze)
            _render  = new CreatureRender(transform);   // SP1 W3: near-camera render overlay (smallWorld); reads e.body, never writes
            _warper = new Warper(this);   // observer-mobility: teleport-to-target (finds the FPC itself)
            _inspector = new ColonyInspector(this);   // on-screen creature inspector (finds the FPC itself)
            _analytics = new ColonyAnalytics(this);   // observation unit (reads colony state via IColonyView)
            // Seeding deferred (OceanFood places vents in its own Start; component order isn't guaranteed).
        }

        bool seeded; float seedWait;

        void SeedColony()
        {
            // Determinism: anchor the day/season clock to its canonical start the instant the colony comes
            // alive, so the sun forcing the sim reads (atmo.timeOfDay/CurrentSeason -> plankton.SetSun) is
            // SEED-RELATIVE -- independent of the wall-clock-variable number of ticks the async currents/vents
            // build took before this gate fired. Without this, the photo tribe is born into a slightly
            // different sun phase each run (the chemo tribe, sun-independent, stays byte-identical).
            if (atmo != null) atmo.AnchorClock();
            int nv = (food != null) ? food.Vents.Count : 0;
            sumProx = new float[Mathf.Max(1, nv)];
            ventMat = new VentMat(Mathf.Max(1, nv), matCap, seed + 11) { growth = matGrowth };
            int s = Mathf.Clamp(nv > 0 ? nv : 1, 1, sites);
            // All founders descend from ONE canonical body plan (a shared common ancestor): each gets a
            // Clone so they're independent for mutation but identical at birth. Body diversity then EMERGES
            // via mutation + selection over generations instead of being seeded at frame 0. Tribes differ
            // only by trophy (StarterEff/VentFounderEff/DetrFounderEff), so the colony starts as ~3 species.
            var starter = BodyGenome.Random(rng);
            // Precompute the most productive surface patches so PLANKTON GRAZERS are founded in the bloom where their
            // food actually is. The old code seeded drifters directly above each vent, but vent columns are plankton
            // deserts (measured surface dens ~0.002) -> every founder starved in ~3s before it could disperse.
            // Seed each drifter into its OWN productive surface cell (top-N patches, one founder each) so local grazing
            // pressure stays ~1 grazer/cell -- concentrating them in a few blooms caused an overgrazing collapse (a
            // cluster strips its patch below the survival break-even faster than it regrows, then starves).
            int driftTotal = driftPerSite * s;
            Vector3[] blooms = RichestPlanktonSurfaces(Mathf.Max(8, driftTotal));
            int driftIdx = 0;
            for (int k = 0; k < s; k++)
            {
                Vector3 v = (nv > 0) ? food.Vents[k] : new Vector3(1739f, 0f, 8696f);
                float ventPress = Mathf.Clamp01((seaY - v.y) / pressDepth);       // adapt vent founders to the vent's ACTUAL depth
                float detrPress = Mathf.Clamp01(detritusDepth / pressDepth);      // and snow-eaters to the snow layer's depth
                for (int i = 0; i < driftPerSite; i++)
                    Add(starter.Clone(), blooms[(driftIdx++) % blooms.Length] + new Vector3(Rand(20f), Rand(6f), Rand(20f)), startEnergy, false, StarterEff(F_Photo));
                for (int i = 0; i < riftPerSite; i++)
                    Add(starter.Clone(), v + new Vector3(Rand(6f), 3f + Rand(2f), Rand(6f)), startEnergy, true, VentFounderEff(ventPress));
                Vector3 mid = new Vector3(v.x, seaY - detritusDepth, v.z);
                for (int i = 0; i < detrPerSite; i++)
                    Add(starter.Clone(), mid + new Vector3(Rand(18f), Rand(8f), Rand(18f)), startEnergy, false, DetrFounderEff(detrPress));
            }
            Debug.Log($"[LIFE] seeded {s} founder sites ({driftPerSite} drifters + {riftPerSite} rifters each) across {nv} vents; sea y={seaY:F0}");
        }

        float Rand(float a) => (float)(rng.NextDouble() - 0.5) * 2f * a;

        // pick a nearby vent (nearest of a few samples) so dispersal is a survivable local hop
        Vector3 NearbyVent(Vector3 from)
        {
            int n = food.Vents.Count, best = rng.Next(n); float bestD = float.MaxValue;
            for (int t = 0; t < 6; t++) { int idx = rng.Next(n); float d = (food.Vents[idx] - from).sqrMagnitude; if (d < bestD) { bestD = d; best = idx; } }
            return food.Vents[best];
        }

        // The most productive surface patches (top-n plankton cells), as surface positions -- so plankton grazers are
        // founded in the bloom where their food is, not above a vent (a plankton desert). Deterministic full scan, no
        // rng draws (does not perturb the shared RNG stream). Falls back to origin if the field is unbuilt.
        Vector3[] RichestPlanktonSurfaces(int n)
        {
            n = Mathf.Max(1, n);
            var bd = new float[n]; var bp = new Vector3[n];
            for (int j = 0; j < n; j++) { bd[j] = -1f; bp[j] = new Vector3(0f, seaY - photicTarget, 0f); }
            int cells = plankton != null ? plankton.Cells : 0;
            for (int ci = 0; ci < cells; ci++)
            {
                if (!plankton.IsOcean(ci)) continue;
                Vector2 c = plankton.CellCenter(ci);
                float d = plankton.DensityAt(c.x, c.y, 0);   // surface band density
                int minIdx = 0; for (int j = 1; j < n; j++) if (bd[j] < bd[minIdx]) minIdx = j;   // replace the current weakest patch if this cell beats it
                if (d > bd[minIdx]) { bd[minIdx] = d; bp[minIdx] = new Vector3(c.x, seaY - photicTarget, c.y); }
            }
            return bp;
        }

        // audit #15: founder eff[] also sourced from the pool (pool is empty at colony seed, so these
        // always allocate fresh on first use; on restart/mid-run they may reuse pooled arrays).
        float[] StarterEff(int trophy) { var e = effPool.Count > 0 ? effPool.Pop() : new float[F_Count]; System.Array.Clear(e, 0, e.Length); e[trophy] = 1f; return e; }   // founders born specialized in one energy base
        float[] VentFounderEff(float press) { var e = effPool.Count > 0 ? effPool.Pop() : new float[F_Count]; System.Array.Clear(e, 0, e.Length); e[F_Chemo] = 1f; e[F_Press] = press; return e; }   // born adapted to THIS vent's depth (pressure-both-ways punishes a mismatch)
        float[] DetrFounderEff(float press) { var e = effPool.Count > 0 ? effPool.Pop() : new float[F_Count]; System.Array.Clear(e, 0, e.Length); e[F_Detritus] = 1f; e[F_Press] = press; return e; }   // born adapted to the snow layer's depth

        // audit #15: reset EVERY Ent field to the values a fresh new Ent() + Add() initializer would produce.
        // Called on pooled reuse -- a stale field or reused id breaks determinism, so we enumerate ALL fields here.
        // intakeThisTick/burnThisTick are per-tick scratch overwritten at the top of PASS 2; no reset needed, but
        // we zero them anyway for safety (the plan notes they're fine dirty, but zeroing costs nothing here).
        void ResetEnt(Ent e, BodyGenome g, Vector3 at, float energy, bool vent, float[] eff, int gen, float carnivory, int id, Morpho m)
        {
            e.id          = id;
            e.pos         = at;
            e.posLoco     = at;   // realized-displacement reference seeded to spawn (first-tick dist ~0); written each tick in PASS-2, read only on LocoCostGain>0
            e.energy      = energy;
            e.genome      = g;
            // Cache SwimEval's reconstructed body mass ONCE at birth (BodyMass is a pure function of the life-fixed
            // genome, draws no RNG). Was reconstructed per-creature per-tick via MBodyEval(c) in the gated loco paths
            // (gain>0 burn + [LOCO] realized/census) -> ~20k full body rebuilds/s; now a single constant assignment.
            // Byte-neutral at the golden default (logLoco=false, LocoCostGain=0): the loco paths that read it never run.
            e.mBodyEval   = SwimEval.BodyMass(g);
            e.vent        = vent;
            e.ventIdx     = -1;
            e.prox        = 0f;
            e.mass        = m.mass;
            e.parts       = g.PartCount();
            e.eff         = eff;
            // Perf cache: eff[]-immutable invariants computed once here (the single live-creature path:
            // seeding, reproduction, and pooled reuse all flow through Add -> ResetEnt). eff never mutates
            // after this, so these stay valid for the creature's whole life. Values == InvestSum(eff)/TrophyOf(eff).
            e.invSum      = TraitSchema.InvestSum(eff);
            e.troph       = TraitSchema.TrophyOf(eff);
            e.gen         = gen;
            e.area        = m.area;
            e.carnivory   = carnivory;
            e.integrity   = 1f;
            e.density     = m.avgDensity;
            e.mouth       = m.intake;
            e.bulk        = m.bulk;
            e.bornTime    = Time.time;
            // Leg A form cache: copy Morpho shape descriptors (Task 11); consumed by FarTick form-fitness terms (Tasks 12+)
            e.fineness    = m.fineness;
            e.girth       = m.girth;
            e.length      = m.length;   // Task 18d: cache axial length for geometry BodyRadius (byte-neutral at bodyRadiusGeomGain=0; unread there)
            e.propArea    = m.propArea;
            e.asymmetry   = m.asymmetry;
            e.compactness = m.compactness;
            e.swimProxy   = m.swimProxy;
            // agility: compact + streamlined = agile; heavy = slow to turn (mass ~ inertia)
            // Task 18b: at agilFineSignGain=0 -> streamAgil == StreamlineOf(m) (byte-identical). Ramped to 1, agility
            // uses AgilityFromFineness (DECREASES with fineness) -- the correct sign for turning inertia, split from
            // swim-speed's fineness response which wants +fineness.
            float streamAgil = AgilityFinenessFactor(StreamlineOf(m), m.fineness, agilFineSignGain);
            e.agility     = (1f + agilK * m.compactness) * streamAgil / (1f + massAgilK * m.mass);
            // Ramped form-speed: at swimGain=0 → locoCoef=effBenefit, formSpeed=1, clamp disabled
            // → e.speed == (vent?riftSpeed:driftSpeed)*(1+effBenefit*eff[F_Loco]) == today exactly.
            float swimGain01 = Mathf.Clamp01(swimGain / Mathf.Max(1e-3f, swimGainMax));
            float locoCoef   = Mathf.Lerp(effBenefit, 0.5f * effBenefit, swimGain01);             // == effBenefit at swimGain=0 (F_Loco demotion ramps in)
            float locoEff    = 1f + locoCoef * (eff != null ? eff[F_Loco] : 0f);
            float formSpeed  = Mathf.Lerp(1f, swimBias + swimGain * e.swimProxy, swimGain01);     // == 1 at swimGain=0
            float rawSpeed   = (vent ? riftSpeed : driftSpeed) * locoEff * formSpeed;
            e.speed = Mathf.Lerp(rawSpeed, Mathf.Clamp(rawSpeed, speedFloor, speedCeil), swimGain01); // clamp RAMPS in; at swimGain=0 e.speed == rawSpeed UNCLAMPED
            e.intakeThisTick = 0f;
            e.burnThisTick   = 0f;
            if (e.inSrc == null || e.inSrc.Length < SrcCount) e.inSrc = new float[SrcCount]; else System.Array.Clear(e.inSrc, 0, e.inSrc.Length);   // length check, not just null (same domain-reload empty-array guard as _dietPull)   // OBSERVATION-ONLY: lazy-alloc + zero per-source intake (reused across pooling)
            e.births         = 0;   // G7: analytics counter reset on pooled reuse so reused Ent starts clean
            e.plan           = -1;   // Leg C: cleared on pooled reuse; Add() sets the real value after this call
            e.body           = null; // SP1 W3: cleared on pooled reuse; Add() creates the real Sim after this (smallWorld)
            e.workPrev       = 0f;   // SP2: fresh body starts LiveWork=0; increment baseline
            e.preyTargetId   = -1;   // SP3: no pursuit lock on reuse
            e.grip           = 0f;   // SP3: pursuit accumulator cleared on reuse
        }

        // SP1 W3: reconstruct a live per-creature EBT body from the genome (RNG-free -> birth stays deterministic).
        // Identical reconstruction to EbtAvatarFactory; wrapped in the SIM-ONLY SteerableEbtBody (no GameObject) so it
        // carries the tested fixed-step accumulator + drift + control. Render is a separate near-camera overlay (Task 3).
        internal SteerableEbtBody MakeBody(Ent e)
        {
            var segs = SwimEval.Reconstruct(e.genome, out int tail);
            SwimEval.CenterOfMass(segs, out float mBody);
            var sim = SwimEval.Sim.CreateLive(segs, tail, mBody, e.genome.swimFreq, Vector3.forward, e.pos);
            return new SteerableEbtBody(sim);
        }

        // SP1 W3: advance EVERY creature's own EBT body on the fixed step (physics-for-all, per-individual). Replaces
        // both the near-field avatar drive AND the far Move gradient. FoodHeadingFixed draws the DEDICATED ebtNavRng in
        // pop INDEX order (serial) -- same order/count as the ColonyAvatars.FixedTick it replaces -- so later
        // parallelization can hoist the draw and stay deterministic. Write-back + depth clamp match FixedTick exactly.
        Vector3[] _headings;   // SP1 W3b: reusable heading buffer for the serial pre-pass (no per-tick alloc)

        // ---- SP3: persistent-pursuit predation SENSE (P2 = steering only; grip + capture are Task 4/P3) ----
        SpatialHash _predHash;
        int[] _predBuf;
        readonly System.Collections.Generic.Dictionary<int, Ent> _byId = new System.Collections.Generic.Dictionary<int, Ent>(1024);
        Ent LiveTarget(int id) => id >= 0 && _byId.TryGetValue(id, out var e) ? e : null;
        static float Dist2XZ(Vector3 a, Vector3 b) { float dx = a.x - b.x, dz = a.z - b.z; return dx * dx + dz * dz; }
        // Task 16: pure light curve shared by all 5 vision sites (Perception / SeesBy / DetectGate / predPressure /
        // cAcuity) so ONE knob governs the channel. visionLux=0 -> the original linear ramp (1 at surface, 0 at
        // lightDepth = byte-identical); >0 blends a Beer-Lambert exp(-depth/lightDepth) attenuation.
        internal static float LightCurve(float depth, float lightDepth, float visionLux)
        {
            float linear = Mathf.Clamp01(1f - depth / lightDepth);
            return visionLux > 0f ? Mathf.Lerp(linear, Mathf.Clamp01(Mathf.Exp(-depth / lightDepth)), visionLux) : linear;
        }
        float LightAt(float y) => LightCurve(seaY - y, lightDepth, visionLux);
        // light-gated detection (deep = refuge unless smell/electro), mirrors cAcuity's gate shape
        float DetectGate(Ent pred, Ent prey)
        {
            float light = LightAt(pred.pos.y);
            return huntBase * light + Perception(pred) + electroKill * pred.eff[F_Electro];
        }
        // Effective detection radius: senses EXTEND range (not just open a binary gate). floor*senseRadius when blind,
        // rising to senseRadius for a keen sensor -> the sensory gene confers a continuous, selectable advantage.
        // Task 17: pure, EditMode-testable blend of the aggregate Perception (gain 0 = byte-identical) toward a
        // per-modality reach (each modality scaled by its own reach multiplier). The caller's Clamp01 keeps reach
        // <= senseRadius == the SpatialHash cell, so any multiplier > 1 still cannot blow up the candidate set.
        internal static float DetectReach(float aggregate, float sight, float smell, float lateral, float electro,
                                          float sightMul, float smellMul, float lateralMul, float electroMul, float perModalityGain)
        {
            if (perModalityGain <= 0f) return aggregate;
            float per = Mathf.Max(Mathf.Max(sight * sightMul, smell * smellMul), Mathf.Max(lateral * lateralMul, electro * electroMul));
            return Mathf.Lerp(aggregate, per, perModalityGain);
        }
        float SenseRadiusOf(Ent c)
        {
            float light = LightAt(c.pos.y);
            float p = DetectReach(Perception(c), c.eff[F_Sense] * light, c.eff[F_Smell], c.eff[F_Lateral], c.eff[F_Electro],
                                  senseSightMul, senseSmellMul, senseLateralMul, senseElectroMul, senseRadiusPerModality);
            return senseRadius * (senseRangeFloor + (1f - senseRangeFloor) * Mathf.Clamp01(p));
        }
        int AcquireNearestPrey(Ent c)
        {
            int cnt = _predHash.Query(c.body.Center, SenseRadiusOf(c), _predBuf);   // detection range scales with THIS predator's senses
            int best = -1; float bestD2 = float.MaxValue;
            for (int k = 0; k < cnt; k++)
            {
                var p = pop[_predBuf[k]];
                if (p.id == c.id || p.body == null || p.carnivory >= 0.5f) continue;   // only NON-carnivore biomass is prey
                if (DetectGate(c, p) <= 0f) continue;
                if (OverGape(c.mouth, c.mBodyEval, p.mBodyEval, gapeLimitGain)) continue;   // Task 10: prey too big for this predator's gape (skipped at gapeLimitGain=0 -> byte-identical)
                float d2 = Dist2XZ(c.body.Center, p.body.Center);
                if (d2 < bestD2) { bestD2 = d2; best = p.id; }
            }
            return best;
        }
        // Update carnivore locks (sticky: keep target until it dies/leaves senseRadius, else re-acquire nearest sensed
        // prey). Deterministic: id-order, distance-filtered, NO RNG. Runs only smallWorld + EncounterGain>0.
        void PredationSense(float dt)
        {
            int n = pop.Count;
            if (_predHash == null) { _predHash = new SpatialHash(Mathf.Max(1f, senseRadius), Mathf.Max(64, n)); _predBuf = new int[256]; }
            _predHash.Build(pop);
            _byId.Clear(); for (int i = 0; i < n; i++) _byId[pop[i].id] = pop[i];   // id -> Ent (pop is swap-removed, so id != index)
            for (int i = 0; i < n; i++)
            {
                var c = pop[i];
                if (c.body == null || c.carnivory <= 0.01f) continue;
                Ent tgt = LiveTarget(c.preyTargetId);
                float sr = SenseRadiusOf(c);   // keep the lock only while the prey is within THIS predator's sense-scaled range
                bool ok = tgt != null && tgt.body != null && tgt.carnivory < 0.5f
                          && Dist2XZ(c.body.Center, tgt.body.Center) <= sr * sr
                          && DetectGate(c, tgt) > 0f
                          && !OverGape(c.mouth, c.mBodyEval, tgt.mBodyEval, gapeLimitGain);   // Task 10: drop an over-gape lock (false at gapeLimitGain=0 -> !false -> byte-identical)
                if (!ok) c.preyTargetId = AcquireNearestPrey(c);
            }
        }
        // Pursuit (carnivore -> locked prey) / flee (prey -> away from nearest sensed predator) override; else food heading.
        Vector3 PredationHeading(Ent c, Vector3 foodHeading)
        {
            if (c.carnivory > 0.01f)
            {
                var tgt = LiveTarget(c.preyTargetId);
                if (tgt != null && tgt.body != null)
                {
                    Vector3 d = tgt.body.Center - c.body.Center; d.y = 0f;
                    if (d.sqrMagnitude > 1e-6f) return d.normalized;
                }
                return foodHeading;
            }
            int cnt = _predHash.Query(c.body.Center, SenseRadiusOf(c), _predBuf);   // prey: flee within ITS OWN sense-scaled range -> keen prey flee sooner
            int best = -1; float bestD2 = float.MaxValue;
            for (int k = 0; k < cnt; k++)
            {
                var p = pop[_predBuf[k]];
                if (p.id == c.id || p.body == null || p.carnivory <= 0.01f) continue;
                if (DetectGate(p, c) <= 0f) continue;                     // it can only threaten what it can detect
                float d2 = Dist2XZ(c.body.Center, p.body.Center);
                if (d2 < bestD2) { bestD2 = d2; best = k; }
            }
            if (best >= 0) { Vector3 away = c.body.Center - pop[_predBuf[best]].body.Center; away.y = 0f; if (away.sqrMagnitude > 1e-6f) return away.normalized; }
            return foodHeading;
        }

        // SP3 P3 pure grip integral (EditMode-testable, deterministic): held contact accrues, breaks decay -> capture.
        internal static float GripStep(float grip, float dist, float strikeRange, float gripRate, float releaseRate, float gripThreshold, float dt)
        {
            grip += (dist <= strikeRange ? gripRate : -releaseRate) * dt;
            if (grip < 0f) grip = 0f;
            if (grip > gripThreshold) grip = gripThreshold;
            return grip;
        }
        // Carnivory-scaled seize (Task 1, byte-neutral behind seizeCarnBlend): super-linear so only committed
        // carnivores subdue prey quickly -- matches the mean-field carnivory-squared hunt gate elsewhere.
        internal static float SeizeScale(float carnivory) => carnivory * carnivory;
        // Sub-linear (Kleiber) basal mass scaling (Task 13, byte-neutral behind kleiberExp/kleiberRefMass). At the
        // defaults kleiberRefMass=1 & kleiberExp=1 -> 1*Mathf.Pow(mass/1,1)==mass exactly (mass/1 is exact and
        // Math.Pow special-cases y==1 to return x), so it drops straight back into the linear metabolicRate*mass.
        // kleiberExp<1 with a pivot gives allometric basal ~ mass^exp; the ref pivot preserves magnitude at exponent 1.
        internal static float BasalMass(float mass, float kleiberRefMass, float kleiberExp) => kleiberRefMass * Mathf.Pow(mass / kleiberRefMass, kleiberExp);
        // Graze-deplete/energy coupling (Task 2, byte-neutral behind grazeStockCouple): the FRACTION of ingested
        // biomass removed from the field. At 0 -> grazeDeplete (today's small concentration-fraction, byte-identical).
        // At 1 -> the full ingest (biomass removed == biomass whose energy was banked -> conservation).
        internal static float GrazeDepleteFrac(float grazeDeplete, float grazeStockCouple) => Mathf.Lerp(grazeDeplete, 1f, grazeStockCouple);
        // Chemo (vent-mat) intake, flux-bounded (Task 3, byte-neutral behind ventFluxCouple): at 0 -> today's
        // ventGrazeRate*B chemo energy (byte-identical, decoupled from the biomass actually removed -- the mint).
        // At 1 -> assimChemo * ventCaloric * removed, where removed is the SAME quantity depleted from the mat
        // (ventGrazeImpact * B * share * palat * cDt) -> energy is bounded by the caloric content of what's taken.
        internal static float ChemoIntake(float ventGrazeRate, float B, float share, float palat, float fe, float herb, float cDt,
                                           float assimChemo, float ventCaloric, float ventGrazeImpact, float ventFluxCouple)
        {
            float removed = ventGrazeImpact * B * share * palat * cDt;   // == the mat-depletion quantity (Deplete's argument), left untouched at the call site
            return Mathf.Lerp(ventGrazeRate * B * share * palat * fe * herb * cDt,
                               assimChemo * ventCaloric * removed, ventFluxCouple);
        }
        // Rifter fecal->snow pump, gain-scaled (Task 4b, byte-neutral behind ventFecalSnowGain): at 1 -> today's
        // chemoIntake*fecalToSnow pump into the surface-column snow field (byte-identical). At 0 -> the bottom
        // leak is cut (this vent-column fecal source no longer mints snow at all).
        internal static float VentFecalSnow(float chemoIntake, float fecalToSnow, float ventFecalSnowGain) =>
            chemoIntake * fecalToSnow * ventFecalSnowGain;
        // Photic fecal egestion (Task 15, byte-neutral behind egestCouple): at 0 -> today's lossy pump
        // (photoIntake*fecalToSnow, 0.12 of ASSIMILATED ENERGY, byte-identical). At 1 -> the faithful (1-AE)
        // of the INGESTED BIOMASS (ingest) -> fixes both the wrong quantity AND the energy-vs-biomass unit bug
        // (the snow field is biomass-denominated). The call site multiplies by the unchanged photic share.
        internal static float PhotoEgest(float photoIntake, float fecalToSnow, float assimGraze, float ingest, float egestCouple) =>
            Mathf.Lerp(photoIntake * fecalToSnow, (1f - assimGraze) * ingest, egestCouple);
        // Chemo fecal egestion (Task 15, byte-neutral behind egestCouple; depends on Task 3's removed-biomass term):
        // at 0 -> today's chemoIntake*fecalToSnow (byte-identical; the call site still multiplies by ventFecalSnowGain).
        // At 1 -> the faithful (1-assimChemo) of the mat biomass REMOVED (== the Deplete quantity), a true (1-AE) egest.
        internal static float ChemoEgest(float chemoIntake, float fecalToSnow, float assimChemo, float removed, float egestCouple) =>
            Mathf.Lerp(chemoIntake * fecalToSnow, (1f - assimChemo) * removed, egestCouple);
        // Locomotion energy debit (Task 6): SI mechanical work dW -> sim-energy via the frozen N=JoulesPerSimEnergy(mr),
        // divided by muscle efficiency etaMuscle. At etaMuscle=1 byte-identical to the pre-Task-6 dW/N (x/(1*N)==x/N exact);
        // faithful etaMuscle<1 raises the debit ~1/eta. Call-site guards (dW<=0, NaN/Inf sanitize) are unchanged.
        internal static float LocoDebit(float dW, float etaMuscle, float mr) => dW / (etaMuscle * SimUnits.JoulesPerSimEnergy(mr));
        // Photic-zone depth gate on the corpse->snow sink (Task 4b, byte-neutral behind corpseSnowDepthGain): at 0 ->
        // weight is always 1 (today's ungated SinkCorpse, byte-identical). At 1 -> 1 at the surface (cy==seaY),
        // falling linearly to 0 at/below lightDepth metres down, so a deep corpse no longer leaks a bottom source
        // into the surface-sourced snow field.
        internal static float CorpseSnowDepthWeight(float cy, float seaY, float lightDepth, float corpseSnowDepthGain) =>
            Mathf.Lerp(1f, Mathf.Clamp01(1f - (seaY - cy) / lightDepth), corpseSnowDepthGain);
        // Metabolic-efficiency basal fraction with a floor (Task 11, byte-neutral behind metBaseFloor). metBase =
        // 1/(1+0.5*F_Met) is already bounded to (0,1] for the non-negative efficiency trait; metBaseFloor default 0 ->
        // Mathf.Max(0f, positive)==positive bit-for-bit, so high F_Met can no longer drive basal metabolism to 0.
        internal static float MetBaseFloored(float effMet, float metBaseFloor) => Mathf.Max(metBaseFloor, 1f / (1f + 0.5f * effMet));
        // Aerobic-scope ceiling on the FINAL total burn (Task 11, byte-neutral behind aerobicScopeMax). Default 0 ->
        // the guard short-circuits and burn is returned untouched (no FP op runs). >0 -> burn is capped at
        // aerobicScopeMax multiples of the neutral (linear) basal metabolicRate*mass*cDt, bounding the uncapped dELoco.
        internal static float AerobicCeil(float burn, float aerobicScopeMax, float metabolicRate, float mass, float cDt) =>
            aerobicScopeMax > 0f ? Mathf.Min(burn, aerobicScopeMax * metabolicRate * mass * cDt) : burn;
        // Body radius from the reconstructed mass (isometric length scale); strike range = summed radii + strikeReach.
        internal static float BodyRadius(float mBodyEval) => 0.5f * Mathf.Pow(Mathf.Max(1e-3f, mBodyEval), 1f / 3f);
        // Task 18d (byte-neutral behind bodyRadiusGeomGain): at gain 0 -> today's unit-density-cube half-side
        // (0.5*mBodyEval^(1/3)) EXACTLY. Ramped to 1 -> the equivalent-sphere radius of a spheroid with transverse
        // scale `girth` and axial `length` (volume ~ girth^2*length), so slender bodies stop being sized as compact
        // cubes for strike-range / encounter reach. BodyRadiusOf is pure (float args) for unit testing.
        internal static float BodyRadiusOf(float mBodyEval, float girth, float length, float bodyRadiusGeomGain) =>
            Mathf.Lerp(0.5f * Mathf.Pow(Mathf.Max(1e-3f, mBodyEval), 1f / 3f),
                       0.5f * Mathf.Pow(Mathf.Max(1e-3f, girth * girth * length), 1f / 3f),
                       bodyRadiusGeomGain);
        float BodyRadius(Ent e) => BodyRadiusOf(e.mBodyEval, e.girth, e.length, bodyRadiusGeomGain);
        // Task 10 gape-limited prey-size gate (pure/testable). LAW: gape-limited piscivory — a predator ingests prey up
        // to a body radius set by its GAPE, and gape scales with predator LENGTH (Werner 1974; Mittelbach 1981).
        // FIX P2 (2026-07-05): mouth == Morpho.intake is a summed gape AREA (Σ size.x*size.z ∝ L², BodyGraph MeasureWalk).
        // The prior GapeCap = mouth*BodyRadius was AREA*LENGTH = L³ compared to the prey's radius (L): dimensionally
        // inconsistent, and it made a predator's admissible prey grow as its MASS not its LENGTH (2x the predator -> 8x
        // the allowed prey radius). Dividing the gape AREA by the predator body radius gives a gape LENGTH (L²/L = L)
        // that scales LINEARLY with predator size — the faithful allometry. GapeRatio is the dimensionless gape-to-body
        // ratio (calibrated at activation). BodyRadius floors mBodyEval at 1e-3 so the divisor never -> 0.
        // OverGape is guarded by gapeLimitGain>0 at both call sites -> at the default 0 it returns false -> byte-identical.
        internal const float GapeRatio = 0.5f;
        internal static float GapeCap(float predMouth, float predMBodyEval) => GapeRatio * predMouth / BodyRadius(predMBodyEval);
        internal static bool OverGape(float predMouth, float predMBodyEval, float preyMBodyEval, float gapeLimitGain) =>
            gapeLimitGain > 0f && BodyRadius(preyMBodyEval) > GapeCap(predMouth, predMBodyEval);
        // Carnivory metabolic upkeep term (Task 12, byte-neutral behind carnCostLinearBlend). The Lerp sits BETWEEN
        // the two carnivory factors so at blend 0 (Lerp(carnivory,1,0)==carnivory exact) the expression collapses to
        // 1 + ((carnUpkeep*carnivory)*carnivory), reproducing today's 1+carnUpkeep*c*c with the SAME left-to-right
        // grouping (float multiply is non-associative, so this ordering — not carnUpkeep*(c*c) — is what preserves
        // byte-identity). At blend 1 the middle factor is 1 -> linear 1+carnUpkeep*carnivory.
        internal static float CarnCost(float carnivory, float carnUpkeep, float carnCostLinearBlend) =>
            1f + carnUpkeep * Mathf.Lerp(carnivory, 1f, carnCostLinearBlend) * carnivory;

        // Task 9 predation transfer (byte-neutral behind bodyEnergyBlend): at 0 -> transferFrac*preyEnergy (reserve-based,
        // today). At 1 -> transferFrac*bodyEnergyPerMass*preyMass, so a big-bodied prey with a starved reserve is still
        // worth its tissue -> restores the size-refuge (yield increases with prey body mass). transferFrac doubles as AE
        // (Lindeman 1942). Pure/testable; preyMass = prey.mBodyEval. See bodyEnergyPerMass (Fix P1) for the reserve-scale.
        internal static float PredTake(float transferFrac, float preyEnergy, float bodyEnergyPerMass, float preyMass, float bodyEnergyBlend) =>
            Mathf.Lerp(transferFrac * preyEnergy, transferFrac * bodyEnergyPerMass * preyMass, bodyEnergyBlend);
        readonly System.Collections.Generic.List<(Ent pred, Ent prey)> _captures = new System.Collections.Generic.List<(Ent, Ent)>(64);
        int _capturesSinceLog;   // SP3 telemetry (observation-only): captures per log window, reset in the census
        // Task 4 mean-field HUNT gate (pure/testable): the legacy free-mint crowd bite is ACTIVE only when NOT
        // (smallWorld with contact-encounters on). Under the committed config (smallWorld=true, EncounterGain>0) it
        // returns false, so that block never runs, huntTake stays 0, and ResolveCaptures is the SOLE predation transfer.
        internal static bool MeanFieldHuntActive(bool smallWorld, float encounterGain) => !(smallWorld && encounterGain > 0f);
        // SP3 P3: for each locked carnivore, integrate grip on the POST-move distance to its target; convert at threshold.
        // Deterministic id-order; captures collected then applied (never mutate pop mid-iteration). No RNG. On capture the
        // victim's energy transfers (transferFrac) to the predator -> the SINGLE removal channel (legacy bite/mortality
        // are gated off under EncounterGain>0). Prey dies via the existing death path.
        void ResolveCaptures(float dt)
        {
            _captures.Clear();
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                if (c.body == null || c.carnivory <= 0.01f || c.preyTargetId < 0) continue;
                var tgt = LiveTarget(c.preyTargetId);
                if (tgt == null || tgt.body == null) { c.preyTargetId = -1; c.grip = 0f; continue; }
                float dist = Mathf.Sqrt(Dist2XZ(c.body.Center, tgt.body.Center));
                float sr = BodyRadius(c) + BodyRadius(tgt) + strikeReach;
                // Task 1: seizeCarnBlend=0 -> Lerp(1, SeizeScale(c.carnivory), 0) == 1 -> seizeRate == gripRate (byte-identical).
                float seizeRate = gripRate * Mathf.Lerp(1f, SeizeScale(c.carnivory), seizeCarnBlend);
                c.grip = GripStep(c.grip, dist, sr, seizeRate, releaseRate, gripThreshold, dt);
                if (c.grip >= gripThreshold) { _captures.Add((c, tgt)); c.grip = 0f; c.preyTargetId = -1; }
            }
            for (int k = 0; k < _captures.Count; k++)
            {
                var (pred, prey) = _captures[k];
                if (prey.energy <= 0f) continue;                       // already dead this tick (double-claim guard)
                float take = PredTake(transferFrac, prey.energy, bodyEnergyPerMass, prey.mBodyEval, bodyEnergyBlend);
                pred.energy += take; pred.intakeThisTick += take;
                if (pred.inSrc != null) pred.inSrc[(int)Src.Hunt] += take;   // OBSERVATION-ONLY
                if (pred.energy > energyCap) pred.energy = energyCap;
                int pi = pop.IndexOf(prey);                            // O(n) but captures are few; deterministic
                if (pi >= 0) { _capturesSinceLog++; SinkCorpse(prey, 0.3f); RecordDeath(prey, 1); Reap(prey); pop[pi] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); }
            }
        }

        void StepBodies(float fixedDt)
        {
            int n = pop.Count;
            if (_headings == null || _headings.Length < n) _headings = new Vector3[Mathf.Max(n, 64)];
            // SERIAL pre-pass: draw the SHARED ebtNavRng in pop INDEX order (deterministic) -> one heading per body.
            for (int i = 0; i < n; i++)
            {
                Vector3 h = pop[i].body != null ? FoodHeadingFixed(pop[i]) : Vector3.zero;   // ALWAYS draw ebtNavRng (stream-stable)
                if (EncounterGain > 0f && pop[i].body != null) h = PredationHeading(pop[i], h);   // SP3: pursuit/flee override AFTER the draw
                _headings[i] = h;
            }
            // PARALLEL advance: bodies are INDEPENDENT (each writes only its own e.body/e.pos); NO rng here; SwimEval is
            // pure (SwimEval.cs:22 -- no Time/Random/Debug, no mutable statics) so Tick/StepLive are thread-safe, and
            // CurrentVel reads the field read-only. Order-independent -> bit-identical to the serial version regardless
            // of thread scheduling (asserted by the two-run gate, not assumed).
            System.Threading.Tasks.Parallel.For(0, n, i =>
            {
                var c = pop[i];
                if (c.body == null) return;
                c.body.DesiredHeading = _headings[i];
                c.body.WaterVel = CurrentVel(c.pos);
                c.body.Tick(fixedDt);                          // accumulator + substeps + drift + LatchTurnCmd (reused, per-instance)
                c.pos = c.body.Center;
                if (c.pos.y > seaY - 1.5f) { c.body.ClampBelowSurface(seaY); c.pos.y = seaY - 1.5f; }
            });
        }

        // SP1 W3: [EBT] telemetry over the EMBODIED pop (smallWorld) -- the physics is on e.body now, not _avatars.
        // Mirrors ColonyAvatars.EbtStats: order-independent means + the worst |ω|/MaxOmega (must stay < 1 = drag-set).
        void EbtStatsPop(out int n, out float meanNetCruise, out float meanSpeed, out float meanAbsYaw, out float maxOmegaRatio)
        {
            n = 0; float sNet = 0f, sSpd = 0f, sYaw = 0f; maxOmegaRatio = 0f;
            for (int i = 0; i < pop.Count; i++)
            {
                var b = pop[i].body;
                if (b == null || !b.IsAlive) continue;
                n++; sNet += b.NetCruise; sSpd += b.Speed; sYaw += Mathf.Abs(b.YawRate);
                if (b.OmegaRatio > maxOmegaRatio) maxOmegaRatio = b.OmegaRatio;
            }
            meanNetCruise = n > 0 ? sNet / n : 0f;
            meanSpeed = n > 0 ? sSpd / n : 0f;
            meanAbsYaw = n > 0 ? sYaw / n : 0f;
        }

        /// Population-mean embodied locomotion stats for the analytics dashboard: net cruise speed, instantaneous
        /// speed (m/s) and mean |yaw rate| (rad/s) over the live embodied EBT bodies. Read-only, order-independent
        /// means; byte-neutral to the sim (no rng, no mutation).
        public void EmbodiedLocoStats(out int embodied, out float meanNetCruise, out float meanSpeed, out float meanAbsYaw)
            => EbtStatsPop(out embodied, out meanNetCruise, out meanSpeed, out meanAbsYaw, out _);

        // SP3 telemetry (observation-only, byte-neutral): predator vs prey mean net-cruise (the speed ARMS-RACE gap:
        // positive = predators faster), lock rate + mean grip among locked carnivores. netCruise = windowed |ΔCOM|/Δt.
        void PredStats(out int nPred, out float predSpeed, out int nPrey, out float preySpeed, out int nLocked, out float meanGrip)
        {
            nPred = 0; predSpeed = 0f; nPrey = 0; preySpeed = 0f; nLocked = 0; meanGrip = 0f;
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                if (c.body == null || !c.body.IsAlive) continue;
                float sp = c.body.NetCruise;
                if (c.carnivory > 0.01f) { nPred++; predSpeed += sp; if (c.preyTargetId >= 0) { nLocked++; meanGrip += c.grip; } }
                else { nPrey++; preySpeed += sp; }
            }
            predSpeed = nPred > 0 ? predSpeed / nPred : 0f;
            preySpeed = nPrey > 0 ? preySpeed / nPrey : 0f;
            meanGrip  = nLocked > 0 ? meanGrip / nLocked : 0f;
        }

        // SP1 W3b: full-precision, order-INDEPENDENT checksum of the load-bearing per-Ent state (IEEE bits, FNV-1a per
        // creature, XOR-combined so pop[] order doesn't matter). The EMBODIED reproducibility gate (SP2+); NOT the
        // F2-rounded [LIFE] diagnostic. id is folded in so two creatures with identical state don't XOR-cancel.
        internal uint EmbodiedChecksum()
        {
            uint acc = 0;
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                uint h = 2166136261u;
                h = (h ^ (uint)System.BitConverter.SingleToInt32Bits(c.pos.x))    * 16777619u;
                h = (h ^ (uint)System.BitConverter.SingleToInt32Bits(c.pos.y))    * 16777619u;
                h = (h ^ (uint)System.BitConverter.SingleToInt32Bits(c.pos.z))    * 16777619u;
                h = (h ^ (uint)System.BitConverter.SingleToInt32Bits(c.energy))   * 16777619u;
                h = (h ^ (uint)System.BitConverter.SingleToInt32Bits(c.carnivory))* 16777619u;
                h = (h ^ (uint)c.plan) * 16777619u;
                h = (h ^ (uint)c.id)   * 16777619u;
                acc ^= h;
            }
            return acc;
        }

        // SP1 W3: common death cleanup (was duplicated inline at all 5 death sites). Byte-neutral -- same pool ops in
        // the same order -- plus the new per-creature Sim release. SinkCorpse/RecordDeath + the pop swap-remove stay at
        // the call site (RecordDeath's cause and the lysis site's avLysisAcc vary; the pool return does not).
        void Reap(Ent c)
        {
            if (c.eff != null && c.eff.Length == F_Count) effPool.Push(c.eff);
            c.body = null;   // release the per-creature Sim (managed; GC reclaims). No GameObject here.
            entPool.Push(c);
        }

        Ent Add(BodyGenome g, Vector3 at, float energy, bool vent, float[] eff = null, int gen = 0, float carnivory = 0f, int prevPlan = -1)
        {
            var m = g.Measure();   // single walk for all five morphometric aggregates
            // audit #15: reuse a pooled Ent if available (full reset below), else allocate fresh.
            var e = entPool.Count > 0 ? entPool.Pop() : new Ent();
            float[] effArr = eff ?? (effPool.Count > 0 ? effPool.Pop() : new float[F_Count]);
            if (eff == null) System.Array.Clear(effArr, 0, effArr.Length);   // zero pooled array (it held a dead creature's effs)
            ResetEnt(e, g, at, energy, vent, effArr, gen, carnivory, nextId++, m);
            if (smallWorld) e.body = MakeBody(e);   // SP1 W3: every embodied creature owns its EBT Sim from birth (inert until W3 Task 2 drives it)
            // Speciation — LINEAGE-BASED + WHOLE-GENOME (heritable; animals do NOT float between species).
            // The species signature is the unified GENOME FINGERPRINT (body-plan genes + eff[] trait genes incl.
            // trophy + carnivory; see GenomeVec), cached on the Ent. Placement is delegated to the emergent rank
            // ladder: a newborn INHERITS its parent's species (no floating) and only BUDS a daughter when its
            // genome diverges past speciesThreshold from the species' MOVING CENTROID; founders bin to the nearest
            // species else mint, finding/minting a genus. e.plan = the SPECIES clade id (observational only — names /
            // census / analytics; drives NO selection, so this is ecology-neutral).
            e.genoVec = GenomeVec(e.genome, e.eff, e.carnivory);
            e.plan = _taxonomy.Place(e.genoVec, prevPlan, speciesThreshold, genusThreshold);
            // [CHURN] tracking: count births where child kept the parent's species (logBins gate applied in Log())
            if (prevPlan >= 0) { _churnTotal++; if (e.plan == prevPlan) _churnInherited++; }
            pop.Add(e);   // (swim-eval removed: it spawned a real physics swimmer per birth and discarded the result -- pure overhead)
            return e;
        }

        struct GAcc { public int n, surf, mouth, mir, maxDepth; public float sx, sy, sz, dens, om, am, jf, ja, jp; }

        // Walk the PartGene tree, accumulating raw body-plan GENE values (not the developed phenotype).
        static void AccumGenes(PartGene p, int depth, ref GAcc a)
        {
            if (p == null) return;
            a.n++;
            a.sx += p.size.x; a.sy += p.size.y; a.sz += p.size.z;
            a.dens += p.density;
            a.om += p.orient.magnitude; a.am += p.attach.magnitude;
            a.jf += p.jFreq; a.ja += p.jAmp; a.jp += p.jPhase;
            if (p.type == PartType.Surface) a.surf++;
            if (p.port == PortMode.Intake) a.mouth++;
            if (p.mirror) a.mir++;
            if (depth > a.maxDepth) a.maxDepth = depth;
            var ch = p.children;
            if (ch != null) for (int i = 0; i < ch.Count; i++) AccumGenes(ch[i], depth + 1, ref a);
        }

        // Whole-genome fingerprint (GenoVecLen axes): body-plan tree gene aggregates + scalar genes (weight 1),
        // then the eff[] trait genes + carnivory (weight speciesGeneWeight). One genetic continuum; cosine-compared.
        float[] GenomeVec(BodyGenome g, float[] eff, float carnivory)
        {
            var v = new float[GenoVecLen];
            var a = new GAcc();
            if (g != null) AccumGenes(g.root, 0, ref a);
            float inv = a.n > 0 ? 1f / a.n : 0f;
            v[0]  = a.n / 8f;
            v[1]  = a.surf * inv;
            v[2]  = a.mouth * inv;
            v[3]  = (a.sx * inv) / 2f;
            v[4]  = (a.sy * inv) / 1f;
            v[5]  = (a.sz * inv) / 2f;
            v[6]  = (a.dens * inv) / 6f;
            v[7]  = (a.om * inv) / 30f;
            v[8]  = (a.am * inv) / 1f;
            v[9]  = a.mir * inv;
            v[10] = a.maxDepth / 6f;
            v[11] = (a.jf * inv) / 2f;
            v[12] = (a.ja * inv) / 40f;
            v[13] = (a.jp * inv) / 6.283f;
            v[14] = (g != null ? g.swimFreq / 2.5f : 0f);
            v[15] = (g != null ? g.swimWave / 3.5f : 0f);
            v[16] = (g != null ? g.sessility : 0f);
            v[17] = (g != null ? g.tropism  : 0f);
            float w = speciesGeneWeight;
            int o = 18;
            for (int i = 0; i < F_Count; i++) v[o + i] = (eff != null && i < eff.Length ? eff[i] : 0f) * w;
            v[o + F_Count] = carnivory * w;
            return v;
        }

        // Passive filter intake for this tick: filterGain * (grazeable ambient density) * propArea * dt.
        // No mouth term and no distance term BY CONSTRUCTION -> travel- and gape-independent. Clamps density >= 0.
        internal static float FilterIntake(float density, float propArea, float filterGain, float dt)
            => filterGain * Mathf.Max(0f, density) * propArea * dt;

        float[] MutateEff(float[] src)
        {
            // audit #15: reuse a pooled eff[] if available (same length == F_Count), zero it before filling.
            float[] e = effPool.Count > 0 ? effPool.Pop() : new float[F_Count];
            for (int i = 0; i < src.Length; i++) e[i] = Mathf.Max(0f, src[i] + Rand(effMut));
            return e;
        }

        // One trophy allele's Baldwin pull: relax ce[j] toward (realized diet share qj * lineage trophy scale baseMag).
        // Exponential relaxation with assimRate in (0,1) is a contraction (no overshoot); ADD so the MutateEff jitter survives.
        static void AssimSlot(float[] ce, int j, float qj, float baseMag, float assimRate)
        {
            float target = qj * baseMag;
            ce[j] = Mathf.Max(0f, ce[j] + assimRate * (target - ce[j]));
        }

        // Surface daylight 0..1 from the time-of-day clock (noon=1, night=0). timeOfDay: 0 midnight, .25 sunrise, .5 noon.
        static float Daylight(float timeOfDay) => Mathf.Max(0f, Mathf.Sin((timeOfDay - 0.25f) * 6.2831853f));

        // How edible a food item is for this grazer: tough resisted by crack, toxic resisted by detox.
        // crack and detox must be pre-clamped to [0,1] by the caller.
        static float Palatability(float crack, float detox, float tough, float toxic)
            => (1f - tough * (1f - crack)) * (1f - toxic * (1f - detox));

        // Task 18b: agility-vs-fineness response, OPPOSITE sign to StreamlineOf/swim-speed. Slender (high fineness)
        // bodies carry more longitudinal inertia + smaller control surfaces relative to length -> turn SLOWER. Maps
        // fineness [1.5,8] -> [1.3,0.7] (stubby=agile, slender=sluggish); same range as StreamlineOf so it is a clean
        // swap. AgilityFinenessFactor blends it in behind agilFineSignGain (gain 0 == the streamline factor exactly).
        internal static float AgilityFromFineness(float fineness) => Mathf.Lerp(1.3f, 0.7f, Mathf.InverseLerp(1.5f, 8f, fineness));
        internal static float AgilityFinenessFactor(float streamlineFactor, float fineness, float agilFineSignGain)
            => Mathf.Lerp(streamlineFactor, AgilityFromFineness(fineness), agilFineSignGain);

        // Streamline multiplier: slender bodies (high fineness) cruise faster; stubby ones pay drag.
        // Maps fineness [1.5, 8] → [0.7, 1.3]. Used by ResetEnt to set e.agility at birth.
        float StreamlineOf(Morpho m) => BodyGenome.StreamlineFineness(m.fineness, BodyGenome.fineUcurveGain);   // Task 18a: shared U-curve helper (gain 0 == the old monotone Lerp, byte-identical)

        // Leg C cosine speciation helpers ---
        // 7-D body-plan vector built from cached Ent form fields.
        // Each axis is scaled so all components are ~O(1) and none dominates the cosine.
        // Scales: parts/8, bulk/(area+eps)/1 (already ~0..3), swimProxy/2, asymmetry/0.5,
        //         fineness/6, propArea/0.4, compactness/1.
        // BodyVec from Morpho (used at birth before Ent fields are written):
        static float[] BodyVecM(Morpho m, int parts)
        {
            return new float[] {
                parts                                  / 8f,
                m.bulk / Mathf.Max(m.area, 1e-3f)     / 1f,
                m.swimProxy                            / 2f,
                m.asymmetry                            / 0.5f,
                m.fineness                             / 6f,
                m.propArea                             / 0.4f,
                m.compactness                          / 1f,
            };
        }

        // (The whole-vector Cosine(float[],float[]) moved to Taxonomy with the species/genus clustering it served.)

        // Cosine offset-overload: compares a[aOff..aOff+len] vs b[0..len] without copying.
        // Zero-length / zero-norm guard returns 0 (unknown match, not 1) because in the virus context
        // a degenerate key has no direction and should not match anything.
        static float Cosine(float[] a, int aOff, float[] b, int len)
        {
            float dot = 0f, na = 0f, nb = 0f;
            for (int i = 0; i < len; i++)
            {
                float ai = a[aOff + i], bi = b[i];
                dot += ai * bi; na += ai * ai; nb += bi * bi;
            }
            float denom = Mathf.Sqrt(na * nb);
            return denom < 1e-9f ? 0f : dot / denom;
        }

        // FillL: project a creature's identity into the AV_H-dimensional L(c) vector.
        // Trophy axes (L[0..2]) are multiplied by trophyWeight so the one-hot guild marker
        // dominates the cosine — a drifter-tuned key matches ~1 on drifters, ~0 on rifters.
        // Non-trophy axes are clamped to [0,1] so they don't dilute the trophy signal.
        // Instance method (not static) because trophyWeight is an instance dial.
        void FillL(float[] dst, Ent c)
        {
            dst[0] = c.eff[F_Photo]    * trophyWeight;
            dst[1] = c.eff[F_Chemo]    * trophyWeight;
            dst[2] = c.eff[F_Detritus] * trophyWeight;
            dst[3] = Mathf.Clamp01(c.eff[F_Crack]);
            dst[4] = Mathf.Clamp01(c.eff[F_Detox]);
            dst[5] = Mathf.Clamp01(c.eff[F_Press]);
            dst[6] = c.carnivory;
            dst[7] = c.bulk;
        }

        // AdvanceAnimalVirus: per-cell key tracking + load update + load disperse + clear avLysisAcc.
        // Called once per full plankton sweep (same cadence as marineSnow.Tick).
        // At virulenceA=0 this method is never called (the call site is gated).
        void AdvanceAnimalVirus(float sweepDt)
        {
            if (avLoad == null || avKey == null) return;   // resilient to editor domain-reload
            int cells = plankton.Cells;

            // Step 1: lerp avKey toward normalize(avHostSum) where there are hosts.
            // The key chases whoever is locally dominant; when that tribe is culled its share drops
            // and the key rotates to the new winner (kill-the-winner dynamics).
            for (int cell = 0; cell < cells; cell++)
            {
                if (avHostMass[cell] <= 1e-3f) continue;   // no hosts this sweep -> key stays put
                int base8 = cell * AV_H;
                // Compute norm of the mass-weighted host-sum slice.
                float norm = 0f;
                for (int k = 0; k < AV_H; k++) { float v = avHostSum[base8 + k]; norm += v * v; }
                norm = Mathf.Sqrt(norm);
                float invNorm = 1f / Mathf.Max(norm, 1e-3f);
                for (int k = 0; k < AV_H; k++)
                    avKey[base8 + k] = Mathf.Lerp(avKey[base8 + k], avHostSum[base8 + k] * invNorm, trackRate);
            }

            // Step 2: update avLoad = Clamp(avLoad + (avBurst*avLysisAcc - avDecay*avLoad + seed)*sweepDt, 0, avLoadCap).
            // SEED: where hosts exist, a tiny viral presence so avLoad can bootstrap off zero. Without it,
            // avLoad=0 -> loadSat=0 -> no lysis -> avLysisAcc=0 -> avLoad stays 0 forever (the virus never starts).
            // The seed floors avLoad at ~vSeedRate/avDecay where hosts are; the kill-the-winner dynamics build above it.
            for (int cell = 0; cell < cells; cell++)
            {
                float seed = (avHostMass[cell] > 1e-3f) ? vSeedRate : 0f;
                avLoad[cell] = Mathf.Clamp(avLoad[cell] + (avBurst * avLysisAcc[cell] - avDecay * avLoad[cell] + seed) * sweepDt, 0f, avLoadCap);
            }

            // Step 3: 4-neighbour wrap-around disperse of avLoad at rate avDisperse.
            // Mirror the pattern used for predPressure / PlanktonField neighbours.
            if (avDisperse > 0f)
            {
                // PlanktonField is a square n×n grid; Rows==n==cols.
                int n = plankton.Rows;
                // Use a scratch copy of the load before dispersal to avoid order-dependent writes.
                // Allocate lazily (one allocation ever; same order as preyMass pattern).
                if (_avLoadScratch == null || _avLoadScratch.Length != cells) _avLoadScratch = new float[cells];
                System.Array.Copy(avLoad, _avLoadScratch, cells);
                float keep = 1f - avDisperse;
                float frac = avDisperse * 0.25f;
                for (int r = 0; r < n; r++)
                {
                    int rN = (r + 1) % n, rS = (r + n - 1) % n;
                    for (int c2 = 0; c2 < n; c2++)
                    {
                        int cE = (c2 + 1) % n, cW = (c2 + n - 1) % n;
                        int ci = r * n + c2;
                        avLoad[ci] = _avLoadScratch[ci] * keep
                            + _avLoadScratch[rN * n + c2] * frac
                            + _avLoadScratch[rS * n + c2] * frac
                            + _avLoadScratch[r  * n + cE] * frac
                            + _avLoadScratch[r  * n + cW] * frac;
                    }
                }
            }

            // Step 4: clear avLysisAcc for the next sweep.
            System.Array.Clear(avLysisAcc, 0, cells);
        }
        float[] _avLoadScratch;   // scratch buffer for the avLoad disperse step; allocated once lazily

        // Binomial: emergent "Genus species" from the taxonomy. Falls back to Narrative.Name if the genus is not
        // yet assigned (very early, or a -1 plan), so a creature always has a displayable name.
        string FullNameOf(Ent c)
        {
            string genus = _taxonomy.GenusOf(c.plan);
            if (genus != null) return _taxonomy.BinomialOf(c.plan);   // genus assigned -> emergent binomial
            return Narrative.Name(c.eff, c.carnivory);                // fallback: name not yet assigned
        }

        // Leg B (Task 13): inline morpho-distance from Ent to a T_niche row (allocation-free hot path).
        // FormVec = { fineness, bulk/area, propArea, asymmetry }; equal weights (design §6 default).
        float MorphoDistance(Ent c, int nicheRow)
        {
            float d0 = c.fineness              - T_niche[nicheRow, 0];
            float d1 = c.bulk / Mathf.Max(c.area, 1e-3f) - T_niche[nicheRow, 1];
            float d2 = c.propArea              - T_niche[nicheRow, 2];
            float d3 = c.asymmetry             - T_niche[nicheRow, 3];
            return Mathf.Sqrt(d0*d0 + d1*d1 + d2*d2 + d3*d3);
        }

        // FormVec for a creature: used only in the Log() slow-timer survivor-mean blend (allocates once per creature per 8s, not per tick).
        static float[] FormVec(Ent c) => new float[] {
            c.fineness,
            c.bulk / Mathf.Max(c.area, 1e-3f),
            c.propArea,
            c.asymmetry
        };

        void RecomputeBinQuantiles()
        {
            if (pop.Count < 6) { binQ.valid = false; return; }   // too small to bin meaningfully -> neutral codes
            _qParts.Clear(); _qBuild.Clear(); _qGait.Clear();
            int step = Mathf.Max(1, pop.Count / binSampleCap);
            for (int i = 0; i < pop.Count; i += step)
            {
                var c = pop[i];
                _qParts.Add(c.parts);
                _qBuild.Add(c.bulk / (c.area + BuildEps));
                _qGait.Add(c.swimProxy);   // PRECONDITION: Ent.swimProxy from Area 0/1
            }
            _qParts.Sort(); _qBuild.Sort(); _qGait.Sort();
            Tertiles(_qParts, out binQ.partsLo, out binQ.partsHi);
            Tertiles(_qBuild, out binQ.buildLo, out binQ.buildHi);
            Tertiles(_qGait,  out binQ.gaitLo,  out binQ.gaitHi);
            // Leg C coarse bins: enforce minimum absolute bin width so tight clusters yield wide, stable bins
            EnforceMinWidth(ref binQ.partsLo, ref binQ.partsHi, binMinWidthParts);
            EnforceMinWidth(ref binQ.buildLo, ref binQ.buildHi, binMinWidthBuild);
            EnforceMinWidth(ref binQ.gaitLo,  ref binQ.gaitHi,  binMinWidthGait);
            // Thread per-axis absolute margins into the quantiles struct so Narrative.PlanCode can read them
            binQ.marginParts = binMarginParts;
            binQ.marginBuild = binMarginBuild;
            binQ.marginGait  = binMarginGait;
            binQ.valid = true;
        }
        // If the tertile span is narrower than minWidth, widen symmetrically around the midpoint.
        static void EnforceMinWidth(ref float lo, ref float hi, float minWidth)
        {
            if (hi - lo < minWidth) { float mid = (lo + hi) * 0.5f; lo = mid - minWidth * 0.5f; hi = mid + minWidth * 0.5f; }
        }
        static void Tertiles(List<float> s, out float lo, out float hi)
        {
            int n = s.Count; lo = s[n / 3]; hi = s[(2 * n) / 3];
            if (hi <= lo) hi = lo + 1e-4f;   // degenerate (everyone equal) -> tiny positive span so bins don't NaN
        }

        // Marine snow rains down each column from ALL its plant bands' senescence. Collapse the per-cell-band
        // plankton Loss into a per-column array (MarineSnowField is a 2D column field aligned to plankton's grid).
        float[] _colSnow;
        float[] ColumnSnowSource()
        {
            int cells = plankton.Cells, bands = plankton.Bands;
            if (_colSnow == null || _colSnow.Length != cells) _colSnow = new float[cells];
            var loss = plankton.Loss;
            for (int ci = 0; ci < cells; ci++)
            {
                float s = 0f; int basei = ci * bands;
                for (int band = 0; band < bands; band++) s += loss[basei + band];
                _colSnow[ci] = s;
            }
            return _colSnow;
        }

        // Per-column plankton STANDING biomass (sum over bands) -- the EMA target for the snow supply.
        // Mirrors ColumnSnowSource() but accumulates biomass instead of senescence loss.
        float[] _colPlk;
        float[] ColumnPlanktonStanding()
        {
            int cells = plankton.Cells;
            if (_colPlk == null || _colPlk.Length != cells) _colPlk = new float[cells];
            for (int ci = 0; ci < cells; ci++) _colPlk[ci] = plankton.ColumnBiomass(ci);
            return _colPlk;
        }

        // Per-column marine-snow standing -- the READ-ONLY organic resource fed to PlanktonField's hetero allele.
        // Snow grid and plankton grid are both 256, index-aligned (identical GridMath.CellOf params) -> ci matches.
        // PlanktonField only READS this (never Deplete) so it cannot double-count the snow the consumer side owns.
        float[] _colSnowRead;
        float[] ColumnSnow()
        {
            int cells = marineSnow.Cells;
            if (_colSnowRead == null || _colSnowRead.Length != cells) _colSnowRead = new float[cells];
            for (int ci = 0; ci < cells; ci++) _colSnowRead[ci] = marineSnow.ConcentrationAtCell(ci);
            return _colSnowRead;
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (!seeded)
            {
                seedWait += dt;
                bool ventsReady = (food != null && food.Vents.Count > 0) || seedWait > 3f;
                if (fieldReady && ventsReady) { SeedColony(); seeded = true; }   // determinism: currents must be live before tick 1 so the seed pins the run
                return;
            }
            // SP1 W3: smallWorld -> physics-for-all on the fixed step (StepBodies); legacy -> near-field avatar drive.
            if (smallWorld) { if (EncounterGain > 0f) PredationSense(dt); StepBodies(dt); if (EncounterGain > 0f) ResolveCaptures(dt); } else _avatars.FixedTick(pop, dt);   // SP3: sense locks -> move -> capture on post-move contact; BEFORE FarTick so e.pos is current when foraging reads it
            FarTick(dt);
            _analytics.SampleBirthRate(dt);   // watch for sudden extreme birth-rate spikes
            _analytics.Tick(dt);   // 0.5s analytics scan (M5); gated by AnalyticsWanted||alwaysScanAnalytics, AFTER FarTick, BEFORE Log
            logTimer += dt;
            if (logTimer >= 8f)   // 8s (was 4s): halves the heavy [LIFE] LINQ+census log spike
            {
                logTimer = 0f; RecomputeBinQuantiles(); Log();
                if (logEbt && useEbtBodies)
                {
                    int en; float enc, ec, ey, er;
                    // SP1 W3: under smallWorld the physics lives on e.body (StepBodies), not _avatars -> read the pop.
                    if (smallWorld) EbtStatsPop(out en, out enc, out ec, out ey, out er);
                    else _avatars.EbtStats(out en, out enc, out ec, out ey, out er);
                    Debug.Log($"[EBT] n={en} netCruise={enc:F2} m/s | |vCom|={ec:F2} m/s | mean|ω|={ey:F3} rad/s | max|ω|/MaxOmega={er:F2} (must be <1 = drag-set; netCruise ~0.7 m/s per the eval = real swimming, not a circling artifact)");
                    if (smallWorld)
                    {
                        PredStats(out int nP, out float pS, out int nQ, out float qS, out int nL, out float mG);
                        Debug.Log($"[PRED] pred n={nP} netCruise={pS:F2} | prey n={nQ} netCruise={qS:F2} | speed-gap {(pS - qS):F2} m/s (+=pred faster) | locked {nL} meanGrip {mG:F2} | captures/8s {_capturesSinceLog}");
                        // [CONS] Task 4 conservation audit (observational, byte-neutral): huntTake is written ONLY inside the
                        // mean-field HUNT block, which MeanFieldHuntActive gates OFF under the committed config -> both huntTake
                        // copies must sum to ~0, so ResolveCaptures is the SOLE transfer. transferFrac<1 with bodyEnergyBlend=0
                        // => a capture yields <= prey.energy (no mint). All reads are log-only; no sim state is touched.
                        float mfHuntTake = 0f;
                        if (huntTake != null) for (int hi = 0; hi < huntTake.Length; hi++) mfHuntTake += huntTake[hi] + prevHuntTake[hi];
                        Debug.Log($"[CONS] meanfieldHuntTake {mfHuntTake:E2} (expect 0) | meanFieldActive {MeanFieldHuntActive(smallWorld, EncounterGain)} | captures/8s {_capturesSinceLog} | transferFrac {transferFrac:F2} bodyEnergyBlend {bodyEnergyBlend:F2} (frac<1 & blend=0 => yield<=prey.energy, conservative)");
                        _capturesSinceLog = 0;
                    }
                }
            }
        }

        // Near-field LOD: entities within nearRadius of the camera get a visible body that follows their
        // data record; it's despawned when they leave. Only the near handful exist as GameObjects --
        // everyone else stays pure data. (Kinematic avatars for now; real near-field physics is next.)
        void Update()
        {
            if (!seeded) return;
            if (viewer == null) { var cam = Camera.main; if (cam == null) return; viewer = cam.transform; }
            // SP1 W3: legacy near-field avatars only. Under smallWorld the physics is on e.body (StepBodies) and the
            // render is the separate near-camera overlay (Task 3) -- so the old Sync spawn/write-back must NOT run here
            // (it would clobber e.pos from an un-driven avatar).
            if (!smallWorld) _avatars.Sync(pop, viewer.position, nearRadius, maxAvatars, plankton);
            else _render.Sync(pop, viewer.position, nearRadius, maxRender);   // SP1 W3: near-camera render overlay (reads e.body, never writes -> sim determinism untouched)
            _inspector.Tick();
        }

        void OnGUI() => _inspector?.DrawGUI();


        int _planktonRow;
        public int fieldTickEvery = 3;   // the field grid updates in 1/fieldTickEvery row-slices per FixedUpdate (amortized -> no periodic ~10ms spike)
        // PASS-2 creature-slice machinery (mirrors the plankton-row slice above): process ~1/K of the
        // population per FixedUpdate with a K-scaled timestep, so the heavy move+feed+death pass amortizes.
        // K=1 (default) == today exactly: every creature processed every tick, cDt==dt, pWin==chance.
        int _creatureRow;
        public int creatureTickEvery = 1;   // K; default 1 == today exactly (byte-identical anchor)
        // Stage-2 deep-metabolism dials, forwarded to the (non-serialized) PlanktonField each tick so they're live-tunable.
        // All default 0 = deep production OFF = byte-identical. Ramp these to make non-photo microbes emerge in the deep.
        public float plkChemGain = 0f, plkHeteroGain = 0f, plkMetMaintCost = 0f;
        void FarTick(float dt)
        {
            if (plankton == null) return;   // resilient to editor domain-reloads that null non-serialized fields without re-running Start
            plankton.chemGain = plkChemGain; plankton.heteroGain = plkHeteroGain; plankton.metMaintCost = plkMetMaintCost;   // live-forward the deep dials
            if (atmo != null) plankton.SetSun(atmo.CurrentSeason, Daylight(atmo.timeOfDay));
            int rows = plankton.Rows, fte = Mathf.Max(1, fieldTickEvery), slice = Mathf.Max(1, rows / fte);
            int z1 = Mathf.Min(rows, _planktonRow + slice);
            plankton.TickRows(_planktonRow, z1, dt * fte);                 // each row ticked once per fieldTickEvery FixedUpdates -> same rate, no spike
            _planktonRow = (z1 >= rows) ? 0 : z1;
            if (_planktonRow == 0 && marineSnow != null)
            {
                marineSnow.Tick(dt * fte, ColumnSnowSource(), ColumnPlanktonStanding(), snowYield, lagTau, snowLagBlend);   // snow updates once per full grid sweep
                plankton.SetSnowColumn(ColumnSnow());   // READ-ONLY organic resource for the hetero allele (inert until heteroGain>0)
                // Animal-virus field advance: once per full sweep, same dt scale as marineSnow.Tick.
                // Gate: virulenceA=0 -> nothing runs (byte-neutral, no reads/writes that affect behavior).
                if (virulenceA > 0f) AdvanceAnimalVirus(dt * fte);
            }
            if (ventMat != null) ventMat.Tick(dt, (1f - ventDirectShare) * ventEnergy, ventMatYield);
            if (sumProx != null) for (int k = 0; k < sumProx.Length; k++) sumProx[k] = 0f;

            // PASS 1 -- rifters stake their vent (proximity-weighted flux). Drifters now compete by
            // DEPLETION (grazing the plankton down), so there is no O(N^2) shading pass.
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                float chemo0 = c.eff[F_Chemo];
                if (chemo0 <= 0.01f) { c.ventIdx = -1; continue; }   // only the chemosynthetic seek a vent
                c.ventIdx = (food != null) ? food.NearestVent(c.pos.x, c.pos.y, c.pos.z, out c.prox) : -1;   // which mat you're grazing
                if (c.ventIdx >= 0 && c.ventIdx < sumProx.Length) sumProx[c.ventIdx] += c.prox * c.area * chemo0;   // claims at this vent
            }

            // PASS 1b -- build the predation layers on the plankton grid: meat available + local hunting intensity
            if (preyMass != null)
            {
                System.Array.Clear(preyMass, 0, preyMass.Length);
                System.Array.Clear(predPressure, 0, predPressure.Length);
                // CONSERVED PREDATION: O(1) ref-swap so prev* hold LAST tick's snapshot + extraction; rebuild THIS tick's clean. Zero alloc. (predConserve=0 -> skipped -> byte-neutral.)
                bool conserve = predConserve > 0f && preyEnergy0 != null;
                if (conserve)
                {
                    var _t0 = prevPreyEnergy0; prevPreyEnergy0 = preyEnergy0; preyEnergy0 = _t0;
                    var _t1 = prevHuntTake;    prevHuntTake    = huntTake;    huntTake    = _t1;
                    System.Array.Clear(preyEnergy0, 0, preyEnergy0.Length);
                    System.Array.Clear(huntTake,    0, huntTake.Length);
                }
                // Animal-virus host accumulation: gated so virulenceA=0 is a complete no-op (byte-neutral).
                bool avActive = virulenceA > 0f;
                if (avActive)
                {
                    System.Array.Clear(avHostMass, 0, avHostMass.Length);
                    System.Array.Clear(avHostSum,  0, avHostSum.Length);
                }
                for (int i = 0; i < pop.Count; i++)
                {
                    var c = pop[i];
                    int cell = c.cellPre = plankton.CellOf(c.pos.x, c.pos.z);   // perf: store pre-move cell for PASS 1c reuse (same position, computed once)
                    preyMass[cell] += c.mass;
                    if (conserve)
                    {
                        preyEnergy0[cell] += c.energy;                 // THIS tick's prey-energy snapshot (becomes next tick's debit denominator)
                        float pe0 = prevPreyEnergy0[cell];            // LAST tick's snapshot (fully built -> stale -> weighted debit is order-independent)
                        if (pe0 > 1e-4f)
                            c.energy -= predConserve * prevHuntTake[cell] * (c.energy / pe0);   // each prey loses its energy-share of what hunters extracted last tick; shares sum to 1 over the cell -> total removed == predConserve*prevHuntTake[cell] (exact conservation). Drained-to-<=0 prey die via the EXISTING starvation path.
                    }
                    predPressure[cell] += c.carnivory * c.carnivory * (huntBase * LightAt(c.pos.y) + Perception(c) + electroKill * c.eff[F_Electro]) + huntAgility * c.agility;   // carnivory^2 (only committed carnivores hunt); huntBase floor now LIGHT-GATED so the innate hunt fails in the dark -> only smell/electro predators threaten prey in the deep -> the dark is a prey REFUGE. + A4 agility (huntAgility=0 -> identity)
                    // Fused host-identity accumulation (byte-neutral: only when avActive).
                    if (avActive)
                    {
                        FillL(_Lscratch, c);
                        avHostMass[cell] += c.mass;
                        int base8 = cell * AV_H;
                        for (int k = 0; k < AV_H; k++) avHostSum[base8 + k] += _Lscratch[k] * c.mass;
                    }
                }
            }

            // PASS 2 -- move (toward food) + feed + birth/death
            // AMORTIZED: process only the creatures in this tick's phase (~1/cK of the population) and run
            // their per-creature physics with a cK-scaled timestep (cDt), so the heavy pass spreads across cK
            // FixedUpdates. Stride-by-id (not a contiguous cursor) is swap-remove/Add-while-iterating safe.
            // cK=1 (default): cPhase=0, (c.id % 1)==0 for all -> nobody skipped, cDt==dt -> byte-identical to today.
            int cK = Mathf.Max(1, creatureTickEvery);
            int cPhase = _creatureRow % cK;
            float cDt = dt * cK;
            if (predConserve > 0f && preyEnergyPool != null)
                System.Array.Copy(preyEnergy0, preyEnergyPool, preyEnergyPool.Length);   // hunters eat from a fresh copy of THIS tick's prey-energy (PASS 1b built it above); extraction accumulates into huntTake, debited to prey NEXT tick in PASS 1b
            for (int i = pop.Count - 1; i >= 0; i--)
            {
                var c = pop[i];
                if (cK > 1 && (c.id % cK) != cPhase) continue;   // amortize: not this creature's tick -> it does nothing (NOT removed)
                if (!smallWorld && !_avatars.Has(c.id)) Move(c, cDt);   // SP1 W3: embodied creatures already moved via their own e.body (StepBodies, above); legacy far bodies move by gradient
                // audit #13: cache post-move cell + perception + acuity ONCE per creature (positions are now final for this tick)
                int cCell = plankton.CellOf(c.pos.x, c.pos.z);
                float cPerc = Perception(c);
                float cAcuity = c.carnivory * c.carnivory * (huntBase * LightAt(c.pos.y) + cPerc + electroKill * c.eff[F_Electro]);   // carnivory^2 + LIGHT-GATED huntBase floor (matches predPressure): the innate hunt fails in the dark, so the deep is a prey refuge; smell/electro still hunt there
                c.intakeThisTick = 0f;   // reset per-tick intake accumulator (Task 5 [CAP] log)
                if (c.inSrc != null) System.Array.Clear(c.inSrc, 0, c.inSrc.Length);   // OBSERVATION-ONLY: reset per-source intake (realized-diet instrumentation; byte-neutral)

                float fe = 1f + effBenefit * c.eff[F_Feed] + forageSense * cPerc;   // general feeding efficiency + FORAGE-BY-SENSE: sight/smell (cPerc) find + exploit richer food patches, so senses pay off for everyone who eats -- the base that bootstraps the whole sensory arms race
                float herb = 1f - c.carnivory * c.carnivory;  // sub-linear: low carnivory barely cuts grazing; full carnivore still forfeits it
                float chemo = c.eff[F_Chemo];
                float micro = Microbivory(c);   // plankton-grazing weight: F_Photo + deepGraze*F_Detritus (deep guild eats co-located microbes via THIS branch); == feed/claim pass expression
                float feedArea = Mathf.Clamp(c.mouth / mouthRef, 0f, mouthCapMax);   // feeding scales with MOUTH gape, not skin -> no mouth, no food

                // PLANKTON-GRAZING base -- graze the plankton band at your depth, gated by microbivory (photo + deep).
                // Surface phototrophs graze the sunlit bloom (micro~F_Photo); a deep F_Detritus grazer eats emergent
                // deep microbes through the SAME path (no new branch). Inert in the deep today (deep density ~0).
                if (micro > 0.01f)
                {
                    int pband = plankton.BandOf(seaY - c.pos.y);   // graze the plankton band nearest your depth
                    float dens = plankton.DensityAt(c.pos.x, c.pos.z, pband);
                    float palat = Palatability(Mathf.Clamp01(c.eff[F_Crack]), Mathf.Clamp01(c.eff[F_Detox]),
                                               plankton.ToughAt(c.pos.x, c.pos.z, pband), plankton.ToxicAt(c.pos.x, c.pos.z, pband));
                    // FUNCTIONAL-RESPONSE FEEDING (2026-07-03): one coupled, form-derived, saturating act. `capacity` is the
                    // grazer's form (gape x grazing-weight x herbivory); intake follows Holling type II on the STANDING
                    // density (encounter-limited when plankton is sparse, gut-throughput-limited when dense); the SAME
                    // biomass both leaves the field (depleted below) and converts to energy at the caloric density
                    // (grazeRate), assimilated at assim<1. Replaces the two-independent-knobs feeding (energy grazeRate vs
                    // depletion grazeImpact) whose arbitrary tiny depletion let one patch support ~8000 nibblers, AND the
                    // flux-only attempt that starved founders on a capped field. No refuge hack -- the half-saturation makes
                    // intake -> 0 as density -> 0, so the field self-limits.
                    float capacity = micro * feedArea * herb;                  // form-derived feeding capacity (filtration surface x grazing weight x herbivory)
                    // INTAKE (energy): the grazer filters the local plankton CONCENTRATION, gut-limited (Holling type II).
                    // Intensive / per-individual -- `dens` is a concentration, so intake is NOT divided among grazers (no 1/N).
                    float ingest = grazeMaxIngest * capacity * dens / (dens + grazeHalfSat) * cDt;
                    float photoIntake = assimGraze * grazeRate * palat * ingest;   // energy = assim x caloric density x filtered biomass x digestibility
                    c.energy += photoIntake;
                    c.intakeThisTick += photoIntake;
                    // OBSERVATION-ONLY (byte-neutral): split photoIntake into surface-plankton vs deep-microbe by the
                    // same photic share the fecal pump uses (c.eff[F_Photo]/micro). micro is in scope (declared above).
                    float surfShare = c.eff[F_Photo] / Mathf.Max(1e-4f, micro);
                    c.inSrc[(int)Src.Photo]       += photoIntake * surfShare;
                    c.inSrc[(int)Src.DeepMicrobe] += photoIntake * (1f - surfShare);
                    // fecal pump scaled by the PHOTIC share so a pure surface phototroph egests as before, but a deep
                    // microbe-grazer (F_Detritus-driven micro) mints ~0 fresh snow -> no sun-independent snow runaway.
                    if (marineSnow != null && fecalToSnow > 0f) marineSnow.Produce(c.pos.x, c.pos.z, PhotoEgest(photoIntake, fecalToSnow, assimGraze, ingest, egestCouple) * (c.eff[F_Photo] / Mathf.Max(1e-4f, micro)));   // fecal pump (Task 15): egestCouple=0 -> today's lossy energy-fraction (byte-identical); ramped -> faithful (1-assimGraze)*ingest biomass. Photic-share factor unchanged.
                    // DEPLETION (concentration): the grazer clears only a small VOLUME of the ~375m cell -> it removes a
                    // small FRACTION (grazeDeplete) of the concentration. One grazer can't strip the cell; N grazers
                    // collectively draw it down (emergent regulation); depletion is proportional to ingest and to dens, so
                    // it vanishes as dens -> 0 and the cell is never stripped to zero. NOT a mint (energy is from the
                    // absolute biomass filtered; the concentration barely moves per grazer).
                    // Task 2: grazeStockCouple=0 -> GrazeDepleteFrac==grazeDeplete -> byte-identical. Ramped toward 1,
                    // the field loses the FULL ingested biomass, matching the energy banked above (conservation).
                    plankton.Deplete(c.pos.x, c.pos.z, pband, GrazeDepleteFrac(grazeDeplete, grazeStockCouple) * ingest);
                }
                // PASSIVE FILTER-INTAKE (SP1 Wave 2) -- ambient plankton filtered by propArea, independent of mouth
                // gape and travel. Default filterGain=0 -> this block does not execute (byte-identical). When ramped,
                // it depletes the plankton it filters (conservation) and can never draw below the refuge.
                if (filterGain > 0f && c.propArea > 0f)
                {
                    int fband = plankton.BandOf(seaY - c.pos.y);
                    float fgrazeable = Mathf.Max(0f, plankton.DensityAt(c.pos.x, c.pos.z, fband) - planktonRefuge);
                    // Clamp to the grazeable stock so credited energy == depleted stock EXACTLY, at any filterGain
                    // (else a large gain could credit more than the cell holds while Deplete floors at 0 -> free energy).
                    float filterIntake = Mathf.Min(FilterIntake(fgrazeable, c.propArea, filterGain, cDt), fgrazeable);
                    if (filterIntake > 0f)
                    {
                        c.energy += filterIntake;
                        c.intakeThisTick += filterIntake;
                        c.inSrc[(int)Src.Photo] += filterIntake;   // OBSERVATION-ONLY: filtered plankton = photic source
                        plankton.Deplete(c.pos.x, c.pos.z, fband, filterIntake);   // conservation: remove filtered stock
                    }
                }
                // CHEMOSYNTHETIC base -- rifters at vents eat two ways: (1) Src.Bacteria = graze the standing
                // bacterial mat (chemoautotroph producer the vent regrows from its mat-flux share); (2) Src.Chemo =
                // direct symbiotic chemosynthesis (host endosymbionts drawing the direct-flux share, no mat needed).
                // Mat evolves armor + toxin, so rifters need crack/detox. The finite vent flux is split: mat gets
                // (1-ventDirectShare)*ventEnergy, direct symbiosis gets ventDirectShare*ventEnergy.
                if (chemo > 0.01f && c.ventIdx >= 0 && ventMat != null && sumProx[c.ventIdx] > 1e-4f)
                {
                    int v = c.ventIdx;
                    float B = ventMat.BiomassAt(v);
                    float palat = Palatability(Mathf.Clamp01(c.eff[F_Crack]), Mathf.Clamp01(c.eff[F_Detox]),
                                               ventMat.ToughAt(v), ventMat.ToxicAt(v));
                    float share = (c.prox * c.area * chemo) / sumProx[v];   // the mat's yield is SPLIT among its grazers -> smooth density-dependence, no boom-bust
                    // Task 3: ventFluxCouple=0 -> ChemoIntake == today's ventGrazeRate*B*share*palat*fe*herb*cDt
                    // (byte-identical). Ramped toward 1, energy is bounded by assimChemo*ventCaloric*(biomass removed).
                    float chemoIntake = ChemoIntake(ventGrazeRate, B, share, palat, fe, herb, cDt, assimChemo, ventCaloric, ventGrazeImpact, ventFluxCouple);
                    c.energy += chemoIntake;
                    c.intakeThisTick += chemoIntake;
                    c.inSrc[(int)Src.Bacteria] += chemoIntake;   // OBSERVATION-ONLY: mat-grazing = eating bacteria (Src.Bacteria)
                    if (marineSnow != null && fecalToSnow > 0f) marineSnow.Produce(c.pos.x, c.pos.z, ChemoEgest(chemoIntake, fecalToSnow, assimChemo, ventGrazeImpact * B * share * palat * cDt, egestCouple) * ventFecalSnowGain);   // fecal pump (Task 15 composed with Task 4b): egestCouple=0 -> today's chemoIntake*fecalToSnow*ventFecalSnowGain (byte-identical). Ramped -> (1-assimChemo)*removed, where removed == the mat-Deplete arg below.
                    ventMat.Deplete(v, ventGrazeImpact * B * share * palat * cDt);
                    // Direct symbiotic chemosynthesis: creature hosts endosymbionts drawing its proximity share of
                    // the vent's direct-flux allocation. ventDirectShare=0 (default) -> no energy added (safe default).
                    // Finite flux split by proximity -> density-dependent, no boom. Ramp ventDirectShare live.
                    if (ventDirectShare > 0f)
                    {
                        float directFluxPerVent = ventDirectShare * ventEnergy;
                        float chemoSym = directFluxPerVent * share * cDt;
                        c.energy += chemoSym;
                        c.intakeThisTick += chemoSym;
                        c.inSrc[(int)Src.Chemo] += chemoSym;   // OBSERVATION-ONLY: direct symbiosis (Src.Chemo)
                    }
                }
                // DETRITAL base -- graze marine snow. It rains everywhere but is the deep's resource: the
                // gate makes detritivory pay off below the photic zone, where there's no sunlight to compete.
                float detr = c.eff[F_Detritus];
                if (detr > 0.01f && marineSnow != null)
                {
                    float snow = marineSnow.ConcentrationAt(c.pos.x, c.pos.z);
                    float dark = Mathf.Clamp01((seaY - c.pos.y) / lightDepth);   // 0 surface .. 1 in the dark
                    float gate = 0.25f + 0.75f * dark;
                    // FUNCTIONAL-RESPONSE FEEDING (2026-07-03): detritivory mirrors plankton grazing -- one coupled,
                    // form-derived, saturating act on the standing snow, dark-gated (detritus pays off below the photic
                    // zone). The SAME biomass is depleted and converted to energy at the caloric density (snowGrazeRate),
                    // assimilated at assim<1.
                    float snowCapacity = detr * feedArea * herb;               // form-derived feeding capacity
                    // INTAKE (energy): filter the local marine-snow CONCENTRATION, gut-limited (Holling), dark-gated. Per-individual.
                    float snowIngest = snowMaxIngest * snowCapacity * gate * snow / (snow + snowHalfSat) * cDt;
                    float snowIntake = assimSnow * snowGrazeRate * snowIngest;   // energy = assim x caloric density x filtered biomass
                    c.energy += snowIntake;
                    c.intakeThisTick += snowIntake;
                    c.inSrc[(int)Src.Snow] += snowIntake;   // OBSERVATION-ONLY (byte-neutral)
                    // DEPLETION (concentration): clears a small VOLUME -> removes a small FRACTION; one grazer can't strip
                    // the cell, N grazers collectively draw it down, depletion vanishes as snow -> 0. Same as plankton.
                    marineSnow.Deplete(c.pos.x, c.pos.z, snowDeplete * snowIngest);
                }

                // HUNT: a carnivore eats meat from its cell, competing with the other hunters there.
                if (c.carnivory > 0.01f && preyMass != null && MeanFieldHuntActive(smallWorld, EncounterGain))   // SP3: capture-on-contact replaces the free-mint bite under EncounterGain>0 (Task 4: gate extracted, byte-identical)
                {
                    float avail = preyMass[cCell];   // cCell/cAcuity cached post-Move (audit #13)
                    float huntStr = cAcuity + huntAgility * c.agility;   // A4: agile predators hunt better (huntAgility=0 → huntStr==cAcuity, identity)
                    float bite = huntStr * predGain * (avail / (avail + 4f)) * cDt;    // UNCHANGED intake math + type-II saturation
                    if (predConserve > 0f && preyEnergyPool != null)
                    {
                        float pool = preyEnergyPool[cCell];
                        float take = Mathf.Min(bite, pool);                              // meat is FINITE: can't eat more energy than the cell's prey hold (shared depleting pool)
                        float gain = predConserve * take + (1f - predConserve) * bite;   // ramp: conserved fraction from real prey + legacy free remainder (predConserve=0 -> exactly +bite)
                        c.energy += gain;
                        c.intakeThisTick += gain;
                        c.inSrc[(int)Src.Hunt] += gain;   // OBSERVATION-ONLY
                        preyEnergyPool[cCell] = pool - take;
                        huntTake[cCell] += predConserve * take;   // energy actually pulled OUT of prey this tick (debited back next tick in PASS 1b)
                    }
                    else
                    {
                        c.energy += bite;
                        c.intakeThisTick += bite;
                        c.inSrc[(int)Src.Hunt] += bite;   // OBSERVATION-ONLY (byte-neutral)
                    }
                    preyMass[cCell] = Mathf.Max(0f, avail - bite);                    // UNCHANGED scratch decrement -> hunter-vs-hunter preyMass competition + PreyAt sensing identical to today
                }

                float invest = c.invSum;   // perf: == InvestSum(c.eff); eff is immutable post-birth, cached in ResetEnt
                float metBase = MetBaseFloored(c.eff[F_Met], metBaseFloor);                      // metabolic efficiency lowers the burn (floored at metBaseFloor, Task 11)
                float pressure = Mathf.Clamp01((seaY - c.pos.y) / pressDepth);                    // deep water crushes
                float pressTax = 1f + pressPenalty * Mathf.Max(0f, pressure - Mathf.Clamp01(c.eff[F_Press]));   // pay until you tolerate the depth
                float carnCost = CarnCost(c.carnivory, carnUpkeep, carnCostLinearBlend);   // Task 12: quadratic (blend 0, byte-identical) -> linear (blend 1) carnivory upkeep; feeds BOTH burn branches
                // (Task 7) The A2 niche-gated dragTax proxy is retired: it was computed here but consumed ONLY by the
                // LocoCostGain==0 else-branch, which is inert in the committed scene (LocoCostGain=0.05 -> the honest
                // physical-debit if-branch runs). Removed at the source so a future LocoCostGain=0 cannot resurrect a
                // non-unity dragTax (swimCostK=0.3 would make it != 1). The SP2 live loco debit is the cost path now.
                // ENERGY-ANCHOR HARD BRANCH (Phase 0). LocoCostGain default 0 -> the byte-identical live path.
                float burn;
                if (LocoCostGain > 0f)
                {
                    // Physical locomotion debit replaces the proxy dragTax cost, ramped by LocoCostGain.
                    // ΔE_loco = COT_eval·mBodyEval·|Δpos| / N (SI MechWork Joules, density gene cancels; /N -> sim-energy),
                    // sessile/gait-gated like the proxy. Every eval-derived value is sanitized to finite before use;
                    // a species with no cached SwimPerf yet contributes ΔE_loco = 0. NOTE: ΔE_loco is computed ONLY on
                    // this branch -- a non-swimmer's ΔE_loco can be Inf and Lerp(x, Inf, 0) would be NaN.
                    float burnBase = metabolicRate * BasalMass(c.mass, kleiberRefMass, kleiberExp) * (metBase + effUpkeep * invest) * pressTax * carnCost * cDt;   // burn WITHOUT the dragTax factor (Kleiber mass exponent, Task 13)
                    float dELoco = 0f;
                    if (c.body != null)
                    {
                        // EMBODIED (smallWorld): debit the body's REAL integrated mechanical work this tick. LiveWork is
                        // SI Joules (pWake + wDrag, RhoWater=1000) and DRIFT-FREE (AddWorldDrift does no work) -> no
                        // CurrentVel subtraction, no species cache. Increment only (LiveWork is monotone), sanitized finite.
                        float wLive = c.body.WorkDone;
                        float dW = wLive - c.workPrev;
                        c.workPrev = wLive;
                        if (dW > 0f)
                        {
                            dELoco = LocoDebit(dW, SimUnits.EtaMuscle, metabolicRate);
                            if (float.IsNaN(dELoco) || float.IsInfinity(dELoco)) dELoco = 0f;
                            float basalLive = metabolicRate * c.mass;
                            if (basalLive > 1e-6f) { _locoRealRatioSum += (dELoco / cDt) / basalLive; _locoRealCount++; }
                        }
                    }
                    else
                    {
                        // LEGACY (non-smallWorld far body, no live Sim): the pre-embodiment species-cache path.
                        // COT_eval·mBodyEval·|Δpos_water| / N -- charged on motion RELATIVE TO THE LOCAL WATER (drift
                        // does zero hydrodynamic work) so a pure drifter pays ~0. Retired when the far tier is deleted.
                        int serial = _taxonomy.SerialOf(c.plan);
                        if (serial >= 0 && _swimCache.TryGetPerf(serial, out var perf))
                        {
                            Vector3 swimDelta = (c.pos - c.posLoco) - CurrentVel(c.pos) * cDt;
                            float dist = swimDelta.magnitude;
                            float work = perf.costOfTransport * c.mBodyEval * dist;   // SI mechanical work [J] (abstract density cancels)
                            dELoco = LocoDebit(work, SimUnits.EtaMuscle, metabolicRate);               // -> sim-energy
                            if (float.IsNaN(dELoco) || float.IsInfinity(dELoco)) dELoco = 0f;   // sanitize eval-derived value
                            float basalPerSec = metabolicRate * c.mass;
                            if (basalPerSec > 1e-6f) { _locoRealRatioSum += (dELoco / cDt) / basalPerSec; _locoRealCount++; }
                        }
                    }
                    float burnLoco = burnBase + dELoco * SessileGate(c);
                    // SP2 HONEST-COST STRUCTURE (2026-07-02): Lerp from burnBase (NO loco cost) toward the REAL
                    // mechanical-work cost -- NOT from the old proxy burnDrag. So LocoCostGain is a clean scale on the
                    // honest live-ledger cost dELoco: an efficient gait (low WorkDone) pays proportionally less, a
                    // wasteful thrash pays more -> selection can drive mean COT DOWN over generations. The proxy dragTax
                    // (which over-charged idle drifters -- the unfaithful term SP2 replaces) is gone from the cost path.
                    burn = Mathf.Lerp(burnBase, burnLoco, LocoCostGain);
                }
                else
                {
                    // HARD BRANCH gain 0 (legacy; INERT in the committed scene where LocoCostGain=0.05). Burn WITHOUT the
                    // retired dragTax proxy (Task 7) -- if gain is ever set to 0, loco cost is simply absent here.
                    burn = metabolicRate * BasalMass(c.mass, kleiberRefMass, kleiberExp) * (metBase + effUpkeep * invest) * pressTax * carnCost * cDt;
                    // [LOCO] REALIZED-cost census (OBSERVATIONAL). gain==0 so the burn above is byte-identical and we
                    // CHARGE NOTHING here. When logLoco is on, compute the SAME un-scaled water-relative dELoco the
                    // gain>0 path would and fold its loco/basal into the window accumulator -- to populate the [LOCO]
                    // log ONLY, never debited to energy. Gated on logLoco so the golden default (logLoco=false) path
                    // never runs this and stays byte-for-byte identical.
                    if (logLoco)
                    {
                        int serialLog = _taxonomy.SerialOf(c.plan);
                        if (serialLog >= 0 && _swimCache.TryGetPerf(serialLog, out var perfLog))
                        {
                            Vector3 swimDeltaLog = (c.pos - c.posLoco) - CurrentVel(c.pos) * cDt;   // same water-relative delta as the gain>0 path
                            float workLog = perfLog.costOfTransport * c.mBodyEval * swimDeltaLog.magnitude;
                            float dELocoLog = LocoDebit(workLog, SimUnits.EtaMuscle, metabolicRate);
                            if (float.IsNaN(dELocoLog) || float.IsInfinity(dELocoLog)) dELocoLog = 0f;
                            float basalPerSecLog = metabolicRate * c.mass;
                            if (basalPerSecLog > 1e-6f) { _locoRealRatioSum += (dELocoLog / cDt) / basalPerSecLog; _locoRealCount++; }
                        }
                    }
                }
                // Advance the realized-displacement reference to THIS tick's final pos (cheap Vector3 copy; runs every
                // tick for every processed creature, AFTER the gain>0 branch read it above). Written by everyone but
                // READ only on LocoCostGain>0 -> byte-identical at the gain-0 default. Decoupled from the swim-cache
                // hit so dist is always exactly one tick of movement (no spawn-to-first-hit jump when gain is raised).
                c.posLoco = c.pos;
                // Aerobic-scope ceiling (Task 11): cap the FINAL burn (basal + loco) here, AFTER the if/else, so it
                // governs BOTH the live LocoCostGain Lerp branch and the inert else branch. Default 0 -> unchanged.
                burn = AerobicCeil(burn, aerobicScopeMax, metabolicRate, c.mass, cDt);
                c.burnThisTick = burn;
                c.energy -= burn;
                if (c.energy > energyCap) c.energy = energyCap;

                if (c.energy <= 0f || float.IsNaN(c.energy) || float.IsInfinity(c.energy)) { SinkCorpse(c, 1f); RecordDeath(c, 0); Reap(c); pop[i] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); continue; }

                // PRESSURE IS DANGEROUS BOTH WAYS. Too deep -> the hull is CRUSHED. Too shallow for a
                // deep-adapted body -> it DECOMPRESSES (gas expands, deep-tuned tissues fail). The body is
                // only safe in the pressure band its tolerance + density fit, so the deep is a commitment,
                // not a day trip. Gas-light bodies are fragile at BOTH extremes; dense bodies resist both.
                float tol = Mathf.Clamp01(c.eff[F_Press]);
                float densAdj = densityCrushScale * (c.density - neutralDensity);
                float crush = (pressure - tol) - densAdj - crushMargin;    // sank below tolerance
                float decomp = (tol - pressure) - densAdj - crushMargin;   // rose above the adapted band
                float damage = Mathf.Max(0f, crush) + Mathf.Max(0f, decomp);
                if (damage > 0f) c.integrity -= crushRate * damage * cDt;
                else if (c.integrity < 1f) c.integrity += crushHeal * cDt;
                if (c.integrity <= 0f) { SinkCorpse(c, 1f); RecordDeath(c, 2); Reap(c); pop[i] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); continue; }

                // PREDATION DEATH: the other hunters in this cell thin the prey; size (a big body) is the defense.
                if (predPressure != null && !(smallWorld && EncounterGain > 0f))   // SP3: capture-on-contact replaces the mean-field mortality roll under EncounterGain>0 (gate-0 preserves the rng draw position)
                {
                    float others = predPressure[cCell] - cAcuity;   // cCell/cAcuity cached post-Move (audit #13); you don't fall to your own jaws
                    // ATTACK vs DEFENCE: hunting pressure here vs how well this body resists. Mass is a BIG defence
                    // (a predator can still take larger prey under heavy pressure, but rarely) and the lateral line
                    // lets you feel the strike and dodge -> predators concentrate on the poorly-defended (small,
                    // senseless), and same-size / same-species predation is uncommon because grown bodies defend well.
                    // A3 two-strategy escape: armored (bulk) OR fast (agile) -- both are viable body plans.
                    // escapeAgility=0 → (1+0*agility)=1 → factor collapses → byte-identical to pre-Task-12 defense.
                    float defense = (1f + sizeDefense * c.bulk) * (1f + escapeAgility * c.agility);   // size defense × agility escape (escapeAgility=0 → identity)
                    float othersSat = Mathf.Max(0f, others) / (Mathf.Max(0f, others) + predHalf);   // saturate hunting pressure (type-II): mortality stops growing without bound as predators pile up, matching the saturating bite intake -> no over-predation crash
                    float risk = othersSat * predLethality * (1f + predConserve * predKillBoost) * cDt / defense;   // predKillBoost ramps lethality UP so crowds become LETHAL; predKillBoost=0 (default) -> x1 -> byte-identical kill rate
                    float alert = lateralEvade * c.eff[F_Lateral] + senseEvade * cPerc;   // DETECT the predator: lateral line feels the strike (short range) + sight/smell see/smell it coming (long range, cPerc -- same Perception that lets hunters find prey). Senses pay off for prey too.
                    risk *= 1f - Mathf.Clamp01(alert);
                    if (risk > 0f && rng.NextDouble() < risk) { if (_avatars.Has(c.id)) _avatars.HuntFlashAt(c.pos); SinkCorpse(c, 0.3f); RecordDeath(c, 1); Reap(c); pop[i] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); continue; }
                }

                // LYSIS: animal-virus kill-the-winner. virulenceA=0 outer gate -> rng never drawn -> byte-identical.
                // Inner lysisRisk>0 guard additionally short-circuits rng when match/load/hostM are all zero.
                if (virulenceA > 0f)
                {
                    FillL(_Lscratch, c);
                    float match  = Mathf.Pow(Mathf.Max(0f, Cosine(avKey, cCell * AV_H, _Lscratch, AV_H)), lysisP);
                    float load   = avLoad[cCell]; float hostM = avHostMass[cCell];
                    float resist = Mathf.Clamp01(c.eff[F_Immune]);
                    float lysisRisk = virulenceA * match * (load / (load + avHalf)) * (hostM / (hostM + avDensHalf)) * (1f - resist) * cDt;
                    if (lysisRisk > 0f && rng.NextDouble() < lysisRisk)
                    {
                        SinkCorpse(c, 1f); RecordDeath(c, 4); avLysisAcc[cCell] += match * c.mass;
                        Reap(c); pop[i] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); continue;
                    }
                }

                // SENESCENCE -- past maturity, a small RISING per-tick death hazard (density-INDEPENDENT turnover;
                // the shared-flux K is still the primary bound). cause 3 = old age.
                // senesceRate=0 guard: skips the block entirely (no rng draw) -> byte-identical behavior at default.
                if (senesceRate > 0f)
                {
                    float ageOver = (Time.time - c.bornTime) - matureAge;
                    if (ageOver > 0f && rng.NextDouble() < senesceRate * ageOver * cDt)
                    { SinkCorpse(c, 1f); RecordDeath(c, 3); Reap(c); pop[i] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); continue; }
                }

                // density-dependent: reproduction chance falls to 0 as pop -> carryingCap, so births can't outrun the cap however weak predation is (route-independent brake)
                // kBlend=0 → flat (today's behavior); kBlend=1 → pure-energetic (no density brake beyond hard maxCount ceiling)
                // Leg B (Task 13): accumulate raw fitness for meanRawFit BEFORE the energy/maxCount gate,
                // so every living creature contributes (not just those with energy to reproduce).
                // raw_i accumulation runs at strength=0 but feeds only meanRawFit (→ formFit=1 at strength=0 → no effect).
                {
                    int troph13 = c.troph;   // perf: == TrophyOf(c); eff immutable post-birth, cached in ResetEnt
                    int carnBand13 = c.carnivory > 0.5f ? 1 : 0;
                    int nicheRow13 = troph13 * 2 + carnBand13;
                    float misfit13 = MorphoDistance(c, nicheRow13);
                    float raw_i13 = Mathf.Exp(-misfit13 / Mathf.Max(sigma, 1e-3f));
                    rawFitSum += raw_i13; rawFitCount++;
                    if (c.energy >= reproEnergy && pop.Count < maxCount)
                    {
                        // PER-GUILD brake: each trophy guild is bounded by its OWN share of carryingCap, not one global cap,
                        // so drifters filling the plankton niche can't starve rifters/snow-eaters of reproduction slots.
                        float guildCap = (nicheCapFrac != null && troph13 < nicheCapFrac.Length)
                            ? Mathf.Max(1f, carryingCap * nicheCapFrac[troph13]) : carryingCap;
                        float guildPop = (nichePop != null && troph13 < nichePop.Length) ? nichePop[troph13] : pop.Count;
                        float flat = Mathf.Lerp(1f, Mathf.Clamp01(1f - guildPop / guildCap), densityBrake);   // densityBrake=0 -> flat=1 -> NO artificial brake (food/energy-gated only); =1 -> full per-guild brake
                        // formFit: mean-normalized Gaussian niche fitness, clamped and lerped by strength.
                        // At strength=0: Lerp(1, *, 0) = 1 → chance is EXACTLY Lerp(flat,1,kBlend) → byte-identical to Task-4 gate.
                        float formFit13 = Mathf.Clamp(raw_i13 / Mathf.Max(meanRawFit, 1e-4f), 0.5f, 1.5f);
                        formFit13 = Mathf.Lerp(1f, formFit13, formSelectionStrength);   // == 1 at strength=0 → IDENTITY
                        bool floorOK13 = nichePop != null && nichePop[troph13] > nicheRecoveryFloor;
                        float chance = flat * (floorOK13 ? formFit13 : 1f);   // density brake RE-ARMED: always apply flat=1-pop/carryingCap (decoupled from kBlend, which still governs only the per-cell flux INTAKE split). A global pop governor the per-cell flux gate lacks -> pop plateaus below maxCount instead of slamming it.
                        // AMORTIZED birth gate: `chance` is a per-TICK probability, but a sliced creature is evaluated
                        // only 1/cK as often. Convert to the window-equivalent probability over cK ticks so the birth
                        // rate is unchanged. cK<=1 -> pWin == chance EXACTLY (no Pow) -> byte-identical at default.
                        float pWin = (cK <= 1) ? chance : 1f - Mathf.Pow(1f - chance, cK);
                        if (rng.NextDouble() < pWin) Reproduce(c);
                    }
                }
            }
            // AMORTIZED: advance to the next phase so successive FixedUpdates sweep all cK id-classes in turn.
            // cK=1 -> (0+1)%1 == 0 -> _creatureRow stays 0 -> no observable state change vs today.
            _creatureRow = (cPhase + 1) % cK;
        }

        // The ocean current as a world-space drift velocity at a position -- carries the near-field bodies (passive drift).
        // Depth-stratified: wind-driven gyres at the surface, a slow thermohaline conveyor toward the equator down deep.
        Vector3 CurrentVel(Vector3 pos)
        {
            if (!fieldReady || field == null) return Vector3.zero;
            Vector2 sc = field.CurrentAt(pos.x, pos.z);
            Vector3 surf = new Vector3(sc.x, 0f, sc.y) * currentSpeed;        // surface: wind gyres
            var cfg = sampler.Settings;                                       // deep: thermohaline return flow toward the warm equator,
            float latA = (pos.z - cfg.equatorZ) / Mathf.Max(cfg.poleDistance, 1f) * 1.5707963f;   // driven by the pole-to-equator temperature gradient
            Vector3 deep = new Vector3(0f, 0f, -Mathf.Sign(pos.z - cfg.equatorZ) * Mathf.Abs(Mathf.Sin(latA))) * deepSpeed;
            float t = Mathf.Clamp01((seaY - pos.y) / Mathf.Max(deepBlend, 1f));   // 0 at the surface -> 1 in the deep
            return Vector3.Lerp(surf, deep, t);
        }

        // --- IAvatarHost: the near-field bodies read navigation + sea level through this seam ---
        Vector3 IAvatarHost.FoodHeading(Ent e) => FoodHeading(e);
        Vector3 IAvatarHost.FoodHeadingFixed(Ent e) => FoodHeadingFixed(e);
        Vector3 IAvatarHost.CurrentVel(Vector3 pos) => CurrentVel(pos);
        float IAvatarHost.SeaY => seaY;

        // --- IWarpHost: the Warper reads population + naming + nearRadius through this seam ---
        List<Ent> IWarpHost.Pop => pop;
        float IWarpHost.NearRadius { get => nearRadius; set => nearRadius = value; }
        string IWarpHost.FullNameOf(Ent e) => FullNameOf(e);
        string IWarpHost.GenusNameOf(Ent e) => GenusNameOf(e);
        bool IWarpHost.TryPlantStandPoint(string name, out Vector3 standPos, out int band)
        {
            standPos = default; band = 0;
            var cache = PlantCensusCached;
            if (cache == null) return false;
            foreach (var ps in cache)
                if (ps.name == name)
                {
                    Vector2 xz = plankton.CellCenter(ps.cell);
                    standPos = new Vector3(xz.x, seaY - 8f, xz.y);   // just under the surface above the plant cell
                    band = ps.band;
                    return true;
                }
            return false;
        }

        // --- IInspectorHost: the on-screen inspector reads population + viewer + naming through this seam ---
        List<Ent> IInspectorHost.Pop => pop;
        Transform IInspectorHost.Viewer => viewer;
        float IInspectorHost.NearRadius => nearRadius;
        float IInspectorHost.PickRadius => pickRadius;
        // Embodiment: pick/highlight against the near-camera render rigs (no legacy avatars under smallWorld).
        bool IInspectorHost.HasAvatar(int id) => smallWorld ? _render.Has(id) : _avatars.Has(id);
        void IInspectorHost.SetHighlight(int id) { if (smallWorld) _render.SetHighlight(id); else _avatars.SetHighlight(id); }
        string IInspectorHost.FullNameOf(Ent e) => FullNameOf(e);
        string IInspectorHost.SeesBy(Ent e) => SeesBy(e);

        // --- IColonyView: the read-only window ColonyAnalytics reads colony state through ---
        int IColonyView.PopCount => pop.Count;
        float IColonyView.BirthRateInterval => birthRateInterval;
        float IColonyView.BirthSpikeFactor => birthSpikeFactor;
        float IColonyView.BirthSpikeFloor => birthSpikeFloor;
        bool IColonyView.BirthRateLog => birthRateLog;
        float IColonyView.WorldDays => atmo != null ? atmo.WorldDays : 0f;
        bool IColonyView.AnalyticsWanted => AnalyticsWanted;
        bool IColonyView.AlwaysScan => alwaysScanAnalytics;
        float IColonyView.LifeBucketSeconds => LifeBucketSeconds;

        // --- read-only Ent/census seam (SP2.4): the analytics unit reads Ents + taxonomy + plankton through here ---
        int IColonyView.EntCount => pop.Count;
        EntView IColonyView.ViewAt(int i) => new EntView(pop[i]);
        string IColonyView.GenusOf(int plan) => _taxonomy.GenusOf(plan);
        string IColonyView.SpeciesEpithetOf(int plan) => _taxonomy.SpeciesEpithetOf(plan);
        bool   IColonyView.EstablishedOf(int plan) => _taxonomy.EstablishedOf(plan);
        int    IColonyView.PlanktonBands => plankton != null ? plankton.Bands : 0;
        int    IColonyView.PlanktonCells => plankton != null ? plankton.Cells : 0;
        bool   IColonyView.PlanktonIsOcean(int ci) => plankton.IsOcean(ci);
        Vector2 IColonyView.PlanktonCellCenter(int ci) => plankton.CellCenter(ci);
        float[] IColonyView.PlanktonStrainEffCopy(int ci, int band) => plankton.StrainEffCopy(ci, band);
        float   IColonyView.PlanktonDensityAt(float x, float y, int band) => plankton.DensityAt(x, y, band);

        // --- scan gateway seam (SP2.5): geometry + live morph dials + the 7 sim death/birth totals
        // (these stay sim-owned; the analytics scan reads them through here) + binomial + plant bands ---
        float IColonyView.SeaY           => seaY;
        float IColonyView.MouthRef       => mouthRef;
        float IColonyView.MouthCapMax    => mouthCapMax;
        float IColonyView.EffBenefit     => effBenefit;
        float IColonyView.SizeDefense    => sizeDefense;
        float IColonyView.NeutralDensity => neutralDensity;
        float IColonyView.BuoyancyForce  => buoyancyForce;
        float IColonyView.MetabolicRate  => metabolicRate;
        float IColonyView.DriftSpeed     => driftSpeed;
        float IColonyView.SpeedCeil      => speedCeil;
        int IColonyView.BornTotal      => bornTotal;
        int IColonyView.DiedTotal      => diedTotal;
        int IColonyView.StarvedTotal   => starvedTotal;
        int IColonyView.PredDiedTotal  => predDiedTotal;
        int IColonyView.CrushDiedTotal => crushDiedTotal;
        int IColonyView.AgeDiedTotal   => ageDiedTotal;
        int IColonyView.LysisDiedTotal => lysisDiedTotal;
        string IColonyView.BinomialOf(int plan) => _taxonomy.BinomialOf(plan);
        PlanktonField.BandStats[] IColonyView.PlanktonPerBand() => plankton != null ? plankton.PerBand() : null;

        // The horizontal heading toward food: a chemotroph aims at its vent, everyone else climbs the
        // plankton (or prey) gradient by probing the four neighbours, nudged by the current. Used both to
        // step the far-field data AND to steer the near-field bodies -- this is the navigation, not the engine.
        // Separate RNG for the proportional hunt-vs-graze heading choice, so it does NOT consume the
        // shared `rng` stream that drives seeded selection/mutation (preserves that draw order).
        System.Random navRng = new System.Random(99173);
        System.Random ebtNavRng = new System.Random(99174);   // DEDICATED EBT-body navigation stream: drawn on the fixed
                                                               // step by FoodHeadingFixed, so embodiment never perturbs the
                                                               // shared navRng order that drives far-creature navigation.
        // The shared-navRng heading (Update path + FarTick.Move) and the dedicated-ebtNavRng fixed-step heading
        // (EBT bodies) share ALL logic via FoodHeadingCore; only which RNG rolls the hunt-vs-graze choice differs.
        Vector3 FoodHeading(Ent c) => FoodHeadingCore(c, navRng);
        Vector3 FoodHeadingFixed(Ent c) => FoodHeadingCore(c, ebtNavRng);
        Vector3 FoodHeadingCore(Ent c, System.Random nav)
        {
            int troph = c.troph;   // perf: == TrophyOf(c); eff immutable post-birth, cached in ResetEnt
            if (troph == 1 && c.ventIdx >= 0 && food != null)
            {
                Vector3 d = food.Vents[c.ventIdx] - c.pos; d.y = 0f;
                return d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.zero;
            }
            Vector3 p = c.pos;
            // A1 probe-reach: opt-in speed coupling to foraging radius (reachFromSpeed=0 → +0 → identity, fix M2).
            float probe = 35f + 60f * Mathf.Clamp01(Perception(c)) + reachFromSpeed * (c.speed - 1f);
            // Omnivore continuum: a creature heads toward prey with probability = its carnivory, so a
            // 30%-carnivore seeks prey ~30% of the time and grazes the rest -- smooth from 0, no threshold.
            bool hunt = nav.NextDouble() < c.carnivory;   // was navRng; parameterized so EBT bodies use ebtNavRng
            int mode = hunt ? 1 : (troph == 2 ? 2 : 0);   // 0 plankton, 1 prey, 2 snow -- branch, no per-call delegate allocation
            int sband = plankton.BandOf(seaY - p.y);
            float best = Sense3(mode, p.x, p.z, sband); Vector3 dir = Vector3.zero;
            float e = Sense3(mode, p.x + probe, p.z, sband); if (e > best) { best = e; dir = new Vector3(1, 0, 0); }
            float w = Sense3(mode, p.x - probe, p.z, sband); if (w > best) { best = w; dir = new Vector3(-1, 0, 0); }
            float nn = Sense3(mode, p.x, p.z + probe, sband); if (nn > best) { best = nn; dir = new Vector3(0, 0, 1); }
            float ss = Sense3(mode, p.x, p.z - probe, sband); if (ss > best) { dir = new Vector3(0, 0, -1); }
            if (fieldReady && field != null) { Vector2 cur = field.CurrentAt(p.x, p.z); dir += new Vector3(cur.x, 0f, cur.y) * 0.4f; }
            return dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.zero;
        }

        float SnowAt(float x, float z)
        {
            if (marineSnow == null) return 0f;
            float cellRead = marineSnow.ConcentrationAt(x, z);
            if (senseBilinear <= 0f) return cellRead;
            return Mathf.Lerp(cellRead, marineSnow.ConcentrationBilinearAt(x, z), senseBilinear);
        }

        // Microbivory weight: how strongly a creature grazes co-located PLANKTON (microbes) via the photo branch.
        // A surface phototroph grazes by F_Photo as today; a deep F_Detritus microbe-grazer additionally eats the
        // emergent deep microbes (deepGraze*F_Detritus). SINGLE definition so the claim pass and the feed pass can
        // never drift. At default this is ~F_Photo for surface herbivores; deep contribution is inert until deep
        // plankton biomass exists (deep producers off today -> deep density ~0 -> the extra term yields ~0).
        float Microbivory(Ent c) => c.eff[F_Photo] + deepGraze * c.eff[F_Detritus];

        // A corpse sinks as marine snow. Surface/vent corpses are the legitimate biological pump into the deep
        // (external input -- doesn't scale with detritivore numbers). A detritivore's OWN corpse recycles only
        // weakly (lossy) so the snow->detritivore->snow loop can't self-amplify into a runaway. `eaten` < 1 for
        // predation kills (most of the body was already consumed -> only scraps sink).
        void SinkCorpse(Ent c, float eaten)
        {
            if (marineSnow == null) return;
            float loop = (c.troph == 2) ? 0.05f : 1f;   // perf: c.troph == TrophyOf(c). a detritivore's own corpse barely re-seeds snow -> the guild is bounded by EXTERNAL input (plankton senescence + surface/vent corpses), never self-amplifying
            // Task 4b: photic-zone depth gate (byte-neutral at corpseSnowDepthGain=0 -> weight==1 always) so a corpse
            // sinking below the photic zone stops leaking a bottom source into the surface-column snow field.
            marineSnow.Produce(c.pos.x, c.pos.z, c.mass * snowFromDeath * eaten * loop * CorpseSnowDepthWeight(c.pos.y, seaY, lightDepth, corpseSnowDepthGain));
        }

        // The dominant energy base: 0 photo (sunlit plankton), 1 chemo (vent mat), 2 detritus (marine snow).
        int TrophyOf(Ent c) => TraitSchema.TrophyOf(c.eff);

        // A2 (Task 12): how much this creature's niche RELIES on active propulsion (fix C3: niche-gated drag-tax).
        // Returns ≈1 for pelagic hunters (full tax), ≈0 for sessile / low-propulsion niches (vent rifters,
        // detritus cruisers, photic filterers). Prevents "shed all fins → converge" for guilds where locomotion
        // isn't the fitness axis.  swimCostK=0 makes the caller (1+swimCostK*SessileGate*…) = 1 → byte-identical.
        float SessileGate(Ent c)
        {
            // Sessility rises with herbivory / non-carnivory AND with non-pelagic trophy.
            // Pelagic hunter (high carnivory, trophy=0/photo niche by location): gate ≈ 1 (full tax).
            // Vent rifter (trophy=1, chemo):        sessile — pinned to a vent — gate ≈ 0.
            // Detritus cruiser (trophy=2, detritus): slow drifter — gate ≈ 0.25 (modest tax).
            // Photic filterer (trophy=0, low carnivory): broad-sheet filter, not a chaser — gate ≈ 0.
            int troph = c.troph;   // perf: == TrophyOf(c); eff immutable post-birth, cached in ResetEnt
            float carnPelagic = c.carnivory;   // 0 = pure herbivore, 1 = pure carnivore
            float nicheSessility;
            if (troph == 1)       nicheSessility = 0.95f;   // vent rifter: essentially sessile (holds station)
            else if (troph == 2)  nicheSessility = 0.7f;    // detritus cruiser: slow drift, not an active chaser
            else                  nicheSessility = Mathf.Lerp(0.8f, 0f, carnPelagic);   // photo: filterer (sessile) → pelagic hunter (active)
            // P1: sessileFromGene=0 -> Lerp returns nicheSessility exactly (byte-identical). Ramp toward the evolved gene.
            float sessility = Mathf.Lerp(nicheSessility, c.genome.sessility, sessileFromGene);
            return Mathf.Clamp01(1f - sessility);
        }

        // (mBodyEval is now cached per-Ent at birth in ResetEnt -- BodyMass is a pure function of the life-fixed
        // genome -- so the gated loco paths read c.mBodyEval instead of reconstructing the body per-tick. See Ent.cs.)

        // Far-field motion: rifters hold their vent; drifters climb the plankton gradient toward richer
        // water, and the depletion they leave behind keeps pushing them on to fresh blooms.
        void Move(Ent c, float dt)
        {
            int troph = c.troph;   // perf: == TrophyOf(c); eff immutable post-birth, cached in ResetEnt
            Vector3 target;
            if (troph == 1 && c.ventIdx >= 0 && food != null)
            {
                target = food.Vents[c.ventIdx];   // a chemotroph holds to its vent (deep)
            }
            else
            {
                // A1 probe-reach: same opt-in speed coupling as FoodHeading (reachFromSpeed=0 → identity, fix M2).
                float probe = 35f + 60f * Mathf.Clamp01(Perception(c)) + reachFromSpeed * (c.speed - 1f);
                Vector3 h = FoodHeading(c);
                float ty = (troph == 2) ? seaY - detritusDepth : seaY - photicTarget;   // detritivore: the deep snow layer; photo: the lit surface
                target = new Vector3(c.pos.x + h.x * probe, ty, c.pos.z + h.z * probe);
            }
            Vector3 to = target - c.pos;
            float step = c.speed * dt;   // F_Loco is already baked into c.speed at birth
            c.pos = (to.sqrMagnitude > step * step) ? c.pos + to.normalized * step : target;
            c.pos += CurrentVel(c.pos) * dt;   // the SAME current carries the far creature -- both tiers drift on the identical depth-stratified field
            c.pos.y += Rand((1f - Mathf.Clamp01(c.eff[F_Baro])) * baroWobble) * dt;   // without a depth sense you can't hold your layer; sharp baroreception pins it
            c.pos.y += (neutralDensity - c.density) * buoyancyForce * dt;             // gas-light bodies float up, dense ones sink -- a force you swim against to leave your zone
            c.pos.y = Mathf.Clamp(c.pos.y, seaY - 320f, seaY - 1f);                   // stay in the water column -- never breach the surface
        }

        // Plankton foraging samples the BILINEAR field (smooth sub-cell gradient) so a small forage probe can
        // still climb toward richer water; grazing/depletion still read the cell-quantized DensityAt. (Prey/snow
        // remain cell-quantized -- same latent issue, fix alongside if hunters/detritivores show the symptom.)
        float Sense3(int mode, float x, float z, int band) => mode == 1 ? PreyAt(x, z) : mode == 2 ? SnowAt(x, z) : plankton.DensityBilinearAt(x, z, band);
        // Task 14: blend the cell-quantized read (byte-identical at senseBilinear=0) toward a smooth bilinear read so
        // a sub-cell forage probe reads a real prey gradient. The graze/capture path (preyMass[cCell]) stays quantized.
        float PreyAt(float x, float z)
        {
            if (preyMass == null) return 0f;
            float cellRead = preyMass[plankton.CellOf(x, z)];
            if (senseBilinear <= 0f) return cellRead;
            float bilinear = GridMath.BilinearAt(preyMass, x, z, _worldSize, _worldSize / plankton.Rows, plankton.Rows);
            return Mathf.Lerp(cellRead, bilinear, senseBilinear);
        }

        // What you can FIND at range -- only the long-range finders: sight (needs light) or smell (dark-ok).
        // Lateral line + electroreception are short-range and earn their keep elsewhere (evasion / the kill).
        float Perception(Ent c)
        {
            float light = LightAt(c.pos.y);
            float vision = c.eff[F_Sense] * light;   // eyes, long range, but only in the light
            float smell = c.eff[F_Smell] * 1.0f;     // chemoreception, dark-ok -- the deep's finder (un-penalized 0.8->1.0: the deep guilds need a sense that beats F_Feed in the dark, else they're selected against senses and drag the average to 0)
            return Mathf.Max(vision, smell);
        }

        string SeesBy(Ent c)
        {
            float light = LightAt(c.pos.y);
            float[] s = { c.eff[F_Sense] * light, c.eff[F_Smell], c.eff[F_Lateral], c.eff[F_Electro] };
            string[] w = { "sight", "smell", "lateral line", "electroreception" };
            int b = 0; for (int i = 1; i < s.Length; i++) if (s[i] > s[b]) b = i;
            return s[b] > 0.05f ? w[b] : "near-blind";
        }

        // cause: 0 starvation, 1 predation, 2 pressure (crush/decompress), 3 senescence (old age), 4 lysis (animal-virus). Cumulative + per-interval counters + lifespan.
        void RecordDeath(Ent c, int cause)
        {
            diedSince++; diedTotal++;
            if (cause == 1) { predDiedSince++; predDiedTotal++; }
            else if (cause == 2) { crushDiedSince++; crushDiedTotal++; }
            else if (cause == 3) { ageDiedSince++; ageDiedTotal++; }
            else if (cause == 4) { lysisDiedSince++; lysisDiedTotal++; }
            else starvedTotal++;
            _analytics.RecordDeath(cause, Time.time - c.bornTime);
            // C4 (FIX 7): gated O(1) signal -- only when the analytics screen is open. ColonyAnalytics owns the
            // queue + DrainNotableDeaths (flips alive flags on the 0.5s sample edge). Gate stays here = zero cost when closed.
            if (AnalyticsWanted) _analytics.RecordNotableDeath(c.id);
        }

        void Reproduce(Ent c)
        {
            c.energy *= 0.5f;
            c.births++;   // analytics: count offspring produced (never read by selection math)
            bornSince++; bornTotal++;
            var child = c.genome.Mutate(rng, mutationRate);
            float[] ce = MutateEff(c.eff);   // the child's efficiency profile, mutated
            // Baldwin / genetic assimilation: bias the child's trophy alleles toward the PARENT'S realized diet
            // (c.inSrc, what it actually ate locally), ON TOP of the random MutateEff jitter above. assimRate=0 -> no-op.
            if (assimRate > 0f)
            {
                if (_dietPull == null || _dietPull.Length < F_Count) _dietPull = new float[F_Count];   // length check, not just null: a domain reload can restore this non-serialized scratch as an EMPTY (len-0) array, which a null-only guard misses -> IndexOutOfRange in the assimilation
                System.Array.Clear(_dietPull, 0, _dietPull.Length);
                float tot = 0f;
                for (int k = 0; k < SrcCount; k++)
                {
                    int tt = SrcToTrophyTrait[k]; if (tt < 0) continue;        // Hunt excluded
                    float v = (c.inSrc != null) ? c.inSrc[k] : 0f;
                    _dietPull[tt] += v; tot += v;                              // co-mapped sources sum (Photo+DeepMicrobe -> F_Photo)
                }
                if (tot > 1e-4f)                                              // a parent that ate nothing gives no signal -> pure jitter
                {
                    float invTot = 1f / tot;
                    float baseMag = Mathf.Max(c.eff[F_Photo], Mathf.Max(c.eff[F_Chemo], c.eff[F_Detritus]));
                    AssimSlot(ce, F_Photo,    _dietPull[F_Photo]    * invTot, baseMag, assimRate);
                    AssimSlot(ce, F_Chemo,    _dietPull[F_Chemo]    * invTot, baseMag, assimRate);
                    AssimSlot(ce, F_Detritus, _dietPull[F_Detritus] * invTot, baseMag, assimRate);
                }
            }
            float cv = Mathf.Clamp01(c.carnivory + Rand(carnivoryMut));   // tendency toward predation drifts; climbs only if hunting pays
            int ct = TraitSchema.TrophyOf(ce);   // the CHILD's evolved energy base decides where it belongs
            _analytics.RecordTrophTransition(c.troph, ct);   // OBSERVATION-ONLY (byte-neutral): parent->child trophy transition (both already computed; no new TrophyOf)
            _analytics.RecordBirth(ct);   // birth-rate watch, by child trophy
            bool chemo = ct == 1;   // a chemotroph belongs at a vent (deep); used for the vent-seeking flag
            float pressure = chemo
                ? (c.ventIdx >= 0 && c.ventIdx < sumProx.Length ? sumProx[c.ventIdx] * 0.1f : 0f)   // crowded vent -> pioneer leaves to colonize another
                : (1f - plankton.DensityAt(c.pos.x, c.pos.z, plankton.BandOf(seaY - c.pos.y)) / plankton.CapAt(c.pos.x, c.pos.z, plankton.BandOf(seaY - c.pos.y))) * 0.2f;   // grazed-out water -> pioneer leaves
            int nvCount = (food != null) ? food.Vents.Count : 0;
            if (nvCount > 0 && larvalScatter > 0f && rng.NextDouble() < larvalScatter)
            {
                // LARVAL SCATTER (broadcast-spawn mixing): a wide-dispersing larva lands at a RANDOM vent column at a
                // RANDOM depth, regardless of its trophy, sampling whatever niche lives there -- photic plankton up high,
                // marine snow in the mid-water, vent chemo at the mouth. Most die in the wrong zone (the scatter cost),
                // but a seed-carrier (random off-trait allele) that lands where a NEW food is locally abundant eats it,
                // survives, and its line assimilates onto it (Baldwin). This is what makes the spatially isolated vent
                // niche reachable -- directed dispersal alone quarantines each guild at its own depth.
                Vector3 vsite = food.Vents[rng.Next(nvCount)];
                float sdy = Mathf.Lerp(seaY - photicTarget, vsite.y + 4f, (float)rng.NextDouble());
                float scatterE = c.energy - Vector3.Distance(c.pos, new Vector3(vsite.x, sdy, vsite.z)) * disperseCostPerM;
                if (scatterE > 0.5f) Add(child, new Vector3(vsite.x + Rand(12f), sdy, vsite.z + Rand(12f)), scatterE, chemo, ce, c.gen + 1, cv, c.plan);
                // else: the larva starved crossing open water (the scatter cost)
            }
            else if (nvCount > 0 && rng.NextDouble() < disperseBase + pressure)
            {
                Vector3 dest = NearbyVent(c.pos);
                float arriveE = c.energy - Vector3.Distance(c.pos, dest) * disperseCostPerM;   // burned crossing the food-less deep
                if (arriveE > 0.5f)
                {
                    if (chemo) Add(child, dest + new Vector3(Rand(6f), 3f + Rand(2f), Rand(6f)), arriveE, true, ce, c.gen + 1, cv, c.plan);
                    else { float dy = (ct == 2) ? seaY - detritusDepth : seaY - photicTarget; Add(child, new Vector3(dest.x + Rand(20f), dy, dest.z + Rand(20f)), arriveE, false, ce, c.gen + 1, cv, c.plan); }
                }
                // else: the pioneer starved on the way
            }
            else Add(child, c.pos + new Vector3(Rand(3f), Rand(2f), Rand(3f)), c.energy, chemo, ce, c.gen + 1, cv, c.plan);
        }

        // --- event stream: GEvent + the legacy Events list moved into ColonyAnalytics (SP2.2; the field was
        // grep-confirmed dead -- written only by the old Emit shim, read by nothing). ---
        int bornSince, diedSince, predDiedSince, crushDiedSince, ageDiedSince, lysisDiedSince;
        // prevD/prevR/prevPop/knownGenera + the gen-milestone set are SCAN-OWNED and moved into ColonyAnalytics
        // (SP2.5). The 7 death/birth totals below STAY sim-owned (the scan reads them through IColonyView).
        int bornTotal, diedTotal, starvedTotal, predDiedTotal, crushDiedTotal, ageDiedTotal, lysisDiedTotal;
        // birth-rate watch (per-interval births by child trophy + sudden-spike alarm)
        public float birthRateInterval = 1f;   // sample births/sec this often
        public float birthSpikeFactor = 3f;    // WARN when the rate jumps >= this x the previous interval...
        public float birthSpikeFloor = 200f;   // ...and is above this absolute births/s (ignore low-rate noise)
        public bool birthRateLog = true;        // also emit a steady [BIRTHS] line each interval

        // Analytics gate (design §14.6, M5). AnalyticsWanted is set by the screen on open/close; when false the
        // hot-loop death signal costs nothing. The epoch clock + scan timer now live in ColonyAnalytics;
        // AnalyticsEpoch forwards so the screen still reacts to each 0.5s edge without its own timer.
        public bool AnalyticsWanted { get; set; }
        public int AnalyticsEpoch => _analytics.AnalyticsEpoch;

        // --- Spatial heatmap accessors (byte-neutral; expose existing per-cell arrays to AnalyticsScreen) ---
        /// <summary>Side length N of the square plankton grid (N×N cells). 0 until Start completes.</summary>
        public int SpatialGridN => plankton != null ? plankton.Rows : 0;
        /// <summary>True if grid cell `cell` is sea (vs land). Drives the coastline overlay in the SPATIAL tab.</summary>
        public bool IsOceanCell(int cell) => plankton != null && plankton.IsOcean(cell);
        /// <summary>Copy per-cell creature mass into dst. Returns true on success.</summary>
        public bool ReadPreyMass(float[] dst)
        {
            if (preyMass == null || dst == null || dst.Length < preyMass.Length) return false;
            System.Array.Copy(preyMass, dst, preyMass.Length);
            return true;
        }
        /// <summary>Copy per-cell viral load into dst. Returns true on success.</summary>
        public bool ReadVirusLoad(float[] dst)
        {
            if (avLoad == null || dst == null || dst.Length < avLoad.Length) return false;
            System.Array.Copy(avLoad, dst, avLoad.Length);
            return true;
        }
        /// <summary>Aggregate living-creature mass into an (nx × ndepth) side-view buffer.
        /// Layout: dst[dBin * nx + xBin] where xBin=east-west, dBin=0 at surface → ndepth-1 at deepest.
        /// depthSpan = pressDepth (the deepest tolerable depth for any creature); creatures below it
        /// clamp to dBin=ndepth-1 (rifters near the floor appear in the last row).
        /// Returns false when not yet ready or dst is too small.</summary>
        public bool ReadSideView(float[] dst, int nx, int ndepth)
        {
            if (dst == null || dst.Length < nx * ndepth) return false;
            System.Array.Clear(dst, 0, nx * ndepth);
            if (_worldSize <= 0f) return false;
            float depthSpan = pressDepth;   // 180 m: covers photic drifters (~3 m) → detritivores (130 m) → rifters (clamped)
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                int xBin = Mathf.Clamp((int)((c.pos.x / _worldSize) * nx), 0, nx - 1);
                float depth01 = (seaY - c.pos.y) / depthSpan;
                int dBin = Mathf.Clamp((int)(depth01 * ndepth), 0, ndepth - 1);
                dst[dBin * nx + xBin] += c.mass;
            }
            return true;
        }
        // --- MOBILITY snapshot pass-throughs (state relocated to ColonyAnalytics, SP2.6) ---
        /// <summary>Latest [TROPHY] window snapshot; updated each census pass. Read by AnalyticsScreen MOBILITY tab.</summary>
        public TrophyStats Trophy => _analytics.Trophy;
        /// <summary>Incremented every time Trophy is updated (every ~8s Log() window, unconditionally).
        /// AnalyticsScreen tracks this separately so it can push mobility series regardless of F3 open state.</summary>
        public int TrophyEpoch => _analytics.TrophyEpoch;

        // --- Outliers / Notables / NotableEpoch moved into ColonyAnalytics (SP2.5, with the scan gateway).
        // These forward so AnalyticsScreen keeps reading the same analytics-owned instances. The notable-death
        // queue + DrainNotableDeaths + the records' snap helpers all live in the unit now (RecordDeath signals
        // via _analytics.RecordNotableDeath). ---
        public EntSnap[] Outliers => _analytics.Outliers;
        public NotableRec[] Notables => _analytics.Notables;
        public int NotableEpoch => _analytics.NotableEpoch;

        // --- ring-buffer event log: relocated into ColonyAnalytics (SP2.2). These forward so AnalyticsScreen
        // reads the same data; EmitLog/Emit/LogColor + the ring now live in ColonyAnalytics. ---
        public int LogCount => _analytics.LogCount;
        public LogEntry LogAt(int i) => _analytics.LogAt(i);

        // Snap / Census caches now owned by ColonyAnalytics (SP2.5); forward so AnalyticsScreen + the
        // IWarpHost.TryPlantStandPoint plant-warp keep reading the same instances.
        public Snapshot Snap => _analytics.Snap;
        public List<Species> CensusCached => _analytics.CensusCached;
        public List<PlantSpecies> PlantCensusCached => _analytics.PlantCensusCached;

        // PLANTS analytics accessors (Task 5.2, design §3, §5).
        // PlantBands: filled by the analytics scan (one PerBand() call per 0.5s scan; sparse O(cells/512)).
        // PlantBandCount/VentBiomass: O(1) property reads, kept sim-side (not part of the scan).
        public PlanktonField.BandStats[] PlantBands => _analytics.PlantBands;
        public int PlantBandCount => plankton != null ? plankton.Bands : 0;
        public float VentBiomass => ventMat != null ? ventMat.AvgBiomass() : 0f;

        // CapRatios: per-guild intake/metabolism ratios (drift/rift/snow), computed by the analytics scan.
        // Forwards the analytics-owned {-1,-1,-1}-seeded array (screen shows "—" for each -1).
        public float[] CapRatios => _analytics.CapRatios;

        // BirthRate by child guild (births/sec, sampled each birthRateInterval ~1s). Exposed so the analytics
        // screen can push a birth-composition trend chart without touching the sim counters. -1f sentinel until
        // the first SampleBirthRate fires. OBSERVATION-ONLY: never read by selection.
        public float BirthRatePhotic => _analytics.BirthRatePhotic;
        public float BirthRateVent   => _analytics.BirthRateVent;
        public float BirthRateSnow   => _analytics.BirthRateSnow;

        // The analytics scan gateway (ScanPopulation + SnapInto + CheckAndSnapNotables + BuildNotableWhy +
        // FecundBeats(Snap) + EnsureOutliers/EnsureNotables + DrainNotableDeaths + the detectors + the
        // cache/state it owns) moved WHOLE into ColonyAnalytics as Scan() (SP2.5, 2026-06-29). The single
        // O(N) Ent pass is preserved byte-identically, reading the sim through the read-only IColonyView seam.

        // MorphFunction is built + owned by ColonyAnalytics now (BuildMorphFunction runs at the end of its
        // Scan); forward so AnalyticsScreen's MORPH tab reads the same array. The 0.5s scan clock + the
        // AnalyticsEpoch bump moved to ColonyAnalytics.Tick (called from FixedUpdate after FarTick).
        public MorphLink[] MorphFunction => _analytics.MorphFunction;

        void Log()
        {
            if (plankton == null) return;   // skip until fields are ready (resilient to editor domain-reloads)

            // single-pass partition + accumulate all per-guild stats in double (audit #14: drop per-stat LINQ)
            // double sums match Enumerable.Average's internal accumulation precision exactly.
            var d = new List<Ent>(); var r = new List<Ent>(); var sn = new List<Ent>();
            double dESum = 0, dMSum = 0, dPrSum = 0, dCrSum = 0, dDxSum = 0;
            double dPhoSum = 0, dChmSum = 0, dDenSum = 0, dPlkSum = 0, dCapSum = 0, dCurSum = 0;
            double dIntakeSum = 0, dBurnSum = 0, dCarnSum = 0;
            double rESum = 0, rMSum = 0, rPrSum = 0, rPrsSum = 0;
            double rPhoSum = 0, rChmSum = 0, rDenSum = 0;
            double rIntakeSum = 0, rBurnSum = 0, rCarnSum = 0;
            double snIntakeSum = 0, snBurnSum = 0, snPlkSum = 0;   // snPlkSum: plankton density under S-guild creatures -> shows whether the deep guild is eating emergent deep microbes
            double popInvSum = 0, popCarnSum = 0, popSnsSum = 0;
            float popCarnMax = 0f;
            var occ = new HashSet<int>();
            // OBSERVATION-ONLY (byte-neutral) [TROPHY] accumulators: realized-diet guild counts, trait-trophy guild
            // counts, trait-vs-diet gap, per-source intake sums (mix fractions), and a mean mixotrophy index over
            // creatures that ate this tick. All read-only over the pop; never feed selection.
            int dietPhoto = 0, dietChemo = 0, dietSnow = 0;   // realized-diet guild (argmax over {Photo+DeepMicrobe, Chemo, Snow})
            int traitPhoto = 0, traitChemo = 0, traitSnow = 0;   // trait-trophy guild (by c.troph) -- the "original tribe"
            int dietGap = 0;   // creatures whose realized diet-guild != their trait trophy ("in transit")
            var srcSum = new double[SrcCount];   // per-source intake summed across pop -> mix fractions
            double mixSum = 0; int mixCount = 0;   // mean mixotrophy index over creatures with intake this tick

            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                int t = TrophyOf(c);
                // population-wide accumulators (all guilds)
                popInvSum  += InvestSum(c.eff);
                popCarnSum += c.carnivory;
                popSnsSum  += c.eff[F_Sense];
                if (c.carnivory > popCarnMax) popCarnMax = c.carnivory;

                // OBSERVATION-ONLY (byte-neutral) [TROPHY]: classify realized diet + accumulate the mix.
                {
                    // trait-trophy guild ("original tribe") by cached c.troph
                    if (c.troph == 1) traitChemo++; else if (c.troph == 2) traitSnow++; else traitPhoto++;

                    float[] s = c.inSrc;
                    float tot = 0f;
                    if (s != null) for (int k = 0; k < SrcCount; k++) { srcSum[k] += s[k]; tot += s[k]; }

                    // realized diet-guild = argmax over the THREE trophy niches: photo-diet (Photo+DeepMicrobe,
                    // since deep-microbe grazing is eaten via the photo branch), vent (Chemo), snow (Snow).
                    // Hunt is excluded from the guild argmax (it's predation, not a trophy niche). Fall back to
                    // the trait trophy when the creature ate nothing this tick (amortized ticking -> many ~0).
                    int dietGuild;
                    if (s != null && tot > 1e-4f)
                    {
                        float photoDiet = s[(int)Src.Photo] + s[(int)Src.DeepMicrobe];
                        float ventDiet  = s[(int)Src.Chemo] + s[(int)Src.Bacteria];   // vent diet = direct symbiosis + mat-grazing (both vent-dependent)
                        float snowDiet  = s[(int)Src.Snow];
                        if (ventDiet >= photoDiet && ventDiet >= snowDiet) dietGuild = 1;
                        else if (snowDiet >= photoDiet && snowDiet >= ventDiet) dietGuild = 2;
                        else dietGuild = 0;

                        // mixotrophy index = 1 - sum(p_i^2) over ALL sources (0 = pure specialist; higher = broader)
                        float herf = 0f;
                        for (int k = 0; k < SrcCount; k++) { float p = s[k] / tot; herf += p * p; }
                        mixSum += (1f - herf); mixCount++;
                    }
                    else dietGuild = c.troph;   // ate nothing this tick -> classify by trait trophy

                    if (dietGuild == 1) dietChemo++; else if (dietGuild == 2) dietSnow++; else dietPhoto++;
                    if (dietGuild != c.troph) dietGap++;   // lineage "in transit": realized diet != trait trophy
                }

                if (t == 0)
                {
                    d.Add(c);
                    dESum   += c.energy;
                    dMSum   += c.mass;
                    dPrSum  += c.parts;
                    dCrSum  += c.eff[F_Crack];
                    dDxSum  += c.eff[F_Detox];
                    dPhoSum += c.eff[F_Photo];
                    dChmSum += c.eff[F_Chemo];
                    dDenSum += c.density;
                    dPlkSum += plankton.DensityAt(c.pos.x, c.pos.z, plankton.BandOf(seaY - c.pos.y));
                    dCapSum += plankton.CapAt(c.pos.x, c.pos.z, plankton.BandOf(seaY - c.pos.y));
                    dCurSum += CurrentVel(c.pos).magnitude;
                    dIntakeSum += c.intakeThisTick;
                    dBurnSum   += c.burnThisTick;
                    dCarnSum   += c.carnivory;
                }
                else if (t == 1)
                {
                    r.Add(c);
                    if (c.ventIdx >= 0) occ.Add(c.ventIdx);
                    rESum   += c.energy;
                    rMSum   += c.mass;
                    rPrSum  += c.parts;
                    rPrsSum += c.eff[F_Press];
                    rPhoSum += c.eff[F_Photo];
                    rChmSum += c.eff[F_Chemo];
                    rDenSum += c.density;
                    rIntakeSum += c.intakeThisTick;
                    rBurnSum   += c.burnThisTick;
                    rCarnSum   += c.carnivory;
                }
                else
                {
                    sn.Add(c);
                    snIntakeSum += c.intakeThisTick;
                    snBurnSum   += c.burnThisTick;
                    snPlkSum    += plankton.DensityAt(c.pos.x, c.pos.z, plankton.BandOf(seaY - c.pos.y));   // plankton at the S creature's band -> deep-microbe grazing visibility
                }
            }

            // compute averages (guard empty guilds exactly as old LINQ did: return 0f when count==0)
            int dc = d.Count, rc = r.Count, pc2 = pop.Count;
            float dEnergy  = dc > 0 ? (float)(dESum   / dc) : 0f;
            float dMass    = dc > 0 ? (float)(dMSum   / dc) : 0f;
            float dParts   = dc > 0 ? (float)(dPrSum  / dc) : 0f;
            float rEnergy  = rc > 0 ? (float)(rESum   / rc) : 0f;
            float rMass    = rc > 0 ? (float)(rMSum   / rc) : 0f;
            float rParts   = rc > 0 ? (float)(rPrSum  / rc) : 0f;
            float invAvg   = pc2 > 0 ? (float)(popInvSum  / pc2) : 0f;
            float crAvg    = dc > 0 ? (float)(dCrSum  / dc) : 0f;
            float dxAvg    = dc > 0 ? (float)(dDxSum  / dc) : 0f;
            float rpAvg    = rc > 0 ? (float)(rPrsSum / rc) : 0f;
            float carnAvg  = pc2 > 0 ? (float)(popCarnSum / pc2) : 0f;
            float carnMax  = popCarnMax;
            float snsAvg   = pc2 > 0 ? (float)(popSnsSum  / pc2) : 0f;
            float dPho     = dc > 0 ? (float)(dPhoSum / dc) : 0f;
            float dChm     = dc > 0 ? (float)(dChmSum / dc) : 0f;
            float rPho     = rc > 0 ? (float)(rPhoSum / rc) : 0f;
            float rChm     = rc > 0 ? (float)(rChmSum / rc) : 0f;
            float dDen     = dc > 0 ? (float)(dDenSum / dc) : 0f;
            float rDen     = rc > 0 ? (float)(rDenSum / rc) : 0f;
            float dPlk     = dc > 0 ? (float)(dPlkSum / dc) : 0f;
            float dCap     = dc > 0 ? (float)(dCapSum / dc) : 0f;
            float dCur     = dc > 0 ? (float)(dCurSum / dc) : 0f;
            float dCarnAvg = dc > 0 ? (float)(dCarnSum / dc) : 0f;
            float rCarnAvg = rc > 0 ? (float)(rCarnSum / rc) : 0f;
            // [CAP] ratios via single-pass sums (already per-guild float sums — no LINQ needed)
            float dRatio  = dc > 0 ? (float)(dIntakeSum / Mathf.Max((float)dBurnSum, 1e-4f)) : 0f;
            float rRatio  = rc > 0 ? (float)(rIntakeSum / Mathf.Max((float)rBurnSum, 1e-4f)) : 0f;
            float snRatio = sn.Count > 0 ? (float)(snIntakeSum / Mathf.Max((float)snBurnSum, 1e-4f)) : 0f;
            float snPlk   = sn.Count > 0 ? (float)(snPlkSum / sn.Count) : 0f;   // mean plankton density under S creatures

            float vb = ventMat != null ? ventMat.AvgBiomass() : 0f, vt = ventMat != null ? ventMat.AvgTough() : 0f, vx = ventMat != null ? ventMat.AvgToxic() : 0f;
            string ds = dc > 0 ? $"D {dc,3} e{dEnergy,4:F1} m{dMass:F2} p{dParts:F1}" : "D   0 (extinct)";
            string rs = rc > 0 ? $"R {rc,3} e{rEnergy,4:F1} m{rMass:F2} p{rParts:F1}" : "R   0 (extinct)";
            Debug.Log($"[LIFE] {ds}  |  {rs}  | S {sn.Count,3} Splk {snPlk:F2} | plk t{plankton.AverageTough():F2} x{plankton.AverageToxic():F2} vent b{vb:F2} t{vt:F2} x{vx:F2} | Dfood {dPlk:F2}/{dCap:F2} Dcur {dCur:F2} | crack {crAvg:F2} detox {dxAvg:F2} R-press {rpAvg:F2} | inv {invAvg:F2} | carn {carnAvg:F2}/{carnMax:F2} sns {snsAvg:F2} | troph Dp{dPho:F2} Dc{dChm:F2} Rp{rPho:F2} Rc{rChm:F2} den D{dDen:F1} R{rDen:F1} | plkAvg {plankton.AverageDensity():F2} snow {(marineSnow != null ? marineSnow.Average() : 0f):F2} | fps {1f / Mathf.Max(Time.smoothDeltaTime, 1e-4f):F0}");
            // [CAP] per-guild mean intake/metabolism ratio (equilibrium watch; ~1.0 = at K)
            Debug.Log($"[CAP] D i/m {dRatio:F2} R i/m {rRatio:F2} S i/m {snRatio:F2} (~1.0 = at K)");
            // [TROPHY] OBSERVATION-ONLY: realized diet vs trait tribe, in-transit gap, diet mix, mixotrophy index, and
            // the parent->child trophy transition matrix (off-diagonal = trophic mobility -- the headline signal).
            if (logTrophy)
            {
                double srcTot = 0; for (int k = 0; k < SrcCount; k++) srcTot += srcSum[k];
                double sd = srcTot > 1e-4 ? srcTot : 1.0;   // guard div0 for the mix fractions
                float fPho = (float)(srcSum[(int)Src.Photo]       / sd);
                float fDeep= (float)(srcSum[(int)Src.DeepMicrobe] / sd);
                float fChm = (float)(srcSum[(int)Src.Chemo]       / sd);
                float fSno = (float)(srcSum[(int)Src.Snow]        / sd);
                float fHnt = (float)(srcSum[(int)Src.Hunt]        / sd);
                float fBac = (float)(srcSum[(int)Src.Bacteria]    / sd);
                float meanMix = mixCount > 0 ? (float)(mixSum / mixCount) : 0f;
                // Trophy build + [TROPHY] emit + matrix clear relocated to ColonyAnalytics (SP2.6); the mix-fraction
                // math above feeds the publish. TrophyEpoch bumps unconditionally inside (signal regardless of AnalyticsWanted).
                _analytics.PublishTrophy(dietPhoto, dietChemo, dietSnow, traitPhoto, traitChemo, traitSnow, dietGap, fPho, fDeep, fChm, fSno, fHnt, fBac, meanMix);
            }
            // [VIRUS] OBSERVATION-ONLY (byte-neutral to sim — reads arrays, never writes selection state).
            // Computed unconditionally each 8s window; meaningful only when virulenceA>0, safe to print always.
            {
                // Avg avLoad over cells that had hosts this sweep (avHostMass>0 at last PASS-1b).
                float avLoadSum = 0f; int avLoadCells = 0;
                if (avLoad != null && avHostMass != null)
                {
                    int avCells = plankton.Cells;
                    for (int ci = 0; ci < avCells; ci++)
                    {
                        if (avHostMass[ci] > 0f) { avLoadSum += avLoad[ci]; avLoadCells++; }
                    }
                }
                float avgAvLoad  = avLoadCells > 0 ? avLoadSum / avLoadCells : 0f;
                float lysisPerSec = lysisDiedSince / 8f;   // 8s log window
                // TODO: per-guild lysis split (which tribe is most-lysed) would need per-guild avLysisAcc tracking -- deferred. Add per-guild accumulators if needed.
                // Cross-guild cosine diagnostic: average cosine of avKey vs the dominant-guild (nichePop argmax) mean L vector.
                // Cheap: uses the already-computed nichePop; skips new per-tick accumulation.
                int domG = 0;
                if (nichePop != null) { if (nichePop[1] > nichePop[domG]) domG = 1; if (nichePop[2] > nichePop[domG]) domG = 2; }
                string domName = domG == 0 ? "D" : domG == 1 ? "R" : "S";
                // Populate VirusStats snapshot (OBSERVATION-ONLY; read by AnalyticsScreen.DrawMobility).
                Virus.avgLoad     = avgAvLoad;
                Virus.lysisPerSec = lysisPerSec;
                Virus.virulenceA  = virulenceA;
                Debug.Log($"[VIRUS] virulenceA {virulenceA:F3} | avgLoad {avgAvLoad:F2} (over {avLoadCells} cells w/ hosts) | lysis {lysisDiedSince}/8s ({lysisPerSec:F2}/s) total {lysisDiedTotal} | dom guild {domName} D{(nichePop != null ? nichePop[0] : 0)} R{(nichePop != null ? nichePop[1] : 0)} S{(nichePop != null ? nichePop[2] : 0)}");
                lysisDiedSince = 0;   // reset per-window counter after emit
            }
            var pc = _analytics.PlantCensus();
            if (pc.Count > 0) { var psb = new System.Text.StringBuilder("[PLANT] "); for (int i = 0; i < pc.Count && i < 5; i++) psb.Append($"{pc[i].name} {(pc[i].frac * 100f):F0}%  "); psb.Append($"| light {plankton.AverageLight():F2} tough {plankton.AverageTough():F2} toxic {plankton.AverageToxic():F2} chemo {plankton.AverageChemo():F2} hetero {plankton.AverageHetero():F2}"); Debug.Log(psb.ToString()); }
            Debug.Log($"[METRICS] born {bornTotal} died {diedTotal} (starve {starvedTotal} pred {predDiedTotal} press {crushDiedTotal} age {ageDiedTotal} lysis {lysisDiedTotal}) | lifespan {AvgLifespan:F1}s | mouth {AvgMouth:F2} bulk {AvgBulk:F2}");
            Debug.Log($"[VENT] flux {ventEnergy:F1} matShare {(1f-ventDirectShare):F2} matYield {ventMatYield:F3} | matBiomass {(ventMat!=null?ventMat.AvgBiomass():0f):F2} | bacteria {srcSum[(int)Src.Bacteria]:F1} chemoSym {srcSum[(int)Src.Chemo]:F1}");
            if (dc > 0 && rc > 0)
            {
                var de = AvgEff(d); var re = AvgEff(r);
                float dCarn = dCarnAvg, rCarn = rCarnAvg;
                Debug.Log($"[NAME] photic ~ {Narrative.Name(de, dCarn)} ({Narrative.Describe(de, false)})  |  vent ~ {Narrative.Name(re, rCarn)} ({Narrative.Describe(re, true)})  |  plankton {Narrative.DescribePlankton(plankton.AverageTough(), plankton.AverageToxic())}");
            }

            if (logBins && binQ.valid) {
                // Emergent taxonomy census window: stream every living creature into its species clade, then close
                // the window so the ladder recomputes centroids bottom-up, applies the one-way establishment latch,
                // buds higher ranks past their thresholds, and prunes extinct clades. The thresholds are the LIVE
                // (TUNE-tab tunable) knobs, passed in each window so live tuning takes effect immediately. The
                // ladder is OBSERVATIONAL ONLY -- it names + counts the population and drives no selection.
                float[] thresholds = { speciesThreshold, genusThreshold, familyThreshold, orderThreshold, classThreshold, phylumThreshold, kingdomThreshold };
                _taxonomy.BeginCensus();
                for (int i = 0; i < pop.Count; i++) _taxonomy.Accumulate(pop[i].plan, pop[i].genoVec);
                _taxonomy.EndCensus(thresholds, speciesMinPop);

                // Re-tether the per-species swim eval to the (now-fresh) centroids. INERT in Phase 0: the cache is
                // populated but consumed by nothing that affects state; the call is pure (no RNG / no Time.*), so the
                // census above and the seeded draw order are untouched. Later phases read _swimCache.TryGetPerf(...).
                _swimCache.Refresh(pop, _taxonomy);

                // [LOCO] instrumentation (OBSERVATIONAL; the design's honesty fix): measure the population P_mech /
                // COT / cruiseSpeed / loco-vs-basal distributions so the "~2–3× basal" prediction is MEASURED, not
                // assumed -- respond to surprise with the gain ramp, NEVER with N. Pure reads (no RNG; MBodyEval is
                // pure) -> perturbs no sim state. Gated OFF at default (logLoco=false AND LocoCostGain=0).
                if ((logLoco || LocoCostGain > 0f) && pop.Count > 0)
                {
                    int nLoco = 0;
                    float sP = 0f, sCot = 0f, sCruise = 0f, sRatio = 0f;
                    float rMin = float.PositiveInfinity, rMax = 0f;
                    for (int i = 0; i < pop.Count; i++)
                    {
                        var c = pop[i];
                        int serial = _taxonomy.SerialOf(c.plan);
                        if (serial < 0 || !_swimCache.TryGetPerf(serial, out var perf)) continue;
                        float pMech = perf.costOfTransport * c.mBodyEval * perf.cruiseSpeed;   // SI Watts (density gene cancels)
                        if (float.IsNaN(pMech) || float.IsInfinity(pMech)) continue;
                        float locoPerSec = pMech / SimUnits.JoulesPerSimEnergy(metabolicRate);                 // sim-energy/s
                        float basal = metabolicRate * c.mass;                                  // neutral basal sim-energy/s (cDt is the SI-second factor)
                        float ratio = basal > 1e-6f ? locoPerSec / basal : 0f;
                        nLoco++; sP += pMech; sCot += perf.costOfTransport; sCruise += perf.cruiseSpeed; sRatio += ratio;
                        if (ratio < rMin) rMin = ratio;
                        if (ratio > rMax) rMax = ratio;
                    }
                    // REALIZED window-mean loco/basal: the cost the population ACTUALLY paid (water-relative swim, gain=1)
                    // averaged over every cache-hit creature-tick since the last census, normalized per-second (the /cDt
                    // was applied at accumulation). Comparable in magnitude to the cruise-based loco/basal above; the gap
                    // between the two is the headline -- creatures cruise gently/drift, so realized << cruise potential.
                    float realizedMean = _locoRealCount > 0 ? _locoRealRatioSum / _locoRealCount : 0f;
                    if (nLoco > 0)
                    {
                        float inv = 1f / nLoco;
                        Debug.Log($"[LOCO] gain {LocoCostGain:F2} | n {nLoco} | P_mech {sP * inv:F2} W | COT {sCot * inv:F3} | cruise {sCruise * inv:F2} m/s | loco/basal x{sRatio * inv:F2} (min {rMin:F2} max {rMax:F2}) | realized x{realizedMean:F2} (n {_locoRealCount})");
                    }
                    else Debug.Log($"[LOCO] gain {LocoCostGain:F2} | no cached species perf yet | realized x{realizedMean:F2} (n {_locoRealCount})");
                    _locoRealRatioSum = 0f; _locoRealCount = 0;   // close the realized-cost window for the next census
                }

                int established = _taxonomy.EstablishedCount(0);   // headline species count = established (latched) lineages
                int incipient   = _taxonomy.IncipientSpeciesCount();
                int planOcc     = _taxonomy.LiveCount(0);          // occupied/live species clades (== live centroids)
                int extinct     = _taxonomy.SpeciesExtinctLastCensus;
                SpeciesGenera   = _taxonomy.LiveCount(1);          // live genus count (OBSERVATIONAL)

                Debug.Log($"[BINS] occupied {planOcc}  archetypes {planOcc} (of {planOcc} slots)  parts {binQ.partsLo:F1}/{binQ.partsHi:F1} build {binQ.buildLo:F3}/{binQ.buildHi:F3} gait {binQ.gaitLo:F2}/{binQ.gaitHi:F2}");
                // [CHURN]: lineage fidelity (offspring staying in the parent's species) vs buds (offspring that diverged
                // past speciesThreshold and founded a daughter species), plus extinctions, this 8s window.
                int ct = _churnTotal, ci = _churnInherited;
                int buds = ct - ci;
                float inheritPct = ct > 0 ? (ci * 100f / ct) : 0f;
                Debug.Log($"[CHURN] fidelity {ci}/{ct} ({inheritPct:F0}%) | buds {buds} extinct {extinct} | species {established} (+{incipient} incipient)  threshold {speciesThreshold:F3} minPop {speciesMinPop}");
                _churnInherited = 0; _churnTotal = 0;
                // Expose speciation metrics for AnalyticsScreen SPECIATION tab (byte-neutral; just sets properties).
                SpeciesLiveClusters  = established;   // headline species count = ESTABLISHED lineages (>= speciesMinPop members)
                SpeciesIncipient     = incipient;     // buds not yet established (1..speciesMinPop-1 members)
                SpeciesOccupiedPlans = planOcc;
                SpeciesInheritPct    = inheritPct;
                SpeciesBudsWindow    = buds;
                SpeciesExtinctWindow = extinct;
                // [SPECIES]: census rows (distinct genus×lineage) + live lineage count. Membership is heritable now,
                // so census growth = real cladogenesis (buds minus extinctions), NOT nearest-bin re-labeling churn.
                // FIX 8: the O(N)+dict Census() run is gated on AnalyticsWanted -> zero cost when the screen is closed.
                if (AnalyticsWanted)
                {
                    int censusCt = _analytics.Census().Count;
                    Debug.Log($"[SPECIES] census {censusCt} | species {established} (+{incipient} incipient, slots {planOcc}) | fidelity {inheritPct:F0}% buds {buds} extinct {extinct}");
                }
                else
                    Debug.Log($"[SPECIES] census — | species {established} (+{incipient} incipient, slots {planOcc}) | fidelity {inheritPct:F0}% buds {buds} extinct {extinct}");
            }

            // --- emit events for the feed ---
            if (bornSince > 0 || diedSince > 0)
            {
                string m = $"+{bornSince} born, −{diedSince} died";
                if (predDiedSince > 0) m += $"  ·  {predDiedSince} to hunters";
                if (crushDiedSince > 0) m += $"  ·  {crushDiedSince} lost to pressure";
                if (ageDiedSince > 0) m += $"  ·  {ageDiedSince} to old age";
                _analytics.Emit(m, predDiedSince > 0 ? 2 : 0);
            }
            bornSince = diedSince = predDiedSince = crushDiedSince = ageDiedSince = 0;

            // Leg B (Task 13): refresh meanRawFit + nichePop + T_niche on the slow timer (off the per-frame path).
            // rawFitSum/rawFitCount were accumulated in PASS 2 over all creatures since the last Log().
            meanRawFit = rawFitCount > 0 ? (float)(rawFitSum / rawFitCount) : 1f;
            rawFitSum = 0; rawFitCount = 0;
            // Refresh nichePop from the live population partition (d/r/sn built above in this same Log() call).
            if (nichePop != null)
            {
                nichePop[0] = dc;       // photo drifters (trophy 0)
                nichePop[1] = rc;       // chemo rifters (trophy 1)
                nichePop[2] = sn.Count; // detritivores (trophy 2)
            }
            // Blend T_niche toward survivor mean (fix H1: weak blend so the exogenous anchor stays dominant).
            // survivorMean per niche: recompute FormVec sums from the partitioned lists.
            if (T_niche != null && nicheMeanBlend > 0f)
            {
                // Photic herbivores (row 0) and photic hunters (row 1) from d list
                var fvAccum = new double[4];
                int fvCount = 0;
                foreach (var c in d) if (c.carnivory <= 0.5f) { var fv = FormVec(c); for (int k = 0; k < 4; k++) fvAccum[k] += fv[k]; fvCount++; }
                if (fvCount > 0) for (int k = 0; k < 4; k++) T_niche[0, k] = Mathf.Lerp(T_niche[0, k], (float)(fvAccum[k] / fvCount), nicheMeanBlend);
                for (int k = 0; k < 4; k++) fvAccum[k] = 0; fvCount = 0;
                foreach (var c in d) if (c.carnivory > 0.5f) { var fv = FormVec(c); for (int k = 0; k < 4; k++) fvAccum[k] += fv[k]; fvCount++; }
                if (fvCount > 0) for (int k = 0; k < 4; k++) T_niche[1, k] = Mathf.Lerp(T_niche[1, k], (float)(fvAccum[k] / fvCount), nicheMeanBlend);
                // Vent rifters (rows 2-3) from r list
                for (int k = 0; k < 4; k++) fvAccum[k] = 0; fvCount = 0;
                foreach (var c in r) if (c.carnivory <= 0.5f) { var fv = FormVec(c); for (int k = 0; k < 4; k++) fvAccum[k] += fv[k]; fvCount++; }
                if (fvCount > 0) for (int k = 0; k < 4; k++) T_niche[2, k] = Mathf.Lerp(T_niche[2, k], (float)(fvAccum[k] / fvCount), nicheMeanBlend);
                for (int k = 0; k < 4; k++) fvAccum[k] = 0; fvCount = 0;
                foreach (var c in r) if (c.carnivory > 0.5f) { var fv = FormVec(c); for (int k = 0; k < 4; k++) fvAccum[k] += fv[k]; fvCount++; }
                if (fvCount > 0) for (int k = 0; k < 4; k++) T_niche[3, k] = Mathf.Lerp(T_niche[3, k], (float)(fvAccum[k] / fvCount), nicheMeanBlend);
                // Detritivores (rows 4-5) from sn list
                for (int k = 0; k < 4; k++) fvAccum[k] = 0; fvCount = 0;
                foreach (var c in sn) if (c.carnivory <= 0.5f) { var fv = FormVec(c); for (int k = 0; k < 4; k++) fvAccum[k] += fv[k]; fvCount++; }
                if (fvCount > 0) for (int k = 0; k < 4; k++) T_niche[4, k] = Mathf.Lerp(T_niche[4, k], (float)(fvAccum[k] / fvCount), nicheMeanBlend);
                for (int k = 0; k < 4; k++) fvAccum[k] = 0; fvCount = 0;
                foreach (var c in sn) if (c.carnivory > 0.5f) { var fv = FormVec(c); for (int k = 0; k < 4; k++) fvAccum[k] += fv[k]; fvCount++; }
                if (fvCount > 0) for (int k = 0; k < 4; k++) T_niche[5, k] = Mathf.Lerp(T_niche[5, k], (float)(fvAccum[k] / fvCount), nicheMeanBlend);
            }

            // Genus emerge/extinct, guild extinction, and prevD/prevR/prevPop are now handled exclusively
            // by ColonyAnalytics.Scan (the 0.5s scan edge, M4 single-writer). Log() no longer writes any of these
            // so they cannot double-emit. The [LIFE]/[PLANT]/[METRICS] console lines above are kept.
        }

        float[] AvgEff(List<Ent> list)
        {
            var a = new float[F_Count];
            if (list.Count == 0) return a;
            foreach (var c in list) for (int i = 0; i < F_Count; i++) a[i] += c.eff[i];
            for (int i = 0; i < F_Count; i++) a[i] /= list.Count;
            return a;
        }

        public int Population => pop.Count;
        public int Drifters { get { int n = 0; for (int i = 0; i < pop.Count; i++) if (TrophyOf(pop[i]) == 0) n++; return n; } }
        public int Rifters { get { int n = 0; for (int i = 0; i < pop.Count; i++) if (TrophyOf(pop[i]) == 1) n++; return n; } }
        public int Detritivores { get { int n = 0; for (int i = 0; i < pop.Count; i++) if (TrophyOf(pop[i]) == 2) n++; return n; } }
        public float SnowDensity => marineSnow != null ? marineSnow.Average() : 0f;
        public float AvgEnergy { get { if (pop.Count == 0) return 0f; float e = 0f; for (int i = 0; i < pop.Count; i++) e += pop[i].energy; return e / pop.Count; } }
        public bool CurrentsReady => fieldReady;
        public int Colonies { get { var s = new HashSet<int>(); for (int i = 0; i < pop.Count; i++) if (pop[i].vent && pop[i].ventIdx >= 0) s.Add(pop[i].ventIdx); return s.Count; } }
        public float DrifterMass { get { float m = 0f; int n = 0; for (int i = 0; i < pop.Count; i++) if (!pop[i].vent) { m += pop[i].mass; n++; } return n > 0 ? m / n : 0f; } }
        public float RifterMass { get { float m = 0f; int n = 0; for (int i = 0; i < pop.Count; i++) if (pop[i].vent) { m += pop[i].mass; n++; } return n > 0 ? m / n : 0f; } }

        // debug: turn a fraction of the population carnivorous, to watch predation engage without waiting for it to evolve
        public void DebugSeedCarnivory(float frac, float carn, float sense)
        {
            int k = 0;
            for (int i = 0; i < pop.Count; i++)
                if (rng.NextDouble() < frac) { pop[i].carnivory = carn; pop[i].eff[F_Sense] = sense; k++; }
            Debug.Log($"[PRED] seeded {k} carnivores (carn {carn}, sense {sense})");
        }

        // debug: convert a fraction of the population to detritivores, to watch the snow guild engage at once
        public void DebugSeedDetritivory(float frac, float detr, float press)
        {
            int k = 0;
            for (int i = 0; i < pop.Count; i++)
                if (rng.NextDouble() < frac) { pop[i].eff[F_Detritus] = detr; pop[i].eff[F_Photo] = 0f; pop[i].eff[F_Press] = press; k++; }
            Debug.Log($"[DETR] seeded {k} detritivores (detr {detr}, press {press})");
        }

        public bool WarpTo(string genus, string species)            => _warper.WarpTo(genus, species);
        public bool WarpToId(int id)                                 => _warper.WarpToId(id);
        public bool WarpTo(string genus, string species, int plan)  => _warper.WarpTo(genus, species, plan);

        // --- HUD data (read on the panel's sample timer, not per-frame) ---
        public float AvgCarnivory => pop.Count > 0 ? pop.Average(c => c.carnivory) : 0f;
        public float MaxCarnivory => pop.Count > 0 ? pop.Max(c => c.carnivory) : 0f;
        public string PlanktonBandName(int band) => plankton != null ? plankton.BandName(band) : "—";
        public float PlanktonDensity   => plankton != null ? plankton.AverageDensity()  : 0f;
        public float PlanktonTough     => plankton != null ? plankton.AverageTough()    : 0f;
        public float PlanktonToxic     => plankton != null ? plankton.AverageToxic()    : 0f;
        public float PlanktonLight     => plankton != null ? plankton.AverageLight()    : 0f;
        public float PlanktonStructure => plankton != null ? plankton.AverageStructure(): 0f;
        public float PlanktonGrowth    => plankton != null ? plankton.AverageGrowth()   : 0f;
        public float PlanktonDisperse  => plankton != null ? plankton.AverageDisperse() : 0f;
        public int BornTotal => bornTotal;
        public int DiedTotal => diedTotal;
        public int StarvedTotal => starvedTotal;
        public int PredDiedTotal => predDiedTotal;
        public int CrushDiedTotal => crushDiedTotal;
        public int AgeDiedTotal => ageDiedTotal;
        public float AvgLifespan => _analytics.AvgLifespan;
        /// <summary>Per-cause lifespan histogram. Each entry is int[5] indexed by death cause (0=starve/1=hunted/2=pressure/3=age/4=lysis); bucket b covers [b*5, (b+1)*5) seconds. Grows to cover the full observed range. Readers must not mutate.</summary>
        public System.Collections.Generic.IReadOnlyList<int[]> LifeHistogram => _analytics.LifeHistogram;
        /// <summary>Width of each lifespan histogram bucket in seconds.</summary>
        public const float LifeBucketSeconds = 5f;
        /// <summary>Display names for the 5 death causes (indexed 0..4 = starve/hunted/pressure/old age/lysis).</summary>
        public static readonly string[] DeathCauseNames = { "starve", "hunted", "pressure", "old age", "lysis" };
        public float AvgMouth { get { if (pop.Count == 0) return 0f; float m = 0f; for (int i = 0; i < pop.Count; i++) m += pop[i].mouth; return m / pop.Count; } }
        public float AvgBulk { get { if (pop.Count == 0) return 0f; float m = 0f; for (int i = 0; i < pop.Count; i++) m += pop[i].bulk; return m / pop.Count; } }

        public bool WarpToPlant(string name)                         => _warper.WarpToPlant(name);
        public float[] AvgEffAll() => AvgEff(pop);
        public float AvgInvest { get { if (pop.Count == 0) return 0f; float s = 0f; foreach (var c in pop) s += InvestSum(c.eff); return s / pop.Count; } }

        public bool WarpToGenus(string genus)                        => _warper.WarpToGenus(genus);

        public bool WarpToSpecies(string genus, int plan)            => _warper.WarpToSpecies(genus, plan);

        public bool WarpToPosition(float worldX, float worldZ)       => _warper.WarpToPosition(worldX, worldZ);

        // Extract the genus word for a creature, preferring the emergent taxonomy genus; falls back to the first
        // token of Narrative.Name for creatures whose plan/genus is not yet assigned.
        string GenusNameOf(Ent c)
        {
            string genus = _taxonomy.GenusOf(c.plan);
            if (genus != null) return genus;
            string twoArg = Narrative.Name(c.eff, c.carnivory);
            int sp = twoArg.IndexOf(' ');
            return sp > 0 ? twoArg.Substring(0, sp) : twoArg;
        }
    }
}
