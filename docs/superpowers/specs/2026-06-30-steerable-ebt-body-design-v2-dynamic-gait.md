# SteerableEbtBody v2 — proper dynamic gait with EMERGENT turning

**Branch:** `embodied-substrate` (off `dev`)
**Date:** 2026-06-30
**Status:** revised design for owner approval (not yet implemented)
**Supersedes:** `docs/superpowers/specs/2026-06-30-steerable-ebt-body-design.md` (v1)
**Scope:** STEP 2 of the redesign — swap a single, deterministic, persistent, **self-steering**, depth-controlling EBT body in behind the existing `IAvatar` seam in place of the PhysX `Swimmer`. This revision upgrades `SwimEval.Sim` from a frozen-frame COM-translator to a **real rigid body** (position + orientation + linear + angular velocity) so that **turning EMERGES from the physics of an asymmetric gait** — no commanded/kinematic yaw anywhere. It remains a focused surgery on `Sim` plus the body/factory/tick-seam, behind the unchanged `IAvatar` interface, golden-guarded at `maxAvatars=0`.

---

## 0. Why v2 exists (the one rejected term)

v1 proposed three steering options and recommended **A.1: yaw `_fThrust`** — rotate the frozen thrust/heading vector toward the desired heading by a bounded per-tick rate. The adversarial review (progress.md, STEP 2 entry) found A.1 **LOAD-BEARING BROKEN**: the gait is posed in a *fixed* body frame and only `_fThrust` rotates, so (a) the shape and the thrust direction decouple — the body would slide sideways relative to its own undulation plane, and (b) at large heading error the proxy reactive term stalls. More fundamentally, the owner **rejected A.1 on principle**: rotating the heading vector is a **kinematic FIAT**. *"Gait ought to be an emergent property."* A real fish does not rotate a heading register; it **biases its own body curvature**, the asymmetric wake produces a real yaw **torque**, and the body **rotates as a physical consequence**.

v2 builds that. The forward gait stays exactly as it is today — an **evolved traveling wave** (`swimFreq`, `swimWave`, per-joint `jAmp` → `ampDeg`); the owner already rejected an imposed CPG, and we keep it. The *only* new control input is a single signed scalar `turnCmd` that adds a DC curvature bias into the gait. Everything downstream — the lateral wake, the net torque, the rotation — is pure physics computed by the integrator. The **decision** to turn (how much `turnCmd`) is a deliberately-simple deterministic motor policy today, an explicit placeholder for the deferred evolved/learned brain (the PyTorch bridge). The **mechanics** of turning are emergent now.

---

## 1. The core upgrade in one paragraph

`SwimEval.Sim` is *already* a complete, Unity-light, deterministic EBT integrator — but it is a **frozen-frame COM translator**: the root is always at `Vector3.zero`/`Quaternion.identity` in body frame (`Pose()`, `SwimEval.cs:396`), the body never rotates (no orientation state, no angular velocity), `_vCom.y` is zeroed every step (`:486`), and forces are summed to a **net linear force only** (`fStream`, `:483`) — torques and moment arms are never computed. v2 promotes `Sim` to a **rigid body**: it adds a body **orientation** (quaternion) and **angular velocity**, poses the gait in the body's own frame and transforms it to world by the orientation, computes each per-segment EBT force **in world frame** and accumulates a **net force** *and* a **net torque about the COM** (force × moment-arm), builds a **moment-of-inertia** scalar/tensor (structural + added-mass), and integrates linear (F=ma) **and** angular (τ = Iα) dynamics with stable substeps, plus buoyancy and a real vertical DOF for depth. Asymmetric gait → non-zero mean lateral tail offset → non-zero mean `r × F_thrust` → real yaw torque → the body yaws. Emergent. The one-shot `Evaluate`/`RunEpisode` measurement path is **untouched** (all new code is on a parallel live path), so every existing SwimEval test stays bit-identical, and the sim-level golden **D=39** stays byte-identical at `maxAvatars=0`.

---

## 2. The full rigid-body STATE

`Sim` today carries `Vector3 _xCom, _vCom; float _t` plus the body-frame geometry arrays `_pos[]`, `_prevPos[]`, `_rot[]` and a **frozen** `readonly Vector3 _fThrust, _nThrust`. v2 makes the state a true rigid body. New/changed instance fields on `Sim` (all instance, no statics, no allocation in `Step`):

