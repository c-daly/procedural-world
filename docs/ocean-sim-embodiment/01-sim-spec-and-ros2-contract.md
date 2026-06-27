# Talos Simulation Specification & ROS 2 Contract (ocean creature ∥ TurtleBot3)

**Date:** 2026-06-26 · **Status:** design for review · **Audience:** engineers
implementing the Talos↔ocean-sim seam.

This document defines the concrete interface a Talos-driven entity advertises, maps it
to **actual ocean-sim code symbols** and to **TurtleBot3 ROS 2 topics**, and specifies
the bridge. It assumes doc 00's thesis: the creature and the TurtleBot3 are the same
*mobile-navigator* archetype, so they share one contract.

---

## 1. The Talos "simulation specification" (proposed)

A Talos *entity* — sim or robot — advertises a **manifest**:

```
EntitySpec:
  entity_id:        str                 # which body Sophia is driving
  kind:             "sim" | "robot"
  frame:            "2d" | "3d"         # planar (TurtleBot3) vs volumetric (creature)
  sensors:          [SensorSpec]        # each → a Talos Sensor.read()
  actuators:        [ActuatorSpec]      # each → a Talos Actuator command
  clock:            "driven" | "realtime"   # driven = agent calls step(); realtime = wall-clock
  lifecycle:        {spawn, reset, despawn}

SensorSpec:   { name, modality, dtype, shape, units, rate_hz, tier }
ActuatorSpec: { name, dof, dtype, units, limits, tier }
```

`tier ∈ {core, ext}` is the load-bearing field: **`core` = transferable mobile spine**
(present on both creature and robot); **`ext` = sim-only** (chemoreception, etc.). Sophia
binds to `core` by default; `ext` channels are opt-in and never required for a behaviour
meant to transfer to hardware.

This manifest is the thing the ocean sim *defines first* (it's the richest available
instance) and the TurtleBot3 then implements a subset of.

---

## 2. The transferable mobile core vs. sim-only extensions

### 2.1 Sensors

| Manifest name | Tier | Creature source (ocean sim) | TurtleBot3 source | ROS 2 msg |
|---|---|---|---|---|
| `odom` (pose+twist) | core | `Ent.pos`, derived heading & speed | wheel odometry | `nav_msgs/Odometry` on `/odom` |
| `imu` (lin accel, ang vel) | core | synthesise from per-tick Δvelocity in `FarTick` | onboard IMU | `sensor_msgs/Imu` on `/imu` |
| `range` (egocentric range+bearing to salient features/obstacles) | core | distances to nearest food / predator / seabed (`PreyAt`, `plankton.DensityAt`, terrain `HeightAt`) projected to bearings | 360° LIDAR | `sensor_msgs/LaserScan` on `/scan` |
| `camera` (RGB) | core* | offscreen Unity camera rendered from the `Swimmer` avatar | Pi camera (Waffle) | `sensor_msgs/Image` on `/camera/image_raw` |
| `health` (energy/charge, integrity) | core | `Ent.energy`, `Ent.integrity` | battery state | `sensor_msgs/BatteryState` (or custom) |
| `chemo` (smell gradient) | **ext** | `Ent.eff[F_Smell]` × scalar field gradient | — | custom |
| `lateral_line` (near-field flow) | **ext** | `Ent.eff[F_Lateral]` × local flow/`CurrentVel` | — | custom |
| `electro` (near-field field) | **ext** | `Ent.eff[F_Electro]` | — | custom |
| `baro` / `depth` | **ext** | `seaY - Ent.pos.y`, `Ent.eff[F_Baro]` | — | custom |

\* `camera` is *core* in the sense both platforms can provide it, but is optional for a
first slice (the `range` channel is cheaper and enough to navigate).

> **Key refactor.** The sim currently exposes **fused** perception:
> `Perception(c) = max(vision·light, smell)` (OceanColony.cs ~L1608). For Talos, expose
> the **pre-fusion, per-modality** readings as distinct channels — fusing is the
> cognitive layer's job, not the body's. Keep the fused scalar for the evolved
> population; add a raw tap for controlled entities.

