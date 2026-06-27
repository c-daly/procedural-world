# Plant Organism Model — Consolidated Design

**Status:** design for owner approval (2026-06-26).

**Consolidates:** the plant-organism design pass (workflow `wi9lh3kwm`, 3 lenses), the owner's
reframe (plants as evolving organisms with real-life diversity, unified with the animal body-plan,
carnivory possible, performance-conscious, plankton eventually retire-able, small creatures
accommodated), and the sea-to-land arc (`2026-06-25-sea-to-land-transition-design-and-plan.md`).

**Supersedes:** that sea-to-land doc's per-cell multicellular-plant *strain* treatment. **Keeps** its
shelf-detection, exposure-field, and band-0-land-food contracts intact (the animal crossing depends
only on those two outputs and stays untouched).

---

## Goal

Plants are open-ended evolving **organisms** with real-life-level diversity — kelp, fern, tree,
succulent, vine, carnivore — on the **same body-plan the animals already use**, never a fixed
catalogue. Each plant *type* is a tracked **per-species mean-field** (mean genome + variance + sparse
presence), scored cheaply at the data tier and embodied as evolved geometry only in the visible
field. Single-celled plankton stays a field for now (the food-web base), with a path to retire it as
the organism tier scales down to the smallest life.

---

## The model

### Two tiers, one speciation idea
- **Plankton (unchanged):** the live `PlanktonField` — per-(cell,band) biomass + `eff[P_Count=8]`,
  niche-local saturation spread, senescence → `MarineSnowField`. It is already a field of strain
  *means*, correct for life small enough that "color is the right representation."
- **Multicellular plants (new):** a small `PlantSpeciesState` registry (tens of records). Each =
  mean `BodyGenome` + mean `eff[]` (same `P_*` indexing) + a per-axis variance vector + a frozen
  formVec (`BodyVecM`) + ONE sparse `present[cell]` array (+ band for vertical placement) — the only
  per-cell data. Realized cell state = `mean + hash(cell,id)·√var`, regenerated on demand, never
  stored.

### One shared, already-latent body-plan
`BodyGenome`/`Measure`/`Mutate`/`Develop` (`BodyGraph.cs`) is **~95% kingdom-neutral today**:
`Segment` ("mass") + `Surface` ("flat plate") primitives, an open structural grammar
(jitter / grow / duplicate-diverge / prune), and `Measure()` already emits area/bulk/length/girth —
exactly the plant form descriptors. So: **ONE shared body-graph for all multicellular life**, plus
two tail-appended, gain-gated genes and one gated mouth:
- **sessility ∈ [0,1]** — promote the existing per-niche `SessileGate` constant to an evolved gene:
  `1` = rooted (no propulsion tax, integrity from substrate), `0` = free-swimming. The animal/plant
  split is just *which region of sessility you live in.*
- **tropism ∈ [0,1]** — a phototropic growth bias (tilts `Surface` parts toward light at develop
  time). The one genuinely plant-flavored rule, and it's a bias on existing transform math, not a
  new part.
- **`EnsureMouth` gated** — defaults to "needs mouth" (every animal byte-identical); a phototroph
  (`carnivory == 0`) skips the forced mouth, its Intake port inert until `carnivory > 0`.

Forms emerge from the genome: turf = a few low parts; fern/grass = `Surface` blades on a short stem;
tree = a deep `Segment` trunk + terminal `Surface` canopy via self-similar duplicate-diverge;
succulent = high-bulk low-area `Segment`; vine = a long low-girth `Segment` chain; roots = `Segment`
with `attach.y < 0`. **A root / leaf / trunk are arrangements, scales, and orientations of the two
existing primitives — not new part types.** Kingdom = a region of
{sessility, tropism} × {trophy + carnivory} × {Morpho form}, never a flag.

### Mean evolution + within-species variance
- **Mean** is scored, not per-individual-simulated: each slow timer, evaluate trial means at
  `mean ± √var` over the species' sparse occupied cells via the existing `EvalGrowth`/`GrowthAt`
  (minus grazing), and shift the mean toward the biomass-weighted best trial (a cheap gradient
  follow). Morpho effects (area → light gain, bulk → hold-station, sessility → propulsion-tax
  relief) are computed **once per species at speciation**, not per cell — the LOD-honest cost.