| Field | Type | Meaning |
|---|---|---|
| `_xCom` | `Vector3` | body-origin world position (existing; the COM is `_xCom + _orientation*comBF`) |
| `_vCom` | `Vector3` | linear velocity, world frame (existing; **`.y` no longer zeroed** on the live path) |
| `_orientation` | `Quaternion` | **NEW** — body-in-world rotation; initially `LookRotation(fThrust, up)`. Replaces the frozen `_fThrust`/`_nThrust` as the source of heading. |
| `_omegaY` | `float` | **NEW** — yaw angular velocity (rad/s), world up axis. (Yaw-only baseline; see Open Choice A for yaw+pitch.) |
| `_t` | `float` | gait phase clock (existing; `_t += Dt`, never `Time.*`) |
| `_turnCmd` | `float` | **NEW** — latched motor command (signed gait-bias), set once per FixedTick before the substep loop |
| `_desiredHeading` | `Vector3` | **NEW** — latched XZ unit heading (from `FoodHeading`, drawn on the fixed step) |
| `_waterVel` | `Vector3` | **NEW** — latched world-frame transport (from `CurrentVel`, `y==0`) |
| `_targetY` | `float` | **NEW** — preferred depth band (world Y), threaded live from the host each FixedTick |

`_fThrust`/`_nThrust` stop being stored; they are **derived each step** from the orientation:

```
_fThrust = _orientation * Vector3.forward;   // world heading (XZ-dominant)
_nThrust = _orientation * Vector3.right;      // world lateral
```

The geometry arrays `_pos[]`/`_prevPos[]`/`_rot[]` **keep living in the BODY FRAME** exactly as today — `Pose()` is essentially unchanged (one added term, §4). World-frame quantities are obtained by left-multiplying by `_orientation`. This is the load-bearing convention: *all forces are assembled in/relative to the body frame and rotated to world by `_orientation`, then moment arms are taken about the COM.*

`{_xCom, _vCom, _orientation, _omegaY, _t}` **is** the persistent, serializable body state the headless-substrate / data-server thread wants. No mutable statics, allocation-free after construction.

---

## 3. From body-frame pose to world forces → NET FORCE + NET TORQUE

This is the heart of the rigid-body upgrade. Per substep, after `Pose(_t)`:

### 3.1 The body-frame COM offset (recomputed each step)
`_pos[j]` is segment `j`'s center in the body frame with origin at the body **root**, not the COM. The mass-weighted centroid
```
comBF = Σ_j mass_j * _pos[j] / mBody     // body-frame COM offset from root
```
**must be recomputed each step** because `_pos[]` moves with the gait. It folds into the existing segment loop (one `Vector3` accumulate, O(N_segs), no allocation). The moment arm of segment `j` about the COM, in world frame, is
```
rj = _orientation * (_pos[j] - comBF)
```
Using `_pos[j] - comBF` (arm **from the COM**), not `_pos[j]` (from the root), is required for correct torque.

### 3.2 Segment world velocity (gains the angular term)
Today `uj = _vCom + (_pos[j] - _prevPos[j]) / Dt` — body-origin velocity plus body-frame gait velocity, correct **only** when `_omega = 0`. v2:
```
gaitVel = _orientation * (_pos[j] - _prevPos[j]) / Dt    // gait velocity rotated to world
uj      = _vCom + Cross(_omegaVec, rj) + gaitVel          // _omegaVec = (0,_omegaY,0)
```
where `_omegaVec = new Vector3(0, _omegaY, 0)`. The `Cross(_omegaVec, rj)` term is the rigid-rotation contribution that the frozen-frame model omitted.

### 3.3 Segment world rotation and the drag force (form UNCHANGED)
```
R       = _orientation * _rot[j];          // world segment rotation (was just _rot[j])
vloc    = Inverse(R) * uj;                  // local-frame velocity
floc    = (0, 0, -half * areaZ * |vloc.z| * vloc.z);   // axial-only form drag — UNCHANGED law
fworld_j = R * floc;
```
The drag law (axial-only, the lateral-broadside double-count already removed in commit `7916b74`) is **identical in form**; only `R` acquires the `_orientation` prefix.

### 3.4 The trailing-edge reactive thrust (the emergent-turning lever)
The Lighthill reactive thrust scalar `tReact = ReactiveThrust(_mt, Vt, U, s)` is computed exactly as today, but now sampled in the rotated frame:
```
fwd_world = _orientation * Vector3.forward;     // == _fThrust
lat_world = _orientation * Vector3.right;        // == _nThrust
r_tip     = _orientation * (TailTip() - comBF);  // world tail-tip moment arm from COM
v_tip     = _vCom + Cross(_omegaVec, r_tip) + _orientation * (tipNow - prevTip) / Dt;
U  = Dot(v_tip, fwd_world);
Vt = Dot(v_tip, lat_world);
s  = Dot(_orientation * (_rot[_tail]*Vector3.forward), lat_world);   // tail-backbone slope
F_thrust = tReact * fwd_world;                   // applied at the tail tip
```
`ReactiveThrust` itself is **not modified** — it is the same boundary term; we just sample its inputs at the world-frame tip with the angular-velocity contribution folded in.

