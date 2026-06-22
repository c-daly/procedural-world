# Ideas / backlog

Unprioritized feature ideas to revisit. (Designs that get picked up move to `docs/superpowers/specs/`.)

## Senescence — death of old age (2026-06-22)

Today creatures only die of **starvation**, **predation**, or **pressure** (`OceanColony` death sites + `RecordDeath` causes 0/1/2). `Ent.bornTime` is recorded but only *measures* age for the F3 lifespan stats — it never *causes* death. So a fed, unpredated, depth-safe creature is effectively immortal, and the F3 lifespan histogram only reflects "time until killed," not a natural cap.

**Proposal:** add senescence as a 4th death cause ("old age").
- Past a maturity age, each `FarTick` rolls a small, **rising** death probability → a realistic lifespan curve + steady turnover/selection pressure. Add cause `3` to `RecordDeath` and a slot in the F3 death-cause breakdown.
- **Optional (fits the trait architecture):** make **max longevity an evolvable trait** paired with a field and an upkeep cost, so lineages trade lifespan against growth/defense/etc. like every other trait.

Low effort, high payoff for ecological realism + making the lifespan analytics meaningful.

## Terrain streaming perf — the real fps cost (2026-06-22)

CPU profiling during the creature-look work showed the dominant fps spike "after a bit (when moving)" is **`InfiniteWorld.Update` at 45–69 ms** — terrain chunk streaming + **`Physics.BakePhysXCollisionMeshData`** (collision-mesh baking) as new chunks activate. This is pre-existing and unrelated to creatures/rendering (rendering incl. the skinned loft is ~3–6 ms).

**Proposal:** amortize terrain chunk loading — cap chunks activated per frame, and/or bake collision meshes off the main thread (`Physics.BakeMesh` in a job) so moving into new area doesn't stall 50 ms. This is the actual fix for the explore-fps decay.

(Secondary, already done this session: the plankton/snow field tick is now amortized into per-FixedUpdate row-slices via `PlanktonField.TickRows`, removing its ~10 ms periodic spike; the `[LIFE]` log was slowed 4 s → 8 s. The skinned-loft bodies (Phase 2) are in but disabled-by-default-capped: smooth via a mesh pool + nearest-N cap + hysteresis. A future loft refinement could vary per-creature size on a shared mesh.)
