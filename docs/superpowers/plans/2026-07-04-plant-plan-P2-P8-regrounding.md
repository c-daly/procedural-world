# Plant-Organism-Model Plan — P2–P8 Anchor Re-Grounding (2026-07-04)

Companion to `2026-06-26-plant-organism-model.md`. Its P2–P8 `file:line` anchors were written 2026-06-26; heavy churn has landed since (SP0–SP3 embodiment, analytics extracted into `ColonyAnalytics`, feeding rewrites, predation). This is the verified correction pass against current code on `embodied-substrate`.

**Read this before executing any of P2–P8.** Fine line numbers in P3–P8 will drift again — re-confirm per phase at execution. The load-bearing findings (structural drift, the P4 invalidation) are durable.

---

## Overall verdict

The P2–P8 plan is **structurally sound and mostly needs only re-anchoring — with ONE exception: P4's mechanism is invalidated.** The speciation substrate P4 forks into (`clusterArch`/`clusterName` lists + `GenerateClusterEpithet` + the dead-slot reuse scan) **no longer exists** — it was extracted into a `Taxonomy` class (`_taxonomy`, `OceanColony.cs:188`); the only trace in `OceanColony` is a tombstone comment (`:186`). `SplitPlantSpecies` cannot compile or fit as written and must be redesigned against the `Taxonomy`/`Clade` API (or given its own self-contained plant-slot list). Same class of break as the `EvalGrowth` refactor that killed the benthic cap-edit.

Common moved anchors (apply everywhere they appear):

| symbol | plan ref | current |
|---|---|---|
| `[LIFE]` census line (fps tail intact) | `2564` | `OceanColony.cs:2236` |
| `[PLANT]` line (`psb`) | `2630-2631` | `OceanColony.cs:2285` |
| `[TROPHY]` emit | `2599` | `ColonyAnalytics.cs:172` (`PublishTrophy`; sig `152`, call `OceanColony.cs:2254`) |
| `SessileGate` | `1515-1529` | `OceanColony.cs:1826` (callers `1480`,`1525`) |
| 8s slow-timer block | `792-793` | `OceanColony.cs:1184-1186` (insert `PlantTick();` at `1186`, between `RecomputeBinQuantiles();` and `Log();`) |
| `formFit13` Lerp / `nicheRow13` | `1427`/`1412` | `OceanColony.cs:1647` / `1632` |
| `BodyVecM` (now `static`) | `531` | `OceanColony.cs:949` |
| `MorphoDistance` | `686` | `OceanColony.cs:1074` |
| `PlanktonField` seams (`Cells`/`CellCenter`/`Bands`/`BandOf`/`GrowthAt`/`Deplete`/`DensityAt`) | — | current (`54`/`56`/`53`/`150`/`256`/`270`/`251`); `StrainEffCopy` `273` |

---

## P2 — Mean evolution + variance  ·  verdict: needs-adaptation (turnkey after re-anchor) — BUILD NEXT
- All of `PlantTick`/`EvalTrial`/`VarStep`/`PlantRecruitStep` confirmed absent (matches "❌"). Approach intact.
- Slow-timer (Step 8) is now a multi-line block at `1184-1186` — insert `PlantTick();` at `1186`, not the plan's single-line form.
- `[PLANT]` append (Step 9) → `2285` (`psb`, I4 holds); `[PSPECIES]` insert right after `2285`.
- `plantSpecies` registry live at `OceanColony.cs:197`; P0 seed `440-447`. `GrowthAt` `256`, `StrainEffCopy` `273`, `CellCenter/Cells/Bands` `56/54/53`, `CellOf/BandOf` `149/150`, `P_Count=8` `21` — all confirmed.

## P3 — Species→grazer adapter  ·  verdict: needs-adaptation
- Plankton-graze chokepoint moved to `OceanColony.cs:1341-1373`: density read `1342`, tough/toxic in `Palatability(...)` `1343-1344`, `Deplete(...)` `1373`.
- Depletion is now the **concentration model** (`grazeDeplete * ingest`, 2026-07-03), NOT the plan's `Lerp(stockDep, fluxDep, kBlend)` — re-derive P3 Step 5's depletion-split against the current `ingest`/`grazeDeplete` form.
- Method now has multiple sibling graze paths (filter `1380-1390`, vent `1403-1410`, snow `1444`) — wrap only the plankton chokepoint. `DensityAt/ToughAt/ToxicAt/Deplete` = `251/268/269/270`.