### 3.5 NET FORCE and NET TORQUE
```
// linear (existing structure + vertical terms, §5):
fStream = F_thrust + fDrag + (fBuoy + fDepth) * Vector3.up;

// angular (NEW): yaw component of Σ r × F about the COM
tau_yaw  = (r_tip.x * F_thrust.z - r_tip.z * F_thrust.x);          // thrust torque
for each segment j:
    tau_yaw += (rj.x * fworld_j.z - rj.z * fworld_j.x);            // drag torque
```
For a **symmetric** gait the tail tip oscillates symmetrically, `r_tip.x` averages to zero over a cycle, and `tau_yaw` averages to zero (straight swimming). For an **asymmetric** gait (`turnCmd ≠ 0`, §4) the tail tip has a non-zero **mean** lateral offset, `r_tip.x` is non-zero on average, and `tau_yaw` is non-zero on average. **That is the emergent yaw torque — magnitude and sign emerge from the physics; the only input is the gait bias.** The biased drag torques (no longer left/right cancelling) add to it.

The added-mass reaction on the body is already carried implicitly by the linear `M_eff` solve (it distributes the lateral fluid momentum); we do **not** double-count it as a separate added-mass torque on the thrust. We **do** add the added-mass contribution to the angular *inertia* (§3.6), which is the faithful counterpart.

### 3.6 Moment of INERTIA (structural + added-mass)
Computed fresh each step from the current pose. Structural yaw inertia (note `|rj|² = |_pos[j]-comBF|²` since `_orientation` is a pure rotation, so this is computable in body frame — no per-segment quaternion multiply):
```
I_yaw_struct = Σ_j mass_j * (dx_j² + dz_j²),   dx_j = _pos[j].x - comBF.x,  dz_j = _pos[j].z - comBF.z
```
Added-mass contribution to yaw inertia (faithfulness-critical — for a slender tail with `maX ≫ maZ` and large `rj.z` it can **double** the effective yaw inertia). It reuses the **same column vectors** `cx = R*right`, `cy = R*up`, `cz = R*forward` already computed in the existing `M_eff` loop:
```
I_add_yaw_j = ax*(cx.x*rj.z - cx.z*rj.x)² + ay*(cy.x*rj.z - cy.z*rj.x)² + az*(cz.x*rj.z - cz.z*rj.x)²
              // ax=maX, ay=maY, az=maZ (Lamb added masses already in Segment)
I_yaw = max(I_yaw_struct + Σ_j I_add_yaw_j, 1e-4f)    // epsilon guards the zero/degenerate body
```
This is the `(y,y)` entry of `(r̂)ᵀ M_a_world (r̂)` — the rotational reduction of the same world-frame added-mass tensor the linear `M_eff` already assembles (consistent, not a parallel model). Cost: 9 muls + 3 squarings per segment, reusing loop locals, no allocation.

---

## 4. The asymmetric-gait turning mechanism + the motor policy

### 4.1 The ONE gait change (emergent, not fiat)
`Pose()` is unchanged except for a single additive DC bias on each jointed segment's angle (`SwimEval.cs:402-403`):
```
theta_j = ampDeg_j * Sin(w*_t + phase_j)  +  _turnCmd * sg.depth     // degrees
```
`+ _turnCmd * sg.depth` is a **progressive lateral bend, head-to-tail**: the root (depth 0) is unaffected, the tail (max depth) deflects maximally — exactly how a real fish initiates a turn by adding DC body curvature. At a representative `turnCmd ≈ 5 deg/level` and max depth 5 the peak tail deflection is ~25°, **smaller** than the oscillation amplitude (32–58°), so the asymmetry is modest and stays inside the evolved joint range. **At `turnCmd = 0` the `Pose` output is bit-identical to today** (the term is literally `0`) — this is what preserves the golden and the existing SwimEval tests by construction.

The forward traveling wave (`ampDeg`, `phase = -depth*swimWave`, `swimFreq`) is **completely untouched** — it stays evolved/emergent. `turnCmd` only *biases* it; it never replaces or commands it.

> Mirror-side note: for a laterally-mirrored body the bias must break left/right symmetry coherently. `sg.depth` (always ≥0) bends the whole backbone one way; the sign of `turnCmd` chooses the direction. If a genome's mirrored joints need opposite-sign bias to bend as one arc, multiply by `sg.side` as well (`+ _turnCmd * sg.depth * sg.side` is the alternative). This is an **Open Choice** (§8.C) to settle against a real mirrored genome — both are emergent (a body-shape bias), neither is a heading fiat.

### 4.2 The motor policy (deterministic placeholder for the brain)
`turnCmd` is set **once per FixedTick**, before the substep loop, by a simple proportional policy on the **travel-direction** error:
```
Vector3 travel = Horizontal(_vCom);                                             // direction of TRAVEL (COM velocity)
Vector3 head   = travel.sqrMagnitude > MinSpeedSq ? travel.normalized           // ... falls back to the body axis
                                                  : _orientation * forward;     //     below a small speed (at rest)
float errRad   = SignedAngle(head, _desiredHeading, Vector3.up) * Deg2Rad;
_turnCmd       = Clamp(-errRad * _gainK, -_maxTurnCmd, +_maxTurnCmd);           // NOTE the sign (see below)
```
**Heading is the direction of TRAVEL (COM velocity), NOT the nose orientation** (`_orientation*forward`). A symmetric gait swims a *straight COM path* while the **nose recoils ±~17° every stroke** (verified 2026-07-01: the COM path is dead-straight; the "spurious yaw" was the recoiling nose being measured as if it were the heading). Steering on the nose chases that recoil and oscillates; steering on the velocity is smooth. Below `MinSpeedSq` (spawn / at rest) the travel direction is ill-defined, so the body axis is the fallback.

