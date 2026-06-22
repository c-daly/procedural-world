# Zone-Barrier Breaching — Design (flagship: the coastal & terrestrial transition, plants-first)

**Status:** design, approved-in-principle 2026-06-22 (pending spec review).
**Builds on:** the LOD ocean ecology + trait architecture ([[planet-simulation-direction]]), the sun-plankton + marine-snow economy (`2026-06-22-sun-plankton-marine-snow.md`), organism-model-v2 incl. the banded plant kingdom (`2026-06-22-organism-model-v2-design.md`), and the near-field hunting arc (`2026-06-22-near-field-hunting-design.md`). Related research: `2026-06-22-visual-legibility-research.md`.

---

## Part I — The principle: the sim is a story of breaching zone barriers

The world is partitioned into **zones** separated by **barriers** — boundaries/gradients between regions with different conditions, where one side is harsh and *under-exploited*. The sim's whole drama is lineages evolving the means to **breach a barrier** and radiate into the emptier zone beyond it.

Every barrier follows the same shape (the trait-architecture laws):

> **gradient** + a **crossing trait** (paired to a field, costing upkeep) + a **reward** (access to an under-exploited zone) + a **stepping-stone** (an intermediate gradient that makes partial crossings survivable).

The pressure-both-ways model is the **existing exemplar** of this pattern and the template the rest generalizes: too deep crushes, too shallow decompresses (`OceanColony.FarTick`), so `F_Press` is the trait that lets a lineage hold a depth band, and crossing into a new depth zone is a real, costly commitment.

### The barriers in this world

| Barrier (zone ↔ zone) | Crossing trait | Reward beyond it | Status |
|---|---|---|---|
| Depth / pressure (shallow ↔ deep) | `F_Press` + density | the deep, its vents & snow | **exists** |
| Light (photic ↔ aphotic) | dark senses (`F_Smell`/`F_Lateral`/`F_Electro` vs light-gated `F_Sense`) | feeding/hunting in the dark | **exists** |
| Trophic base (sun ↔ vent ↔ detritus) | `F_Photo` / `F_Chemo` / `F_Detritus` | a separate energy economy | **exists** |
| Predation (prey ↔ predator) | `carnivory` + acuity vs `bulk`/evasion | meat | **in progress** (hunting arc) |
| Drift ↔ root (pelagic ↔ benthic) | `P_Structure` | the lit, current-swept shelf | **this doc, Part II.B** |
| Water ↔ air, sea ↔ land (the surface) | `P_Emerge` (desiccation) + the exposure field | full light, escape from aquatic grazers, the land | **this doc, flagship** |
| Sea → land for **animals** | air-breathing + cross-media locomotion (reuses the exposure field + the land food base) | the whole continent | **downstream doc** |
| (future) fresh ↔ salt; biome ↔ biome on land | (a tolerance trait, same pattern) | new ranges | **hooks only** |

The architecture this doc adds is deliberately **general** — a "zone" carries its conditions, a per-cell field encodes the gradient, a paired trait gates the crossing — so future barriers (the animal sea→land crossing first) slot into the same machinery rather than each being bespoke.

---

## Part II — Flagship: the coastal & terrestrial transition (plants-first)

**Why plants first:** plants make landfall before animals, and it is comparatively *easy* for them — autotrophs bring their own food (and the resource gradient *favors* land: full light, ~10⁴× faster CO₂ diffusion), they're sessile so there's no locomotion to invent, and their ancestors already straddle the damp margin. So the plants green the coast and march inland first, building the **food base and the air/exposure field** that later make the (hard) animal crossing survivable. Calibration follows: **plant crossing low-friction; animal crossing hard.**

### A. The coastal interface — zone shape: **both**

- **Continuous shelf (substrate):** store per-cell terrain `waterDepth` at field init (`PlanktonField` already samples the terrain per cell for `ocean[]`; capture depth in the same pass). A cell is **shelf** where `ocean && waterDepth < shelfDepth` — shallow enough that the seabed is lit and reachable. Benthic plants can root on *any* shelf cell.
- **Designated tidal "cradle" zones:** additionally pick a handful of coastal sites (modelled like `food.Vents` — seeded, named, warp-visitable) where tides run and crossing pressure concentrates. The continuous shelf gives organic coastal greenery everywhere; the cradles are the legible, high-drama places to watch the crossing happen.

### B. Benthic niche — open the drift→root barrier (`P_Structure`)

Today `P_Structure` is a pure growth *cost* (`structureCost`), so selection drives it to zero everywhere (confirmed in `PlanktonField`). **Flip its sign on the shelf:**

- **Open water (deep cell):** structure stays a cost → drifting phytoplankton win (low structure), as now.
- **Shelf cell:** structure becomes a *benefit* — anchoring captures more light/space, e.g. `g *= (1 + structureGain · P_Structure)` (or it raises the local cap). High-structure strains out-saturate the drifters *there* and win the saturation-based colonisation contest.

Selection then **self-segregates** rooted macrophytes (shelf) from phytoplankton (offshore) with no scripting. **Seed high-structure benthic founders** on the shelf / in the cradles (like the drift/vent/detritus guilds), or the niche never ignites (founders start at ~0 structure).

