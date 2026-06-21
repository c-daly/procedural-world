# Graph Genome — Morning Report (2026-06-21)

**Branch:** `evolution-graph-genome`  ·  `main` untouched except your OceanFood commit.

## The headline
A working **graph-based developmental genome** with **quality-diversity** evolution. It evolves a *spread* of body plans, not one winner — exactly the "simple parts, surprising diversity, no single fitness" intent.

Picture: `docs/superpowers/specs/evolved-archive.png` — eight evolved champions, one per complexity tier, minimal single-wing dart on the left growing to a sprawling 22-part flier on the right. Every one is a competent glider.

Niche map from the run (rows = part count, cols = lifting-surface area; d = glide distance m, m = mass):
```
[QD] archive 37/40 niches filled
parts~22: [d 37][d 27][d 65][d 86][d110]
parts~13: [d 44][d100][d128][d101][d 91]
parts~ 7: [d 85][d126][d139][d125][d102]   <- 139m, best gliders
parts~ 4: [d125][d130][d 75][d 60][d 59]
parts~ 1: [d128][d 18][ -- ][ -- ][ -- ]
```

## The design, as we settled it
1. **Open-world** (the Sophia/HCG principle): no hand-authored tech-tree; absence from the graph means "not discovered yet," never "forbidden."
2. **Reduce to the simplest parts**: `segment` (mass) + `surface` (lift), plus a latent `world-port` (eat/sense as a parameter) for the ocean. Function — fin, fang, fan — is *emergent*; physics judges.
3. **(c)** a body graph mutated under *structural* gating (you build on what exists), not a functional whitelist.

## What got built (all additive; the flat glider system is untouched)
- **`BodyGraph.cs`** — recursive `PartGene` tree genome; open-world `Mutate` (jitter, grow, **duplicate-and-diverge**, prune, retype, toggle symmetry); `CreatureBuilder.Develop` (genome → rigid compound body + aero surfaces; pivot/cube split so nesting never distorts scale).
- **`CreatureEvolver.cs`** — single-objective GA over the graph. Proves the genome evolves, but a single "max glide" objective collapses to a 2-part minimal wing (137m). Correct optimization; not diversity.
- **`CreatureQD.cs`** — **MAP-Elites** quality-diversity. The real result above: 37/40 niches, part counts 1→22, all competent. This is the one to keep.
- **`CreatureArchiveViewer.cs`** — drop on a GameObject, press **Play**, and the evolved menagerie lays itself out along +X to walk through.

## To see it yourself
- **Image:** open `evolved-archive.png`.
- **Live & walkable:** add `CreatureArchiveViewer` to an empty GameObject in a scene → Play.
- **Numbers:** the niche map prints to the Console (`[QD]`).

## Honest status — what is NOT done
This is the **glider lab** (air, passive lift, drop-and-glide). It is the *validation harness*: it proves the genome, development, open-world mutation, and quality-diversity all work and produce real diversity. It is not yet the ocean.

I **deliberately stopped here** rather than half-build swimming overnight. Articulated locomotion is a genuine research problem — actuated joints, fluid drag, gait evolution, a lot of physics tuning — and it's far better done with you in the loop than guessed at unsupervised. A flailing swimmer prototype would have muddied a clean result; I'd rather hand you something solid plus a real plan.

## The next rung (rung 4 — let's do it together)
**Locomotion / water.** Give the body graph *articulated* joints (separate rigidbodies + hinge/configurable joints), oscillator actuators (evolvable freq/phase/amplitude per joint), a drag medium (neutral buoyancy + fluid drag), and a *displacement* fitness. Then the same MAP-Elites archive over swimmers. Then wire survivors into the real ocean — the `OceanFood` field as selection, the drifter/rifter tribes. The genome, the development pattern, and the QD loop all carry straight across; only the body build (rigid → articulated) and the evaluator (glide → swim) change.

## Safety
Everything is on `evolution-graph-genome`. To throw it all away: `git checkout main && git branch -D evolution-graph-genome`. To keep it: it's three new files in `Scripts/Life/` plus this spec; nothing else was modified.
