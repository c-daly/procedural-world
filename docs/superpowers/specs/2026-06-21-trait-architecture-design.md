# Trait Architecture — fields, vectors, matching, narrative

## The core idea

Life in this sim is one pattern repeated everywhere:

- **Organisms are trait vectors** — a bundle of numbers across a few categories.
- **The world is a stack of fields** — scalar/vector quantities defined over space (and time).
- **Every interaction is a match** between an organism's trait dimensions and a field, or
  another organism's traits. The outcome — food gained, damage taken, signal seen, depth
  survived — is computed from the match, never authored.
- **Every trait is paired with a field.** A trait is only evolutionarily real if the thing it
  interacts with exists in the simulation. Radiation resistance is dead weight unless radiation
  exists, varies, and harms. So you never add a trait alone — you add a `(field, trait)` pair.
- **Every trait costs upkeep.** Investment in any capability raises metabolic cost, so nobody is
  good at everything and a trait with no active field is selected straight to zero. This is the
  discipline that keeps the whole thing honest.

The system is open-ended on **both** sides: add a field and life evolves a trait for it; add a
trait and it stays inert until a field exercises it. Niches are *manufactured by the pairing*,
not designed.

## Two layers (mechanism vs meaning)

- **Mechanism (numbers):** fields + trait vectors + matching. Pure math, no semantics.
- **Narrative (meaning):** a presentation layer that reads the numbers and tells the human what
  they mean — "armored, neurotoxic, sees in cold-light, built for the abyss." Names lineages
  (Linnaean). Drives the inspector + HUD. **The narrative never feeds back into the mechanism;
  it only interprets.** Defense in dimension 3 of a biochemical class becomes "a paralytic
  neurotoxin" for the player, but the sim only ever sees the number.

## Fields (the world side)

A field is queryable at a world position. Current + planned:

| field | meaning | status |
|---|---|---|
| light (photic) | sunlight, fades with depth | LIVE (`OceanFood.PhoticAt`) |
| plankton biomass | the surface producer layer | LIVE (`PlanktonField`) |
| plankton defense | toughness, toxicity (a vector) | scalar LIVE → vector (Phase 2) |
| vent flux / bacterial mat | the deep producer layer | flux LIVE; mat planned |
| current | advection | LIVE (`OceanField`) |
| temperature | by latitude + depth | LIVE (`WorldSampler`) |
| pressure | rises with depth | planned (Phase 3) |
| UV | fierce at the surface, gone with depth | planned |
| spectral emissions | what glows, and in which bands | planned |

## Trait categories (the organism side)

A creature carries a trait vector; each category holds any number of named dimensions:

- **Efficiencies** — metabolism, feeding, locomotion. *(LIVE: `eff[]`)*
- **Counters** — crack-toughness, detox(toxin), … each pairs with a defense dim. *(partial: `eff[Crack]`)*
- **Tolerances** — pressure, cold, UV … each pairs with an environmental axis. *(planned)*
- **Senses** — spectral bands detected, range, cone/arc. *(planned)*
- **Behaviour / life-history** — dispersal, r/K reproduction. *(planned)*

Plankton carry their own small vector: growth efficiency + a defense vector (toughness, toxicity).

## Matching (how interactions resolve)

Every interaction reduces to an overlap / threshold between an organism's vector slice and a
field (or another organism's slice):

- **Grazing:** `palatability = Π_d (1 − defense[d]·(1 − counter[d]))` over defense dims `d`;
  `food = grazeRate · density · palatability · feedingEff`. A grazer with crushing but no detox
  eats the armored strains and dies on the toxic ones.
- **Surviving depth:** `harm = Σ_axis max(0, field[axis] − tolerance[axis]) · rate` over
  {pressure, cold, UV}. The deep costs tolerances; the surface costs UV shielding.
- **Sensing (future):** `seen = Σ_band emission[band]·sensitivity[band]`, gated by range + cone.
  Seeing a band others can't is an edge exactly where that band carries information.

## Cost & specialization

`upkeep = metabolicRate · mass · ( 1/(1 + k·eff[Met]) + upkeepK · Σ(all trait investment) )`.

Every dimension invested in adds upkeep; metabolic efficiency offsets it. The result is forced
specialization → niche partitioning → diversity. A trait with no live field is pure cost → 0.

## LOD context

All of this lives in the cheap **data tier** (the entity registry, ticked far-field); physics
only near the player. Trait vectors are plain `float[]` on the data records — thousands are free.
See `2026-06-21-lod-life-design.md`.

## Implementation phases

1. **Stabilize the economy.** The drifter grazing loop boom/busts; reach a steady carrying
   capacity before layering trait dimensions on. (Foundation.)
2. **Multi-dimensional matched traits.** Plankton defense → vector (toughness, toxicity); grazers
   get matched counters; palatability = the match. First real specificity.
3. **Pressure + depth zonation.** Pressure rises with depth; a costly pressure-tolerance trait, so
   depth zones. The first environmental-axis ↔ tolerance pair; UV/cold fold in the same way later.
4. **Narrative layer.** Map a trait vector → readable description + a Linnaean name from the
   lineage signature. Feeds the log now; the inspector + HUD later.
5. **Senses / spectra.** Sensory vectors + emission fields; behaviour driven by perception. (tier 3)
6. **Field registry refactor.** Once several fields exist, unify them behind one queryable
   registry so adding a field is a one-liner.

## Risks / notes

- The economy is finicky; each added interaction can destabilize it. **Validate after every step.**
- High-dimensional traits are opaque without the narrative layer — build interpretation alongside
  mechanism, never after.
- Matching is easy to mis-tune; keep dimension counts small at first (2–3 per category).
- Phases 1–4 are this pass. Phases 5–6 are the next horizon (senses, the registry refactor) and
  also seed the queued features: the mouseover inspector and the unified HUD + lineage tree are
  just the narrative layer surfaced three ways.