**Visualization (the legibility payoff):** render strains by `P_Structure` — high-structure shelf biomass as **standing seabed scatter** (kelp/seagrass; the same surface-scatter approach as land vegetation), low-structure as **water color/haze**. Form follows the evolved trait.

### C. Real tides — the crossing engine

A gentle **real tidal oscillation** (a small periodic sea-level term, applied within the cradle zones) makes the shallowest cells alternately submerge and **expose**. That periodic exposure is the genuine engine that historically forced life ashore: it creates the **stranding + desiccation pressure** that gives `P_Emerge` (below) something to pay for. Confined to the cradles, it's cheap. Tides feed the **exposure field** (D/E).

### D. Current-driven seed dispersal

Rooted plants can't move, so they throw seeds into the current. Today "dispersal" is an *undirected* trait-blend to the fittest neighbour and `PlanktonField` doesn't even know the current exists. Change it:

- Inject `OceanField` (the gyres are near-static → **precompute a per-cell current direction at init**; cheap, no per-tick field lookup).
- Make dispersal **directional**: deposit a seed downstream = a little **biomass + the parent's `eff`** into the current-pointed cell, which then grows if conditions suit. This colonises *empties* (new shelf, freshly-exposed, land) and follows the flow — so colonisation piles onto coasts, and the current becomes **visible** as plant belts.

### E. Emergence — open the water→air barrier (`P_Emerge` + the exposure field)

Introduce a per-cell **exposure** field: `0` = always submerged, oscillating in the intertidal (driven by tide vs local surface height), `1` = fully aerial (land). This is the unifying surface gradient.

- New plant trait **`P_Emerge`** (desiccation tolerance) paired with the exposure field.
- **Reward above water:** full light (no Beer-Lambert attenuation) **+** escape from aquatic grazers.
- **Cost:** desiccation damage scaled by `exposure · (1 − P_Emerge)`.

So tide-exposed and land cells select for `P_Emerge`; submerged cells don't. The lineage creeps up the exposure gradient until it's **poking out of the water** (emergent reeds/mangroves/marsh), then onto land. **The exposure field is shared** — the downstream animal crossing reuses it for air-breathing/desiccation.

### F. One plant field, sea → land

Land cells are currently skipped (`if (!ocean[ci]) continue`, biomass 0). Make them **hostable**, gated by `P_Emerge` + a **land productivity cap** = light × **moisture** × **temperature** (all already on the terrain — the Whittaker climate the shader paints). A desert stays bare because its cap is ~0, not because plants are forbidden. **Land plants are the same kingdom's emergent strains that crossed** — no separate land-plant system.

### G. Strip decorative land vegetation; land color from the field

- Disable `TreeScatter`'s **vegetation** passes (trees/cacti/shrubs/bushes/grass); **keep geology** (boulders, rocky outcrops, terrain). Decorative `wolves` are the animal-side equivalent (pre-placed land fauna) — remove for consistency now or with the animal arc (owner's call; flagged).
- **Land's green is in the terrain shader, not the objects** (`VertexColorLit` biome blend from vertex-color temp/moisture; the `Minimap` likewise). So re-tone unvegetated land to **bare mineral substrate** (rock/soil/sand), and **drive greenness from the evolved plant field's land biomass** — the mirror of ocean-color = phytoplankton. The land then greens *only where the plant kingdom actually reaches*, and the green creeping up from the coast becomes the colonisation readout.

### H. Calibration

- **Plant crossing low-friction:** the above-water reward should be enough to pull rooted shelf strains up and out, gated only by a *modest* `P_Emerge` their intertidal ancestors already drift toward. Don't over-gate — the green should creep ashore on its own.
- **The "conquest" is free:** height/inland spread is just `P_Structure` continuing to pay above water (taller emergents out-shade shorter ones) — no new mechanic.
- **Animal crossing stays hard** (downstream): cross-media locomotion + finding food.

### Sediment from snow — **hook only (v1: out)**

Keep substrate to **shallow + `P_Structure`** for v1. Leave the hook: a per-column `sediment` field fed by un-remineralised marine snow (with a burial sink so it stays bounded, like the rest of the snow economy) would later give a **soft (mud) vs hard (rock)** substrate axis — seagrass roots in sediment, kelp grips rock. Abstract the substrate query (`SubstrateAt(cell)`) so sediment can refine it later without reworking the niche.

---

## Data structures / files touched

