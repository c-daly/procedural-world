# SteerableEbtBody — STEP 2a Implementation Plan (rigid-body emergent yaw)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax. **The authoritative detailed design (force/torque/inertia math, exact formulas) is `docs/superpowers/specs/2026-06-30-steerable-ebt-body-design-v2-dynamic-gait.md` (READ IT, including §11 folded fixes). This plan is the execution structure + tests + integration points; the spec is the math.**

**Goal:** Swap a deterministic, persistent, self-steering **rigid-body** EBT swimmer in behind the existing `IAvatar` seam in place of the PhysX `Swimmer`, so that **turning emerges from the physics of an asymmetric gait** (no kinematic fiat) — yaw-only, horizontal plane (vertical DOF/buoyancy is the separate STEP 2b).

**Architecture:** Promote `SwimEval.Sim` from a frozen-frame COM-translator to a rigid body (orientation quaternion + yaw angular momentum). The evolved forward gait is untouched; one new `Pose` term (`+ turnCmd·depth`, `0` by default) biases body curvature; the EBT force law then produces a net force **and** a net yaw torque (Σ r×F about the moving COM) with a moment-of-inertia (structural + added-mass). A deterministic P-controller sets `turnCmd` from heading error (the brain-slot placeholder). All new code is on a parallel `StepLive` path; the one-shot `Evaluate`/`RunEpisode` measurement path is untouched.

**Tech Stack:** Unity C# (`ProceduralWorld.Life`). EditMode tests (Unity-independent trajectory-hash). Verification: Coplay `check_compile_errors` (per task) + **USER-RUN** golden master (D=39 @ seed 20260621, maxAvatars=0) + **USER-RUN** EditMode test runner.

## Global Constraints (verbatim — every task)

- **DETERMINISTIC, bit-reproducible.** Fixed `SwimEval.Dt = 1/120` verbatim, never `Time.*`. Integer substep count `N` fixed at construction with `N·Dt == Time.fixedDeltaTime` asserted exact. No RNG in the mechanics; no wall-clock; no mutable statics; allocation-free in `StepLive`.
- **GOLDEN BYTE-IDENTICAL at `maxAvatars=0`.** The fork gate is `OceanColony.cs:984` `if (!_avatars.Has(c.id)) Move(c, cDt)`. At `maxAvatars=0` no EBT body is instantiated and **no new `navRng` draw exists** → D=39 unchanged. Every task preserves this.
- **`Evaluate`/`RunEpisode` UNTOUCHED.** All new code is on the `StepLive` live path; `RunEpisode` never calls a live method → all existing `SwimEvalTests` stay bit-identical. The new `Pose` term is `0` on the measurement path.
- **EMERGENT, NO FIAT.** `turnCmd` enters ONLY as a `Pose()` body-shape bias; the torque (and thus the turn) is computed by the integrator. The motor policy lives in the CONTROL layer (`LatchTurnCmd`), never in the force law.
- **§11 FIXES MANDATORY:** (1) turn rate must be drag-set not clamp-set — the angular test asserts `maxOmega` never active in a normal turn; (2) integrate angular **momentum** (`_Lyaw += tau·Dt; _omegaY = _Lyaw/I_yaw`), not ω with a varying I; (3) integrate the **COM** directly (`_xCom_COM += _vCom·Dt`; derive origin = `_xCom_COM − _orientation·comBF`); (4) **NO vertical DOF in 2a** — keep `_vCom.y = 0` on the live path; no buoyancy/depth/`RhoSim/gSim/Kp/Kd/_targetY` (that is 2b).
- **`navRng` on the FIXED step.** `FoodHeading` drawn once per EBT body per `FixedUpdate` inside `ColonyAvatars.FixedTick`, in `pop[]` order, BEFORE `FarTick`. Never in `Sync`/`Update`, never per-substep.
- Targeted `git add` (never `-A`, never `Sky.mat`); no attribution trailers; Unity-light `SwimEval` (Vector3/Quaternion/Mathf only). Branch `embodied-substrate`.

