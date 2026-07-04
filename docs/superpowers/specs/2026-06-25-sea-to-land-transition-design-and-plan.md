# Sea-to-Land Transition — Design + Implementation Plan (full arc, mobility-driven animal jump)

> **UPDATE (2026-07-04) — plant representation changed; read before Part A.** Ordered roadmap: `plans/2026-07-04-sea-to-land-via-plant-organism-model.md` (master sequence).
> Owner decision: macroscopic plants are **organisms** (the `PlantSpeciesState` plant-organism-model, `plans/2026-06-26-plant-organism-model.md`), NOT plankton strains. So **Part A's strain-grid plant foundation is SUPERSEDED** — `P_Structure` cost→benefit (P1), `P_Emerge` on strains (P3), and land biomass held as a strain (P4-plant) are dropped; plant land-emergence is now the plant-model's **P8**. **What survives from this doc is the reduced FIELD SEAM** — shelf detection (`IsShelf`/`SeabedY`/`WaterDepthAt`, = benthic-plan Task 1 / P0), the **exposure field** (P2), and a **land-food hook** (P4) — because the plant-model P8 **and** the animal crossing both consume it. **Part B (the animal crossing) stands unchanged.** The strain grid is now plankton-only.

**Status:** design for owner approval (2026-06-25). Pending the open decisions (D0–D7) + spec review before any code.
**Supersedes/extends:** `2026-06-22-zone-barrier-breaching-design.md` (the plants-first sketch — this reconciles it to the LIVE code and adds the deferred *animal* crossing) and its phase-1 benthic plan. Source: design workflow `w8bly8xwb` (3-lens).

**Goal.** The full sea→land transition — plant foundation *and* the animal crossing — with the **mobility mechanism we just built** (Baldwin diet-directed assimilation + larval scatter) driving *when/how animals jump to land*. Emergent, not scripted; hard, not free; byte-neutral-first.

**Build state (verified):** the coastal/land arc is **designed but unbuilt** — no `IsShelf`/`P_Emerge`/exposure field/land-animal traits exist. `PlanktonField` is the banded **P_Count=8** field (the sketch's "6→7" is stale → it's **8→9**). `TraitSchema` is **F_Count=15** (incl. `F_Immune`). The Baldwin/scatter engine *is* built (this session).

---

## The unifying pattern

Both halves **clone the in-code pressure-barrier exemplar** (`OceanColony.cs` ~L1279-1303): a per-cell **gradient field** + a clamped **tolerance trait** paired to it + a **margin stepping-stone** + integrity drain + death + a **reward zone**. The new gradient is a per-cell **EXPOSURE field** (0=submerged … 1=aerial); the plant trait `P_Emerge` and the animal traits `F_Air`/`F_Desicc` **all read the same field**. Every new trait is tail-appended (auto-covered by the `P_Count`/`F_Count`-symbolic loops); every new term defaults to gain=0 (**byte-identical until ramped**), mirroring the existing `chemGain`/`virulenceA` discipline.

---

## Part A — Plant foundation (on the live banded P_Count=8 field)