**Sign:** a `+turnCmd` produces a **−yaw of the trajectory** (measured directly via a held-command turn-authority probe), so the corrective command **negates** the error (`-errRad*_gainK`) for negative feedback — the opposite sign from a naïve nose-based reading.

This is the **CONTROL layer** — explicitly a placeholder. The honest layering the owner asked for:
- **MECHANICS** (asymmetric gait → wake → yaw torque → rotation): pure emergent physics, faithful, no fiat. This is permanent.
- **CONTROL** (how much to bias the gait toward the goal): a motor command. Today a deterministic P-controller on heading error. Later: the evolved/learned brain (PyTorch bridge) emits `turnCmd` (and eventually per-joint biases) instead. The seam is `_turnCmd` — swapping the policy never touches the force law.

There is **no fiat in the force law**: `turnCmd` enters *only* as a body-shape bias inside `Pose()`. The torque, and therefore the turn, is computed by the integrator from that shape. The policy could be arbitrarily dumb or smart; the *physics of turning* is unchanged and emergent either way.

`_gainK` and `_maxTurnCmd` are **derived constants**, not free dials: `_maxTurnCmd` is the max DC deflection that keeps `peak_total_angle ≤ AmpMax` (so the biased gait never exceeds the evolved joint range); `_gainK` is bounded below the discrete-stability ceiling (§6.4). Both are computed at construction from the segment data and documented as derived.

---

## 5. Buoyancy (abstract-unit) + the vertical DOF (depth)

Remove `_vCom.y = 0f` on the **live path only** (the `Evaluate`/`Step` measurement path keeps it for the horizontal-plane capability measurement). Add two vertical force terms into `fStream` before the `M_eff` solve, so buoyancy and depth-seeking fold through the **same** added-mass matrix as thrust (consistent, stable). The EBT force law is horizontal by construction (joints flex about body-local Y = up; `Vt`/`s` are lateral, not vertical), so a vertical `fStream` component does not disturb the EBT math.

```
// (a) BUOYANCY — Archimedean, in ABSTRACT SIM UNITS (NOT kg/m³).
//     RhoSim ≈ 4–5, same order as the density gene (neutralDensity ≈ 4), so a body whose
//     density gene ≈ neutralDensity floats neutrally. totalVolume = Σ seg.volume (const).
float fBuoy = (RhoSim - avgDensity) * totalVolume * gSim;

// (b) ACTIVE DEPTH-SEEKING — swim-bladder analog, a critically-damped PD toward the troph band.
float fDepth = Kp * (_targetY - ComNow().y) - Kd * _vCom.y;
```

**Unit status (deliberate self-consistency, the rule: lawful + self-consistent over veridical):** the added-mass tensor `maX/maY/maZ` uses `RhoWater = 1000` (the Lamb quadrature is dimensionally SI). Buoyancy lives in the **abstract** density-gene units (`RhoSim ≈ 4–5`, `gSim` a calibration constant), matching `neutralDensity`/the data tier — **not** the kg/m³ frame. A literal `(1000·V − mBody)·g` would be unit-inconsistent and explode. `RhoSim`, `gSim`, `Kp`, `Kd` need one calibration pass against a few known genomes (recorded in the instrumentation log). `_targetY` reuses the data tier's own depth policy (detritus/photic/vent band, the same branch `Move` uses) and is **threaded live each FixedTick** from the host (must-fix: not frozen at birth).

---

## 6. The substep integrator + determinism

### 6.1 One clock, pinned (must-fix 2)
`SwimEval.Dt = 1/120` verbatim (`:59`), never `Time.*`. The driver runs `N` substeps per `FixedUpdate` with the hard constraint **`N * Dt == Time.fixedDeltaTime`** so near-body, far-body, and eval all share one sim rate. `N` is an integer **fixed at construction** (`N = round(Time.fixedDeltaTime / Dt)`, asserted == exactly), e.g. `fixedDeltaTime = 1/60 → N = 2`; never recomputed per-frame (which could vary and break bit-reproducibility).