---

## File Structure

- **Modify `Assets/ProceduralWorld/Scripts/Life/SwimEval.cs`** — make `Sim` `internal`; add the rigid-body live state + the live surface (`CreateLive`, `StepLive`, motor + accessor methods, the `+turnCmd·depth` `Pose` term). `RunEpisode`/`Evaluate` untouched.
- **Modify `Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs`** — add `void Tick(float fixedDt)` to `IAvatar`; no-op on `SwimmerAvatar`; add `FixedTick(pop, fixedDt)` (draws `FoodHeading`/`CurrentVel` per EBT body + ticks it); leave `Sync` read-only of position for EBT bodies.
- **Modify `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs`** — call `_avatars.FixedTick(...)` from `FixedUpdate` BEFORE `FarTick`; (final task) the one-line factory swap.
- **Create `Assets/ProceduralWorld/Scripts/Life/SteerableEbtBody.cs`** — `SteerableEbtBody : IAvatar` + `EbtAvatarFactory : IAvatarFactory` (both types; no GameObjects/PhysX).
- **Create `Assets/ProceduralWorld/Tests/EbtBodyDeterminismTests.cs`** — Unity-independent trajectory-hash + turn-behavior tests.

---

## Task 1: Tick seam (inert)

**Files:** Modify `ColonyAvatars.cs` (`IAvatar`, `SwimmerAvatar`, `ColonyAvatars`), `OceanColony.cs` (`FixedUpdate`).
**Interfaces — Produces:** `IAvatar.Tick(float fixedDt)`; `ColonyAvatars.FixedTick(List<Ent> pop, float fixedDt)`.

- [ ] **Step 1 — failing test:** add EditMode `ColonyAvatarsFixedTickTests.SwimmerAvatar_Tick_IsNoOp_AndFixedTickRunsWithNoAvatars()` — with zero avatars, `FixedTick` over a fake pop must not throw and must draw nothing observable (assert it returns/does nothing; use the existing avatar-fakes test pattern in `Tests/`).
- [ ] **Step 2 — run, verify fail** (method missing). *(USER-RUN test runner; reason it fails — `FixedTick`/`Tick` undefined.)*
- [ ] **Step 3 — implement:** add `void Tick(float fixedDt);` to `IAvatar`; implement as `{}` no-op on `SwimmerAvatar` (it self-ticks in PhysX `FixedUpdate`); add `ColonyAvatars.FixedTick(List<Ent> pop, float fixedDt)` that iterates live avatars and, **only for non-Swimmer (EBT) avatars**, will later latch heading+water and call `Tick` — for now the loop body is empty for `SwimmerAvatar` (type check) so it is a true no-op. Call `_avatars.FixedTick(pop, Time.fixedDeltaTime)` from `OceanColony.FixedUpdate` **before** `FarTick` (find the `FarTick` call site).
- [ ] **Step 4 — compile:** Coplay `check_compile_errors` clean.
- [ ] **Step 5 — GOLDEN (USER-RUN):** D=39 byte-identical at `maxAvatars=0` (only `SwimmerAvatar`s exist; `Tick` no-ops; `FixedTick` draws nothing). *(Batched for owner.)*
- [ ] **Step 6 — commit:** `feat(seam): IAvatar.Tick + ColonyAvatars.FixedTick (inert; no-op on Swimmer)`.

---

## Task 2: `Sim` live state + construction + the `Pose` bias term (no `StepLive` yet)

**Files:** Modify `SwimEval.cs`. Test `EbtBodyDeterminismTests.cs` (new).
**Interfaces — Produces:** `internal sealed class Sim`; `static Sim Sim.CreateLive(List<Segment> segs, int tail, float mBody, float swimFreq, Vector3 fThrust, Vector3 spawnPos)`; `Vector3 Sim.ComNow()`; `Quaternion Sim.OrientationNow()`; new instance fields `_orientation`, `_omegaY`, `_Lyaw`, `_turnCmd`, `_desiredHeading`, `_waterVel`, COM-direct `_xCom` (now the COM), `_lastGoodXCom`. The `Pose` gains `+ _turnCmd * sg.depth` (degrees).