- **Variance** (the within-species diversity the owner wants): per-axis var maintained by a slow ODE
  `var += inflate·localHeterogeneity − shrink·var`, clamped `[floor, ceil]`. **The floor (>0) is the
  structural anti-collapse guard** — a species never becomes a single point even under sharp
  selection, so a gradient-spanning (e.g. intertidal) species stays diverse; render-time
  per-instance variation falls out of the same number.
- **Speciation** reuses the live cosine / `clusterArch` machinery verbatim: when a species' top-axis
  var goes bimodal, run a 2-means split on that axis, fork a new species at the secondary mode,
  freeze its archetype as a new `clusterArch` entry (dead-slot reuse), and shrink the parent's var.
  The same frozen-founding-archetype + open-ended-clusters + dead-slot-reuse pattern, triggered by
  within-species bimodality instead of per-birth cosine distance. High split threshold +
  min-founder-biomass + hysteresis prevent over-split.

### Carnivorous plants = the predation shape minus the chase
A sit-and-wait carnivore is already a reachable point in the shared genome: high sessility +
`carnivory > 0`, usually in a poor, high-prey niche. It feeds through the **existing** `preyMass`
hunt path, with one substitution — trap strength = Intake-port **gape × carnivory** (the trap
aperture), NOT the chasing acuity term used by motile predators (no agility for a rooted trap).
`carnUpkeep` (squared) still applies, so carnivory pays off only where productivity is low and prey
are dense — real carnivorous-plant ecology. Venus-flytrap / pitcher / sundew are emergent
`Surface` + gape arrangements, not enumerated types. **No new predation code.** Guardrail: the
`avail/(avail+4)` saturation already bounds a trap's bite so a rooted trapper can't over-drain a
cell; ramp `carnPlantGain` from a tiny value and watch `[TROPHY]`/`preyMass`.

### Real-life diversity, held apart and persistent
Diversity emerges open-endedly from the grammar's degrees of freedom (part count, branching topology,
Surface/Segment ratio, per-part size/orient/attach, sessility, tropism, trophy + carnivory, and the
per-species variance vector) — a high-dimensional morphospace, not a list. The **existing
anti-convergence stack** keeps radiations apart:
1. **niche-gated two-sided costs** so the cheapest body is never universally best — Surface area
   buys light but costs structural fragility / drag-when-motile; `SessileGate` already frees a rooted
   body from the propulsion tax, so a broad light-catcher isn't punished the way a motile sail is.
2. **exogenously-anchored `T_niche` optima** (broad-surface filterer, deep-shade efficient,
   structure-mat / holdfast, succulent storage, sit-and-wait carnivore-trap) anchored to the actual
   fitness terms (light vs depth vs exposure vs prey), not the survivor mean (the self-chasing-drift
   fix).
3. **asexual, no-gene-flow disruptive selection** — a lineage drifting toward a neighbor niche is
   outcompeted by the resident specialist, so radiations persist rather than blur.
4. **form-speciation + the variance floor** — distinct forms become distinct, frozen, named species;
   the floor keeps each internally diverse (no per-cell clones).

Calibration target: ~a dozen species over minutes, each niche **holding** over a multi-minute run
(the sea-to-land "ignition check"), not merely appearing once.

### Small creatures + the plankton boundary
The species-mean-field organism tier is the **general** model; the plankton field is a **special
case** (single-celled, color-represented) kept as a separate field for performance. The tier scales
**down** as well as up — a tiny low-part-count organism is a valid genome point — so small *motile*
creatures need not be forced into the plankton-field abstraction. **Plankton retirement is a later
possibility, not v1:** once the organism tier is mature and cheap, the smallest organisms can be
folded into it and the separate field retired. The single true boundary (decision **D-D**) is a mean
part-count / structure threshold the owner picks; a plant-species threshold near the live
`speciesThreshold` (0.80) is a candidate.

### Rendering the evolved forms (LOD-honest)
- **Data tier** = the per-species mean genome + variance + sparse presence, scored once at
  speciation — the cheap whole-world representation.
