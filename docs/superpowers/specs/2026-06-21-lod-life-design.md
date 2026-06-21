# LOD Life Simulation — data registry + near-field physics

## Motivation

Simulating every creature as a full physics body hit a hard wall: a few hundred
rigidbodies exhausted memory and froze the editor. But physics is only meaningful
where it can be *observed*. So we split the world: real physics for the handful of
entities near the player, cheap data bookkeeping for everyone else. This erases the
memory wall and lets the planet actually be full of life.

Guiding principle (the user's): **there should be no physics that can't be seen.**

## Three tiers

- **Near the player** — real physics. Entities are instantiated as GameObjects with
  rigidbodies / animation; real forces, real swimming. This is the source of truth.
- **Far, already visited** — keeps running its simple behaviour (seek food / hold
  near its vent / drift with the current) at its cached *speed*, evaluated against the
  live field; plus eat/spend/reproduce/die as data. No physics — and **not** blind
  dead-reckoning: it still steers, just kinematically.
- **Far, never visited** — initialises its rate from the **average of nearby
  same-type entities**, so physics-derived rates diffuse outward to unvisited kin.
  Falls back to a per-type default if no same-type neighbour has been visited yet.
  Low-stakes: real physics overwrites it the moment the entity is seen.

## Data model

A single registry: `Dictionary<int, Entity>` holding ALL life. `Entity` is plain
data — `pos`, `rate` (velocity), `energy`, `genome`, `type` (tribe/species),
`visited` flag, plus role fields (vent/home for rifters). Thousands of these cost
almost nothing.

## Far-field tick

A data-only update over far entities (time-sliced if needed): step each one at its
cached `speed` toward its behavioural target (food gradient for drifters, home vent
for rifters) plus the local current; `energy += eat(foodField, pos) − metabolism`;
reproduce on surplus, die on depletion. The motion is procedural behaviour at a
cached speed — **not** velocity extrapolation. No GameObjects, no PhysX.

## Near-field

Each frame, find entities within radius `R` of the player. For those: ensure a
GameObject + physics exists, instantiated from the entity's stored values; physics
drives it while in range. When an entity leaves `R` (or the player moves away),
snapshot its `pos` and its *speed* (the magnitude of its velocity) → `rate` — back
into the registry, mark `visited`, and destroy the GameObject. Far-side, behaviour
supplies the direction; physics supplied the speed.

## Integration

`OceanColony` becomes the registry + LOD manager. `CreatureBuilder` is used only to
instantiate the near-field bodies. The energy economy, dispersal, and two-tribe
selection all move into the far-field tick (they were already just bookkeeping).

## Invariant reconciliation

This *keeps* the original "physics decides motion" invariant wherever motion is
observable, and only runs cheap behavioural motion at physics-derived speeds
off-screen. The far field carries forward real physics' speed and keeps steering by
the same rules; it never extrapolates a blind trajectory. That is what makes it a
justifiable approximation — the truth is physics-generated, and the distance is only
ever the entity's own behaviour at that speed, refreshed to truth on contact.