- [ ] **Step 1 — failing test:** `EbtBody_CreateLive_SeedsComAtSpawn_AndPoseBiasZeroIsIdentity()` — `Reconstruct` a fixed 3-segment genome, `CreateLive(...)` at `spawnPos=(5,0,7)`; assert `ComNow() == (5,0,7)` (within float tol) and `OrientationNow()` faces `fThrust`. Then assert that with `_turnCmd=0` the segment poses are **bit-identical** to the existing `RunEpisode`/`Reconstruct` pose at `t=0` (the new `Pose` term is literally `0`).
- [ ] **Step 2 — run, verify fail** (CreateLive/ComNow missing). *(USER-RUN.)*
- [ ] **Step 3 — implement (per spec §2 + §11.3):** make `Sim` `internal`; add the live fields. `CreateLive` seeds `_xCom` so the COM equals `spawnPos` (track COM directly), `_vCom=Vector3.zero`, `_omegaY=0`, `_Lyaw=0`, `_orientation = Quaternion.LookRotation(Horizontal(fThrust), up)`, `_t=0`, `_turnCmd=0`. Add `ComNow()` (= `_xCom`, the COM) and `OrientationNow()`. Add `_turnCmd * sg.depth` to the per-jointed-segment angle in `Pose()` (spec §4.1) — **gated so the measurement path is bit-identical** (`_turnCmd` defaults `0`; the one-shot path never sets it). Do NOT add `StepLive` yet.
- [ ] **Step 4 — run, verify pass** + **all existing `SwimEvalTests` still pass** (the `Pose` `+0` term changes nothing on the measurement path). *(USER-RUN.)*
- [ ] **Step 5 — compile:** Coplay clean.
- [ ] **Step 6 — commit:** `feat(SwimEval): internal Sim + live rigid-body state, CreateLive, Pose turnCmd bias (0=identity)`.

---

## Task 3: `StepLive` — the rigid-body emergent-yaw integrator (the core physics)

**Files:** Modify `SwimEval.cs`. Test `EbtBodyDeterminismTests.cs`.
**Interfaces — Consumes:** Task 2 state. **Produces:** `void Sim.StepLive()` (one substep: pose → comBF → world force + net yaw torque + I_yaw → linear semi-implicit + angular-momentum integration → orientation update + renormalize → finite guard). `void Sim.SetTurnCmd(float c)` (test hook).

- [ ] **Step 1 — failing test (the determinism + emergence litmus):**
  - `EbtBody_SameGenome_SameTrajectory_TwoRuns()` — `RunEbtTrajectory(g, 600 steps)` twice with a **pre-canned `_turnCmd` schedule** (NO navRng), assert bit-identical `Vector3[]` positions + `Quaternion[]` orientations (compare via `BitConverter.SingleToInt32Bits`).
  - `EbtBody_StraightWhenTurnCmdZero()` — with `_turnCmd=0` for 600 steps, assert net `|Δyaw|` ≈ 0 (symmetric gait → zero mean torque) and COM advances forward.
  - `EbtBody_AsymmetricGait_NetTurns_SignCoherent()` — with `_turnCmd=+k` held, assert the heading yaws monotonically toward the concave side and `|Δyaw|` grows well beyond float noise (the **emergent turn**, spec §3.5 proof); with `_turnCmd=−k`, the opposite sign.
  - `EbtBody_GoldenHash()` — FNV-1a over the position+orientation sequence == a committed literal (fill the literal after first green run).