- **Embodiment tier** = a data-only `PlantScatter` (the sea-to-land Visuals component) that, for each
  cell in render range, instances capped plant bodies **sampled around the species mean**: develop a
  `PlantMeshBuilder` mesh from `meanGenome` jittered by `Mutate` at the species variance, so a stand
  shows variation, not clones. `PlantMeshBuilder` walks the **SAME** `PartGene` tree as the animal
  `CreatureBuilder.Develop` (Segment → trunk/stem, Surface → leaf/blade, Intake port → trap cup), so
  turf/fern/tree/vine/succulent emerge as literal geometry, not a trait-scaled proxy. Drawn with
  `Graphics.RenderMeshInstanced`, near cells a detailed mesh + far cells a billboard impostor;
  Forward-only; **no per-plant GameObject / collider / physics in v1** (you swim / walk through them,
  like soft kelp). Plankton stays ocean color / haze. **Single source of truth:** both tiers use the
  species-mean `BodyGenome` through the same `Measure`/`Develop` pair, so "named stalk, drawn as
  blade" is impossible.

### Sea-to-land morphology = a trajectory in the one body-plan
Submerged (low `Segment` / high flexible `Surface` — a kelp blade, area-driven light) → emergent (a
stiff dense `Segment` stalk breaking the surface, sessility high) → land (stem `Segment` up + leaves
`Surface` tilted up by tropism + **roots** `Segment` with `attach.y < 0` growing down, the Intake
port re-read as soil/water uptake). All three expressible by one grammar; the species mean evolves
along the existing **exposure field** (sea-to-land P2 `ExposureAt`) with `P_Emerge` a mean trait,
the variance bimodalises across the intertidal, and land species fork as ordinary speciation.
**Keep** the sea-to-land doc's shelf (P0), exposure field (P2), and band-0 land food (P4); **replace**
only its per-cell multicellular-plant strains. The **animal crossing is untouched** — it consumes
only exposure + band-0 food.

---

## Performance budget (a checked requirement, not a hope)
- Mean scored once per species at speciation, not per cell; Morpho measured once per species.
- Per-cell realized state = `mean + hash`, regenerated on demand, never stored — one sparse presence
  array per species is the only per-cell allocation.
- Meshes: cache one developed mesh per (species, LOD); re-develop only when the species mean shifts
  past a threshold on the ~8 s census cadence, never per-frame. Cost bounded by visible instances (a
  few thousand).
- Grazers reach plant biomass through an adapter over the existing
  `DensityAt`/`Deplete`/`ToughAt`/`ToxicAt` (one chokepoint); plankton stays the authoritative base
  so D/R guilds can't desync.
- Verify with `get_worst_cpu_frames` / `get_worst_gc_frames` per phase (not the fps HUD).

---

## Phased plan (byte-neutral first, then one ramped dial at a time)

- **P0 — species-mean-field scaffold (byte-neutral).** Add `PlantSpeciesState` (meanGenome, meanEff,
  var[], frozen formVec, sparse `present[cell]`+band) + a tiny registry holding ONE seed species,
  wired into NOTHING. Reuse `BodyGenome`/`Measure`/`BodyVecM`. Add a `Names.Length == P_Count` boot
  assert. *Verify:* memory-only; `[PLANT]`/`[LIFE]` byte-identical; assert passes.
- **P0b — BodyGraph neutrality (byte-neutral refactor).** Gate `EnsureMouth` on a sessility/trophy
  hint defaulting to "needs mouth"; confirm `Measure`'s area/bulk/length cover plant needs (they
  do) — add NO new descriptors. *Verify:* `[LIFE]` mass/parts/mouth/bulk byte-identical.
- **P1 — sessility + tropism genes (byte-neutral).** Tail-append `sessility=0`, `tropism=0` scalars
  (Clone'd/Mutate'd like `swimFreq`). Promote `SessileGate` to lerp from the gene behind
  `sessileFromGene` (default 0). `tropism` tilts `Surface` in `BuildSubtree` behind `tropismGain=0`.
  *Verify:* gene=0 + dials=0 → today's behavior exactly; animals byte-identical; ramp watching
  D-count.
- **P2 — mean evolution + variance maintenance (gated).** Trial-mean gradient follow via
  `EvalGrowth`/`GrowthAt`; var ODE on the slow timer, clamped `floor..ceil`. `meanShiftGain=0`,
  `varInflate=0` default. *Verify:* fitness anchored on exogenous light/depth; var histogram has a
  floor and neither collapses nor drifts; gains 0 inert.
- **P3 — species → grazer adapter.** Shim resolving (x,z,band) → dominant species' biomass
  (mean + hash), routed through the existing `DensityAt`/`Deplete`/`ToughAt`/`ToxicAt`. Plankton keeps
  its authoritative path. *Verify:* `[PLANT]`/`[TROPHY]` no boom-bust; D/R don't desync.
