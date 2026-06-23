# Evolution of Form — final design (spec-ready)

Status: design, ready to implement. Branch context: `trait-architecture`.
Supersedes the synthesis + critique in `2026-06-22-organism-model-v2-*`. Every blocker (C1–C4)
and major (H1–H4, M1–M5, L1–L4) from the adversarial review is resolved below; each resolution is
called out inline as **[fix Cn/Hn/...]**.

---

## 1. Goal

Produce a real **radiation of evolved body FORMS**: distinct, persistent, niche-adapted body plans
that diversify over generations and read as species (a true animal radiation), instead of today's
state where creatures of one named "species" can have wildly different bodies.

Today form does not radiate because of three structural gaps, all verified in the current code:

1. **A species is named by FUNCTION ONLY.** `Narrative.Name(eff, carnivory)` (Narrative.cs:24)
   builds the binomial purely from the `eff` trait vector + diet; it never reads `BodyGenome`. So
   divergent body plans are never recognized or held distinct — they wander and get lumped.
2. **Form only WEAKLY drives fitness where life actually lives.** The far-field tick caches an
   ABSTRACT speed at birth (`OceanColony.Add`, line 163: `speed = (vent?riftSpeed:driftSpeed) *
   (1 + effBenefit*eff[F_Loco])`) — decoupled from the physical gait genes. The real-physics gait
   (SwimmerBuilder + Swimmer.Step) only runs for the ≤150 near-field avatars (`maxAvatars`, line
   85), a vanishing slice. Body shape and gait are nearly free for ~all the population.
3. **No force pulls forms APART** into distinct optima beyond the existing energy-base niches.