- [ ] **Step 2 — run, verify fail** (`StepLive` missing). *(USER-RUN.)*
- [ ] **Step 3 — implement `StepLive` (per spec §3 + §6.2 + §11.2/§11.3):** in ONE segment loop after `Pose(_t)`: recompute `comBF` (mass-weighted, §3.1); per segment compute world velocity with the `Cross(_omegaVec, rj)` rigid term (§3.2), world drag (form unchanged, §3.3), accumulate `M_eff` (existing), the reactive tail thrust sampled in the rotated frame (§3.4), the net `fStream` (linear, **`_vCom.y` left 0 in 2a** — no vertical terms), the net `tau_yaw = Σ (rj.x·F.z − rj.z·F.x)` (§3.5), and `I_yaw = I_yaw_struct + Σ I_add_yaw_j` (§3.6, reusing the `M_eff` columns). Then: linear `dv = SolveSym3(M_eff, fStream·Dt); _vCom += dv; _vCom.y = 0; _xCom += _vCom·Dt` (COM-direct). Angular **momentum** (§11.2): `_Lyaw += tau_yaw·Dt; _omegaY = _Lyaw / I_yaw; _omegaY *= (1 − angDampK·Dt); _omegaY = Clamp(_omegaY, −maxOmega, maxOmega); _orientation = Normalize(AngleAxis(_omegaY·Dt·Rad2Deg, up) · _orientation)`. Finite-guard `_vCom/_omegaY/_Lyaw/_xCom` (§6.2). `angDampK`/`maxOmega` provisional constants (calibrated in Task 7).
- [ ] **Step 4 — run, verify pass**; fill the `EbtBody_GoldenHash` literal; re-run green. *(USER-RUN.)*
- [ ] **Step 5 — compile:** Coplay clean.
- [ ] **Step 6 — commit:** `feat(SwimEval): StepLive rigid-body emergent-yaw integrator (force+torque+I_yaw, angular-momentum integration)`.

---

## Task 4: motor policy + drift + saturation (control layer)

**Files:** Modify `SwimEval.cs`. Test `EbtBodyDeterminismTests.cs`.
**Interfaces — Produces:** `void Sim.SetDesiredHeading(Vector3 xz)`, `void Sim.SetWaterVel(Vector3 v)`, `void Sim.LatchTurnCmd()` (P-controller, spec §4.2), `void Sim.AddWorldDrift(Vector3 d)`, `void Sim.CapSpeed(float)`, `void Sim.CapAngularVelocity(float)`.

- [ ] **Step 1 — failing test (the §11.1 faithfulness guard):**
  - `EbtBody_HomesToHeading_NoOvershoot()` — set a desired heading 90° off; `LatchTurnCmd` once then `StepLive×N` per tick for ~1 s; assert the heading converges monotonically without oscillation.
  - `EbtBody_TurnRate_NotClampLimited()` — during that normal turn, assert `_omegaY` **never reaches `maxOmega`** (the rate is drag-set, not clamp-set — §11.1). If it does, the test FAILS by design (signals real yaw form-drag is needed, not a clamp).
  - `EbtBody_Drift_IsTransportNotImpulse()` — with `_waterVel=(1,0,0)` and `_turnCmd=0`, COM advances by `waterVel·dt` extra per tick while `_vCom` is unchanged by the drift.
- [ ] **Step 2 — run, verify fail.** *(USER-RUN.)*
- [ ] **Step 3 — implement (per spec §4.2 + §6.3 + §7.2 + §11.1):** `LatchTurnCmd` = `errRad = SignedAngle(fThrust, _desiredHeading, up)·Deg2Rad; _turnCmd = Clamp(errRad·_gainK, −_maxTurnCmd, +_maxTurnCmd)`. `AddWorldDrift(d)` adds `d` to `_xCom` (COM), not `_vCom`. `CapSpeed`/`CapAngularVelocity` = very-large numerical backstops only (drag saturation is the real bound, §7.2). `_gainK`/`_maxTurnCmd` provisional (calibrated Task 7).
- [ ] **Step 4 — run, verify pass.** *(USER-RUN.)*
- [ ] **Step 5 — compile:** Coplay clean.
- [ ] **Step 6 — commit:** `feat(SwimEval): deterministic turn motor-policy + world-drift + saturation backstops`.

