# Faithful-Animal Fidelity — Implementation Plan (growth box DEFERRED)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make the sim ANIMAL faithful to real bioenergetics / biomechanics / sensory ecology in real units (everything *except* the deferred ontogenetic growth box), so evolution's selection gradients come from honest organism physics; then re-calibrate the world to the faithful animal.

**Architecture:** Tier-ordered fixes, each shipped behind a blend/gain knob that defaults **byte-identically to today**. Verification rides three existing/extendable layers: (1) an EditMode **mechanism unit test** for the pure part of each fix (pattern = `SwimEvalTests`/`PredationPursuitTests`); (2) the **golden-master determinism test** (`GoldenMasterDeterminismTests`) — green while the knob defaults off, **re-baselined** when a fix is intentionally activated; (3) a **live `[TAG]` measurement** run for the world calibration. One coupled world re-calibration per tier bundle.

**Tech Stack:** Unity 6 / C# (`Assembly-CSharp` runtime + a single `ProceduralWorld.Life.Tests` EditMode/PlayMode NUnit asmdef, `InternalsVisibleTo("ProceduralWorld.Life.Tests")` already wired at `Assets/ProceduralWorld/Scripts/AssemblyInfo.cs:5`); Coplay MCP for live play/log reads; `System.Random` seeded determinism.

**Source spec:** `docs/superpowers/specs/2026-07-04-faithful-animal-fidelity-spec.md`. **Owner decisions (2026-07-04):** growth box deferred; harness-first (already exists).

> **Grounding note (2026-07-04 verified reads):** every file:line, code quote, knob name, and insertion point below was verified against committed source + `Assets/Scenes/SampleScene.unity`. `OceanColony.cs` is mutated by earlier phases, so **re-Read and re-confirm line numbers before editing** — but the mechanisms, symbol names, and the "does-not-exist-yet" flags are verified facts, not assumptions.

## Global Constraints

- **Frozen anchors — measurements, NEVER retuned to close a gap:**
  - `RhoWater = 1000`, `RhoNeutral = 4`, `KgPerSimMass = RhoWater/RhoNeutral = 250` — compile-time consts (`SimUnits.cs:31-33`), **duplicated by design** as local consts in the standalone `SwimEval.cs:68-69` (`RhoNeutral=4`, `KgPerSimMass=250`). Changing one copy without the other desyncs the eval from the economy.
  - `BasalWPerKg = 0.30` W/kg — the FROZEN derived anchor (`SimUnits.cs:34`, comment: "FROZEN; do NOT tune").
  - `N = SimUnits.JoulesPerSimEnergy(metabolicRate) = KgPerSimMass/metabolicRate * BasalWPerKg` (`SimUnits.cs:38`). At the **serialized** `metabolicRate = 0.25` (`OceanColony.cs:25`) this is `250/0.25 * 0.30 = 300` J/sim-energy. **`metabolicRate` is a serialized OceanColony field, NOT a SimUnits const** — a scene/TUNE override silently moves `N`. `N=300` holds only at `metabolicRate=0.25`.
  - `η_muscle ≈ 0.20` is the TARGET value for Task 6 — **it does not exist in code yet** (grep for `EtaMuscle`/`muscleEta` = 0 hits). It is ADDED with default `1.0` (byte-identical); `0.20` is the calibrated activation.
  - The bright-line rule: never retune `N`/`BasalWPerKg`/`metabolicRate` to fix a population, speed, or balance gap. Balance flows only through the labelled blend/gain knobs, calibrated AFTER the animal is faithful.
- **Seeded determinism is a hard contract.** Preserve the shared `System.Random` instance + exact draw order; a single RNG draw *before* a `>0` blend-knob guard breaks byte-neutrality. Every new `Ent` field is zeroed in `ResetEnt`. The golden-master hash must stay green for byte-neutral defaults.
- **Blend-knob gating.** Every behaviour-changing term ships behind a gain/blend knob defaulting byte-identical to today; ramp one dial at a time; any dial→0 is instant code-free rollback.
- **The live scene is NOT the code default — MEASURE the live value.** Two traps proven this session: (a) `LocoCostGain = 0.05` (`SampleScene.unity:983`, code default `0f`) → the `LocoCostGain>0` burn branch is **ACTIVE today**; the "byte-identical else-branch" (`OceanColony.cs:1542`) never runs. (b) Only 5 of the economy knobs are force-applied by `LifeEconomyConfig.Apply` (grazeRate/grazeMaxIngest/grazeHalfSat/grazeDeplete/assimGraze); the other named knobs (ventGrazeRate, mouthCapMax, pressPenalty, carnUpkeep, LocoCostGain, swimCostK, senesceRate) are plain serialized OceanColony fields whose live value is whatever `SampleScene.unity` holds.
- **Verify-live procedure.** Edit `.cs` while **stopped** → recompile → play → read `[TAG]` logs via `get_unity_logs` → stop → commit. Perf via `get_worst_cpu/gc_frames`, never the fps HUD. Domain reload is disabled → a `.cs` edit needs a stop→play cycle to load; a live `set_property` is a non-persisted probe (re-open scene to reset).
- **Golden re-baseline procedure.** When a fix intentionally changes the data-tier census: delete the golden txt → run `GoldenMasterDeterminismTests` once to re-capture (returns Inconclusive) → **inspect the new census against the expected direction** → commit the new golden as part of the same fix commit.
- **Git.** No attribution trailers. Targeted `git add` of named files only — never `-A`; never stage `Assets/Scenes/SampleScene.unity`, `Assets/ProceduralWorld/Sky.mat`, or `.claude/settings.local.json` unless the owner directs. Work on branch `energy-budget-fidelity`.
- **OUT OF SCOPE (deferred follow-on):** the ontogenetic growth box (mass as live state), born-small reproduction, and any fix whose *mechanism* requires live-growing mass. Mass-scaled reserves are IN scope using the current fixed adult mass.

---

## File structure (what each phase touches + the tests that guard it)

| File | Role | Guarding tests |
|---|---|---|
| `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` | the God-class sim: feeding, predation, burn, senses, reproduction | `GoldenMasterDeterminismTests`, `PredationPursuitTests` |
| `Assets/ProceduralWorld/Scripts/VentMat.cs` | vent-mat **biomass** field: `BiomassAt/ToughAt/ToxicAt/Deplete/AvgBiomass/Tick` (no per-vent energy accessor — chemo fix re-interprets at the graze site) | new `VentMatTests` |
| `Assets/ProceduralWorld/Scripts/PlanktonField.cs` | plankton field + `DensityBilinearAt` (**already exists**, `:257-270`) | golden-master |
| `Assets/ProceduralWorld/Scripts/MarineSnowField.cs` | snow field; `ConcentrationAt` cell-quantized (`:60`), `Produce` (`:59`); add `ConcentrationBilinearAt` | new test |
| `Assets/ProceduralWorld/Scripts/Life/SwimEval.cs` | locomotion physics; `StepLive` fin channel port; morphology heuristics; standalone file (local unit consts) | `SwimEvalTests`, `SwimFinLiftTests`, `EmbodiedOracleTests` |
| `Assets/ProceduralWorld/Scripts/Life/SimUnits.cs` | frozen unit anchors; add `EtaMuscle` | new anchor test |
| `Assets/ProceduralWorld/Scripts/Life/BodyGraph.cs` | genome `Measure` → `swimProxy`, `Morpho.mass`, streamline; Unity-light static (no OceanColony access) | `SwimEvalTests`, golden-master |
| `Assets/ProceduralWorld/Scripts/Life/LifeEconomyConfig.cs` | force-applies ONLY grazeRate/grazeMaxIngest/grazeHalfSat/grazeDeplete/assimGraze (+ snow) | golden-master |
| `Assets/ProceduralWorld/Scripts/Life/TraitSchema.cs` | trait indices; `F_Met` excluded from `InvestSum` upkeep (`:40`) | golden-master |
| `Assets/Scenes/SampleScene.unity` | knob defaults — **owner-committed, do NOT stage from here** | golden-master (pins its own) |
| `Assets/ProceduralWorld/Tests/*` | the verification suite | — |

**Existing tests to keep green:** `GoldenMasterDeterminismTests`, `EbtBodyDeterminismTests`, `EmbodiedOracleTests`, `SwimEvalTests`, `SwimFinLiftTests`, `PredationPursuitTests`, `ColonyAvatars*Tests`, `Sp1FoundationTests`, `SpatialHashTests`, analytics tests. **Test files that DO NOT EXIST and must be created:** `FeedingConservationTests`, `VentMatTests`, `LocoEnergyTests`, `SensingGradientTests`, `MetabolismTests`. There is exactly ONE test asmdef; new pure `[Test]` classes in namespace `ProceduralWorld.Life.Tests` need no asmdef edit and reach `internal` statics via the existing `InternalsVisibleTo`.

---

## Phase 0 — Baseline & re-baseline procedure (harness already exists)

### Task 0: Confirm a green baseline

**Files:** none (verification only).

- [ ] **Step 1: Owner runs the full EditMode+PlayMode suite** on branch `energy-budget-fidelity`, confirms all green — especially the `GoldenMasterDeterminismTests` life-census byte-identity. If red, STOP.
- [ ] **Step 2: Decide the already-committed bilinear `DensityBilinearAt` forage change** (this branch) — it changes navigation (data-tier). Keep-and-re-baseline or revert? Record the decision.
- [ ] **Step 3: Write the re-baseline command** into every Phase-1+ commit checklist.

> **Gate 0:** suite green; golden byte-neutral or re-baselined-with-owner-signoff; re-baseline procedure written into every downstream commit checklist.

---

## Phase 1 — Tier 1: First-law conservation

*The energy ledger is corrupted globally until these land; they gate the trustworthiness of every later measurement.*

