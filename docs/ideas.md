# Ideas / backlog

Unprioritized feature ideas to revisit. (Designs that get picked up move to `docs/superpowers/specs/`.)

## Senescence — death of old age (2026-06-22)

Today creatures only die of **starvation**, **predation**, or **pressure** (`OceanColony` death sites + `RecordDeath` causes 0/1/2). `Ent.bornTime` is recorded but only *measures* age for the F3 lifespan stats — it never *causes* death. So a fed, unpredated, depth-safe creature is effectively immortal, and the F3 lifespan histogram only reflects "time until killed," not a natural cap.

**Proposal:** add senescence as a 4th death cause ("old age").
- Past a maturity age, each `FarTick` rolls a small, **rising** death probability → a realistic lifespan curve + steady turnover/selection pressure. Add cause `3` to `RecordDeath` and a slot in the F3 death-cause breakdown.
- **Optional (fits the trait architecture):** make **max longevity an evolvable trait** paired with a field and an upkeep cost, so lineages trade lifespan against growth/defense/etc. like every other trait.

Low effort, high payoff for ecological realism + making the lifespan analytics meaningful.

## Disease (2026-06-23)

A transmissible mortality/morbidity factor — and the one death cause that is **density-dependent**, so it's a genuinely *self-regulating* brake on population (and a pro-diversity force), unlike starvation (food), predation (evolutionarily escapable), pressure (depth), or senescence (age, density-independent). Crowded, low-diversity blooms — exactly the monoculture explosions we've been fighting (the snow-eater bloom) — are prime epidemic fuel: density rises → outbreak → cull → relief.

**Proposal:** infection as a per-creature state spread by proximity.
- Transmission probability rises with **local host density** (reuse the per-cell grid pattern, like `preyMass`/`predPressure`), so dense cells flare as outbreaks; infected creatures suffer morbidity (reduced feeding) + a mortality roll → a 5th `RecordDeath` cause ("disease") + an analytics slice + outbreak log events.
- **Disease resistance as an evolvable trait** (paired with a pathogen-load field, costing upkeep) — lineages trade immunity against growth/defense, like the plankton tough/toxic ↔ grazer crack/detox coevolution already in the sim.
- **Optional (rich):** let the **pathogen itself evolve** (virulence/transmissibility) for a host–pathogen arms race; density-dependent virulence keeps it from sterilizing its hosts.

Caveat (it's a *death*-side control): high virulence → crash-cycles (boom-bust). The smooth population ceiling should still come from the **birth-side carrying capacity** (shared-flux); disease is a density-dependent *backstop* + diversity pressure, not the primary bound. Pairs with senescence (age turnover) + competition (food bound) for a full multi-cause mortality model.

## Morphology-aware species naming (2026-06-23)

A species is **at least partly its morphology** — individuals vary by mutation, but they aren't dramatically different body types. Today the Linnaean name (`Narrative.Name`) is built **only from the eff/trait vector + carnivory** (function); it ignores the `BodyGenome` (form), which evolves on a separate heritable axis. So creatures with the *same* name can have wildly different bodies (observed in-sim) — the form↔function decoupling the "morphology earns its keep" work is slowly closing.

**Proposal:** fold a coarse **body-plan signature** into the species name so a species is coherent in form as well as function — e.g. part-count class, segment:surface ratio, size class, symmetry. Still allows individual mutational variation, just not "totally different animal, same name." A focused change to `Narrative.Name` + `Census` grouping. (Also tightens naturally as more eff traits get expressed *through* the body — mouths / bulk / surface / physics-speed.)

For now: not changing behavior — the new Morphology view + outliers/notable on the analytics screen will *describe* the current within-species spread, so we can see how severe it is before constraining it.

## Genotype unification — one heritable object, one Reproduce (2026-06-23)

Deferred from the consolidation audit (#25, L-effort) and recorded here as reconciliation gap **G4** so it isn't lost. The sim has TWO parallel heritable systems mutated as two separate calls per birth: the `BodyGenome` (form, `genome.Mutate`) and the `eff` trait vector (function, `MutateEff`) + carnivory drift. Collapse them into one `Genotype.Reproduce(rng)`. **Critical:** preserve the exact shared-`System.Random` draw ORDER (`genome.Mutate` → `MutateEff` → carnivory) or seeded determinism breaks even if logically equal. This is the capstone that the incremental helpers (audit #1/#2/#6/#23 — trophy/invest helpers, the one `Measure()` walk, the `F_Loco` demotion) are the safe down-payment on; do it **after** those land, in its own determinism-locked session.

## Terrain streaming perf — the real fps cost (2026-06-22)

CPU profiling during the creature-look work showed the dominant fps spike "after a bit (when moving)" is **`InfiniteWorld.Update` at 45–69 ms** — terrain chunk streaming + **`Physics.BakePhysXCollisionMeshData`** (collision-mesh baking) as new chunks activate. This is pre-existing and unrelated to creatures/rendering (rendering incl. the skinned loft is ~3–6 ms).

**Proposal:** amortize terrain chunk loading — cap chunks activated per frame, and/or bake collision meshes off the main thread (`Physics.BakeMesh` in a job) so moving into new area doesn't stall 50 ms. This is the actual fix for the explore-fps decay.

(Secondary, already done this session: the plankton/snow field tick is now amortized into per-FixedUpdate row-slices via `PlanktonField.TickRows`, removing its ~10 ms periodic spike; the `[LIFE]` log was slowed 4 s → 8 s. The skinned-loft bodies (Phase 2) are in but disabled-by-default-capped: smooth via a mesh pool + nearest-N cap + hysteresis. A future loft refinement could vary per-creature size on a shared mesh.)