---

## Task 5: `SteerableEbtBody` + `EbtAvatarFactory` (IAvatar wrappers, unwired)

**Files:** Create `SteerableEbtBody.cs`. Test `Tests/SteerableEbtBodyTests.cs` (fakes, no GameObjects).
**Interfaces — Consumes:** the `Sim` live surface (Tasks 2–4), `IAvatar`/`IAvatarFactory`/`IAvatarHost` (`ColonyAvatars.cs:8–29`). **Produces:** `SteerableEbtBody : IAvatar`, `EbtAvatarFactory : IAvatarFactory` (spec §7).

- [ ] **Step 1 — failing test:** `SteerableEbtBody_Make_SeedsAtEntPos_AndTickAdvances()` — a fake `IAvatarHost` + a fixed `Ent`; `EbtAvatarFactory.Make(e)` returns a body whose `Center == e.pos`; after `DesiredHeading`/`WaterVel` set + `Tick(1/60f)`, `Center` has advanced; `Destroy` flips `IsAlive`. `ApplyHighlight`-style downcast on a `SteerableEbtBody` is a safe no-op.
- [ ] **Step 2 — run, verify fail.** *(USER-RUN.)*
- [ ] **Step 3 — implement (spec §7):** `EbtAvatarFactory.Make` = `Reconstruct(e.genome)` → `CenterOfMass` → `Sim.CreateLive(..., spawnPos: e.pos)`; `Destroy` flips `_alive`. `SteerableEbtBody`: `IsAlive`, `Center => _sim.ComNow()`, `ClampBelowSurface`, `DesiredHeading`/`WaterVel` setters, and `Tick(float fixedDt)` = latch heading/water + `SetDesiredHeading`/`SetWaterVel`/`LatchTurnCmd` then `for k<N: StepLive(); AddWorldDrift(waterVel·Dt)` then `ClampColumn(seaY−320, seaY−1)` (horizontal-clamp only in 2a; `seaY` passed in, NOT frozen — spec §11). `N` from `round(Time.fixedDeltaTime/Dt)` asserted exact.
- [ ] **Step 4 — run, verify pass.** *(USER-RUN.)*
- [ ] **Step 5 — compile:** Coplay clean. **Golden still byte-identical** (type exists but unwired). *(USER-RUN, batched.)*
- [ ] **Step 6 — commit:** `feat: SteerableEbtBody + EbtAvatarFactory (IAvatar, unit-tested, unwired)`.

---

## Task 6: the navRng-on-fixed-step wiring + the gated swap

**Files:** Modify `ColonyAvatars.cs` (`FixedTick` now drives EBT bodies), `OceanColony.cs:385-386` (factory swap).
**Interfaces — Consumes:** Task 1 `FixedTick`, Task 5 types, `IAvatarHost.FoodHeading`/`CurrentVel`.

- [ ] **Step 1 — failing test:** `FixedTick_DrawsFoodHeadingOncePerEbtBody_InPopOrder()` — with a fake host counting `FoodHeading` calls, a fake pop with K EBT bodies + M far entities, assert `FixedTick` calls `FoodHeading` exactly once per EBT body, in `pop[]` order, and pushes the result into each body before `Tick`.
- [ ] **Step 2 — run, verify fail.** *(USER-RUN.)*
- [ ] **Step 3 — implement (spec §6.5 + §4.1 swap):** in `ColonyAvatars.FixedTick`, for each EBT (`SteerableEbtBody`) avatar in `pop[]` order: `body.DesiredHeading = host.FoodHeading(e); body.WaterVel = host.CurrentVel(e.pos); body.Tick(fixedDt, host.SeaY)`. Ensure `Sync` no longer draws `FoodHeading`/`CurrentVel` for EBT bodies (read-back only: `e.pos = a.Center`, in `FixedTick` after the substeps per §11; keep `Sync` read-only of position). Then the swap: `OceanColony.cs:385` → `new EbtAvatarFactory(this)`.
- [ ] **Step 4 — run, verify pass.** *(USER-RUN.)*
- [ ] **Step 5 — GOLDEN (USER-RUN):** **byte-identical at `maxAvatars=0`** (no EBT bodies → no `FixedTick` draws → D=39). Then a small-N (`maxAvatars=4`) **cross-session determinism** check: two runs → identical `[LIFE]` census (the avatared entities now move by EBT but reproducibly). *(Batched for owner.)*
- [ ] **Step 6 — commit:** `feat: drive EBT bodies from FixedTick (navRng on the fixed step) + gated factory swap`.