- **P0 — Shelf detection (byte-neutral).** In the ctor sample loop (`sm` in hand): `colDepth[ci]=Max(0,-sm.height)` **in METRES from `-sm.height`, never `sm.waterDepth` (normalized 0..1 — the #1 units trap)**; `seabedY[ci]=sm.height`; dial `shelfDepth=25`; queries `IsShelf`/`SeabedY`/`WaterDepthAt`.
- **P1 — `P_Structure` cost→benefit on the shelf** (no `P_Count` change). Seed shelf founders with real structure (`InitStrain`: `IsShelf?0.4+0.3*rng:0.1*rng`). In `Tick` pass-1 a **cap-overshoot**: `capGrow=capB*(1+structCapGain*P_Structure*IsShelf)` but keep `sat=biomass/capB` vs the **base** cap → a structured shelf strain reaches `sat>1` and wins the pass-2 spread (a growth-*rate* boost would random-walk to 0). Gate structure diffusion across the shelf↔open boundary. `structCapGain=0` default.
- **P2 — The EXPOSURE field (the shared seam).** `exposure[cells]` 0..1; a cheap global `SetTide(phase)→tideY` (called beside `SetSun`); recompute only shelf+land cells on the amortized row schedule (deep is permanently 0, skipped). **Public contract: `ExposureAt(int cell)` / `ExposureAt(float x,float z)` → 0..1** — exactly what the animal arc reads.
- **P3 — `P_Emerge` (P_Count 8→9, appended at tail).** Edit ONLY the hand-written sites (rest auto-cover): the const line; `InitStrain` (seed low, like `P_Chemo`); `EvalGrowth` (above-water = full surface light + aquatic-grazer escape = REWARD; `−desicCost*exposure*(1−P_Emerge)` = COST; both gain-gated 0); `AverageEmerge()`; `NamePlant`'s `i<5` guard (D6); the `[PLANT]` log. Leave mutation/disperse/`StrainEffCopy`/`PerBand` untouched.
- **P4 — Land hostable + land food base.** `landProd[ci]=(!ocean[ci])?moisture*temp:0` (desert→0→stays bare). Relax the **three land-skip guards** to process land/emergent cells, cap gated on `P_Emerge*landProd`. **Store land biomass in BAND 0** so the existing `DensityAt`/`Deplete`/`ToughAt`/`ToxicAt` API addresses it unchanged. Land greens only where a high-`P_Emerge` strain reaches a productive cell.
- **P5 — Directional current dispersal** (biomass+eff downstream into empties). NOT an animal prereq; ship after.

---

## Part B — The animal crossing (zone-barrier shape vs the exposure field)

**Three new crossing traits (F_Count 15→18), each paired to the exposure field, each taxed by `InvestSum` (all discretionary — none is a trophy base):**
- **`F_Air`=15 (air-breathing):** `asphyxTax = 1 + airPenalty*exp*(1−clamp01(F_Air))`, folded into the burn beside `pressTax`. Gill-only in air → burns out. `airPenalty=0` default.
- **`F_Desicc`=16 (desiccation tolerance — the animal twin of `P_Emerge`):** the exact crush shape — `dryDamage=max(0, exp*(1−clamp01(F_Desicc)) − desiccMargin)` drains `c.integrity` at `dryRate` (heal in water); death via **new `RecordDeath` cause 5**. `dryRate=0` default.
- **`F_Limb`=17 (cross-media locomotion):** gates land travel **AND** land feeding. `landMobility=clamp01(F_Limb)` scales horizontal speed on emerged cells (fins flail on land) and gates land-graze intake — **the reward is locked behind the hardest trait → the structural enforcer of "hard."** Dead weight on water cells.

**Land trophy base — NO new trophy trait (recommended, D1).** Land plants are the same plant kingdom's emergent strains; a shore grazer eats them through the **existing** plankton-graze branch once it reads band-0 land biomass at an emerged cell → realized diet stays photo-base, maps to `F_Photo`. `TrophyOf`'s 3-way argmax is untouched → no boom-bust to the guild census/caps. The land commitment rides on `F_Air`+`F_Limb`, not a new trophy axis.

**Stepping-stone:** tide-driven exposure oscillation makes the shallowest cells submerge half the time → a low-trait animal survives the brief aerial phase, feeds wet, retreats (an amphibious band, exactly like `crushMargin`'s survivable pressure band). Intertidal (exp oscillates) → supratidal (~0.8) → land (=1); each step needs a little more of all three traits.

**Reward:** eat land plants (band-0 via the existing graze path); **escape aquatic predators** (`predPressure` is marine-grid-only → an emerged animal is off the predation layer, a refuge like the dark deep); the **empty continent** (a 4th `nicheCapFrac` land share = carrying-cap headroom).

**Embodiment — both tiers (LOD invariant holds).** *Far:* a land Ent stays pure data — `Move()` climbs a land-plant gradient, y clamped to terrain `HeightAt` instead of `seaY−1`, pays asphyx/desicc/upkeep, breeds, dies; no GameObject. *Near:* **extend `SwimmerBuilder`/`Swimmer`, don't fork** — a `grounded` flag (from exp + terrain height); when grounded set `rb.useGravity=true`+`detectCollisions=true` (lazy-add pooled colliders), kill `waterVel`, swap drag to ground-friction so the **same undulatory hinge wave crawls** (serpentine/salamander = the same anisotropic-reaction physics on a solid); `gait amp *= landMobility`.

---

## The mobility-driven jump (the headline) — the built engine retargeted

The vent-niche machinery, byte-for-byte, retargeted from a random vent column to the **shore margin**:

1. **Scatter (the jump trigger).** A `marginScatter` branch in `Reproduce` (default 0): scatter a fraction of offspring to a nearby `IsShelf`/intertidal cell, dest `y=HeightAt`/seabed, the **same distance-cost gate** (`scatterE>0.5`) as vent-scatter. Most pioneers die on the margin (no land food, or exposure kills them) — **the scatter cost is what keeps it hard.**
2. **Survival filter (the conjunction).** A scattered larva establishes ONLY if: (a) the lifted surface clamp lets it sit on the substrate (`exp>landThreshold && F_Limb>limbFloor`); (b) `F_Air` keeps asphyx sub-lethal AND `F_Desicc` keeps `dryDamage` below the drain; (c) land plants are present AND `F_Limb` gives enough `landMobility` to harvest + crawl. Only the rare pre-adapted seed-carrier (lucky `MutateEff` jitter) passes — a probabilistic **(place, time, genotype) alignment**, not a flag.
3. **Baldwin commitment.** Add `Src.Shore` (SrcCount 5→6) + one intake-accumulate line + map `Shore→F_Photo`; track per-creature `shoreFrac` (intake fraction earned at `exp>0`); in `Reproduce` after the trophy `AssimSlot`s add `AssimSlot(ce, F_Air, shoreFrac, baseMag, assimRate*crossAssim)` (+ `F_Limb`). A lineage that **lived feeding in the intertidal genetically commits toward air-breathing + limbs.** `crossAssim=0` default, hard-ceilinged like `assimRate`'s 0.25 (survivors commit; the colony doesn't mass-migrate).

**"When do they jump":** a coastal lineage already eats intertidal plants (`inSrc[Shore]>0` → the `inTransit`/`dietGap` telemetry flags it as the crossing-in-progress watch). Offspring scatter at `marginScatter`. A jitter-lucky seed-carrier passes the filter, eats, breeds; its children's high `shoreFrac` pulls `F_Air`/`F_Limb` up → the line assimilates onto land and radiates into the empty-continent cap. The jump fires at the alignment; `marginScatter` (attempt rate), `airPenalty`/`dryRate` (hardness), `crossAssim` (commit speed) set the rate — never a scripted event.

---

## Visuals — actual plants are actual geometry, NOT a haze

Plants are a **field** (data, whole-world); the visuals are the *rendering* of that field — the LOD invariant still holds (no per-plant objects/physics), but **the larger plants are rendered as real standing geometry, never a scaled-up color smear.** Only the genuinely *microscopic* plankton is color.

1. **Plankton (microscopic) → ocean color/haze** (as today — color IS the correct representation at plankton scale).
2. **Actual plants (kelp, seagrass, reeds, land vegetation) → real standing geometry via GPU INSTANCING.** A `PlantScatter` visualizer reads the field's per-cell biomass and emits instanced plant meshes (`Graphics.RenderMeshInstanced`, 1023/batch → thousands of plants in a handful of draw calls, GPU-bound, **no per-plant GameObjects or GC**) across the **whole visible range** — not a tiny near-camera radius. Each instance positioned in its cell, **scaled/tinted by the evolved traits** (height/density ∝ biomass × `P_Structure`; `P_Emerge` → above/below the surface; `P_Tough` → grey/armored; `P_Toxic` → purple). **LOD: near cells use a detailed mesh, far cells a billboard impostor — still plant-shaped, never a haze.** You swim through real kelp forests and see real coastal/land vegetation, scaling to the whole visible coast.
3. **Land greenness** (`VertexColorLit` terrain tint + `Minimap`, driven by land-plant field biomass) is kept ONLY as the **map-scale colonisation backdrop** (the broad "where has the field reached" readout, e.g. on the minimap) — the actual land plants are the instanced geometry of (2), not the tint.
4. **Strip `TreeScatter`'s decorative vegetation** (keep geology — rocks/outcrops); land plants come from the evolved field, instanced.

The plants stay pure field data; instancing renders it (no per-plant collision in v1 — you see them and swim/walk through them, like real soft kelp).

A "larger plant" (kelp, reed, tree) is just a taller/bigger proxy (scaled by biomass × structure × emerge) — same parameterized system, no special case. **v1** ships simple proxies (tapered fronds / low-poly); a later art pass swaps in nicer kelp/tree meshes — the LOD + form-follows-trait *system* is the design; mesh quality is iterable. Add a `PlantScatter` visualizer phase **per scope** (benthic proxies with P1; land/emergent proxies with P4) so the larger plants are visible as they evolve.

## Prerequisites

The animal arc consumes exactly **two** Lens-1 outputs that don't exist today:
1. **The EXPOSURE field** + the `ExposureAt` contract (read by `F_Air`/`F_Desicc`) — phase **P2**.
2. **The LAND FOOD BASE** — standing land-plant biomass in **band 0** of land/emergent cells, eatable through the **existing** graze path (no new feeding branch) — phases **P3+P4**.

**Minimal prerequisite triad** (if not building the full plant arc first): **P2 + P3 + P4** (plus **P0** for the scatter's landing-site sampling; **P1** sequences first as the substrate for emergent strains to evolve from). NOT prereqs: P5, the visualizers, the bare-land re-tone. A compile-safe stub option: define `ExposureAt`/land-biomass returning 0, so the animal scaffold compiles + stays byte-neutral until P2-P4 fill it (but don't ramp animal dials until the field is live).

---

## Phased plan (each byte-neutral-first, individually verified live)

| # | Phase | Verify (live) |
|---|---|---|
| 1 | **P0** shelf detection | `[PLANT]` shelf fraction 5–25%; field byte-identical |
| 2 | **P1** benthic `P_Structure` cost→benefit | shelf structure rises AND holds; offshore ~0; gain=0 inert |
| 3 | **P2** exposure field (shared seam) | no field-tick spike (`get_worst_cpu_frames`); deep=0/intertidal oscillates/land=1; byte-identical |
| 4 | **P3** `P_Emerge` (P_Count 8→9) | boot `P_Count` log; gain=0 byte-identical; emergent strains appear + hold, don't flood |
| 5 | **P4** land hostable + land food (band 0) | ocean byte-identical; coast greens only where high-`P_Emerge` reaches productive cells; `DensityAt(landcell,0)>0` |
| 6 | **A1** animal land-traits scaffold (F_Count 15→18) | static assert passes; new traits ~0; D/R unchanged |
| 7 | **A2** desiccation+asphyx barrier (cloned from pressure) | exp=0 byte-identical; high-trait survives an exposed cell, low strands+dies (cause 5) |
| 8 | **A3** land-graze intake (reward, `F_Limb`-gated) | inert at defaults; grounded high-`F_Limb` eats, finless can't; mix sums ~1 |
| 9 | **A4** lift surface clamps, substrate-aware | submerged byte-identical; no-limb drifter strands at waterline; no terrain tunneling |
| 10 | **A5** near-field land crawling embodiment | no collider-churn spike (`get_worst_gc_frames`); grounded avatar crawls, doesn't launch; far Ents stay records |
| 11 | **A6** Baldwin: `Src.Shore` + crossing-trait assimilation | mix sums ~1; crossAssim=0 byte-identical; ramp → shore lineages' children gain `F_Air`/`F_Limb`, no mass-commit |
| 12 | **A7** margin scatter — the jump trigger | marginScatter=0 byte-identical; ramp ~0.01 → a self-sustaining land population emerges unscripted; no `[BIRTHS]` runaway |
| 13 | **A8** land carrying cap + far land-sensing + telemetry | land pop bounded by its cap; far land Ents climb the land gradient; analytics byte-neutral |
| 14 | **P5** directional current dispersal (optional, last) | plant belts follow current; no unbounded coast pile-up |

---

## Calibration — keeping it HARD + the economy stable

**Hard is enforced structurally**, so tuning is a one-axis ramp: three traits must rise *together* (air + desicc + limbs, each independently lethal/gating); **no seeded land founders** (the colony must arrive by scatter+Baldwin); the scatter distance-cost kills most pioneers; the survival filter is a conjunction. **The hardness dial is `airPenalty`/`dryRate` — ramp UP to make it harder, never down.**

**Economy stability:** byte-neutral-first (every dial defaults to identity); ramp ONE dial at a time with a live verify between (small commits, no mega-commit). `Shore→F_Photo` puts land grazers under the existing per-guild density brake (can't run to maxCount); land gets its own 4th `nicheCapFrac` share but the brake stays ON; land feeding uses the same 1/N flux split (no lone-grazer runaway); `crossAssim` hard-ceilinged. Verify via `[PLANT]`/`[TROPHY]`/`[LAND]`/`[BIRTHS]` + `get_worst_cpu/gc_frames` (not the fps HUD). **Ignition check:** each niche must HOLD over a multi-minute run, not just appear. **Ramp order:** `airPenalty`/`dryRate` (hardness) → `marginScatter` (attempt rate, from ~0.01) → `crossAssim` (commit, from 0.05).

---

## Open questions (owner decisions)

- **D0 — Scope.** Full plant arc (P0–P5) then animals, OR **minimal triad (P0→P2→P3→P4) → straight to the animal crossing**, deferring P1/P5/visualizers? *Rec: minimal triad — the animal jump is the headline and only needs exposure+land food.*
- **D1 — Land trophy.** New 4th trophy trait (`TrophyOf` 4-way, boom-bust risk) OR **reuse `F_Photo` eating emergent plants** (no new trophy axis)? *Rec (both lenses): reuse `F_Photo`.*
- **D2 — Crossing-trait count.** **Three** (`F_Air`+`F_Desicc`+`F_Limb`, F_Count 18, most faithful + hardest) OR collapse desiccation into `F_Air` (F_Count 17, simpler)? *Rec: three.*
- **D3 — Ignition safety.** Strictly scatter-only arrival (hardest, faithful) OR seed a few pre-adapted coastal founders as a **testability scaffold** (removed once the emergent path is confirmed)?
- **D4 — Ground collision.** Single shared ground-plane collider (cheap) OR streamed per-chunk terrain colliders (accurate slopes, more CPU)? *Rec: shared plane first.*
- **D5 — Crossing sites.** Tide **cradles** only (cheap, legible "watch-this-spot") OR the **whole continuous shelf** crossable (more organic)?
- **D6 — Naming.** Name a `P_Emerge` plant genus (*Aerophyton*) + terrestrial/amphibious animal genera, or stay nameless for v1?
- **D7 — P_Count safety.** Add a plant-side `Names.Length==P_Count` boot assert (the plant side lacks `TraitSchema`'s guard) to catch a future miscount?

## Global constraints
- NO git attribution trailers. Render Forward-only. LOD invariant (data tier abstract; embodiment near-field only). `P_Count`/`F_Count` enumeration discipline. Byte-neutral-first; ramp one dial at a time; verify live (no unit tests). Economy is boom-bust-sensitive.