### 2.2 Actuators

| Manifest name | Tier | DOF | Creature mapping | TurtleBot3 mapping | ROS 2 msg |
|---|---|---|---|---|---|
| `cmd_vel` (body velocity) | core | linear.x, angular.z (+ linear.z for 3D) | forward thrust + yaw rate (+ vertical/pitch as 3D ext) applied to the avatar Rigidbody | differential drive | `geometry_msgs/Twist` on `/cmd_vel` |
| `feed` (bite/graze) | **ext** | 1 (trigger) | gate the existing graze/predation intake at the creature's cell | — | custom |
| `buoyancy` | **ext** | 1 | bias `Ent.density` vs `neutralDensity` | — | custom |

**Design rule:** a behaviour that uses only `core` sensors + `cmd_vel` is, by
construction, transferable to the TurtleBot3 unchanged. `ext` channels add ocean realism
but stay sim-local.

---

## 3. Where each signal taps into the ocean-sim code

All references: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` unless noted.

- **Controlled-entity flag.** Add `bool controlled` (and an `entity_id`) to `Ent`. In
  `FarTick`, for `controlled` entities **skip the `Move(c, dt)` call** (the scripted
  brain) and instead apply the externally-supplied `cmd_vel` to the body. Everything
  else in `FarTick` (energetics, death, reproduction eligibility) can continue, so the
  controlled creature still *lives* in the ecology.
- **Observation read-out.** A `BuildObservation(Ent c)` helper assembles the manifest:
  `pos`/heading/`speed` (odom), per-modality senses (split out of `Perception`/`SeesBy`),
  range-to-features via the existing grid queries (`PreyAt`, `plankton.DensityAt`,
  `SnowAt`), `energy`/`integrity` (health).
- **Action apply.** A `ApplyCommand(Ent c, Cmd cmd)` sets the avatar Rigidbody's
  thrust/torque (reuse the grounded-avatar physics path designed in the sea-to-land
  spec) or, in the data tier, integrates `cmd_vel` into `Ent.pos`/heading directly.
- **Camera (optional).** Attach an offscreen `Camera` to the `Swimmer` avatar
  (`MakeAvatar`/`SwimmerBuilder`); `RenderTexture` → byte buffer → bridge.
- **Body locus.** Controlled entities should be **pinned as near-field avatars**
  (force them into the `avatars` set regardless of `nearRadius`) so they have a real
  `Swimmer` body and physics, not just a data record.

---

## 4. The bridge (Unity C# ↔ Talos Python)

**Recommended: ROS 2**, because it unifies sim and TurtleBot3 under one transport and
matches `docs/designs/talos-ros2-integration.md`.

```
Unity (ocean sim)                         Python (Talos / Sophia)
┌───────────────────────────┐             ┌───────────────────────────┐
│ OceanColony               │  ROS 2 DDS  │ Talos                     │
│  controlled Ent + Swimmer │ ───────────►│  Sensor subclasses        │
│  • publishes /odom /imu   │   topics    │   .read() ← latest msg    │
│    /scan /camera/health   │             │                           │
│  • subscribes /cmd_vel    │ ◄───────────│  Actuator subclasses      │
│  ROS-TCP-Connector or     │             │   .set_*() → /cmd_vel     │
│  Ros2ForUnity             │             │  EntitySpec ← manifest    │
└───────────────────────────┘             └───────────────────────────┘
```

- **Unity side:** Unity Robotics Hub `ROS-TCP-Connector` (+ `ROS-TCP-Endpoint`) supports
  ROS 2; `Ros2ForUnity` is a lower-latency native alternative. Publish the manifest once
  (latched topic / service), then stream sensors and subscribe `/cmd_vel`.
- **Talos side:** add `Sensor` subclasses whose `read()` returns the latest message for
  their topic, and `Actuator` subclasses whose commands publish `Twist`. These *replace
  the synthetic `SimulatedCamera`/`SimulatedMotor`* with real-backed ones — same ABCs,
  real data. The `EntitySpec` is consumed to instantiate the right device set.
- **Namespacing:** per-entity topic prefix (`/<entity_id>/...`) so the *same* code drives
  one creature, many creatures (swarm), or one TurtleBot3.

**Thin-first option:** if ROS 2 is too heavy for a Phase-0 spike, a single
WebSocket/gRPC channel carrying the same manifest+obs+cmd schema works and can be swapped
for ROS 2 later without changing the Talos device abstraction.

---

## 5. The symbolic ↔ continuous boundary (inside Talos)

**[ASSUMPTION — verify against Sophia's real action API.]** Sophia today appears to
plan *symbolically* (`PlanNode`: `move_to`/`grasp`/... → Neo4j). A mobile navigator needs
continuous control. Put the translation **in Talos**:

```
Sophia  ──intent──►  Talos.compile(intent) ──cmd_vel stream──►  entity
        ◄─percept──  Talos.lift(sensors)   ◄──raw sensors─────
