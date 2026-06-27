# Integration Roadmap — Ocean Sim as a Talos Embodiment

**Date:** 2026-06-26 · **Status:** plan for review · **Audience:** engineers sequencing
the build.

Phased, smallest-viable-slice first, with a hard gate after Phase 0. Effort estimates are
rough order-of-magnitude for one engineer familiar with both stacks; treat as relative,
not committed. Each phase names a **deliverable**, a **verification**, and an explicit
**gate** before the next.

---

## Phase 0 — De-risk the assumptions (spike) · ~days

**Goal:** kill the two highest risks before committing (R1 Sophia interface, R2 scope).

- Verify **Sophia's real action interface** (symbolic intents vs. continuous) — read the
  live code, not the placeholder `ExecutorShim`. Decide where the §5 boundary lands.
- Stand up the **thinnest possible bridge**: one ocean creature publishing `odom` +
  `range`, subscribing `cmd_vel`, over a WebSocket *or* ROS 2 — whichever is faster to
  prove. Close the loop with a **stub controller** (e.g. "drive toward nearest food"),
  not Sophia yet.

**Deliverable:** a controlled creature that a Python process can see and steer.
**Verification:** the creature visibly navigates to a target under external command;
the scripted `Move` is bypassed for it; the rest of the population is unaffected.
**GATE:** does the intent↔continuous boundary hold, and is the bridge latency workable?
If no → stop and rethink the seam before spending more.

---

## Phase 1 — Minimal real loop: `Sophia → Talos → creature` · ~1–2 wks

**Goal:** the first-slice manifest (doc 01 §7) driven by **Sophia**, not a stub.

- Implement the Talos `Sensor`/`Actuator` subclasses backed by the bridge (replace
  `SimulatedCamera`/`SimulatedMotor` with real-backed devices, same ABCs).
- Implement `BuildObservation` / `ApplyCommand` / the `controlled` flag + pinned avatar
  in `OceanColony`.
- Wire Sophia's output through Talos's `compile(intent) → cmd_vel`.

**Deliverable:** Sophia operates one creature end-to-end via Talos.
**Verification:** a logged episode where Sophia's intents produce coherent navigation;
per-entity reward (energy/lifespan) is readable; determinism holds in `driven` mode.
**GATE:** is the loop stable and legible enough to build on?

---

## Phase 2 — A real physical body · ~1–2 wks

**Goal:** actuation maps to dynamics, not kinematic teleport (prereq for any transfer
and for CWM-G to have something real to predict).

- Build the **grounded-avatar physics** already designed in the sea-to-land spec for the
  controlled entity: Rigidbody, thrust/torque/buoyancy, the undulatory gait as *actuated*
  locomotion, drag/currents.
- `cmd_vel` → forces (not direct pose writes).

**Deliverable:** a force-driven swimming body under `cmd_vel`.
**Verification:** momentum/drag visible; the same intent vocabulary still works through
the continuous controller; no regression to the evolved population's path.
**GATE:** is the body dynamically plausible enough to be worth modelling?

---

## Phase 3 — ROS 2 unification with TurtleBot3 · ~1–2 wks

**Goal:** the *same* Talos interface drives sim creature and TurtleBot3.

- If Phase 0/1 used a thin socket, port the bridge to **ROS 2** (Unity Robotics Hub or
  `Ros2ForUnity`): publish `/odom /imu /scan` (+ `/camera`), subscribe `/cmd_vel`, with
  per-entity namespacing.
- Bring up the **TurtleBot3** publishing the *same core manifest*; run the *same* Sophia
  behaviour against it with zero interface change.

**Deliverable:** one Sophia navigation behaviour, two bodies (sim + robot), one contract.
**Verification:** a behaviour developed on the creature runs on the TurtleBot3 unmodified
(allowing for tuning, not interface change).
**GATE:** does the abstraction actually transfer, or did sim assumptions leak in?

---

## Phase 4 — CWM-G grounding & throughput · ~2–4 wks (optional, value-driven)

**Goal:** feed Sophia's grounded world model real perception-action data.

- Stream frames/features into the `logos_perception` ingest + JEPA runner; let CWM-G
  learn to predict the sim's dynamics.
- Add a **headless, fast-forwarded, `driven`-clock path** (bypass rendering/the ROS 2
  realtime bridge) if training needs many frames; optionally N-parallel instances.

**Deliverable:** CWM-G predicting in a real continuous world; (optional) fast training.
**Verification:** k-step imagination rollouts track actual sim rollouts better than on
synthetic data.
**GATE:** is grounded prediction improving Sophia's behaviour enough to justify the cost?

---

## Phase 5 — The differentiators (defer until earned) · open-ended

Only once 1–3 are solid:

- **Multi-entity / swarm:** Sophia operating several creatures at once (the "dozens of
  drones" analog) — per-entity namespaced manifests already make this mechanical.
- **The living ecology as curriculum:** embodied agents inside genuine coevolutionary
  pressure (predators, food webs, non-stationarity) — the thing no off-the-shelf
  robotics sim offers. This is the long-run payoff; do not build on it first.
- **Exotic-sense research:** chemoreception/lateral-line/electroreception as `ext`
  channels for studying multimodal sensor fusion in Talos.
- **Transfer-grade fidelity:** sensor-noise models + domain randomisation for serious
  sim-to-real.

---

## Dependency order & what to defer

```
Phase 0 (spike) ──► Phase 1 (loop) ──► Phase 2 (body) ──► Phase 3 (ROS2 + TB3)
                                                   └──► Phase 4 (CWM-G / throughput)*
                                                   └──► Phase 5 (swarm / ecology)*
                                                        * value-driven, deferrable
```

**Deferred from v1, on purpose:** the ecology, the swarm, exotic senses, camera vision,
feeding/buoyancy actuators, headless training throughput, transfer-grade fidelity. None
is on the critical path to proving `Sophia → Talos → mobile entity`; each is a later
dividend.

**The whole bet in one line:** prove the mobile-navigator loop on the cheap, deterministic
creature first (Phases 0–2), unify it with the TurtleBot3 (Phase 3), and only then spend
on the things — grounded world-modelling and the living ecology — that make this world
worth more than a gridworld.
