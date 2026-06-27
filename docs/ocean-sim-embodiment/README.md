# Ocean-Sim ↔ LOGOS Embodiment — Feasibility Doc Set

**Date:** 2026-06-26 · **Status:** feasibility assessment for review (no code committed)

Can the Unity **ocean world-simulation** (the `game prototype` repo) serve as a
first-class **simulated embodiment** for **Sophia** (the cognitive core), driven
through **Talos** (the sensor/actuator abstraction layer), and act as a sim-to-real
proving ground for the planned **TurtleBot3**?

Read in order:

1. **[00-feasibility.md](./00-feasibility.md)** — what the two systems actually are
   (grounded in source), the integration thesis, gap analysis, risks, effort, and a
   go/defer recommendation. *Start here.*
2. **[01-sim-spec-and-ros2-contract.md](./01-sim-spec-and-ros2-contract.md)** — the
   concrete seam: the Talos *simulation specification*, the transferable mobile-core
   vs. sim-only sensor/actuator split, the ROS 2 topic/message mapping (creature ∥
   TurtleBot3), and exactly where each signal taps into the ocean-sim code.
3. **[02-integration-roadmap.md](./02-integration-roadmap.md)** — phased milestones
   with go/no-go gates, smallest-viable-slice first, and what to deliberately defer.

Related prior art in this repo: [`../talos-ros2-integration.md`](../talos-ros2-integration.md).

> **Provenance.** These docs were written after reading the ocean-sim core
> (`OceanColony.cs`, the `Ent` model, `FarTick`/`Move`/`Perception`, the LOD avatar
> path) and the Talos source (`Sensor`/`Actuator` ABCs, the simulated devices, the
> `ExecutorShim`, the pick-and-place scenario) directly, plus the LOGOS
> `logos_perception` / `logos_cwm_e` READMEs. Claims about **Sophia's live action
> interface** are *inferred* from the placeholder executor, not audited — every such
> inference is flagged inline as **[ASSUMPTION]**. Verify those before building.