### 6.2 The live step `StepLive(targetY, seaY)` (per substep)
```
_t += Dt;
for j: _prevPos[j] = _pos[j];
prevTip = TailTip();               // body-frame tip at previous pose
Pose(_t);                          // body frame, with the +_turnCmd*depth bias (§4.1)
comBF = Σ mass_j*_pos[j] / mBody;  // §3.1
// --- assemble world forces + torque + inertia in ONE segment loop (§3.2–3.6) ---
//     fStream (linear), tau_yaw (angular), I_yaw (angular inertia), M_eff (existing)
// --- LINEAR (semi-implicit, unchanged structure): ---
dv     = SolveSym3(m00..m22, fStream * Dt);
_vCom += dv;                        // NOTE: _vCom.y NOT zeroed (vertical DOF live)
_xCom += _vCom * Dt;
// --- ANGULAR (stable, scalar yaw): ---
alpha  = tau_yaw / I_yaw;
_omegaY += alpha * Dt;                          // semi-implicit Euler (same as linear)
_omegaY *= (1f - angDampK * Dt);                // dissipative form-drag on rotation
_omegaY  = Clamp(_omegaY, -maxOmega, +maxOmega);// numerical backstop only (not a design dial)
_orientation = Quaternion.AngleAxis(_omegaY * Dt * Rad2Deg, Vector3.up) * _orientation;
_orientation = Quaternion.Normalize(_orientation);   // re-normalize each step (drift guard)
// --- finite guard (must-fix 3): ---
if (!IsFinite(_vCom))  _vCom = Vector3.zero;
if (!IsFinite(_omegaY)) _omegaY = 0f;
if (!IsFinite(_xCom))  _xCom = _lastGoodXCom; else _lastGoodXCom = _xCom;
```
The linear path is unchanged in structure (same `M_eff` `SolveSym3`). The angular path is a scalar divide + Euler step + quaternion compose + renormalize — cheap, allocation-free, deterministic (IEEE-754).

### 6.3 The per-Tick wrapper (driver order)
`SteerableEbtBody.Tick(float fixedDt, float seaY)` — called from `ColonyAvatars.FixedTick` from `OceanColony.FixedUpdate`:
```
// 1. LATCH once per FixedTick (NOT per substep):
_sim.SetDesiredHeading(_desiredHeading);   // from FoodHeading drawn on THIS fixed step (§6.5)
_sim.SetWaterVel(_waterVel);
_sim.SetTargetY(DepthTargetFor(e, seaY));  // live seaY threaded in
_sim.LatchTurnCmd();                        // computes _turnCmd from latched heading vs current _fThrust
// 2. SUBSTEPS:
for (k = 0; k < N; k++) {
    _sim.StepLive(_targetY, seaY);
    _sim.AddWorldDrift(_waterVel * SwimEval.Dt);   // passive transport into _xCom, NOT _vCom
}
// 3. CLAMPS once, after the loop (invariant to N):
_sim.ClampColumn(seaY - 320f, seaY - 1f);          // mirrors Move's depth clamp
```
`_turnCmd` is latched **once** and reused across the N substeps — re-deriving it per substep would make the policy input non-constant (the heading changes as the body rotates) and risks instability. The write-back `e.pos = _sim.ComNow()` happens **in FixedTick after the substeps** (must-fix 5), before `FarTick` reads `c.pos`.

### 6.4 Discrete-stability bounds (must-fix 6)
- **Linear:** `M_eff` PSD, drag dissipative, `T_react → 0` as `U → c` — unconditionally stable (unchanged).
- **Vertical PD:** stable for `4·Kp·Dt² < (mBody + addedMass_yy)`; at `Dt=1/120`, `mBody ~1–10`, `Kp_max ~ 10⁴–10⁵`, so `Kp ~ 100` is trivially stable. `Kd < 2√(Kp·(mBody+m_add))` for critical damping.
- **Angular:** explicit/semi-implicit Euler with the `angDampK` dissipation is stable while `|alpha|·Dt ≪ maxOmega`; for plausible genomes `I_yaw ~ 0.1–5`, `tau ~ 0.01–1` → `alpha ~ 0.01–10 rad/s²`, comfortably stable at `Dt=1/120` (bound `|alpha| < 2/Dt²`). The `maxOmega` clamp is a numerical backstop, not a turn-rate design knob.
- **Controller gain:** P-yaw stability requires `_gainK < 2·I_yaw / (dτ/dturnCmd · Dt)`, where `dτ/dturnCmd ≈ (d_tip_lateral/dturnCmd)·tReact_max` and `d_tip_lateral/dturnCmd ≈ max_depth·(ampDeg·Deg2Rad)`. Computed numerically at construction; `_gainK` clamped below the ceiling and documented as derived. The acceptance criterion is **no oscillation in the heading step-response** over ~60 fixed steps (0.5 s).

### 6.5 navRng on the FIXED step (must-fix 4 — the core coupling bug)
Today `ColonyAvatars.Sync` (in `Update`, variable rate) calls `_host.FoodHeading(e)` (`ColonyAvatars.cs:194`), which draws `navRng` (`OceanColony.cs:1401`). For the PhysX Swimmer that is harmless (PhysX owns its physics); for an EBT body it would make the trajectory **frame-rate dependent** and would shift the shared `navRng` sequence for **every far creature**. Fix: **remove the `FoodHeading`/`CurrentVel` draw from `Sync` for EBT bodies** and move it into a new `ColonyAvatars.FixedTick(pop, fixedDt, seaY)`, called from `OceanColony.FixedUpdate` **before** `FarTick`. `FixedTick` iterates `pop[]` in the same PASS-2 order as far creatures and draws `FoodHeading` **once per body per FixedUpdate**. Total `navRng` draws per FixedUpdate = `|EBT bodies|` (FixedTick) + `|far creatures|` (their `Move`), in deterministic `pop[]`-index order. At `maxAvatars=0`: zero EBT bodies → zero new draws → golden D=39 byte-identical.

