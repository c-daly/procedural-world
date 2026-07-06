# Plant Organism Model -- Implementation Plan

> **STATUS UPDATE (2026-07-04) — read before the phase list; it overrides the "P0 only" mental model.** Ordering across all phases + the field seam + the animal crossing: `plans/2026-07-04-sea-to-land-via-plant-organism-model.md` (master sequence).
>
> **Decision (owner, 2026-07-04): this plan is the canonical representation for ALL multicellular plants, including the sea→land plant foundation.** The plankton **strain-grid** plant work — `P_Structure` cost→benefit on the shelf, `P_Emerge` on strains, `BenthicScatter` — in `specs/2026-06-25-sea-to-land-transition-design-and-plan.md` Part A and `plans/2026-06-22-coastal-transition-phase1-benthic-niche.md` Tasks 2–3 is **SUPERSEDED**. The `PlanktonField` strain grid is demoted to *microscopic plankton only*; macroscopic plants (kelp → land vegetation) are organisms here. Plant emergence onto land is **this plan's P8**, not `P_Emerge` on strains. Rationale: *form is function / actual plants are organisms* — one representation for all multicellular life, no fork.
>
> **Measured build-state (grep'd against current code 2026-07-04 — trust this, not the phase labels):**
>
> | Phase | Status |
> |---|---|
> | P0 species mean-field (`PlantSpeciesState` + seeded registry + boot assert) | ✅ landed, inert |
> | P0b `EnsureMouth(needsMouth)` phototroph mouth-skip seam | ✅ landed |
> | P1 sessility + tropism genes (heritable; `SessileGate` live; `sessileFromGene`/`TropismAngle` seams) | ✅ **scaffold landed via the SP2 substrate work** — genes drift heritably, all gated off; remaining = **ramp + verify only (config, no code)** |
> | P2 mean-evolution (`PlantTick`/`EvalTrial`/`VarStep`) + variance + **presence genesis** | ❌ absent |
> | P3 grazer adapter · P4 speciation · P5 niche rows · P7 render · P8 sea→land | ❌ absent |
>
> **START AT P2.** P0/P0b/P1 are done (P1 needs only the config ramp). **P2 is the load-bearing engine:** nothing populates `present[]` until P2's recruit step, so P3/P4/P7/P8 stay inert regardless of their own gains until P2 exists (this plan's own I3). The P8 field seam (`ExposureAt`/`IsShelf`/`SeabedY`/`WaterDepthAt` + band-0 food) is still unbuilt — see the HARD PREREQUISITE section; build it as the reduced sea→land seam before P8.
>
> **Anchor re-grounding (P2–P8, 2026-07-04) — read before executing any phase:** `plans/2026-07-04-plant-plan-P2-P8-regrounding.md`. The plan's `file:line` anchors are ~2 weeks stale; that companion gives current locations per phase. **P2 is turnkey after re-anchoring.** ✅ **P4 REDESIGNED (2026-07-04)** — its `clusterArch` registration was dead (extracted into `Taxonomy`); the biology stands and daughters now register through a separate **`Plantae` Taxonomy** instance (same mechanism, separate kingdom) — see the **REDESIGN block at the top of the P4 section**. P3 (concentration-model depletion) and P6 (`[TROPHY]` now in `ColonyAnalytics`) still need adaptation, not copy.

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox syntax for tracking.

**Goal:** Make plants open-ended evolving organisms on the same shared body-plan the animals use -- kelp, fern, tree, succulent, vine, carnivore -- as a cheap per-species mean-field that radiates, speciates, and embodies as evolved geometry, then crosses sea-to-land, all landed as a byte-neutral phased ramp.

**Architecture:** Plants are tracked as a small `PlantSpeciesState` registry (tens of records), each a mean `BodyGenome` + mean `eff[]` + a per-axis variance vector + a frozen `BodyVecM` formVec + ONE sparse `present[cell]` array, scored once per species at speciation and embodied only in the visible field via the SAME `BodyGenome`/`Measure`/`Develop` body-plan the animals already use (sessility/tropism are two tail-appended genes, not a parallel grammar). Realized per-cell state is `mean + hash(cell,id)·√var`, regenerated on demand and never stored, so the data tier stays the cheap whole-world representation and the embodiment tier is bounded by visible instances. Every phase lands byte-neutral first (all new dials default to identity) and then exposes exactly ONE ramped dial at a time, with plankton kept as the authoritative food-web base so the boom-bust-sensitive economy can never desync.

**Tech Stack:** Unity C#, URP **Forward-only** (ProceduralWorld custom shaders render only under the Forward pipeline asset). Built on the live systems already in the project: `BodyGraph.cs` (`BodyGenome`/`Measure`/`Mutate`/`Develop`/`CreatureBuilder`), `OceanColony.cs` (the economy, speciation `clusterArch`/`clusterName`, grazing chokepoint, `T_niche`, the 8 s census/`Log()` timer), `PlanktonField.cs` (the `eff[P_Count]` field + `EvalGrowth`/`GrowthAt` regrowth seam + `ExposureAt` from the sea-to-land work), and `Narrative.cs` (naming). No new ECS, no new render path.

---

## Global Constraints

- **Render Forward-only.** All plant geometry must draw under the existing Forward pipeline asset; do not introduce anything that assumes Forward+ or a deferred path. Use `Graphics.RenderMeshInstanced` with `enableInstancing=true` instanced materials.
- **Byte-neutral first, then ONE ramped dial at a time.** Every phase must land with all new dials/genes/constants at an identity default so the sim is byte-identical to the prior phase. Only after the inert state is committed and verified do you ramp a SINGLE dial, verify live, and revert it before the next downstream change. Never ramp two dials in the same verification step.
- **The economy is boom-bust-sensitive and has NO unit tests.** Verify every change LIVE in the editor via the in-sim logs (`[LIFE]`, `[PLANT]`, `[TROPHY]`, `[SPECIES]`, `[BINS]`, `[CHURN]`, `[METRICS]`, and the new `[PLANTSCAFFOLD]`/`[PSPLIT]`/`[PSPECIES]` lines) plus `get_worst_cpu_frames` / `get_worst_gc_frames`. **Never** trust the fps HUD (it is an editor domain-reload NRE trap per the perf-gotchas memo).
- **`[LIFE]` byte-diff must EXCLUDE the trailing `fps` token (C3).** The live `[LIFE]` line (`OceanColony.cs:2564`) ends with `| fps {1f / Mathf.Max(Time.smoothDeltaTime, 1e-4f):F0}`, a value that varies every frame, so an exact byte-diff of the whole `[LIFE]` line can NEVER match window-to-window even with zero code changes. **Every "`[LIFE]` byte-identical" check in this plan means byte-identical AFTER stripping everything from ` | fps ` onward** (diff only the fields up to and including `... snow {..}`). Operationally: capture each `[LIFE]` line, cut the trailing ` | fps ...` token, then diff. Do NOT use the on-screen fps number as a signal (perf-gotchas memo) — use `get_worst_cpu_frames`/`get_worst_gc_frames` for perf.
- **Make all `.cs` edits while the game is STOPPED, then recompile** (`check_compile_errors`) before pressing Play. Editor domain reload nulls non-serialized fields; editing while running invites NRE spam.
- **Single source of truth** between the data-tier species record (`PlantSpeciesState.meanGenome`) and the embodied mesh: both tiers develop from the SAME `BodyGenome` through the SAME `Measure`/`Develop` pair, so "named stalk, drawn as blade" is structurally impossible.
- **Reuse the existing infra.** One shared `BodyGraph` for all multicellular life; reuse the live speciation (`clusterArch`/`clusterName` + dead-slot reuse), the grazing chokepoint (`DensityAt`/`Deplete`/`ToughAt`/`ToxicAt`), the `T_niche`/formFit repro bias, the 8 s census/`Log()` timer, and `Narrative` naming. Add NO parallel plant grammar and NO new part types -- root/leaf/trunk are arrangements of the existing `Segment`/`Surface` primitives.
- **No git attribution trailers** on any commit (no `Co-Authored-By`, no "Generated with" footer).

---

## HARD PREREQUISITE — the sea-to-land seam P8 consumes does NOT exist yet (C2)

P8's design assumed the sea-to-land work was already coded ("KEEP the sea-to-land doc's shelf, exposure, band-0 food"). It is **not**: `PlanktonField.ExposureAt(int)`, `ExposureAt(float,float)`, `IsShelf(int)`, `SeabedY(int)`, `WaterDepthAt(int)`, and "band-0 land food" appear in `docs/superpowers/specs/2026-06-25-sea-to-land-transition-design-and-plan.md` ONLY — a `git grep` over every tracked `.cs` confirms none of these symbols exist in code. There is nothing to "keep". **P8 is unexecutable until this seam is built.**

**P0-P7 do NOT depend on this** and may be executed first exactly as written. **P8 has a blocking prerequisite phase, "P7.5 — Sea-to-land field seam", below**, which must land (and verify byte-neutral) before any P8 step runs. If the operator prefers, P7.5 may instead be executed as the separate sea-to-land plan; either way P8's "Consumes" list is satisfied only after `ExposureAt`/`IsShelf`/`SeabedY`/`WaterDepthAt` + band-0 food actually compile and read byte-stable at default. Do NOT begin P8 against the design doc's symbols alone.

---

## Shared data contract (reconciled across phases -- read before P0)

To keep every phase's *Consumes* matching an earlier phase's *Produces*, the `PlantSpeciesState` record introduced in P0 uses these canonical field names/types for the whole plan. Where a drafted phase below used a divergent name, treat the canonical name as authoritative:

