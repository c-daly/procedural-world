# Visual Legibility — Research & Options (creatures · ocean · kills)

**Status:** research / options (NOT an approved spec). Captured 2026-06-22 from a grounded read of the codebase + the live sim.
**Scope:** strategies to make the sim *readable* — what a creature is, what an area of sea is like / what grows there, and when one animal kills another — and how each works with the existing code (or what it would change and the side-effects).
**Related:** the **kill-visibility** thread here was taken forward into its own design + plan — `2026-06-22-near-field-hunting-design.md` and `plans/2026-06-22-near-field-hunting-phase1.md`. The **creature-look** and **ocean-legibility** threads below are **not yet built**.

> Line numbers are approximate — `OceanColony.cs` and the plankton stack are actively evolving; anchor by method/landmark when implementing.

---

## The rails every option rides on

- **URP Forward-only** (`Assets/Settings/PC_RPAsset.asset`, `m_RendererType: 1`). Custom shaders are invisible under Forward+ ([[render-pipeline-forward-only]]). Author for `UniversalPipeline` Forward (or use `Sprites/Default`, as the haze does) and verify under the active asset.
- **LOD budget.** Only ≤150 near-field avatars are GameObjects (`OceanColony.maxAvatars = 150`, `nearRadius = 110`); the other thousands are pure `Ent` data. So **per-creature rendering is cheap (≤150)**; anything regional must read the field arrays (256²×bands), not iterate creatures.
- **Serialized public fields.** `OceanColony` public dials are serialized in the scene — new fields use code defaults, but changing an existing field's default is inert (set via inspector/`set_property`).
- **In-flight refactor.** The banded plant kingdom (`PlanktonField` strains × depth bands) + a death-metrics layer recently landed; anything reading plankton/snow must target the banded API (`DensityAt(x,z,band)`, `BandOf`, `StrainEffCopy`, `PlantCensus`).

## What it looks like today (grounded in 3 live frames + code)

- **Deep frame:** a lone drifter reads as a pale arrow at distance — actually a cluster of stretched cubes on hinge joints; vast empty seabed.
- **Photic frame:** green plankton-haze motes under a sunset-lit surface — **the only environmental cue underwater**.
- **Above-water frame:** grassy hillside + scattered bushes + a lake — land is already biome-legible.

Three concrete gaps in code:
1. **Creatures are literal cubes.** `SwimmerBuilder.Develop` and `CreatureBuilder.BuildSubtree` both `GameObject.CreatePrimitive(PrimitiveType.Cube)` (`SwimmerBuilder.cs:~94`, `BodyGraph.cs:~302`), paint flat `URP/Lit` (`Paint`, `~99`/`~306`), then tint per guild via a `_BaseColor` `MaterialPropertyBlock` (`OceanColony.MakeAvatar`/`Tint`). Nothing reads as tissue.
2. **The ocean "biome" is invisible.** Rich 256²×band fields (plankton density/tough/toxic, marine snow, vent-mat biomass, currents, depth) drive the sim, but the only in-world expression is the local haze (`OceanColony.BuildHaze` + the haze update in `Update`, now band-aware via `BandOf`). Marine snow, currents, vent richness, and region differences are unseen; the underwater feel is a flat GUI wash by depth (`UnderwaterTint.cs:~16`).
3. **Kills are invisible.** (Addressed by the hunting design — see cross-ref.) Field predation removed the victim silently; only aggregated text in the EVENTS feed.

Land is already served by `VertexColorLit.shader` (biome blend from vertex color R=temp/G=moist), biome-gated `TreeScatter`, the `Minimap` biome texture + vent dots, and the `StatsScreen` readout — so the legibility gap is the **sea**.

---

## Thread 1 — Make the creatures look biological

**Today:** box clusters on hinges; flat lit color + guild tint. Colliders are off (`Swimmer` parts use `detectCollisions=false`), so each cube is purely **visual + a transform + a drag area** — which makes the rendered mesh safe to swap without touching physics.

**Options (escalating ambition):**

- **A — Organic shader, keep geometry (cheapest, applies to all bodies).** Replace flat `URP/Lit` with a creature shader: wrapped-lighting **fake subsurface/translucency**, **fresnel rim** (glows against the dark water), a **dorsal→ventral gradient** (dark back / pale belly = countershading — the biggest single "alive" tell), depth-fade. Huge lift, ~zero structural risk. *Side-effects:* guild tint moves into the shader property; must be Forward-tagged; MPB instancing still works.
- **B — Swap cubes for rounded geometry (low-moderate).** Render each part as a capsule/ellipsoid/rounded-box, keeping the exact transforms, joints, drag-area and mass math; `Surface` plates become thin ellipsoid fins. With shader A it reads biological. *Side-effects:* needs a shared smooth mesh + UVs; touches only the two builders' mesh assignment.
- **C1 — Continuous skinned-loft body (recommended flagship).** At spawn, generate one smooth mesh lofted along the part graph and bind its vertices to the part rigidbodies as bones (`SkinnedMeshRenderer`). As the hinges undulate the skin deforms continuously → a swimming eel/ray, not a chain of blocks. Natural fit for the articulated physics; one build per avatar (≤150), GPU skinning is cheap. *Risk:* robust mesh generation from an arbitrary graph is the real work; rebuild in `MakeAvatar`.
- **C2 — Metaball / SDF implicit surface (ceiling).** Capsule SDFs smooth-unioned into a single blobby organism via a URP custom render pass (raymarch) or marching-cubes mesh per creature. Best look, heaviest (custom Forward pass, depth integration, perf for 150 animated bodies). Off-the-shelf: Clayxels / MudBun.