### 6.6 Determinism summary
| Requirement | How met |
|---|---|
| Fixed timestep | `Dt=1/120` verbatim; `N` integer fixed at construction; `N·Dt==fixedDeltaTime` asserted |
| No RNG in mechanics | `StepLive` force/torque assembly is pure arithmetic; `turnCmd` is a deterministic P-policy; depth/buoyancy deterministic. The **one** `navRng` draw/body/FixedUpdate is in the CONTROL layer (which way to go), never the MECHANICS layer (how turning works) |
| navRng sequence | `FoodHeading` drawn once per body on the FIXED step, in `pop[]` order; never per-substep, never in Update |
| No wall-clock / statics | `_t += Dt`; all new fields instance; no `Time.*`; `LambK` runs once at construct |
| Orientation drift | `Quaternion.Normalize` each substep (IEEE-754 deterministic) |
| Current as transport | `_waterVel` added to `_xCom` (`AddWorldDrift`), not injected as `_vCom` impulse — matches `Move`'s `c.pos += CurrentVel*dt` |
| Clamp determinism | surface/column clamps once after the substep loop, invariant to `N` |
| Finite guard | per-substep `IsFinite` clamp on `_vCom/_omegaY/_xCom` (the persistent path has no `Sanitize`) |
| Write-back order | `e.pos = ComNow()` in FixedTick after substeps, before `FarTick` PASS 1/2 read `c.pos` |

---

## 7. The unchanged IAvatar seam + the maxAvatars=0 golden guard

The `IAvatar` / `IAvatarFactory` / `IAvatarHost` interfaces (`ColonyAvatars.cs:8–29`) are **unchanged in shape** apart from adding `Tick` (see below). The new `SteerableEbtBody : IAvatar` and `EbtAvatarFactory : IAvatarFactory` slot in exactly where `SwimmerAvatar`/`SwimmerAvatarFactory` do.

```
internal sealed class SteerableEbtBody : IAvatar
{
    readonly SwimEval.Sim _sim;     // persistent rigid body (pos/orientation/vel/omega/_t across frames)
    Vector3 _desiredHeading, _waterVel;   // latched from FixedTick (FoodHeading/CurrentVel on the fixed step)
    float _targetY; bool _alive = true;

    public bool IsAlive => _alive;
    public Vector3 Center => _sim.ComNow();             // _xCom + _orientation*comBF
    public void ClampBelowSurface(float seaY);          // clamps COM y, zeros upward _vCom.y
    public Vector3 DesiredHeading { set => _desiredHeading = value; }
    public Vector3 WaterVel       { set => _waterVel = value; }
    public void Tick(float fixedDt, float seaY);        // §6.3 — driven by FixedTick, NOT Sync
}
```

**The one structural seam change** (same as v1): add `Tick` to the `IAvatar` flow via a `ColonyAvatars.FixedTick` loop invoked from `OceanColony.FixedUpdate` (the EBT body has no MonoBehaviour to self-tick). `SwimmerAvatar` ignores it (PhysX self-ticks). New live surface on `SwimEval.Sim` (make it `internal`, keep all fields private): `CreateLive(...)`, `SetDesiredHeading/SetWaterVel/SetTargetY/LatchTurnCmd`, `StepLive`, `AddWorldDrift`, `CapSpeed` (now a soft guard, §7.2), `ClampColumn`, `CapAngularVelocity`, `ComNow` (exists). The one-shot `RunEpisode`/`Evaluate`/`Step` path never calls any live method → bit-identical → all existing SwimEval tests stay green.

### 7.1 The golden guard
The fork gate is `OceanColony.cs:984`: `if (!_avatars.Has(c.id)) Move(c, cDt)`. At **`maxAvatars=0`** `Make` is never called, `Has()` is always false, every creature runs the unchanged gradient `Move`, the EBT code is *present but never executed*, and no new `navRng` draw exists → **D=39 byte-identical**. This is the guard for landing the new types. At small N, only ≤N near entities take EBT physics (intended, bounded divergence); a *separate* small-N determinism test proves same-genome → same-trajectory.

### 7.2 Speed saturation, not a clamp (must-fix 8)
The v1 hard `CapSpeed(MaxSimSpeed)` is replaced by **physical drag saturation**: axial drag `~ Cd·areaZ·v²` grows faster than any bounded thrust, so cruise speed is bounded by the physics. `CapSpeed` survives only as a **very-large numerical backstop** against explosion, never as a design ceiling. Same for `CapAngularVelocity`/`maxOmega` on the angular side.

---

## 8. Trajectory-hash determinism tests (must-fix 9)

