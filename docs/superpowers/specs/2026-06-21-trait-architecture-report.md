# Trait Architecture — implementation report (written while you played chess)

Spec: `2026-06-21-trait-architecture-design.md`. Work is on a **safety branch `trait-architecture`**
(off `evolution-graph-genome`). Everything compiles, runs at 50 fps, committed phase by phase.
To roll back to before any of this: `git checkout evolution-graph-genome`.

## What got built — phases 1–4

**1. Stabilize the economy.** It turned out to self-stabilize: the slide I panicked about was a
mid-oscillation transient. It settles at the population cap, both tribes well-fed (energy ~10).

**2. Multi-dimensional matched traits.** Plankton defense split into **toughness + toxicity** —
two *different* defenses. Grazers got **matched counters** (crack vs toughness, detox vs toxin), and
palatability is the dimension-by-dimension match: `Π (1 − defense_d·(1 − counter_d))`. So a grazer
with crushing jaws but no detox eats the armored strains and dies on the toxic ones — your "affects
some species more than others," falling straight out of the geometry. The plankton haze now tints
green → grey (tough) → purple (toxic).

**3. Pressure + depth zonation.** Depth is a **metabolic tax** you pay until you evolve pressure
tolerance. Rifters (deep, at the vents) survive the bootstrap on vent food and evolve tolerance;
drifters (shallow) never pay it. First environmental-axis ↔ tolerance pair — UV and cold fold in the
exact same way later.

**4. Narrative layer (`Narrative.cs`).** Reads the abstract trait numbers into **Linnaean names +
plain descriptions** — *Pelagodon vulgaris (unspecialized)*, *Bathynectes profunda (deep-adapted)*,
plankton *armored and venomous*. Pure interpretation; it never feeds back into the sim. Demoed live
in the `[NAME]` log; it's now ready to point the inspector and HUD at.

## The principle that holds it together

Every trait is **paired with a field** (a trait is dead weight unless the thing it interacts with
exists in the sim), and every trait **costs upkeep** (so nobody is good at everything → forced
specialization → diversity). Add a field, life evolves the trait for it; add a trait, it's inert
until a field exercises it. Open-ended on both sides.

## How to watch it

- `[LIFE]` log: live trait averages — plankton `t`(ough)/`x`(toxic), grazer `crack`/`detox`,
  `R-press` (rifter pressure tolerance), `inv` (total efficiency investment).
- `[NAME]` log every 4 s: the narrative readout.
- I left the sim **running** so the traits keep drifting while you're out.

## Honest notes

- **Evolution is slow by default** — deliberate (stability over spectacle). Over ~3 min the defenses
  crept 0.04→0.06, counters/tolerance 0→0.02, efficiency investment 0→0.15. To make it visibly
  sharpen faster, crank `defenseMut`, `effMut`, `defenseSpread`.
- The drifter economy **oscillates** (boom → lean → recover); it persists but runs lean at peak
  density. Not broken, not glassy-smooth.
- Selection drives **mass toward the minimum** (smallest body = least metabolism). Worth a
  counter-pressure someday (a real benefit to size) or everything converges tiny.

## Next horizons (from the spec)

- **Phase 5 — senses / spectra**: sensory vectors + emission fields → behaviour driven by perception.
  The big one; it's what makes animals stop being passive.
- **Phase 6 — field-registry refactor**: unify the fields so adding one is a one-liner.
- Queued and now feedable by the narrative layer: vent **bacteria mat** (#33, makes rifters true
  grazers too), **mouseover inspector** (#34), **unified HUD + lineage tree** (#35).
- Your open question: a benefit to body size, to counterweight the race-to-the-bottom on mass.