### Task 1: Carnivory-scaled contact-capture seize (scale grip-gain at the call site)

**Files:** `OceanColony.cs` — the `ResolveCaptures` grip-accrual **call site** (`:724`); new field next to `gripRate` (`:62`). Test: `PredationPursuitTests`.

**Verified current code:**
```csharp
// OceanColony.cs:697-703  (pure, EditMode-testable, DO NOT change its signature)
internal static float GripStep(float grip, float dist, float strikeRange, float gripRate, float releaseRate, float gripThreshold, float dt)
{
    grip += (dist <= strikeRange ? gripRate : -releaseRate) * dt;
    if (grip < 0f) grip = 0f;
    if (grip > gripThreshold) grip = gripThreshold;
    return grip;
}
// OceanColony.cs:724  (the ONLY call site)
c.grip = GripStep(c.grip, dist, sr, gripRate, releaseRate, gripThreshold, dt);
// OceanColony.cs:62
public float gripRate = 1f;   // grip gained per second while in strike range (live-tuned)
// SampleScene.unity:924/926  → gripRate: 1, gripThreshold: 1.5  (NOT the 2.5 code default)
```

**Mechanism (verified):** `GripStep` accrues grip at a **flat** `gripRate`; the only carnivory test in the capture path is the `c.carnivory <= 0.01f continue` at `:719`. So a dabbler at `carnivory=0.02` seizes as fast as a full carnivore — this is the active removal channel that sterilizes the photo base (`EncounterGain=1` in the committed scene).

**Fix (verified insertion):** Scale the `gripRate` **argument at the call site** (`:724`), leaving `GripStep` pure. Add a testable pure factor:
```csharp
internal static float SeizeScale(float carnivory, float blend) => Mathf.Lerp(1f, carnivory * carnivory, blend);
// at :724
c.grip = GripStep(c.grip, dist, sr, gripRate * SeizeScale(c.carnivory, seizeCarnBlend), releaseRate, gripThreshold, dt);
```
`carnivory*carnivory` matches the existing hunt-acuity shape (`predPressure :1302`, `cAcuity :1332`). Only the `gripRate` arg is scaled; `releaseRate`/`gripThreshold` stay.

**Knob:** new serialized `public float seizeCarnBlend = 0f;` next to `gripRate` (`:62`). At `0` → `Lerp(1,·,0)=1` → byte-identical.

- [ ] **Step 1: Failing mechanism test** (`PredationPursuitTests`, pure): `SeizeScale(0.05,1)*100`-tick grip stays `< gripThreshold=1.5` (no capture); `SeizeScale(0.9,1)` grip exceeds it. Mirror the existing `Grip_accumulates_in_range_and_converts` shape; **use `gripThreshold: 1.5`, `gripRate: 1`, `releaseRate: 1.5` (the live scene values), not code defaults.**
- [ ] **Step 2: Run — FAIL** (`SeizeScale` undefined). **Step 3: Implement** `SeizeScale` + wire at `:724`. **Step 4: Run — PASS.**
- [ ] **Step 5: Golden-master — PASS unchanged** (`seizeCarnBlend=0`; confirm no RNG draw added before the guard — there is none, this is a pure arithmetic scale).
- [ ] **Step 6: Live activation** — `seizeCarnBlend=1` (predation on), read `[LIFE]`/`[CAP]`: near-herbivores stop capturing, photo-base deaths drop. Back to 0 for the commit.
- [ ] **Step 7: Commit** `OceanColony.cs` + `PredationPursuitTests.cs` — `feat(predation): carnivory-scaled seize at the GripStep call site behind seizeCarnBlend (byte-neutral)`.

### Task 2: Plankton-graze energy↔depletion coupling (`grazeStockCouple`)

**Files:** `OceanColony.cs` graze block; `LifeEconomyConfig.cs` (mirror the knob); `PlanktonField.cs` (`Deplete` already exists). Test: new `FeedingConservationTests` + golden.

**Verified current code:**
```csharp
// OceanColony.cs:1362  ingest (Holling type-II biomass intake)
float ingest = grazeMaxIngest * capacity * dens / (dens + grazeHalfSat) * cDt;
// OceanColony.cs:1363-1364  energy credited from the FULL ingest
float photoIntake = assimGraze * grazeRate * palat * ingest;
c.energy += photoIntake;
// OceanColony.cs:1379  field depleted by only grazeDeplete*ingest
plankton.Deplete(c.pos.x, c.pos.z, pband, grazeDeplete * ingest);
// OceanColony.cs:36 → grazeMaxIngest=0.25, grazeHalfSat=0.1, grazeDeplete=0.3
// LifeEconomyConfig.cs:19-23 force-applies grazeRate=15, grazeMaxIngest=0.25, grazeHalfSat=0.1, grazeDeplete=0.3, assimGraze=0.35
```

**Mechanism (verified):** energy is credited from the full `ingest`; the field loses only `0.3·ingest`. ~70% of ingested biomass is minted (energy credited, no matching stock removed). `grazeDeplete` is **not** an arbitrary term — it encodes the concentration model (one grazer clears a small fraction of a ~375 m cell, so density regulation emerges from N grazers). Ramp & measure; do not slam to 1.

**Fix (verified insertion at `:1379`):**
```csharp
plankton.Deplete(c.pos.x, c.pos.z, pband, Mathf.Lerp(grazeDeplete, 1f, grazeStockCouple) * ingest);
```

