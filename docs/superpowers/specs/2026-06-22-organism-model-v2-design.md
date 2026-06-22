# Organism Model v2 — "Morphology Earns Its Keep", Two Kingdoms

**Status:** design, approved 2026-06-22 (pending spec review)
**Supersedes/extends:** the LOD ocean ecology + trait architecture ([[planet-simulation-direction]]); builds directly on the sun-plankton + marine-snow work (`2026-06-22-sun-plankton-marine-snow.md`).

## Goal

Make every body feature earn its keep through a *distinct* function — nothing does everything — across **two evolvable kingdoms**:

- **Animals (heterotrophs)** — feed through **mouths**, defend through **solid bulk**, swim through **surfaces**, perceive through **sense organs**.
- **Plants (autotrophs)** — a *new* evolvable kingdom: plankton stops being a 2-defense grid and becomes evolvable **strains** with a full plant trait-vector, stratified by **depth bands**, competing for **light**, radiating into distinct named lineages just like the animals.

This fixes two concrete defects in the current build and realises a long-standing direction:
1. **Whole-body feeding** — animals currently feed in proportion to *total flat-plate area* (`SurfaceArea()`), i.e. their entire skin is a mouth. → giant flat "filter sheets" evolve.
2. **Size ≠ armor** — predation `defense = 1 + sizeDefense·mass` treats a tissue-thin sheet as armored because `mass` is just summed volume. → free gigantism (big = safe at no real cost).
3. **Plankton is inert as an organism** — it only evolves `tough`/`toxic`; the photosynthetic strategy (big-and-flat for light, depth choice, r/K) isn't modelled, and a single strain homogenises whole regions.

## Core principle

A feature's *function* is determined by **what kind of part it is**, and each function is **paired with a field** and **costs upkeep** (the two trait-architecture laws). The same flat plate means "light capture" on a plant and "swimming lift" on an animal; it is **never** food intake or armor.

