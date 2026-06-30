# SteerableEbtBody — the substrate's first citizen

**Branch:** `embodied-substrate` (off `dev`)
**Date:** 2026-06-30
**Status:** design for owner approval (not yet implemented)
**Scope:** STEP 2 of the redesign — swap a single, deterministic, persistent, steerable, depth-controlling EBT body in behind the existing `IAvatar` seam in place of the PhysX `Swimmer`. This is a focused surgery (one new body + one factory + a thin tick hook + a few accessors on `Sim`), **not** a teardown of the LOD split.

---

## 0. The one-paragraph thesis

`SwimEval.Sim` is *already* a complete, Unity-light, deterministic EBT integrator. Today it is used one-shot: construct → warmup → measure → discard, and it is deliberately crippled for measurement (heading frozen at construction, `_vCom.y` zeroed every step, no persistence). STEP 2 does not write a new physics engine. It **keeps `Sim` alive across frames**, **un-freezes its heading** (steer), **un-zeroes its vertical DOF** (depth/buoyancy), and **wraps it in an `IAvatar`** so the seam at `OceanColony.cs:984`/`ColonyAvatars.Sync` drives it exactly as it drives the PhysX Swimmer. Every genuinely-new force term is an *addition to the existing `fStream` assembly* (`SwimEval.cs:483`), faithful to the same Lighthill law, not a parallel arbitrary system.

---

## 1. Architecture (the new types)

Three new types plus a handful of accessors on the existing `Sim`.

### 1.1 `SteerableEbtBody : IAvatar`
The per-creature live body. Owns the persistent `Sim` (reconstructed once at birth) and the small amount of control state that the data tier pushes in each frame.

```
internal sealed class SteerableEbtBody : IAvatar
{
    readonly SwimEval.Sim _sim;        // persistent integrator (pos/vel/rot/_t carried across frames)
    Vector3 _desiredHeading;           // latched from Sync (FoodHeading), XZ unit
    Vector3 _waterVel;                 // latched from Sync (CurrentVel), world frame, y==0
    float   _targetY;                  // preferred depth band (from troph), world Y
    readonly float _yawRate;           // bounded turn rate, from agility gene (deterministic)
    bool _alive = true;

    // IAvatar
    public bool IsAlive => _alive;
    public Vector3 Center => _sim.ComNow();                 // = _xCom + mass-weighted pose offset
    public void ClampBelowSurface(float seaY);              // clamps _sim COM y, zeros upward _vCom.y
    public Vector3 DesiredHeading { set => _desiredHeading = value; }
    public Vector3 WaterVel       { set => _waterVel = value; }

    // driven by the FixedUpdate hook (NOT by Sync):
    public void Tick(float fixedDt);   // steer + N substeps + drift + clamp
}
```

### 1.2 `EbtAvatarFactory : IAvatarFactory`
Replaces `SwimmerAvatarFactory`. **No `Transform`, no GameObjects, no PhysX.** `Make(Ent e)` reconstructs the body and seeds the persistent `Sim` at the creature's current world position; `Destroy` just flips `_alive` (nothing to release).

```
internal sealed class EbtAvatarFactory : IAvatarFactory
{
    readonly IAvatarHost _host;   // only for SeaY at birth (initial _targetY)
    public EbtAvatarFactory(IAvatarHost host) { _host = host; }

    public IAvatar Make(Ent e)
    {
        var segs = SwimEval.Reconstruct(e.genome, out int tail);     // once, at birth
        Vector3 comRest = SwimEval.CenterOfMass(segs, out float mBody);
        Vector3 fThrust = Horizontal(comRest - segs[tail].restPos);  // head-ward, same rule as RunEpisode
        var sim = SwimEval.Sim.CreateLive(segs, tail, mBody, e.genome.swimFreq,
                                          fThrust, spawnPos: e.pos, v0: Vector3.zero);
        float targetY = DepthTargetFor(e, _host.SeaY);
        return new SteerableEbtBody(sim, targetY, yawRate: YawRateFromAgility(e.agility));
    }

    public void Destroy(IAvatar a) { if (a is SteerableEbtBody b) b.Kill(); }
}
```