**Knob:** new `public float grazeStockCouple = 0f;` in OceanColony **AND mirrored into `LifeEconomyConfig.Apply`** (Awake force-applies the graze block; without the mirror the knob won't carry). At `0` → `Lerp(grazeDeplete,1,0)=grazeDeplete` → byte-identical.

- [ ] **Step 1: Failing test** `FeedingConservationTests`: assert `Mathf.Lerp(grazeDeplete,1,1)*ingest == ingest` and `...,0)==grazeDeplete*ingest`. **NOTE the Holling intake is inline in PASS-2, not a pure function — for a true conservation invariant, first extract a byte-identical pure helper (verified via golden), then assert `depleted ≤ standing dens`.**
- [ ] **Steps 2-4: FAIL → implement → PASS.**
- [ ] **Step 5: Golden — PASS unchanged** (gain 0).
- [ ] **Step 6: Live** — `grazeStockCouple` ramped, read `[LIFE]` plkAvg / Dfood: **measure the density-regulation effect** (full couple lets one grazer clear the per-individual `ingest`). Back to 0 for commit.
- [ ] **Step 7: Commit** `OceanColony.cs` + `LifeEconomyConfig.cs` + `FeedingConservationTests.cs`.

### Task 3: Chemo mat-grazing flux-bounded (energy-unit at the graze site)

**Files:** `OceanColony.cs` chemo intake (`:1411`/`:1416`). **NOT VentMat's stored units** — VentMat has no per-vent energy accessor; re-interpret `B·caloric` at the graze site. Test: new `VentMatTests` + golden.

**Verified current code:**
```csharp
// OceanColony.cs:1411-1412  energy credited
float chemoIntake = ventGrazeRate * B * share * palat * fe * herb * cDt;
c.energy += chemoIntake;
// OceanColony.cs:1416  biomass removed
ventMat.Deplete(v, ventGrazeImpact * B * share * palat * cDt);
// OceanColony.cs:79 → ventGrazeRate=60, ventGrazeImpact=0.1  (field defaults; NOT in LifeEconomyConfig; scene may override)
// VentMat.cs:68 Deplete(v,amount); VentMat.cs:51 growth = matFluxPerVent*matYield*...
```

**Mechanism (verified):** energy/removed = `ventGrazeRate/ventGrazeImpact · fe · herb = 60/0.1 · fe · herb ≈ 600·fe·herb`. There is **NO assimilation factor** on the chemo path (unlike plankton's `assimGraze` and snow's `assimSnow`). Mat biomass `B` is grown from finite flux (`VentMat.Tick`, biomass-denominated); grazing energy is minted from `B` by an unrelated caloric coefficient decoupled from what is removed.

**Fix (verified insertion at `:1411`):** blend `chemoIntake` toward a flux-bounded conserved form using the **same removed-biomass quantity** depleted at `:1416`:
```csharp
float removed = ventGrazeImpact * B * share * palat * cDt;             // == the :1416 depletion quantity
float chemoIntake = Mathf.Lerp(ventGrazeRate * B * share * palat * fe * herb * cDt,
                               assimChemo * ventCaloric * removed, ventFluxCouple);
```
Depletion at `:1416` stays the anchor. This makes chemo energy per tick ≤ `assim·(mat grazed)·caloric`, itself flux-bounded via `VentMat.Tick`.

**Knobs:** new `public float ventFluxCouple = 0f;` + `assimChemo` (+ `ventCaloric`), defaults chosen so `Lerp(...,0)` reproduces today's expression exactly. **`assimChemo` must be ADDED — no chemo assimilation term exists today.** ventGrazeRate/ventGrazeImpact are OceanColony field defaults (60/0.1), not LifeEconomyConfig — set them there and/or in the scene, not in the config.

- [ ] **Step 1: Failing test** `VentMatTests`: with `ventFluxCouple=1`, cumulative grazer energy over K ticks ≤ cumulative flux fed in; mat biomass never exceeds its flux-fed cap; `=0` → today's `ventGrazeRate·B` values. (Vent feeding is inline in PASS-2 — extract a byte-identical pure helper for a clean unit test.)
- [ ] **Steps 2-4: FAIL → implement → PASS.**
- [ ] **Step 5: Golden — PASS unchanged** (gain 0; golden runs with vents present — confirm byte-neutrality carefully).
- [ ] **Step 6: Live** — `ventFluxCouple=1`, read `[VENT]`: bacteria/chemoSym ratio falls toward the faithful ~1.5×; mat biomass stable. Back to 0.
- [ ] **Step 7: Commit** `OceanColony.cs` + `VentMatTests.cs`.

### Task 4: Predation-conservation assertions (mean-field path is DORMANT — verify, don't re-mint)

**Files:** `OceanColony.cs` — assertions/instrumentation only in the committed config. Test: golden + `[CONS]` audit (Task 15).

**Verified mechanism (correction to any "harden the mean-field bite" framing):**
```csharp
// OceanColony.cs:1454  the mean-field HUNT block is GATED OFF under smallWorld+EncounterGain>0
// OceanColony.cs:1458  float bite = huntStr*predGain*(avail/(avail+4f))*cDt;   // sole huntTake source (:1468)
// OceanColony.cs:1300  c.energy -= predConserve*prevHuntTake[cell]*...          // PASS-1b drain
// SampleScene.unity:919/921 → predConserve: 1, EncounterGain: 1
```
Because `EncounterGain=1` gates the mean-field HUNT block off, `huntTake` stays 0, so the `predConserve` PASS-1b drain removes nothing. **`ResolveCaptures` (`:731`, Task 9) is the SOLE active predation transfer in the committed scene.** So this task is: (a) assert `predConserve==1` and that no capture path mints, (b) the real transfer law-fix is Task 9, (c) the biological-pump egestion is Task 15.

- [ ] **Step 1:** Add the per-tick `[CONS]` conservation instrument (observational, byte-neutral) — Σ intake vs Σ source-debit − egestion; confirm the capture path (`:731`) is conservative (`transferFrac<1` ⇒ gain ≤ prey.energy).
- [ ] **Step 2:** Assert (test or runtime) the mean-field HUNT block is inactive under the committed scene (huntTake==0).
- [ ] **Step 3: Commit** the `[CONS]` instrument.

> **NEEDS-A-CLOSER-READ:** a *predation-kill egestion* (route `(1−AE)·take` to snow on a capture) is **not** in the verified findings. The death→snow pump already exists (`SinkCorpse`, `OceanColony.cs:1822`, mass-denominated). If the owner wants kill-egestion beyond corpse-sinking, trace `ResolveCaptures :731-736` fresh before adding.

### Task 4b: Marine-snow surface-sourcing fidelity (cut two bottom leaks — byte-neutral, AHEAD of the Task 5 re-cal)

**Why (traced + measured 2026-07-05, spec open-Q #9):** the snow field is a 2-D surface-column stock whose intended sources (plankton senescence + surface death) are correctly implemented, but two spurious *bottom* sources leak into it — the rifter fecal pump (`:1444`) and the un-depth-gated corpse sink (`:1851`). These transmit the chemo-mint shock into the detritus web; killing the mint in isolation extinct-ed drifters/snow-feeders *because of this coupling*. Fix them, then the chemo re-cal (Task 5) stops cascading.

**Files:** `OceanColony.cs` (two call sites + two knobs + two pure helpers), `MarineSnowField.cs` untouched. Test: `Assets/ProceduralWorld/Tests/MarineSnowSourcingTests.cs` (new) + golden (owner).

**Interfaces / Produces:**
- `public float ventFecalSnowGain = 1f;` — fraction of the rifter fecal→snow pump retained. Byte-neutral at **1** (today); faithful target **0**.
- `public float corpseSnowDepthGain = 0f;` — blend of the photic-zone depth-gate on `SinkCorpse`. Byte-neutral at **0** (ungated, today); faithful target **1**.
- `internal static float VentFecalSnow(float chemoIntake, float fecalToSnow, float ventFecalSnowGain) => chemoIntake * fecalToSnow * ventFecalSnowGain;`
- `internal static float CorpseSnowDepthWeight(float cy, float seaY, float lightDepth, float corpseSnowDepthGain)` → `Mathf.Lerp(1f, Mathf.Clamp01(1f - (seaY - cy) / lightDepth), corpseSnowDepthGain)` (photic=1 at surface, 0 below `lightDepth`).

- [ ] **Step 1:** Add the two knobs + two `internal static` helpers next to `ChemoIntake`/`GrazeDepleteFrac`/`SeizeScale`.
- [ ] **Step 2:** Call site `:1444` → `marineSnow.Produce(c.pos.x, c.pos.z, VentFecalSnow(chemoIntake, fecalToSnow, ventFecalSnowGain));`
- [ ] **Step 3:** Call site `:1851` (`SinkCorpse`) → multiply the produced amount by `CorpseSnowDepthWeight(c.pos.y, seaY, lightDepth, corpseSnowDepthGain)`.
- [ ] **Step 4:** `MarineSnowSourcingTests`: `VentFecalSnow` byte-neutral at gain 1 (== `chemoIntake*fecalToSnow`), 0 at gain 0; `CorpseSnowDepthWeight` byte-neutral at gain 0 (==1 for any depth), photic-surface=1 / deep=0 at gain 1, monotonic in depth.
- [ ] **Step 5:** Compile-clean (Coplay `check_compile_errors`) + live byte-neutral smoke (defaults → committed baseline census) + golden (owner).
- [ ] **Step 6: Commit** (`OceanColony.cs` + `MarineSnowSourcingTests.cs` only).

> **Gate 4b:** at default knobs the census is byte-identical (golden green). Ramped (`ventFecalSnowGain→0`, `corpseSnowDepthGain→1`) the snow field draws only from surface senescence + photic death — verified live, and the decoupling hypothesis re-tested (kill the mint under the fix → drifters do NOT collapse).

### Task 5: Tier-1 coupled world re-calibration + gate

- [ ] **Step 1:** Ramp `seizeCarnBlend`, `grazeStockCouple`, `ventFluxCouple` (+ Task 15 `egestCouple`) together — one coupled re-tune.
- [ ] **Step 2: Seed sweep** (≥3 seeds); read `[LIFE]`/`[TROPHY]`/`[VENT]`/`[CONS]` for multi-minute stability.
- [ ] **Step 3:** `[CONS]` shows zero net mint; emergent transfer efficiency ∈ Lindeman 5–20%.
- [ ] **Step 4:** Re-baseline the golden (owner sign-off).

> **Gate 1:** no channel mints energy; carnivory-scaled seize stops non-carnivore capture; ecosystem holds multi-minute across the seed sweep OR owner accepts the emergent equilibrium. Golden re-baselined.

---

## Phase 2 — Tier 2: Movement into the fitness loop

### Task 6: Muscle-efficiency (η) divisor on the locomotion debit

**Files:** `OceanColony.cs` — **THREE** dELoco sites; `SimUnits.cs` add `EtaMuscle`. Test: new `LocoEnergyTests` + golden.

**Verified current code (no η divisor anywhere):**
```csharp
// OceanColony.cs:1508  embodied path (live-charged; the ACTIVE path at LocoCostGain=0.05)
dELoco = dW / SimUnits.JoulesPerSimEnergy(metabolicRate);
// OceanColony.cs:1525  legacy species-cache path (also live-charged)
dELoco = work / SimUnits.JoulesPerSimEnergy(metabolicRate);
// OceanColony.cs:1555  observational [LOCO] log-only copy
float dELocoLog = workLog / SimUnits.JoulesPerSimEnergy(metabolicRate);
// SimUnits.cs:38 JoulesPerSimEnergy(mr) => KgPerSimMass/mr*BasalWPerKg   (no eta member; SimUnits.cs:29-39)
```

**Mechanism (verified):** the debit banks raw fluid-mechanical work 1:1 (implicit η=1), understating true metabolic loco cost by ~1/η (~4–5×; striated muscle η≈0.20–0.25).

**Fix (verified):** add `public const float EtaMuscle = 1.0f;` to `SimUnits` (mirrors the frozen-anchor pattern) and divide at every site:
```csharp
dELoco = dW / (SimUnits.EtaMuscle * SimUnits.JoulesPerSimEnergy(metabolicRate));   // :1508 and :1525
```
Touch `:1555` too for a consistent `[LOCO]` readout.

**Knob:** `EtaMuscle` (NEW). Default `1.0` → byte-identical. **`LocoCostGain=0.05` in the live scene means the embodied branch is ACTIVE — `EtaMuscle=1.0` is byte-identical, but any η<1 immediately raises the (0.05-weighted) burn.** The activation rides Task 8's ramp.

- [ ] **Step 1: Failing test** `LocoEnergyTests`: `dW/(0.20·N)` = 5× `dW/N`; `dW≤0 → 0`; NaN/Inf → 0. Also add a pure test that `JoulesPerSimEnergy(0.25)==300`.
- [ ] **Steps 2-4: FAIL → implement (touch 1508 + 1525, and 1555) → PASS.**
- [ ] **Step 5: Golden — PASS unchanged** (`EtaMuscle=1.0`). **Step 6:** activation deferred to Task 8.
- [ ] **Step 7: Commit** `SimUnits.cs` + `OceanColony.cs` + `LocoEnergyTests.cs`.

### Task 7: Retire the `dragTax` standing proxy (dead-code removal — already inert)

**Files:** `OceanColony.cs` (`:1486` dragTax, `:1542` else-branch). Test: golden.

**Verified current code:**
```csharp
// OceanColony.cs:1486  computed unconditionally
float dragTax = 1f + swimCostK * SessileGate(c) * c.propArea * c.genome.swimFreq / Mathf.Max(c.mass, 0.2f);
// OceanColony.cs:1489  if (LocoCostGain > 0f) { ...honest debit path, NO dragTax... }
// OceanColony.cs:1542  else { burn = ... * carnCost * dragTax * cDt; }   // ONLY dragTax multiply
// OceanColony.cs:111 swimCostK=0f (code) ; SampleScene.unity:979 swimCostK: 0.3 ; :983 LocoCostGain: 0.05
```

**Mechanism (verified correction):** dragTax is **already inert in the live scene** — `LocoCostGain=0.05 > 0` forces the if-branch (`:1489`); the only site multiplying dragTax (`:1542`) never runs. Retiring it is **byte-identical NOW**, irrespective of `swimCostK=0.3`. This is dead-code removal, not a cost substitution.

**Fix:** delete the `* dragTax` factor from the else-branch (`:1542`) and remove the dragTax computation (`:1486`). Delete the branch factor itself (do NOT merely zero `swimCostK`) so a future `LocoCostGain=0` cannot resurrect a non-unity dragTax (`swimCostK=0.3 ⇒ dragTax≠1`).

- [ ] **Step 1:** Re-Read: confirm the `:1489` honest branch never reads `dragTax`.
- [ ] **Step 2:** Remove `* dragTax` from `:1542` + the `:1486` computation. Byte-neutral at the live config.
- [ ] **Step 3: Golden — PASS unchanged.** **Step 4: Commit** `OceanColony.cs` — `refactor(loco): retire inert dragTax proxy from the else-branch burn`.

### Task 8: Port the circulatory fin-lift channel into `StepLive` (mirror `Step`, oracle re-baseline, no scalar)

**Files:** `SwimEval.cs` `StepLive`. Tests: `SwimFinLiftTests` (extend), `EmbodiedOracleTests` (re-baseline). NOT the LIFE-census golden -- it never runs `StepLive` (`smallWorld=false` + `maxAvatars=0`), so this change cannot touch it.

**Verified current code:**
```csharp
// SwimEval.cs:930-933  StepLive thrust = reactive term ONLY
float tReact = ReactiveThrust(_mt, Vt, U, s);
float Wt = Crossflow(Vt, U, s);
float pWake = WakePower(_mt, Mathf.Max(0f, U), Wt);
Vector3 fThrustW = tReact * fwdWorld;                 // thrust at the tail tip
// SwimEval.cs:940  tauYaw = rTip.x*fThrustW.z - rTip.z*fThrustW.x;   // torque picks up whatever is in fThrustW
// SwimEval.cs:1008  LiveWork += (pWake + wDrag) * Dt;                 // ledger consumed by SP2 loco debit
// The one-shot Step already has the fin channel:
// SwimEval.cs:723-724 if (_finActive) tFin = CirculatoryLiftThrust(_finAL,_finAR,_finS,U,Vt,s,out pFin);
// SwimEval.cs:762 fStream = (tReact + tFin)*_fThrust + fDrag;  :772 MechWork += (pWake+pFin+wDrag)*Dt
// SwimEval.cs:365 CirculatoryLiftThrust is PUBLIC STATIC; fin fields _finActive/_finS/_finAR/_finAL set by ctor via CreateLive (:531-539)
// SteerableEbtBody.cs:51 internal float WorkDone => _sim.LiveWork;
```

**Mechanism (verified):** `StepLive` (embodied) has **no** `_finActive`/`tFin`/`pFin`/`CirculatoryLiftThrust` reference — thrust is `tReact`-only and the ledger is `pWake+wDrag`-only. Embodied bodies get self-start reactive thrust but no aspect-ratio foil-lift, and their `WorkDone/LiveWork` omits the fin's induced/profile wake. Fin geometry is already populated on the live path (no new plumbing to READ it).

**Fix (mirrors the one-shot `Step` 1:1, using the EXISTING `_finActive` fin fields -- no new variable, no scalar, no threading):**
```csharp
// after pWake at :932  -- call the SAME channel Step (:723-724) already calls
float tFin = 0f, pFin = 0f;
if (_finActive) tFin = CirculatoryLiftThrust(_finAL, _finAR, _finS, U, Vt, s, out pFin);
// change :933  -- fin thrust joins the tail-tip thrust; tauYaw (:940) then credits it automatically
Vector3 fThrustW = (tReact + tFin) * fwdWorld;
// change :1008  -- add pFin to the work ledger; extend the finite-guard to pFin (mirror Step :772)
if (IsFinite(pWake) && IsFinite(pFin) && IsFinite(wDrag)) LiveWork += (pWake + pFin + wDrag) * Dt;
```

**Why no `FinLiftGain` scalar (design change 2026-07-05):** the earlier byte-neutral-knob version threaded a global staging scalar through per-body construction (`OceanColony.finLiftGain` -> `CreateLive` -> `readonly` on `Sim`) purely to keep the embodied oracle bit-identical until a later flip. But `StepLive` is not in the determinism (LIFE-census) golden at all, and `EmbodiedOracleTests` is re-baselined on activation either way -- so the scalar bought nothing but plumbing. Port the channel directly (gated on the existing `_finActive`, exactly like `Step`) and re-baseline the oracle in the SAME commit with a fin-only diff check. A mutable `static` on `SwimEval` was never an option -- `OceanColony.cs:794` relies on SwimEval having NO mutable statics for `StepBodies` thread-safety.

- [ ] **Step 1: Extend `SwimFinLiftTests`** -- an embodied Surface-caudal-fin body driven via `StepLive` gains circulatory thrust (its `LiveWork` / net displacement matches the one-shot `Step` fin channel within tolerance). A Segment-tail body's `StepLive` is BIT-IDENTICAL before/after (its `_finActive` is false, so its path is untouched) -- assert that explicitly.
- [ ] **Step 2: Implement** the three-line port above.
- [ ] **Step 3:** Run `SwimFinLiftTests` -- fin-body gains thrust PASSES, Segment-body identity PASSES.
- [ ] **Step 4: Re-baseline `EmbodiedOracleTests`, verifying the diff is FIN-ONLY** -- Segment-tail oracle bit-identical; Surface-fin oracle changed AND physically plausible (faster and/or lower cost-of-transport from the added lift, not a blow-up). This fin-only check IS the safety net the dropped byte-neutral default stood in for. Sanity-check that folding `tFin` into `fThrustW` (hence into `tauYaw` at :940) does not destabilize yaw on a fin body.
- [ ] **Step 5: Commit** `SwimEval.cs` + `SwimFinLiftTests.cs` + the re-baselined `EmbodiedOracleTests` golden. (Owner-run: the controller cannot execute the oracle to re-baseline it.)

> **Gate 8:** `StepLive` fin channel matches `Step`; Segment-tail bodies bit-identical (oracle + unit test); Surface-fin oracle re-baselined with a verified fin-only, physically-plausible diff. LIFE-census golden untouched (StepLive not exercised there).

### Task 8b: Tier-2 coupled activation + movement-into-fitness gate

The Tier-2 CODE is byte-neutral / oracle-only until the locomotion cost is switched on: Task 6 (eta divisor, `EtaMuscle=1`), Task 7 (dragTax retired), Task 8 (fin channel now live in `StepLive`). This is the ONE coupled live re-tune for the movement bundle -- the Tier-2 analogue of Task 5.

- [ ] **Step 1: Activate the loco cost.** `LocoCostGain` 0.05 -> 1 (live/serialized `set_property`) AND `SimUnits.EtaMuscle` 1.0 -> faithful ~0.20 (a `const` edit + recompile -- the frozen-anchor way, NOT a live knob). Fin channel is already on from Task 8. Seed sweep.
- [ ] **Step 2:** Read `[LOCO]`: acceptance = loco/basal ~2-5x SMR at cruise, and mean cost-of-transport DECLINES under selection over generations. If far off, re-calibrate WORLD food productivity, never `N` or `eta` (both frozen).
- [ ] **Step 3:** Re-baseline the LIFE-census golden at the committed activated config (owner sign-off).

> **Gate 2:** `[LOCO]` loco/basal in ~2-5x SMR at cruise across the seed sweep; mean COT declines under selection; LIFE-census golden re-baselined at the activated config.

---

## Phase 3 — Tier 4: Transfer, gape, allometric metabolism

### Task 9: Predation transfer = AE·bodyEnergy(prey mass)

**Files:** `OceanColony.cs` `ResolveCaptures` take (`:731`). Test: `PredationPursuitTests`.

**Verified current code:**
```csharp
// OceanColony.cs:731-732
float take = transferFrac * prey.energy;
pred.energy += take; pred.intakeThisTick += take;
// OceanColony.cs:734  if (pred.energy > energyCap) pred.energy = energyCap;   // keep this clamp
// OceanColony.cs:65 transferFrac=0.6 ; SampleScene.unity:927 transferFrac: 0.6
// mass sources: OceanColony.cs:559 e.mass = m.mass ; :555 e.mBodyEval = SwimEval.BodyMass(g)
```

**Mechanism (verified):** yield tracks the prey's momentary energy reserve, not its body. A starved prey yields ~nothing; the whole prey is then removed (`:736`).

**Fix (verified insertion at `:731`):**
```csharp
float take = Mathf.Lerp(transferFrac * prey.energy,
                        transferFrac * tissueEnergyDensity * prey.mass, bodyEnergyBlend);
```
`transferFrac` (0.6) doubles as the assimilation efficiency AE. Keep the `energyCap` clamp at `:734`.

**Knobs:** `bodyEnergyBlend = 0f` (NEW) + `tissueEnergyDensity` (NEW constant, sim-energy per unit mass). **`bodyEnergy(mass)` DOES NOT EXIST** — no energyDensity/tissueEnergy constant anywhere (grep = 0); `transferFrac` is the sole transfer coefficient today. **Pick the mass:** `e.mBodyEval` (SwimEval structural SI mass) is the physically-grounded one; `e.mass` (Morpho intake-derived) differs. Apply at `:731` (`ResolveCaptures`), **NOT** the `predConserve` pool (dormant, Task 4).

- [ ] Steps: failing `PredYield`-style test (big prey with tiny reserve worth its tissue at gain 1; identity at gain 0) → implement + add `tissueEnergyDensity` → golden green (gain 0) → live (kill yield tracks prey SIZE; restores size-refuge) → commit.

**Calibration hook:** `tissueEnergyDensity` (tissue ~5–7 kJ/g wet, in sim units); re-check transfer efficiency.

### Task 10: Gape-limited predation prey-size gate

**Files:** `OceanColony.cs` `AcquireNearestPrey` (`:635-648`) + `PredationSense` lock-retention (`:663-666`). Test: `PredationPursuitTests`.

**Verified current code:**
```csharp
// OceanColony.cs:640-642  prey candidate filter — NO size term
var p = pop[_predBuf[k]];
if (p.id == c.id || p.body == null || p.carnivory >= 0.5f) continue;   // only non-carnivore biomass is prey
if (DetectGate(c, p) <= 0f) continue;                                  // light + Perception + electro; NO size
// OceanColony.cs:663-665  sticky-lock retention
bool ok = tgt != null && tgt.body != null && tgt.carnivory < 0.5f
          && Dist2XZ(c.body.Center, tgt.body.Center) <= sr * sr && DetectGate(c, tgt) > 0f;
if (!ok) c.preyTargetId = AcquireNearestPrey(c);
// OceanColony.cs:723 sr = BodyRadius(c)+BodyRadius(tgt)+strikeReach   → bigger prey EASIER to contact
// gape proxy: OceanColony.cs:572 e.mouth = m.intake (comment :54 "mouth gape"); prey size: e.mass/e.bulk/BodyRadius
// OceanColony.cs:1596 sizeDefense*c.bulk — the ONLY size term, in the DORMANT mean-field mortality roll (:1587 gated off)
```

**Mechanism (verified):** the active contact path has **ZERO** size dependence — a tiny predator can lock and capture an arbitrarily huge prey; the strike range even makes bigger prey easier to contact. `sizeDefense*bulk` is dead under `EncounterGain=1`.

**Fix (verified insertion):** add a gate inside the `AcquireNearestPrey` loop (between `:642` and `:643`) and **mirror it into the `PredationSense` `ok` test (`:663`)** so an over-gape locked target is dropped rather than pursued forever:
```csharp
if (gapeLimitGain > 0f && PreySize(p) > GapeCap(c)) continue;
// predator gape proxy = c.mouth (== Morpho.intake) or BodyRadius(c); PreySize from p.mass / p.bulk / BodyRadius(p)
```

**Knob:** `gapeLimitGain = 0f` (NEW). Guard with `if (gapeLimitGain > 0f)` → no candidate rejected on size → byte-identical. **Do NOT rely on `sizeDefense`** (dead path). `gape` is not a distinct field — the proxy is `e.mouth` (= Morpho.intake).

- [ ] Steps: failing test (large-prey/small-gape not acquired at gain 1; acquired at gain 0; a too-big *locked* target is dropped) → implement gate in `AcquireNearestPrey` + mirror at `:663-665` → golden green (gain 0) → live (size-ratio window emerges) → commit.

### Task 11: Bound `F_Met` (floor) + aerobic-scope ceiling on burn

**Files:** `OceanColony.cs` `metBase` (`:1480`) + both burn branches. Test: golden + new `MetabolismTests`.

**Verified current code:**
```csharp
// OceanColony.cs:1480
float metBase = 1f / (1f + 0.5f * c.eff[F_Met]);          // bounded to (0,1] but NO floor
// OceanColony.cs:1496 (LIVE path, LocoCostGain=0.05)
float burnBase = metabolicRate * c.mass * (metBase + effUpkeep * invest) * pressTax * carnCost * cDt;
// OceanColony.cs:1531 burnLoco = burnBase + dELoco*SessileGate(c);  :1537 burn = Mathf.Lerp(burnBase, burnLoco, LocoCostGain);
// OceanColony.cs:1542 (else branch) burn = ... * carnCost * dragTax * cDt;
// OceanColony.cs:1567-1568 c.burnThisTick = burn; c.energy -= burn;   // NO clamp anywhere before this
// TraitSchema.cs:40 s -= eff[F_Met] + baseTrophy;   // F_Met deliberately excluded from InvestSum upkeep
```

**Mechanism (verified):** `metBase` is already bounded to (0,1] but has **no FLOOR** (high F_Met drives basal → 0) and there is **no aerobic-scope CEILING** on total burn (`dELoco` added uncapped at `:1531`, applied raw at `:1568`). F_Met is a one-sided free benefit (no upkeep, no floor).

**Fix (verified):**
```csharp
float metBase = Mathf.Max(metBaseFloor, 1f / (1f + 0.5f * c.eff[F_Met]));   // :1480; floor default 0 → Max(0,x)=x
// after burn is finalized, before c.energy -= burn (:1567), touching BOTH branches:
if (aerobicScopeMax > 0f) burn = Mathf.Min(burn, aerobicScopeMax * metabolicRate * c.mass * cDt);
```

**Knobs:** `metBaseFloor = 0f` (Max floor, identity at 0); `aerobicScopeMax = 0f` (disabled at 0). **CRITICAL:** the live path is the `LocoCostGain=0.05` Lerp branch (`:1537`) fed by `burnBase` (`:1496`), NOT the else branch (`:1542`) — the floor and ceiling must touch BOTH branches.

- [ ] Steps: failing `MetabolismTests` (clamped `metBase` floor; burn capped) → implement in both branches → golden green (defaults 0) → live (efficiency stops fixating to 0) → commit.

### Task 12: Carnivory upkeep quadratic → linear

**Files:** `OceanColony.cs` `carnCost` (`:1483`). Test: `MetabolismTests`.

**Verified current code:**
```csharp
// OceanColony.cs:1483
float carnCost = 1f + carnUpkeep * c.carnivory * c.carnivory;   // QUADRATIC (comment mislabels it "sub-linear")
// OceanColony.cs:69 carnUpkeep=0.6 (CODE default) ; SampleScene.unity:934 carnUpkeep: 0.4 (LIVE; not in LifeEconomyConfig)
```

**Mechanism (verified):** live `carnCost = 1 + 0.4·carn²` (scene value 0.4, not the 0.6 code default). Quadratic (super-linear over 0..1), so dabblers pay disproportionately little.

**Fix (verified):**
```csharp
float carnTerm = Mathf.Lerp(c.carnivory * c.carnivory, c.carnivory, carnCostLinearBlend);
float carnCost = 1f + carnUpkeep * carnTerm;
```

**Knob:** `carnCostLinearBlend = 0f` (identity → `carn²`). Multiplies into BOTH burn branches (`:1496`, `:1542`). **Ship only with Tier-1 conservation active** (else it's the only pyramid tax).

- [ ] Steps: failing test → implement → golden green → live (paired with Tier-1) → commit. **Owner call:** coupling order with Task 4/5.

### Task 13: Kleiber sub-linear basal mass exponent (measure-first)

**Files:** `OceanColony.cs` burn base (`:1496` LIVE + `:1542`). Test: golden + a `[ALLO]` live measurement.

**Verified current code:** basal scales as `metabolicRate * c.mass` — exponent **1.0** (no `Mathf.Pow` anywhere in burn). `c.mass = m.mass` assigned once at birth (`:559`). `basalLive/basalPerSec` (`:1510/1527/1557/2337`) are **OBSERVATIONAL** (the `[LOCO]` diagnostic) — leave them linear.

**Fix (verified, BOTH sites):**
```csharp
metabolicRate * kleiberRefMass * Mathf.Pow(c.mass / kleiberRefMass, kleiberExp)   // replaces metabolicRate*c.mass
```

**Knobs:** `kleiberExp = 1f` (`Pow(x,1)=x`, refMass cancels → identity); `kleiberRefMass` (pivot so magnitude is preserved at exponent 1). Set `kleiberExp≈0.75–0.9` for sub-linear allometry. **Edit BOTH `:1496` and `:1542`** — editing only the else branch leaves the live path unchanged.

- [ ] Steps: add `[ALLO]` instrument (byte-neutral) → live-measure the realized exponent → implement behind `kleiberExp` pinned at `kleiberRefMass` → golden green (exp 1) → live (exponent ∈ [0.75, 0.90]) → commit.

> **Gate 3:** kill yield tracks prey size; gape size-ratio window emerges; `F_Met` floored + aerobic-scope ceilinged; carnivory upkeep linear (with Tier-1 on); measured basal exponent ∈ [0.75, 0.90]. Golden re-baselined per activation.

---

## Phase 4 — Tier 5: Sensory laws + the biological pump

### Task 14: Bilinear `PreyAt` / `SnowAt` reads

**Files:** `OceanColony.cs` `PreyAt` (`:1884`), `SnowAt` (`:1805`); `MarineSnowField.cs` add `ConcentrationBilinearAt`; a new flat-array bilinear helper for `preyMass`. Test: new `SensingGradientTests`.

**Verified current code:**
```csharp
// OceanColony.cs:1883 Sense3(mode,...) => mode==1?PreyAt : mode==2?SnowAt : plankton.DensityBilinearAt(...)
// OceanColony.cs:1884 PreyAt(x,z) => preyMass[plankton.CellOf(x,z)]        // CELL-QUANTIZED
// OceanColony.cs:1805 SnowAt(x,z) => marineSnow.ConcentrationAt(x,z)       // CELL-QUANTIZED
// MarineSnowField.cs:60 ConcentrationAt(x,z) => snow[Idx(x,z)]  (:30 Idx via GridMath.CellOf)
// preyMass: raw float[plankton.Cells] in OceanColony (decl :292, alloc :409)
// PlanktonField.cs:257-270 DensityBilinearAt ALREADY EXISTS (torus-wrap, cell-centre `/cell-0.5`) — the template
```

**Mechanism (verified):** only the plankton branch is smooth. Prey (mode 1) and snow (mode 2) read a single nearest cell → the 4-point forage probe reads the same flat value at all sample points when the probe radius < one cell → hunters/detritivores steer nowhere. The source comment (`:1880-1882`) already flags this.

**Fix (verified):** author `MarineSnowField.ConcentrationBilinearAt(x,z)` mirroring `DensityBilinearAt` (no band dim) and a flat-array bilinear helper over `preyMass` **using the SAME `GridMath.CellOf(worldSize,cell,n)` params** so it stays index-aligned. Blend inside `PreyAt`/`SnowAt`: `Mathf.Lerp(cellRead, bilinearRead, senseBilinear)`. The graze/deplete path stays cell-quantized (conservation), exactly as `DensityAt` vs `DensityBilinearAt` already split it.

**Knob:** `senseBilinear = 0f` (0 → cell-quantized, byte-identical). **Do NOT re-add plankton bilinear — it exists.** Do author the prey + snow equivalents (grep for a snow bilinear = 0 hits).

- [ ] Steps: failing `SensingGradientTests` (hand-load a tiny grid; cell-centre sample == cell value; midpoint == mean of 4 corners; torus-wrap at the seam) → implement → golden re-baseline (navigation changes) → live (hunter capture / detritivore Dfood improve) → commit.

### Task 15: Egestion = `(1−AE)` of ingested biomass (not a lossy energy add) + `[CONS]`

**Files:** `OceanColony.cs` photo fecal pump (`:1373`), chemo fecal pump (`:1415`); `LifeEconomyConfig.cs` (mirror `egestCouple`). Test: `FeedingConservationTests` extend.

**Verified current code:**
```csharp
// OceanColony.cs:1373  photo pump — egest 0.12 of ASSIMILATED ENERGY, scaled by photic share
if (marineSnow != null && fecalToSnow > 0f)
    marineSnow.Produce(c.pos.x, c.pos.z, photoIntake * fecalToSnow * (c.eff[F_Photo] / Mathf.Max(1e-4f, micro)));
// OceanColony.cs:1415  chemo pump
if (marineSnow != null && fecalToSnow > 0f) marineSnow.Produce(c.pos.x, c.pos.z, chemoIntake * fecalToSnow);
// OceanColony.cs:46 fecalToSnow=0.12 (never debited from the grazer)
// MarineSnowField.cs:59 Produce additive Min(cap, snow+amount) ; :51 native supply = fromPlankton*planktonLoss (BIOMASS)
```

**Mechanism (verified, two defects):** (a) **wrong quantity** — egestion should be `(1−assimGraze)=0.65` of the biomass *ingested*, but the code exports `0.12` of the *assimilated energy*; (b) **UNIT BUG** — the snow field is biomass-denominated, but the pump injects an energy quantity (caloric `grazeRate=15` already folded in).

**Fix (verified insertion):** photo path (`:1373`) — blend to `(1−assimGraze)·ingest` (biomass), preserving the photic-share factor:
```csharp
marineSnow.Produce(c.pos.x, c.pos.z,
    Mathf.Lerp(photoIntake * fecalToSnow, (1f - assimGraze) * ingest, egestCouple)
    * (c.eff[F_Photo] / Mathf.Max(1e-4f, micro)));
```
Chemo path (`:1415`) has **NO ingested-biomass variable in scope** — a faithful `(1−AE)` chemo egest **depends on Task 3** first materializing the removed-biomass term (`ventGrazeImpact·B·share·palat`); until then keep chemo egest on the energy-fraction form gated under `egestCouple`.

**Knob:** `egestCouple = 0f` (identity), added to `LifeEconomyConfig.Apply` alongside `fecalToSnow`. `SinkCorpse` (`:1822`) is a separate mass-denominated death pump — not part of this fix.

- [ ] Steps: failing conservation test → implement photo `(1−AE)·ingest` + `[CONS]` audit → golden green/re-baseline → live (`[CONS]` zero net mint; Lindeman band as an OUTPUT) → commit.

### Task 16: Vision lux-threshold — FIRST centralize the 5 duplicated light terms

**Files:** `OceanColony.cs` — extract `LightAt`, then blend. Test: `SensingGradientTests`.

**Verified current code (the SAME linear ramp inlined at FIVE sites):**
```csharp
// OceanColony.cs:1890-1893 Perception (canonical)
float light = Mathf.Clamp01(1f - (seaY - c.pos.y) / lightDepth);
float vision = c.eff[F_Sense] * light;
float smell  = c.eff[F_Smell] * 1.0f;                 // explicit un-penalized factor
return Mathf.Max(vision, smell);
// duplicates: SeesBy :1898 ; DetectGate :629 ; predPressure :1302 ; cAcuity :1332
// OceanColony.cs:78 lightDepth=80
```

**Mechanism (verified):** `light` is a strictly LINEAR ramp (1.0 surface → 0.0 at 80 m), no exponential attenuation and no lux threshold; hand-inlined at 5 sites with **no shared helper**. A fix that touches only `Perception` leaves `DetectGate/predPressure/cAcuity/SeesBy` on the old curve.

**Fix (verified, two steps):**
1. Behavior-neutral refactor: extract `float LightAt(float y) => Mathf.Clamp01(1f - (seaY - y)/lightDepth);` and replace all 5 inline copies (prove byte-identity across all 5).
2. Behind `visionLux`, blend inside `LightAt`: `Mathf.Lerp(linear, Mathf.Exp(-depth/lightDepth), visionLux)` (or a photopic lux threshold). All vision-gated terms route through `LightAt`, so one knob governs the channel coherently.

**Knob:** `visionLux = 0f` (linear, identity). Single insertion = the new `LightAt`. Note: lowering deep vision further tilts `Perception` toward `smell` (intended per the inline comment).

- [ ] Steps: extract-helper refactor (golden green, byte-identical across 5 sites) → blend behind `visionLux` → golden green (gain 0) → live → commit. **Owner call:** confirm cutoff-vs-exp reading (low priority).

### Task 17: Detection-radius per-modality scaling (already scales — needs per-modality differentiation)

**Files:** `OceanColony.cs` `SenseRadiusOf` (`:634`). Test: `SensingGradientTests`.

**Verified current code (CORRECTION — NOT a flat cap):**
```csharp
// OceanColony.cs:634  already scales linearly with aggregate Perception
float SenseRadiusOf(Ent c) => senseRadius * (senseRangeFloor + (1f - senseRangeFloor) * Mathf.Clamp01(Perception(c)));
// OceanColony.cs:60-61 senseRadius=35, senseRangeFloor=0.25  → range 8.75..35 m
// OceanColony.cs:654 _predHash = new SpatialHash(Mathf.Max(1f, senseRadius), ...)   // cell sized to senseRadius (cap invariant)
// callers: AcquireNearestPrey :637, PredationSense :662, PredationHeading :682
// Perception :1888-1893 = Max(vision, smell)  — ONE aggregate scalar
```

**Mechanism (verified):** the radius already ranges `0.25·35 = 8.75 m` (blind) → `35 m` (keen). The real gap is it uses **one aggregate `Perception = max(vision, smell)`** — every modality gets the same reach, and F_Lateral/F_Electro contribute **zero** to radius (they only act in `DetectGate`/evade at short range).

**Fix (verified):** replace the single `Perception` scalar in `SenseRadiusOf` with a per-modality reach, e.g. `max_over_m(eff[m]·modalityGate_m·modalityRangeMul_m)` (smell longer, sight light-gated, lateral/electro short). Default multipliers so it reduces **exactly** to `max(vision, smell)` (smellMul=sightMul=1, lateral/electro excluded), then blend the differentiated version in.

**Knob:** `senseRadiusPerModality = 0f` (identity). **Two invariants:** (i) the query radius is capped at `senseRadius` so it never exceeds the SpatialHash cell (`cellSize=senseRadius`, `:654`) — any per-modality multiplier > 1 must be paired with resizing the hash cell; (ii) detection is a TWO-part test (within `SenseRadiusOf` AND `DetectGate>0`, `:630`) — consider both together.

- [ ] Steps: failing test (per-modality reach; identity at gain 0) → implement → golden green (gain 0) → live (encounter rates track modality) → commit. **Fix 18 (smell rheotaxis) is BLOCKED** on a flow-field query at organism resolution — deferred (open question 6).

> **Gate 4:** hunters/detritivores navigate real gradients; `[CONS]` zero net mint globally with transfer efficiency ∈ Lindeman band; detection ranges size/modality-scaled. Golden re-baselined per activation.

---

## Phase 5 — Tier 6: Latent heuristics + knob-sets (optional / low priority)

### Task 18: Latent morphology heuristics

**Files:** `BodyGraph.cs`, `OceanColony.cs`, `SwimEval.cs`. Test: `SwimEvalTests`.

**18a — Fineness→drag U-curve.** Verified current code:
```csharp
// BodyGraph.cs:257 drag = girth*girth*(1f + dragFromAsym*asymmetry);   // girth ONLY — fineness plays NO part in drag
// BodyGraph.cs:259 streamline = Mathf.Lerp(0.7f, 1.3f, Mathf.InverseLerp(1.5f, 8f, fineness));  // MONOTONE
// BodyGraph.cs:260 swimProxy = streamline * hydro;   :243 fineness clamped [1,12]
// OceanColony.cs:947 StreamlineOf(m) = Mathf.Lerp(0.7f,1.3f, InverseLerp(1.5f,8f, m.fineness));  // DUPLICATE (feeds agility)
```
Mechanism: **there is no drag U-curve** — fineness enters only a monotone-increasing streamline multiplier, saturating flat at 1.3 (fineness≥8) / 0.7 (≤1.5); the Lerp is DUPLICATED at `OceanColony.cs:947`. Fix: replace with a U-shaped factor peaked at `finenessOpt≈4.5`, behind `fineUcurveGain` (0 = today's Lerp). **BodyGraph is a Unity-light static with no OceanColony access** — the knob must be a const in BodyGraph or a shared static, and BOTH copies must change.

**18b — Invert agility-vs-fineness sign.** Verified:
```csharp
// OceanColony.cs:583 e.agility = (1f + agilK*m.compactness) * StreamlineOf(m) / (1f + massAgilK*m.mass);
```
Mechanism: agility RISES with fineness via `StreamlineOf` — wrong sign for turning inertia. Fix: `Lerp(StreamlineOf(m), agilityFromFineness(m.fineness), agilFineSignGain)` where `agilityFromFineness` DECREASES with fineness, wrapping only the `StreamlineOf(m)` factor. **The SAME `StreamlineOf` is reused for swimProxy speed (18a) where positive fineness→speed IS wanted — speed and agility must use DIFFERENT fineness responses; split them.** Knob `agilFineSignGain = 0f`.

**18c — Retire `swimProxy` for the physical cruise.** Verified:
```csharp
// OceanColony.cs:589 formSpeed = Mathf.Lerp(1f, swimBias + swimGain*e.swimProxy, swimGain01);  // ==1 at swimGain=0
// UNGATED uses: BodyVecM speciation OceanColony.cs:960 (m.swimProxy/2f) ; Narrative.cs:56 gait axis ; analytics
```
Mechanism: `swimGain` (default 0) gates swimProxy out of SPEED only; swimProxy remains **UNGATED** in speciation, narrative, analytics. Fix: route `formSpeed` off the physical `SwimEval` cruise under `swimGain`. **Deleting swimProxy outright changes species clusters + narrative bins byte-for-byte** — keep it as a pure descriptor or gate those uses separately (separate scope).

**18d — Ellipsoid inertial mass + geometry `BodyRadius`.** Verified:
```csharp
// SwimEval.cs:164 volEllipsoid = (PI/6)*scx*scy*scz;   :165 massBox = Max(0.1, scx*scy*scz*p.density);  // BOX inertia
// SwimEval.cs:179-180 added mass uses volEllipsoid ; :729 M_eff uses _mBody*KgPerSimMass
// OceanColony.cs:705 BodyRadius(e) => 0.5f * Mathf.Pow(Max(1e-3f, e.mBodyEval), 1f/3f);   // unit-density cube
// OceanColony.cs:723 sr = BodyRadius(c)+BodyRadius(tgt)+strikeReach   → mis-sizing biases predation reach
```
Mechanism: the same segment is a BOX for inertia (`:165`) but an ELLIPSOID for hydrodynamics (`:164`) — a π/6≈0.5236 mismatch. **THREE distinct masses — do not conflate:** (a) `SwimEval.Segment.mass` = box·gene-density (feeds M_eff/BodyMass/COT/BodyRadius); (b) `Morpho.mass` = box·fixed-density-4 floored 0.2 (`BodyGraph.cs:295/264`, feeds agility/BodyVec); (c) live `rb.mass`. Fix (a): `massBox * Mathf.Lerp(1f, PI/6f, ellipMassGain)` at `:165` (SwimEval-internal const, standalone file). Fix BodyRadius: `Lerp(0.5·mBodyEval^(1/3), geomRadius, bodyRadiusGeomGain)` at `:705`. **`Ent` caches `girth` (`:577`) but NOT `length`** — cache `m.length` in `ResetEnt` or reconstruct `length = fineness·girth`. Knobs `ellipMassGain = 0f`, `bodyRadiusGeomGain = 0f`.

- [ ] Each: failing `SwimEvalTests` case → implement behind its gain → golden neutral (gated) → commit.

### Task 19: Knob-sets + reserves + reproduction (magnitudes / mass-scaling, after all law-fixes)

**CONFIG LOCATION (verified correction):** `LifeEconomyConfig.Apply` force-applies **ONLY** `grazeRate=15`, `grazeMaxIngest=0.25`, `grazeHalfSat=0.1`, `grazeDeplete=0.3`, `assimGraze=0.35` (+ snow economy). The other named knobs are **plain serialized OceanColony fields** whose live value is whatever `SampleScene.unity` holds:
```
ventGrazeRate=60 (:79)  mouthCapMax=3 (:54)  pressPenalty=1.5 (:82)  carnUpkeep=0.6 code/0.4 scene (:69)
LocoCostGain=0f code/0.05 scene (:122)  swimCostK=0f code/0.3 scene (:111)  senesceRate=0 (:100)
```
**"Set X in LifeEconomyConfig" is WRONG for those 7** — edit the OceanColony field default and/or the scene.

**pressPenalty trim.** Verified:
```csharp
// OceanColony.cs:1482 pressTax = 1f + pressPenalty * Mathf.Max(0f, pressure - Mathf.Clamp01(c.eff[F_Press]));
// OceanColony.cs:82 pressPenalty=1.5 ; SampleScene.unity:958 pressPenalty: 1.5
```
`pressPenalty` is already a live serialized knob — a "trim" is lowering it (1.5→~0.8). For a byte-identical default alongside the trim, add `pressTaxGain=1f`: `1f + pressPenalty*pressTaxGain*Max(0,...)`.

**Mass-scaled reserves (IN scope, fixed adult mass).** Verified flat scalars:
```csharp
// OceanColony.cs:23 startEnergy=6, reproEnergy=13 ; :25 energyCap=16
// energyCap ceiling: :1569 (after burn) and :734 (after a kill, uses pred.energy) ; reproEnergy gate :1642 ; startEnergy seed :494/496/499
// energyCap is a CEILING not a death gate — death gate is c.energy<=0 at :1571
```
Fix: `float ms = Mathf.Lerp(1f, c.mass/reserveRefMass, reserveMassGain);` then compare against `reproEnergy*ms` (`:1642`), `energyCap*ms` (`:1569`; `:734` using `pred.mass`), and seed founders scaled. Knobs `reserveMassGain=0f`, `reserveRefMass`.

**Reproduction fission (parameterized split + overhead).** Verified:
```csharp
// OceanColony.cs:1922 c.energy *= 0.5f;   // symmetric binary fission
// child seeded: :1983 (local, c.energy) ; scatterE :1968 / arriveE :1975 subtract disperseCostPerM
```
Fix: `float keep = c.energy*fissionSplit; float give = c.energy*(1f-fissionSplit)*(1f-fissionCost); c.energy = keep;` and feed the SAME post-split `give` into **all three Add call sites** (`:1969`, `:1978/1979`, `:1983`), not just `:1983`. Knobs `fissionSplit=0.5f`, `fissionCost=0f` (identity).

**Other knobs (owner call, one at a time, live-verify + golden re-baseline each):** `assimGraze 0.35→0.5–0.6` (in LifeEconomyConfig, conditional on caloric-density calibration); `senesceRate` (blocked on the sim-second→real-time anchor, open question 1); `mouthCapMax` un-clamp (feeding re-audit). NEVER close a balance gap via the frozen anchors.

- [ ] Each: implement behind its knob (identity default) → golden green → live-verify → owner-signed activation + golden re-baseline → commit.

> **Gate 5:** latent heuristics correct (if enabled); reserves/reproduction mass-scaled with identity defaults; knobs within literature bands; golden re-baselined.

---

## Deferred (explicit — NOT in this plan)

- **Ontogenetic growth box** (mass as live state) + **born-small reproduction** — its own scoped sub-project (`GoldenMasterDeterminismTests` + `EbtBodyDeterminismTests` both re-baselined; mass becomes a written `Ent` field → `ResetEnt` + draw-order review).
- **Smell rheotaxis** — blocked on a flow-field query at organism resolution (open question 6).
- **Two-regime muscle model** (aerobic ceiling + burst, low confidence) — owner call (open question 8).

## Open questions carried from the spec

1. **sim-second → real-time anchor** — blocks `senesceRate`/growth-K/dispersal magnitudes (Task 19). Pin before those.
2. **Coupling order** Task 4/5 (predation conserve) + Task 12 (carnivory linear) — together or staged? (default: together.)
3. **Growth-box scope** — deferred (decided).
4. **LocoCostGain acceptance band** — loco/basal ~2–5× SMR (Task 8) — owner signs off the measured band.
5. **Predation-kill egestion** — Task 4 flags it as unverified; corpse pump (`SinkCorpse :1822`) already exists. Trace before adding.
6. **Smell rheotaxis flow field** — available at organism resolution? (Task 17 deferral.)
7. **`bodyEnergy` mass choice** — `mBodyEval` (grounded) vs `e.mass` (Morpho) for Task 9.
8. **Two-regime muscle** — wanted? (deferred.)


---

## Appendix: grounding corrections (draft claimed -> code actually is)

*The first draft asserted code it had not read. This grounding pass (verified reads + spot-check, 2026-07-04) corrected the following. Kept as a guard against reverting to the wrong assumptions.*

1. FROZEN ANCHOR MISLABEL: Draft claimed 'metabolicRate = 0.30 W/kg (cod SMR)' as a frozen anchor. Actual: BasalWPerKg = 0.30 W/kg is the frozen derived anchor (SimUnits.cs:34); metabolicRate = 0.25 is a SERIALIZED OceanColony field (OceanColony.cs:25), NOT a const — overriding it silently moves N. N=300 = 250/0.25*0.30 holds only at metabolicRate=0.25. Also KgPerSimMass=250 and RhoNeutral=4 are DUPLICATED in SwimEval.cs:68-69 (standalone file).
2. η_muscle DOES NOT EXIST: Draft listed 'η_muscle ≈ 0.20' among frozen anchors as if present. Actual: no EtaMuscle/muscleEta symbol exists anywhere (grep=0). It must be ADDED (default 1.0 = byte-identical; 0.20 is the activation target).
3. Task 1 SeizeScale placement: Draft's mechanism folded carnivory scaling toward being inside/around GripStep and named the knob predSeizeGain. Actual: GripStep is internal static + pure + already EditMode-tested by PredationPursuitTests — do NOT change its signature. Scale the gripRate ARGUMENT at the single call site OceanColony.cs:724; knob is seizeCarnBlend (field at :62). Also gripThreshold is 1.5 in the committed scene (SampleScene.unity:926), NOT the 2.5 code default — tests must use 1.5.
4. Task 3 wrong file target: Draft said 'Modify VentMat.cs (biomass model)'. Actual: VentMat has no per-vent energy accessor and its stored units must NOT change — the fix re-interprets B*caloric at the OceanColony graze site (energy :1411, deplete :1416). Ratio is 600× (ventGrazeRate 60 / ventGrazeImpact 0.1). The chemo path has NO assimilation term today — assimChemo must be ADDED. ventGrazeRate/ventGrazeImpact are OceanColony field defaults (60/0.1), NOT in LifeEconomyConfig.
5. Task 4 mean-field 'conservation hardening' is moot: Draft framed Task 4 as hardening the mean-field predation bite + adding egestion on both paths. Actual: the mean-field HUNT block (bite :1458, sole huntTake writer :1468) is GATED OFF under smallWorld+EncounterGain>0 (:1454); predConserve=1 but its PASS-1b drain (:1300) removes nothing because huntTake stays 0. ResolveCaptures (:731) is the SOLE active transfer. Task 4 reduced to assertion + [CONS] instrument. Predation-KILL egestion is NOT in the verified findings (flagged NEEDS-A-CLOSER-READ; SinkCorpse :1822 already sinks corpses).
6. Task 6 dELoco site count: Draft named two sites (embodied 1508, legacy 1525). Actual: THREE — embodied :1508 AND legacy species-cache :1525 are both live-charged; :1555 is observational log-only. Eta divisor touches 1508+1525 (and 1555 for a consistent [LOCO] readout). Also 'byte-identical is LocoCostGain=0' is WRONG — the live scene runs LocoCostGain=0.05 so the embodied branch is ACTIVE today; EtaMuscle=1.0 is the byte-identical default.
7. Task 7 dragTax is ALREADY inert, not a cost being 'replaced': Draft said retiring dragTax is byte-neutral only when swimCostK=0 and requires a golden re-baseline. Actual: LocoCostGain=0.05>0 (SampleScene.unity:983) forces the if-branch (:1489); the only dragTax multiply (else-branch :1542) never runs, so retirement is byte-identical NOW regardless of swimCostK=0.3. It is dead-code removal — delete the else-branch factor itself, not merely zero swimCostK.
8. Task 8 fin-lift plumbing overstated: Draft implied new plumbing. Actual: CirculatoryLiftThrust is already public static (SwimEval.cs:365) and fin fields (_finActive/_finS/_finAR/_finAL) are already populated on the live path via CreateLive (:531-539) — the ONLY new symbol is the FinLiftGain knob. _finActive alone cannot be the default-off gate (already true for every Surface-tail body). Fin torque needs no dedicated term — fold tFin into fThrustW (:933) and tauYaw (:940) picks it up. Changes BOTH cruise speed AND loco cost (WorkDone→LiveWork).
9. Task 11 F_Met mechanism: Draft said 'metBase unbounded, clamp eff[F_Met]∈[0,1]'. Actual: metBase=1/(1+0.5*eff[F_Met]) is ALREADY bounded to (0,1]; the real gaps are (a) no FLOOR (metBaseFloor) and (b) no aerobic-scope CEILING on total burn (no clamp between compute and c.energy-=burn at :1568). CRITICAL: the live burn path is the LocoCostGain=0.05 Lerp branch (:1537) fed by burnBase (:1496), NOT the else branch (:1542) — floor and ceiling must touch BOTH branches.
10. Task 12 carnCost coefficient + label: Draft wrote 'carnCost = 1 + 0.6·carnivory²'. Actual: the 0.6 is only the CODE default (line 69); SampleScene.unity:934 serializes carnUpkeep=0.4 (not overridden by LifeEconomyConfig), so LIVE is 1+0.4·carn². The inline comment mislabels the quadratic as 'sub-linear'. Knob carnCostLinearBlend; touches both burn branches.
11. Task 13 Kleiber must edit both sites: Draft cited :1496/:1542. Confirmed metabolicRate*mass^1.0 at both. Correction: must edit BOTH — the live path is the gain>0 branch (burnBase :1496); editing only :1542 leaves the live path unchanged. basalLive/basalPerSec (:1510/1527/1557/2337) are OBSERVATIONAL — leave them linear.
12. Task 14 line numbers + existing bilinear: Draft cited PreyAt at :1881 and implied adding plankton bilinear. Actual: PreyAt is at :1884, SnowAt at :1805. PlanktonField.DensityBilinearAt ALREADY EXISTS (:257-270) and Sense3 already uses it for plankton — do NOT re-add it. Author the PREY and SNOW equivalents (MarineSnowField has no bilinear read; preyMass is a raw float[] in OceanColony :292/:409 needing a helper using the same GridMath.CellOf params).
13. Task 15 egestion quantity + unit bug: Draft said fecalToSnow=0.12 is a lossy add (correct) but did not surface that it is 0.12 of ASSIMILATED ENERGY vs the faithful (1-assimGraze)=0.65 of INGESTED BIOMASS, and that Produce is fed an energy quantity while the snow field is biomass-denominated (unit bug). Correct fix uses biomass `ingest`, preserves the photic-share factor c.eff[F_Photo]/micro, and the CHEMO pump (:1415) has no in-scope ingested-biomass variable so it DEPENDS on Task 3 first.
14. Task 16 vision is inlined at 5 sites, not centralized: Draft cited Perception at :1887 and treated it as one site. Actual: the linear light term is hand-inlined at FIVE sites (Perception :1890, SeesBy :1898, DetectGate :629, predPressure :1302, cAcuity :1332). A fix touching only Perception leaves the other four on the old curve — must FIRST extract a LightAt(y) helper (behavior-neutral) then blend behind visionLux inside it.
15. Task 17 SenseRadiusOf is NOT a flat cap: Draft asserted 'reactive distance is a flat 35 m cap'. Actual (OceanColony.cs:634): it already scales linearly with Perception between senseRangeFloor*senseRadius (8.75 m) and senseRadius (35 m). The real gap is it uses ONE aggregate Perception=max(vision,smell) so every modality shares the reach and lateral/electro are excluded from radius. Fix = per-modality differentiation. Invariants: query radius capped at senseRadius = the SpatialHash cell (:654) so any multiplier>1 must resize the hash; detection is a TWO-part test (radius AND DetectGate>0).
16. Task 18a fineness does NOT feed drag: Draft said 'replace the monotonic Lerp(0.7,1.3)' as if fineness fed a drag term. Actual: drag is girth² only (BodyGraph.cs:257); fineness feeds ONLY a monotone streamline multiplier (:259), DUPLICATED at OceanColony.cs:947 (StreamlineOf, which feeds agility). BodyGraph is a Unity-light static with no OceanColony access, so the knob must be a const in BodyGraph or a shared helper, and BOTH copies must change.
17. Task 18b/c coupling + partial gating: (18b) the SAME StreamlineOf drives both swim-speed (wants +fineness) and agility (wants -fineness) — they must be SPLIT, not one re-signed shared function. (18c) swimProxy is only HALF retired: swimGain (default 0) gates it out of SPEED (formSpeed :589) but it remains UNGATED in BodyVecM speciation (:960), Narrative (:56), and analytics — deleting it changes species clusters/narrative bins; keep it as a descriptor or gate those uses separately.
18. Task 18d three distinct masses: Draft treated 'ellipsoid inertial mass' as one mass. Actual THREE: (a) SwimEval.Segment.mass = box·gene-density (:165, feeds M_eff/BodyMass/COT/BodyRadius); (b) Morpho.mass = box·fixed-density-4 floored 0.2 (BodyGraph.cs:295/264, feeds agility/BodyVec); (c) live rb.mass. ellipMassGain touches only (a). BodyRadius=0.5·mBodyEval^(1/3) (:705) is a unit-density cube; Ent caches girth (:577) but NOT length — cache m.length or reconstruct length=fineness·girth.
19. Task 19 config location: Draft's premise that all 12 named knobs live in LifeEconomyConfig is only partly true. Actual: only 5 are force-applied (grazeRate/grazeMaxIngest/grazeHalfSat/grazeDeplete/assimGraze + snow). ventGrazeRate/mouthCapMax/pressPenalty/carnUpkeep/LocoCostGain/swimCostK/senesceRate are serialized OceanColony fields whose live value is whatever SampleScene holds — 'set X in LifeEconomyConfig' for those 7 is wrong.
20. Task 19 reproduction three Add sites: Draft's reproduction-overhead fix (κ_R) targeted only the halving. Actual: child energy is seeded at THREE Add call sites (local :1983, scatterE :1968→:1969, arriveE :1975→:1978/1979), each with a disperseCostPerM subtraction — a parameterized/asymmetric split must feed the same post-split 'give' into all three, not just :1983.
21. Test files do not exist: Draft referenced FeedingConservationTests, VentMatTests, LocoEnergyTests, SensingGradientTests (and MetabolismTests) as if extendable. Actual: all DO NOT EXIST and must be CREATED (verified by Glob of the Tests dir). There is exactly ONE test asmdef (ProceduralWorld.Life.Tests) with InternalsVisibleTo already wired (AssemblyInfo.cs:5) — new pure [Test] classes need no asmdef edit. SeizeScale, muscleEta, GrazeStep/LocoDebit extraction helpers, and prey/snow bilinear reads are all ABSENT and must be authored; the inline Holling/vent/loco arithmetic needs byte-identical extraction before a clean unit test.