| Feature | Animal function | Plant function |
|---|---|---|
| Flat **surface** plate | swimming lift / thrust | **light capture** (photosynthesis) |
| **Mouth** (Intake port) | **feeding** capacity | — (plants don't ingest) |
| **Solid bulk** (thick, dense segments) | **predation defense** + structure | **structure** (hold position vs current/sinking) |
| **Sense** organ (Sense port) | perception | — |

---

## A. Animals — fix the function→form mapping

### A1. Feeding ← mouths (Intake ports)

The genome already has `PartGene.port ∈ {None, Intake, Sense}` (see `BodyGraph.cs`), but it is **entirely inert** — only cloned, never set by mutation, never read. Activate it for intake.

- **New genome method** `BodyGenome.IntakeCapacity()` — Σ over parts with `port == Intake` of the part's gape `max(0.1, size.x)·max(0.1, size.z)` (cross-section). Mirrors the existing `EstimateMass`/`SurfaceArea` walks (same 28-part / depth-6 caps, mirroring).
- **Data tier:** cache `Ent.mouth = g.IntakeCapacity()` at birth (alongside `mass`, `area`).
- **Feeding rewire:** in `OceanColony.FarTick`, replace the `feedArea` term (currently `0.6 + 0.4·area/feedAreaRef`) used by the photo / chemo / snow feeding blocks with a mouth-driven factor `feedCap = clamp(mouth / mouthRef, 0, mouthCapMax)`. `mouth == 0 ⇒ feedCap 0 ⇒ cannot eat` (intended).
- **Founders born with a mouth:** `BodyGenome.Random` guarantees ≥1 `Intake` part (e.g. set one child's `port = Intake` with a sane gape). `StarterEff`/founder genomes inherit this.
- **Mutation can evolve mouths:** add port mutation to `BodyGenome.Mutate` — with small probability flip a part's `port` between `None`/`Intake`/`Sense`, and jitter an Intake part's `size` (gape). This is the *only* way intake capacity changes, so it is under selection.
- **New dials:** `mouthRef` (gape that yields ~1× feeding), `mouthCapMax` (saturation).

**Effect:** feeding scales with dedicated mouths, not skin. A flat sheet with no mouths starves; growing flat plates no longer increases intake.

### A2. Defense ← bulk (not flat mass)

- **New genome method** `BodyGenome.Bulk()` — Σ over `Segment` parts of `volume · density` (thin `Surface` plates contribute ~0). Cache `Ent.bulk = g.Bulk()` at birth.
- **Predation rewire:** in the predation-death block, `defense = 1 + sizeDefense · c.bulk` (was `· c.mass`). Metabolism stays on **total mass**, so investing in armoring bulk is genuinely expensive.

**Effect:** a tissue-thin sheet (low bulk) is *not* armored — predators check it; armor requires thick, dense, costly tissue. Gigantism stops being free; small-fast, big-armored, and flat-filter morphs become distinct viable niches. (Removes the current free "size = safe.")

### A3. Sense (optional, low priority)

Tie `Sense`-port presence to a small bonus on the existing `F_Sense`/perception, so eyes/organs are *placed* parts rather than a free scalar. Deferred unless cheap; not required for the kingdom split.

---

## B. Plants — a new evolvable kingdom (field-strains × depth bands)

### B1. Representation

`PlanktonField` becomes a stack of **depth bands** per column. For an `N×N` horizontal grid with `B` bands (default `B = 3`: surface / mid / deep), each cell-band holds a **strain**:

```
struct Strain {            // per (x, z, band)
    float biomass;          // standing crop
    float[] eff;            // plant trait-vector (see B2)
    // band index gives depth; depth = bandDepth[band]
}
```

Arrays are `N·N·B`. At `N=256, B=3` that is ~197k cells — the same order as the current 256² grid the `Tick` already walks; acceptable (the data tier already does O(N²) per FixedUpdate).

### B2. Plant trait-vector (each paired with a field, each costs growth)

| Trait | Paired field | Effect | Cost |
|---|---|---|---|
| `F_Light` | sunlight (Task-1 insolation × depth attenuation) | ↑ growth from available light | structural upkeep / fragility |
| `F_Structure` | current + sinking | holds the strain in its band (resists current sweep & sinking); enables the deep bands | slows growth |
| `F_Tough` | grazer `F_Crack` | mechanical armor (existing `tough`) | slows growth |
| `F_Toxic` | grazer `F_Detox` | chemical defense (existing `toxic`) | slows growth |
| `F_Growth` | open water (empty capacity) | intrinsic regrowth rate (r-strategy) | trades against defense/structure |
| `F_Disperse` | empty neighbor cells/bands | rate of spread to neighbors | trades against local growth |

(Band membership is a property of the cell-band, not a continuous trait — a strain *is* in a band; dispersal can seed adjacent bands.)

### B3. Growth model

Per cell-band each tick:

```
light_band = Insolation(x, z, t) * exp(-depth_band / lightK)     // Task-1 sun × Beer-Lambert depth falloff
g = baseGrowth * (1 + lightGain * F_Light) * light_band
      * (1 - defenseCost * (F_Tough + F_Toxic) - structureCost * F_Structure)
biomass += g * biomass * (1 - biomass / cap_band) * dt + seed
```

- `Insolation` reuses Task-1's `|cos lat| × season × diel`.
- Deep bands get little light ⇒ only `F_Light`-efficient, low-growth, structure-bearing strains persist there (the deep chlorophyll-max niche). Surface bands favour fast flimsy bloomers.

### B4. Niche-local spread + mutation → diversification (the key requirement)

Replace today's "densest neighbor overwrites this cell's defenses" (a **global homogeniser**) with **fitness-local colonisation**:

- A neighbor strain colonises a cell-band only if its **realised growth *in this cell-band's conditions*** beats the incumbent's. A surface strain carried into the deep grows poorly there ⇒ doesn't take over ⇒ divergent lineages persist side by side.
- Mutation jitters the full `eff[]` per cell-band (like the animal `effMut`), plus rare band-hops via `F_Disperse`.

**Result:** strains radiate into distinct plant lineages occupying different niches (bright-surface bloomer, dim-deep shade strain, armored, toxic, structure-heavy mat). They are classified + **named Linnaean-style** (extend `Narrative` with plant genera/species from the plant `eff[]`) and shown in the Evolution tab as a **plant radiation** beside the animals.

### B5. Naming

`Narrative.NamePlant(eff)` → genus from the dominant strategy (e.g. *Heliophyton* bright-surface, *Bathophyton* deep-shade, *Thoracophyton* armored, *Toxiphyton* toxic), species epithet from the standout trait. Census groups plankton strains for the Evolution tab.

---

## C. Coupling (animals ↔ plants)

- **Depth-matched grazing:** a grazer feeds on the **band nearest its depth** (`bandOf(seaY − pos.y)`). Surface drifters eat the surface band; deeper grazers reach the deeper living strains. This couples the animal vertical structure (already driven by buoyancy/baro/pressure) to the plant vertical structure.
- **Palatability** stays the existing two-axis match: plant `F_Tough` ↔ grazer `F_Crack`, plant `F_Toxic` ↔ grazer `F_Detox`.
- **Marine snow** unchanged in spirit: sourced from plant **senescence** (the ungrazed surplus, now per-band) + animal corpses (trophy-aware `SinkCorpse`). Deep bands' senescence feeds the detritivores below them directly.
- **Feeding magnitude** = `grazeRate · grazeable_band · palat · F_Photo · feedCap(mouth) · herb` — i.e. the A1 mouth factor multiplies the existing band-grazing.

---

## Data structures / files touched

- `BodyGraph.cs` — add `IntakeCapacity()`, `Bulk()`; add port + gape mutation to `Mutate`; guarantee a mouth in `Random`.
- `OceanColony.cs` — cache `Ent.mouth`, `Ent.bulk`; rewire feeding (mouth factor) and predation defense (bulk); depth-band grazing; dials (`mouthRef`, `mouthCapMax`).
- `PlanktonField.cs` — restructure to `N·N·B` strains with a plant `eff[]`; band depths + light attenuation; growth model; niche-local spread; mutation; band/strain queries (`DensityAt(x,z,depth)`, `GrazeBand`, senescence per band).
- `Narrative.cs` — `NamePlant(eff)` + plant descriptions.
- `Dashboard.cs` — plant radiation in the Evolution tab; plant trait readouts in LIFE/WORLD.

## Phasing (one spec, three implementation phases — each verified in-sim)

- **Phase A — animal morphology** (mouths → feeding, bulk → defense). Small, self-contained, *fixes the gigantism now*. Verify: size diversity returns (range of masses), flat-no-mouth bodies starve, predation concentrates on low-bulk prey.
- **Phase B — plant kingdom** (field-strains × depth bands, trait-vector, growth, niche-local spread, naming). Verify: plankton density still feeds the animals; a plant radiation appears (≥3 plant genera by niche); deep bands hold distinct strains.
- **Phase C — coupling** (depth-matched grazing, per-band senescence → snow). Verify: vertical niche partitioning for both kingdoms; the three animal guilds + plant radiation all coexist; fps holds at the 10k cap.

## Verification

No unit-test harness exists (consistent with all prior Life work). Each phase is verified at runtime via the Coplay MCP: `check_compile_errors` → `play_game` → read `[LIFE]`/`[NAME]` logs + the F2 panel → tune dials. Watch population coexistence, the radiation (animal + plant), and fps.

## Risks / open questions

- **Plant homogenisation** — if niche-local spread is too weak, one strain still dominates; if too strong, no spread at all. Tunable; start conservative (colonise only on a clear local-fitness win).
- **Band count B** — start at 3; more bands = finer structure but ~B× cost.
- **Performance** — `N·N·B` plant tick + per-band grazing lookups. Keep band lookups O(1); profile at 10k animals.
- **Founder mouths** — every founder genome must have a mouth or the whole population starves on day 1 (covered in A1, but the highest-risk single bug).
- **Backward compatibility** — existing animal `F_Photo/F_Chemo/F_Detritus` trophy logic is unchanged; only the *feeding magnitude* (mouths) and *defense* (bulk) terms change, plus where the plankton biomass is read (per band).

## Global constraints

- NO git attribution trailers (user CLAUDE.md).
- Render pipeline Forward-only ([[render-pipeline-forward-only]]); any capture `CopyFrom Camera.main`.
- OceanColony public fields are **serialized in the scene** — changing a code default for an existing public field is inert; set via inspector/`set_property` + save. New fields and plain-C# class fields (`PlanktonField`, etc.) use code defaults.
- LOD invariant: data-tier abstract, physics near-field only.