The golden only proves the EBT code is **inert** at `maxAvatars=0`; it does not prove the body is **correct**. Add Unity-independent EditMode tests in `Assets/ProceduralWorld/Tests/EbtBodyDeterminismTests.cs`:

- `EbtBody_SameGenome_SameTrajectory_TwoRuns()` — run `RunEbtTrajectory(g, 600)` twice with **pre-canned headings** (a fixed slowly-rotating direction array, **no navRng**), assert bit-identical `Vector3[]`.
- `EbtBody_GoldenHash()` — FNV-1a (via `BitConverter.SingleToInt32Bits` for bit-exact float→int) over the position+orientation sequence, assert `== ` a committed literal. This catches any change to the force law or integration step regardless of whether the sim-level golden moves.

`RunEbtTrajectory` calls `SwimEval.Reconstruct` (pure) → `CenterOfMass` (pure) → `Sim.CreateLive` (instance, no statics), then per step `sim.SetDesiredHeading(precanned[i]); sim.LatchTurnCmd(); sim.StepLive(targetY, seaY=0); positions[i]=sim.ComNow(); rots[i]=sim.OrientationNow()`. Zero Unity APIs beyond `Vector3/Quaternion/Mathf`; no `navRng`, no `Time.*`, no MonoBehaviour, no domain-reload dependence. Both tests stay green throughout development.

---

## 9. Open choices (owner to approve)

### A. Yaw-only vs yaw+pitch rotation
- **Options:** (1) **Yaw-only** (`_omegaY` scalar) — turning in the horizontal plane; vertical handled by buoyancy+depth-PD (no pitch). (2) **Yaw+pitch** — full 3×3 inertia tensor via `SolveSym3` (exists), orientation updated from the angular impulse as axis-angle; a `turnCmd_pitch * depth` bias about body-local X displaces the tail vertically → emergent pitch torque (the same mechanism, second axis).
- **Recommendation:** **(1) yaw-only for STEP 2.** It is the faithful minimum for emergent turning, keeps the angular path a scalar divide, and the decoupled vertical DOF already gives depth control. Defer (2) — it needs a second joint axis in `Pose` (today joints only flex about `Vector3.up`) and a true tensor; fold it in once yaw-turning is proven in the fitness loop.

### B. Added-mass yaw inertia — include now or defer
- **Options:** (1) **Include** `I_add_yaw_j` (§3.6) — faithful; reuses the `M_eff` columns; can double the effective yaw inertia for slender tails. (2) **Structural only** — simpler, but under-damps the turn and over-rotates slender bodies (unfaithful).
- **Recommendation:** **(1).** It is cheap (reuses loop locals) and faithfulness-critical; leaving it out makes turning rate a lie for exactly the slender/fast bodies the frontier sweep flagged as the speed niche.