**Recommendation (owner is open to deeper changes):** ship **A + B** now (rounded parts + organic shader — fast, low-risk, transforms the look), then build **C1** as the hero near-field body. Treat **C2** as a stretch.

**Seams:** `SwimmerBuilder.Develop`/`BuildPart` and `BodyGraph.CreatureBuilder.BuildSubtree` (mesh assignment), `OceanColony.MakeAvatar`/`Tint` (guild color → shader prop). Data tier untouched (no GameObjects there).

---

## Thread 2 — Show what an area of sea is like / what grows there (ocean-focused)

**Today:** only the local plankton haze (tinted grey=tough, purple=toxic, now band-aware). Snow, currents, vent richness, regional differences — invisible. The data is all in the 256²×band arrays. Two complementary layers: **(i) volumetric cues you swim through**, and **(ii) a map you read.**

**Options:**

- **A — Extend the in-world volumetric fields (additive, low-risk; mirrors the haze).**
  - **Marine snow:** a downward-drifting white-mote particle system, rate = `marineSnow.ConcentrationAt` — copy-and-retune of `BuildHaze`; makes the deep legible (the falling-snow motif).
  - **Band-aware haze:** already samples the band at camera depth via `BandOf`; ensure surface/mid/deep visibly differ.
  - **Region/depth water color via fog:** drive `RenderSettings.fog` color from the local column (productive→green, oligotrophic→clear blue, toxic bloom→purple, deep→black) + depth — replaces the flat `UnderwaterTint` wash (`UnderwaterTint.cs`) with a volumetric, region-aware read; depth cueing comes free.
  - **Visible currents:** feed `CurrentVel` into haze/snow particle velocity so flow is visible (snow streaks along the current).
  - **Vent richness:** scale the existing plume rate/size (`OceanFood` plume) by `VentMat` biomass so a rich vent looks rich.
- **B — An "ecology map" overlay (read-the-field).** Upload a field array to a `Texture2D` and add toggleable layers to the existing `Minimap` (it already bakes a biome texture + draws vent dots): plankton-richness heatmap, defense map, snow map, current vectors. Rebuild on a timer (like `Dashboard`), not per-frame. (The deferred F3 analytics screen is the temporal companion — see `2026-06-22-analytics-screen-design.md`.)
- **C — Named "sea biomes" + dominant flora.** Classify a column by dominant traits (productive / oligotrophic / toxic-bloom / vent-field / snow-deep) and the dominant plant strain (`PlantCensus` / `Narrative.NamePlant` — *Heliophyton* surface-bloomer, *Bathophyton* deep-shade, etc.) and surface a name + one-liner in `StatsScreen` (which already shows the land biome) and on the minimap. Cheap, high "what kind of place is this" payoff.

**Recommendation (ocean focus):** **A** (snow particles + region/depth fog color + current-driven drift) for immersion, **B1** (minimap ecology layers) for the analytical read, **C** (sea-biome + dominant-plant name in `StatsScreen`) for orientation. All additive; all reuse existing patterns. *Side-effects:* cap particle counts (near-field only); fog is global (sample at camera — fine for one viewer); rebuild minimap on a timer; coordinate every plankton read with the banded API.

---

## Thread 3 — Tell when one animal kills another  → realized as the hunting design

Captured and taken forward separately: `2026-06-22-near-field-hunting-design.md` (+ `plans/2026-06-22-near-field-hunting-phase1.md`). In brief, instead of the abstract per-cell predation roll that removed a victim silently, near-field predation becomes an **embodied A-kills-B** (lock → physics pursuit → probabilistic strike) producing a real killer/victim/place — surfaced as a death throe + red burst + named feed line via a positional `DeathEvent` stream. The death-metrics hook (`RecordDeath`, lifespan histograms) already exists in `OceanColony` and is the integration point.

---

## Suggested sequencing (smallest-risk-first, aimed at the deeper look)

1. **Organic shader + rounded parts** (Thread 1 A+B) — biggest lift per unit risk; touches the two builders + one shader.
2. **Ocean legibility layer** (Thread 2 A + B1 + C) — snow particles, region/depth fog color, band-aware haze, minimap layers, sea-biome names.
3. **Kill visibility** (Thread 3) — already specced + planned (the hunting work).
4. **Skinned-loft continuous bodies** (Thread 1 C1) — the flagship, after the cheap wins prove the art direction.
5. *(Ceiling)* metaball/SDF bodies; full F3 analytics screen.

None of this re-architects the sim: the data tier + physics are untouched; the work is rendering/FX/UI layered on top, bounded by the 150-avatar cap and the field arrays. The two recurring watch-items are the **Forward-only shader constraint** and **coordinating plankton reads with the banded `PlanktonField`**.

## References (techniques)

- Skinned procedural mesh / bones-on-rigidbodies: [unity-procedural-skinned-animator](https://github.com/mattatz/unity-procedural-skinned-animator), [SkinnedMeshRenderer](https://docs.unity3d.com/6000.4/Documentation/Manual/class-SkinnedMeshRenderer.html)
- Metaballs / SDF in URP: [URP metaball series (Bronson Zgeb)](https://bronsonzgeb.com/index.php/2021/02/27/particle-metaballs-in-unity-using-urp-and-shader-graph-part-1/), [metaballs via URP custom passes (MayoNesso)](https://mayonesso.com/blog/2024/09/metaballs/)
- Fast fake subsurface scattering: [Fast SSS for URP (John Austin)](https://johnaustin.io/articles/2020/fast-subsurface-scattering-for-the-unity-urp), [Alan Zucconi fast SSS](https://www.alanzucconi.com/2017/08/30/fast-subsurface-scattering-1/)