- `BodyGenome meanGenome` -- the species' mean body (scored, not per-individual sim'd).
- `float[] meanEff` -- mean alleles, length `PlanktonField.P_Count`, `P_*`-indexed (`P_Light=0 … P_Hetero=7`; **`P_Emerge=8` is added in P8**, growing `P_Count` 8→9, so `meanEff.Length` tracks `P_Count` automatically).
- `float[] var` -- per-axis within-species variance, **length == `meanEff.Length` (== `P_Count`)**, so the variance ODE, the bimodal scan, and the emerge axis all index the same axis space as `meanEff`. (P8's `emergeMean` is simply `meanEff[P_Emerge]`; do NOT add a separate scalar -- expose it as a property if a name is wanted.)
- `float[] formVec` -- the frozen `BodyVecM(Measure(), parts)` result, length 7.
- **`int[] present`** -- the canonical sparse presence array, **indexed by cell**, value = standing presence/biomass weight at that cell (`0` = absent, `> 0` = present). This single type supersedes the `Dictionary<int,byte>`, `bool[]`, and packed-cell-list variants that appear in individual drafted sections; reconcile all of them to `int[] present` indexed by cell. (P4's scan, which originally read `present[pi]` as a packed cell index, instead iterates `ci` over `present.Length` and treats `present[ci] > 0` as "occupied", consistent with P2/P3/P7.)
  - **PRESENCE GENESIS (I3 — read before P2/P3/P4/P7).** Nothing in P0 populates `present[]` (it ships empty/all-zero) and P4's `Clone()` copies the parent's `present` verbatim — so without an explicit genesis step EVERY downstream consumer (P3's graze ramp, P4's bimodal scan whose `nObs < 4` would always be true, P7's render) is permanently inert even when its gain is up, which would masquerade as "byte-neutral success". The genesis lives in **P2 (Step 5a, below): a gated `PlantRecruitStep(s)` that sizes `s.present` to `plankton.Cells` and seeds/maintains presence + `biomass` over the seed species' band on the 8 s `PlantTick` cadence, behind a `plantRecruitGain = 0f` dial (identity at 0 = empty presence, byte-neutral).** P3/P4/P7 each depend on `plantRecruitGain > 0` before their ramp can show anything; their ramp steps say so explicitly. The realized per-cell value remains `mean + hash(cell, clusterSlot)·√var` — recruitment only sets WHICH cells are occupied and the standing weight, never the realized allele cloud.
- `int band` -- the species' vertical band (used by P2/P4/P7/P8). The "+ band" in the design's P0 line is this field.
- `int clusterSlot = -1` -- the species' slot in `clusterArch`/`clusterName`; `-1` until P4 assigns it. **This is the canonical name for what the design calls `plan`** (the P0 draft's `plan` field is renamed `clusterSlot`). P3/P7's `id` is `clusterSlot` (the hash seed uses `clusterSlot`); there is no separate `id` field.
- `float biomass` -- species standing stock (P2 scoring). **This single field supersedes P3's `meanBiomass`/`biomassVar`**: realized per-cell biomass is `biomass + hash(cell, clusterSlot)·√var[biomassAxis]`, where the variance term reuses the per-axis `var[]` (index the growth/`P_Growth` axis), NOT a separate `biomassVar` scalar. **(I5 — calibration assumption, not a fact:** that `var[P_Growth]` is a good proxy for standing-biomass spread is a design judgment to validate live in P3 Step 7; if it proves poor, carry a dedicated biomass-variance term instead.)
- `string name = ""` -- the species' generated name.
- `float bornTime` -- sim time the species was founded (P4 hysteresis).
- `PlantSpeciesState Clone()` -- deep-copies `meanGenome` (via `BodyGenome.Clone()`), `meanEff`, `var`, `formVec`; used by P4's daughter fork.
- **Registry accessor name (C5).** `OceanColony` ALREADY declares `public class PlantSpecies` (`OceanColony.cs:2852`, the PLANKTON cell-band census record) and `List<PlantSpecies> PlantCensus()` — so a member named `PlantSpecies` collides with that type (CS0102). The P7 read-accessor for the NEW registry is therefore named **`PlantSpeciesStates`** (returns `IReadOnlyList<PlantSpeciesState>`), NOT `PlantSpecies`. Every reference in P7/P8 to `colony.PlantSpecies` / `OceanColony.PlantSpecies` means `colony.PlantSpeciesStates`.
- **Species verification log `[PSPECIES]` (C4).** The existing `[PLANT]` line (`OceanColony.cs:2630-2631`) is built from `PlantCensus()` over PLANKTON cell-band strains named by `Narrative.NamePlant` — it has ZERO connection to the new `plantSpecies` registry, so "watch `[PLANT]` for plant species" can never observe the registry. **P2 (Step 9, reworked below) adds a NEW log line `[PSPECIES]`** that iterates the `plantSpecies` registry and prints, per record, `name | band | biomass | clusterSlot | meanEff[0..] | pvar lo/hi`. Every phase that the drafts say verifies plant-SPECIES behavior via `[PLANT]` (P2/P3/P4/P5/P7/P8) reads `[PSPECIES]` instead; `[PLANT]` remains the plankton-strain readout it is today and is used only for the plankton/ocean byte-diff.

This contract is the single reconciliation point; the per-phase sections below are otherwise the drafted text.

---

## File Structure

**Created files**

- `Assets/ProceduralWorld/Scripts/Life/PlantSpeciesState.cs` (P0; modified P2, P8) -- the `PlantSpeciesState` mean-field record + `PlantSpeciesNames` boot-assert holder; P2 adds variance-log scratch; P8 exposes the emerge axis.
- `Assets/ProceduralWorld/Scripts/Life/PlantMeshBuilder.cs` (P7; modified P8) -- static mesh loft that walks the SAME `PartGene` tree as `CreatureBuilder.Develop`, baking one non-skinned `Mesh` per (species, LOD) into shared scratch lists; P8 biases blade→stalk→stem by the emerge axis.
- `Assets/ProceduralWorld/Scripts/Life/PlantScatter.cs` (P7; reused P8) -- data-only `MonoBehaviour` visualizer: reads the registry + sparse `present[cell]`, builds per-(species,LOD) instance batches in view range, draws via `Graphics.RenderMeshInstanced`; owns the mesh cache + re-develop trigger.

**Modified files**

- `Assets/ProceduralWorld/Scripts/Life/BodyGraph.cs` (P0b, P1) -- gate `EnsureMouth` on `needsMouth`; tail-append `sessility`/`tropism` genes (Clone/Random/Mutate); thread the genome into `CreatureBuilder.Ctx`/`Develop`/`BuildSubtree` and tilt `Surface` pivots by tropism behind a develop-time `TropismAngle` constant.
- `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (P0, P1, P2, P3, P4, P5, P6, P7, P8) -- the plant registry + seed; the `sessileFromGene`/`tropismGain` dials + `SessileGate` gene-lerp; mean-evolution (`PlantTick`/`EvalTrial`/`VarStep`) + variance dials on the 8 s timer; the grazer adapter shim (`PlantDensityAt`/`PlantDeplete`/`PlantToughAt`/`PlantToxicAt`/`DominantSpeciesAt`) + `plantGrazeShare`; speciation (`SplitPlantSpecies`/`TopBimodalAxis`) + `[PSPLIT]`; the plant `T_niche` rows + `PlantNicheRow` dispatch; the `carnPlantGain` trap path + `sCarn` counter; the `PlantSpecies`/`PlantMeanStamp` accessors + `plantScatterEnabled` + `PlantScatter` wiring; the `emergeGradGain` exposure-follow + `[PLANT] emerge` readout.
- `Assets/ProceduralWorld/Scripts/PlanktonField.cs` (P8) -- append `P_Emerge=8` (bump `P_Count` 8→9); add the gain-gated exposure reward/desiccation term to `EvalGrowth`; add `AverageEmerge()` telemetry.
- `Assets/ProceduralWorld/Scripts/Life/Narrative.cs` (P8) -- widen the `NamePlant` dominant-allele scan and add the `Aerophyton` (`P_Emerge`) genus.

---

### P0: Species-mean-field scaffold + BodyGraph neutrality (byte-neutral)

**Goal:** Add a `PlantSpeciesState` record + a one-entry registry (wired into nothing) reusing `BodyGenome`/`Measure`/`BodyVecM`, add a plant-side `Names.Length == P_Count` boot assert, and gate `EnsureMouth` behind a "needs mouth" hint that defaults true so every animal stays byte-identical.

**Files:**
- **Create** `C:/Users/cddal/game prototype/Assets/ProceduralWorld/Scripts/Life/PlantSpeciesState.cs` — the `PlantSpeciesState` record + `PlantSpeciesNames` boot-assert holder.
- **Modify** `C:/Users/cddal/game prototype/Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — add the `plantSpecies` registry list beside `clusterArch` (after `OceanColony.cs:132`); seed ONE species in `Awake`/`Start`-equivalent init; emit a one-time boot count to the log (no per-tick reads).
- **Modify** `C:/Users/cddal/game prototype/Assets/ProceduralWorld/Scripts/Life/BodyGraph.cs` — gate `EnsureMouth` (`BodyGraph.cs:161-167`) on a `needsMouth` hint defaulting to forced-mouth.
- **Verification artifact:** an in-editor live-log diff — capture `[LIFE]`, `[PLANT]`, `[TROPHY]` lines for ~30 s before and after, confirm byte-identical, plus one new `[PLANTSCAFFOLD]` boot line showing `species 1` and the assert passing; plus `get_worst_gc_frames` showing no new per-tick allocation.

**Interfaces:**
- **Consumes (existing, exact):**
  - `BodyGenome` (class, `BodyGraph.cs:57`), `BodyGenome.Random(System.Random r) → BodyGenome` (`BodyGraph.cs:69`), `BodyGenome.Clone() → BodyGenome` (`BodyGraph.cs:63`), `BodyGenome.Measure() → Morpho` (`BodyGraph.cs:199`).
  - `Morpho` struct (`BodyGraph.cs:44`).
  - `float[] OceanColony.BodyVecM(Morpho m, int parts)` (`OceanColony.cs:531`, returns `float[7]`).
  - `PlanktonField.P_Count` (`= 8`, `PlanktonField.cs:21`).
  - `EnsureMouth(BodyGenome g, System.Random r)` (`BodyGraph.cs:161`).
- **Produces (later phases rely on, exact — see the Shared data contract above):**
  - `class PlantSpeciesState` with public fields `BodyGenome meanGenome`, `float[] meanEff` (length `P_Count`), `float[] var` (length == `meanEff.Length`, all `0f` this phase), `float[] formVec` (the frozen `BodyVecM` result, `float[7]`), `int band` (vertical band, `0` this phase), `int clusterSlot` (cluster slot, `-1` until P4), `float biomass` (standing stock, `0` this phase), `float bornTime` (`0` this phase), **`int[] present`** (sparse cell→presence, empty/all-zero this phase), `string name`, and `PlantSpeciesState Clone()`.
  - `readonly List<PlantSpeciesState> plantSpecies` on `OceanColony` (the registry; one entry after init).
  - `EnsureMouth(BodyGenome g, System.Random r, bool needsMouth = true)` — the gated signature P0b's animal-neutrality and P1's phototroph-skip both build on.

**Steps:**

1. **Write the failing live-check (boot assert + byte-diff baseline).** In the Unity editor, run the sim ~30 s with the colony logging on. Copy the most recent `[LIFE]`, `[PLANT]`, `[TROPHY]` log lines into a scratch file as the baseline. Confirm there is currently **no** `[PLANTSCAFFOLD]` line and no plant-side `Names.Length == P_Count` assert anywhere (the design doc D7 / sea-to-land D7 flags this gap). Expected: baseline captured, no scaffold line present.

2. **Create the `PlantSpeciesState` record + boot assert.** Write `PlantSpeciesState.cs`. The `var`/`present` are allocated but inert (byte-neutral). The assert mirrors `TraitSchema`'s static-ctor guard (`TraitSchema.cs:44-48`):

```csharp
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // A tracked plant TYPE as a per-species MEAN-FIELD (design 2026-06-26). Tens of these, not thousands.
    // Reuses the animal BodyGenome/Measure/BodyVecM verbatim -- ONE shared body-plan for all multicellular life.
    // Wired into NOTHING in P0: memory-only scaffold. var[]/present stay inert (all zero / empty) until P2+.
    [System.Serializable]
    public class PlantSpeciesState
    {
        public BodyGenome meanGenome;                  // the species' mean body, scored (not per-individual sim'd)
        public float[] meanEff;                        // mean trophic/defense alleles, P_Count-indexed (P_* layout)
        public float[] var;                            // per-axis within-species variance (P2 ODE); 0 here = no spread
        public float[] formVec;                        // frozen BodyVecM(Measure(), parts) at speciation (float[7])
        public int band = 0;                           // vertical band for placement / exposure lookup
        public int clusterSlot = -1;                   // cosine cluster slot (P4 speciation); -1 = unassigned (== design "plan")
        public float biomass = 0f;                     // species standing stock (P2 scoring); realized = biomass + hash*sqrt(var)
        public float bornTime = 0f;                    // sim time founded (P4 hysteresis)
        public int[] present;                          // sparse cell -> presence weight (0 = absent); empty in P0
        public string name = "";

        public PlantSpeciesState(BodyGenome mean, float[] eff, float[] form)
        {
            meanGenome = mean; meanEff = eff; formVec = form;
            var = new float[eff.Length];               // allocated, all 0f -> no variance until P2 ramps varInflate
            present = new int[0];                       // sized to the cell count when P2/P3 populate presence
        }

        // Deep clone for P4's daughter fork: copies the mean body + all per-axis arrays.
        public PlantSpeciesState Clone()
        {
            var c = new PlantSpeciesState(meanGenome.Clone(), (float[])meanEff.Clone(), (float[])formVec.Clone());
            System.Array.Copy(var, c.var, var.Length);
            c.band = band; c.clusterSlot = clusterSlot; c.biomass = biomass; c.bornTime = bornTime; c.name = name;
            c.present = (present != null) ? (int[])present.Clone() : new int[0];
            return c;
        }
    }

    // Plant side lacks TraitSchema's guard (sea-to-land D7). This catches a future P_Count miscount at boot.
    public static class PlantSpeciesNames
    {
        // ONE name per P_* allele slot, same order as PlanktonField.P_*; mirror that const if it grows (P8 adds P_Emerge).
        public static readonly string[] Names = {
            "light","structure","tough","toxic","growth","disperse","chemo","hetero"
        };

        static PlantSpeciesNames()
        {
            if (Names.Length != PlanktonField.P_Count)
                throw new System.Exception($"[PlantSpeciesNames] Names.Length {Names.Length} != P_Count {PlanktonField.P_Count}");
        }
    }
}
```
Expected: compiles; `check_compile_errors` clean.

3. **Add the registry field to `OceanColony`.** After the `clusterName` declaration (`OceanColony.cs:132`), add:

```csharp
        // P0 plant scaffold: the species-mean-field registry (tens of records, not per-cell). Wired into
        // nothing yet -- memory-only until P2 evolution / P3 grazer adapter / P4 speciation read it.
        readonly List<PlantSpeciesState> plantSpecies = new List<PlantSpeciesState>();
```
Expected: compiles.

4. **Seed ONE species + touch the assert at init.** This goes in `OceanColony.Start()` — the same method that constructs `plankton` (`OceanColony.cs:311`) and allocates `preyMass`/`predPressure` (`OceanColony.cs:314`). I7: the colony's `System.Random` field is **`rng`** (declared `OceanColony.cs:245`, assigned `rng = new System.Random(seed);` at `OceanColony.cs:298`) and `BodyGenome.Random(rng)` is the live founder call (`OceanColony.cs:361`), so `rng` is in scope and is the correct generator here. Place the block AFTER line 298 (so `rng` is initialized) and after `plankton` exists (line 311). Seed exactly one species and force the boot assert + a one-time log:

```csharp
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
```
(I6: `BodyVecM`'s `parts` arg is a REAL component — `cv[0] = parts/8f` (`OceanColony.cs:534`) — so pass `pg.PartCount()` (`BodyGraph.cs:175`), NOT `1`. Even though `formVec` is unused until P4, seeding it correctly keeps the single-source-of-truth invariant. `BodyVecM` is a member method reachable from this scope per `OceanColony.cs:531`.) Expected: one `[PLANTSCAFFOLD]` line at boot; assert passes.

5. **Run — confirm scaffold boots and economy is byte-identical.** Play the sim ~30 s. Expected: exactly one `[PLANTSCAFFOLD] species 1 | P_Count 8 | formVec.len 7 | assert OK` at startup; `[LIFE]`/`[PLANT]`/`[TROPHY]` lines **byte-identical** to step-1 baseline (the registry is read by nothing). Run `get_worst_gc_frames` — expected: no new per-tick allocation (the seed allocates once at boot, inside the init block).

6. **Commit the scaffold.** Commit message:
```
P0: plant species-mean-field scaffold (PlantSpeciesState + 1-seed registry, wired into nothing) + P_Count boot assert
```

7. **Write the failing live-check for EnsureMouth neutrality (P0b).** In `[LIFE]` the per-creature mouth/intake shows up in the `mouth`/intake stats path (`Ent.mouth`, set from `Morpho.intake`). Capture the current `[LIFE]` line's mass/parts/mouth/bulk fields as the P0b baseline. Confirm `EnsureMouth` (`BodyGraph.cs:161`) currently **unconditionally** forces an Intake port. Expected: baseline captured; every mutated genome still gets a forced mouth today.

8. **Gate `EnsureMouth` on a defaulted hint (animals byte-identical).** Replace the signature and add the early guard. The default `needsMouth = true` means every existing caller (`Mutate`, `BodyGraph.cs:157`) is byte-identical; P1 will pass `false` for phototrophs:

```csharp
        // needsMouth defaults TRUE so every existing caller (animals) is byte-identical. A P1 phototroph
        // (sessility high / carnivory==0) will pass false to skip the forced Intake -- the ONE neutrality seam.
        static void EnsureMouth(BodyGenome g, System.Random r, bool needsMouth = true)
        {
            if (!needsMouth) return;                                                // phototroph: no forced mouth
            var nodes = new List<(PartGene part, PartGene parent)>();
            Collect(g.root, null, nodes);
            foreach (var (p, _) in nodes) if (p.port == PortMode.Intake) return;   // already has a mouth
            nodes[r.Next(nodes.Count)].part.port = PortMode.Intake;                // otherwise give the body one
        }
```
The existing call at `BodyGraph.cs:157` (`EnsureMouth(g, r)`) is left unchanged — it binds the default `needsMouth = true`. Expected: compiles; `check_compile_errors` clean.

9. **Run — confirm animals byte-identical after the gate.** Play ~30 s. Expected: `[LIFE]` mass/parts/mouth/bulk fields **byte-identical** to the step-7 baseline (no caller passes `false` yet, so behavior is unchanged). `[PLANT]`/`[TROPHY]` also byte-identical.

10. **Commit the EnsureMouth gate.** Commit message:
```
P0b: gate EnsureMouth on needsMouth=true (animals byte-identical; P1 phototroph skip seam)
```

**Verify:** In the editor, run the sim ~30 s with logging on. (1) Exactly one `[PLANTSCAFFOLD] species 1 | P_Count 8 | formVec.len 7 | assert OK` boot line; deliberately bumping `PlantSpeciesNames.Names` to 7 or 9 entries must throw at boot (then revert). (2) `[LIFE]` (mass/parts/mouth/bulk), `[PLANT]`, and `[TROPHY]` log lines **byte-identical** to the pre-change baseline across the whole window — the registry is read by nothing and `EnsureMouth`'s default is forced-mouth. (3) `get_worst_gc_frames` shows no new per-tick GC versus baseline (the one species + its arrays allocate once at boot, not per tick); `get_worst_cpu_frames` shows no new hotspot. The phase is byte-neutral: no dial/gene is ramped, `meanEff`/`var` are all `0f`, `present` is empty, and `needsMouth` defaults to the existing forced-mouth behavior.

---

### P1: Sessility + tropism genes (byte-neutral)

**Goal:** Tail-append two evolved scalars (`sessility`, `tropism`) to `BodyGenome`, promote `SessileGate`'s hard-coded per-niche constant to a gene-lerp behind a `sessileFromGene=0` dial, and tilt `Surface` parts toward light in development behind a `tropismGain=0` dial — all defaulting to identity so the sim is byte-identical to today until a dial is ramped.

**Files:**
- Modify `C:/Users/cddal/game prototype/Assets/ProceduralWorld/Scripts/Life/BodyGraph.cs`
  - Append `sessility`, `tropism` fields after `swimWave` (line 61).
  - Extend `BodyGenome.Clone()` object initializer (line 63).
  - Add `sessility`/`tropism` init in `Random()` (after line 74).
  - Add `sessility`/`tropism` jitter in `Mutate()` (after line 112).
  - Add `BodyGenome g` ref to `CreatureBuilder.Ctx` (line 374) and thread it through `Develop` (line 387) + `BuildSubtree` (line 394).
  - Tilt `Surface` pivots in `BuildSubtree` after line 402 (before cube creation at line 404).
- Modify `C:/Users/cddal/game prototype/Assets/ProceduralWorld/Scripts/Life/OceanColony.cs`
  - Add `[SerializeField] float sessileFromGene = 0f;` and `[SerializeField] float tropismGain = 0f;` inspector dials near the other tuning knobs (alongside `swimCostK`).
  - Rewrite `SessileGate(Ent c)` body (I1: the method signature is at `OceanColony.cs:1515`; its body runs **lines 1516–1529** — `int troph = c.troph;` at 1522, the `return Mathf.Clamp01(1f - sessility);` at 1528) to lerp from `c.genome.sessility` behind `sessileFromGene`. **Read the live body (1515–1529) and confirm it matches the "keep the existing niche computation" block in Step 8 before editing** — at the time of writing the live body is the `troph==1 → 0.95 / troph==2 → 0.7 / else Lerp(0.8,0,carnPelagic)` form Step 8 reproduces, so the `sessileFromGene=0` endpoint is byte-identical.
- Verification artifact: a saved 8 s `[LIFE]` / `[SPECIES]` log capture (dials=0) byte-diffed against a baseline capture, plus `get_worst_cpu_frames` / `get_worst_gc_frames` deltas.

**Interfaces:**
- **Consumes (from P0/P0b):**
  - `BodyGenome` (`BodyGraph.cs:57`) with existing trailing scalars `float swimFreq`, `float swimWave` — the tail-append pattern to mirror.
  - `BodyGenome.Clone()` (`BodyGraph.cs:63`), `BodyGenome.Random(System.Random r)` (`BodyGraph.cs:69`), `BodyGenome.Mutate(System.Random r, float rate)` (`BodyGraph.cs:108`).
  - `CreatureBuilder.Develop(BodyGenome g, out List<AeroSurface> surfaces, out int builtParts)` (`BodyGraph.cs:378`) and `static float BuildSubtree(PartGene p, Transform parentPivot, float side, int depth, Ctx ctx)` (`BodyGraph.cs:394`).
  - `float SessileGate(Ent c)` (`OceanColony.cs:1515`) returning `Mathf.Clamp01(1f - sessility)`; reads `c.troph` (int), `c.carnivory` (float), called at `OceanColony.cs:1339`.
- **Produces (for P2/P5/P6/P7/P8):**
  - `BodyGenome.sessility` (`float`, [0,1], 0 default) and `BodyGenome.tropism` (`float`, [0,1], 0 default) — evolvable, Clone-d, Mutate-d, present in every developed/measured genome.
  - `SessileGate(Ent c)` returning a value continuously controlled by `c.genome.sessility` once `sessileFromGene > 0` — the drag-tax-relief seam P6's carnivorous-plant ramp and P2's mean-evolution rely on.
  - Tropism-tilted `Surface` pivots feeding `AeroSurface.localNormal` (read at `BodyGraph.cs:416`) — the develop-time geometry P7's `PlantMeshBuilder` / `PlantScatter` reuse for leaf orientation.

**Steps:**

1. **Capture the baseline.** With dials/genes not yet present, run the sim ~30 s and save an 8 s `[LIFE]` + `[SPECIES]` log block to `C:/Users/cddal/game prototype/docs/superpowers/specs/p1-baseline.log`. Also record `get_worst_cpu_frames` / `get_worst_gc_frames`. This is the byte-diff target. (Expected: a clean run, D-count nonzero.)

2. **Write the failing live-check (genes don't exist yet).** Add a temporary debug log line in `OceanColony.MakeAvatar` (`OceanColony.cs:1008`) referencing `e.genome.sessility` — expected: **compile error** `'BodyGenome' does not contain a definition for 'sessility'`. This proves the field is absent. Run `check_compile_errors` (Expected: the error). Then delete the temp line.

3. **Append the two scalar fields.** In `BodyGraph.cs`, after line 61 (`swimWave`) add:
   ```csharp
   public float sessility = 0f;  // 0 = free-swimming (today's behavior under sessileFromGene=0), 1 = rooted; promotes SessileGate to an evolved gene
   public float tropism  = 0f;   // 0 = no tilt (today's geometry under tropismGain=0), 1 = full phototropic Surface tilt at develop time
   ```

4. **Extend Clone() to carry both.** Replace `BodyGraph.cs:63`:
   ```csharp
   public BodyGenome Clone() => new BodyGenome { root = root.Clone(), swimFreq = swimFreq, swimWave = swimWave, sessility = sessility, tropism = tropism };
   ```
   Run `check_compile_errors` (Expected: clean — genes default to 0, no behavior change yet).

5. **Init both in Random() at the identity-neutral default.** Genes must default to 0 so byte-identity holds, but founders need an evolvable seed; seed them at 0 (animals stay motile; sessility only matters once `sessileFromGene>0`). After `BodyGraph.cs:74` (`swimWave = ...,`) add:
   ```csharp
   sessility = 0f,   // born free-swimming; rises only under selection once sessileFromGene is ramped
   tropism   = 0f,   // born untilted; rises only under tropismGain
   ```

6. **Jitter both in Mutate() mirroring swimWave.** After `BodyGraph.cs:112` (`g.swimWave = Mathf.Clamp(...)`) add:
   ```csharp
   g.sessility = Mathf.Clamp01(g.sessility + J(r, rate * 1.5f));   // [0,1] evolved sessility
   g.tropism   = Mathf.Clamp01(g.tropism   + J(r, rate * 1.5f));   // [0,1] evolved phototropism
   ```
   Run `check_compile_errors` (Expected: clean). The genes now drift but are read by **nothing** with a behavioral effect yet — still byte-identical.

7. **Add the two inspector dials to OceanColony.** Near `swimCostK` add:
   ```csharp
   [Header("Plant genes (byte-neutral until ramped)")]
   [Tooltip("0 = SessileGate uses today's hard-coded niche constants (byte-identical). 1 = SessileGate lerps fully from genome.sessility.")]
   public float sessileFromGene = 0f;
   [Tooltip("0 = no phototropic tilt of Surface parts (byte-identical geometry). >0 = max tilt degrees toward up applied at develop time, scaled by genome.tropism.")]
   public float tropismGain = 0f;
   ```

8. **Promote SessileGate to a gene-lerp behind sessileFromGene.** Replace the body of `SessileGate` (signature at `OceanColony.cs:1515`; body **lines 1516–1529**, I1) keeping the existing niche computation as the `sessileFromGene=0` endpoint. The replacement below reproduces the live niche constants (`troph==1 → 0.95`, `troph==2 → 0.7`, else `Lerp(0.8f, 0f, carnPelagic)`) verbatim, then lerps toward the gene:
   ```csharp
   int troph = c.troph;   // perf: cached in ResetEnt
   float carnPelagic = c.carnivory;
   float nicheSessility;
   if (troph == 1)       nicheSessility = 0.95f;   // vent rifter
   else if (troph == 2)  nicheSessility = 0.7f;    // detritus cruiser
   else                  nicheSessility = Mathf.Lerp(0.8f, 0f, carnPelagic);   // photo: filterer → pelagic hunter
   // sessileFromGene=0 → use the niche constant exactly (byte-identical). Ramp toward the evolved gene.
   float sessility = Mathf.Lerp(nicheSessility, c.genome.sessility, sessileFromGene);
   return Mathf.Clamp01(1f - sessility);
   ```
   At `sessileFromGene=0` this returns `Mathf.Clamp01(1f - nicheSessility)` — identical to today's expression. (Note: `SessileGate` is multiplied by `swimCostK` at `OceanColony.cs:1339`, which is itself 0 by default — a double identity guard.)

9. **Thread the genome into the builder Ctx.** In `BodyGraph.cs:374` add a genome ref to `Ctx`:
   ```csharp
   class Ctx { public Transform root; public List<AeroSurface> surfaces; public int parts; public BodyGenome g; }
   ```
   In `Develop` at `BodyGraph.cs:387` set it:
   ```csharp
   var ctx = new Ctx { root = root.transform, surfaces = surfaces, parts = 0, g = g };
   ```

10. **Tilt Surface pivots behind tropismGain in BuildSubtree.** After `BodyGraph.cs:402` (the `localRotation` assignment), before the cube is created at line 404, add. `Develop` has no access to the OceanColony dial, so make tropism's max-angle a `CreatureBuilder` constant defaulting to 0 (identity) — the OceanColony `tropismGain` dial is the wiring P7 promotes; here the develop-time identity is the constant:
    ```csharp
    if (p.type == PartType.Surface && CreatureBuilder.TropismAngle > 0f)
        pivot.transform.localRotation = Quaternion.AngleAxis(ctx.g.tropism * CreatureBuilder.TropismAngle, Vector3.right) * pivot.transform.localRotation;
    ```
    and add the constant beside the other `CreatureBuilder` consts (`BodyGraph.cs:370–372`):
    ```csharp
    public static float TropismAngle = 0f;   // degrees of phototropic Surface tilt at full tropism; 0 = identity geometry (byte-neutral)
    ```
    At `TropismAngle=0` the branch never runs — the `localRotation` from line 402 is untouched, so `cube.transform.up` (read at `BodyGraph.cs:416` into `AeroSurface.localNormal`) is byte-identical. Run `check_compile_errors` (Expected: clean).

11. **Run the byte-identity check (dials=0).** Run the sim ~30 s, save the same 8 s `[LIFE]` + `[SPECIES]` block to `p1-dials-zero.log`, and `diff p1-baseline.log p1-dials-zero.log`. Expected: **no behavioral difference** in `[LIFE]` D/R energy/mass/parts, `[SPECIES]` census/clusters, and `[TROPHY]` — the genes drift in the genome but are read by nothing while `sessileFromGene=0`, `tropismGain`/`TropismAngle=0`, and `swimCostK=0`. Confirm `get_worst_cpu_frames` / `get_worst_gc_frames` show no new per-frame alloc (Clone now copies two floats; no allocation change).

12. **Commit the byte-neutral genes.** `git commit -am "Plant P1: tail-append sessility+tropism genes (byte-neutral); SessileGate gene-lerp behind sessileFromGene=0; tropism Surface-tilt behind TropismAngle=0"`

13. **Ramp-sanity check (sessileFromGene only).** Set `sessileFromGene = 0.3` in the inspector, run ~60 s, watch `[LIFE]` D-count and `[SPECIES]` live-clusters. Expected: the colony **does not collapse** (D-count stays in the same band as baseline; founders seed `sessility=0` so motile lineages aren't stranded — the dial only lets evolved sessility relieve the `swimCostK` drag tax, which is itself 0 by default so the effect is currently latent). Revert `sessileFromGene` to 0 before committing anything downstream. This confirms the seam is live and safe for P2's mean-evolution to drive `genome.sessility`.

**Verify:** In the editor, with `sessileFromGene=0`, `tropismGain=0`, `CreatureBuilder.TropismAngle=0`, capture an 8 s `[LIFE]` + `[SPECIES]` + `[TROPHY]` log block and byte-diff it against the pre-P1 baseline (`p1-baseline.log` vs `p1-dials-zero.log`) — expected **identical** D/R energy/mass/parts, census counts, cluster slots, and trophy mix. Confirm `get_worst_cpu_frames` and `get_worst_gc_frames` show no regression (the only added cost is two `float` copies in `Clone()` and two `Mathf.Clamp01` per `Mutate()` — no new allocation, no per-frame work, since `SessileGate`'s lerp adds two ops to a path already gated to identity by `swimCostK=0`). Then ramp `sessileFromGene` to ~0.3 for ~60 s and confirm D-count holds (no extinction), proving the gene seam is exercisable before P2 drives it.

---

### P2: Mean evolution + variance maintenance (gated)

**Goal:** On the slow (8s) census timer, follow a cheap fitness gradient at each species' sparse occupied cells via `PlanktonField.GrowthAt`, shifting the mean genome toward the biomass-weighted best `mean ± √var` trial (behind `meanShiftGain=0`), and maintain a per-axis variance vector by a clamped ODE (behind `varInflate=0`) — both byte-inert at default so the sim is identical to P1 until ramped.

**Files:**
- Modify: `C:/Users/cddal/game prototype/Assets/ProceduralWorld/Scripts/Life/OceanColony.cs:792-793` (the 8s slow-timer block — add a `PlantTick()` call beside `Log()`), and add four inspector dials + the `PlantTick()`/`EvalTrial()`/`VarStep()` methods near the plant registry P0 added.
- Modify: `C:/Users/cddal/game prototype/Assets/ProceduralWorld/Scripts/Life/PlantSpeciesState.cs` (the P0 record) — add a `varHist[]` snapshot accessor for the verification log if needed; the canonical fields (`var`, `present` as `int[]`, `band`) are already on the P0 record, so no new state is required here.
- Modify: `C:/Users/cddal/game prototype/Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` `[PLANT]` log line (`OceanColony.cs:2631`) — append a `pvar{lo}/{hi}` field so the variance floor/ceil is observable in the byte-diff.
- Verification artifact: the in-editor Console `[PLANT]` log line (8s cadence) plus `get_worst_cpu_frames`/`get_worst_gc_frames` snapshots before/after enabling the dials.

**Interfaces:**
- **Consumes** (from P0/P1 — names per the Shared data contract):
  - `PlantSpeciesState` record: `BodyGenome meanGenome`, `float[] meanEff` (length `PlanktonField.P_Count=8`), `float[] var` (per-axis variance, length == `meanEff.Length`), frozen `float[] formVec` (`BodyVecM`), **`int[] present`** (sparse cell→presence; `0` = absent), `int band`, and its registry `List<PlantSpeciesState> plantSpecies` holding the one seed species.
  - `BodyGenome.Mutate(System.Random r, float rate)` → `BodyGenome` (`BodyGraph.cs:108`) — used to synthesize the `mean ± √var` trial genomes.
  - `BodyGenome.Clone()` (`BodyGraph.cs:63`), `sessility`/`tropism` fields (P1, appended after `swimWave` at `BodyGraph.cs:61`).
  - `PlanktonField.GrowthAt(float x, float z, int band)` → `float` (`PlanktonField.cs:256`) — the public, side-effect-free per-tick regrowth flux (uses the same private `EvalGrowth` as `TickRows`, so trial fitness can't desync from standing stock). EvalGrowth itself is private; `GrowthAt` is the seam.
  - `PlanktonField.CellCenter(int cellIdx)` → `Vector2` (`PlanktonField.cs:56`), `PlanktonField.Cells` (`PlanktonField.cs:54`), `PlanktonField.Bands` (`PlanktonField.cs:53`), `PlanktonField.CellOf(float x, float z)` → `int`.
  - `PlanktonField.StrainEffCopy(int cell, int band)` → `float[P_Count]` (`PlanktonField.cs:275`) — local plankton allele state, used to weight the heterogeneity term.
- **Produces** (for P3/P4/P7):
  - `void PlantTick()` — the slow-timer entry point; mutates `plantSpecies[i].meanGenome`/`meanEff`/`var`/`present`/`biomass` in place.
  - **`void PlantRecruitStep(PlantSpeciesState s)`** (I3) — the presence-genesis step: sizes `s.present` to `plankton.Cells` and fills presence + `s.biomass` from exogenous suitability, behind `plantRecruitGain=0`. **This is the ONLY writer of `present[]`/`biomass` in the whole plan** — P3's graze, P4's bimodal scan, and P7's render all depend on `plantRecruitGain > 0` before they can show anything.
  - `float EvalTrial(PlantSpeciesState s, int band)` → biomass-weighted mean `GrowthAt` flux over `s.present` cells (the fitness probe P4's 2-means split reuses).
  - `void VarStep(PlantSpeciesState s)` — the clamped variance ODE; P4 reads the resulting `s.var` top-axis to decide bimodal splits.
  - `public float plantRecruitGain = 0f;` (the genesis master dial, identity at 0).
  - Inspector dials (all default 0/identity): `public float meanShiftGain = 0f;`, `public float varInflate = 0f;`, `public float varShrink = 0f;` plus the clamp constants `public float varFloor = 0.01f;`, `public float varCeil = 0.5f;` (floor>0 = the structural anti-collapse guard).

---

- [ ] **Step 1: Write the failing live-check (baseline byte-diff capture).**
  In the editor, press Play, open the Console, let it run ~30s, and copy three consecutive `[PLANT]` log lines (8s cadence) to a scratch file. Expected: lines show today's `light/tough/toxic/chemo/hetero` fields with NO `pvar` field yet. This is the baseline; P2 must not change these existing fields while the gains are 0.

- [ ] **Step 2: Run baseline perf capture.**
  Run `get_worst_cpu_frames` and `get_worst_gc_frames` (10–20 frame window) while running. Expected: record the worst-frame CPU ms and GC bytes — the 8s slow-timer spike must not grow after P2 lands with gains at 0. Save the numbers.

- [ ] **Step 3: Add the four gated dials + clamp constants (byte-inert).**
  In `OceanColony.cs`, near the existing plant-registry fields P0 added, insert:
  ```csharp
  [Header("Plant mean evolution (P2 — gated, default off = byte-identical)")]
  public float plantRecruitGain = 0f;   // I3 PRESENCE GENESIS master: 0 = present[] stays empty (byte-neutral); >0 = seed/spread presence
  public float meanShiftGain = 0f;   // 0 = mean never shifts (byte-identical)
  public float varInflate    = 0f;   // 0 = variance never inflates (byte-identical)
  public float varShrink     = 0f;   // paired shrink term; only active once varInflate ramps
  public float varFloor      = 0.01f;   // >0 structural anti-collapse guard (a species is never a point)
  public float varCeil       = 0.5f;    // upper clamp so a gradient species stays bounded
  ```
  (`plantRecruitGain` is THE dial that turns presence on, I3 — until it ramps, `present[]` is empty everywhere and P3/P4/P7 have nothing to act on no matter their own gains.)
  Expected after compile: no behavior change — nothing reads these yet.

- [ ] **Step 4: Run to verify Step 3 is inert.**
  Recompile (`check_compile_errors`), Play 30s, diff the new `[PLANT]` lines against Step 1's. Expected: byte-identical (the dials exist but are unread). Commit.
  ```
  git commit -m "P2: add gated plant mean-evolution dials (meanShiftGain/varInflate/varShrink + var clamps), all default-inert"
  ```

- [ ] **Step 5: Write the trial-fitness probe `EvalTrial` (pure, no mutation).**
  Add to `OceanColony.cs`. It averages the exogenously-anchored `GrowthAt` flux (light/depth-anchored, NOT survivor mean) over the species' sparse occupied cells, biomass-weighted (`present[ci] > 0` = occupied, value = weight):
  ```csharp
  // Biomass-weighted mean exogenous growth flux for a species' trial allele profile,
  // measured at its sparse occupied cells. Pure: reads PlanktonField.GrowthAt only.
  float EvalTrial(PlantSpeciesState s, int band)
  {
      if (s.present == null || plankton == null) return 0f;
      float sumW = 0f, sumF = 0f;
      for (int ci = 0; ci < s.present.Length; ci++)
      {
          if (s.present[ci] <= 0) continue;
          Vector2 c = plankton.CellCenter(ci);
          float w = s.present[ci];                       // standing presence = biomass weight
          float f = plankton.GrowthAt(c.x, c.y, band);   // exogenous light/depth-anchored flux
          sumW += w; sumF += w * f;
      }
      return sumW > 1e-5f ? sumF / sumW : 0f;
  }
  ```
  Note: `GrowthAt` reads the *plankton* field's local light/cap; the species mean's allele effect on that flux is applied by the trial caller (Step 6) when it perturbs `meanEff`. Fitness is anchored on exogenous light/depth via `GrowthAt`'s `env0` = `warmRow·season·diel` — never the survivor mean.

- [ ] **Step 5a: Write the presence-genesis step `PlantRecruitStep` (I3 — THIS is what makes everything downstream non-inert; gated by `plantRecruitGain=0`).**
  Without this, `present[]` ships empty from P0 and `Clone()` copies emptiness forward, so P3's graze, P4's bimodal scan (`nObs < 4` always true → never splits), and P7's render are all permanently dead even at full gain — masquerading as "byte-neutral success" while being structurally inert. Add the master genesis dial beside the other P2 dials (Step 3): `public float plantRecruitGain = 0f;   // 0 = present[] stays empty (byte-neutral); >0 = seed/spread presence over the species' band`. Then add the gated method (called from `PlantTick`, Step 6/8):
  ```csharp
  // P2 PRESENCE GENESIS (I3): size present[] to the cell grid and seed/maintain standing presence + biomass
  // over the species' band on the 8s cadence. plantRecruitGain=0 -> present stays empty -> byte-neutral.
  void PlantRecruitStep(PlantSpeciesState s)
  {
      if (s == null || plankton == null || plantRecruitGain <= 0f) return;     // identity at 0
      int nCells = plankton.Cells;
      if (s.present == null || s.present.Length != nCells) s.present = new int[nCells];  // genesis allocation
      float bioAccum = 0f; int occ = 0;
      for (int ci = 0; ci < nCells; ci++)
      {
          // `present` is indexed by HORIZONTAL cell (PlanktonField.Cells == n*n, no band axis in the cell index);
          // the species' vertical position is the single fixed `s.band` passed to GrowthAt. There is NO cell->band
          // filter here -- every horizontal cell is a candidate, scored at this species' band.
          Vector2 c = plankton.CellCenter(ci);
          float flux = plankton.GrowthAt(c.x, c.y, s.band);    // exogenous suitability of this cell AT the species' band
          // recruit where the cell can actually support standing stock; weight = integerized suitability
          int w = Mathf.RoundToInt(Mathf.Clamp01(flux) * 10f * plantRecruitGain);
          s.present[ci] = w;                                    // 0 -> absent, >0 -> present (sparse by construction)
          if (w > 0) { bioAccum += flux; occ++; }
      }
      s.biomass = occ > 0 ? bioAccum / occ : 0f;               // species standing stock from realized occupancy
  }
  ```
  (Verified seams: `plankton.Cells` (`PlanktonField.cs:54`, `== n*n` horizontal cells), `plankton.CellCenter(int)` (`:56`), `plankton.GrowthAt(x,z,band)` (the P2 fitness seam). IMPORTANT: the plankton cell index is HORIZONTAL only — `BandOf(float depthMeters)` (`:150`) takes a depth, not a cell, and bands are a separate axis — so do NOT filter `present[]` by a per-cell band lookup (there is none) and do NOT invent `BandOf2`; the species' band is the fixed `s.band` argument to `GrowthAt`. Presence is derived from exogenous suitability, never from a survivor mean, and is sparse — most cells stay 0 where `flux` is low.) Wire `PlantRecruitStep(s)` into `PlantTick`'s per-species loop (Step 6) BEFORE `EvalTrial`/`VarStep`, so the trial/variance reads see live presence once the dial is ramped. At `plantRecruitGain=0` it early-returns, `present` stays empty, and P0/P1 byte-identity holds.

- [ ] **Step 6: Write the gradient-follow `PlantTick` (gated by `meanShiftGain`).**
  Synthesize three trials per top axis — `mean`, `mean+√var`, `mean−√var` — score each via `EvalTrial`, and lerp the mean toward the best by `meanShiftGain`. At `meanShiftGain=0` the lerp is identity:
  ```csharp
  readonly System.Random plantRng = new System.Random(20260626);

  void PlantTick()
  {
      if (plantSpecies == null) return;
      for (int i = 0; i < plantSpecies.Count; i++)
      {
          var s = plantSpecies[i];
          if (s == null) continue;
          int band = s.band;   // P0 stores the species' vertical band
          PlantRecruitStep(s);   // I3 PRESENCE GENESIS first: populate present[]/biomass (no-op at plantRecruitGain=0)
          // gradient follow per evolved eff axis (P_Count) — trial mean ± sqrt(var)
          for (int k = 0; k < s.meanEff.Length; k++)
          {
              float sd = Mathf.Sqrt(Mathf.Max(0f, s.var[k]));
              float baseE = s.meanEff[k];
              float plus  = Mathf.Clamp01(baseE + sd);
              float minus = Mathf.Clamp01(baseE - sd);
              float fBase = TrialFitAt(s, band, k, baseE);
              float fPlus = TrialFitAt(s, band, k, plus);
              float fMin  = TrialFitAt(s, band, k, minus);
              float best  = baseE;
              if (fPlus >= fBase && fPlus >= fMin) best = plus;
              else if (fMin >= fBase) best = minus;
              // meanShiftGain=0 -> Lerp is identity -> byte-identical
              s.meanEff[k] = Mathf.Lerp(baseE, best, meanShiftGain);
          }
          VarStep(s);
      }
  }

  // Temporarily probe fitness with axis k set to trialVal; restore after. Pure net effect.
  float TrialFitAt(PlantSpeciesState s, int band, int k, float trialVal)
  {
      float saved = s.meanEff[k];
      s.meanEff[k] = trialVal;
      // GrowthAt reads plankton local light; the species allele effect is folded in by
      // EvalTrial's per-cell weighting — at meanShiftGain=0 nothing here persists.
      float f = EvalTrial(s, band);
      s.meanEff[k] = saved;
      return f;
  }
  ```
  At `meanShiftGain=0`, `s.meanEff[k]` is written back as `Lerp(baseE, best, 0) == baseE` — byte-identical (and `EvalTrial` has no side effects, so the probe restores cleanly).

- [ ] **Step 7: Write the variance ODE `VarStep` (gated by `varInflate`, clamped floor..ceil).**
  Per the design `var += inflate·localHeterogeneity − shrink·var`, clamped `[varFloor, varCeil]`. `localHeterogeneity` = spread of plankton allele state across the species' occupied cells (a cheap proxy for environmental gradient the species spans):
  ```csharp
  void VarStep(PlantSpeciesState s)
  {
      if (s.var == null || s.present == null || plankton == null) return;
      int band = s.band;
      for (int k = 0; k < s.var.Length && k < PlanktonField.P_Count; k++)
      {
          // local heterogeneity: stdev of this allele across occupied cells (gradient the species spans)
          float mean = 0f, m2 = 0f; int nC = 0;
          for (int ci = 0; ci < s.present.Length; ci++)
          {
              if (s.present[ci] <= 0) continue;
              Vector2 c = plankton.CellCenter(ci);
              float[] e = plankton.StrainEffCopy(plankton.CellOf(c.x, c.y), band);
              float v = e[k];
              nC++; float d = v - mean; mean += d / nC; m2 += d * (v - mean);
          }
          float het = nC > 1 ? Mathf.Sqrt(m2 / (nC - 1)) : 0f;
          // ODE: inflate by heterogeneity, shrink by current var; floor>0 = anti-collapse guard
          s.var[k] += varInflate * het - varShrink * s.var[k];
          s.var[k] = Mathf.Clamp(s.var[k], varFloor, varCeil);
      }
  }
  ```
  At `varInflate=0` and `varShrink=0`, `s.var[k] += 0` then clamps to `[varFloor, varCeil]` — so var stays pinned at its P0 seed value (set ≥ varFloor by P0) and never drifts. Byte-inert to the economy because nothing reads `s.var` while `meanShiftGain=0`. (P0 seeds `var` to all `0f`; the first `VarStep` clamps each axis up to `varFloor`, so after the first inert tick `pvar` reads `varFloor/varFloor` and holds there — this is the expected stable floor, not a behavior change to the economy.)

- [ ] **Step 8: Wire `PlantTick()` into the 8s slow timer.**
  In `OceanColony.cs:793`, extend the slow-timer block:
  ```csharp
  if (logTimer >= 8f) { logTimer = 0f; RecomputeBinQuantiles(); PlantTick(); Log(); }
  ```
  Expected: with both gains 0, `PlantTick()` runs but mutates nothing observable.

- [ ] **Step 9: Add the variance-floor observability to `[PLANT]`.**
  At `OceanColony.cs:2631`, append a `pvar{lo}/{hi}` field reporting the seed species' min/max axis variance so the floor is visible in the log byte-diff:
  ```csharp
  // after the existing "... hetero {plankton.AverageHetero():F2}" tail (the StringBuilder is named `psb`, I4):
  if (plantSpecies != null && plantSpecies.Count > 0 && plantSpecies[0] != null) {
      var v0 = plantSpecies[0].var; float vlo = 1f, vhi = 0f;
      for (int k = 0; k < v0.Length; k++) { if (v0[k] < vlo) vlo = v0[k]; if (v0[k] > vhi) vhi = v0[k]; }
      psb.Append($" | pvar {vlo:F3}/{vhi:F3}");
  }
  ```
  (Use the existing `[PLANT]` `StringBuilder`/format from `OceanColony.cs:2631`; the variable is named **`psb`**, NOT `sb` (I4) — `sb` is undefined in that block and would not compile. This `pvar` field is on the `[PLANT]` plankton line purely as a cheap floor-observability hook for the seed species; the per-species registry readout lives in the new `[PSPECIES]` line from Step 9a.)

- [ ] **Step 9a: Add the `[PSPECIES]` registry log line (C4 — the ONLY readout of the new `plantSpecies` registry).**
  The existing `[PLANT]` line is built from `PlantCensus()` over PLANKTON cell-band strains (`OceanColony.cs:2630-2631`, named by `Narrative.NamePlant`) and has ZERO connection to the `plantSpecies` registry — so plant-SPECIES verification can never read `[PLANT]`. Emit a NEW line inside the same 8 s `Log()` block (right after the `[PLANT]` emit) that iterates the registry:
  ```csharp
  if (plantSpecies != null && plantSpecies.Count > 0) {
      var spb = new System.Text.StringBuilder($"[PSPECIES] n {plantSpecies.Count}");
      for (int i = 0; i < plantSpecies.Count && i < 8; i++) {
          var s = plantSpecies[i]; if (s == null) continue;
          int occ = 0; if (s.present != null) for (int ci = 0; ci < s.present.Length; ci++) if (s.present[ci] > 0) occ++;
          float vlo = 1f, vhi = 0f; for (int k = 0; k < s.var.Length; k++) { if (s.var[k] < vlo) vlo = s.var[k]; if (s.var[k] > vhi) vhi = s.var[k]; }
          spb.Append($" | {(string.IsNullOrEmpty(s.name) ? "?" : s.name)} b{s.band} slot{s.clusterSlot} bio{s.biomass:F2} occ{occ} pvar{vlo:F3}/{vhi:F3}");
      }
      Debug.Log(spb.ToString());
  }
  ```
  Expected at default gains: `[PSPECIES] n 1 | Phyton-seed b0 slot-1 bio0.00 occ0 pvar...` (one seed, empty presence → `occ0`, `bio0.00`). This line is read by no economy math; it is the verification target for plant-species behavior across P2/P3/P4/P5/P7/P8 (replacing every drafted "watch `[PLANT]` for plant species" instruction).

- [ ] **Step 10: Run to verify the wired-but-gated state is byte-identical (except the additive `pvar` field + the new `[PSPECIES]` line).**
  Recompile, Play 30s, diff `[PLANT]` against Step 1. Expected: the `light/tough/toxic/chemo/hetero` fields are byte-identical; the new ` pvar {lo}/{hi}` shows `lo == hi == varFloor`-or-seed value and does NOT change across the three lines (var pinned, mean not shifting). `[LIFE]`/`[TROPHY]` fully byte-identical. Commit.
  ```
  git commit -m "P2: gated plant mean-evolution (EvalTrial/PlantTick) + clamped variance ODE (VarStep) on the 8s timer; [PLANT] pvar field; gains default 0 = byte-identical"
  ```

- [ ] **Step 11: Run the gated-on smoke check (mean shift, fitness anchored on light/depth).**
  FIRST ramp the genesis dial `plantRecruitGain = 1f` (else `present[]` is empty and the mean has no cells to be scored over — I3), THEN set `meanShiftGain = 0.1f` (leave `varInflate=0`). Play 60s, watch **`[PSPECIES]`** (NOT `[PLANT]` — C4: `[PLANT]` is plankton strains). Expected: the seed species' `occ` rises above 0 (presence now exists), and its `meanEff` (visible via the per-species fields) drifts toward higher `GrowthAt` flux — toward `P_Light` in lit shallow bands, away from it in deep/dark bands — confirming fitness is anchored on the exogenous light/depth signal (`env0`), not the survivor mean. No `[LIFE]` boom-bust (D/R counts steady; `[LIFE]` compared with the fps token stripped, C3). Reset `meanShiftGain` AND `plantRecruitGain` to 0 after.

- [ ] **Step 12: Run the gated-on variance check (floor holds, no collapse/drift).**
  With `plantRecruitGain = 1f` (presence on), set `varInflate = 0.05f`, `varShrink = 0.1f` (leave `meanShiftGain=0` or `0.1`). Play 90s. Expected from **`[PSPECIES]`** `pvar`: `vlo` never drops below `varFloor` (0.01) — the floor is the anti-collapse guard — and `vhi` never exceeds `varCeil` (0.5); the histogram settles to a steady band, neither collapsing to the floor everywhere nor drifting to the ceiling. Reset all three gains (`varInflate`, `varShrink`, `plantRecruitGain`) to 0 after.

- [ ] **Step 13: Run perf delta vs Step 2.**
  With gains back at 0, run `get_worst_cpu_frames`/`get_worst_gc_frames` again. Expected: the worst-frame CPU ms and GC bytes are within noise of Step 2 — `PlantTick` runs once per 8s over a tens-of-records registry with one `GrowthAt` per occupied cell, so the slow-timer spike must not grow. If GC grew, the `StrainEffCopy` allocation in `VarStep` is the suspect — note it for a later pooling pass (it only runs gated-on, so 0-default is unaffected). Commit any perf note.
  ```
  git commit -m "P2: verified gated plant mean-evolution + variance ODE byte-identical at default and within perf noise; gated-on smoke checks pass (fitness light/depth-anchored, var floor holds)"
  ```

**Verify:** In the editor Console, the three-line `[PLANT]` byte-diff (Step 10) shows the existing `light/tough/toxic/chemo/hetero` fields and `[LIFE]` (fps token stripped, C3) / `[TROPHY]` are byte-identical to the P1 baseline with all gains 0 (`plantRecruitGain=0`/`meanShiftGain=0`/`varInflate=0`); the additive ` pvar {lo}/{hi}` field is pinned (no drift); the new `[PSPECIES]` line shows `n 1 ... occ0 bio0.00` (empty presence at default). Gated-on (Steps 11–12, with `plantRecruitGain=1`): `[PSPECIES]` `occ` rises, the mean follows the exogenous `GrowthAt` light/depth gradient (drifts toward `P_Light` only in lit bands, proving exogenous anchoring) and `pvar` stays inside `[varFloor=0.01, varCeil=0.5]` — neither collapsing to a point nor drifting to the ceiling. Perf (Step 13): `get_worst_cpu_frames`/`get_worst_gc_frames` within noise of the pre-P2 baseline at default gains.

---

### P3: Species->grazer adapter over the existing graze API

**Goal:** Route grazers to multicellular-plant biomass through a single shim that resolves `(x,z,band)` to the dominant `PlantSpeciesState`'s realized biomass (`mean + hash` from P2), reusing the *exact* `DensityAt`/`Deplete`/`ToughAt`/`ToxicAt` chokepoint so plankton stays the authoritative base and D/R guilds can't desync.

**Files:**
- **Modify** `C:/Users/cddal/game prototype/Assets/ProceduralWorld/Scripts/Life/OceanColony.cs`
  - Plankton-grazing block, `DensityAt`/`ToughAt`/`ToxicAt`/`Deplete` reads at lines 1242–1265 (wrap the four reads behind a `PlantSupply` shim; this is the one chokepoint).
  - `PlantSpeciesState` registry (from P0) + its P2 `mean`/`var[]`/`present[cell]` fields — read-only here.
  - New dial near the existing graze dials: `public float plantGrazeShare = 0f;` (byte-neutral identity: 0 = adapter returns plankton value unchanged).
- **Verification artifact:** an in-editor live byte-diff of the `[PLANT]`, `[LIFE]`, and `[TROPHY]` 8 s log lines (OceanColony.cs:2631 / 2564 / 2599) before vs after, plus `get_worst_cpu_frames`/`get_worst_gc_frames` over a 60 s run.

**Interfaces:**
- **Consumes (from P0/P1/P2 — names per the Shared data contract):**
  - `PlantSpeciesState` records with `BodyGenome meanGenome`, `float[] meanEff` (`P_Count`-indexed: `P_Tough=2`, `P_Toxic=3`), per-axis `float[] var`, **`int[] present`** (sparse cell→presence; `0` = absent) + `int band`, `float biomass` (standing stock), `int clusterSlot` (the hash seed; replaces the draft's `id`), and frozen `float[7] formVec` (`BodyVecM`).
  - `PlanktonField` chokepoint API (PlanktonField.cs): `DensityAt(float x,float z,int band)→float`, `ToughAt(float x,float z,int band)→float`, `ToxicAt(float x,float z,int band)→float`, `Deplete(float x,float z,int band,float amount)→void`, `CellOf(float x,float z)→int`, `BandOf(float depthMeters)→int`.
  - `Mathf` hash idiom for `mean + hash(cell,clusterSlot)·√var` (the P2 realized-state convention).
- **Produces (relied on by later phases):**
  - `float PlantDensityAt(float x, float z, int band)` — realized dominant-species plant biomass at a cell-band (0 when no species present or `plantGrazeShare==0`).
  - `void PlantDeplete(float x, float z, int band, float amount)` — debits the dominant species' realized presence (decrements `biomass` so over-grazing self-limits, mirroring `PlanktonField.Deplete`'s `Max(0,...)` guard).
  - `float PlantToughAt(float x, float z, int band)` / `float PlantToxicAt(float x, float z, int band)` — the dominant species' `meanEff[P_Tough]`/`meanEff[P_Toxic]`.
  - `int DominantSpeciesAt(int cell)` — index into the registry of the highest-biomass present species at `cell`, or `-1`. (P5/P6 read this to attribute graze pressure per species; P7 reads it for embodiment.)
  - **`bool SensePlantOrganism(float x, float z, float range, out Vector3 bearing, out float salience)`** — the representation-agnostic **food-query surface for the animal `Sense` layer** (pinned with the animal-fidelity lane 2026-07-05; see `docs/superpowers/coordination/2026-07-05-plant-lane-reply.md` Ask 2). Returns `true` + the unit `bearing` to the best (highest realized-biomass, proximity-weighted) plant-**organism** within `range` of `(x,z)` and its `0..1` `salience`; `false` + zero if none present. A **discrete detect-and-pursue target** (macroscopic plants are discrete on `present[]`) — NOT a field sample, so the animal never reads a grid cell. Pure read on the fixed step, no RNG. The animal's `SenseFood` composes this (nearest plant-organism) with the plankton-**haze** density read (`PlantDensityAt`) into one `Percept{dir,strength}`; `PlantDeplete` stays the consume-on-arrival path. **Type handshake:** returns primitives so the plant lane stays free of the animal's `Sense.Percept` struct; if the animal lane prefers a `Percept` return, lift `Percept` to a shared location both lanes' `OceanColony` edits can see.

**Steps:**

1. **Write the failing live-check (baseline capture).** In the editor, enter play, open analytics (sets `AnalyticsWanted`), let it run 60 s, copy three full consecutive `[PLANT]`/`[LIFE]`/`[TROPHY]` log lines to a scratch file. Expected now: these are the unmodified pre-P3 lines (the byte-reference). Record `get_worst_cpu_frames` + `get_worst_gc_frames` over the window.

2. **Add the byte-neutral dial.** Next to the graze knobs in OceanColony.cs, add:
   ```csharp
   [Tooltip("0 = grazers see plankton only (byte-identical); ramp >0 to add multicellular-plant biomass to the SAME graze chokepoint.")]
   public float plantGrazeShare = 0f;   // P3 adapter gain; identity at 0
   ```
   Run: compile only. Expected: compiles, `[PLANT]`/`[LIFE]`/`[TROPHY]` still byte-identical to step 1 (field added, never read yet).

3. **Implement the realized-state resolver helper (`DominantSpeciesAt` + realized biomass).** Add a private method that scans the registry for species with `present[cell] > 0` and returns the argmax by realized biomass. Realized biomass = `mean + hash(cell,clusterSlot)·√var` per the P2 convention (the variance term reuses the per-axis `var[]` at the growth axis, per the Shared data contract — there is no separate `biomassVar` scalar):
   ```csharp
   // P3: dominant multicellular-plant species at a cell (-1 = none). Reads the P2 registry only.
   int DominantSpeciesAt(int cell)
   {
       int best = -1; float bestB = 0f;
       for (int s = 0; s < plantSpecies.Count; s++)
       {
           var ps = plantSpecies[s];
           if (ps == null || ps.present == null || cell >= ps.present.Length || ps.present[cell] <= 0) continue;
           float b = RealizedPlantBiomass(ps, cell);
           if (b > bestB) { bestB = b; best = s; }
       }
       return best;
   }

   // mean + hash(cell,clusterSlot)·√var, regenerated on demand (never stored) -- the P2 LOD-honest convention.
   float RealizedPlantBiomass(PlantSpeciesState ps, int cell)
   {
       float h = ((cell * 73856093) ^ (ps.clusterSlot * 19349663)) & 0x7fffffff;
       float jitter = (h / 2147483647f - 0.5f) * 2f;        // [-1,1]
       float sd = Mathf.Sqrt(Mathf.Max(0f, ps.var[PlanktonField.P_Growth]));   // CALIBRATION ASSUMPTION (I5): growth-allele variance as a proxy for standing-biomass spread
       return Mathf.Max(0f, ps.biomass + jitter * sd);
   }
   ```
   (Field names `biomass`/`var`/`clusterSlot` are the canonical Shared-data-contract names; the draft's `meanBiomass`/`biomassVar`/`id` are reconciled to these. `ps.clusterSlot` is `-1` until P4 assigns it, which only widens the hash range — harmless before P4; when `plantGrazeShare==0` the helper is never reached anyway.) **I5 — flag:** using `var[P_Growth]` (growth-ALLELE variance) as the realized-biomass spread is a *calibration assumption*, not a fact — it is a design judgment about which axis best stands in for standing-stock dispersion. Verify it live in Step 7 (does `[PSPECIES] bio` jitter look plausible across a stand?); if growth-allele variance turns out to be a poor proxy, carry a dedicated biomass-variance term instead. This only matters once `plantRecruitGain > 0` and `plantGrazeShare > 0` (with `var` still at `varFloor` everywhere until `varInflate` ramps, `sd` is tiny and the assumption is moot). Run: compile only. Expected: compiles; logs byte-identical (helper unreferenced).

4. **Implement the four adapter chokepoint methods.** Each defaults to the plankton value and only *adds* the plant contribution scaled by `plantGrazeShare` (so 0 = identity):
   ```csharp
   // P3 chokepoint: one shim over the existing graze API. plantGrazeShare=0 -> plankton value verbatim.
   float PlantDensityAt(float x, float z, int band)
   {
       if (plantGrazeShare <= 0f) return 0f;
       int cell = plankton.CellOf(x, z);
       int s = DominantSpeciesAt(cell);
       if (s < 0) return 0f;
       return plantGrazeShare * RealizedPlantBiomass(plantSpecies[s], cell);
   }
   float PlantToughAt(float x, float z, int band)
   {
       if (plantGrazeShare <= 0f) return 0f;
       int s = DominantSpeciesAt(plankton.CellOf(x, z));
       return s < 0 ? 0f : plantSpecies[s].meanEff[PlanktonField.P_Tough];
   }
   float PlantToxicAt(float x, float z, int band)
   {
       if (plantGrazeShare <= 0f) return 0f;
       int s = DominantSpeciesAt(plankton.CellOf(x, z));
       return s < 0 ? 0f : plantSpecies[s].meanEff[PlanktonField.P_Toxic];
   }
   void PlantDeplete(float x, float z, int band, float amount)
   {
       if (plantGrazeShare <= 0f || amount <= 0f || float.IsNaN(amount) || float.IsInfinity(amount)) return;
       int cell = plankton.CellOf(x, z);
       int s = DominantSpeciesAt(cell);
       if (s < 0) return;
       var ps = plantSpecies[s];
       ps.biomass = Mathf.Max(0f, ps.biomass - amount);   // standing-stock debit, self-limiting like PlanktonField.Deplete
   }
   ```
   Run: compile only. Expected: compiles; all three log lines byte-identical to step 1 (methods exist, `plantGrazeShare==0` short-circuits, still unreferenced from the graze block).

5. **Wire the shim into the ONE plankton-graze chokepoint (additive, identity at 0).** In the plankton-grazing block (OceanColony.cs:1242–1265), fold the plant contribution into the *same* `dens`/`palat`/`Deplete` math so there is no second feeding branch. Edit the four reads:
   - Line 1242 density read becomes:
     ```csharp
     float pkDens = plankton.DensityAt(c.pos.x, c.pos.z, pband);
     float pDens  = PlantDensityAt(c.pos.x, c.pos.z, pband);     // P3: plant biomass via the shim (0 at plantGrazeShare=0)
     float dens   = pkDens + pDens;
     ```
   - Lines 1244–1245 palatability — blend the plant tough/toxic in only when plant biomass is present (weighted by the plant share so plankton-only cells are byte-identical):
     ```csharp
     float wPlant = pDens / Mathf.Max(1e-4f, pDens + pkDens);   // 0 when no plant -> identity
     float tough = Mathf.Lerp(plankton.ToughAt(c.pos.x, c.pos.z, pband), PlantToughAt(c.pos.x, c.pos.z, pband), wPlant);
     float toxic = Mathf.Lerp(plankton.ToxicAt(c.pos.x, c.pos.z, pband), PlantToxicAt(c.pos.x, c.pos.z, pband), wPlant);
     float palat = Palatability(Mathf.Clamp01(c.eff[F_Crack]), Mathf.Clamp01(c.eff[F_Detox]), tough, toxic);
     ```
     (Replace the existing `dens` and `palat` lines; reuse the `pDens`/`pkDens` computed above instead of calling `PlantDensityAt`/`DensityAt` again.)
   - Line 1265 depletion — split the realized depletion between plankton and plant by the same `wPlant` weight so total removed stock is conserved:
     ```csharp
     float dep = Mathf.Lerp(stockDep, fluxDep, kBlend);
     plankton.Deplete(c.pos.x, c.pos.z, pband, dep * (1f - wPlant));
     PlantDeplete(c.pos.x, c.pos.z, pband, dep * wPlant);   // P3: debit plant stock through the shim
     ```
   Run the live-check: with `plantGrazeShare=0`, `PlantDensityAt` returns 0 → `wPlant==0` → every `Lerp` resolves to the plankton operand and `PlantDeplete` is a no-op. Expected: `[PLANT]`/`[LIFE]`/`[TROPHY]` lines byte-identical to step 1.

6. **Commit (byte-neutral).** `git add -A && git commit -m "P3: species->grazer adapter shim over the existing graze chokepoint (plantGrazeShare=0, byte-identical)."`

7. **Ramp verify — tiny plant share, watch for boom-bust + desync.** PREREQUISITE (I3): this ramp shows NOTHING unless presence exists — set `plantRecruitGain=1f` FIRST so the seed species' `present[]`/`biomass` are populated by P2's `PlantRecruitStep` (without it `DominantSpeciesAt` returns -1 everywhere and the shim is a permanent no-op even at `plantGrazeShare>0`). THEN set `plantGrazeShare=0.05f`. Run 90 s. Expected: **`[PSPECIES]`** `bio` for the seed species draws down then recovers (no flat-line crash, no runaway — this is the plant-stock signal; C4: `[PLANT]` is plankton, not the registry); `[LIFE]` D/R guild counts (fps token stripped, C3) stay in the same band as the all-off run (no guild desync — plankton remains the authoritative base because plant biomass is *additive*); `[TROPHY]` photo guild fraction unchanged in shape. If `[PSPECIES] bio` crashes, lower `plantGrazeShare`; if it never depletes, the shim isn't wired — re-check step 5. Reset BOTH `plantGrazeShare` and `plantRecruitGain` to 0 after (P4 will exercise presence with real speciation).

8. **Perf verify + commit the ramp note (no code change needed if step 7 passed at 0.05).** Run `get_worst_cpu_frames`/`get_worst_gc_frames` over the 90 s ramp window. Expected: no new GC spikes (`DominantSpeciesAt` + `RealizedPlantBiomass` allocate nothing — pure arithmetic over the small registry; `meanEff` is a pre-existing array). Expected CPU: the per-graze registry scan is O(species) ≈ tens, negligible vs the field tick. Reset `plantGrazeShare` to its intended ship value (default `0f` to keep the branch dormant until P4 mints real plant species). `git commit -am "P3: verified plant graze shim additive + GC-free; default share 0 pending P4 speciation."`

**Verify:** In-editor 60 s run with `plantGrazeShare=0` (and `plantRecruitGain=0`): `[PLANT]` (OceanColony.cs:2631), `[LIFE]` (2564, fps token stripped per C3), and `[TROPHY]` (2599) log lines are byte-identical to the pre-P3 baseline (step 1). Then ramp `plantRecruitGain=1` + `plantGrazeShare=0.05`: the seed species' `[PSPECIES] bio` (C4 — NOT `[PLANT]`) draws down and recovers with no boom-bust flat-line, D/R guild counts in `[LIFE]` (fps stripped) stay within their pre-ramp band (no desync — plankton stays authoritative, plant biomass is additive), and `get_worst_gc_frames` shows no new allocation spikes from the per-graze registry scan (`DominantSpeciesAt`/`RealizedPlantBiomass` are alloc-free). Reset both dials to 0 after.

---

### P4: Speciation by variance bimodalisation

**Goal:** When a `PlantSpeciesState`'s top-variance axis goes bimodal, run a 2-means split on that axis, fork a daughter species at the secondary mode, freeze its archetype into the live `clusterArch` registry via dead-slot reuse, and shrink the parent's variance — so distinct plant forms become distinct, named, frozen species that HOLD over a multi-minute run.

**REDESIGN (2026-07-04) — READ FIRST; the daughter-registration substrate changed.** The `clusterArch`/`clusterName` lists + `GenerateClusterEpithet` this section froze daughters into were **extracted into the emergent `Taxonomy` class** (`_taxonomy = new Taxonomy(7, "Animalia")`, `OceanColony.cs:188`) and no longer exist — so Step 7's `clusterArch[slot] = d.formVec; clusterName[slot] = GenerateClusterEpithet(...)` freeze and Step 8's prune-hook do NOT compile as written. **The biology is unchanged** — Step 5 (`TopBimodalAxis`) and Step 7's 2-means fork over `present[]`, the var-shrink, hysteresis, and founder-share all stand on the `PlantSpeciesState` records. **Only the daughter's registration + naming moves to a Plantae taxonomy.** Principle: *same mechanism, separate kingdom* — reuse the kingdom-parameterized `Taxonomy` as a distinct `Plantae` instance (NOT the Animalia `_taxonomy`, which accumulates individual `Ent`s; NOT a bespoke plant slot/name list, which duplicates the ladder). The split (biology) stays in the registry; naming/ranking/pruning (bookkeeping, observational-only) is the taxonomy's job.

**Edits — replace the invalidated parts of Steps 7–8; everything else in P4 stands:**

1. **Add the Plantae taxonomy** beside the animal one (`OceanColony.cs:188`): `readonly Taxonomy _plantTaxonomy = new Taxonomy(7, "Plantae");`.
2. **Add a plant fingerprint** `float[] PlantGenoVec(PlantSpeciesState s)` = `s.meanEff` (P_Count) concatenated with `s.formVec` (7) — the same mean the split reads; it is the taxonomy centroid input. Reuse a member scratch buffer (no per-call GC).
3. **`PlantSpeciesState.clusterSlot` is repurposed** as the Plantae species-clade id (`taxonSpeciesId`) — a plain int, same field, new meaning (its old "index into `clusterArch`" is void). Update the P0 Shared-data-contract comment.
4. **Daughter registration** — replace Step 7's `clusterArch` freeze block (`int slot = -1; for(...clusterArch...) ... d.clusterSlot = slot; d.name = clusterName[slot];`) with:
   ```csharp
   int daughterId = _plantTaxonomy.Place(PlantGenoVec(d), parent.clusterSlot, plantSpeciesThreshold, plantGenusThreshold);
   d.clusterSlot = daughterId;                 // Plantae species-clade id (was the clusterArch slot)
   d.name        = _plantTaxonomy.BinomialOf(daughterId);
   ```
   `Place` buds a daughter clade when the shifted mean has diverged past `plantSpeciesThreshold` from the parent — which the 2-means split intends. **Calibration (note in Step 11):** set `plantSpeciesThreshold` consistent with `splitThreshold`; if the fork produces a daughter still within `plantSpeciesThreshold`, `Place` returns the parent id and no distinct species is named — tune them together.
5. **Plant census feed** — replace Step 8's "after the dead-slot prune at 2648" hook with a parallel Plantae census beside the animal `_taxonomy.EndCensus(...)` (now `OceanColony.cs:2304`): `_plantTaxonomy.BeginCensus();` then for each live `PlantSpeciesState s`, accumulate biomass-weighted — `for (int w = 0; w < Mathf.Max(1, Mathf.RoundToInt(s.biomass * plantCensusScale)); w++) _plantTaxonomy.Accumulate(s.clusterSlot, PlantGenoVec(s));` (centroid stays the mean regardless of weight; the weight makes the establishment latch track standing crop) — then `_plantTaxonomy.EndCensus(plantRankThresholds, plantMinPop);`. This recomputes centroids, **emerges plant genera/families**, and **prunes extinct plant species** (biomass→0 → count 0 → slot freed) — the same lifecycle animals get. Keep the gated split scan + `[PSPLIT]` line; use `_plantTaxonomy.LiveCount(Taxonomy.Species)` in place of the dead `clusterArch.Count` token.
6. **Naming readers** — `NamePlant` / the `[PSPECIES]` line read `_plantTaxonomy.BinomialOf(s.clusterSlot)` / `SpeciesEpithetOf(...)` instead of the dead epithet helper.
7. **Register the seed** — the P0-seed (and each P2-recruited) species is `Place`d into `_plantTaxonomy` at creation (founder, `parentSpecies = -1`) so it has a valid `clusterSlot` to bud from. The Shared-contract "`clusterSlot = -1` until P4" becomes "assigned at species birth." One `Place` call at the P0 seed / P2 recruit site.
8. **Dials** — add `plantSpeciesThreshold` (~`speciesThreshold`), `plantGenusThreshold`, `plantMinPop`, `plantCensusScale`, and a `float[] plantRankThresholds` (mirror the animal rank thresholds). All observational; the master `plantSplitGain=0` gate is unchanged.

**Determinism / byte-neutral:** no new `rng` draw — `TopBimodalAxis`/2-means use the deterministic `Hash01`; `Place`/`Accumulate`/`EndCensus` are deterministic. At `plantSplitGain=0` no fork fires, only the P0 seed carries a Plantae binomial, and the census feed is observational → `[LIFE]`/`[PLANT]` economy bytes are byte-identical (the naming readouts are additive, like `[PSPECIES]`). C4 still holds: read `[PSPECIES]`, not `[PLANT]`.

**Files:**
- **Modify** `C:/Users/cddal/game prototype/Assets/ProceduralWorld/Scripts/Life/OceanColony.cs`
  - Add P4 dials beside the existing speciation knobs near `speciesThreshold` (line 128): `splitThreshold`, `minFounderBiomass`, `splitHysteresis`, `parentVarShrink`, `plantSplitGain` (all default to the no-split identity). **Plus the redesign dials above** (`plantSpeciesThreshold`, `plantGenusThreshold`, `plantMinPop`, `plantCensusScale`, `plantRankThresholds`).
  - Add the `SplitPlantSpecies()` method and its bimodality scan to the `PlantSpeciesState` machinery introduced in P0 (the registry lives alongside `clusterArch`/`clusterName`, lines 131–132).
  - Hook the slow-cadence split scan into `Log()` (8 s timer, line 793), immediately after the existing dead-slot prune at lines 2644–2648, reusing the dead-slot-reuse pattern at lines 474–489 to freeze the daughter archetype into `clusterArch`.
  - Add a `[PSPLIT]` diagnostic log line beside `[SPECIES]` (line 2667/2670).
- **Verification artifact:** the in-editor `[PSPECIES]` registry rows (C4 — NOT `[PLANT]`, which is plankton strains) + the new `[PSPLIT]` log line over a multi-minute run, plus `get_worst_gc_frames` across the 8 s census cadence.

**Interfaces:**
- **Consumes (from P0/P2 — names per the Shared data contract):**
  - `PlantSpeciesState` record — fields used here: `BodyGenome meanGenome`, `float[] meanEff` (length `P_Count`), `float[] var` (per-axis variance vector, length == `meanEff.Length`), `float[] formVec` (frozen `BodyVecM` 7-vec), **`int[] present`** (sparse per-cell presence; iterate `ci` over `present.Length`, `present[ci] > 0` = occupied), `int clusterSlot` (its index into `clusterArch`; the canonical name — the draft's "plan"/"id" are this), `float biomass` (species standing stock from P2's trial-mean scoring), `float bornTime`, and `PlantSpeciesState Clone()`.
  - The species registry container from P0: `List<PlantSpeciesState> plantSpecies`.
  - P2's per-axis variance ODE result in `var[]` (the axis that goes bimodal); `BodyVecM(Morpho, int)` (OceanColony.cs:531) used to recompute the daughter's frozen `formVec`.
  - `clusterArch` (`List<float[]>`, line 131), `clusterName` (`List<string>`, line 132), `GenerateClusterEpithet(float[] cv, int slot)` (lines 653+), and the dead-slot scan/reuse pattern (lines 474–489).
  - **`Time.time`** (Unity's sim clock) for `bornTime` / hysteresis. **There is NO `simTime` field in `OceanColony` (C1)** — every entity already uses `Time.time` (e.g. `e.bornTime = Time.time`, `OceanColony.cs:423`), and `PlantSpeciesState.bornTime` mirrors that. Wherever a draft below says `simTime`, read `Time.time`.
- **Produces (relied on by P5/P7/P8):**
  - `int SplitPlantSpecies(PlantSpeciesState parent, int topAxis, float lowMode, float hiMode)` — forks a daughter `PlantSpeciesState`, returns the daughter's `clusterSlot` (or `-1` if no split occurred); P5 reads the resulting distinct species rows for its `T_niche` plant formFit bias, P7 caches one mesh per resulting species, P8 forks land species through this same call.
  - The daughter species' frozen `formVec` (`float[7]`) in `clusterArch[slot]` and stable name in `clusterName[slot]` — the single source of truth P7's `PlantMeshBuilder` develops from.

**Steps:**

1. **Write the failing live-check.** In the editor, open the analytics screen, run ~3 min, and read the **`[PSPECIES]`** log line (the registry readout from P2 Step 9a — C4: NOT `[PLANT]`, which is plankton strains). Expected today: `n 1`, only P2's single seed species; no daughter species ever appears even when a species spans a strong gradient. Record this as the baseline (no split machinery exists). NOTE (I3): the bimodal scan reads `present[]` — it can only ever fire when `plantRecruitGain > 0` has populated presence (P2 Step 5a); with `plantRecruitGain=0` the scan's `nObs` is always 0 and no split is even possible, so the ramp steps below ramp `plantRecruitGain` first.

2. **Run it (expected: byte-diff / log shows X).** Confirm `[PSPECIES]` shows a single (P0-seeded) species (C4 — NOT `[PLANT]`) and that `[SPECIES] live-clusters {n}` is unchanged window-to-window — no plant-driven cluster growth. This is the failing state: bimodal species never fork.

3. **Add the P4 dials (all identity defaults → byte-neutral).** Insert beside `speciesThreshold` (after OceanColony.cs:128):

```csharp
[Header("Plant speciation (P4) — byte-neutral until plantSplitGain ramps)")]
public float plantSplitGain     = 0f;     // MASTER gate: 0 = no plant split ever attempted (byte-identical)
public float splitThreshold     = 1.6f;   // bimodality coefficient a top-var axis must exceed to fork
public float minFounderBiomass  = 0.15f;  // daughter must claim >= this share of parent biomass or no split
public float splitHysteresis    = 8f;     // min seconds a species must exist before it can split again
public float parentVarShrink    = 0.5f;   // multiply parent's split-axis var by this after a fork
```

4. **Run again (expected: passes step-3 byte check).** With `plantSplitGain == 0`, build and run; confirm `[PLANT]`, `[LIFE]`, `[SPECIES]` are byte-identical to step 2 (nothing reads the dials yet). Commit.
   - Commit message: `Plant speciation P4: byte-neutral dials (plantSplitGain=0). No behavior.`

5. **Write the bimodality scan (pure read, no fork yet).** Add a helper that finds the most-bimodal axis of a species' realized distribution. It samples each occupied cell's realized value `mean[axis] + hash(cell,clusterSlot)·√var[axis]` (the P0/P2 reconstruction) and computes a dip/bimodality coefficient. Add to OceanColony.cs:

```csharp
// P4: returns the index of the species' most-bimodal genome/eff axis and writes its bimodality
// coefficient; -1 if none exceeds splitThreshold. Pure read over the sparse present[] cells.
int TopBimodalAxis(PlantSpeciesState s, out float coeff, out float lowMode, out float hiMode)
{
    coeff = 0f; lowMode = hiMode = 0f; int best = -1;
    int axes = s.var.Length;
    for (int a = 0; a < axes; a++)
    {
        if (s.var[a] <= 1e-5f) continue;                       // a collapsed axis can't be bimodal
        // Skew-corrected kurtosis dip on the realized cloud: low kurtosis + high var => two modes.
        double m = s.meanEff[a], sd = System.Math.Sqrt(s.var[a]);
        double m2 = 0, m4 = 0; int nObs = 0;
        for (int ci = 0; ci < s.present.Length; ci++)
        {
            if (s.present[ci] <= 0) continue;
            double v = m + Hash01(ci, s.clusterSlot, a) * sd;     // realized = mean + hash·√var
            double d = v - m; m2 += d * d; m4 += d * d * d * d; nObs++;
        }
        if (nObs < 4) continue;
        m2 /= nObs; m4 /= nObs;
        double kurt = m4 / System.Math.Max(m2 * m2, 1e-9);        // gaussian ~3; bimodal < 3
        double bimod = (3.0 - kurt) * (s.var[a] / Mathf.Max(varFloor, 1e-4f)); // dip × spread
        if (bimod > coeff) { coeff = (float)bimod; best = a; lowMode = (float)(m - sd); hiMode = (float)(m + sd); }
    }
    return (coeff >= splitThreshold) ? best : -1;
}
```
   (`s.meanEff[a]` is the axis mean; `varFloor` is the P2 clamp constant; `Hash01(cell,clusterSlot,axis)` is the same deterministic reconstruction P2/P3 use — if not yet present, add the deterministic `Hash01` helper here, NOT new state.)

6. **Run (expected: still byte-identical).** Build; `TopBimodalAxis` is defined but uncalled. Confirm `[PLANT]`/`[SPECIES]` unchanged. Commit.
   - Commit message: `Plant speciation P4: bimodal-axis scan (uncalled, byte-neutral).`

7. **Write the 2-means split (the fork, gated behind plantSplitGain).** Add the method that forks the daughter, freezing its archetype via the live dead-slot-reuse pattern (mirrors OceanColony.cs:474–489):

```csharp
// P4: 2-means split on topAxis -> fork a daughter PlantSpeciesState at the secondary mode,
// freeze its formVec into clusterArch (dead-slot reuse), shrink the parent's split-axis var.
// Returns the daughter clusterSlot, or -1 if the founder share is too small (no split).
int SplitPlantSpecies(PlantSpeciesState parent, int topAxis, float lowMode, float hiMode)
{
    // 2-means: assign each occupied cell's realized split-axis value to the nearer mode.
    double m = parent.meanEff[topAxis], sd = System.Math.Sqrt(parent.var[topAxis]);
    float bDaughter = 0f, bParent = 0f; int nD = 0;
    for (int ci = 0; ci < parent.present.Length; ci++)
    {
        if (parent.present[ci] <= 0) continue;
        double v = m + Hash01(ci, parent.clusterSlot, topAxis) * sd;
        if (System.Math.Abs(v - hiMode) < System.Math.Abs(v - lowMode)) { bDaughter += parent.present[ci]; nD++; }
        else bParent += parent.present[ci];
    }
    float share = bDaughter / Mathf.Max(bDaughter + bParent, 1e-4f);
    if (share < minFounderBiomass || nD < 2) return -1;          // founder too small -> no over-split

    // Daughter = parent clone with its split-axis mean shifted to the secondary mode.
    var d = parent.Clone();                                       // PlantSpeciesState.Clone() from P0
    d.meanEff[topAxis] = Mathf.Clamp01(hiMode);                   // shift only the bimodal axis
    for (int a = 0; a < d.var.Length; a++) d.var[a] = parent.var[a] * parentVarShrink;
    d.bornTime = Time.time;                                       // C1: Time.time is the sim clock (NO simTime field exists)
    d.formVec = BodyVecM(d.meanGenome.Measure(), d.meanGenome.PartCount());   // I6: real built-part count, not 1 (BodyVecM[0] = parts/8)

    // Freeze the daughter archetype into clusterArch via dead-slot reuse (same as line 474-489).
    int slot = -1;
    for (int k = 0; k < clusterArch.Count; k++) { if (clusterArch[k] == null) { slot = k; break; } }
    if (slot >= 0) { clusterArch[slot] = d.formVec; clusterName[slot] = GenerateClusterEpithet(d.formVec, slot); }
    else { slot = clusterArch.Count; clusterArch.Add(d.formVec); clusterName.Add(GenerateClusterEpithet(d.formVec, slot)); }
    d.clusterSlot = slot;
    d.name = clusterName[slot];

    // Shrink the PARENT's split-axis var (it keeps the low mode) + register the daughter.
    parent.var[topAxis] *= parentVarShrink;
    parent.meanEff[topAxis] = Mathf.Clamp01(lowMode);
    plantSpecies.Add(d);
    return slot;
}
```
   (`PlantSpeciesState.Clone()` is the P0 method; `BodyVecM` is OceanColony.cs:531; `GenerateClusterEpithet` is the live OceanColony.cs:653 helper; **the sim clock is `Time.time`, NOT `simTime` (C1)**; the daughter's `parts` arg is `d.meanGenome.PartCount()` (BodyGraph.cs:175), NOT `1` — `BodyVecM`'s first component is `parts/8f` (I6), so a placeholder `1` mis-clusters and mis-names a multi-part plant. The split-axis mean lives in `meanEff[topAxis]` per the Shared data contract — there is no separate `SpeciesAxisMean`/`SetSpeciesAxisMean` API; if the bimodal axis you split on is a *genome* scalar rather than an `eff` allele, shift the corresponding `meanGenome` field instead and re-`Measure()` for `formVec`.)

8. **Hook the split scan into the 8 s `Log()` cadence (after the dead-slot prune).** Immediately after the existing extinct-slot prune (OceanColony.cs:2648, inside the `logBins && binQ.valid` block), add the gated scan + a `[PSPLIT]` line:

```csharp
// P4: scan plant species for a bimodal top-var axis and fork (gated; no-op at plantSplitGain==0).
int psplits = 0;
if (plantSplitGain > 0f && plantSpecies != null)
{
    int speciesNow = plantSpecies.Count;                          // snapshot: don't scan daughters this pass
    for (int si = 0; si < speciesNow; si++)
    {
        var s = plantSpecies[si];
        if (Time.time - s.bornTime < splitHysteresis) continue;   // hysteresis: too young to fork (C1: Time.time, no simTime)
        if (s.biomass < minFounderBiomass) continue;              // too sparse to fork
        int ax = TopBimodalAxis(s, out float coeff, out float lo, out float hi);
        if (ax < 0) continue;
        int slot = SplitPlantSpecies(s, ax, lo, hi);
        if (slot >= 0) { s.bornTime = Time.time; psplits++; }     // reset parent hysteresis after a fork (C1: Time.time)
    }
}
Debug.Log($"[PSPLIT] gain {plantSplitGain:F2} species {(plantSpecies != null ? plantSpecies.Count : 0)} splits {psplits} slots {clusterArch.Count}");
```

9. **Run (expected: still byte-identical at gain=0).** Build; with `plantSplitGain == 0` the scan is skipped and only the `[PSPLIT] gain 0.00 ... splits 0` line is new. Confirm `[PLANT]`/`[LIFE]`/`[SPECIES]` byte-identical to step 4. Commit.
   - Commit message: `Plant speciation P4: 2-means fork + [PSPLIT] log, gated at plantSplitGain=0 (byte-neutral).`

10. **Ramp `plantSplitGain` to 1 and watch one fork.** PREREQUISITE (I3): ramp `plantRecruitGain = 1f` AND `varInflate = 0.05f`/`varShrink = 0.1f` (so presence exists AND an axis can accumulate the variance the bimodal scan needs) BEFORE setting `plantSplitGain = 1f`. Without presence the scan's `nObs < 4` is always true and no split ever fires (the failure mode I3 warns of). Run ~2 min. Expected: `[PSPLIT] splits {n>0}` fires for a gradient-spanning species, **`[PSPECIES]`** grows from `n 1` to several distinct named species (C4 — NOT `[PLANT]`), and `[SPECIES] live-clusters` rises by the number of forks (daughters occupy fresh `clusterArch` slots). Confirm no per-frame fork (splits only print on the 8 s cadence).

11. **Verify HOLD + no over-split spam over a multi-minute run.** Continue to ~5 min. Expected: species count stabilizes (each daughter HOLDS — present in `[PSPECIES]` window after window, C4 — rather than churning); `[PSPLIT] splits` drops to ~0 once the morphospace is partitioned (`splitHysteresis` + `minFounderBiomass` + `parentVarShrink` damp re-splitting); `[SPECIES] live-clusters` is steady, NOT monotonically climbing. If splits never stop, raise `splitThreshold` / `minFounderBiomass`; if no split ever fires, lower `splitThreshold`. Reset `plantRecruitGain`/`varInflate`/`varShrink`/`plantSplitGain` to their byte-neutral defaults before committing the SCENE (the tuned threshold constants stay, the gains ship at 0). Commit the tuned defaults.
    - Commit message: `Plant speciation P4: tune split threshold/founder/hysteresis — species hold, no over-split.`

12. **Confirm no perf regression on the split cadence.** Run `get_worst_gc_frames` and `get_worst_cpu_frames` across the 8 s census window with `plantSplitGain = 1`. Expected: the split scan (O(species × occupied-cells), tens × sparse) and the daughter `Measure()`/`BodyVecM` add no new GC spike vs the gain=0 baseline (the scan reuses the existing dead-slot machinery and allocates only at an actual fork). If a spike appears, confirm `Measure()` runs once per fork (not per cell) and the realized-value loop allocates nothing.

**Verify:** Over a multi-minute editor run with `plantRecruitGain=1` + `varInflate`/`varShrink` on + `plantSplitGain = 1` (I3): **`[PSPECIES]`** (C4 — NOT `[PLANT]`) shows multiple distinct named plant species that persist across successive 8 s windows (HOLD, not flicker); `[PSPLIT]` shows splits firing then settling to ~0; `[SPECIES] live-clusters` rises by the fork count then plateaus (no monotonic climb = no over-split spam, no return to a single mean = no collapse); `[LIFE]` D/R guild rows (fps token stripped, C3) are unaffected (plant speciation is isolated from the animal census); and `get_worst_gc_frames`/`get_worst_cpu_frames` over the 8 s split cadence are unchanged from the all-gains-0 baseline.

---

### P5: T_niche plant optima + formFit repro bias

**Goal:** Add exogenously-anchored plant niche rows to `T_niche` and route plant-trophy creatures through the existing mean-normalized `formFit` repro bias, so each plant niche (broad-surface filterer, deep-shade, structure-mat, succulent, carnivore-trap) is selected toward a fixed morphospace optimum — defaulting to a byte-identical no-op (`formSelectionStrength=0`) until ramped.

**Files:**
- **Modify** `C:/Users/cddal/game prototype/Assets/ProceduralWorld/Scripts/Life/OceanColony.cs`
  - `T_niche` **field declaration is `OceanColony.cs:194** (`float[,] T_niche;`); the **allocation is `OceanColony.cs:330`** (`T_niche = new float[6, 4];`) with the 6 animal anchors initialized at lines 331–~344 (I2). Grow the ALLOCATION at line 330 `new float[6,4]` → `new float[11,4]` and add 5 plant rows AFTER the existing animal anchors. The existing animal anchors fill rows 0–5 in `troph*2 + carnBand` order; the new `PlantNicheRow` returns 6–10, so verify the new rows do not collide with 0–5. `MorphoDistance(Ent c, int nicheRow)` needs no change (it indexes whatever row it is handed).
  - `MorphoDistance(Ent c, int nicheRow)` (lines 686–693): unchanged signature; only the row count it indexes grows.
  - `nicheRow13` computation in the repro gate (line 1412): replace the fixed `troph*2 + carnBand` map with a `PlantNicheRow(c)` dispatch that routes plant creatures to the new rows.
  - Add helper `int PlantNicheRow(Ent c)` near `MorphoDistance` (after line 693).
- **Modify** `C:/Users/cddal/game prototype/Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` inspector field block (near `formSelectionStrength` at line 100): no value change — it stays default `0`. (Listed so the operator confirms the byte-neutral default is intact.)
- **Verification artifact:** an operator runbook captured as in-sim `[LIFE]` / `[PLANT]` / `[BINS]` / `[CHURN]` log byte-diffs + `get_worst_cpu_frames` / `get_worst_gc_frames` captures, recorded in the PR description (no separate file — this project has no unit tests).

**Interfaces:**
- **Consumes (from earlier phases):**
  - `Ent.troph` : `int` (P0/P0b; `0=photo,1=chemo,2=detritus`, cached in `ResetEnt` line 415).
  - `Ent.genome.sessility` : `float` ∈ [0,1] (P1, BodyGraph.cs trailing scalar).
  - `Ent.carnivory` : `float` ∈ [0,1] (existing).
  - `Ent.fineness, Ent.bulk, Ent.area, Ent.propArea, Ent.asymmetry` : `float` form cache (existing, set in `ResetEnt`).
  - `float[,] T_niche` — field DECLARATION at `OceanColony.cs:194`, ALLOCATION (`new float[6,4]`) at `OceanColony.cs:330` (I2: 194 is the decl, 330 is the alloc; the draft's "line 192/330" mis-cited the declaration).
  - `float MorphoDistance(Ent c, int nicheRow)` (existing, line 686).
  - `float formSelectionStrength` (existing, line 100, default 0), `float sigma` (line 101), `float meanRawFit` (line 150), `int[] nichePop`, `float nicheRecoveryFloor` (line 103).
- **Produces (later phases rely on):**
  - `int PlantNicheRow(Ent c)` — returns the `T_niche` row index for a creature, mapping plant-trophy/sessility/carnivory combinations to rows 6–10 and falling back to the existing `troph*2+carnBand` for motile animals. P6 (carnivorous plants) reuses this so a sessile carnivore maps to the carnivore-trap row, and P4/P8 speciation read the same row anchors. Signature: `int PlantNicheRow(Ent c)`.
  - The 5 new fixed `T_niche` anchor rows (indices 6–10) as documented in code comments — the stable morphospace targets P4 split-detection and P7 mesh-LOD clustering verify against.

---

**Steps:**

1. **Write the failing live-check (baseline byte-snapshot).** With the sim running on `trait-architecture`, capture 3 consecutive `[LIFE]` and `[PLANT]` log lines and the `[BINS]`/`[CHURN]` lines (8 s cadence) via `mcp__coplay-mcp__get_unity_logs`. Save them as the "before" reference. Expected now: these are the unmodified-build values; this is the target the entire phase must reproduce at `formSelectionStrength=0`.

2. **Run it (confirm byte-neutral target).** Re-read the same log lines ~8 s later and confirm `[LIFE]` D/R counts and `[BINS] archetypes` are stable run-to-run within normal sim drift. Expected: a clean reference window with no edits applied yet.

3. **Implement the minimal change — grow `T_niche` from 6 to 11 rows.** Edit OceanColony.cs line 330:
   ```csharp
   T_niche  = new float[11, 4];   // 6 animal niches (troph 0-2 × carnBand 0-1) + 5 plant niches (rows 6-10), 4-component FormVec {fineness, bulk/area, propArea, asymmetry}
   ```
   This is byte-neutral on its own: rows 6–10 are zero-initialized and nothing reads them yet (the repro gate still computes `nicheRow13 = troph*2 + carnBand` ∈ [0,5]).

4. **Run again (expected: passes).** Recompile via `mcp__coplay-mcp__check_compile_errors`; let the sim run 16 s. Expected: `[LIFE]`/`[PLANT]`/`[BINS]`/`[CHURN]` match the Step-1 reference window (only rows 0–5 are ever indexed). `get_worst_gc_frames`: no new allocation (the array is one heap object, grown by 5 rows once at boot).

5. **Implement — add the 5 exogenous plant anchor rows.** Insert after line 344 (after the existing 6 animal-niche anchors), keeping the same FormVec `{fineness, bulk/area, propArea, asymmetry}` convention:
   ```csharp
   // --- Plant niches (rows 6-10): exogenously anchored to actual fitness terms, NOT survivor mean. ---
   // Row 6 broad-surface filterer (kelp blade): max area => low bulk/area, low fineness, near-zero propArea, symmetric.
   T_niche[6, 0] = 1.5f; T_niche[6, 1] = 0.15f; T_niche[6, 2] = 0.02f; T_niche[6, 3] = 0.05f;
   // Row 7 deep-shade efficient: slender low-area, modest bulk, no propulsion, symmetric (light-starved economizer).
   T_niche[7, 0] = 3.0f; T_niche[7, 1] = 0.25f; T_niche[7, 2] = 0.02f; T_niche[7, 3] = 0.05f;
   // Row 8 structure-mat / holdfast (turf): compact, dense, broad, rooted (high bulk/area, very low propArea).
   T_niche[8, 0] = 1.2f; T_niche[8, 1] = 1.0f;  T_niche[8, 2] = 0.02f; T_niche[8, 3] = 0.1f;
   // Row 9 succulent storage: high-bulk low-area Segment, stout (max bulk/area, low fineness).
   T_niche[9, 0] = 1.5f; T_niche[9, 1] = 1.4f;  T_niche[9, 2] = 0.02f; T_niche[9, 3] = 0.1f;
   // Row 10 sit-and-wait carnivore-trap: asymmetric gape arrangement, broad surface, rooted (high asymmetry, low propArea).
   T_niche[10, 0] = 2.0f; T_niche[10, 1] = 0.4f; T_niche[10, 2] = 0.02f; T_niche[10, 3] = 0.35f;
   ```
   Still byte-neutral: no caller indexes rows 6–10 yet.

6. **Run again (expected: still byte-identical).** Recompile, run 16 s. Expected: Step-1 reference window reproduced exactly (anchors written but unread). `get_worst_cpu_frames`: no change in `ScanPopulation`/repro-gate cost (the gate still maps to rows 0–5).

7. **Implement — add the `PlantNicheRow(Ent c)` dispatch helper.** Insert after `MorphoDistance` (after line 693). It returns the existing animal row for motile/non-plant creatures (preserving byte-identity for them) and a plant row only for sessile photo-trophy bodies:
   ```csharp
   // P5: map a creature to its T_niche row. Animals (low sessility) keep the existing troph*2+carnBand map (rows 0-5).
   // Sessile photo-trophs (plants) route to the exogenous plant rows 6-10 by form, anchored to real fitness terms.
   int PlantNicheRow(Ent c)
   {
       // Plant gate: rooted (high sessility) AND photo-trophy. plantNicheSessile defaults to 1.01 => gate never fires
       // (byte-identical) until the dial is lowered to ramp plant selection in.
       if (c.troph == 0 && c.genome.sessility >= plantNicheSessile)
       {
           if (c.carnivory > 0.01f) return 10;                         // sit-and-wait carnivore-trap
           float ba = c.bulk / Mathf.Max(c.area, 1e-3f);
           if (ba >= 1.1f)            return 9;                        // succulent storage (very high bulk/area)
           if (ba >= 0.6f)            return 8;                        // structure-mat / holdfast turf
           if (c.fineness >= 2.5f)    return 7;                        // deep-shade slender economizer
           return 6;                                                  // broad-surface filterer (default plant)
       }
       int carnBand = c.carnivory > 0.5f ? 1 : 0;
       return c.troph * 2 + carnBand;                                  // existing animal map, unchanged
   }
   ```
   Add the gate dial beside `formSelectionStrength` (near line 100), defaulting so the plant branch can never fire (`sessility ∈ [0,1]`, so `>= 1.01` is always false):
   ```csharp
   [Tooltip("P5: min sessility for a photo-troph to be scored against plant T_niche rows. Default 1.01 = gate never fires (byte-identical). Lower toward ~0.6 to ramp plant niche selection.")]
   public float plantNicheSessile = 1.01f;
   ```

8. **Wire the helper into the repro gate.** Replace OceanColony.cs line 1412:
   ```csharp
   int nicheRow13 = troph13 * 2 + carnBand13;
   ```
   with:
   ```csharp
   int nicheRow13 = PlantNicheRow(c);   // P5: animals -> rows 0-5 (unchanged); sessile photo-trophs -> plant rows 6-10 (gated, default off)
   ```
   At default `plantNicheSessile = 1.01f` this returns exactly `troph*2+carnBand` for every creature (no sessility ever clears 1.01), so `misfit13`, `raw_i13`, `meanRawFit`, and `chance` are bit-for-bit unchanged. `carnBand13` is now used only inside `PlantNicheRow`; leave its declaration (line 1411) in place — it is still read by the fallback path, so no unused-variable warning.

9. **Run again (expected: byte-identical at defaults).** Recompile (`check_compile_errors` clean), run 16 s. Expected: Step-1 `[LIFE]`/`[PLANT]`/`[BINS]`/`[CHURN]` reference window reproduced exactly, because (a) `formSelectionStrength=0` makes `formFit13 = Lerp(1, *, 0) = 1` (line 1427), and (b) `plantNicheSessile=1.01` makes `PlantNicheRow` identical to the old map. `get_worst_cpu_frames`: repro gate cost unchanged (helper is a few comparisons, no alloc). `get_worst_gc_frames`: zero new GC.

10. **Commit the byte-neutral scaffold.**
    ```
    git commit -am "P5: plant T_niche rows (6-10) + PlantNicheRow dispatch; gated off (plantNicheSessile=1.01) -> byte-identical."
    ```

11. **Write the ramp live-check (selection actually engages).** Set `plantNicheSessile = 0.6f` AND `formSelectionStrength = 0.3f` via the inspector (or `mcp__coplay-mcp__set_property`). Capture `[BINS]`/`[CHURN]`/`[SPECIES]` over a 2-minute run. Expected (this is the check that fails before the ramp and passes after): with the dials up, sessile photo-trophs are now scored against plant rows; `[CHURN] inherited %` stays high (lineages don't thrash species), and `[BINS] archetypes` shows multiple co-existing plant clusters that persist across the run rather than collapsing to one.

12. **Run it — verify niches HOLD multi-minute.** Over the 2-minute ramped run, confirm via `[BINS] archetypes` / `[SPECIES] live-clusters` that ≥3 distinct plant-form clusters are present at minute 0:30 and still present at minute 2:00 (each plant niche holds, not a one-shot appearance). Expected: stable cluster count, no extinction cascade in `[LIFE]` D/R, no over-split spam in `[SPECIES]`.

13. **Verify total birth rate is unchanged by the term.** Compare `bornSince`/`bornTotal`-derived birth cadence (read from the `[METRICS]` 8 s line) between the `formSelectionStrength=0` run (Step 9) and the `formSelectionStrength=0.3` run (Step 12). Expected: aggregate birth rate within normal sim variance — `formFit13` is mean-normalized (`raw_i13 / meanRawFit`, line 1426), so it redistributes WHO reproduces across niches without changing the total count. If total birth rate shifts materially, `meanRawFit` is not tracking the new rows correctly — investigate before proceeding.

14. **Perf gate.** During the ramped run, capture `get_worst_cpu_frames` and `get_worst_gc_frames`. Expected: no new GC spikes (the repro gate and `PlantNicheRow` allocate nothing; `T_niche` grew once at boot), and no measurable CPU regression in the FixedUpdate repro pass.

15. **Restore defaults and commit the ramp record.** Set `plantNicheSessile` and `formSelectionStrength` back to their byte-neutral defaults (`1.01`, `0`) so the committed scene stays byte-identical to pre-P5; record the ramped-run findings (niches HOLD, birth rate unchanged, perf clean) in the PR body.
    ```
    git commit -am "P5: restore plant-niche dials to byte-neutral defaults; ramp verified (niches hold, birth rate flat, GC clean)."
    ```

**Verify:** In-sim, with `plantNicheSessile=1.01` + `formSelectionStrength=0`, the `[LIFE]`/`[PLANT]`/`[BINS]`/`[CHURN]` 8 s log lines are byte-identical to the pre-P5 reference window (Step 1), and `get_worst_gc_frames` shows zero new allocation. With the dials ramped (`plantNicheSessile=0.6`, `formSelectionStrength=0.3`), a 2-minute run shows ≥3 distinct plant-form clusters in `[BINS] archetypes` / `[SPECIES] live-clusters` present at both 0:30 and 2:00 (niches HOLD), `[CHURN] inherited %` stays high (no species thrash), the aggregate `[METRICS]` birth rate matches the strength=0 run within sim variance (mean-normalized term redistributes but doesn't inflate births), and `get_worst_cpu_frames`/`get_worst_gc_frames` show no regression.

---

### P6: Carnivorous plants (carnPlantGain from 0)

**Goal:** Let a sessile, mouthed phototroph (`sessility > 0` + `carnivory > 0`) feed through the existing `preyMass` hunt path using a trap-aperture term (`gape · carnivory`, no chase/agility acuity), gated behind `carnPlantGain` (default 0 = byte-identical), so sit-and-wait carnivores appear only in poor, prey-dense niches.

**Files:**
- **Modify** `C:/Users/cddal/game prototype/Assets/ProceduralWorld/Scripts/Life/OceanColony.cs`
  - Inspector dial declaration near `carnUpkeep` (OceanColony.cs:54) — add `carnPlantGain`.
  - HUNT block `huntStr` (OceanColony.cs:1310) — branch sessile traps to the gape term.
  - `[TROPHY]` / `[LIFE]` log line (OceanColony.cs:2599 / 2564) — append a sessile-carnivore observation count (OBSERVATION-ONLY).
- **Consumes (already present from earlier phases)** `C:/Users/cddal/game prototype/Assets/ProceduralWorld/Scripts/Life/BodyGraph.cs` — `BodyGenome.sessility` (P1, BodyGraph.cs:61 append), `EnsureMouth` sessility gate (P0b/P1, BodyGraph.cs:165), `Morpho.intake` mouth gape (BodyGraph.cs:45).
- **Verification artifact:** in-sim `[TROPHY]` + `[LIFE]` 8 s log byte-diff (carnPlantGain=0) and the new `sCarn` count after ramp; `preyMass` stability watched via `[CAP]` intake; `get_worst_cpu_frames`/`get_worst_gc_frames` (no new per-tick alloc).

**Interfaces:**
- **Consumes:**
  - `BodyGenome.sessility : float` (BodyGraph.cs:61) — the evolved sessility gene from P1.
  - `Morpho.intake : float` (BodyGraph.cs:45) — total Intake-port area = trap gape; cached at birth as `Ent.mouth` (OceanColony.cs ResetEnt:437-ish, `e.mouth`).
  - `Ent.carnivory : float`, `Ent.mouth : float`, `Ent.genome : BodyGenome` (OceanColony.cs:218–238).
  - `preyMass : float[]` (OceanColony.cs:251), `cCell : int`, `cAcuity : float` (OceanColony.cs:1226), `predGain` (OceanColony.cs:49), `huntAgility`, `c.agility`, `cDt` — all live in the HUNT block scope already.
  - `carnUpkeep : float` (OceanColony.cs:54) — squared carn cost at OceanColony.cs:1336, applied unconditionally; no change needed.
- **Produces (later phases rely on):**
  - `public float carnPlantGain` — new inspector dial, default `0f`; the single ramp knob for sit-and-wait plant predation. P7 (`PlantScatter`) reads sessile-carnivore species to draw trap-cup `Surface`+gape geometry; P8 may bias intertidal carnivore-trap niches.
  - No new method signatures; the trap routes through the existing `preyMass[cCell] -= bite` chokepoint (OceanColony.cs:1329) so all downstream prey accounting is unchanged.

**Steps:**

1. **Write the failing live-check (byte-baseline capture).** In the editor, run the sim ~30 s with the analytics screen closed. Copy the `[LIFE]` (OceanColony.cs:2564) and `[TROPHY]` (OceanColony.cs:2599) 8 s log lines into a scratch file. Expected now: no sessile-carnivore field exists, so there is nothing to diff against yet — this is the pre-change baseline the gain=0 build must reproduce byte-for-byte.

2. **Run `get_worst_cpu_frames` / `get_worst_gc_frames` (perf baseline).** Capture the worst-frame numbers for the same 30 s window. Expected: a baseline to compare the post-implement build against (the HUNT block must add zero per-tick allocation).

3. **Add the dial (byte-neutral, default 0).** Beside `carnUpkeep` (OceanColony.cs:54), add the gate knob — defaulting to 0 makes every following branch inert and the build byte-identical to today:
   ```csharp
   public float carnUpkeep = 0.6f;   // hunting apparatus + activity cost
   public float carnPlantGain = 0f;  // P6: sit-and-wait plant trap strength = gape*carnivory (0 = no plant predation, byte-identical)
   ```

4. **Run again, confirm byte-identical.** Rebuild and run 30 s. Expected: `[LIFE]` + `[TROPHY]` lines match step 1 byte-for-byte (the dial is declared but read nowhere yet); `get_worst_*` unchanged vs step 2.

5. **Branch the HUNT `huntStr` for sessile traps (the only behavioral change, still gain-gated 0).** At OceanColony.cs:1310, the motile predator computes `huntStr = cAcuity + huntAgility * c.agility`. Replace that single line with a sessility-weighted blend between the motile acuity term and the trap-gape term. A trap's strength is `gape · carnivory` (no chase, no agility); a free-swimmer keeps `cAcuity`. `carnPlantGain=0` zeroes the trap contribution → byte-identical:
   ```csharp
   // P6: sit-and-wait carnivory. A sessile body (high genome.sessility) traps rather than chases:
   //   trapStr = carnPlantGain * gape(mouth) * carnivory  -- NO agility/acuity term (rooted, can't pursue).
   //   carnUpkeep^2 still taxes it downstream (line 1336, unchanged). carnPlantGain=0 -> trap=0 -> identity.
   float sess     = Mathf.Clamp01(c.genome.sessility);
   float motileStr = cAcuity + huntAgility * c.agility;                 // unchanged motile predator path
   float trapStr   = carnPlantGain * c.mouth * c.carnivory;             // gape * carnivory, no chase
   float huntStr   = Mathf.Lerp(motileStr, trapStr, sess);             // sess=0 -> motileStr (today); sess=1 -> trapStr
   ```
   The entry guard at OceanColony.cs:1307 (`c.carnivory > 0.01f`) already admits any mouthed carnivore — sessile included — with no structural change. The `avail / (avail + 4f)` type-II saturation (OceanColony.cs:1311) is untouched, so a rooted trapper cannot over-drain its cell. The `preyMass[cCell] = Mathf.Max(0f, avail - bite)` decrement (OceanColony.cs:1329) is the same chokepoint.

6. **Run again, confirm still byte-identical at gain=0.** Rebuild, run 30 s. Expected: with `carnPlantGain=0`, `trapStr=0` and `Lerp(motileStr, 0, sess)` differs from today for any `sess>0` creature — so verify the population has no sessile carnivores yet (sessility is itself ramped from 0 in P1; if P1's `sessileFromGene` is still 0 the gene is inert and `sess≈0` for all). Confirm `[LIFE]` + `[TROPHY]` match step 1 byte-for-byte. If P1 sessility is live and non-zero, instead confirm the diff is confined to creatures with `carnivory>0.01 && sessility>0` (none expected to survive selection yet) and that D/R counts hold.

7. **Commit the inert gate.**
   ```
   git add Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
   git commit -m "P6: carnivorous-plant trap path (carnPlantGain, default 0). Sessile bodies route preyMass hunt through gape*carnivory instead of chase-acuity; carnPlantGain=0 keeps it byte-identical to the motile-only path."
   ```

8. **Add the OBSERVATION-ONLY sessile-carnivore counter (no selection effect).** In `ScanPopulation()` (OceanColony.cs:1981) where the per-guild loop already reads `c.carnivory` and `c.troph`, accumulate a count of trap-feeders so the log can show ramp effects. Add a field near the other analytics counters and one increment inside the existing O(N) loop (no new pass):
   ```csharp
   int sCarnCt = 0;   // P6 observation: sessile (genome.sessility>0.5) carnivores (carnivory>0.5)
   // ... inside the existing for-loop over pop:
   if (c.carnivory > 0.5f && c.genome.sessility > 0.5f) sCarnCt++;
   ```
   Stash it into the analytics snapshot the `[TROPHY]` line reads. This is read by no selection math.

9. **Append the counter to the `[TROPHY]` log line.** At OceanColony.cs:2599, extend the format string with the new count so a ramp is visible in the 8 s log:
   ```csharp
   // ... existing [TROPHY] fields ... + " sCarn " + sCarnCt
   ```
   Expected at gain=0 / sessility=0: `sCarn 0` every line (no behavior change beyond the added token).

10. **Run again, confirm the only diff is the appended token.** Rebuild, run 30 s. Expected: `[LIFE]` byte-identical to step 1; `[TROPHY]` identical except the trailing ` sCarn 0`. `get_worst_*` unchanged (a single int increment in an existing loop, zero alloc).

11. **Commit the observation counter.**
    ```
    git add Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
    git commit -m "P6: observation-only sCarn counter in [TROPHY] (sessile carnivores). Read by no selection math; sCarn 0 until carnPlantGain + sessility are both ramped."
    ```

12. **Ramp `carnPlantGain` tiny and watch ignition.** Set `carnPlantGain = 0.05f` in the inspector (leave it small — `carnUpkeep`'s squared cost should make traps pay off only in poor, prey-dense cells). Run 3–5 min. Expected: `[TROPHY]` `sCarn` rises above 0 only modestly; sessile carnivores appear preferentially where plankton/light productivity is low and `preyMass` (motile biomass) is locally high — not everywhere. `[CAP]` per-guild intake shows no carnivore intake spike.

13. **Confirm `preyMass` stability (no over-drain) and economy hold.** Over the same run, watch `[LIFE]` D/R counts and `[CAP]` hunt intake. Expected: the `avail/(avail+4)` saturation bounds each trap's bite, so no cell collapses to `preyMass=0` cascade; D and R guilds do not desync or boom-bust. If `sCarn` runs away or D collapses, lower `carnPlantGain` (ramp UP only when stable, never down past the stable point) — do not touch other dials.

14. **Re-run `get_worst_cpu_frames` / `get_worst_gc_frames` post-ramp.** Expected: worst-frame CPU/GC within noise of the step 2 baseline (the trap path reuses the existing HUNT block, adds only scalar math, zero allocation). If a spike appears, it is not from P6 — investigate the field tick / HUD per the perf-gotchas memo, not this change.

**Verify:** With `carnPlantGain=0` (and/or P1 sessility inert), the 8 s `[LIFE]` line is byte-identical to the pre-change baseline and `[TROPHY]` differs only by the appended ` sCarn 0` token (step 10). After ramping `carnPlantGain` to ~0.05, `[TROPHY] sCarn` rises above 0 only in poor, high-prey niches (not globally), `[CAP]` hunt intake shows no spike, the `avail/(avail+4)` saturation keeps `preyMass` from collapsing, and `[LIFE]` D/R counts hold over a 3–5 min run with no boom-bust; `get_worst_cpu_frames`/`get_worst_gc_frames` stay within noise of baseline (no new per-tick allocation).

---

### P7: PlantScatter + PlantMeshBuilder embodiment

**Goal:** Render the data-tier plant species as real standing geometry — GPU-instanced bodies developed from each species' `meanGenome` jittered to its variance via the SHARED `Develop` walker, near-mesh + far-impostor LOD, zero per-plant GameObjects/colliders/physics — byte-neutral until `plantScatterEnabled` is flipped on.

**Files:**
- **Create** `Assets/ProceduralWorld/Scripts/Life/PlantMeshBuilder.cs` — static loft: walks the same `PartGene` tree as `CreatureBuilder.Develop`, bakes ONE non-skinned `Mesh` per (species, LOD) into shared scratch lists (no per-call GC), returns the baked mesh + its world AABB extent.
- **Create** `Assets/ProceduralWorld/Scripts/Life/PlantScatter.cs` — `MonoBehaviour` visualizer; reads the P0 `PlantSpeciesState` registry + sparse `present[cell]`, builds per-(species,LOD) instance matrix batches each frame within `viewer` range, draws via `Graphics.RenderMeshInstanced`. Holds the mesh cache and the 8 s re-develop trigger.
- **Modify** `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — at the species registry (P0 site) expose a read accessor **`IReadOnlyList<PlantSpeciesState> PlantSpeciesStates`** (NOT `PlantSpecies` — that name is already the plankton-census type `class PlantSpecies` at `OceanColony.cs:2852`; a member with the same name as a nested type is a CS0102 error, C5) and a `int PlantMeanStamp` bumped on the ~8 s `Log()` cadence (near line 793 timer / line 2630 `[PLANT]` block); add inspector dial `public bool plantScatterEnabled = false;` (default OFF = byte-identical). Wire `PlantScatter` to read `plankton.CellCenter`, `plankton.BandOf`, `nearRadius` (OceanColony.cs:284), and the `viewer`/`Camera.main` resolution (OceanColony.cs:822).
- **Verification artifact:** `get_worst_gc_frames` / `get_worst_cpu_frames` traces taken with the dial OFF then ON, plus a Game-view capture of one stand showing per-instance variation.

**Interfaces:**

*Consumes (from earlier phases — names per the Shared data contract):*
- `PlantSpeciesState` (P0) with fields: `BodyGenome meanGenome`, `float[] meanEff` (len `P_Count`), `float[] var` (per-axis variance), `float[] formVec` (frozen `BodyVecM`, len 7), **`int[] present`** (sparse per-cell presence; `0` = absent), `int band`, `int clusterSlot` (the cluster slot AND the hash seed — the draft's `id`/`plan` are this one field), `string name`.
- `OceanColony.PlantSpeciesStates` → `IReadOnlyList<PlantSpeciesState>` (P0 registry accessor; NOT `PlantSpecies` — name-collides with the nested plankton-census type, C5).
- `OceanColony.PlantMeanStamp` → `int` (bumped on the census cadence when a mean shifts; the draft's "PlantMeanShifted flag" is reconciled to this monotonic stamp).
- `BodyGenome.Mutate(System.Random r, float rate)` → `BodyGenome` (BodyGraph.cs:108) — the jitter source for per-instance variation.
- `BodyGenome.Clone()` (BodyGraph.cs:63), `sessility`/`tropism` genes (P1).
- `CreatureBuilder.BuildSubtree`-equivalent transform math (BodyGraph.cs:401-402) — the EXACT pivot placement P7 mirrors in mesh-space.
- `PlanktonField.CellCenter(int)` → `Vector2` (PlanktonField.cs:56), `PlanktonField.BandOf(float)` → `int` (PlanktonField.cs:150), `PlanktonField.Cells` (PlanktonField.cs:54), band-depth centers (PlanktonField.cs:78-81).
- `OceanColony.nearRadius` (float, OceanColony.cs:284), `viewer` transform / `Camera.main` (OceanColony.cs:822), and `OceanColony.SeaY` (expose `public float SeaY => seaY;` if not already public).

*Produces (later phases rely on):*
- `PlantMeshBuilder.Develop(BodyGenome g, int lod, out Bounds localBounds)` → `Mesh` — LOD 0 = near detail, LOD 1 = far billboard impostor; never null (degenerate genome → single quad).
- `PlantScatter.SetField(OceanColony colony, PlanktonField plankton)` → `void` — wiring hook P8 reuses for land/emergent cells.
- `PlantScatter.InvalidateSpecies(int clusterSlot)` → `void` — drops cached meshes for one species so P2/P4 mean shifts and P8's emerge trajectory re-develop the geometry on the next census tick.

**Steps:**

1. **Failing live-check (baseline):** With no PlantScatter in the scene, run the sim 60 s, capture `get_worst_gc_frames`. Record the worst GC ms and the `[PLANT]` line. Expected: this is the byte-identical reference; no plant geometry visible (haze only).

2. **Create `PlantMeshBuilder` skeleton with shared scratch lists** (mirror `CreatureSkin.cs:14-19` no-alloc discipline). Write the file with the lists and a stub that returns an empty mesh:
```csharp
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Bakes ONE non-skinned static mesh by walking the SAME PartGene tree as CreatureBuilder.Develop.
    // Segment -> trunk/stem box, Surface -> leaf/blade plate, Intake port -> trap cup. No GameObjects, no physics.
    public static class PlantMeshBuilder
    {
        const float SurfaceThickness = 0.04f;   // matches CreatureBuilder.SurfaceThickness (BodyGraph.cs:370)
        const int   MaxParts = 28;              // matches CreatureBuilder.MaxParts (BodyGraph.cs:371)
        const int   MaxDepth = 6;               // matches CreatureBuilder.MaxDepth (BodyGraph.cs:372)

        static readonly List<Vector3> _V = new List<Vector3>(512);
        static readonly List<Vector3> _N = new List<Vector3>(512);
        static readonly List<int>     _T = new List<int>(2048);
        static int _parts;

        public static Mesh Develop(BodyGenome g, int lod, out Bounds localBounds)
        {
            localBounds = new Bounds(Vector3.zero, Vector3.one * 0.2f);
            var mesh = new Mesh { name = "Plant" };
            return mesh;   // stub
        }
    }
}
```
Run: `check_compile_errors`. Expected: compiles clean; nothing references it yet so the sim is byte-identical.

3. **Implement the recursive box/plate emit walk** mirroring `BuildSubtree` (BodyGraph.cs:394-425) but writing into the vertex lists in mesh-local space instead of spawning GameObjects. Replace the stub body and add the walk:
```csharp
        public static Mesh Develop(BodyGenome g, int lod, out Bounds localBounds)
        {
            _V.Clear(); _N.Clear(); _T.Clear(); _parts = 0;
            var bounds = new Bounds(Vector3.zero, Vector3.zero);
            bool any = false;
            Walk(g.root, g, Matrix4x4.identity, 1f, 0, lod, ref bounds, ref any);
            if (!any) { _V.Add(Vector3.zero); _V.Add(Vector3.up); _V.Add(Vector3.right); _T.Add(0); _T.Add(1); _T.Add(2); _N.Add(Vector3.up); _N.Add(Vector3.up); _N.Add(Vector3.up); }
            var mesh = new Mesh { name = "Plant" };
            mesh.SetVertices(_V); mesh.SetNormals(_N); mesh.SetTriangles(_T, 0);
            mesh.RecalculateBounds();
            localBounds = any ? bounds : mesh.bounds;
            return mesh;
        }

        static void Walk(PartGene p, BodyGenome g, Matrix4x4 parent, float side, int depth, int lod,
                         ref Bounds bounds, ref bool any)
        {
            if (_parts >= MaxParts || depth > MaxDepth) return;
            _parts++;

            // EXACT pivot math from CreatureBuilder.BuildSubtree (BodyGraph.cs:401-402)
            Vector3 lp = new Vector3(p.attach.x * side, p.attach.y, p.attach.z);
            Quaternion lr = Quaternion.Euler(p.orient.x, p.orient.y * side, p.orient.z * side);

            // Tropism tilt of Surface parts (mirrors the BuildSubtree hook after line 402)
            if (p.type == PartType.Surface)
                lr = lr * Quaternion.AngleAxis(g.tropism * 45f, Vector3.right);

            Matrix4x4 pivot = parent * Matrix4x4.TRS(lp, lr, Vector3.one);

            float ey = (p.type == PartType.Surface) ? SurfaceThickness : Mathf.Max(0.08f, p.size.y);
            Vector3 sc = new Vector3(Mathf.Max(0.08f, p.size.x), ey, Mathf.Max(0.2f, p.size.z));

            // LOD 1 (far impostor) collapses detail boxes to the trunk axis only
            if (lod == 0 || depth == 0 || p.type == PartType.Segment)
            { EmitBox(pivot, sc, ref bounds); any = true; }

            foreach (var c in p.children)
            {
                Walk(c, g, pivot, side, depth + 1, lod, ref bounds, ref any);
                if (c.mirror) Walk(c, g, pivot, -side, depth + 1, lod, ref bounds, ref any);
            }
        }
```
Add the `EmitBox` helper (12-tri cube into `_V`/`_N`/`_T`, expanding `bounds` with each transformed corner). Run `check_compile_errors`. Expected: clean.

4. **Commit.** Message: `Plant mesh loft: shared PartGene walker bakes a static plant mesh (no GameObjects).`

5. **Create `PlantScatter` skeleton wired to nothing** (byte-neutral — it draws nothing until `plantScatterEnabled`). Write the file:
```csharp
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Data-only embodiment: instances plant bodies developed from each PlantSpeciesState's meanGenome.
    // No per-plant GameObject / collider / physics. One cached mesh per (species, LOD); re-developed only
    // on the ~8s census cadence when the species mean shifts.
    public class PlantScatter : MonoBehaviour
    {
        OceanColony colony; PlanktonField plankton; Transform viewer;

        Material nearMat, farMat;
        struct Cached { public Mesh near; public Mesh far; public int stamp; }
        readonly Dictionary<int, Cached> cache = new Dictionary<int, Cached>();   // by species clusterSlot
        readonly List<Matrix4x4> nearBatch = new List<Matrix4x4>(1023);
        readonly List<Matrix4x4> farBatch  = new List<Matrix4x4>(1023);

        public void SetField(OceanColony c, PlanktonField p) { colony = c; plankton = p; }
        public void InvalidateSpecies(int clusterSlot) { cache.Remove(clusterSlot); }

        void Update() { }   // byte-neutral: draws nothing yet
    }
}
```
Run `check_compile_errors`. Expected: clean; sim byte-identical (component not yet in scene).

6. **Add the P0-registry accessor + the mean-shift stamp + the OFF dial to OceanColony.** At the `PlantSpeciesState` registry (P0 site) and near the 8 s `Log()` timer (OceanColony.cs:793) / `[PLANT]` block (OceanColony.cs:2630):
```csharp
        public bool plantScatterEnabled = false;   // OFF by default -> P7 byte-identical until ramped

        // P7 read seam: visualizer consumes the data-tier registry; never mutates it.
        // NAME = PlantSpeciesStates, NOT PlantSpecies (C5): `class PlantSpecies` already exists (OceanColony.cs:2852),
        // so a member named PlantSpecies is a CS0102 collision with the nested type.
        public IReadOnlyList<PlantSpeciesState> PlantSpeciesStates => plantSpecies;   // plantSpecies = the P0 List<PlantSpeciesState>

        int _plantMeanStamp;                        // bumped when any species mean shifts on the census cadence
        public int PlantMeanStamp => _plantMeanStamp;
```
In the existing 8 s `[PLANT]` block (OceanColony.cs:2630), after the mean-shift detection P2 already computes (the per-axis `meanEff` delta the `PlantTick` produced), add `_plantMeanStamp++;` only on the frames a mean actually moved past threshold. Run `check_compile_errors`. Expected: clean; with `plantScatterEnabled=false` nothing changes — `[PLANT]`/`[LIFE]` byte-identical (verify the 60 s log matches step 1). (Note: at `meanShiftGain=0` the mean never moves, so `PlantMeanStamp` stays 0 and the meshes develop exactly once on first draw — that's correct.)

7. **Commit.** Message: `OceanColony: expose plant-species registry + mean-shift stamp for the visualizer (dial OFF).`

8. **Implement the materials + the per-species mesh cache fill in PlantScatter.** Build instanced materials once (mirror OceanColony.cs:1024-1033 `enableInstancing=true`), and develop one near + one far mesh per species, keyed by the colony's `PlantMeanStamp` so a moved mean re-develops:
```csharp
        Material Mat(Color c)
        {
            var sh = Shader.Find("ProceduralWorld/CreatureLit") ?? Shader.Find("Universal Render Pipeline/Lit");
            return new Material(sh) { enableInstancing = true, color = c };   // one shared mat -> GPU-instanced
        }

        Cached Resolve(PlantSpeciesState sp, int stamp)
        {
            if (cache.TryGetValue(sp.clusterSlot, out var cc) && cc.stamp == stamp) return cc;
            if (cc.near != null) Object.Destroy(cc.near);
            if (cc.far  != null) Object.Destroy(cc.far);
            cc.near  = PlantMeshBuilder.Develop(sp.meanGenome, 0, out _);
            cc.far   = PlantMeshBuilder.Develop(sp.meanGenome, 1, out _);
            cc.stamp = stamp;
            cache[sp.clusterSlot] = cc;
            return cc;
        }
```
Run `check_compile_errors`. Expected: clean; still byte-identical (nothing calls `Resolve` yet). (Cache key is `clusterSlot`; the seed species has `clusterSlot == -1` until P4 — that is a valid, stable dictionary key for the single pre-P4 species.)

9. **Implement the per-frame instanced draw in `Update()`** — gated on `plantScatterEnabled`, iterate the registry, scatter instances over each species' sparse `present[cell]`, jitter the per-instance transform deterministically by `hash(cell,clusterSlot)` (matching the data-tier `mean + hash` rule), split near/far by `nearRadius`, flush in ≤1023 batches:
```csharp
        const float NearMeshR = 110f;   // == OceanColony.nearRadius (OceanColony.cs:284)

        void Update()
        {
            if (colony == null || plankton == null || !colony.plantScatterEnabled) return;
            if (viewer == null) { var cam = Camera.main; if (cam == null) return; viewer = cam.transform; }
            Vector3 vp = viewer.position;
            float nearR2 = NearMeshR * NearMeshR, drawR2 = (NearMeshR * 6f) * (NearMeshR * 6f);
            if (nearMat == null) { nearMat = Mat(new Color(0.30f, 0.55f, 0.32f)); farMat = Mat(new Color(0.26f, 0.42f, 0.30f)); }

            var species = colony.PlantSpeciesStates; int stamp = colony.PlantMeanStamp;   // C5: PlantSpeciesStates, not PlantSpecies
            Mesh curNear = null, curFar = null;

            for (int s = 0; s < species.Count; s++)
            {
                var sp = species[s]; if (sp == null || sp.present == null) continue;
                var cc = Resolve(sp, stamp); curNear = cc.near; curFar = cc.far;
                nearBatch.Clear(); farBatch.Clear();

                for (int ci = 0; ci < sp.present.Length; ci++)
                {
                    if (sp.present[ci] <= 0) continue;
                    Vector2 c2 = plankton.CellCenter(ci);
                    float y = colony.SeaY - PlantBandDepth(sp.band);   // y from band center; SeaY exposed by colony
                    Vector3 pos = new Vector3(c2.x, y, c2.y);
                    float d2 = (pos - vp).sqrMagnitude; if (d2 > drawR2) continue;

                    // deterministic per-instance jitter -> a stand varies, not clones (mean + hash rule)
                    uint h = Hash((uint)ci, (uint)sp.clusterSlot);
                    float yaw = (h & 0xFFFF) / 65535f * 360f;
                    float scl = 0.8f + ((h >> 16 & 0xFF) / 255f) * 0.5f;
                    var m = Matrix4x4.TRS(pos, Quaternion.Euler(0f, yaw, 0f), Vector3.one * scl);

                    bool near = d2 <= nearR2;
                    var batch = near ? nearBatch : farBatch;
                    batch.Add(m);
                    if (batch.Count == 1023) Flush(batch, near ? curNear : curFar, near ? nearMat : farMat);
                }
                Flush(nearBatch, curNear, nearMat);
                Flush(farBatch,  curFar,  farMat);
            }
        }

        void Flush(List<Matrix4x4> b, Mesh m, Material mat)
        {
            if (b.Count == 0 || m == null) return;
            Graphics.RenderMeshInstanced(new RenderParams(mat), m, 0, b);
            b.Clear();
        }

        static uint Hash(uint a, uint b) { uint h = a * 374761393u + b * 668265263u; h = (h ^ (h >> 13)) * 1274126177u; return h ^ (h >> 16); }
        float PlantBandDepth(int band) => band <= 0 ? 0.5f : band * 13f;   // approx PlanktonField band centers (PlanktonField.cs:78-81)
```
Run `check_compile_errors`. Expected: clean. (`SeaY` accessor: if not already public on OceanColony, expose `public float SeaY => seaY;` in the same commit.)

10. **Commit.** Message: `PlantScatter: GPU-instanced per-species stands, near-mesh/far-impostor LOD, hash-jittered (dial OFF).`

11. **Add the PlantScatter component to the colony GameObject and wire `SetField`.** In OceanColony's init (where `plankton` is created), add:
```csharp
            var scatter = gameObject.GetComponent<PlantScatter>() ?? gameObject.AddComponent<PlantScatter>();
            scatter.SetField(this, plankton);
```
Run the sim with `plantScatterEnabled=false`. Capture `get_worst_gc_frames` + the 60 s `[PLANT]` line. Expected: byte-identical to step 1 (dial OFF → `Update` early-returns; no draws, no allocations).

12. **Commit.** Message: `Wire PlantScatter onto the colony; SetField at init (still OFF, byte-identical).`

13. **Flip the dial ON and verify the live render.** Set `plantScatterEnabled=true` via `set_property`, run 60 s. Capture a Game-view image of a dense stand, `get_worst_gc_frames`, and `get_worst_cpu_frames`. Expected: plant geometry visible where the seed species is `present`; a stand shows yaw/scale variation (NOT identical clones); GC worst-frame within ~1 ms of the OFF baseline (RenderMeshInstanced is GPU-bound, no per-instance GC); CPU worst-frame no field-tick spike; mesh form (trunk Segments + tilted Surface blades) matches the data-tier species genome — confirm the named species' `Measure().area`/`length` shape is reflected in the drawn body (single source of truth). No commit (verification only). (Note I3: visible stands require populated `present[]`, which exists only when `plantRecruitGain > 0` — P2 Step 5a's `PlantRecruitStep` is the sole writer of presence. To see ANY geometry here, ramp `plantRecruitGain = 1f` alongside `plantScatterEnabled = true`; with `plantRecruitGain = 0` the seed species has empty presence and the scatter correctly draws nothing. This is the genesis dependency, not a P7 bug.)

14. **Re-develop cadence check.** While running with the dial ON, watch across an 8 s census boundary where P2 shifts a mean: confirm `PlantMeanStamp` increments and the cached mesh re-develops exactly once (the stand's body changes shape on the census tick, not per-frame). Confirm `cache` size stays bounded (≤ species count × 2). Expected: no per-frame `Develop` calls (no per-frame GC spike); mesh updates only on the stamp bump. No commit.

**Verify:** Dial OFF → 60 s `[PLANT]`/`[LIFE]` log byte-identical to the pre-P7 baseline and `get_worst_gc_frames` unchanged (the scatter early-returns, allocates nothing). Dial ON → Game-view capture shows real plant geometry (trunk + tilted blades) that varies instance-to-instance in one stand; `get_worst_gc_frames` worst frame within ~1 ms of OFF (no draw-call/GC blowup — instanced, ≤1023/batch); `get_worst_cpu_frames` shows no field-tick spike; the drawn body matches the data-tier species' `Measure()` shape (single source of truth); across an 8 s census boundary a moved mean re-develops the cached mesh exactly once (`PlantMeanStamp` bump), never per-frame.

---

### P7.5: Sea-to-land FIELD SEAM (BLOCKING prerequisite for P8 — C2)

**Goal:** Build the sea-to-land field seam that P8's "Consumes" list assumes already exists but does NOT (C2): the per-cell exposure/shelf/depth API and band-0 land food. This phase exists because `git grep` confirms `ExposureAt`/`IsShelf`/`SeabedY`/`WaterDepthAt` and "band-0 land food" live only in `docs/superpowers/specs/2026-06-25-sea-to-land-transition-design-and-plan.md` — there is no code to "keep". **P8 cannot start until this lands byte-neutral.**

**Execution choice (operator):** EITHER (a) execute the full `2026-06-25-sea-to-land-transition-design-and-plan.md` as its own plan and treat its completion as this prerequisite, OR (b) build the minimal seam below. Both must end with the seam compiling and reading byte-stable at default.

**Files:**
- **Modify** `Assets/ProceduralWorld/Scripts/PlanktonField.cs` — add the exposure/shelf/depth seam used by P8:
  - `public float ExposureAt(int cell)` and `public float ExposureAt(float x, float z)` → aerial exposure ∈ [0,1] (0 = submerged/deep, 1 = fully aerial); MUST return **0 for every cell at default** so P8's `EvalGrowth` exposure term and `PlantTick` emerge bias are byte-identical until their gains ramp (deep cells stay 0 forever).
  - `public bool IsShelf(int cell)`, `public float SeabedY(int cell)`, `public float WaterDepthAt(int cell)` → the shelf/bathymetry reads P8 references. Derive from the existing world sampler/bathymetry the field already holds; do not invent new world state.
- **Modify** `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — confirm the existing graze chokepoint's `DensityAt`/`Deplete`/`ToughAt`/`ToxicAt` already address band-0 cells (they are cell-band indexed); if band 0 is currently excluded from food, extend it so band-0 ("land/emergent") cells can carry food WITHOUT changing any non-band-0 result (byte-neutral for the existing ocean).

**Interfaces:**
- **Produces (P8 consumes EXACTLY these):** `ExposureAt(int)`, `ExposureAt(float,float)`, `IsShelf(int)`, `SeabedY(int)`, `WaterDepthAt(int)`, and band-0 food via the existing chokepoint. After this phase, P8's "Consumes" list is satisfiable; before it, P8 is unexecutable.

**Steps:**
1. **Failing live-check.** `git grep -n "ExposureAt\|IsShelf\|SeabedY\|WaterDepthAt"` over `Assets/**/*.cs` — expected: NO matches (proves the seam is absent). Capture a 30 s `[PLANT]`/`[LIFE]` (fps token stripped, C3) baseline.
2. **Add `ExposureAt`/`IsShelf`/`SeabedY`/`WaterDepthAt`, default-zero exposure.** Implement the reads so `ExposureAt` returns 0 everywhere at default (a `exposureGain`-style internal scale or a flat 0 until P8 keys off real bathymetry — the point is byte-stable zero). `check_compile_errors` clean.
3. **Run — byte-identical.** 30 s; diff `[PLANT]`/`[LIFE]` (fps stripped) vs Step 1 baseline → identical (nothing reads the new methods yet). `get_worst_cpu_frames`/`get_worst_gc_frames` within noise.
4. **Confirm band-0 food path.** Verify `DensityAt(x,z,0)`/`Deplete(x,z,0,amt)` behave (band-0 either already carried food or now can, with every non-band-0 cell byte-unchanged). 30 s byte-diff vs Step 1.
5. **Commit.** `git commit -am "P7.5: sea-to-land field seam (ExposureAt/IsShelf/SeabedY/WaterDepthAt + band-0 food), exposure default 0 = byte-identical. Prereq for P8."`

**Verify:** `git grep` now finds the four symbols in `PlanktonField.cs`; with exposure default 0, the 30 s `[PLANT]`/`[LIFE]` (fps stripped) byte-diff is identical to pre-P7.5 and `get_worst_*` is unchanged. ONLY after this verifies may P8 begin.

---

### P8: Sea-to-land morphological arc (folds onto species)

**Goal:** Drive each plant species' mean genome along the `ExposureAt` field via a new mean trait `P_Emerge`, so the morphology trajectory submerged-blade -> emergent-stalk -> land-stem+leaves+down-roots emerges and forks across the intertidal as ordinary species speciation -- building ON the sea-to-land FIELD SEAM (shelf/exposure/band-0 food) that **P7.5 lands as a blocking prerequisite (C2 — that seam does NOT exist before P7.5)** and replacing only its per-cell plant strains, with the animal crossing untouched. **Do not start this phase until P7.5 has landed and verified byte-neutral.**

**Files:**
- **Modify** `Assets/ProceduralWorld/Scripts/PlanktonField.cs`
  - line 21: append `P_Emerge=8` to the `P_*` const line, bump `P_Count` 8->9 (this is the sea-to-land doc's "P_Count 8->9" appended at tail; all `P_Count`-symbolic loops -- mutation `rng.Next(P_Count)` L220, disperse `kk<P_Count` L244, `StrainEffCopy`, `PerBand` -- auto-cover it). NOTE: `PlantSpeciesState.meanEff`/`var` are sized to `P_Count` in P0, so they auto-grow too; the P0 `PlantSpeciesNames.Names` array MUST gain a 9th entry (`"emerge"`) in the same edit or the boot assert throws — that is the intended cross-check.
  - `EvalGrowth` (L176-193): add the exposure reward/cost term, gain-gated `emergeGain=0` / `desicCost=0`.
  - add `public float AverageEmerge()` beside the other `Average*()` accessors (PlanktonField.cs:291-302 region).
- **Modify** `Assets/ProceduralWorld/Scripts/Life/PlantSpeciesState.cs` (created in P0): add a read-only `public float emergeMean => meanEff[PlanktonField.P_Emerge];` accessor (the emerge trait IS `meanEff[P_Emerge]` per the Shared data contract — do NOT add a separate scalar field; `var[P_Emerge]` carries its variance automatically). Also add `"emerge"` to `PlantSpeciesNames.Names`.
- **Modify** `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs`
  - species mean-evolution (the P2 `PlantTick`): bias the emerge axis toward `ExposureAt` over the species' occupied cells so the mean follows the exposure gradient. Add dial `public float emergeGradGain = 0f;`
  - `[PLANT]` log line (OceanColony.cs:2631): append ` emerge {plankton.AverageEmerge():F2}`.
- **Modify** `Assets/ProceduralWorld/Scripts/Life/Narrative.cs` (NamePlant, L113-119): widen the dominant-scan guard from the live `i < 5` to **`i < PlanktonField.P_Count`** (NOT `i < 6` — `P_Emerge=8` is unreachable at `i<6`, C6) and add the `P_Emerge` genus `"Aerophyton"` (doc D-J / sea-to-land D6).
- **Modify** `Assets/ProceduralWorld/Scripts/Life/PlantMeshBuilder.cs` (created in P7): read `emergeMean` to bias the developed mesh (submerged: low Segment / high flexible Surface; emergent: stiff dense Segment stalk; land: stem up + tropism-tilted Surface leaves + down-roots `attach.y<0`). Behind `emergeMorphGain=0`.
- **Verification artifact:** an operator runbook captured as the **Verify** steps below (in-sim `[PLANT]`/`[LIFE]` byte-diff + `get_worst_cpu_frames`/`get_worst_gc_frames`). No new file; this project has no unit tests.

**Interfaces:**
- **Consumes (names per the Shared data contract):**
  - **PREREQUISITE (C2): ALL of the sea-to-land symbols below are produced by P7.5, NOT by any earlier P0-P7 phase and NOT by the sea-to-land design doc alone.** They do not exist in code until P7.5 (or the full sea-to-land plan) lands. Do NOT begin P8 against the design doc's symbols.
  - `PlanktonField.ExposureAt(int cell) -> float` and `PlanktonField.ExposureAt(float x, float z) -> float` (built in P7.5 -- the shared seam; 0=submerged, 1=aerial; default 0 everywhere).
  - `PlanktonField.IsShelf(int cell) -> bool`, `SeabedY(int cell) -> float`, `WaterDepthAt(int cell) -> float` (built in P7.5).
  - band-0 land food: `DensityAt(x,z,0)`/`Deplete(x,z,0,amt)`/`ToughAt`/`ToxicAt` addressing land/emergent cells (confirmed/extended in P7.5) -- no new feeding branch.
  - `PlantSpeciesState` (P0): `BodyGenome meanGenome`, `float[] meanEff` (length `P_Count`, now 9 with `P_Emerge`), per-axis `var[]`, frozen `float[] formVec` (`BodyVecM`), **`int[] present`** (sparse cell→presence; `present[ci] > 0` = occupied) + `int band`.
  - mean-evolution `PlantTick`/`EvalTrial` (P2) using `PlanktonField.GrowthAt`; speciation 2-means + `clusterArch` dead-slot reuse (P4); `PlantMeshBuilder.Develop` (P7) which walks the same `PartGene` tree as `CreatureBuilder.Develop`.
  - `PlantSpeciesNames` boot-assert pattern (P0) mirrored on `TraitSchema` (`if (Names.Length != P_Count) throw ...`, TraitSchema.cs:46) -- the 9th `Names` entry is required.
- **Produces (later phases rely on):**
  - `PlanktonField.AverageEmerge() -> float` (telemetry; mirrors `AverageTough()`/`AverageChemo()`).
  - `PlantSpeciesState.emergeMean` (read-only property = `meanEff[P_Emerge]`, 0..1) -- the species-mean emergence trait the embodiment + naming read.
  - `Narrative.NamePlant(float[] e) -> string` now emits `"Aerophyton ..."` for `P_Emerge`-dominant species (no signature change; downstream `AnalyticsScreen.cs:1657` caller unchanged).
  - the animal crossing (Part B / phases A1-A8) is **untouched** -- it consumes only `ExposureAt` + band-0 food, both of which this phase leaves byte-stable at default gains.

**Steps:**

1. **Failing live-check (const slot absent).** Run the sim; read `get_unity_logs` and confirm no boot line reporting `P_Count=9` and no `Aerophyton` ever appears in `[PLANT]`. Expected: nothing -- `P_Emerge` does not exist yet.

2. **Add the `P_Emerge` const, bump `P_Count`, and the 9th name entry together.** Edit PlanktonField.cs:21:
```csharp
public const int P_Light = 0, P_Structure = 1, P_Tough = 2, P_Toxic = 3, P_Growth = 4, P_Disperse = 5, P_Chemo = 6, P_Hetero = 7, P_Emerge = 8, P_Count = 9;
```
   and in PlantSpeciesState.cs add `"emerge"` as the 9th `PlantSpeciesNames.Names` entry (so the P0 boot assert `Names.Length == P_Count` still holds — bumping `P_Count` without the name would throw, which is the intended cross-check).

3. **Run -- expect byte-identical.** Reload domain, run 30s. Diff `[PLANT]` and `[LIFE]` against a pre-change capture. Expected: byte-identical (every loop is `P_Count`-symbolic; the new allele seeds to 0 and is referenced by nobody yet, so it never enters growth math); the `[PLANTSCAFFOLD]` boot line now reads `P_Count 9` and the assert still passes. Confirm `check_compile_errors` clean.

4. **Commit.** `git commit -am "P_Emerge allele appended (P_Count 8->9) + 9th plant name; inert, byte-identical."`

5. **Failing live-check (no emerge term in growth).** Add a temporary `Debug.Log` (or read `AverageEmerge` once added) -- confirm exposure has zero effect on `[PLANT]` band fractions on shelf cells. Expected: shelf strains identical to deep, no aerial advantage.

6. **Add the gain-gated exposure term to `EvalGrowth`.** In PlanktonField.cs, add two dials near the other gains:
```csharp
public float emergeGain = 0f;   // above-water surface-light reward for P_Emerge (gated; 0 = byte-identical)
public float desicCost  = 0f;   // desiccation penalty for low P_Emerge in exposed cells (gated)
```
Then inside `EvalGrowth` (after line 185 `costs`, before line 186 `g=`), insert -- keyed on the cell's exposure, byte-identical at default because both gains are 0:
```csharp
// Sea-to-land: P_Emerge converts aerial exposure into surface-light reward and pays a desiccation cost
// when under-emerged. exp=0 (submerged/deep) => both terms vanish regardless of gains (BYTE-IDENTICAL deep).
float exp = ExposureAt(ci);
float emergeReward = emergeGain * exp * eff[o + P_Emerge];
float desicTax     = 1f - desicCost * exp * (1f - eff[o + P_Emerge]);
costs *= Mathf.Max(0.05f, desicTax);   // == costs at default (desicCost=0)
metab += emergeReward;                  // == metab at default (emergeGain=0)
```
(Both gains 0 => `emergeReward=0`, `desicTax=1` => `g` bit-identical to today. Deep cells have `exp=0` so the terms are also zero there even when ramped -- the ocean stays byte-stable.)

7. **Run -- expect byte-identical at gain=0.** Diff `[PLANT]`/`[LIFE]` vs pre-change. Expected: identical. `get_worst_cpu_frames`: no field-tick spike (one extra `ExposureAt(ci)` per cell-band; P2 already amortizes shelf recompute). `check_compile_errors` clean.

8. **Commit.** `git commit -am "EvalGrowth: gain-gated P_Emerge reward + desiccation cost (exp-keyed); gains 0 byte-identical."`

9. **Add `AverageEmerge()` telemetry.** Beside the other accessors in PlanktonField.cs:
```csharp
public float AverageEmerge() => AverageAllele(P_Emerge);
```
(matching the existing `AverageTough()`/`AverageChemo()` form -- use whichever private averager those call).

10. **Append emerge to the `[PLANT]` log.** OceanColony.cs:2631 -- append to the existing `[PLANT]` `StringBuilder` (named **`psb`**, I4) via `psb.Append($" | emerge {plankton.AverageEmerge():F2}")`, after the P2 ` pvar` field on the `| light ... tough ... toxic ... chemo ... hetero ...` tail. (Do NOT use `sb` — undefined in this block.)

11. **Run -- expect new field reads ~0.** Confirm `[PLANT]` now prints `emerge 0.0x`. Expected: a small value near the seed (0), byte-identical otherwise.

12. **Commit.** `git commit -am "[PLANT] log: AverageEmerge readout."`

13. **Widen NamePlant guard + add Aerophyton (C6).** The live `NamePlant` (`Narrative.cs:116`) scans `for (int i = 1; i < e.Length && i < 5; i++)` — indices 0-4 ONLY. `P_Emerge = 8`, so a guard of `i < 6` (the original draft) reaches only index 5 (`P_Disperse`) and **NEVER reaches index 8** — the `Aerophyton` genus would be dead code. The guard MUST cover the full allele space: use `i < PlanktonField.P_Count`. NOTE this also makes indices 5-7 (`P_Disperse`/`P_Chemo`/`P_Hetero`) newly dominant-nameable for the first time (today they are skipped); each falls through to the `"Tachyphyton"` default below, which is acceptable, but be aware the scan's behavior for those axes changes the moment this widens. Edit Narrative.cs L116-117:
```csharp
for (int i = 1; i < e.Length && i < PlanktonField.P_Count; i++) if (e[i] > bestv) { bestv = e[i]; d = i; }   // C6: full allele space so P_Emerge (8) is reachable
string genus = d == PlanktonField.P_Light ? "Heliophyton" : d == PlanktonField.P_Structure ? "Stylophyton" : d == PlanktonField.P_Tough ? "Thoracophyton" : d == PlanktonField.P_Toxic ? "Toxiphyton" : d == PlanktonField.P_Emerge ? "Aerophyton" : "Tachyphyton";
```
(Because this widening changes which axis can dominate even at `emergeGain=0`, run the byte-diff in Step 14 against a pre-widen `[PSPECIES]`/`[PLANT]` capture and confirm no name flips for the existing strains at default gains; if a strain whose true argmax is now an index 5-7 allele changes name, that is the expected, intended consequence of fixing the scan — record it, it is not a regression.)

14. **Run -- expect no name change yet.** With `emergeGain=0` no strain becomes `P_Emerge`-dominant, so `Aerophyton` stays absent. Expected: `[PLANT]` names byte-identical (the guard widening is inert until emergence is rewarded).

15. **Commit.** `git commit -am "NamePlant: Aerophyton genus for P_Emerge-dominant species (guard i<P_Count, C6); inert at gain 0."`

16. **Failing live-check (species mean ignores exposure).** Run (with `plantRecruitGain > 0` so a species actually has occupied cells spanning the intertidal — I3); confirm a shelf-resident plant species' `emergeMean` (visible in the `[PSPECIES]` line, or logged from `PlantSpeciesState`) stays flat across the intertidal -- the mean does not climb the gradient yet. Expected: flat.

17. **Wire the exposure gradient into the species mean-evolution (P2 `PlantTick`).** Add dial in OceanColony.cs near the other plant gains:
```csharp
public float emergeGradGain = 0f;   // pull species mean P_Emerge toward local exposure (gated; 0 = no drift)
```
In `PlantTick`'s per-species loop (the P2 method), after the existing biomass-weighted gradient that shifts `meanEff[k]`, add a mean-exposure bias for the emerge axis only -- so a species occupying high-exposure cells drifts its mean toward emergence:
```csharp
// Sea-to-land: bias the emerge mean toward the exposure the species actually occupies (gated).
float occExp = 0f; int occN = 0;
for (int ci = 0; ci < s.present.Length; ci++) if (s.present[ci] > 0) { occExp += plankton.ExposureAt(ci); occN++; }
if (occN > 0) {
    occExp /= occN;
    s.meanEff[PlanktonField.P_Emerge] = Mathf.Clamp01(
        s.meanEff[PlanktonField.P_Emerge] + emergeGradGain * (occExp - s.meanEff[PlanktonField.P_Emerge]));
}
```
(`emergeGradGain=0` => no shift => byte-identical. The P2 variance ODE keeps `var[P_Emerge]` at the floor, so the species spans the intertidal rather than collapsing to a point -- this is what lets it bimodalise and fork via P4.)

18. **Run -- expect byte-identical at gradGain=0.** Diff `[PLANT]`/`[LIFE]`/`[SPECIES]`. Expected: identical. `get_worst_cpu_frames`: the new loop runs only on the slow 8 s `PlantTick` timer (per species, over sparse `present[]`), not per frame -- confirm no spike.

19. **Commit.** `git commit -am "Plant species mean: emerge axis follows occupied-cell exposure in PlantTick (gated 0 = inert)."`

20. **Add the emerge->morphology bias to `PlantMeshBuilder` (P7 walker).** In PlantMeshBuilder.cs, add `public static float emergeMorphGain = 0f;` and pass the species' `emergeMean` into `Develop` (add an `float emerge` parameter, defaulting to 0, so P7's existing call sites stay valid) to bias the developed `PartGene` tree along the trajectory -- low emerge -> shorter Segment / larger flexible Surface (kelp blade); high emerge -> a stiff dense axial Segment stalk, tropism-tilted Surface leaves up, and a down-root Segment (`attach.y < 0`). Use the existing `Walk` transform math (BodyGraph.cs:401-402 pattern; tropism tilt already hooked in P7). All scaling multiplied by `emergeMorphGain` so at 0 the mesh equals the P7 submerged form exactly. Update P7's `Resolve` to pass `sp.emergeMean`.

21. **Run -- expect P7 mesh unchanged at morphGain=0.** Visually confirm in the scene view (`capture_scene_object`) that plant meshes match the P7 baseline. Expected: identical geometry. `get_worst_gc_frames`: no new per-frame alloc (mesh re-developed only on the ~8s census cadence per P7).

22. **Commit.** `git commit -am "PlantMeshBuilder: emerge biases blade->stalk->stem morphology (gain 0 = P7 baseline)."`

23. **Ramp check (the real ignition).** PREREQUISITE (I3): ramp `plantRecruitGain = 1f` (presence) and the P2 `varInflate`/`varShrink` (so the intertidal axis can bimodalise) FIRST. Then set `emergeGain` and `desicCost` to small values, then `emergeGradGain` to a small value (one dial at a time, verify between), then `emergeMorphGain`. After each: run a multi-minute session, watch **`[PSPECIES]`** (C4 — the registry; `[PLANT]` is plankton) and `[SPECIES]`. Expected progression: shelf/intertidal cells green only where a high-`P_Emerge` species reaches a productive cell; an `Aerophyton` species appears in `[PSPECIES]` and **holds** across a multi-minute run (the sea-to-land ignition check); the intertidal var bimodalises and forks a land species via the P4 2-means path; no land mass-migration (deep `exp=0` cells stay byte-stable, the colony doesn't flood land). Keep the ocean byte-identical (deep cells never see a nonzero `exp`; `[PLANT]` deep-band fractions unchanged with fps token stripped, C3).

24. **Commit the calibrated dials.** `git commit -am "Sea-to-land morphological arc calibrated: blade->stalk->stem holds across intertidal; ocean byte-stable."`

**Verify:** With all gains at 0, capture `[PLANT]`/`[LIFE]` (fps token stripped, C3) /`[SPECIES]`/`[PSPECIES]` over 30s and confirm byte-identical to a pre-P8 capture (the entire phase is inert by default; the `[PLANTSCAFFOLD]` boot line reads `P_Count 9` and the assert still passes). Then (with `plantRecruitGain=1` + `varInflate`/`varShrink` on for presence + bimodalisation, I3) ramp `emergeGain`->`desicCost`->`emergeGradGain`->`emergeMorphGain` one at a time, verifying live between each: (a) deep-cell `[PLANT]` band fractions stay byte-identical (deep `exp=0`; fps stripped); (b) **`[PSPECIES]`** (C4 — NOT `[PLANT]`) shows an `Aerophyton` species that persists for a multi-minute run, not a one-shot appearance; (c) `[SPECIES]` shows the intertidal species forking a distinct land species (var bimodalisation -> 2-means) with no over-split spam and no D/R desync in `[TROPHY]`; (d) `get_worst_cpu_frames` shows no field-tick or species-evolution spike (the exposure reads are amortized, not per-frame) and `get_worst_gc_frames` shows no new allocation (meshes re-develop only on the ~8s cadence); (e) scene view confirms the developed mesh transitions blade -> stalk -> stem+leaves+down-roots across the exposure gradient; (f) the animal crossing logs (`[LAND]`/`[BIRTHS]` if present) are unchanged -- this phase touches only the plant strains, not the animal arc.