```

- **Down (intent → motion).** A small vocabulary, e.g. `move_to(x)`, `approach(entity)`,
  `ascend/descend`, `hold`, `flee(entity)`. Talos runs a local continuous controller
  (pure pursuit / potential field) that emits `cmd_vel` until the intent is satisfied or
  superseded. Same controller serves the TurtleBot3.
- **Up (sensors → percepts).** Talos lifts raw streams into whatever Sophia/CWM-G
  consumes — feature dicts, frame embeddings (the `logos_perception` ingest path), or
  symbolic events ("predator in range"). The level is a Sophia decision; Talos just owns
  the adapter.

This keeps Sophia symbolic, encapsulates continuous control for reuse across
sim+robot, and is the same split the TurtleBot3 needs regardless.

If Sophia *does* emit continuous actions directly, the `compile` step collapses to a
pass-through and this section simplifies — hence verifying R1 (doc 00 §6) first.

---

## 6. Clock, lifecycle, determinism

- **Clock.** Support two modes in the manifest: `realtime` (sim free-runs on Unity's
  loop; bridge samples latest — fine for live Sophia + eval) and `driven` (the agent
  calls `step(dt)`; the sim advances exactly one tick and returns the observation — for
  reproducibility and any training). The sim core (`FarTick`) is already data-only, so a
  `driven` mode is a matter of decoupling it from `FixedUpdate`.
- **Lifecycle.** `spawn(entity_id, at)` promotes/creates a controlled `Ent` + pinned
  avatar; `reset(seed)` re-seeds the sim (it's already seedable) to a reproducible
  initial state; `despawn` returns the entity to the evolved population or removes it.
- **Determinism.** For reproducible runs, drive the sim in `driven` mode from the agent
  clock (don't mix wall-clock and seeded RNG). The sim's strict draw-order discipline is
  preserved as long as the controlled entity's action injection happens at a fixed point
  in the tick (recommend: where `Move` would have been called).

---

## 7. Minimal first-slice manifest (concrete)

For Phase 1 (doc 02), the smallest manifest that is still a real loop:

```
EntitySpec(kind="sim", frame="3d", clock="realtime",
  sensors=[
    SensorSpec("odom",  "pose_twist", float32, (6,), "m, m/s, rad, rad/s", 20, "core"),
    SensorSpec("range", "range_bearing", float32, (N,2), "m, rad", 20, "core"),
    SensorSpec("health","scalar2", float32, (2,), "energy, integrity", 5, "core"),
  ],
  actuators=[
    ActuatorSpec("cmd_vel", dof=2, dtype=float32, units="m/s, rad/s",
                 limits={lin:[0,vmax], ang:[-wmax,wmax]}, tier="core"),
  ])
```

No camera, no exotic senses, no feeding — just *perceive position + nearby salient
features, command a velocity, survive*. That is enough to prove `Sophia → Talos →
creature` and is byte-for-byte the shape the TurtleBot3 will later present.
