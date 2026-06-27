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
    public class OceanColony : MonoBehaviour
    {
        [Header("Population")]
        public int sites = 6, driftPerSite = 4, riftPerSite = 3, maxCount = 5000, seed = 20260621;

        [Header("Energy economy")]
        public float startEnergy = 6f, reproEnergy = 13f;
        public float carryingCap = 3000f;   // density-dependent reproduction brake: reproduction chance falls to 0 as pop -> carryingCap, so births can't run to maxCount no matter how weak/escaped predation is (route-independent fix for the population explosion). maxCount stays the hard safety ceiling.
        public float metabolicRate = 0.25f, mutationRate = 0.12f, energyCap = 16f, disperseBase = 0.12f, disperseCostPerM = 0.002f;
        // larvalScatter: fraction of offspring that broadcast-scatter to a RANDOM vent column at a RANDOM depth (sampling
        // ANY niche) instead of their trophy zone. Makes the spatially-isolated vent niche reachable for live-crossing
        // (most scattered larvae die in the wrong zone; a seed-carrier that lands where a new food is abundant survives
        // and its line assimilates onto it). 0 = byte-identical (off). Live regime ~0.02-0.06.
        public float larvalScatter = 0f;

        [Header("Carrying capacity (shared-flux)")]
        public float productivityScale = 1f;          // fps/population knob: linearly scales emergent yields
        [Range(0, 1)] public float kBlend = 0f;       // 0 = today's flat cap (DEFAULT, behavior-neutral); 1 = pure emergent economy
        public float[] grazeClaim, snowClaim;         // per plankton cell: total grazing pressure this tick (filled PASS 1c)

        [Header("Drifters (plankton grazers)")]
        public float photicTarget = 3f;             // metres below the surface the drifters graze
        public float grazeRate = 6f, grazeImpact = 0.04f, planktonGrowth = 0.3f;   // faster regrowth so a grazed patch recovers before the colony starves (damps the boom-bust)
        public float deepGraze = 0.6f;   // weight a F_Detritus microbe-grazer adds to plankton microbivory (eats co-located deep microbes via the photo branch); inert today because deep plankton biomass ~0 until the deep producers are switched on
        public float planktonRefuge = 0.1f;   // a low-density refuge grazers can't reach -> a patch never strips to zero -> no drifter boom-bust, so the surface supports a large STABLE guild
        public int plantBands = 3;   // depth bands per plankton column (surface / mid / deep) -- the plant kingdom's vertical structure
        public float snowFromDeath = 0.05f;   // fraction of a corpse's mass that sinks as marine snow -- kept LOW so the corpse->snow->detritivore loop is strongly lossy (no sun-independent runaway); the real pump is plankton fallout
        public float fecalToSnow = 0.15f;   // BIOLOGICAL PUMP: fraction of a grazer's ASSIMILATED intake egested as fecal detritus -> marine snow at its own column (sinks to the deep detritivores). Photo + chemo grazers only -- detritivores excluded (no same-trophic self-loop). Strictly lossy: a sub-1 fraction of already-eaten matter, added AFTER energy is banked so it is NEVER debited from the grazer -> D/R economics unchanged. Auto-scales with TOTAL consumption, so a healthy drifter colony genuinely feeds the snow guild.
        public float snowGrazeRate = 2f, snowImpact = 0.05f;   // detritivory: snow -> energy (kept below grazing -> snow is a scarcity subsidy, not richer than sunlight), and how fast it's grazed down
        public float detritusDepth = 130f;                      // the layer detritivores sink to (below the photic zone)
        public int detrPerSite = 2;                             // detritivore founders per site
        public float mouthRef = 0.4f, mouthCapMax = 3f;   // mouth gape that yields ~1x feeding; saturation ceiling
        public float carnivoryMut = 0.03f, predGain = 3f, predLethality = 0.5f, predHalf = 1.5f;   // predation: meat->energy, hunting->mortality. predHalf = half-saturation of the predation-MORTALITY term (type-II response): bounds runaway local predator pressure so over-predation can't crash prey then predator (boom-bust guardrail; behavior-neutral while carnivory~0)
        [Range(0f, 1f)] public float predConserve = 0f;   // 0 = TODAY: HUNT mints FREE crowd-proportional energy from preyMass (byte-identical). 1 = CONSERVED: this FRACTION of each hunter's bite is drawn from a FINITE per-cell prey-ENERGY pool (c.energy is the conserved currency; mass is immutable post-birth) and debited back to real prey one tick later, energy-weighted. Ramp 0->1 live to confirm the single ball DISPERSES and the colony does NOT collapse.
        public float predKillBoost = 0f;   // OPTIONAL lever (OFF by default -> byte-neutral). Amplifies the predation-DEATH roll so crowds become LETHAL, not just drained: risk *= (1 + predConserve*predKillBoost). Raise only AFTER predConserve is ramped, to restore visible cause-1 predation deaths or add lethal-crowd dispersal. 0 -> x1 -> identical kill rate.
        public float[] nicheCapFrac = { 0.60f, 0.12f, 0.30f };   // PER-GUILD carrying-cap fractions of carryingCap, by trophy [0=photo/drifters, 1=chemo/rifters, 2=detritus/snow]. The density brake is per-GUILD so the dominant guild can't crowd the small guilds out of one shared cap (each is bounded by its own resource share).
        [Range(0f, 1f)] public float densityBrake = 1f;   // ARTIFICIAL density brake strength. 1 = full (reproduction -> 0 as a guild fills its carryingCap share); 0 = REMOVED -> reproduction is purely energy/food-gated and the colony self-limits at the NATURAL food carrying capacity (no artificial governor; maxCount stays only as a hard perf safety ceiling).
        public float carnUpkeep = 0.6f;   // hunting apparatus + activity: predation is metabolically expensive -> a trophic pyramid, not all-apex
        public float sizeDefense = 2.5f;   // how strongly mass protects against predation -- size is a BIG help, not an absolute shield
        public float crushMargin = 0.15f, crushRate = 2f, crushHeal = 0.4f;   // pressure CRUSH: structural damage past tolerance+margin, heals in safe water
        public float electroKill = 0.6f, lateralEvade = 0.7f;   // electroreception -> hunting bonus (pinpoint kill); lateral line -> evade the strike
        public float huntBase = 0.3f;   // hunt-acuity FLOOR (was a hardcoded 0.8): keep LOW so Perception/senses dominate acuity -- a near-blind carnivore hunts poorly, so senses get SELECTED and the blanket predation pressure falls (prey get room to evolve evasion). The detect-vs-evade arms race lives in this number.
        public float senseEvade = 0.6f;   // prey use their LONG-RANGE senses (sight/smell = Perception) to detect a predator and slip away -- senses pay off for PREY, not just hunters. Two-sided: senses now selected for BOTH hunting AND evading -> the sensory arms race actually ignites (and prey that can't sense get eaten).
        public float forageSense = 0.8f;   // senses find FOOD too: a keen forager (high Perception) locates + exploits richer patches -> more intake. This is the BASE payoff that lifts senses off the floor for everyone who eats; once senses are worth having, hunting-by-sense + evading-by-sense become viable on top (breaks the bootstrap deadlock without seeding predators).
        public float baroWobble = 18f;   // pressure SENSE: poor baroreception -> you can't hold your depth (drift off-layer, toward the crush)
        public float neutralDensity = 4f, buoyancyForce = 2.5f, densityCrushScale = 0.06f;   // density: buoyancy (gas floats, solid sinks) + crush resistance
        public float lightDepth = 80f;   // sunlight fades to dark by this depth -> vision dies below it, the deep must use other senses
        public float ventGrazeRate = 60f, ventGrazeImpact = 0.1f, matCap = 2.5f, matGrowth = 0.7f;   // vent yield high enough that a vent feeds a small COLONY (the share-split keeps total depletion constant regardless of grazer count, so no boom-bust)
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
        // Leg A FarTick form-fitness dials (Task 12). ALL default to 0 = identity (byte-identical to pre-Task-12 behavior).
        public float swimCostK = 0f;       // A2: niche-gated propulsion drag-tax multiplier (sessile guilds gated to ≈0)
        public float escapeAgility = 0f;   // A3: agile-escape factor; multiplies (1+sizeDefense*bulk) -- armored OR fast
        public float huntAgility = 0f;     // A4: hunt-acuity bonus for streamlined predators
        public float reachFromSpeed = 0f;  // A1: opt-in speed-to-probe-radius coupling (default 0 = step-length only)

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
        // Leg C cosine speciation: species = cosine cluster around a founding archetype body vector.
        // A child stays in its parent's species while cosine(child, archetype) >= speciesThreshold.
        // Mirror-flip-robust: a single-axis jump (e.g. asymmetry 0.49→0.51) barely moves the 7-D cosine.
        // Archetype is set ONCE (the founding form) and never updated: divergence is measured cumulatively
        // from the species origin, so each new split founds a fresh cluster around the diverging body.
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
        /// <summary>Live (non-null) genus count; updated in the 8s census window. OBSERVATIONAL.</summary>
        public int SpeciesGenera { get; private set; }
        // P0 plant scaffold: the species-mean-field registry (tens of records, not per-cell). Wired into
        // nothing yet -- memory-only until P2 evolution / P3 grazer adapter / P4 speciation read it.
        readonly List<PlantSpeciesState> plantSpecies = new List<PlantSpeciesState>();
        // Leg C churn tracking (gated by logBins): births per 8s window where child inherited parent's plan
        int _churnInherited, _churnTotal;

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
        // OBSERVATION-ONLY (byte-neutral): parent->child trophy transition counts this 8s window. [row=parent c.troph,
        // col=child ct]. Diagonal = inherited trophy; off-diagonal = a lineage switching food type (trophic mobility).
        // Incremented once per birth in Reproduce (no new TrophyOf call); zeroed after the [TROPHY] emit each window.
        readonly int[,] trophTrans = new int[3, 3];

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

        // --- MOBILITY snapshot (read by AnalyticsScreen MOBILITY tab; pure copy, byte-neutral to sim) ---
        public struct TrophyStats
        {
            public int dietPhoto, dietChemo, dietSnow;     // realized-diet guild counts (who actually eats what this window)
            public int traitPhoto, traitChemo, traitSnow;  // trait/tribe guild counts (genetic trophy; "born as")
            public int inTransit;                          // creatures whose realized diet-guild != their trait trophy
            public float mixPhoto, mixDeep, mixChemo, mixSnow, mixHunt, mixBacteria;  // population intake-fraction by source (sums to ~1)
            // purity = 1 - meanMix where meanMix is the per-creature mean Herfindahl mixotrophy index
            // (meanMix = 0 → pure specialists; higher → broader diets).  purity 1.0 = pure specialists; lower = generalists.
            public float purity;
            public int[] trans;   // length 9, row-major 3×3 parent-trophy -> child-trophy (0=photo,1=chemo,2=detritus); alloc once
            public int switches;  // off-diagonal sum this window (= lineage crossings)
            public int births;    // denominator = sum of all trans[] entries (total births recorded in trophTrans this window)
        }
        /// <summary>Latest [TROPHY] window snapshot; updated each census pass. Read by AnalyticsScreen MOBILITY tab.</summary>
        public TrophyStats Trophy;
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

        // One entity = one data record. No GameObject, no Rigidbody.
        class Ent
        {
            public int id; public Vector3 pos; public float speed; public float energy; public float mass;
            public BodyGenome genome; public bool vent; public int ventIdx; public float prox; public int parts; public float[] eff; public int gen; public float area; public float carnivory; public float integrity; public float density; public float mouth; public float bulk; public float bornTime;
            public float intakeThisTick, burnThisTick;   // per-tick scratch for [CAP] log (overwritten each tick; no reset needed on reuse)
            // OBSERVATION-ONLY (byte-neutral): per-source intake this tick, indexed by Src. Allocated lazily in
            // ResetEnt and zeroed each tick alongside intakeThisTick. ~SrcCount*4B/Ent; never read by selection.
            public float[] inSrc;
            public int births;   // analytics counter: how many offspring this individual has produced (never read by selection)
            // Leg A form cache (Task 11): cached from Morpho at birth, consumed by FarTick form-fitness terms (Tasks 12+)
            public float fineness, girth, propArea, asymmetry, compactness, swimProxy, agility;
            public int plan = -1;   // Leg C cosine cluster index (unbounded); -1 = not yet assigned
            public float[] genoVec; // cached whole-genome fingerprint (body-plan + eff + carnivory genes, fixed for life) for species clustering / centroid
            // Perf cache: pre-move plankton cell shared by PASS 1b/1c (hoisted; same value, computed once).
            public int cellPre;
            // Perf cache: eff[]-immutable invariants. eff never mutates during a creature's life (reproduction
            // allocates a NEW child array via MutateEff; the parent's eff is never written), so InvestSum/TrophyOf
            // are constant per creature. Set once in ResetEnt (the single live-creature chokepoint). == the
            // function-of-c.eff values everywhere they replace.
            public float invSum;
            public int troph;
        }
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
        readonly Dictionary<int, Swimmer> avatars = new();
        readonly HashSet<int> nearIds = new();
        readonly List<int> toCull = new();
        Transform viewer;
        ParticleSystem haze;

        [Header("Inspector")]
        public float pickRadius = 55f;          // hold Left Alt + point near a creature to inspect it
        Ent picked; bool inspecting; FirstPersonController fpc; GUIStyle inspStyle;

        void Start()
        {
            rng = new System.Random(seed);
            navRng = new System.Random(99173);    // determinism: reset per run (static/persistent state otherwise carries across editor play sessions)
            BodyGenome.ResetGeneRng();             // determinism: reset per run (static field persists under fast-enter-play-mode / disabled domain reload)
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
            fpc = FindFirstObjectByType<FirstPersonController>();    // disabled while inspecting so the mouse is a pointer
            System.Threading.Tasks.Task.Run(() => { var f = new OceanField(sampler, sampler.Settings); field = f; fieldReady = true; });
            plankton = new PlanktonField(sampler.Settings.worldSize, 256, seed + 7, 1f,
                sampler.Settings.equatorZ, sampler.Settings.poleDistance, plantBands, seaY, sampler) { baseGrowth = planktonGrowth };
            marineSnow = new MarineSnowField(sampler.Settings.worldSize, 256);
            preyMass = new float[plankton.Cells]; predPressure = new float[plankton.Cells];
            preyEnergy0    = new float[plankton.Cells]; prevPreyEnergy0 = new float[plankton.Cells];
            preyEnergyPool = new float[plankton.Cells];
            huntTake       = new float[plankton.Cells]; prevHuntTake    = new float[plankton.Cells];
            grazeClaim = new float[plankton.Cells]; snowClaim = new float[plankton.Cells];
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
            BuildHaze();
            // Seeding deferred (OceanFood places vents in its own Start; component order isn't guaranteed).
        }

        bool seeded; float seedWait;

        void SeedColony()
        {
            int nv = (food != null) ? food.Vents.Count : 0;
            sumProx = new float[Mathf.Max(1, nv)];
            ventMat = new VentMat(Mathf.Max(1, nv), matCap, seed + 11) { growth = matGrowth };
            int s = Mathf.Clamp(nv > 0 ? nv : 1, 1, sites);
            // All founders descend from ONE canonical body plan (a shared common ancestor): each gets a
            // Clone so they're independent for mutation but identical at birth. Body diversity then EMERGES
            // via mutation + selection over generations instead of being seeded at frame 0. Tribes differ
            // only by trophy (StarterEff/VentFounderEff/DetrFounderEff), so the colony starts as ~3 species.
            var starter = BodyGenome.Random(rng);
            for (int k = 0; k < s; k++)
            {
                Vector3 v = (nv > 0) ? food.Vents[k] : new Vector3(1739f, 0f, 8696f);
                float ventPress = Mathf.Clamp01((seaY - v.y) / pressDepth);       // adapt vent founders to the vent's ACTUAL depth
                float detrPress = Mathf.Clamp01(detritusDepth / pressDepth);      // and snow-eaters to the snow layer's depth
                Vector3 photic = new Vector3(v.x, seaY - photicTarget, v.z);
                for (int i = 0; i < driftPerSite; i++)
                    Add(starter.Clone(), photic + new Vector3(Rand(22f), Rand(6f), Rand(22f)), startEnergy, false, StarterEff(F_Photo));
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
            e.energy      = energy;
            e.genome      = g;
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
            e.propArea    = m.propArea;
            e.asymmetry   = m.asymmetry;
            e.compactness = m.compactness;
            e.swimProxy   = m.swimProxy;
            // agility: compact + streamlined = agile; heavy = slow to turn (mass ~ inertia)
            e.agility     = (1f + agilK * m.compactness) * StreamlineOf(m) / (1f + massAgilK * m.mass);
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
        }

        Ent Add(BodyGenome g, Vector3 at, float energy, bool vent, float[] eff = null, int gen = 0, float carnivory = 0f, int prevPlan = -1)
        {
            var m = g.Measure();   // single walk for all five morphometric aggregates
            // audit #15: reuse a pooled Ent if available (full reset below), else allocate fresh.
            var e = entPool.Count > 0 ? entPool.Pop() : new Ent();
            float[] effArr = eff ?? (effPool.Count > 0 ? effPool.Pop() : new float[F_Count]);
            if (eff == null) System.Array.Clear(effArr, 0, effArr.Length);   // zero pooled array (it held a dead creature's effs)
            ResetEnt(e, g, at, energy, vent, effArr, gen, carnivory, nextId++, m);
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

        // Streamline multiplier: slender bodies (high fineness) cruise faster; stubby ones pay drag.
        // Maps fineness [1.5, 8] → [0.7, 1.3]. Used by ResetEnt to set e.agility at birth.
        float StreamlineOf(Morpho m) => Mathf.Lerp(0.7f, 1.3f, Mathf.InverseLerp(1.5f, 8f, m.fineness));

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
            FarTick(dt);
            SampleBirthRate(dt);   // watch for sudden extreme birth-rate spikes
            SampleAnalytics(dt);   // analytics epoch clock (M5); gated by AnalyticsWanted, phase 2 fills real scan
            logTimer += dt;
            if (logTimer >= 8f) { logTimer = 0f; RecomputeBinQuantiles(); Log(); }   // 8s (was 4s): halves the heavy [LIFE] LINQ+census log spike
        }

        // Birth-rate watch: each interval, report births/sec (overall + by child energy base) and WARN on a sudden
        // spike (>= birthSpikeFactor x the previous interval, above birthSpikeFloor). Cheap: plain counters, one log/s.
        void SampleBirthRate(float dt)
        {
            birthRateTimer += dt;
            if (birthRateTimer < birthRateInterval) return;
            float secs = birthRateTimer; birthRateTimer = 0f;
            float rate = (bornPhotoI + bornChemoI + bornDetrI) / secs;
            float ph = bornPhotoI / secs, ve = bornChemoI / secs, sn = bornDetrI / secs;
            BirthRatePhotic = ph; BirthRateVent = ve; BirthRateSnow = sn;   // expose for analytics chart (OBSERVATION-ONLY)
            if (birthRateLog) Debug.Log($"[BIRTHS] {rate:F0}/s  photic {ph:F0} vent {ve:F0} snow {sn:F0}  | pop {pop.Count}");
            if (prevBirthRate >= 1f && rate >= birthSpikeFloor && rate >= prevBirthRate * birthSpikeFactor)
            {
                string g = (bornDetrI >= bornPhotoI && bornDetrI >= bornChemoI) ? "snow-eaters" : (bornChemoI >= bornPhotoI ? "rifters" : "drifters");
                Debug.LogWarning($"[BIRTHSPIKE] {rate:F0}/s (x{rate / Mathf.Max(prevBirthRate, 1f):F1} jump) driven by {g} | photic {ph:F0}/s vent {ve:F0}/s snow {sn:F0}/s | pop {pop.Count}");
            }
            prevBirthRate = rate;
            bornPhotoI = bornChemoI = bornDetrI = 0;
        }

        // Near-field LOD: entities within nearRadius of the camera get a visible body that follows their
        // data record; it's despawned when they leave. Only the near handful exist as GameObjects --
        // everyone else stays pure data. (Kinematic avatars for now; real near-field physics is next.)
        void Update()
        {
            if (!seeded) return;
            if (viewer == null) { var cam = Camera.main; if (cam == null) return; viewer = cam.transform; }
            Vector3 center = viewer.position;
            float addR2 = nearRadius * nearRadius, keepR2 = (nearRadius * 1.15f) * (nearRadius * 1.15f);   // hysteresis: add within nearRadius, keep until 1.15x -> no rebuild churn at the view edge

            nearIds.Clear();
            for (int i = 0; i < pop.Count; i++)
            {
                var e = pop[i];
                float d2 = (e.pos - center).sqrMagnitude;
                if (d2 >= keepR2) continue;
                nearIds.Add(e.id);
                if (avatars.TryGetValue(e.id, out var sw)) { if (sw != null) { e.pos = SwimCenter(sw); float over = e.pos.y - (seaY - 1.5f); if (over > 0f) { for (int k = 0; k < sw.drags.Count; k++) { var prb = sw.drags[k].rb; if (prb == null) continue; prb.position -= new Vector3(0f, over, 0f); var pv = prb.linearVelocity; if (pv.y > 0f) { pv.y = 0f; prb.linearVelocity = pv; } } e.pos.y = seaY - 1.5f; } sw.desiredHeading = FoodHeading(e); sw.waterVel = CurrentVel(e.pos); } }   // physics drives position; the current CARRIES the body (drift) and the gait pushes against the water (swim)
                else if (d2 < addR2 && avatars.Count < maxAvatars) avatars[e.id] = MakeAvatar(e);
            }

            // Always reap avatars whose entity is no longer in range OR has died (orphans). The old
            // `avatars.Count > nearIds.Count` gate skipped this in dense areas, leaving dead-entity bodies
            // un-culled and -- crucially -- UNCLAMPED, so they drifted free and floated up through the surface.
            toCull.Clear();
            foreach (var kv in avatars) if (!nearIds.Contains(kv.Key)) toCull.Add(kv.Key);
            for (int i = 0; i < toCull.Count; i++)
            {
                var id = toCull[i]; var sw = avatars[id];
                if (sw != null) { var smr = sw.GetComponentInChildren<SkinnedMeshRenderer>(); if (smr != null) { CreatureSkin.Return(smr.sharedMesh); skinnedCount--; } Destroy(sw.gameObject); }
                avatars.Remove(id);
            }

            // plankton haze around the player -- thicker where the bloom is richer
            if (haze != null && plankton != null)
            {
                haze.transform.position = new Vector3(center.x, seaY - 4f, center.z);
                int hband = plankton.BandOf(seaY - center.y);
                var em = haze.emission; em.rateOverTime = plankton.DensityAt(center.x, center.z, hband) * 700f;
                float tg = plankton.ToughAt(center.x, center.z, hband), tx = plankton.ToxicAt(center.x, center.z, hband);
                Color hc = new Color(0.42f, 0.85f, 0.5f, 0.5f);                  // soft green
                hc = Color.Lerp(hc, new Color(0.60f, 0.66f, 0.72f, 0.55f), tg);  // grey = tough
                hc = Color.Lerp(hc, new Color(0.72f, 0.40f, 0.78f, 0.55f), tx);  // purple = toxic
                var hm = haze.main; hm.startColor = hc;
            }
            UpdateInspector();
        }

        // Hold Left Alt: free the cursor (disable the FPC) and turn the mouse into a pointer that picks
        // the nearest creature on screen, showing its name, generation, and full evolved trait profile.
        void UpdateInspector()
        {
            var kb = Keyboard.current; var ms = Mouse.current;
            if (kb == null || ms == null) return;
            if (kb.leftAltKey.wasPressedThisFrame)   // toggle inspect mode (frees the cursor)
            {
                inspecting = !inspecting;
                if (fpc != null) fpc.enabled = !inspecting;
                Cursor.lockState = inspecting ? CursorLockMode.None : CursorLockMode.Locked;
                Cursor.visible = inspecting;
                if (!inspecting) picked = null;
            }
            if (inspecting)
            {
                if (ms.leftButton.wasPressedThisFrame)
                    picked = PickNearest(ms.position.ReadValue());   // on a creature -> select; empty water -> null (deselect)
                else if (picked != null && !StillPickable(picked)) picked = null;   // selection died or swam out of range
            }

            // glow the selected creature's body; clear the previously-highlighted one
            int curId = (inspecting && picked != null) ? picked.id : -1;
            if (curId != highlightedId) { ApplyHighlight(highlightedId, 0f); highlightedId = curId; }
            if (curId != -1) ApplyHighlight(curId, 1f);   // (re)apply each frame in case the avatar was rebuilt
        }

        void ApplyHighlight(int id, float v)
        {
            if (id < 0) return;
            if (!avatars.TryGetValue(id, out var sw) || sw == null) return;
            var mpb = new MaterialPropertyBlock();
            foreach (var r in sw.GetComponentsInChildren<Renderer>())
            {
                r.GetPropertyBlock(mpb);
                mpb.SetFloat(ID_Highlight, v);
                r.SetPropertyBlock(mpb);
                mpb.Clear();
            }
        }

        bool StillPickable(Ent e)
        {
            if (e == null || viewer == null) return false;
            if ((e.pos - viewer.position).sqrMagnitude >= nearRadius * nearRadius) return false;
            for (int i = 0; i < pop.Count; i++) if (pop[i] == e) return true;
            return false;
        }

        Ent PickNearest(Vector2 screenPos)
        {
            var cam = Camera.main; if (cam == null) return null;
            Vector3 center = viewer != null ? viewer.position : cam.transform.position;
            float r2 = nearRadius * nearRadius, pr = Mathf.Max(pickRadius, 130f), bestD = pr * pr; Ent best = null;
            for (int i = 0; i < pop.Count; i++)
            {
                var e = pop[i];
                if (!avatars.ContainsKey(e.id)) continue;          // only pick VISIBLE creatures (those with a body), not data-only records
                if ((e.pos - center).sqrMagnitude >= r2) continue;
                Vector3 sp = cam.WorldToScreenPoint(e.pos);
                if (sp.z <= 0f) continue;
                float dd = (new Vector2(sp.x, sp.y) - screenPos).sqrMagnitude;
                if (dd < bestD) { bestD = dd; best = e; }
            }
            return best;
        }

        void OnGUI()
        {
            if (!inspecting) return;
            GUI.depth = -100;   // draw the inspect modal above the other HUD panels
            int fs = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 30f), 24, 46);
            if (inspStyle == null || inspStyle.fontSize != fs)
            {
                inspStyle = new GUIStyle(GUI.skin.box) { richText = true, alignment = TextAnchor.UpperLeft, fontSize = fs, padding = new RectOffset(14, 14, 12, 12) };
                inspStyle.normal.textColor = Color.white;
            }
            GUI.Label(new Rect(12, Screen.height - 30, 680, 26), "<b>INSPECT</b>  click a creature to select · click water to clear · Alt toggles / flies", inspStyle);
            if (picked == null) return;
            var cam = Camera.main; if (cam == null) return;
            Vector3 sp = cam.WorldToScreenPoint(picked.pos);
            if (sp.z <= 0f) return;                  // selected creature is behind the camera
            float guiY = Screen.height - sp.y;       // GUI space (y down)
            float box = Mathf.Clamp(1200f / sp.z, 30f, 180f);   // approx on-screen size, for panel placement (body is highlighted via the shader)
            var e = picked;
            string diet = e.carnivory > 0.66f ? "apex predator" : e.carnivory > 0.25f ? "omnivore" : "grazer";
            string body =
                $"<b>{FullNameOf(e)}</b>\n" +
                $"gen {e.gen}   {(e.vent ? "rifter" : "drifter")} · {diet}   energy {e.energy:F1}   mass {e.mass:F2}   hull {(e.integrity * 100f):F0}%\n" +
                $"density {e.density:F1} ({(e.density < 3.4f ? "buoyant" : e.density > 5f ? "dense" : "neutral")})\n" +
                $"{Narrative.Describe(e.eff, e.vent)}\n" +
                $"met {e.eff[F_Met]:F2}  feed {e.eff[F_Feed]:F2}  loco {e.eff[F_Loco]:F2}  det {e.eff[F_Detritus]:F2}\n" +
                $"mouth {e.mouth:F2}  bulk {e.bulk:F2}  mass {e.mass:F2}  parts {e.parts}\n" +
                $"crack {e.eff[F_Crack]:F2}  detox {e.eff[F_Detox]:F2}  press {e.eff[F_Press]:F2}\n" +
                $"baro {e.eff[F_Baro]:F2}  carnivory {e.carnivory:F2}\n" +
                $"senses ({SeesBy(e)}) — eye {e.eff[F_Sense]:F2} nose {e.eff[F_Smell]:F2} line {e.eff[F_Lateral]:F2} spark {e.eff[F_Electro]:F2}";
            var content = new GUIContent(body);
            Vector2 sz = inspStyle.CalcSize(content);
            // Place the panel in the roomy quadrant AWAY from the creature (never over it); solid opaque backing so it reads over the busy 3D scene.
            float gx = sp.x < Screen.width * 0.5f ? sp.x + box * 0.5f + 12f : sp.x - box * 0.5f - 12f - sz.x;
            gx = Mathf.Clamp(gx, 6f, Screen.width - sz.x - 6f);
            float gy = guiY < Screen.height * 0.5f ? guiY + 12f : guiY - 12f - sz.y;
            gy = Mathf.Clamp(gy, 6f, Screen.height - sz.y - 6f);
            var insPrev = GUI.color; GUI.color = new Color(0.04f, 0.06f, 0.09f, 0.98f);
            GUI.DrawTexture(new Rect(gx - 4f, gy - 4f, sz.x + 8f, sz.y + 8f), Texture2D.whiteTexture);   // opaque backing -> readable over the scene
            GUI.color = insPrev;
            GUI.Label(new Rect(gx, gy, sz.x, sz.y), content, inspStyle);
        }


        // a swimmer's true position is the centroid of its articulated parts (the root holds no rigidbody)
        Vector3 SwimCenter(Swimmer sw)
        {
            Vector3 c = Vector3.zero; int n = 0;
            for (int i = 0; i < sw.drags.Count; i++) if (sw.drags[i].rb != null) { c += sw.drags[i].rb.position; n++; }
            return n > 0 ? c / n : sw.transform.position;
        }

        // --- hunt-kill flash: a brief red pop at a NEAR-FIELD predation kill so kills read as events ---
        HuntFlash[] flashPool; int flashNext; const int FlashPoolN = 24;
        void HuntFlashAt(Vector3 pos)
        {
            if (flashPool == null)   // lazy build a small round-robin pool of unlit-red spheres
            {
                flashPool = new HuntFlash[FlashPoolN];
                var sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Universal Render Pipeline/Lit");
                var mat = new Material(sh) { color = new Color(1f, 0.18f, 0.12f) };
                for (int i = 0; i < FlashPoolN; i++)
                {
                    var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    go.name = "HuntFlash";
                    var cl = go.GetComponent<Collider>(); if (cl != null) Destroy(cl);   // visual only, no physics
                    go.GetComponent<Renderer>().sharedMaterial = mat;
                    go.transform.SetParent(transform, false);
                    go.SetActive(false);
                    flashPool[i] = go.AddComponent<HuntFlash>();
                }
            }
            flashPool[flashNext].Pop(pos);
            flashNext = (flashNext + 1) % FlashPoolN;
        }

        Swimmer MakeAvatar(Ent e)
        {
            var go = SwimmerBuilder.Develop(e.genome, e.pos, 1f, out var sw);   // size is intrinsic to the (now larger) parts -> no extra mass-scaling; mass stays visible
            go.name = e.vent ? "Rifter~" : (TrophyOf(e) == 2 ? "Snow~" : "Drifter~");
            go.transform.SetParent(transform, true);
            Color col = e.vent ? new Color(1f, 0.5f, 0.2f) : (TrophyOf(e) == 2 ? new Color(0.82f, 0.85f, 0.92f) : new Color(0.45f, 0.85f, 0.55f));
            // HUNTER TINT: blend the guild colour toward predator-red by carnivory, so hunters are visible at a glance
            // (herbivore -> its guild colour; committed carnivore -> red). carnivory*1.5 so even mid-carnivores read clearly.
            col = Color.Lerp(col, new Color(0.95f, 0.13f, 0.1f), Mathf.Clamp01(e.carnivory * 1.5f));
            if (skinnedCount < MaxSkins && CreatureSkin.Build(sw.builds, go.transform, CreatureMat(), out _))
            {
                skinnedCount++;
                foreach (var mr in go.GetComponentsInChildren<MeshRenderer>()) mr.enabled = false;   // smooth skinned body replaces the phase-1 ellipsoids (cap bounds the cost; the rest stay ellipsoids)
            }
            Tint(go, col);
            return sw;
        }

        static Material _creatureMat;
        static Material CreatureMat()
        {
            if (_creatureMat == null)
            {
                var sh = Shader.Find("ProceduralWorld/CreatureLit") ?? Shader.Find("Universal Render Pipeline/Lit");
                _creatureMat = new Material(sh) { enableInstancing = true };
            }
            return _creatureMat;
        }

        static readonly int ID_GuildColor = Shader.PropertyToID("_GuildColor");
        static readonly int ID_Thickness  = Shader.PropertyToID("_Thickness");
        static readonly int ID_Highlight  = Shader.PropertyToID("_Highlight");
        int highlightedId = -1;
        int skinnedCount; const int MaxSkins = 18;   // cap concurrent skinned-loft bodies; the rest stay phase-1 ellipsoids

        void Tint(GameObject go, Color c)
        {
            var mpb = new MaterialPropertyBlock();
            foreach (var r in go.GetComponentsInChildren<Renderer>())   // MeshRenderer (phase 1) AND SkinnedMeshRenderer (phase 2)
            {
                r.GetPropertyBlock(mpb);
                mpb.SetColor(ID_GuildColor, c);
                mpb.SetFloat(ID_Thickness, ThicknessOf(r));
                r.SetPropertyBlock(mpb);
                mpb.Clear();
            }
        }

        // Thin Surface plates read as translucent fins (~0); chunky Segments opaque (~1).
        // A skinned body is uniform per-creature (one renderer) -> default solid.
        static float ThicknessOf(Renderer r)
        {
            if (r is SkinnedMeshRenderer) return 1f;
            Vector3 s = r.transform.localScale;
            float footprint = Mathf.Max(0.001f, 0.5f * (Mathf.Abs(s.x) + Mathf.Abs(s.z)));
            return Mathf.Clamp01(Mathf.InverseLerp(0.12f, 0.6f, Mathf.Abs(s.y) / footprint));
        }

        // The plankton made visible: a drifting green haze of motes in the surface layer around the
        // player, emitted thicker where the bloom is richer. This is the food the grazers swim through.
        void BuildHaze()
        {
            var go = new GameObject("PlanktonHaze");
            go.transform.SetParent(transform, false);
            haze = go.AddComponent<ParticleSystem>();
            var main = haze.main;
            main.loop = true; main.startLifetime = 4.5f; main.startSpeed = 0.25f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 1.3f);
            main.startColor = new Color(0.42f, 0.85f, 0.5f, 0.5f);   // green plankton motes
            main.maxParticles = 1400;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = 0f;
            var sh = haze.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(150f, 16f, 150f);
            var em = haze.emission; em.rateOverTime = 0f;
            var rend = haze.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.material = HazeSprite();
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        static Material _hazeMat;
        static Material HazeSprite()
        {
            if (_hazeMat != null) return _hazeMat;
            const int S = 16; var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            var px = new Color32[S * S]; Vector2 ctr = new Vector2(S * 0.5f, S * 0.5f);
            for (int y = 0; y < S; y++) for (int x = 0; x < S; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), ctr) / (S * 0.5f);
                px[y * S + x] = new Color(1f, 1f, 1f, Mathf.SmoothStep(1f, 0f, Mathf.Clamp01(d)));
            }
            tex.SetPixels32(px); tex.Apply();
            return _hazeMat = new Material(Shader.Find("Sprites/Default")) { mainTexture = tex };
        }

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
                    predPressure[cell] += c.carnivory * c.carnivory * (huntBase * Mathf.Clamp01(1f - (seaY - c.pos.y) / lightDepth) + Perception(c) + electroKill * c.eff[F_Electro]) + huntAgility * c.agility;   // carnivory^2 (only committed carnivores hunt); huntBase floor now LIGHT-GATED so the innate hunt fails in the dark -> only smell/electro predators threaten prey in the deep -> the dark is a prey REFUGE. + A4 agility (huntAgility=0 -> identity)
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

            // PASS 1c -- shared-flux claims: each grazer's pressure on its plankton cell + snow column,
            // so feeding can fall ~1/N as a cell fills (emergent carrying capacity). Same grid + same
            // weight the feed uses (feedArea * herb * eff[F_*]) -- Task 3 will divide by this total.
            // Uses plankton.CellOf which wraps GridMath.CellOf(...) -- same index as PASS 1b/feed.
            if (grazeClaim != null)
            {
                System.Array.Clear(grazeClaim, 0, grazeClaim.Length);
                System.Array.Clear(snowClaim, 0, snowClaim.Length);
                for (int i = 0; i < pop.Count; i++)
                {
                    var c = pop[i];
                    int cell = c.cellPre;   // perf: reuse the pre-move cell computed in PASS 1b (same position; identical index as PASS 1b)
                    float herb = 1f - c.carnivory * c.carnivory;
                    float feedArea = Mathf.Clamp(c.mouth / mouthRef, 0f, mouthCapMax);   // same formula as PASS 2 feedArea
                    float w = feedArea * herb;
                    float micro = Microbivory(c);   // SAME expression as the feed pass -> claim + intake share can't drift
                    if (micro > 0.01f)             grazeClaim[cell] += micro * w;
                    if (c.eff[F_Detritus] > 0.01f) snowClaim[cell]  += c.eff[F_Detritus] * w;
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
                if (!avatars.ContainsKey(c.id)) Move(c, cDt);   // far bodies move by the gradient; the visible near bodies move by their OWN physics -- the whole point
                // audit #13: cache post-move cell + perception + acuity ONCE per creature (positions are now final for this tick)
                int cCell = plankton.CellOf(c.pos.x, c.pos.z);
                float cPerc = Perception(c);
                float cAcuity = c.carnivory * c.carnivory * (huntBase * Mathf.Clamp01(1f - (seaY - c.pos.y) / lightDepth) + cPerc + electroKill * c.eff[F_Electro]);   // carnivory^2 + LIGHT-GATED huntBase floor (matches predPressure): the innate hunt fails in the dark, so the deep is a prey refuge; smell/electro still hunt there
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
                    float grazeable = Mathf.Max(0f, dens - planktonRefuge);   // can't graze below the refuge -> plankton always recovers -> no crash
                    float palat = Palatability(Mathf.Clamp01(c.eff[F_Crack]), Mathf.Clamp01(c.eff[F_Detox]),
                                               plankton.ToughAt(c.pos.x, c.pos.z, pband), plankton.ToxicAt(c.pos.x, c.pos.z, pband));
                    float stockGain = grazeRate * grazeable * palat * micro * fe * feedArea * herb * cDt;
                    // FLUX path: split grazeable stock ~1/N; lone grazer -> share~1 (founder floor via max(claim,w))
                    int pcell = plankton.CellOf(c.pos.x, c.pos.z);
                    float pw = micro * feedArea * herb;
                    float pshare = pw / Mathf.Max(grazeClaim != null ? grazeClaim[pcell] : pw, pw);
                    float fluxGain = grazeRate * productivityScale * grazeable * pshare * palat * fe * cDt;
                    float photoIntake = Mathf.Lerp(stockGain, fluxGain, kBlend);
                    c.energy += photoIntake;
                    c.intakeThisTick += photoIntake;
                    // OBSERVATION-ONLY (byte-neutral): split photoIntake into surface-plankton vs deep-microbe by the
                    // same photic share the fecal pump uses (c.eff[F_Photo]/micro). micro is in scope (declared above).
                    float surfShare = c.eff[F_Photo] / Mathf.Max(1e-4f, micro);
                    c.inSrc[(int)Src.Photo]       += photoIntake * surfShare;
                    c.inSrc[(int)Src.DeepMicrobe] += photoIntake * (1f - surfShare);
                    // fecal pump scaled by the PHOTIC share so a pure surface phototroph egests as before, but a deep
                    // microbe-grazer (F_Detritus-driven micro) mints ~0 fresh snow -> no sun-independent snow runaway.
                    if (marineSnow != null && fecalToSnow > 0f) marineSnow.Produce(c.pos.x, c.pos.z, photoIntake * fecalToSnow * (c.eff[F_Photo] / Mathf.Max(1e-4f, micro)));   // fecal pump: egest a lossy share of assimilated plankton as snow into this column -> sinks to the deep detritivores
                    float stockDep = grazeImpact * grazeable * palat * micro * feedArea * herb * cDt;
                    float fluxDep  = grazeImpact * grazeable * pshare * palat * cDt;
                    plankton.Deplete(c.pos.x, c.pos.z, pband, Mathf.Lerp(stockDep, fluxDep, kBlend));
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
                    float chemoIntake = ventGrazeRate * B * share * palat * fe * herb * cDt;
                    c.energy += chemoIntake;
                    c.intakeThisTick += chemoIntake;
                    c.inSrc[(int)Src.Bacteria] += chemoIntake;   // OBSERVATION-ONLY: mat-grazing = eating bacteria (Src.Bacteria)
                    if (marineSnow != null && fecalToSnow > 0f) marineSnow.Produce(c.pos.x, c.pos.z, chemoIntake * fecalToSnow);   // fecal pump: rifters egest near their vent column too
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
                    float stockGain = snowGrazeRate * snow * gate * detr * fe * feedArea * herb * cDt;
                    // FLUX path: split snow stock ~1/N by claim; lone grazer -> sshare~1 (founder floor via max(claim,sw))
                    int scell = plankton.CellOf(c.pos.x, c.pos.z);
                    float sw = detr * feedArea * herb;
                    float sshare = sw / Mathf.Max(snowClaim != null ? snowClaim[scell] : sw, sw);
                    float fluxGain = snowGrazeRate * productivityScale * snow * gate * sshare * fe * cDt;
                    float snowIntake = Mathf.Lerp(stockGain, fluxGain, kBlend);
                    c.energy += snowIntake;
                    c.intakeThisTick += snowIntake;
                    c.inSrc[(int)Src.Snow] += snowIntake;   // OBSERVATION-ONLY (byte-neutral)
                    float stockDep = snowImpact * snow * gate * detr * feedArea * herb * cDt;
                    float fluxDep  = snowImpact * snow * gate * sshare * cDt;
                    marineSnow.Deplete(c.pos.x, c.pos.z, Mathf.Lerp(stockDep, fluxDep, kBlend));
                }

                // HUNT: a carnivore eats meat from its cell, competing with the other hunters there.
                if (c.carnivory > 0.01f && preyMass != null)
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
                float metBase = 1f / (1f + 0.5f * c.eff[F_Met]);                                  // metabolic efficiency lowers the burn
                float pressure = Mathf.Clamp01((seaY - c.pos.y) / pressDepth);                    // deep water crushes
                float pressTax = 1f + pressPenalty * Mathf.Max(0f, pressure - Mathf.Clamp01(c.eff[F_Press]));   // pay until you tolerate the depth
                float carnCost = 1f + carnUpkeep * c.carnivory * c.carnivory;   // sub-linear: dabbler pays tiny upkeep; committed hunter still pays full carnUpkeep at carnivory=1
                // A2 niche-gated drag-tax: propulsive fins cost upkeep only for niches that actively use them.
                // swimCostK=0 → dragTax=1 → byte-identical to pre-Task-12 burn. (fix C3: sessile guilds gate≈0.)
                float dragTax = 1f + swimCostK * SessileGate(c) * c.propArea * c.genome.swimFreq / Mathf.Max(c.mass, 0.2f);
                float burn = metabolicRate * c.mass * (metBase + effUpkeep * invest) * pressTax * carnCost * dragTax * cDt;
                c.burnThisTick = burn;
                c.energy -= burn;
                if (c.energy > energyCap) c.energy = energyCap;

                if (c.energy <= 0f || float.IsNaN(c.energy) || float.IsInfinity(c.energy)) { SinkCorpse(c, 1f); RecordDeath(c, 0); if (c.eff != null && c.eff.Length == F_Count) effPool.Push(c.eff); entPool.Push(c); pop[i] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); continue; }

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
                if (c.integrity <= 0f) { SinkCorpse(c, 1f); RecordDeath(c, 2); if (c.eff != null && c.eff.Length == F_Count) effPool.Push(c.eff); entPool.Push(c); pop[i] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); continue; }

                // PREDATION DEATH: the other hunters in this cell thin the prey; size (a big body) is the defense.
                if (predPressure != null)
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
                    if (risk > 0f && rng.NextDouble() < risk) { if (avatars.ContainsKey(c.id)) HuntFlashAt(c.pos); SinkCorpse(c, 0.3f); RecordDeath(c, 1); if (c.eff != null && c.eff.Length == F_Count) effPool.Push(c.eff); entPool.Push(c); pop[i] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); continue; }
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
                        if (c.eff != null && c.eff.Length == F_Count) effPool.Push(c.eff); entPool.Push(c); pop[i] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); continue;
                    }
                }

                // SENESCENCE -- past maturity, a small RISING per-tick death hazard (density-INDEPENDENT turnover;
                // the shared-flux K is still the primary bound). cause 3 = old age.
                // senesceRate=0 guard: skips the block entirely (no rng draw) -> byte-identical behavior at default.
                if (senesceRate > 0f)
                {
                    float ageOver = (Time.time - c.bornTime) - matureAge;
                    if (ageOver > 0f && rng.NextDouble() < senesceRate * ageOver * cDt)
                    { SinkCorpse(c, 1f); RecordDeath(c, 3); if (c.eff != null && c.eff.Length == F_Count) effPool.Push(c.eff); entPool.Push(c); pop[i] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); continue; }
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

        // The horizontal heading toward food: a chemotroph aims at its vent, everyone else climbs the
        // plankton (or prey) gradient by probing the four neighbours, nudged by the current. Used both to
        // step the far-field data AND to steer the near-field bodies -- this is the navigation, not the engine.
        // Separate RNG for the proportional hunt-vs-graze heading choice, so it does NOT consume the
        // shared `rng` stream that drives seeded selection/mutation (preserves that draw order).
        System.Random navRng = new System.Random(99173);
        Vector3 FoodHeading(Ent c)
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
            bool hunt = navRng.NextDouble() < c.carnivory;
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

        float SnowAt(float x, float z) => marineSnow != null ? marineSnow.ConcentrationAt(x, z) : 0f;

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
            marineSnow.Produce(c.pos.x, c.pos.z, c.mass * snowFromDeath * eaten * loop);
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

        float Sense3(int mode, float x, float z, int band) => mode == 1 ? PreyAt(x, z) : mode == 2 ? SnowAt(x, z) : plankton.DensityAt(x, z, band);
        float PreyAt(float x, float z) => (preyMass != null) ? preyMass[plankton.CellOf(x, z)] : 0f;

        // What you can FIND at range -- only the long-range finders: sight (needs light) or smell (dark-ok).
        // Lateral line + electroreception are short-range and earn their keep elsewhere (evasion / the kill).
        float Perception(Ent c)
        {
            float light = Mathf.Clamp01(1f - (seaY - c.pos.y) / lightDepth);
            float vision = c.eff[F_Sense] * light;   // eyes, long range, but only in the light
            float smell = c.eff[F_Smell] * 1.0f;     // chemoreception, dark-ok -- the deep's finder (un-penalized 0.8->1.0: the deep guilds need a sense that beats F_Feed in the dark, else they're selected against senses and drag the average to 0)
            return Mathf.Max(vision, smell);
        }

        string SeesBy(Ent c)
        {
            float light = Mathf.Clamp01(1f - (seaY - c.pos.y) / lightDepth);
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
            float age = Time.time - c.bornTime;
            lifeSum += age; lifeCount++;
            {
                int b = age > 0f ? (int)(age / LifeBucketSeconds) : 0;
                while (lifeHist.Count <= b) lifeHist.Add(new int[5]);
                lifeHist[b][Mathf.Clamp(cause, 0, 4)]++;
            }
            // C4: gated O(1) enqueue -- only when the analytics screen is open; DrainNotableDeaths (Phase 4) flips alive flags on the sample edge.
            if (AnalyticsWanted && notableDeaths.Count < DeathQCap) notableDeaths.Add(c.id);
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
            trophTrans[c.troph, ct]++;   // OBSERVATION-ONLY (byte-neutral): parent->child trophy transition (both already computed; no new TrophyOf)
            if (ct == 1) bornChemoI++; else if (ct == 2) bornDetrI++; else bornPhotoI++;   // birth-rate watch, by child trophy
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

        // --- event stream (the EVENTS tab reads this) ---
        public struct GEvent { public float t; public string msg; public int cat; }   // cat: 0 info, 1 good, 2 predation, 3 bad
        public readonly List<GEvent> Events = new List<GEvent>();
        int bornSince, diedSince, predDiedSince, crushDiedSince, ageDiedSince, lysisDiedSince;
        // prevD/prevR/prevPop/knownGenera are SCAN-OWNED (read+written only in ScanPopulation, M4 single-writer).
        // prevD/prevR initialized -1 so a zero population at first scan fires no false extinct.
        int prevD = -1, prevR = -1, prevPop = -1;
        int bornTotal, diedTotal, starvedTotal, predDiedTotal, crushDiedTotal, ageDiedTotal, lysisDiedTotal;
        // birth-rate watch (per-interval births by child trophy + sudden-spike alarm)
        int bornPhotoI, bornChemoI, bornDetrI; float birthRateTimer, prevBirthRate;
        public float birthRateInterval = 1f;   // sample births/sec this often
        public float birthSpikeFactor = 3f;    // WARN when the rate jumps >= this x the previous interval...
        public float birthSpikeFloor = 200f;   // ...and is above this absolute births/s (ignore low-rate noise)
        public bool birthRateLog = true;        // also emit a steady [BIRTHS] line each interval
        double lifeSum; int lifeCount; readonly List<int[]> lifeHist = new List<int[]>();   // per-cause lifespan histogram: lifeHist[b] is int[5] indexed by death cause (0=starve/1=hunted/2=pressure/3=age/4=lysis); bucket b covers [b*5, (b+1)*5) s; grows to fit any age
        HashSet<string> knownGenera;   // scan-owned: genus emergence/extinction tracking (M4 single-writer)
        readonly HashSet<int> _genMilestonesHit = new HashSet<int>();  // scan-owned: tracks which gen-N milestones have been announced

        // Analytics gate + epoch clock (design §14.6, M5). AnalyticsWanted is set by the screen on open/close.
        // When false, the hot-loop death enqueue costs nothing. AnalyticsEpoch ticks up each sample edge;
        // the screen reacts to changes so it never needs its own timer.
        public bool AnalyticsWanted { get; set; }
        public int AnalyticsEpoch { get; private set; }
        float analyticsTimer;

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
        /// <summary>Incremented every time Trophy is updated (every ~8s Log() window, unconditionally).
        /// AnalyticsScreen tracks this separately so it can push mobility series regardless of F3 open state.</summary>
        public int TrophyEpoch { get; private set; }

        // --- Outliers: current-population extremes, one per OutDim (design §5, §6 tab5, §11 C5) ---
        // Refreshed in ScanPopulation's O(N) pass. eff buffers pooled once at init (no per-sample Clone).
        public enum OutDim { Speed, Mass, Bulk, Mouth, Lifespan, Generation, Carnivory }
        EntSnap[] _outliers;
        public EntSnap[] Outliers => _outliers;

        void EnsureOutliers()
        {
            if (_outliers != null) return;
            _outliers = new EntSnap[7];
            for (int k = 0; k < 7; k++)
                _outliers[k].eff = new float[F_Count];   // pool once; SnapInto copies in place
        }

        // --- Notables: persistent all-time records (design §5, §9, §11 C3) ---
        // Records snapshot by value; warp by id at click time (M1).
        // MostFecund is coarse (births count; documented in why -- C3).
        // NotableEpoch bumps only when a record changes (screen's rebuild trigger).
        public enum Notable { Oldest, Fastest, Biggest, MostArmored, MostFecund, Deepest, ApexHunter, FirstOfGenus, FirstPredator }
        public struct NotableRec
        {
            public EntSnap snap;
            public float   score;
            public string  why;
            public float   recordedAt;
        }
        NotableRec[] _notables;
        public NotableRec[] Notables => _notables;
        public int NotableEpoch { get; private set; }

        void EnsureNotables()
        {
            if (_notables != null) return;
            _notables = new NotableRec[9];
            for (int k = 0; k < 9; k++)
                _notables[k].snap.eff = new float[F_Count];   // pool once; SnapInto copies in place
        }

        // FIX 7: MostFecund tiebreak -- equal births resolved by higher generation, then older age.
        // Returns true if candidate `a` should displace the current best `b` at an equal births count.
        bool FecundBeats(Ent a, Ent b)
        {
            if (a.gen != b.gen) return a.gen > b.gen;
            return (Time.time - a.bornTime) > (Time.time - b.bornTime);   // older (earlier bornTime) wins
        }
        // Same tiebreak against a stored EntSnap record (gen then age; older bornTime wins).
        bool FecundBeatsSnap(Ent a, EntSnap rec)
        {
            if (a.gen != rec.gen) return a.gen > rec.gen;
            return a.bornTime < rec.bornTime;   // earlier birth -> older -> wins
        }

        // Check living candidates against stored Notable records; snap + EmitLog on a new record.
        // Indices 0..6 map to Oldest..ApexHunter (loop-tracked). 7=FirstOfGenus, 8=FirstPredator are
        // event-driven (set elsewhere; skipped here so we don't overwrite them).
        void CheckAndSnapNotables(Ent[] best, float[] bestVal)
        {
            for (int k = 0; k <= 6; k++)
            {
                if (best[k] == null) continue;
                var c = best[k];
                if (bestVal[k] > _notables[k].score) { /* strict improvement: snap */ }
                else if (k == (int)Notable.MostFecund && bestVal[k] == _notables[k].score &&
                         c.id != _notables[k].snap.id && FecundBeatsSnap(c, _notables[k].snap))
                { /* FIX 7: equal births but candidate wins on gen-then-age tiebreak: snap */ }
                else continue;   // no improvement (or same record holder)

                _notables[k].score      = bestVal[k];
                _notables[k].recordedAt = Time.time;
                SnapInto(ref _notables[k].snap, c);
                string why = BuildNotableWhy((Notable)k, c, bestVal[k]);
                _notables[k].why = why;
                NotableEpoch++;
                EmitLog(LogKind.Record, 2, why, linkId: c.id);
            }
        }

        // Build the human-readable RECORD line for a Notable dimension.
        string BuildNotableWhy(Notable dim, Ent c, float score)
        {
            string nm = _notables[(int)dim].snap.name;   // name already written by SnapInto above
            return dim switch {
                Notable.Oldest      => $"new oldest: {nm}  age {score:F1}s  gen {c.gen}",
                Notable.Fastest     => $"new fastest: {nm}  swimProxy {score:F2}  mass {c.mass:F2}",
                Notable.Biggest     => $"new biggest: {nm}  mass {score:F2}  bulk {c.bulk:F2}",
                Notable.MostArmored => $"new most armored: {nm}  bulk {score:F2}  mass {c.mass:F2}",
                Notable.MostFecund  => $"new most fecund: {nm}  births {(int)score} (coarse count)  gen {c.gen}",
                Notable.Deepest     => $"new deepest: {nm}  depth {score:F0}m  vent {c.vent}",
                Notable.ApexHunter  => $"new apex hunter: {nm}  carnivory {score:F2}  mass {c.mass:F2}",
                Notable.FirstOfGenus   => $"first of genus: {nm}",
                Notable.FirstPredator  => $"first predator: {nm}  carnivory {score:F2}",
                _ => $"record: {nm}  score {score:F2}"
            };
        }

        // --- EntSnap: by-value snapshot of a creature (design §5, §11 C5) ---
        // Never holds an Ent reference (Ents are recycled via swap-remove).
        // eff is POOLED -- allocated once per slot by the consumer arrays; SnapInto copies in place (no Clone()).
        // name is rebuilt only on identity change to avoid per-sample Narrative.Name allocation.
        public struct EntSnap
        {
            public int    id;
            public int    parts, gen, births;
            public bool   alive, vent;
            public Vector3 pos;
            // morpho floats (14 fields matching Ent)
            public float  energy, mass, area, carnivory, density, mouth, bulk;
            public float  fineness, girth, propArea, asymmetry, compactness, swimProxy, agility;
            public float  bornTime;   // Time.time at birth; used to compute age-at-capture (FIX 2)
            public float[] eff;   // length F_Count; pooled -- do NOT replace or Clone, only copy into
            public string  name;
        }

        // Copy creature scalars + eff into an existing EntSnap slot (no allocation on steady state).
        // Rebuilds name only when the creature's identity changes (id differs).
        void SnapInto(ref EntSnap dst, Ent c)
        {
            dst.parts      = c.parts;
            dst.gen        = c.gen;
            dst.births     = c.births;
            dst.alive      = true;
            dst.vent       = c.vent;
            dst.pos        = c.pos;
            dst.energy     = c.energy;
            dst.mass       = c.mass;
            dst.area       = c.area;
            dst.carnivory  = c.carnivory;
            dst.density    = c.density;
            dst.mouth      = c.mouth;
            dst.bulk       = c.bulk;
            dst.fineness   = c.fineness;
            dst.girth      = c.girth;
            dst.propArea   = c.propArea;
            dst.asymmetry  = c.asymmetry;
            dst.compactness = c.compactness;
            dst.swimProxy  = c.swimProxy;
            dst.agility    = c.agility;
            dst.bornTime   = c.bornTime;   // FIX 2: capture birth time so age can be computed at display time
            if (dst.eff != null && c.eff != null)
                System.Array.Copy(c.eff, dst.eff, F_Count);
            // rebuild name only on identity change (avoid per-sample name allocation)
            if (dst.id != c.id)
            {
                dst.name = FullNameOf(c);
                dst.id   = c.id;
            }
        }

        // Death id queue: hot loop enqueues only an int (O(1), gated). DrainNotableDeaths (Phase 4)
        // flips alive flags on the sample edge. Cap at DeathQCap; overflow is caught by WarpToId's false return (M1).
        readonly List<int> notableDeaths = new List<int>();
        const int DeathQCap = 4096;

        // --- ring-buffer log (design §3, §6 tab7, M4) ---
        public enum LogKind { Info, Birth, Death, Bloom, Crash, Emerge, Extinct, Record, Milestone }
        public struct LogEntry { public float t, day; public LogKind kind; public int sev, linkId; public string disp; }
        public const int LogCap = 400;
        readonly LogEntry[] logBuf = new LogEntry[LogCap]; int logHead, logCount;
        public int LogCount => logCount;
        // LogAt(0)=oldest .. LogAt(LogCount-1)=newest
        public LogEntry LogAt(int i) { int k = (logHead - logCount + i + LogCap * 2) % LogCap; return logBuf[k]; }
        public void EmitLog(LogKind kind, int sev, string msg, int linkId = -1)
        {
            float day = atmo != null ? atmo.WorldDays : 0f;
            string col = LogColor(kind, sev);
            var le = new LogEntry { t = Time.time, day = day, kind = kind, sev = sev, linkId = linkId,
                disp = $"<color=#67727f>day {day:F1}</color>  <color=#{col}>{kind.ToString().ToUpper()}</color>  {msg}" };
            logBuf[logHead] = le; logHead = (logHead + 1) % LogCap; if (logCount < LogCap) logCount++;
        }
        static string LogColor(LogKind k, int sev) => k switch {
            LogKind.Crash or LogKind.Extinct => "ff8080", LogKind.Bloom or LogKind.Emerge => "8cffa6",
            LogKind.Record => "9fe0ff", LogKind.Milestone => "ffd966", LogKind.Death => "ff9e4d", _ => "cdd6e0" };

        // Emit: legacy event stream writer + shim that routes into the ring buffer (M4 single-writer;
        // no new detectors yet -- the shim is the only path, so no double-emit).
        void Emit(string msg, int cat)
        {
            Events.Add(new GEvent { t = Time.time, msg = msg, cat = cat }); if (Events.Count > 120) Events.RemoveAt(0);
            // FIX 8: the ring-buffer EmitLog (only the analytics screen reads it; ~8s/event $"...") is gated
            // on AnalyticsWanted -> zero cost when the screen is closed. The legacy Events stream stays fed.
            if (!AnalyticsWanted) return;
            LogKind k = cat == 1 ? LogKind.Bloom : cat == 2 ? LogKind.Death : cat == 3 ? LogKind.Crash : LogKind.Info;
            EmitLog(k, cat, msg);
        }

        // --- MorphAgg: per-guild accumulator for ratio-of-averages (design §5, M6) ---
        // All fields are sums; the computed properties divide once at the end of the scan.
        public struct MorphAgg
        {
            public int   count;
            public float sumMass, sumBulk, sumMouth, sumArea, sumParts, sumEnergy, sumCarnivory;
            public float sumFineness, sumPropArea, sumAsymmetry, sumSwimProxy;
            public float sumDensity;  // real evolved Ent.density (not the mass/area proxy) -> Density property
            public float sumInvest;   // InvestSum(eff)

            // Ratio-of-averages (M6): computed once after the scan pass, not per entity.
            public float AvgMass      => count > 0 ? sumMass      / count : 0f;
            public float AvgBulk      => count > 0 ? sumBulk      / count : 0f;
            public float AvgMouth     => count > 0 ? sumMouth     / count : 0f;
            public float AvgArea      => count > 0 ? sumArea      / count : 0f;
            public float AvgParts     => count > 0 ? sumParts     / count : 0f;
            public float AvgEnergy    => count > 0 ? sumEnergy    / count : 0f;
            public float AvgCarnivory => count > 0 ? sumCarnivory / count : 0f;
            public float AvgFineness  => count > 0 ? sumFineness  / count : 0f;
            public float AvgPropArea  => count > 0 ? sumPropArea  / count : 0f;
            public float AvgAsymmetry => count > 0 ? sumAsymmetry / count : 0f;
            public float AvgSwimProxy => count > 0 ? sumSwimProxy / count : 0f;
            public float Density      => count > 0 ? sumDensity   / count : 0f;   // real aggregated Ent.density (not mass/area proxy)
            public float AvgInvest    => count > 0 ? sumInvest    / count : 0f;
            // SegSurf: ratio-of-averages of parts/area (M6: one division at end, not per entity)
            public float SegSurf      => sumArea > 0f ? sumParts / sumArea : 0f;
        }

        // --- Snapshot: the colony's analytics census captured each 0.5s scan (design §5) ---
        // Counts + reused avgEff buffer + 4 guild MorphAggs (overall/drift/rift/detritivore).
        // Per-0.5s birth/death/starve/pred/press deltas computed in the scan (single clock, M5).
        public struct Snapshot
        {
            public int pop, drifters, rifters, detritivores;
            // per-0.5s delta counters (births/deaths on the single 0.5s clock)
            public int bornDelta, diedDelta, starvedDelta, predDiedDelta, crushDiedDelta, ageDiedDelta, lysisDiedDelta;
            public float[] avgEff;        // length F_Count; reused buffer (allocated once)
            public MorphAgg[] guild;      // length 4: [0]=overall [1]=drift [2]=rift [3]=detritivore
        }

        Snapshot _snap;
        public Snapshot Snap => _snap;
        public List<Species> CensusCached { get; private set; }
        public List<PlantSpecies> PlantCensusCached { get; private set; }

        // PLANTS analytics accessors (Task 5.2, design §3, §5).
        // PlantBands: filled in ScanPopulation (one PerBand() call per 0.5s scan; sparse O(cells/512)).
        // PlantBandCount/VentBiomass: O(1) property reads.
        public PlanktonField.BandStats[] PlantBands { get; private set; }
        public int PlantBandCount => plankton != null ? plankton.Bands : 0;
        public float VentBiomass => ventMat != null ? ventMat.AvgBiomass() : 0f;

        // CapRatios: per-guild intake/metabolism ratios (drift/rift/snow) from the [CAP] log computation
        // (design §6 tab6, Area-1 validation). Computed in ScanPopulation from the same data the [CAP] log
        // prints. Returns {-1,-1,-1} sentinel before the first scan (screen shows "—" for each -1).
        public float[] CapRatios { get; private set; } = { -1f, -1f, -1f };

        // BirthRate by child guild (births/sec, sampled each birthRateInterval ~1s). Exposed so the analytics
        // screen can push a birth-composition trend chart without touching the sim counters. -1f sentinel until
        // the first SampleBirthRate fires. OBSERVATION-ONLY: never read by selection.
        public float BirthRatePhotic { get; private set; } = -1f;
        public float BirthRateVent   { get; private set; } = -1f;
        public float BirthRateSnow   { get; private set; } = -1f;

        // Last-sample totals for computing per-0.5s deltas (colony-side, single clock, M5).
        int _lastBornSnap, _lastDiedSnap, _lastStarvedSnap, _lastPredSnap, _lastCrushSnap, _lastAgeSnap, _lastLysisSnap;

        // --- DrainNotableDeaths: flip alive=false on recorded Notables for queued dead ids (design §11 C4) ---
        // Called at the TOP of ScanPopulation (before re-evaluating records). O(deaths×9) once/sample.
        // Queue overflow past DeathQCap is caught by WarpToId's false return (M1).
        void DrainNotableDeaths()
        {
            if (_notables == null) { notableDeaths.Clear(); return; }
            for (int di = 0; di < notableDeaths.Count; di++)
            {
                int deadId = notableDeaths[di];
                for (int k = 0; k < 9; k++)
                {
                    if (_notables[k].snap.id == deadId)
                        _notables[k].snap.alive = false;
                }
            }
            notableDeaths.Clear();
        }

        // ONE manual O(N) pass over pop -- zero LINQ, zero closures (design §8, M6).
        // Accumulates 4 guild MorphAggs + avgEff sums; divides once at the end.
        // Also refreshes Outliers[7] and Notables[9] (design §5, §11 C5/C3).
        void ScanPopulation()
        {
            // Phase 4.3: drain the notable-death queue FIRST (before re-evaluating records)
            DrainNotableDeaths();

            int n = pop.Count;
            // ensure avgEff buffer is allocated
            if (_snap.avgEff == null || _snap.avgEff.Length != F_Count)
                _snap.avgEff = new float[F_Count];
            // ensure guild array is allocated
            if (_snap.guild == null || _snap.guild.Length != 4)
                _snap.guild = new MorphAgg[4];

            // ensure Outliers slots are pooled
            EnsureOutliers();
            // ensure Notables slots are pooled
            EnsureNotables();

            // zero the aggregators
            System.Array.Clear(_snap.avgEff, 0, F_Count);
            for (int g = 0; g < 4; g++) _snap.guild[g] = default;

            // counts
            int popCount = 0, driftCount = 0, riftCount = 0, detrCount = 0;

            // [CAP] intake/burn accumulators (Task 5.4 CapRatios, same math as the Log() [CAP] line)
            float dIntake = 0f, dBurn = 0f, rIntake = 0f, rBurn = 0f, snIntake = 0f, snBurn = 0f;

            // Outlier tracking: best Ent per OutDim (index matches OutDim enum)
            // 0=Speed, 1=Mass, 2=Bulk, 3=Mouth, 4=Lifespan, 5=Generation, 6=Carnivory
            Ent[] bestOutlier  = new Ent[7];
            float[] bestOutVal = new float[7];
            for (int k = 0; k < 7; k++) bestOutVal[k] = float.MinValue;

            // Notable tracking: best living candidate per Notable dim (0..6 only; 7/8 are event-driven)
            // 0=Oldest, 1=Fastest, 2=Biggest, 3=MostArmored, 4=MostFecund, 5=Deepest, 6=ApexHunter
            Ent[] bestNotable  = new Ent[9];
            float[] bestNotVal = new float[9];
            for (int k = 0; k < 9; k++) bestNotVal[k] = float.MinValue;

            // ONE loop, manual, no LINQ/closures
            for (int i = 0; i < n; i++)
            {
                var c = pop[i];
                int troph = TrophyOf(c);   // 0=photo, 1=chemo, 2=detritus
                float invest = InvestSum(c.eff);

                // --- Outlier argmax per dimension ---
                float cSpeed = c.swimProxy;
                if (cSpeed       > bestOutVal[0]) { bestOutVal[0] = cSpeed;      bestOutlier[0] = c; }
                if (c.mass       > bestOutVal[1]) { bestOutVal[1] = c.mass;      bestOutlier[1] = c; }
                if (c.bulk       > bestOutVal[2]) { bestOutVal[2] = c.bulk;      bestOutlier[2] = c; }
                if (c.mouth      > bestOutVal[3]) { bestOutVal[3] = c.mouth;     bestOutlier[3] = c; }
                float cAge = Time.time - c.bornTime;
                if (cAge         > bestOutVal[4]) { bestOutVal[4] = cAge;        bestOutlier[4] = c; }
                if (c.gen        > bestOutVal[5]) { bestOutVal[5] = c.gen;       bestOutlier[5] = c; }
                if (c.carnivory  > bestOutVal[6]) { bestOutVal[6] = c.carnivory; bestOutlier[6] = c; }

                // --- Notable argmax per dimension (living candidates 0..6) ---
                if (cAge         > bestNotVal[0]) { bestNotVal[0] = cAge;        bestNotable[0] = c; }  // Oldest
                if (cSpeed       > bestNotVal[1]) { bestNotVal[1] = cSpeed;      bestNotable[1] = c; }  // Fastest
                if (c.mass       > bestNotVal[2]) { bestNotVal[2] = c.mass;      bestNotable[2] = c; }  // Biggest
                if (c.bulk       > bestNotVal[3]) { bestNotVal[3] = c.bulk;      bestNotable[3] = c; }  // MostArmored
                // MostFecund (coarse births count, C3) with tiebreak: births, then higher gen, then older age
                if (c.births > bestNotVal[4] ||
                    (c.births == bestNotVal[4] && bestNotable[4] != null && FecundBeats(c, bestNotable[4])))
                { bestNotVal[4] = c.births; bestNotable[4] = c; }
                float cDepth = seaY - c.pos.y;
                if (cDepth       > bestNotVal[5]) { bestNotVal[5] = cDepth;      bestNotable[5] = c; }  // Deepest
                if (c.carnivory  > bestNotVal[6]) { bestNotVal[6] = c.carnivory; bestNotable[6] = c; }  // ApexHunter

                // overall guild [0]
                ref var all = ref _snap.guild[0];
                all.count++;
                all.sumMass      += c.mass;
                all.sumBulk      += c.bulk;
                all.sumMouth     += c.mouth;
                all.sumArea      += c.area;
                all.sumParts     += c.parts;
                all.sumEnergy    += c.energy;
                all.sumCarnivory += c.carnivory;
                all.sumFineness  += c.fineness;
                all.sumPropArea  += c.propArea;
                all.sumAsymmetry += c.asymmetry;
                all.sumSwimProxy += c.swimProxy;
                all.sumDensity   += c.density;
                all.sumInvest    += invest;

                // avgEff sum (all guilds)
                for (int fi = 0; fi < F_Count; fi++) _snap.avgEff[fi] += c.eff[fi];

                // per-guild accumulators [1]=drift [2]=rift [3]=detritivore
                int gi = troph == 0 ? 1 : troph == 1 ? 2 : 3;
                ref var guild = ref _snap.guild[gi];
                guild.count++;
                guild.sumMass      += c.mass;
                guild.sumBulk      += c.bulk;
                guild.sumMouth     += c.mouth;
                guild.sumArea      += c.area;
                guild.sumParts     += c.parts;
                guild.sumEnergy    += c.energy;
                guild.sumCarnivory += c.carnivory;
                guild.sumFineness  += c.fineness;
                guild.sumPropArea  += c.propArea;
                guild.sumAsymmetry += c.asymmetry;
                guild.sumSwimProxy += c.swimProxy;
                guild.sumDensity   += c.density;
                guild.sumInvest    += invest;

                popCount++;
                if (troph == 0) { driftCount++; dIntake += c.intakeThisTick; dBurn += c.burnThisTick; }
                else if (troph == 1) { riftCount++; rIntake += c.intakeThisTick; rBurn += c.burnThisTick; }
                else { detrCount++; snIntake += c.intakeThisTick; snBurn += c.burnThisTick; }
            }

            // CapRatios: per-guild intake/metabolism ratios (area-1 validation, ~1.0 at equilibrium)
            if (CapRatios == null || CapRatios.Length != 3) CapRatios = new float[3];
            CapRatios[0] = driftCount > 0 ? dIntake / Mathf.Max(dBurn, 1e-4f) : -1f;
            CapRatios[1] = riftCount  > 0 ? rIntake / Mathf.Max(rBurn,  1e-4f) : -1f;
            CapRatios[2] = detrCount  > 0 ? snIntake / Mathf.Max(snBurn, 1e-4f) : -1f;

            // --- Snap Outliers into pooled slots (SnapInto copies in place, no Clone) ---
            for (int k = 0; k < 7; k++)
                if (bestOutlier[k] != null) SnapInto(ref _outliers[k], bestOutlier[k]);

            // --- Compare Notable candidates to stored records; snap + EmitLog on a beat ---
            CheckAndSnapNotables(bestNotable, bestNotVal);

            // divide avgEff once (ratio-of-averages, M6)
            if (popCount > 0)
                for (int fi = 0; fi < F_Count; fi++) _snap.avgEff[fi] /= popCount;

            // counts
            _snap.pop         = popCount;
            _snap.drifters    = driftCount;
            _snap.rifters     = riftCount;
            _snap.detritivores = detrCount;

            // per-0.5s deltas on the single colony clock (M5 -- moved from the screen)
            _snap.bornDelta      = Mathf.Max(0, bornTotal      - _lastBornSnap);
            _snap.diedDelta      = Mathf.Max(0, diedTotal      - _lastDiedSnap);
            _snap.starvedDelta   = Mathf.Max(0, starvedTotal   - _lastStarvedSnap);
            _snap.predDiedDelta  = Mathf.Max(0, predDiedTotal  - _lastPredSnap);
            _snap.crushDiedDelta = Mathf.Max(0, crushDiedTotal - _lastCrushSnap);
            _snap.ageDiedDelta   = Mathf.Max(0, ageDiedTotal   - _lastAgeSnap);
            _snap.lysisDiedDelta = Mathf.Max(0, lysisDiedTotal - _lastLysisSnap);
            _lastBornSnap      = bornTotal;
            _lastDiedSnap      = diedTotal;
            _lastStarvedSnap   = starvedTotal;
            _lastPredSnap      = predDiedTotal;
            _lastCrushSnap     = crushDiedTotal;
            _lastAgeSnap       = ageDiedTotal;
            _lastLysisSnap     = lysisDiedTotal;

            // cache Census and PlantCensus (screen reads, never re-runs during the frame)
            CensusCached      = Census();
            PlantCensusCached = PlantCensus();

            // PLANTS analytics: sparse per-band aggregates (Task 5.2; PlanktonField.PerBand is O(cells/512))
            if (plankton != null) PlantBands = plankton.PerBand();

            // build the morph->function map from live FarTick fields (M2; no hardcoded coefficients)
            BuildMorphFunction();

            // --- Event detectors (M4 single-writer): spike/crash/milestone/emerge/extinct ---
            // All writers live HERE (the 0.5s scan edge), not in Log() (8s timer).
            // prevPop/prevD/prevR/knownGenera are read+written exclusively in ScanPopulation.
            int curPop = _snap.pop;
            int curD   = _snap.drifters;
            int curR   = _snap.rifters;

            // Population spike and crash
            if (prevPop >= 0)
            {
                if (curPop >= prevPop * 1.5f && curPop > 200)
                    EmitLog(LogKind.Bloom,  1, $"population bloom: {prevPop} → {curPop}");
                else if (prevPop > 100 && curPop <= prevPop * 0.6f)
                    EmitLog(LogKind.Crash,  3, $"population crash: {prevPop} → {curPop}");
            }

            // Guild extinction (drifters / rifters) -- once only per extinction event
            if (prevD > 0 && curD == 0) EmitLog(LogKind.Extinct, 3, "the surface drifters are extinct");
            if (prevR > 0 && curR == 0) EmitLog(LogKind.Extinct, 3, "the vent rifters are extinct");

            // Genus emerge / extinct from the fresh CensusCached (single-writer, M4)
            if (CensusCached != null)
            {
                var genera = new HashSet<string>();
                foreach (var sp in CensusCached) genera.Add(sp.genus);
                if (knownGenera != null)
                {
                    foreach (var g2 in genera)
                    {
                        if (!knownGenera.Contains(g2))
                        {
                            EmitLog(LogKind.Emerge, 1, $"{g2} has emerged");
                            // FIX 3: snap a representative of the newly-emerged genus into FirstOfGenus.
                            // Find any live creature whose genus matches (genus name prefix before the space in Narrative.Name).
                            // We compare against CensusCached species whose genus matches g2.
                            EnsureNotables();
                            Ent rep = null;
                            if (CensusCached != null)
                            {
                                // Collect the plan codes for species of this genus so we can match quickly.
                                var genusPlans = new HashSet<int>();
                                foreach (var sp in CensusCached)
                                    if (sp.genus == g2) genusPlans.Add(sp.plan);
                                if (genusPlans.Count > 0)
                                {
                                    for (int pi = 0; pi < pop.Count; pi++)
                                    {
                                        if (genusPlans.Contains(pop[pi].plan)) { rep = pop[pi]; break; }
                                    }
                                }
                            }
                            // Fallback: match by name prefix if plan lookup found nothing.
                            if (rep == null)
                            {
                                for (int pi = 0; pi < pop.Count; pi++)
                                {
                                    string nm = FullNameOf(pop[pi]);
                                    if (nm != null && nm.StartsWith(g2)) { rep = pop[pi]; break; }
                                }
                            }
                            if (rep != null)
                            {
                                int fogIdx = (int)Notable.FirstOfGenus;
                                _notables[fogIdx].score      = 1f;
                                _notables[fogIdx].recordedAt = Time.time;
                                SnapInto(ref _notables[fogIdx].snap, rep);
                                _notables[fogIdx].why = BuildNotableWhy(Notable.FirstOfGenus, rep, 1f);
                                NotableEpoch++;
                                EmitLog(LogKind.Record, 2, _notables[fogIdx].why, linkId: rep.id);
                            }
                        }
                    }
                    foreach (var g2 in knownGenera) if (!genera.Contains(g2))      EmitLog(LogKind.Extinct, 3, $"{g2} has died out");
                }
                else
                {
                    // FIX 6: FIRST scan -- before silently seeding knownGenera, snap a representative of the
                    // MOST-POPULOUS founder genus into FirstOfGenus so the slot isn't permanently "—".
                    EnsureNotables();
                    string topGenus = null; int topCount = -1;
                    var genusCount = new Dictionary<string, int>();
                    foreach (var sp in CensusCached)
                    {
                        genusCount.TryGetValue(sp.genus, out int cnt);
                        cnt += sp.count; genusCount[sp.genus] = cnt;
                        if (cnt > topCount) { topCount = cnt; topGenus = sp.genus; }
                    }
                    if (topGenus != null)
                    {
                        var genusPlans = new HashSet<int>();
                        foreach (var sp in CensusCached) if (sp.genus == topGenus) genusPlans.Add(sp.plan);
                        Ent rep = null;
                        for (int pi = 0; pi < pop.Count; pi++)
                            if (genusPlans.Contains(pop[pi].plan)) { rep = pop[pi]; break; }
                        if (rep == null)   // fallback: name-prefix match
                            for (int pi = 0; pi < pop.Count; pi++)
                            {
                                string nm = FullNameOf(pop[pi]);
                                if (nm != null && nm.StartsWith(topGenus)) { rep = pop[pi]; break; }
                            }
                        if (rep != null)
                        {
                            int fogIdx = (int)Notable.FirstOfGenus;
                            _notables[fogIdx].score      = 1f;
                            _notables[fogIdx].recordedAt = Time.time;
                            SnapInto(ref _notables[fogIdx].snap, rep);
                            _notables[fogIdx].why = BuildNotableWhy(Notable.FirstOfGenus, rep, 1f);
                            NotableEpoch++;
                            EmitLog(LogKind.Record, 2, _notables[fogIdx].why, linkId: rep.id);
                        }
                    }
                }
                knownGenera = genera;
            }

            // First-predator milestone (once; fired when the apex-hunter Notable is first set)
            if (_notables != null && _notables[(int)Notable.FirstPredator].score <= 0f &&
                _outliers != null && _outliers[(int)OutDim.Carnivory].carnivory > 0.3f)
            {
                Ent fpBest = null; float fpMax = 0f;
                for (int i = 0; i < pop.Count; i++)
                    if (pop[i].carnivory > fpMax) { fpMax = pop[i].carnivory; fpBest = pop[i]; }
                if (fpBest != null && fpMax > 0.3f)
                {
                    _notables[(int)Notable.FirstPredator].score      = fpMax;
                    _notables[(int)Notable.FirstPredator].recordedAt = Time.time;
                    SnapInto(ref _notables[(int)Notable.FirstPredator].snap, fpBest);
                    string fpWhy = BuildNotableWhy(Notable.FirstPredator, fpBest, fpMax);
                    _notables[(int)Notable.FirstPredator].why = fpWhy;
                    NotableEpoch++;
                    EmitLog(LogKind.Milestone, 2, fpWhy, linkId: fpBest.id);
                }
            }

            // Gen-N milestones (10 / 25 / 50 / 100 / 250 / 500 / 1000) fired once each
            if (_outliers != null && _outliers[(int)OutDim.Generation].gen > 0)
            {
                int topGen = _outliers[(int)OutDim.Generation].gen;
                int[] milestones = { 10, 25, 50, 100, 250, 500, 1000 };
                foreach (int ms in milestones)
                {
                    if (topGen >= ms && !_genMilestonesHit.Contains(ms))
                    {
                        _genMilestonesHit.Add(ms);
                        EmitLog(LogKind.Milestone, 2, $"generation {ms} reached (top gen {topGen})");
                    }
                }
            }

            // Update scan-owned prev counters
            prevPop = curPop;
            prevD   = curD;
            prevR   = curR;
        }

        // MorphLink: one row of the morph->function map. All values interpolated from live public dials
        // so the display can never desync from behavior (invariant §14.3, design §11 M2).
        public struct MorphLink
        {
            public string trait;     // e.g. "bulk"
            public string function;  // e.g. "predation defense"
            public float  funcVal;   // computed value using live field + Snap mean
            public string morph;     // coefficient-embedded label, e.g. "bulk 0.38 -> 1+2.5*bulk" (live dials baked into the formula)
            public float  morphVal;  // the input trait value fed into the function (the aggregated mean)
            public string pressure;  // opposing-pressure label (from Snap deltas)
            public float  lo, hi;    // reference range for display normalisation
        }

        MorphLink[] _morphFunction = new MorphLink[6];
        public MorphLink[] MorphFunction => _morphFunction;

        // Build each MorphLink by interpolating live public dials against Snap means (M2: no hardcoded magic numbers).
        // Called at the end of ScanPopulation (O(1) -- reads fields + Snap aggregates only).
        void BuildMorphFunction()
        {
            var g = _snap.guild[0];   // overall guild aggregates
            float avgMouth   = g.AvgMouth;
            float avgBulk    = g.AvgBulk;
            float avgArea    = g.AvgArea;
            float avgDensity = g.count > 0 ? g.Density : neutralDensity;   // REAL aggregated Ent.density (matches FarTick buoyancy physics; was a mass/area proxy)
            float avgMass    = g.AvgMass;
            float avgSwimP   = g.AvgSwimProxy;

            // pressure labels: derive from per-0.5s delta ratios in Snap
            float predRate   = _snap.pop > 0 ? (float)_snap.predDiedDelta  / Mathf.Max(_snap.pop, 1) : 0f;
            float starvRate  = _snap.pop > 0 ? (float)_snap.starvedDelta   / Mathf.Max(_snap.pop, 1) : 0f;
            float crushRate2 = _snap.pop > 0 ? (float)_snap.crushDiedDelta / Mathf.Max(_snap.pop, 1) : 0f;
            float bornRate   = _snap.pop > 0 ? (float)_snap.bornDelta      / Mathf.Max(_snap.pop, 1) : 0f;

            // 0: mouth -> feeding efficiency
            float feedVal = Mathf.Clamp(avgMouth / Mathf.Max(mouthRef, 1e-3f), 0f, mouthCapMax) * (1f + effBenefit * _snap.avgEff[F_Feed]);
            _morphFunction[0] = new MorphLink {
                trait    = "mouth",
                function = "feeding efficiency",
                funcVal  = feedVal,
                morph    = $"mouth {avgMouth:F2} -> clamp(mouth/{mouthRef:F2},0,{mouthCapMax:F1})*(1+{effBenefit:F2}*feedEff)",
                morphVal = avgMouth,
                pressure = starvRate > 0.02f ? $"starvation pressure {starvRate * 100f:F1}%/step" : "stable",
                lo = 0f, hi = mouthCapMax
            };

            // 1: bulk -> predation defense (defense = 1 + sizeDefense*bulk)
            float defVal = 1f + sizeDefense * avgBulk;
            _morphFunction[1] = new MorphLink {
                trait    = "bulk",
                function = "predation defense",
                funcVal  = defVal,
                morph    = $"bulk {avgBulk:F2} -> 1+{sizeDefense:F1}*bulk",
                morphVal = avgBulk,
                pressure = predRate > 0.01f ? $"predation pressure {predRate * 100f:F1}%/step" : "low predation",
                lo = 1f, hi = 1f + sizeDefense * 5f
            };

            // 2: area -> lift/drag (propulsive area: propArea fraction of body area)
            float liftVal = avgArea * g.AvgPropArea;
            _morphFunction[2] = new MorphLink {
                trait    = "area",
                function = "lift / drag",
                funcVal  = liftVal,
                morph    = $"area {avgArea:F2} -> area*propArea({g.AvgPropArea:F2})",
                morphVal = avgArea,
                pressure = bornRate > 0.05f ? $"reproductive pressure {bornRate * 100f:F1}%/step" : "neutral",
                lo = 0f, hi = Mathf.Max(liftVal * 2f, 0.5f)
            };

            // 3: density -> buoyancy ((neutralDensity - density) * buoyancyForce)
            float buoyVal = (neutralDensity - avgDensity) * buoyancyForce;
            _morphFunction[3] = new MorphLink {
                trait    = "density",
                function = "buoyancy",
                funcVal  = buoyVal,
                morph    = $"density {avgDensity:F2} -> ({neutralDensity:F1}-density)*{buoyancyForce:F1}",
                morphVal = avgDensity,
                pressure = crushRate2 > 0.005f ? $"crush pressure {crushRate2 * 100f:F1}%/step" : "stable",
                lo = -buoyancyForce * 3f, hi = buoyancyForce * 3f
            };

            // 4: mass -> metabolic burn (metabolicRate * mass)
            float burnVal = metabolicRate * avgMass;
            _morphFunction[4] = new MorphLink {
                trait    = "mass",
                function = "metabolic burn",
                funcVal  = burnVal,
                morph    = $"mass {avgMass:F2} -> {metabolicRate:F2}*mass",
                morphVal = avgMass,
                pressure = starvRate > 0.02f ? $"starvation pressure {starvRate * 100f:F1}%/step" : "stable",
                lo = 0f, hi = metabolicRate * 10f
            };

            // 5: loco -> cruise speed (modeled) (driftSpeed * (1 + effBenefit * swimProxy), M3)
            float cruiseVal = driftSpeed * (1f + effBenefit * avgSwimP);
            _morphFunction[5] = new MorphLink {
                trait    = "loco",
                function = "cruise speed (modeled)",
                funcVal  = cruiseVal,
                morph    = $"swimProxy {avgSwimP:F2} -> {driftSpeed:F1}*(1+{effBenefit:F2}*swimProxy)",
                morphVal = avgSwimP,
                pressure = starvRate > 0.02f ? $"foraging range pressure {starvRate * 100f:F1}%/step" : "stable",
                lo = 0f, hi = speedCeil
            };
        }

        // Single sample clock (M5, Task 1.6 + Task 2.2): 0.5s timer, gated by AnalyticsWanted.
        // Calls ScanPopulation (one O(N) pass) and bumps AnalyticsEpoch so the screen reacts.
        void SampleAnalytics(float dt)
        {
            if (!AnalyticsWanted) return;
            analyticsTimer += dt;
            if (analyticsTimer < 0.5f) return;
            analyticsTimer = 0f;
            ScanPopulation();
            AnalyticsEpoch++;
        }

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
            Debug.Log($"[CAP] kB {kBlend:F2} prod {productivityScale:F2} | D i/m {dRatio:F2} R i/m {rRatio:F2} S i/m {snRatio:F2} (~1.0 = at K)");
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
                int t00 = trophTrans[0,0], t01 = trophTrans[0,1], t02 = trophTrans[0,2];
                int t10 = trophTrans[1,0], t11 = trophTrans[1,1], t12 = trophTrans[1,2];
                int t20 = trophTrans[2,0], t21 = trophTrans[2,1], t22 = trophTrans[2,2];
                int births = t00+t01+t02+t10+t11+t12+t20+t21+t22;
                int offDiag = t01+t02+t10+t12+t20+t21;
                float offPct = births > 0 ? offDiag * 100f / births : 0f;
                // --- MOBILITY snapshot copy (OBSERVATION-ONLY, byte-neutral): populate Trophy BEFORE the log and BEFORE Array.Clear ---
                if (Trophy.trans == null) Trophy.trans = new int[9];   // alloc once; reused every window
                Trophy.dietPhoto = dietPhoto; Trophy.dietChemo = dietChemo; Trophy.dietSnow = dietSnow;
                Trophy.traitPhoto = traitPhoto; Trophy.traitChemo = traitChemo; Trophy.traitSnow = traitSnow;
                Trophy.inTransit = dietGap;
                Trophy.mixPhoto = fPho; Trophy.mixDeep = fDeep; Trophy.mixChemo = fChm; Trophy.mixSnow = fSno; Trophy.mixHunt = fHnt; Trophy.mixBacteria = fBac;
                Trophy.purity = 1f - meanMix;   // 1.0 = pure specialists; lower = broader diets (meanMix is Herfindahl mixotrophy index)
                Trophy.trans[0] = t00; Trophy.trans[1] = t01; Trophy.trans[2] = t02;
                Trophy.trans[3] = t10; Trophy.trans[4] = t11; Trophy.trans[5] = t12;
                Trophy.trans[6] = t20; Trophy.trans[7] = t21; Trophy.trans[8] = t22;
                Trophy.switches = offDiag;
                Trophy.births = births;   // denominator = sum of all trophTrans entries this window
                TrophyEpoch++;            // signal AnalyticsScreen: new snapshot ready (runs regardless of AnalyticsWanted)
                // --- end snapshot ---
                Debug.Log($"[TROPHY] diet D{dietPhoto} R{dietChemo} S{dietSnow} (trait D{traitPhoto} R{traitChemo} S{traitSnow}) inTransit {dietGap} | mix photo{fPho:F2} deep{fDeep:F2} bac{fBac:F2} vent{fChm:F2} snow{fSno:F2} hunt{fHnt:F2} | mixIdx {meanMix:F2} | trans P->[p{t00} c{t01} d{t02}] C->[p{t10} c{t11} d{t12}] D->[p{t20} c{t21} d{t22}] | switches {offDiag} ({offPct:F0}% of births)");
                System.Array.Clear(trophTrans, 0, trophTrans.Length);   // per-8s-window: reset the transition matrix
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
            var pc = PlantCensus();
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
                    int censusCt = Census().Count;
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
                Emit(m, predDiedSince > 0 ? 2 : 0);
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
            // by ScanPopulation (the 0.5s scan edge, M4 single-writer). Log() no longer writes any of these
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

        // Fly the player next to a living individual of a given Linnaean form (clicked in the Evolution panel).
        // Shared warp body: fpc lookup, position set, look-rotation, [WARP] log (audit #L4).
        void WarpToEnt(Ent c)
        {
            string full = FullNameOf(c);   // 3-key name for the log
            if (fpc == null) fpc = FindFirstObjectByType<FirstPersonController>();
            if (fpc != null)
            {
                Vector3 dst = c.pos + new Vector3(0f, 1f, -12f);   // a few metres back and facing it
                var cc = fpc.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;
                fpc.transform.position = dst;
                Vector3 look = c.pos - dst; look.y = 0f;
                if (look.sqrMagnitude > 1e-3f) fpc.transform.rotation = Quaternion.LookRotation(look);
                if (cc != null) cc.enabled = true;
            }
            // no nearRadius inflation: the player lands ~12 m from the target, well within nearRadius, so it
            // instantiates normally. (Permanently inflating it crowded the view to 200+ bodies and broke inspection.)
            Debug.Log($"[WARP] -> {full} at ({c.pos.x:F0},{c.pos.y:F0},{c.pos.z:F0})");
        }

        public bool WarpTo(string genus, string species)
        {
            string full = genus + " " + species;
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                if (Narrative.Name(c.eff, c.carnivory) != full) continue;   // 2-arg match: back-compat for any legacy/plant-adjacent caller
                WarpToEnt(c);
                return true;
            }
            return false;
        }

        // WarpToId: linear scan for a living entity by id; on hit warps and returns true; returns false
        // if the id is no longer in pop (click-time liveness check, M1). Ent.id is nextId++ -- never reused,
        // so there is no ABA problem. Reuses WarpToEnt -- no duplicated teleport code.
        public bool WarpToId(int id)
        {
            for (int i = 0; i < pop.Count; i++)
            {
                if (pop[i].id != id) continue;
                WarpToEnt(pop[i]);
                Debug.Log($"[WARP] -> #{id}");
                return true;
            }
            return false;   // creature is dead or was never in pop; caller greys the row (M1)
        }

        // 3-key warp: matches the full name (genus + eff-epithet + cluster-epithet) displayed in the Evolution panel.
        public bool WarpTo(string genus, string species, int plan)
        {
            string full = genus + " " + species;
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                if (FullNameOf(c) != full) continue;   // 3-key match via cluster epithet
                WarpToEnt(c);
                return true;
            }
            return false;
        }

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
        public float AvgLifespan => lifeCount > 0 ? (float)(lifeSum / lifeCount) : 0f;
        /// <summary>Per-cause lifespan histogram. Each entry is int[5] indexed by death cause (0=starve/1=hunted/2=pressure/3=age/4=lysis); bucket b covers [b*5, (b+1)*5) seconds. Grows to cover the full observed range. Readers must not mutate.</summary>
        public System.Collections.Generic.IReadOnlyList<int[]> LifeHistogram => lifeHist;
        /// <summary>Width of each lifespan histogram bucket in seconds.</summary>
        public const float LifeBucketSeconds = 5f;
        /// <summary>Display names for the 5 death causes (indexed 0..4 = starve/hunted/pressure/old age/lysis).</summary>
        public static readonly string[] DeathCauseNames = { "starve", "hunted", "pressure", "old age", "lysis" };
        public float AvgMouth { get { if (pop.Count == 0) return 0f; float m = 0f; for (int i = 0; i < pop.Count; i++) m += pop[i].mouth; return m / pop.Count; } }
        public float AvgBulk { get { if (pop.Count == 0) return 0f; float m = 0f; for (int i = 0; i < pop.Count; i++) m += pop[i].bulk; return m / pop.Count; } }

        // The plant radiation: sparse-sample the strain grid and group by Linnaean name (cheap; called on the HUD timer).
        public class PlantSpecies { public string name; public int count; public float frac; public float[] avgEff; public int cell, band; }
        public System.Collections.Generic.List<PlantSpecies> PlantCensus()
        {
            var map = new System.Collections.Generic.Dictionary<string, PlantSpecies>();
            if (plankton == null) return new System.Collections.Generic.List<PlantSpecies>();
            int bands = plankton.Bands;
            // Per-genus dominant-band tracking: biomass summed per band, and the richest cell seen in each band.
            var bandBio  = new System.Collections.Generic.Dictionary<string, float[]>();   // name -> biomass per band
            var bandCell = new System.Collections.Generic.Dictionary<string, int[]>();      // name -> richest cell index per band
            var bandBest = new System.Collections.Generic.Dictionary<string, float[]>();    // name -> richest cell biomass per band
            int cells = plankton.Cells, step = Mathf.Max(1, cells / 512), total = 0;
            for (int ci = 0; ci < cells; ci += step)
            {
                if (!plankton.IsOcean(ci)) continue;   // only count sea cells -> census %s are meaningful + warp lands in water
                Vector2 cc = plankton.CellCenter(ci);   // round-trips to ci; lets us read biomass per (ci, band) via the public API
                for (int band = 0; band < bands; band++)
                {
                    var e = plankton.StrainEffCopy(ci, band);
                    string nm = Narrative.NamePlant(e);
                    if (!map.TryGetValue(nm, out var ps))
                    {
                        ps = new PlantSpecies { name = nm, avgEff = new float[e.Length], cell = ci, band = band };
                        map[nm] = ps;
                        bandBio[nm]  = new float[bands];
                        bandCell[nm] = new int[bands];
                        bandBest[nm] = new float[bands];
                    }
                    ps.count++;
                    for (int k = 0; k < e.Length; k++) ps.avgEff[k] += e[k];
                    float bm = plankton.DensityAt(cc.x, cc.y, band);   // standing biomass of this strain at (ci, band)
                    var bb = bandBio[nm]; bb[band] += bm;
                    var bcBest = bandBest[nm];
                    if (bm > bcBest[band]) { bcBest[band] = bm; bandCell[nm][band] = ci; }
                    total++;
                }
            }
            var list = new System.Collections.Generic.List<PlantSpecies>(map.Values);
            foreach (var ps in list)
            {
                float c = Mathf.Max(1, ps.count); for (int k = 0; k < ps.avgEff.Length; k++) ps.avgEff[k] /= c;
                ps.frac = total > 0 ? (float)ps.count / total : 0f;
                // Dominant depth: the ARGMAX-biomass band for this genus (not the first band encountered).
                var bb = bandBio[ps.name]; int dom = 0; float domV = bb[0];
                for (int band = 1; band < bands; band++) if (bb[band] > domV) { domV = bb[band]; dom = band; }
                ps.band = dom;
                ps.cell = bandCell[ps.name][dom];   // warp to the richest cell at the dominant band (stays in-water + on-theme)
            }
            list.Sort((a, b2) => b2.frac.CompareTo(a.frac));
            return list;
        }

        // Fly the player to where a clicked plant strain lives (a representative cell-band of that genus).
        // C2: reads PlantCensusCached (filled in ScanPopulation) -- no re-census on click.
        public bool WarpToPlant(string name)
        {
            var cache = PlantCensusCached;
            if (cache == null) return false;
            foreach (var ps in cache)
                if (ps.name == name)
                {
                    Vector2 xz = plankton.CellCenter(ps.cell);
                    Vector3 dst = new Vector3(xz.x, seaY - 8f, xz.y);   // just under the surface in the ocean (avoid landing under the seafloor); swim down to the band
                    if (fpc == null) fpc = FindFirstObjectByType<FirstPersonController>();
                    if (fpc != null)
                    {
                        var cc = fpc.GetComponent<CharacterController>();
                        if (cc != null) cc.enabled = false;
                        fpc.transform.position = dst;
                        if (cc != null) cc.enabled = true;
                    }
                    nearRadius = Mathf.Max(nearRadius, 120f);
                    Debug.Log($"[WARP] -> plant {name} at ({xz.x:F0},{xz.y:F0}) band {ps.band}");
                    return true;
                }
            return false;
        }
        public float[] AvgEffAll() => AvgEff(pop);
        public float AvgInvest { get { if (pop.Count == 0) return 0f; float s = 0f; foreach (var c in pop) s += InvestSum(c.eff); return s / pop.Count; } }

        // A live census grouped by Linnaean name -- the radiation as it stands, sorted by abundance.
        public class Species
        {
            public string genus, species, desc; public int count; public bool vent; public int plan;   // Leg C: bauplan code for this key
            public bool established;   // R1 latch: true once this species has ever reached speciesMinPop members
            public float[] avgEff; public float avgMass, avgEnergy, avgDensity, avgSpeed, avgGen, avgCarn;
            public float avgFineness, avgPropArea, avgAsymmetry, avgSwimProxy;   // Leg C morpho averages (for Area-3 Morphology view)
            public float avgMouth, avgBulk, avgArea, avgParts, avgAge;           // Area-3 Phase 3.1: backs Lifespan extreme (H5) + DetailTip
        }
        public List<Species> Census()
        {
            // Species identity = the emergent species clade (e.plan). Genus + species epithet + establishment latch
            // all come from the taxonomy ladder.
            var map = new Dictionary<string, Species>();
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                // Resolve emergent genus name from the taxonomy; fall back to the Narrative.Name genus token for
                // creatures whose genus is not yet assigned (very early / -1 plan).
                string genus = _taxonomy.GenusOf(c.plan);
                if (genus == null)
                {
                    string twoArg = Narrative.Name(c.eff, c.carnivory);
                    int sp2 = twoArg.IndexOf(' ');
                    genus = sp2 > 0 ? twoArg.Substring(0, sp2) : twoArg;
                }
                // Species key = genus × species clade id (plan code).
                string key = genus + "\x00" + c.plan;
                if (!map.TryGetValue(key, out var s))
                {
                    s = new Species {
                        genus       = genus,
                        species     = _taxonomy.SpeciesEpithetOf(c.plan),
                        established = _taxonomy.EstablishedOf(c.plan),   // R1 one-way latch
                        vent = c.vent, desc = Narrative.Describe(c.eff, c.vent), avgEff = new float[F_Count],
                        plan = c.plan   // species clade id — unbounded index
                    };
                    map[key] = s;
                }
                s.count++;
                s.avgMass += c.mass; s.avgEnergy += c.energy; s.avgDensity += c.density; s.avgSpeed += c.speed; s.avgGen += c.gen; s.avgCarn += c.carnivory;
                s.avgFineness += c.fineness; s.avgPropArea += c.propArea; s.avgAsymmetry += c.asymmetry; s.avgSwimProxy += c.swimProxy;
                s.avgMouth += c.mouth; s.avgBulk += c.bulk; s.avgArea += c.area; s.avgParts += c.parts; s.avgAge += Time.time - c.bornTime;
                for (int k = 0; k < F_Count; k++) s.avgEff[k] += c.eff[k];
            }
            var list = new List<Species>(map.Values);
            foreach (var s in list)
            {
                float n = Mathf.Max(1, s.count);
                s.avgMass /= n; s.avgEnergy /= n; s.avgDensity /= n; s.avgSpeed /= n; s.avgGen /= n; s.avgCarn /= n;
                s.avgFineness /= n; s.avgPropArea /= n; s.avgAsymmetry /= n; s.avgSwimProxy /= n;
                s.avgMouth /= n; s.avgBulk /= n; s.avgArea /= n; s.avgParts /= n; s.avgAge /= n;
                for (int k = 0; k < F_Count; k++) s.avgEff[k] /= n;
            }
            list.Sort((a, b) => b.count - a.count);
            return list;
        }

        // Warp to any living member of a given genus name. Uses emergent genus names; falls back to Narrative.Name for unassigned creatures.
        public bool WarpToGenus(string genus)
        {
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                string g = GenusNameOf(c);
                if (g == genus) { WarpToEnt(c); return true; }
            }
            return false;
        }

        // Warp to any living member of the species = (genus, cosine body-plan cluster).
        // Used by RADIATION row clicks and OUTLIERS species-extreme warp (Census keys on genus×plan).
        public bool WarpToSpecies(string genus, int plan)
        {
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                if (c.plan != plan) continue;
                string g = GenusNameOf(c);
                if (g == genus) { WarpToEnt(c); return true; }
            }
            return false;
        }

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