## P4 — Speciation by bimodalisation  ·  verdict: REDESIGNED (2026-07-04) — daughters register via a separate `Plantae` Taxonomy instance (see the REDESIGN block in the plant plan's P4 section); the structural drift below is WHY the old approach died
- `clusterArch`/`clusterName`/`GenerateClusterEpithet` and the dead-slot scan (`474-489`) are **removed** → replaced by `Taxonomy` (`_taxonomy`, `OceanColony.cs:188`). Slot reuse is `Taxonomy.MintClade` (`Taxonomy.cs:455`, reuses `Centroid==null`); naming `SpeciesEpithetOf(int)` (`:345`); prune `EndCensus(...)` (`:151`).
- **Redesign:** either mint daughter plant species through the `Taxonomy`/`Clade` API, or (more faithful to "tens of records") give the plant registry its OWN small `plantArch`/`plantName` slot list + local epithet helper. `PlantSpeciesState.clusterSlot` stays a plain int (hash seed / P7 key).
- Hook point: the dead-slot prune is now `_taxonomy.EndCensus(...)` at `2304`, inside `if (logBins && binQ.valid)` at `2295` — `[PSPLIT]` + gated scan go just after `2304`. `[SPECIES]` line → `2375`/`2378`; `[BINS]` `2354`; `[CHURN]` `2360`. `bornTime` via `Time.time` is correct (no `simTime` field).

## P5 — T_niche plant optima + formFit  ·  verdict: needs-adaptation
- `T_niche` decl `255`, alloc `T_niche = new float[6,4]` at `424` (the `[11,4]` edit target); animal rows `428-438` (insert plant rows 6–10 after `438`). `MorphoDistance` `1074`. Repro gate `nicheRow13` `1632`, `formFit13` Lerp `1647`.
- **New interaction to respect:** rows 0–5 are blended toward survivor mean each census by `nicheMeanBlend` at `2405-2428` (indexes rows `0..5` only, so fixed plant rows 6–10 are safe — but the "exogenous anchor" for 0–5 is no longer purely fixed). Dials: `formSelectionStrength` `135`, `sigma` `136`, `nicheRecoveryFloor` `138`, `meanRawFit` `222`.

## P6 — Carnivorous plants  ·  verdict: needs-adaptation
- HUNT path intact: `huntStr` (Step 5 target) `OceanColony.cs:1451`, type-II `bite` `1452`, `preyMass` decrement `1470`, `cAcuity` `1326`. `carnUpkeep` `69`, `carnCost` `1477`, `predGain` `55`.
- **`[TROPHY]` moved cross-file:** the `sCarn` token append is now in `ColonyAnalytics.PublishTrophy` (`ColonyAnalytics.cs:172`, sig `152`, call `OceanColony.cs:2254`) — a 3-point signature thread-through, not a one-line edit. The `[TROPHY]` accumulator loop for `sCarnCt++` is `OceanColony.cs:2106-2125` (no `ScanPopulation()` at the old `1981`).

## P7 — PlantScatter + PlantMeshBuilder  ·  verdict: needs-adaptation
- Both files still to-create (confirmed absent). **C5 CS0102 rationale is now void** — `class PlantSpecies` moved to `ColonyAnalyticsTypes.cs:114` (no longer nested in `OceanColony`), so no nested-type collision; still name the accessor `PlantSpeciesStates` (to avoid confusion with the plankton-census type).
- `BuildSubtree` `BodyGraph.cs:412`, pivot math `~420-428`, `AeroSurface.localNormal` `439`, builder consts `387-389`, `Develop` `396`, `Ctx.g` present (P1). `nearRadius` `OceanColony.cs:325`. `SeaY` already exposed via `IAvatarHost.SeaY:1681`/`IColonyView.SeaY:1741` (verify public getter).

## P7.5 — Sea-to-land FIELD SEAM  ·  verdict: executable as-written (still a hard prereq)
- `ExposureAt`/`IsShelf`/`SeabedY`/`WaterDepthAt` confirmed **still absent** — the seam is unbuilt; P8 stays blocked on it. `PlanktonField` insertion targets stable (`Average*()` region `290-302`; `DensityAt`/`Deplete` `251`/`270`). Byte-diff verify reads `[PLANT]` `2285` / `[LIFE]` `2236`.

## P8 — Sea-to-land morphological arc  ·  verdict: needs-adaptation (blocked by P7.5; inherits P4 redesign)
- `P_Count` const `PlanktonField.cs:21`; `EvalGrowth` `176` (re-confirm internal insert point); `AverageEmerge` region `290-302`; `[PLANT]` emerge append `2285`; 9th `PlantSpeciesNames.Names` entry `PlantSpeciesState.cs:43` (boot assert real — will throw if omitted).
- **C6 confirmed exactly right:** `NamePlant` guard is `for (i=1; i<e.Length && i<5; ...)` at `Narrative.cs:116` — `P_Emerge=8` is unreachable; widen to `i < PlanktonField.P_Count`. `NamePlant` also called from `ColonyAnalytics.cs:248`.
- Inherits P4: land species are forked through the same (invalidated) `SplitPlantSpecies` — redesign P4 first.