---

## Task 7: calibration pass (the derived constants)

**Files:** Modify `SwimEval.cs` (derive `angDampK`, `_gainK`, `_maxTurnCmd`, `maxOmega`, `N` at construction per spec §6.4/§4.2; document each as derived/bounded). Add a one-off `[LOCO]`-style `[EBT]` instrumentation line (population mean turn-rate, |ω|/maxOmega ratio, cruise speed) gated like `logLoco`.

- [ ] **Step 1 — failing test:** `EbtBody_DerivedConstants_WithinStabilityBounds()` — assert `_gainK` < the §6.4 P-yaw ceiling and `_maxTurnCmd` keeps `peak_total_angle ≤ AmpMax` for a stiff test genome (so the biased gait never exceeds the evolved joint range).
- [ ] **Step 2 — run, verify fail.** *(USER-RUN.)*
- [ ] **Step 3 — implement:** compute the constants from segment data at construction (spec §4.2, §6.4); add the `[EBT]` instrumentation (asserts/logs that `|ω|/maxOmega < 1` for the population — the §11.1 guard, observed live).
- [ ] **Step 4 — run, verify pass** + (USER-RUN) a short `maxAvatars=N` play session: read `[EBT]` to confirm turns are drag-set (|ω|/maxOmega < 1), no NaN, creatures steer toward food.
- [ ] **Step 5 — commit:** `feat(EBT): derived/bounded constants + [EBT] turn-rate instrumentation (drag-set guard)`.

---

## Self-Review

- **Spec coverage:** §1–§7 + §11 all mapped — rigid-body state/construction (T2), force+torque+inertia+integration (T3), motor policy+drift+saturation (T4), the IAvatar wrappers (T5), the tick-seam + navRng fix + swap (T1,T6), calibration (T7), the determinism tests (T3 hash + T4 turn-rate guard). §11.1 turn-rate-not-clamped → T4 `EbtBody_TurnRate_NotClampLimited` + T7 `[EBT]` guard. §11.2 angular momentum → T3. §11.3 COM-direct → T2/T3. §11.4 no vertical DOF in 2a → enforced in T3 (`_vCom.y=0`, no buoyancy). ✓ (Buoyancy/depth = separate STEP 2b plan.)
- **Placeholder scan:** the heavy force/torque math is delegated to the committed spec by section (not "TBD") — the implementer reads the spec; tests + signatures + integration points are complete here. Provisional constants (`angDampK` etc.) are explicitly derived in T7. ✓
- **Type consistency:** `Sim.CreateLive`, `StepLive`, `LatchTurnCmd`, `SetDesiredHeading/SetWaterVel`, `AddWorldDrift`, `ComNow`/`OrientationNow`, `IAvatar.Tick`, `ColonyAvatars.FixedTick`, `SteerableEbtBody`, `EbtAvatarFactory` consistent across tasks. ✓
- **Order/gating:** every task compiles + (USER) golden stays byte-identical at `maxAvatars=0` until T6's deliberate swap; the swap's divergence is bounded to ≤N avatared entities and reproducibility is proven by the small-N test. ✓