`SwimEval.Reconstruct`, `CenterOfMass`, and `Segment.volume`/`mass` already exist and are pure. The only new public surface on `SwimEval` is a *live* `Sim` factory + a few accessors (Section 4).

### 1.3 The tick hook (the one structural addition to the seam)
`Sim` advances at the physics rate, but `ColonyAvatars.Sync` runs in **`Update`** (variable dt) and only *reads* `Center` / *pushes* heading+water. The PhysX Swimmer advanced itself in its own `MonoBehaviour.FixedUpdate`; an EBT body has no MonoBehaviour. So we need a deterministic FixedUpdate driver. Minimal options in Section 7 (Open Choice E). The recommended shape: add `void FixedTick(float fixedDt)` to `ColonyAvatars` that loops live avatars and calls `Tick`, invoked from `OceanColony.FixedUpdate` (the same place the sim's fixed clock already lives). `Sync` is unchanged except that the write-back now reads a position the body integrated in `FixedTick`.

---

## 2. Persistent Sim state + lifecycle

| Phase | Trigger | Action |
|-------|---------|--------|
| **Birth** | `Factory.Make(e)` (entity enters near radius, `_avatars.Count < maxAvatars`) | `Reconstruct(genome)` → segments + tail (once). `CenterOfMass` → `mBody`, rest COM. Seed `_xCom` so `ComNow()==e.pos`, `_vCom=0`, `_t=0`, `_fThrust=head-ward`, `Pose(0)`. |
| **Live** | `ColonyAvatars.FixedTick(fixedDt)` each `FixedUpdate` | Steer `_fThrust` toward latched `_desiredHeading`; run `N` substeps of `Sim.Step(measuring:false)` with the un-zeroed vertical DOF; add `_waterVel` drift; clamp depth band. |
| **Read-back** | `ColonyAvatars.Sync` each `Update` | `e.pos = a.Center` (`= _sim.ComNow()`), surface clamp, then `a.DesiredHeading = host.FoodHeading(e)`, `a.WaterVel = host.CurrentVel(e.pos)`. |
| **Death/cull** | `Factory.Destroy(a)` (out of range or entity died) | `_alive=false`. No GameObject/PhysX teardown. |

The persistent state **is** the `Sim` object: `_t`, `_xCom`, `_vCom`, `_pos[]`, `_prevPos[]`, `_rot[]`, plus the now-mutable `_fThrust`/`_nThrust`. All are instance fields, no mutable statics, allocation-free after construction — i.e. already serializable persistent body state, which is exactly what the headless-substrate / data-server thread wants.

---

## 3. The live Step (per `FixedTick`)

Pseudocode for `SteerableEbtBody.Tick(float fixedDt)`:

```
// (1) STEER — once per FixedTick, NOT per substep. Heading is already latched by Sync.
_sim.SteerToward(_desiredHeading, _yawRate, dt: fixedDt);   // bounded yaw of _fThrust about world up

// (2) LATCH the current ONCE (avoid mid-block field drift); water is world-frame transport
Vector3 drift = _waterVel;     // y == 0 by construction of CurrentVel

// (3) SUBSTEPS — fixed integer count N (Open Choice D); Dt=1/120 verbatim
for (int k = 0; k < N; k++)
{
    _sim.StepLive(_targetY);   // = Step(false) but with the vertical force terms (Section 5)
    _sim.AddWorldDrift(drift * SwimEval.Dt);   // passive transport, added to _xCom (NOT into _vCom)
}

// (4) SOFTWARE SPEED CAP (replaces rb.maxLinearVelocity) — deterministic clamp of |_vCom|
_sim.CapSpeed(MaxSimSpeed);

// (5) DEPTH CLAMP — once, after all substeps (never inside the substep loop)
_sim.ClampColumn(seaYMinus320, seaYMinus1);    // mirrors Move's Clamp(y, seaY-320, seaY-1)
```

Critical determinism rules baked into this order:
- **`FoodHeading` is consumed exactly once per FixedTick** (it was already called in `Sync`/`Update` and latched into `_desiredHeading`). It must **not** be re-evaluated per substep — it draws `navRng` (`OceanColony.cs:1401`), and an extra draw shifts the seeded sequence for every far creature and breaks the golden hash. (See determinism note, Section 6.)
- **`_waterVel` is latched once** per tick, not re-read per substep.
- **No `Rand`.** The data tier's `Move` adds a random vertical wobble (`OceanColony.cs:1483`); the EBT body replaces it with the deterministic depth-seeking PD term — *better* faithfulness (a body with a depth sense holds its layer), and zero RNG.
- **Clamp last.** Position edits (surface/column clamp) happen after the substep loop so they are invariant to `N`.

---

## 4. The seam — how it swaps in, and the narrow-gate guarantee

### 4.1 The one-line swap
`OceanColony.cs:385-386` is the sole factory wiring point:

```
// before:
var avatarFactory = new SwimmerAvatarFactory(transform);
// after:
var avatarFactory = new EbtAvatarFactory(this);   // 'this' already satisfies IAvatarHost (lines 1301-1304)
```

Nothing else in `OceanColony` or `ColonyAvatars` changes for the swap itself. The structural addition (Section 1.3 tick hook) is independent and lands first.

### 4.2 Why the golden master stays byte-identical at the narrow gate
The fork gate is `OceanColony.cs:984`: `if (!_avatars.Has(c.id)) Move(c, cDt)`.

- **`maxAvatars = 0`:** `Make` is never called, `Has()` is always false, **every** creature runs the unchanged gradient `Move`. The EBT code is *present but never executed*. The golden **D=39** baseline is byte-identical because not a single integration path changed and no new RNG draw exists. This is the guard for landing the new types.
- **`maxAvatars = small N`:** only those ≤ N near-field entities skip `Move` and get `e.pos = a.Center` instead. The other thousands are bit-identical. The hash *will* change for the avatared entities (their position now comes from EBT physics, not the gradient) — that is the *intended* divergence, and it is bounded to N entities while the population stays data-tier-dominated. The golden test is therefore run at `maxAvatars=0` to prove "added but inert," and a *separate* small-N determinism test proves "same genome + same inputs → same trajectory across sessions."

### 4.3 Blast radius
`ColonyAvatars.ApplyHighlight` downcasts `a is SwimmerAvatar` (`:253`). For a `SteerableEbtBody` this cast silently fails → highlight skipped. That is the correct minimal-blast-radius behavior; no other code downcasts `IAvatar`. (If highlight-on-avatar matters, add an `IHighlightable` later — out of scope for STEP 2.)

### 4.4 New surface on `SwimEval.Sim`
`Sim` is currently `private sealed`. STEP 2 needs it drivable. Recommended (least leakage): make `Sim` `internal` and add narrow methods, keeping all fields private:
- `static Sim CreateLive(segs, tail, mBody, swimFreq, fThrust, spawnPos, v0)` — like the existing ctor but seeds `_xCom` so `ComNow()==spawnPos`.
- `void SteerToward(Vector3 desiredXZ, float yawRate, float dt)` — rotate `_fThrust` toward `desiredXZ` by ≤ `yawRate*dt`, re-derive `_nThrust = Cross(up,_fThrust).normalized`.
- `void StepLive(float targetY)` — `Step` with the vertical terms (Section 5) instead of `_vCom.y=0`.
- `void AddWorldDrift(Vector3 d)` / `void CapSpeed(float)` / `void ClampColumn(float lo, float hi)`.
- `ComNow()` already exists (`:417`).

This keeps `Sim` a sealed-by-discipline integrator with a small, testable control surface, and leaves the one-shot `RunEpisode` path untouched (it never calls the live methods, so `Evaluate` stays bit-identical → all existing SwimEval tests keep passing).

---

## 5. The faithful new physics (steering + depth/buoyancy)

The horizontal EBT plane and the vertical plane are **decoupled by construction**: every gait joint flexes about **local up** (`Pose`, `SwimEval.cs:403`), so the tail's lateral velocity `V_t` and backbone slope `s` are purely horizontal regardless of vertical motion. The tail delivers streamwise thrust; the vertical DOF carries buoyancy + depth equilibrium. Adding vertical force therefore does **not** disturb the horizontal force law.

### 5.1 Steering (un-freeze the heading)
Today `_fThrust` is frozen at construction. Make it live and rotate it toward `_desiredHeading`. This is faithful because the kinematics already make the gait propel the body along `_fThrust` (thrust is applied as `tReact * _fThrust`, `:483`) — yaw the heading and you yaw the thrust direction, exactly as the PhysX Swimmer's rudder yaws the compound body. **No torque machinery, no new force.** The yaw law mirrors `Swimmer.SteerToward`'s proportional rudder, bounded by a per-tick rate:

```
ang   = SignedAngle(_fThrust, desiredXZ, up);                 // degrees
step  = Clamp(ang / 45f, -1f, +1f) * yawRate * dt;            // bounded, deterministic
_fThrust = Quaternion.AngleAxis(step, up) * _fThrust;  _fThrust.y = 0; _fThrust.Normalize();
_nThrust = Cross(up, _fThrust).normalized;
```

`yawRate` derives from the **agility** form-cache gene (`Ent.cs:32`) so turn inertia is a property of the body, not a global knob — form-is-function. (Open Choice A weighs this "yaw-the-whole-body" approach against asymmetric-gait and body-frame reorient.)

### 5.2 Depth/buoyancy (un-zero the vertical DOF)
Remove `_vCom.y = 0f` (`SwimEval.cs:486`) on the live path and add two **vertical** force terms into `fStream` (`:483`) before the `M_eff` solve, so buoyancy and depth-seeking are folded through the *same* added-mass matrix as thrust (consistent, stable):

```
// (a) BUOYANCY — net of weight vs displaced water, a real Archimedean term.
//     totalVolume = Σ seg.volume (precomputed once at construction).
float fBuoy  = (RhoSim - avgDensity) * totalVolume * gSim;     // sign set by the density gene

// (b) ACTIVE DEPTH-SEEKING — a swim-bladder analog: a PD controller toward the troph's band.
float fDepth = Kp * (targetY - ComNow().y) - Kd * _vCom.y;

fStream = tReact * _fThrust + fDrag + (fBuoy + fDepth) * Vector3.up;
```

Faithfulness notes:
- **Buoyancy is the real force, not a fiat.** The PhysX Swimmer sets `useGravity=false` and shoves bodies under the surface by hand; the EBT body computes displaced-volume buoyancy from `Segment.volume` and the density gene — the gene now *means* something vertically (gas-light floats, dense sinks), matching the data tier's `(neutralDensity - density)*buoyancyForce` intent but as a volumetric force.
- **Depth-seeking is a controller, not a teleport.** `Kp/Kd` give a critically-damped homing to the preferred band; no RNG, no position hack. `targetY` reuses the data tier's own policy: `seaY - detritusDepth` for detritivores (troph 2), `seaY - photicTarget` for photo-grazers, pinned vent depth for chemotrophs — *identical* branch to `Move` (`OceanColony.cs:1476`), so the body homes to the same layer the data tier targets.
- **Unit caveat (real, flagged as Open Choice B/C):** `SwimEval` uses `RhoWater = 1000` (kg/m³) for *added mass*, but `Segment.mass` and the density gene live in **abstract sim units** (`neutralDensity≈4`). A literal `(1000·V − mBody)·g` would be unit-inconsistent and explode. The buoyancy term must use a **sim** water density `RhoSim` chosen so `avgDensity≈4` is near-neutral (the grounding's `RhoSim ≈ 4–5`), i.e. the body's buoyancy law lives in the *same abstract units as the density gene and the data tier's `neutralDensity`*, NOT in the kg/m³ frame the added-mass quadrature uses. This is deliberate self-consistency (the rule: lawful + self-consistent over veridical), and it is exactly the fork the owner should rule on.

### 5.3 What is faithfully discarded from the PhysX Swimmer
HingeJoint spring/damper → `Pose()`. `AddForce/AddTorque`/Rigidbody → the `M_eff` solve. `rb.maxLinearVelocity` → software `CapSpeed`. `useGravity=false` + surface shove → explicit buoyancy + `ClampColumn`. Multi-rigidbody compound → single COM + per-segment kinematic `_pos[]`. The anisotropic-drag thrust *principle* is preserved exactly — the EBT reactive tail term is the boundary-integral form of the same Lighthill physics the Swimmer's broadside drag approximates volumetrically.

---

## 6. Determinism (mandatory, bit-reproducible)

| Requirement | How it is met |
|---|---|
| Fixed timestep | `SwimEval.Dt = 1/120` verbatim (`:59`); never `Time.fixedDeltaTime`. |
| Fixed substep count | Integer `N` per FixedTick (Open Choice D); no fractional time accumulation. |
| No RNG in the body | `Sim.Step` has none; steering uses a deterministic yaw law; depth uses a deterministic PD — the `Move` `Rand` wobble (`:1483`) is dropped. |
| `navRng` sequence preserved | `FoodHeading` consumed **once per FixedTick** (latched in `Sync`), matching the one draw a far creature's `Move` makes. Never per-substep. |
| No wall-clock / mutable statics | `_t += Dt` each step (`_t = steps·Dt` exactly); all state is instance fields; no `Time.*`. |
| Current applied as transport | `_waterVel` added to `_xCom` as a positional offset (`AddWorldDrift`), exactly as `Move` does `c.pos += CurrentVel*dt` — not injected as an impulse into `_vCom`. |
| Clamp determinism | Surface/column clamps applied once after the substep loop, invariant to `N`. |
| Cross-session reproducibility | Same genome + same latched (`_desiredHeading`, `_waterVel`, `seaY`) inputs → identical trajectory. (FP caveat inherited from `Sim`: bit-exact within the same IEEE-754 FPU config; `LambK` runs once at construction, never per-step.) |

The determinism boundary is unchanged: it is still the `Has(id)` gate at `OceanColony.cs:984`. At `maxAvatars=0` the EBT code is inert and D=39 is preserved exactly.

---

## 7. Open choices (owner to approve)

### A. Steering mechanism
- **Options:** (1) **Yaw-the-whole-body** — rotate `_fThrust`/`_nThrust`, gait follows heading (cheapest, faithful since gait is about local-up). (2) **Asymmetric gait** — bias per-side `ampDeg`/`phase` so the wake itself turns the body (most faithful to real fish, but needs an extra control DOF and re-derives turning thrust). (3) **Body-frame reorient** — rotate the whole pose frame including `_rot[]` (visually richer banking, but the EBT sampling assumes heading-aligned tip kinematics).
- **Recommendation:** **(1)** for STEP 2 (it is the faithful minimum and matches the Swimmer's proven rudder), with `yawRate` from the agility gene. Defer (2) as a later faithfulness upgrade once turning is in the fitness loop.

### B. Depth control
- **Options:** (1) **Passive density buoyancy only** — body drifts to neutral depth, no active seeking (most minimal, but bodies cannot hold a feeding band). (2) **Active pitch/depth-seeking PD** on top of buoyancy (homes to the troph band; a swim-bladder analog). (3) **Pitch the gait** (tilt undulation plane) to generate vertical thrust hydrodynamically (most faithful, but couples the vertical plane back into the EBT term and needs a new pitch joint).
- **Recommendation:** **(1)+(2)** — buoyancy + a critically-damped depth PD. It reproduces the data tier's layer-holding deterministically and keeps the vertical plane decoupled from the EBT thrust. Defer (3).

### C. Buoyancy units / `RhoSim`
- **Options:** (1) **Abstract-unit buoyancy** — `RhoSim ≈ 4–5` so the density gene (≈4) is near-neutral; lives in the same units as `neutralDensity`/data tier. (2) **Literal kg/m³** — reconcile the whole density gene to SI (large, invasive, breaks the COT cancellation contract). (3) **Reuse the data tier law verbatim** — `(neutralDensity − density)·buoyancyForce` as a vertical force, no volume term.
- **Recommendation:** **(1)** (volumetric, abstract-unit) — it is lawful *and* self-consistent with the existing density gene, and makes `Segment.volume` carry real meaning. Flag that the constant `RhoSim` (and `gSim`, `Kp`, `Kd`, `MaxSimSpeed`) need one calibration pass against a few known genomes.

### D. Substeps per FixedUpdate
- **Options:** fixed **2**; fixed **3**; or `round(Time.fixedDeltaTime / Dt)`.
- **Recommendation:** a **fixed compile-time `N`** (2 or 3 by measured stability), NOT derived from `Time.fixedDeltaTime` (which can vary by platform/config and would break bit-reproducibility). Pick the smallest `N` that keeps the `M_eff` solve stable for the stiffest genomes.

### E. The FixedUpdate tick driver
- **Options:** (1) **`IAvatar.Tick` + `ColonyAvatars.FixedTick`** called from `OceanColony.FixedUpdate` (explicit, testable, no GameObjects — matches the EditMode-fakes test style). (2) A hidden **MonoBehaviour ticker** per body (mirrors the Swimmer's self-FixedUpdate but reintroduces GameObjects we just removed). (3) Drive substeps inside `Sync` (rejected — `Sync` is in `Update`, variable dt, would be non-deterministic).
- **Recommendation:** **(1)** — add `Tick` to `IAvatar` and a `FixedTick` loop on `ColonyAvatars`, invoked from the existing `OceanColony.FixedUpdate`. Keeps the body headless and unit-testable with fakes, and it is the only structural seam change.

### F. Reuse vs replace the data-tier `FoodHeading`
- **Options:** (1) **Reuse verbatim** via `IAvatarHost.FoodHeading` (the body executes the same navigation the data tier computes — one source of truth, one `navRng` draw). (2) **Replace** with a body-local sensory policy (richer, but forks navigation and risks `navRng` divergence).
- **Recommendation:** **(1)** for STEP 2. The body is the *physical executor* of an existing policy; the genuinely-new work is the force law, not the where-to-go. Keep `FoodHeading`/`CurrentVel` as the published oracle; revisit body-local sensing only after the substrate is proven.

---

## 8. Migration toehold (what lands, in order)

1. **Tick seam (inert):** add `IAvatar.Tick(float)`; implement as no-op on `SwimmerAvatar` (it self-ticks in PhysX FixedUpdate); add `ColonyAvatars.FixedTick` + the `OceanColony.FixedUpdate` call. Golden D=39 unchanged (Swimmer ignores it). Ship.
2. **`Sim` live surface:** make `Sim` `internal`; add `CreateLive`/`SteerToward`/`StepLive`/`AddWorldDrift`/`CapSpeed`/`ClampColumn`. `RunEpisode`/`Evaluate` untouched → all SwimEval tests bit-identical. Ship.
3. **`SteerableEbtBody` + `EbtAvatarFactory`:** new files, fully unit-tested with fakes (no GameObjects), but **not yet wired**. Golden unchanged. Ship.
4. **The swap, gated:** change `OceanColony.cs:385` to `new EbtAvatarFactory(this)`. Verify **golden byte-identical at `maxAvatars=0`** (proves "added but inert"), then a small-N cross-session determinism test (proves "same genome → same trajectory"). Ship.
5. **Calibration pass:** tune `RhoSim`, `gSim`, `Kp`, `Kd`, `yawRate`, `MaxSimSpeed`, `N` against a handful of known genomes; record in the instrumentation log. Then raise `maxAvatars` off 0 deliberately.

Each step is independently verifiable and reversible; the narrow gate keeps the golden master meaningful throughout. This is the substrate's first citizen — proven in isolation, swapped in one line, guarded by the gate.