- **P4 — speciation by variance bimodalisation.** 2-means on the top-var axis forks a new species,
  freezing its archetype via dead-slot reuse, shrinking parent var. High split threshold +
  min-founder-biomass + hysteresis. *Verify:* census shows distinct plant species that HOLD over a
  multi-minute run; no collapse, no over-split spam.
- **P5 — `T_niche` plant optima + formFit repro bias.** Add exogenously-anchored plant niche rows
  (broad-surface filterer, deep-shade, structure-mat, succulent, carnivore-trap) + plant rows to the
  mean-normalized formFit. `formSelectionStrength` from 0. *Verify:* each niche HOLDS multi-minute;
  morphospace clusters separate + stable; total birth rate unchanged by the term.
- **P6 — carnivorous plants (`carnPlantGain` from 0).** Allow `sessility>0` + `carnivory>0`; route
  the trap's Intake gape to the existing `preyMass` hunt path with `huntStr = gape·carnivory` (no
  chase/agility term); `carnUpkeep` still applies. *Verify:* inert at 0; ramp tiny → sessile
  carnivores only in poor high-prey niches; `preyMass` stable.
- **P7 — `PlantScatter` + `PlantMeshBuilder` embodiment.** Instance plant bodies in the visible
  field, developed from `meanGenome` jittered to species variance via the shared `Develop` walker,
  GPU-instanced, near-mesh + far-impostor LOD, no per-plant GameObject/physics. Plankton stays haze.
  Cache one mesh per (species, LOD); re-develop on the ~8 s census cadence only. *Verify:* no
  draw-call/GC blowup (`get_worst_gc_frames`); a stand shows variation not clones; mesh matches the
  data-tier species.
- **P8 — sea-to-land morphological arc (folds onto species).** Drive the species mean along the
  exposure field with `P_Emerge` a mean trait: submerged blade → emergent stalk → land
  stem+leaves+down-roots, forking across the intertidal as ordinary speciation. KEEP the sea-to-land
  doc's shelf, exposure, band-0 food; REPLACE only its per-cell multicellular-plant strains. Animal
  crossing untouched. *Verify:* ocean byte-identical; coast greens only where high-`P_Emerge` species
  reach productive cells; no land mass-migration; the developed mesh shows the blade→stalk→stem
  transition.

---

## Decisions to confirm (with recommendation)

- **D-A unification depth:** ONE shared `BodyGraph` for all multicellular life **(rec)** vs a parallel
  plant grammar (duplicates Measure/Mutate/speciation/naming). → shared.
- **D-B sessility encoding:** a continuous evolved gene **(rec — matches "kingdoms are regions, not
  types"; ramp Move-suppression separately from tax-relief so a half-evolved sessility can't strand a
  motile lineage)** vs a discrete kingdom flag.
- **D-C variance term:** add per-species variance now **(rec — needed for real within-species
  diversity and per-instance render variation)** vs defer.
- **D-D single/multicellular boundary** ⟵ *needs owner input:* the one true cut — a mean part-count
  or structure threshold separating the plankton field from the plant-organism tier. Owner picks the
  metric + value (near the live 0.80 is a candidate).
- **D-F diversity budget** ⟵ *needs owner input:* how many plant species to allow (~a dozen) and the
  variance floor/ceil — this bounds how fine the radiation reads.
- **D-G mesh / perf budget** ⟵ *needs owner input:* how many distinct evolved plant meshes can be
  cached/instanced before the art/perf ceiling; v1 simple proxies, later art pass.
- **D-H scope / sequencing** ✅ *resolved (owner, 2026-06-26):* **plant-organism tier first** — build
  P0–P7 (the full species-mean-field organism model) before folding on the sea-to-land morphological
  arc (P8). Evolving plant organisms land in the ocean before the land transition.
- **D-I land trophy:** reuse `F_Photo` for land plants/grazers **(rec — no new trophy axis, no
  boom-bust to the guild census)**.
- **D-J naming:** a distinct plant genus lexicon (`-phyton` vs animal `-odon`) to stop cross-kingdom
  name leak; coin emergent/land genera (e.g. `Aerophyton`) now or stay nameless for v1.

---

## Constraints
Render Forward-only; **byte-neutral first**, then one ramped dial at a time (the economy is
boom-bust-sensitive and has no unit tests — verify live via the in-sim logs + `get_worst_*`); single
source of truth between the data record and the embodied mesh; no git attribution trailers.