A solution must hit all three legs (A: form drives fitness in the far field, O(1) at birth; B:
niches reward distinct forms; C: species identity includes form, without name fragmentation), while
honoring the project constraints (thousands of creatures, asexual repro, boom-bust sensitivity,
no silent breakage, integrate-don't-break the in-flight economy + organism-v2 + analytics work).

---

## 2. Architecture — the three legs

### Leg A — FORM DRIVES FITNESS in the far field (O(1) at birth)

One combined genome walk `BodyGenome.Measure() → Morpho` (replacing the six independent walks)
produces shape descriptors. From them, `Add()` derives a **physics-honest cruise-speed proxy**
(`swimProxy`) and an `agility` term, both cached on `Ent`. FarTick then reads only cached fields:
streamlined bodies cruise + forage faster (A1), every shape pays a propulsion drag-tax (A2), escape
is two-strategy armored-OR-fast (A3), and streamlined predators hunt better (A4). No per-frame
walks, no allocation, no O(N²).

### Leg B — NICHES REWARD DISTINCT FORMS (measured + exogenously anchored)

Each niche already imposes different physics. We make each multiply a **different** form factor so
each niche's fitness peak sits at a different point in morphospace. The form↔niche fit enters as a
**mean-normalized reproduction bias** on the existing `carryingCap` brake (line 618) — it
redistributes births toward better-fit forms **without lowering the total birth budget** [fix H2],
so it cannot reintroduce boom-bust. Each niche optimum `T_niche` is **partly exogenous** (anchored
to the actual fitness terms + that niche's food field) with only a weak blend toward the survivor
mean [fix H1], so it cannot self-chase into drift.

### Leg C — SPECIES IDENTITY INCLUDES FORM (anti-fragmentation by data-relative bins)

`Narrative.PlanCode(Morpho, prevPlan)` quantizes form to a coarse 3-axis bauplan, **≤27 codes
total**. Bins are **data-relative quantiles** of the live population (recomputed on the slow Census
timer), not authored constants [fix C4] — so the bins are always populated (never collapse to 1–2)
and track the radiation as it spreads. A **hysteresis deadband on the quantile crossing** [fix C4]
stops name flicker. The code-word folds into `Name` and into the `Census` key. The genus-only
**event stream stays unchanged** (line 828 already keys EVENTS on genus), so plan churn never spams
EVENTS [fix C4, verified line 828 vs 986].

---

## 3. Files touched

| File | Changes |
|---|---|
| `Assets/ProceduralWorld/Scripts/Life/BodyGraph.cs` | New `struct Morpho`; one `Measure() → Morpho` walk via a **shared cap-parameterized walker** that copies SwimmerBuilder's transform math AND budget-consumption control flow [fix C2]; the six existing public methods become thin wrappers over `Measure()` [fix H4]; `swimProxy` closed form. |
| `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` | `Ent` gains `fineness, girth, propArea, asymmetry, compactness, swimProxy, agility, plan`; `Add()` caches `Morpho` + rewires line 163 speed (behind `swimGain`, behavior-neutral at 0 [fix M4]); FarTick A1–A4 (lines 574/584/611/701); mean-normalized `formFit` on the repro brake (line 618) [fix H2]; one-time `SwimCalibrator` in `Start` before seeding [fix M1]; quantile bin maintenance + `T_niche` measurement on the Census timer; Census keyed `(genus, species, plan)` with morpho accumulators (lines 980–1006); `WarpTo` matches the same 3-key [fix L4]; `BodyCensus()` mirroring `PlantCensus()`; new serialized dials. |
| `Assets/ProceduralWorld/Scripts/Life/Narrative.cs` | `PlanCode(Morpho, prevPlan, quantiles)` + a fixed form-word lexicon + `Name(eff, carnivory, plan)` overload. The 2-arg `Name` stays for the avg-eff `[NAME]` log (line 815). Genus path unchanged. |
| `Assets/ProceduralWorld/Scripts/Life/CreatureSwim.cs` | Add `EvaluateGenomes(IList<BodyGenome>)` exposing the existing batch machinery for the one-time calibrator. No change to `Run`. |
| `Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs` | Morphology view: top-N Census rows by abundance [fix M3] + the continuous morphospace scatter; reads the new per-species morpho averages + the calibration residual series. `WarpTo(genus, species, plan)` call updated to the 3-key [fix L4]. |

No GameObjects, shaders, scenes, or physics settings change. The LOD invariant (near = physics,
far = data) is preserved and in fact **tightened** (the far-field proxy is now consistent with the
near-field physics).

---

## 4. The new genome-derived O(1) metrics (BodyGraph.cs)

### 4.1 The `Morpho` struct

```csharp
public struct Morpho {
    // the existing six aggregates, now from ONE walk (28/6 data caps):
    public float mass, area, intake, bulk, avgDensity;
    public int   parts;
    // NEW shape descriptors (dimensionless ratios = "form"):
    public float length;       // z-extent of the built body in body frame
    public float girth;        // vol-weighted mean cross-section sqrt(x*ey) of Segment parts (frontal area alongDrag acts on)
    public float fineness;     // length / max(0.15, girth), clamp [1,12]  -> streamlining
    public float propArea;     // PROPULSIVE lateral surface, walked to the 16/5 PHYSICS caps [fix C2]
    public float asymmetry;    // |Σ side·attach.x·vol| of non-mirrored parts / Σvol, clamp [0,1]
    public float compactness;  // 1 / (1 + spatialVar / max(length^2, 1e-3))  -- mass concentration [fix H3]
    public float swimProxy;    // calibrated cruise-speed proxy (filled post-walk; see 4.3)
}
```

`compactness` is produced inside the single walk from the second moment of part positions (running
`Σvol·|p|²` vs `(Σvol·p)²`) — **not a second traversal** [fix H3]. `agility` is then derived in
`Add()` from struct fields only (no extra walk): `agility = (1 + agilK·compactness)·streamlineOf(m)`.

### 4.2 One cap-parameterized walker (signatures)

```csharp
public Morpho Measure();                                    // public entry; runs the two cap regimes, fills swimProxy
static void   Walk(PartGene p, Transform-free frame, int depth, int cap, int capDepth, ref Accum a);
// the six existing methods become wrappers:
public float EstimateMass()     => Measure().mass;          // [fix H4] kept so all other callers are unaffected
public int   PartCount()        => Measure().parts;
public float SurfaceArea()      => Measure().area;
public float IntakeCapacity()   => Measure().intake;
public float Bulk()             => Measure().bulk;
public float AvgDensity()       => Measure().avgDensity;
```

**Walk discipline — the two critical fixes:**

- **Transform + topology parity [fix C2].** The walker reproduces SwimmerBuilder.BuildPart **both**
  the transform math (lines 98–101: `localRot = Euler(orient.x, orient.y*side, orient.z*side)`,
  `localPos = (attach.x*side, attach.y, attach.z)*bodyScale`, `wp = worldPos + worldRot*localPos`)
  **and the budget-consumption control flow** (lines 95–96 early-out, and the mirror double-count at
  lines 138–139: `Walk(c); if (c.mirror) Walk(c, -side)`, each consuming one budget slot). It is the
  same DFS, same mirror double-visit, same `parts >= cap || depth > capDepth` early-out. This is the
  single source of truth shared by the proxy and the physics, so `length`/`asymmetry`/`propArea`
  describe the body the physics actually builds — no far/near speed teleport at `nearRadius`.
- **Two cap regimes in one pass.** Aggregate `mass/area/bulk/intake/avgDensity/length/girth/
  asymmetry/compactness` to the **data caps (28/6)** exactly as today (preserving existing numbers).
  Accumulate `propArea` and gait-relevant geometry **only for parts within the physics caps (16/5)**
  [fix C2/M5] — a part the physics never builds contributes **zero** thrust.

  `propArea` per qualifying Surface part = `(size.x · size.z) · (0.3 + |attach.z|)` (lateral plate
  area, levered by tail-ward placement, matching where `phase = -depth·swimWave` makes thrust).

**[fix M5 — acknowledged ceiling.]** Mutate allows up to 24 parts (BodyGraph line 128) but the
physics builds only 16. For >16-part bodies the tail-most propulsive parts are never built, so
`propArea` saturates and propulsive-form selection is strongest for ≤16-part bodies. We document
this and let the pelagic-hunter niche implicitly favor lower part counts; we do NOT silently report
"all big bodies swim the same." (Raising `SwimmerBuilder.MaxParts` is out of scope — it costs
near-field perf for the rare avatars.)

### 4.3 The swim proxy — a gait-honest closed form of `Swimmer.Step`

The physics (SwimmerBuilder line 133 + Swimmer.Step lines 31–43) runs **every** joint at body-level
`swimFreq`, with `phase = -depth·swimWave`, and **clamps `jAmp` to [32,58] while ignoring `jFreq`/
`jPhase` entirely**. Therefore the proxy MUST weight the live body-level genes (`swimFreq`,
`swimWave`) + part geometry, and MUST NOT reward the dead per-joint genes [fix C7 in synthesis,
verified line 133].

```
waveCoherence = clamp01(1 - |phaseSpan - PI| / PI)          // load-bearing gait term [fix L2]
   phaseSpan  = swimWave * (maxDepth - minDepth) of built propulsive parts
   // phase = -depth*swimWave is baked by the physics; a coherent traveling wave wants ~half a
   // wavelength (≈PI) across the body. Near 0 phase = rigid (no traveling wave); >2*PI = standing
   // wave / cancellation. Monotone toward PI; unit-tested on a known-good vs known-bad swimWave.
thrust = propArea * swimFreq * waveCoherence                 // body-level genes only; NO jAmp/jFreq
drag   = girth*girth * (1 + dragFromAsym * asymmetry)
hydro  = sqrt(thrust / (drag + 1e-3))
streamline = lerp(0.7, 1.3, invlerp(1.5, 8, fineness))      // log fineness distribution in Phase 1 [fix L1]
swimProxy = streamline * clamp(swimBias + swimGain * hydro, locoFloor, locoCeil)   // locoFloor ~0.8 keeps 93a4144
```

**Calibration — to the survival-validated band, NOT to the physics it derives [fix C1].** Running
`CreatureSwim.Evaluate` and correlating proxy-rank vs measured-rank would be a closed form of
`Step()` correlated against `Step()` — a near-1 residual by construction that validates nothing. So:

- The calibrator's only job is to set **scale**. Fit `swimBias`/`swimGain` once so the *population's*
  `hydro` distribution maps onto the survival-validated speed band commit 93a4144 established
  (measured avg ≈0.09, max ≈0.28 m/s → mapped to the working `[1.0, 2.8]` cruise band, i.e.
  `speedFloor ≈ 0.8 … speedCeil ≈ 2.8`).
- The proxy-vs-physics rank correlation is logged as an **internal consistency check only**
  (labeled as such, not as validation), so a regression that breaks the transcription is still
  observable [fix C1 + the physics-propagation graft, demoted to a diagnostic].
- **[fix M1]** Calibration runs once in `Start`, **before** `SeedColony`, guarded so the colony does
  not tick until it completes; `Physics.simulationMode` is restored in a `finally`. It is NEVER
  nested inside `FixedUpdate`/`FarTick` (the old hazard). A serialized `useConstantCalibration` dial
  lets us skip the K×600-step run entirely and use offline constants — eliminating the startup hitch
  in shipping builds.

**Cost:** one capped walk per birth replacing six → strictly cheaper than today.

---

## 5. Where the metrics plug into `Add()` and FarTick

### 5.1 `Add()` (OceanColony.cs lines 156–167)

Replace the six walks + the abstract speed line 163:

```csharp
var m = g.Measure();
e.mass=m.mass; e.area=m.area; e.mouth=m.intake; e.bulk=m.bulk; e.density=m.avgDensity; e.parts=m.parts;
e.fineness=m.fineness; e.girth=m.girth; e.propArea=m.propArea;
e.asymmetry=m.asymmetry; e.compactness=m.compactness; e.swimProxy=m.swimProxy;
e.agility = (1f + agilK * m.compactness) * StreamlineOf(m);                 // turn authority: compact + streamlined + symmetric
// F_Loco DEMOTED to a muscle modifier, but behavior-neutral at swimGain==0 [fix M4]:
float locoCoef = Mathf.Lerp(effBenefit, 0.5f * effBenefit, swimGain01);     // == effBenefit when swimGain==0
float locoEff  = 1f + locoCoef * (eff != null ? eff[F_Loco] : 0f);
float formSpeed = Mathf.Lerp(1f, swimBias + swimGain * e.swimProxy, swimGain01);   // == 1 when swimGain==0
e.speed = Mathf.Clamp((vent ? riftSpeed : driftSpeed) * locoEff * formSpeed, speedFloor, speedCeil);
e.plan  = Narrative.PlanCode(m, prevPlan, binQuantiles);                    // hysteresis vs parent's plan (Leg C)
```

`swimGain01` is `swimGain` normalized to its ramp range; at `swimGain==0` both `locoCoef` and
`formSpeed` collapse to today's exact values, so Phase 2 at `swimGain≈0` is **truly identical to
today** [fix M4]. `prevPlan` is threaded through `Reproduce → Add` (parent's `plan`); founders pass
`-1` (no parent).

### 5.2 FarTick fitness sites (all O(1) cached reads; every new term defaults to ×1)

- **A1 — cruise + forage reach (lines 701, 695/648).** `e.speed` already flows into `Move()` step
  length (line 701). **[fix M2]** Probe range is `35 + 60·Perception` (lines 648/695) — it does NOT
  use speed today, so streamlined bodies do not automatically sense farther; the reach advantage is
  step-length only. We add a small, dial-guarded speed coupling to the probe radius
  (`probe = 35 + 60·Perception + reachFromSpeed·(e.speed - 1)`, `reachFromSpeed` default 0) so the
  foraging-reach benefit is real and opt-in, not overstated.

- **A2 — propulsion drag-tax, NICHE-GATED (line 584 metabolism).** Multiply the burn by
  `(1 + swimCostK · sessileGate(troph) · propArea · swimFreq / max(mass,0.2))`. **[fix C3]** The
  `sessileGate` is `(1 - sessility(niche))`: a vent rifter / detritus cruiser / photic filterer
  whose niche optimum is low-propulsion is NOT taxed for fins it isn't using; only the pelagic
  hunter (where locomotion pays) pays the full tax. This breaks the "every cost, no compensating
  benefit → shed all fins → converge" attractor. A filterer's broad surface still counts as feeding
  `area`, never as a propulsive cost.

- **A3 — two-strategy escape (line 611).** `defense = (1 + sizeDefense·c.bulk) · (1 + escapeAgility·
  c.agility)`. Be **armored (bulk) OR fast (agile)** — two independently viable body plans → a
  disruptive axis distinct from the niche axis.

- **A4 — hunt acuity (line 572/574).** Fold `+ huntAgility·c.agility` into the `hunt` term so
  streamlined predators catch more `preyMass`. Predator form then diverges from grazer form.

Every A2–A4 term is a multiply/add around 1, behind its own dial defaulting to neutral.

---

## 6. Leg B — niche-distinct form optima (measured + exogenously anchored)

Each niche multiplies a **different** form factor, so the peaks sit apart in morphospace:

| Niche (TrophyOf + carnivory) | Rewarded form | Coupling site |
|---|---|---|
| Photic drifter / filterer | broad, low-fineness, high `area/mass`; cheap drift | photo grazing (line 541) gains a filter bonus for high `area/mass` + low fineness; A2 gate ≈ sessile |
| Vent rifter | compact, dense, armored, low-thrust sessile | crush band (lines 595–597) already rewards density; A2 gate ≈ sessile so fins aren't taxed [fix C3] |
| Detritus cruiser | slender, neutral-buoyancy, mid-streamline | `streamDiscount` dominates where snow is sparse (line 564); modest A2 gate |
| Pelagic hunter | streamlined tail-thrust darter, ≤16 parts | A4 hunt acuity + A1 reach; full A2 tax (streamlining is how it cuts the tax it pays most) |

**The divergence engine — mean-normalized repro bias [fix H2].** The form↔niche fit scales the
existing brake at line 618 **without changing the total birth budget**:

```csharp
float misfit  = MorphoDistance(formVec(m), T_niche[troph, carnBand]);        // weighted L2 in morphospace
float raw_i   = Mathf.Exp(-misfit / sigma);
float formFit = Mathf.Clamp(raw_i / meanRawFit, 0.5f, 1.5f);                  // RELATIVE bias, pop-mean ~1 [fix H2]
formFit = Mathf.Lerp(1f, formFit, formSelectionStrength);                     // strength 0 => identical to today
bool floorOK = nichePop[troph] > nicheRecoveryFloor;                          // never fires while a niche recovers [fix H2]
if (c.energy >= reproEnergy && pop.Count < maxCount &&
    rng.NextDouble() < Mathf.Clamp01(1f - pop.Count / carryingCap) * (floorOK ? formFit : 1f))
    Reproduce(c);
```

`meanRawFit` is the running population mean of `raw_i` (one accumulator, refreshed on the slow
timer). Because `formFit` is mean-normalized and clamped, total realized births stay governed solely
by the `carryingCap` brake — it **redistributes** births toward better-fit forms, it does not reduce
them, so it adds no new bust vector [fix H2]. The niche-recovery floor is a second guard.

**`T_niche` is partly exogenous [fix H1].** Each niche optimum is the morphospace point that
maximizes that niche's **actual fitness terms** (A1 reach + A4 hunt − A2 tax, evaluated against that
niche's food/prey field using the closed-form metrics) — an exogenous target that does NOT move with
the population. The survivor mean is blended in only at low weight on the slow timer:
`T_niche ← lerp(T_exogenous, survivorMean, nicheMeanBlend)` with `nicheMeanBlend` small. This stops
the self-chasing feedback loop (reward-proximity → moves-survivors → moves-optimum) that pure
endogenous measurement would create under asexual repro. The plankton depth-bands additionally
anchor the grazer optimum exogenously (food location is given).

**Why it persists.** Disruptive selection across niches + asexual no-gene-flow (a lineage drifting
toward a neighboring niche's optimum is outcompeted by the specialist already there) + the
niche-gated two-sided A2 cost (which keeps each niche multi-peaked rather than collapsing to a single
cheapest body) + exogenously anchored optima (no drift). The radiation is held, not switched on, and
not allowed to converge or wander.

---

## 7. Leg C — species identity includes form (anti-fragmentation)

### 7.1 `PlanCode` — a coarse 3-axis bauplan, ≤27 codes

```csharp
public static int PlanCode(Morpho m, int prevPlan, BinQuantiles q);   // returns 0..26
```

Three axes, each quantized to ≤3 **data-relative quantile** bins [fix C4]:

1. **Frame** — `parts` + symmetry (`asymmetry`) → {unitary, segmented, radial/asymmetric}
2. **Build** — `bulk / (area + ε)` → {gracile, intermediate, robust}
3. **Gait** — `swimProxy` tier → {sessile, cruiser, darter}

`BinQuantiles q` holds the current tertile cut-points of `parts`/`bulk-ratio`/`swimProxy`, recomputed
on the slow Census timer from the live population [fix C4]. Quantile bins guarantee every code can be
occupied (no collapse to 1–2) and track the radiation as it spreads — authored constants could not.

**Hysteresis deadband on the quantile crossing [fix C4].** A child adopts a new bin only if it
crosses the quantile boundary by a margin `binHysteresis` relative to its parent's `prevPlan`
(modeled on the LOD hysteresis at line 238). Applied to the quantile crossing, not an absolute value,
so genuine divergence still re-bins while edge flicker does not.

### 7.2 Folding into the name + Census

- `Name(eff, carnivory, plan)` overload appends one word from a fixed lexicon bounded by the 27-code
  ceiling (`gracilis`, `robustus`, `fusiform`, `discoidalis`, `sessilis`, `nectens` …). The 2-arg
  `Name` stays for the avg-eff `[NAME]` log (line 815), which has no single body.
- **Census (line 986)** keys on the full `(genus, species, plan)` → divergent forms become distinct
  rows = the radiation made visible. The `(genus, species)` split logic (line 989) is preserved; the
  plan word rides in the species field.
- **Event stream (line 828)** stays genus-only (verified: it already iterates `Census()` and groups
  by `sp.genus`) → no "new form" spam in EVENTS [fix C4].

### 7.3 WarpTo must match the 3-key [fix L4]

Today `WarpTo(genus, species)` matches `Narrative.Name(c.eff, c.carnivory)` (2-arg, line 885) while
the panel will display the 3-arg name. That mismatch would make warp-to-species silently fail for
every form-bearing name. Fix: add `WarpTo(genus, species, plan)` that matches the same 3-key Census
displays (reconstruct `Name(c.eff, c.carnivory, c.plan)` per candidate), and update
`AnalyticsScreen.cs:208` to call it with `s.plan`. Plant warp is unaffected.

---

## 8. Integration

**Economy change (shared-flux carrying capacity + snow-as-lagged-plankton + senescence):** untouched.
Every new term multiplies the **creature side** of feeding/defense/repro, never the field depletion
math. `formFit` rides the existing `carryingCap` brake and is mean-normalized, so it cannot create
births the cap forbids nor lower the total budget — no boom-bust reintroduction [fix H2].

**Organism-model-v2 (mouths / bulk / surface):** this **completes** v2. The merged `Measure()`
subsumes v2's `IntakeCapacity()` and `Bulk()` (now from one walk) and adds the locomotion-form metric
v2 listed as future work (`swimProxy` + `propArea` + `fineness`).

**Analytics Morphology view:** expose, all already cached or O(1):
- Per-`Ent`: `fineness, girth, propArea, asymmetry, compactness, swimProxy, agility, plan`.
- `Census` rows keyed `(genus, species, plan)` with `avgFineness / avgPropArea / avgAsymmetry /
  avgSwimProxy` (extra `+=` in the existing census loop, lines 994–1002).
- A `BodyCensus()` mirroring `PlantCensus()` (reusing its sample-timer + dictionary-group pattern);
  "notable/outliers" = species farthest from their niche `T` (the innovators).
- The calibration residual (the internal consistency check, §4.3) as a first-class series.
- **[fix M3]** The view caps named rows to **top-N by abundance** (mirroring AnalyticsScreen's
  existing `i < 5` plant slice at line 809) and leans on the continuous morphospace **scatter**
  (`bulk/area × swimProxy`, colored by `plan`) as the primary radiation visualization — the scatter
  compensates for the coarse 27-code names and avoids drawing the ~1,100-row theoretical ceiling.

---

## 9. Phased plan (each phase verifiable in-sim, smallest-risk-first)

**Phase 0 — Merge the walks (pure refactor, zero behavior change).**
Add `Morpho Measure()` (one cap-parameterized walker sharing SwimmerBuilder transform + topology;
dual caps). Make the six existing methods wrappers [fix H4]. `Add()` calls `Measure()` once.
*Verify:* `[LIFE]` mass/parts/mouth/bulk/density are a **hard diff** identical to pre-change [fix H4];
add a Phase-1 debug assert that the walker's built-part set equals `SwimmerBuilder.Develop(...).builds`
for a sample of genomes [fix C2]; FPS same or better. *Risk: none.*

**Phase 1 — Shape descriptors + scale calibration, LOGGED ONLY (no fitness change).**
Compute `fineness/girth/propArea/asymmetry/compactness/swimProxy/agility`; cache on `Ent`. Run the
one-time scale calibration in `Start` before seeding [fix M1] (or use constants); log the residual as
an internal consistency check [fix C1] and the `fineness`/`swimProxy` distributions [fix L1]. Speed
line unchanged. *Verify:* descriptors sane in the inspector; distributions span the proxy's active
ranges; no startup hitch (constant path) or a single bounded one (calibrated path). *Risk: none —
nothing reads the new fields for fitness yet.*

**Phase 2 — Form drives speed (A1), behind `swimGain` ramped from 0.**
Rewire line 163 to the calibrated `speed`, behavior-neutral at `swimGain==0` [fix M4]; preserve
`speedFloor`. Add the dial-guarded probe-reach coupling (default 0) [fix M2]. Ramp `swimGain` from 0
via the inspector, watching `[LIFE]` D-count and `Dcur`. *Verify:* no extinction/boom-bust;
streamlined bodies show higher `avgSpeed` in Census; colony stable (D ≈355 baseline). *Risk: low —
dial-guarded, floor preserved, neutral at 0.*

**Phase 3 — Two-sided costs + escape/hunt (A2/A3/A4), each dial from 0.**
Add the niche-gated A2 drag-tax (line 584) [fix C3], two-strategy A3 defense (line 611), A4 hunt
acuity (line 574). Ramp `swimCostK` / `escapeAgility` / `huntAgility` one at a time. *Verify:*
armored AND fast lineages both persist (disruptive axis works); no guild collapse; A2's niche gate
keeps sessile niches from shedding all structure [fix C3]. *Risk: medium — staged single-dial ramps,
all multiplicative-around-1.*

**Phase 4 — Niche form optima + exogenous `T_niche` (Leg B), `formSelectionStrength` from 0.**
Add mean-normalized `formFit` on the repro brake (line 618) [fix H2]; compute exogenous `T_niche`
with weak survivor blend on the slow timer [fix H1]; add the niche-recovery floor [fix H2]. Ramp
`formSelectionStrength`. *Verify:* Census shows distinct forms per niche; the morphospace scatter
shows separating, **stable** clusters (not drifting [fix H1]); total birth rate unchanged by the term
[fix H2]; persistence over many generations. *Risk: medium — rides the carryingCap brake,
mean-normalized, strength 0 is identity.*

**Phase 5 — Morphology-aware naming + Census (Leg C) + analytics.**
`PlanCode` with data-relative quantile bins [fix C4] + crossing hysteresis [fix C4]; `Name` overload;
Census keyed `(genus, species, plan)` with morpho accumulators; `WarpTo` 3-key + AnalyticsScreen call
update [fix L4]; `BodyCensus()`; expose the residual series; Morphology view top-N + scatter [fix M3].
*Verify:* occupied code count is healthy (quantile bins never collapse to 1–2, never exceed
genera×27) [fix C4]; no name flicker generation-to-generation [fix C4]; `WarpTo` lands on
form-bearing names [fix L4]; Morphology view renders named rows + scatter without row blowup [fix M3].
*Risk: low — naming is interpretation, never feeds back into the sim.*

Each phase is independently shippable and revertible; the risky legs (2–4) default to today's
behavior, so the radiation is **ramped in, not switched on**.

---

## 10. Performance budget

- **Per birth:** one cap-parameterized walk replacing six → strict net win. `agility`/speed/`plan`
  are O(1) arithmetic on the walk's outputs.
- **Per FarTick (per creature):** only multiplies/adds on cached `Ent` fields at the existing
  fitness sites (574/584/611/695/701/618). No walks, no allocation, no O(N²). `meanRawFit` and
  `nichePop` are single running accumulators.
- **Per slow timer (Census/HUD cadence, ~8 s, line 208):** recompute bin quantiles (one sort of a
  sampled subset), measure `T_niche` (closed-form maximization per niche), one string concat per
  Census bucket. Off the per-frame path.
- **Once at startup:** scale calibration K≈16 bodies × 600 steps, in `Start` before the colony ticks
  [fix M1] — or skipped via `useConstantCalibration`. Never nested in `FixedUpdate`.

---

## 11. Dials (serialized `[Header("Form")]` fields; every risky term defaults to off/neutral)

```
swimGain (ramp from 0)        formSelectionStrength = 0      sigma
swimBias                       nicheMeanBlend (small)         binHysteresis
speedFloor ≈ 0.8 (keeps 93a4144)  speedCeil ≈ 2.8            agilK
swimCostK = 0                  escapeAgility = 0              huntAgility = 0
reachFromSpeed = 0             nicheRecoveryFloor             recalibrateInterval
calK                           useConstantCalibration (bool)  locoFloor / locoCeil
```

**[fix L3 — stated tradeoff.]** `speedFloor ≈ 0.8` preserves commit 93a4144's anti-collapse floor,
but it also compresses the worst→best cruise gap, weakening A1 as a selective force. This is a
conscious choice: persistence (no lineage selected to a standstill) over maximal A1 selectivity. If a
stronger gradient is wanted later, lower `speedFloor` cautiously while watching D-count — but the
disruptive pressure primarily comes from Legs A3/A4 + B, not from A1's spread alone, so a modest
floor is acceptable.

---

## 12. Risks (resolved) and residual cautions

| Ref | Risk | Resolution in this design |
|---|---|---|
| C1 | Calibration correlates a closed form against itself | Calibrate **scale** to the survival-validated speed band; residual is a labeled internal check, not validation (§4.3) |
| C2 | `propArea` 16-cap uses wrong traversal vs SwimmerBuilder | Shared cap-parameterized walker copies transform **and** budget-consumption control flow incl. mirror double-count; Phase-1 built-part-set assert (§4.2) |
| C3 | A2 tax + Leg B stack into "shed fins" → convergence | A2 is **niche-gated** by sessility; sessile niches aren't taxed for unused propulsion (§5.2 A2, §6) |
| C4 | Authored bins collapse to 1–2 / churn at edges | **Data-relative quantile** bins on the slow timer + crossing hysteresis; EVENTS stays genus-only (§7.1) |
| H1 | Measured `T_niche` + asexual → self-chasing drift | `T_niche` is **exogenously anchored**, survivor mean blended only weakly (§6) |
| H2 | `formFit<1` lowers total births → new bust | `formFit` is **mean-normalized relative bias** (pop-mean ~1) + niche-recovery floor (§6) |
| H3 | `agility/compactness` undefined in the walk | `compactness` added to `Morpho` from the single walk's second moment; `agility` derived from struct fields (§4.1) |
| H4 | Six walks may have callers beyond `Add()` | Keep all six as **wrappers** over `Measure()`; Phase-0 **hard diff** (§4.2, §9) |
| M1 | 9,600 nested physics steps inside FixedUpdate | Calibrate in `Start` before seeding, `finally`-restore mode, or `useConstantCalibration` (§4.3) |
| M2 | Probe range uses Perception, not speed | Reach advantage is step-length only; opt-in `reachFromSpeed` probe coupling, default 0 (§5.2 A1) |
| M3 | Census rows up to ~1,100 | Top-N named rows + lean on the scatter (§8) |
| M4 | `F_Loco` demotion breaks Phase-2 neutrality at swimGain=0 | `locoCoef` and `formSpeed` lerp so swimGain=0 is exactly today (§5.1) |
| M5 | Genome 24-cap > physics 16-cap → propArea saturates | Documented ceiling; pelagic niche favors ≤16 parts; no silent "all big bodies swim the same" (§4.2) |
| L1 | fineness distribution may not span the term's range | Log it in Phase 1 (§9) |
| L2 | `waveCoherence` left as prose | Concrete monotone form around phaseSpan≈PI; unit-tested good-vs-bad swimWave (§4.3) |
| L3 | speedFloor vs A1 strength tension | Conscious choice stated; disruptive pressure leans on A3/A4/B (§11) |
| L4 | `WarpTo` 2-arg vs Census 3-arg mismatch | `WarpTo(genus, species, plan)` matches the 3-key; AnalyticsScreen:208 updated (§7.3) |

**Outcome.** With C3 (anti-converge, niche-gated cost), C4 + H1 (anti-collapse/anti-drift), and H2
(anti-bust) all resolved, the design yields a genuine, **persistent** radiation — distinct
niche-adapted body plans, recognized in the names and visible in the scatter — rather than the
convergence/drift/name-noise the unfixed plan would have produced. The performance story is a net win
(one walk replaces six; FarTick adds only cached multiplies; calibration is one-time or constant).

---

## 13. Global constraints (must hold)

- **No git attribution trailers.** No `Co-Authored-By`, no "Generated with Claude Code", no
  Claude/Anthropic credits in any commit message or PR body.
- **Forward-only render pipeline.** ProceduralWorld's custom shaders render only under the Forward
  `PC_RPAsset`; do not introduce anything that assumes Forward+. (No shader/material changes here.)
- **Serialized fields for all dials.** Every new tunable is a public serialized field under a clear
  `[Header]` so the owner can ramp risky terms from the inspector (the boom-bust safety contract).
- **LOD invariant preserved.** Near = real physics (≤`maxAvatars`); far = O(1) data. The new
  far-field proxy is made *consistent with* the near-field physics (shared walker), not a replacement
  for it — the physics still judges form for the visible avatars.
- **Smooth, behind dials, no silent breakage.** All risky behavior defaults to today's exactly
  (`swimGain=0`, `formSelectionStrength=0`, all cost dials 0); changes are ramped, diffed, and
  reverted per-phase.
