# Graph-Based Developmental Genome — Design Spec

**Date:** 2026-06-21  **Branch:** `evolution-graph-genome`

## Goal
Replace the flat parametric glider genome with a **graph-based developmental genome** (the "evolution mechanism"): creatures encoded as a recursive graph of simple primitives, *developed* into physical bodies, *mutated* under open-world structural rules, and *evolved* by physics + survival selection. Validate in the existing glider lab; then extend toward swimming ocean creatures.

## Principles (from the design conversation)
1. **Open-world** (the Sophia/HCG principle). The genome's structure never *prohibits* unforeseen morphology. Absence from the graph means "not discovered yet," not "forbidden." No hand-authored functional tech-tree.
2. **Reduce to the simplest parts.** We can't predict the morphologies, so we make the primitives assumption-light and let composition + physics produce the things we'd never have guessed. Structural primitives; function emergent.
3. **Physics is the sole judge of function.** A fin, a fang, a sensor are *emergent* configurations the world rewards — never categories we wrote down.

## Alphabet (option B — minimal structural set + one world-port)
- **segment** — a rigid mass (box): size, density. Structural backbone.
- **surface** — a thin plate/membrane: lift + drag in fluid (aero now, hydro later).
- **joint** (edge property; locomotion extension) — articulation between a part and its parent, optionally actuated by an oscillator.
- **world-port** (a parameter on a part; ocean extension) — exchanges with the environment: `Intake` (gains energy near food) or `Sense` (reads the local field → modulates actuators). "Mouth" vs "sensor" is a *setting*, not a type.

## Genome — recursive body graph
A `PartGene` tree. Each part: `type`, geometry (`size`, `density`), attachment to parent (`anchor` on the parent's surface + relative `orientation`), a `mirror` flag (bilateral pairs), an optional `port` mode, and a list of child parts. Root = the core segment. **Tree (acyclic) for v1**; repetition comes from *duplicate-and-diverge*, not cycles (Sims-style graph cycles are a later extension). Depth/part-count caps exist only for tractability.

## Development — genome → body
`CreatureBuilder.Develop` walks the tree from the root, instantiating each part as a child transform under one root `Rigidbody` (rigid compound body, mirroring `GliderBuilder`), reflecting `mirror` parts bilaterally, and collecting `AeroSurface`s from `surface` parts. Mass = Σ(part volume × density). (Articulated bodies — separate rigidbodies + `ConfigurableJoint` + actuator — are the swimming extension.)

## Mutation — open-world, structural + parametric
- **Parametric:** jitter sizes, density, anchors, orientations.
- **Structural:** add a child part to an existing part; remove a subtree; **duplicate-and-diverge** (copy a subtree, attach and then mutate the copy); retype a part; toggle/parameterize a port.
- Every move is gated by *current structure* (you build on what exists), never by an authored capability list. The space is never capped; the only judge of "does this new thing work" is physics.

## Selection / evaluation (reuse existing scaffolding)
- **Glider lab (validation):** drop from height; fitness = horizontal distance − `costPerMass` × mass. Headless batch `Physics.Simulate` over the whole population (from `Evolver`). Elitism + mutate-the-top.
- **Ocean (extension):** hydro drag, food-field `Intake` as energy gain, metabolic cost; survival/energy as selection — no explicit fitness function.

## Components (kept isolated; the working glider system is untouched)
- `BodyGraph.cs` — `PartGene`, `BodyGenome` (`Random`/`Clone`/`Mutate`), `CreatureBuilder.Develop`. New files; do not modify `GliderGenome`/`GliderBuilder`.
- `CreatureEvolver.cs` — GA over `BodyGenome`, reusing the batch-eval pattern + metabolic fitness; parallel to `Evolver`.
- Reuses `AeroForce` (surface-list aero; substrate-agnostic).

## Success criteria
- Compiles clean (verified via the editor).
- The GA runs headless and improves fitness across generations.
- Evolved bodies show real structural diversity — varied part counts, arrangements, symmetry — beyond what the flat wing-list could express; captured via logs and the existing GIF rig.
- An honest morning report on how far it reached (core-in-lab; whether the water extension landed).

## Out of scope (first pass)
True Sims-style graph cycles; full single-cell morphogenesis; the LOGOS/Talos embodiment (separate track, already in project memory).