- **`PlanktonField.cs`** — store per-cell `waterDepth` (shelf detection, `SubstrateAt`); `P_Structure` cost→benefit on shelf; inject `OceanField` + precomputed per-cell current dir; directional **biomass + eff** dispersal (colonise empties); new trait **`P_Emerge`** (`P_Count` 6→7); the **exposure field** (per cell, from tide vs local surface); land cells hostable + land productivity cap (light×moisture×temp via `WorldSampler`); benthic + emergent **founder seeding** hooks.
- **Tides** — a small oscillating sea-level term within cradle zones (a `TidalField`/`Atmosphere` addition) feeding the exposure field. Cradle zones chosen like `food.Vents`.
- **`OceanColony.cs`** — owns the plant field; seed benthic/emergent founders at cradles; drive the benthic/land surface-scatter visualizer; expose colonisation metrics.
- **New surface-scatter visualizer** — standing seabed/land vegetation keyed to `P_Structure` × biomass × `P_Emerge` (one system, both surfaces). Forward-tagged materials.
- **`TreeScatter.cs`** — disable vegetation passes (keep geology); (optionally) drop wolves.
- **`VertexColorLit.shader` + `Minimap.cs`** — land color/greenness driven by plant-field land biomass; bare mineral until colonised.
- **`Narrative.cs`** — name benthic / emergent / land plant genera (extend `NamePlant`).
- **`Dashboard.cs` / analytics** — `P_Structure` distribution, colonisation front (first emergent strain, first land cell, % coast/land greened), plant radiation.

**`P_Count` is load-bearing** (6 → 7 for `P_Emerge`): every hand-written plant-eff enumeration (`InitStrain`, the growth-cost line, mutation, `StrainEffCopy`, the `Average*`, `Narrative.NamePlant`, any `Dashboard` guard) must be updated together — mirror the `F_Count` discipline from the sun-plankton work.

## Phasing (each verified in-sim)

- **Phase 1 — Benthic niche + visualization** (drift→root): shelf detection, `P_Structure` cost→benefit, benthic founders, standing-plant scatter. *Verify:* kelp/seagrass appear on shallow shelves, phytoplankton offshore, `P_Structure` rises only on the shelf.
- **Phase 2 — Current-seed dispersal:** directional biomass+eff dispersal. *Verify:* strains spread along the flow and colonise empties; visible coastal belts.
- **Phase 3 — Tides + emergence** (water→air): tidal oscillation + exposure field + `P_Emerge` (reward/cost). *Verify:* plants poke out of the water in the cradles; `P_Emerge` rises under tidal exposure.
- **Phase 4 — Land colonisation + bare-land rework:** land cells hostable + land productivity; strip `TreeScatter` veg; land color from the field. *Verify:* green creeps from coast onto land; bare mineral land elsewhere; minimap reflects it.
- **Downstream (own doc) — the animal sea→land crossing:** remove the surface clamp + near-field gravity/terrain collision, reuse the exposure field for air-breathing/desiccation, eat the land plants, crawl via the existing undulatory gait on a collidable substrate.

## Verification

Runtime, no unit harness (consistent with all prior Life work): `check_compile_errors` → `play_game` → seed/observe (warp to a cradle; `get_unity_logs` for the new `[PLANT]`/colonisation lines) → screenshot → tune dials. The analytics readouts above make each phase observable; fast-forward to compress the many-generation arcs.

## Risks / open questions

- **Ignition:** the benthic and emergent niches won't start without seeded founders (structure/emerge start at ~0). Highest-risk single thing.
- **Tuning, not rearchitecting:** new terms (`structureGain`, `shelfDepth`, tide amplitude/period, `P_Emerge` reward/cost, dispersal/land-productivity rates) are inspector dials; the field economy was tuned, so go soft. Watch for colonisation runaway *or* stall.
- **`P_Count` discipline** (6→7) — silent desync if any enumeration is missed.
- **Tides + exposure are new** — keep confined to cradles + cheap.
- **Coordinate with the just-landed banded `PlanktonField`** — build on the current API.
- **Aesthetic interim:** land is bare until the green reaches it (possibly long) — accepted trade.

## Decisions made (this brainstorm)

- The doc's frame is **breaching zone barriers everywhere**; the coastal/terrestrial plant crossing is the flagship instance, generalised so other barriers (animal sea→land next) reuse the machinery.
- **Plants first**, low-friction; animals later, hard.
- **Benthic niche** = `P_Structure` cost→benefit on the shelf; standing-scatter visualization.
- **Zone shape = both** (continuous shelf + designated tidal cradles).
- **Real tides** (gentle, in the cradles) drive the exposure field.
- **Current-driven seed dispersal** carrying biomass + eff.
- **Emergence** = `P_Emerge` + a shared exposure field (reward: light + grazer-escape; cost: desiccation).
- **One plant field sea→land**; land cells hostable, gated by `P_Emerge` + land productivity.
- **Strip decorative land vegetation**; land greenness driven by the evolved field.
- **Sediment from snow = hook only** (v1 out; substrate query abstracted).

## Global constraints

- **NO git attribution trailers** (user CLAUDE.md).
- Render pipeline **Forward-only** ([[render-pipeline-forward-only]]); scatter/terrain materials authored for `UniversalPipeline` Forward; any capture `CopyFrom Camera.main`.
- `OceanColony`/field public fields are **serialized in the scene** — new dials use code defaults; existing-field defaults are inert (set via inspector/`set_property`).
- **LOD invariant:** abstract data tier, physics near-field only. The plant kingdom is a field; benthic/land vegetation is its visualization, not per-plant physics.
- **`P_Count` enumeration discipline** as above.