### C. Mirror-side sign of the gait bias
- **Options:** (1) `+ turnCmd * sg.depth` (pure depth bias — one coherent arc for a non-mirrored chain). (2) `+ turnCmd * sg.depth * sg.side` (sign-flips on mirrored joints — needed if a genome's left/right joints must bend oppositely to form one arc).
- **Recommendation:** settle empirically against a real **mirrored** genome (a left/right-finned body): pick whichever produces a single coherent backbone arc (non-zero mean tail offset). Both are emergent body-shape biases, neither a heading fiat. Default to (1); switch to (2) if a mirrored body fails to develop a net mean lateral offset.

### D. Substeps per FixedUpdate (N)
- **Recommendation:** a **fixed compile-time `N`** = `round(fixedDeltaTime/Dt)` computed once at startup and asserted exact (e.g. `fixedDeltaTime=1/60 → N=2`). Never per-frame. Pick the smallest `N` that keeps both the linear `M_eff` solve and the angular step stable for the stiffest genomes.

### E. Calibration constants
- `RhoSim, gSim, Kp, Kd, angDampK, _gainK, _maxTurnCmd, maxOmega, N` need **one calibration pass** against a handful of known genomes (record in the instrumentation log). `_gainK`/`_maxTurnCmd`/`maxOmega` are **derived** (stability/joint-range bounds), not free dials; `RhoSim/gSim/Kp/Kd` are abstract-unit calibration constants.

### F. Motor policy richness (the deferred brain seam)
- **Options:** (1) **P-controller on heading error** (this design) — deterministic placeholder. (2) PD or rate-limited policy. (3) the evolved/learned brain (PyTorch bridge) emitting `turnCmd` (and later per-joint biases) directly.
- **Recommendation:** **(1) for STEP 2.** The seam is `_turnCmd`; the force law never changes when the policy is swapped. Keep the brain deferred but protected by this seam.

---

## 10. Scope note — what grew vs v1, is it still a focused surgery?

**Still a focused surgery, but the `Sim` core grew from "un-freeze two things" to "make it a rigid body."** v1's plan was: keep `Sim`'s integrator as-is, un-freeze `_fThrust` (kinematic yaw) and un-zero `_vCom.y`. The owner's rejection of the kinematic yaw turns the central change into a genuine **rigid-body upgrade** of the integrator: orientation + angular velocity state, body→world force transform, net torque from moment arms, an inertia tensor (with added-mass), and an angular integration step. That is real new physics inside `Sim.StepLive`.

**What did NOT grow (the surgery stays bounded):**
- The **forward gait is untouched** — same evolved traveling wave; the only `Pose` change is one additive DC bias term that is `0` in the measurement path.
- The **`Evaluate`/`RunEpisode` path is untouched** — all new code is on a parallel `StepLive` live path; existing SwimEval tests stay bit-identical.
- The **`IAvatar` seam is unchanged** apart from the one `Tick` addition (already v1's single structural seam change).
- The **drag law, the EBT reactive law, the `M_eff` assembly, `LambK`, `ReactiveThrust`** are all reused verbatim; the angular path **reuses** the `M_eff` column vectors for the added-inertia.
- The **golden guard is unchanged** — `maxAvatars=0` keeps the EBT body uninstantiated and D=39 byte-identical.
- **No allocation, no RNG, no statics, no wall-clock** added to the hot path.

**Net:** the blast radius is `SwimEval.Sim` (live methods + the rigid-body fields), one `Pose` term, the two new body/factory types, `ColonyAvatars.FixedTick` + the `OceanColony.FixedUpdate` call, and the new determinism test file. The same 5-step gated migration as v1 applies (tick seam inert → `Sim` live surface → new types unwired → the gated one-line swap → calibration), each independently verifiable against the golden. The growth is **depth, not breadth**: more physics inside one well-contained integrator, not more reach across the codebase. It buys the thing the owner required — **turning that is a real emergent property of the body's shape run through physics, with no kinematic fiat anywhere in the force law.**

---

## 11. Review fixes — FOLDED (supersede §§ above where they conflict)

Adversarial physics review = **sound-with-fixes**. The emergent-yaw torque was proven real by hand: `⟨τ_yaw⟩ = X0·⟨tReact⟩` (mean lateral tail-offset × mean thrust) ≠ 0 exactly when `turnCmd ≠ 0`, sign coherent (the body turns toward the concave side of its own C-bend). The added-mass yaw inertia (§3.6) was independently verified correct. Apply these before/during implementation:

1. **Turn RATE must be drag-set, not clamp-set (faithfulness-critical).** `tReact` carries an `ω`-dependence via `Cross(ω, r_tip)` in `Vt`, with a positive-feedback `+Vt²` component. The angular step-response / trajectory-hash test (§8) MUST assert `maxOmega` is **never active during a normal turn** — the steady turn rate must be set by `angDampK` (yaw form-drag), not the numerical clamp. If a body saturates `maxOmega` in a normal turn, that is a covert kinematic fiat → add real yaw form-drag; do NOT lean on the clamp.

2. **Integrate angular MOMENTUM, not `ω` with a varying `I`.** Replace §6.2's `alpha=tau/I; _omegaY+=alpha*Dt` with `_Lyaw += tau*Dt; _omegaY = _Lyaw / I_yaw` (`I_yaw` recomputed each step). Conserves angular momentum across the flexing body (figure-skater effect — a body can exploit its own `I`-change to turn, as real fish do). Same cost, strictly more faithful.

3. **Integrate the COM directly, not the origin-by-COM-velocity.** Track the COM as the integrated variable: `_xCom_COM += _vCom*Dt`; derive the body origin / segment world positions as `_xCom_COM − _orientation*comBF`. (§6.2 advancing the *origin* by the *COM* velocity drops the `ω×(origin−COM)` + `d(comBF)/dt` terms — bounded, non-accumulating, but makes "ComNow IS the COM" not literally true.) Yields a clean true-COM persistent state for the headless/data-server thread.

4. **SPLIT the vertical DOF + buoyancy into STEP 2b.** STEP 2a = rigid-body **emergent yaw only** — keep `_vCom.y = 0` (body stays in the validated horizontal plane). DROP from 2a: the buoyancy term, the depth-PD, `RhoSim/gSim/Kp/Kd/_targetY`, the live-`seaY` threading, the vertical role of the column clamp (§5). Rationale: §5's buoyancy mixes SI `RhoWater=1000` with abstract `RhoSim≈4-5` glued by free dials — the "arbitrary term + two free dials" pattern realism-is-the-rule rejects — and it is orthogonal to the emergent-yaw headline. STEP 2b adds the vertical DOF once its unit frame is self-consistent (one `ρ`, `g` derived from the density-gene mapping). This makes 2a pure lawful emergent-yaw with NO un-lawful term and shrinks calibration to `angDampK/_gainK/_maxTurnCmd/N` (all derived/bounded).

**Minor (acknowledge in code comments):** thrust is applied along nominal heading, not the bent-tail axis (chosen approximation; understates turning torque for strongly bent bodies; sign unaffected); list `LookRotation/Normalize/AngleAxis` as new bit-exact deps; pin `_gainK`'s finite-difference operating point.
