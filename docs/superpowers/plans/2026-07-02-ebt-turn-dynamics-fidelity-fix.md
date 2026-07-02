# EBT Turn-Dynamics Fidelity Fix Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the embodied EBT bodies pinning yaw at the `MaxOmega` clamp (pinwheeling instead of swimming) by restoring FIDELITY, not by retuning knobs — the diagnosis (2026-07-02) proved this is a structural instability from three infidelities, none of which is the Lighthill reactive-thrust law itself.

**Root cause (from the diagnosis workflow, H1 confirmed by exact algebra):** the live yaw torque has a net **positive `ω²` coefficient**, so no stable interior steady-`ω` exists and `_Lyaw` integrates until `ω` pegs `MaxOmega=8` on every body. The `+ω²` enters because `StepLive` feeds the **rigid whole-body rotation** `Cross(omegaVec, rTip)` into the tail sampling velocity, making the reactive thrust `tReact = ½·mt·(Vt²−U²s²)` quadratic in `ω`; the yaw torque `= tReact·px` then carries a self-reinforcing `+ω²`. The only restoring term `−_Cyaw·ω|ω|` loses the race because `_Cyaw` is (a) dimensionally under-built (`Σ areaX·r²` — a force coefficient, not the `Σ areaX·r³` a torque coefficient needs), (b) throttled by the streamlined axial `Cd=0.1` where a broadside sweep warrants `~1`, and (c) missing the dissipative lateral drag the code deliberately dropped. The undamped/dead-band-less P-controller (re-latched each tick toward a jittering `FoodHeadingFixed`, with a rad-vs-deg unit mismatch) holds the turn-bias saturated, keeping every body in the runaway regime. The live `cruise≈12 m/s` vs eval `≈0.7 m/s` is an **artifact** of the ω-pin (no separate over-thrust bug — H4b refuted).

**Fidelity principle (governing — owner, 2026-07-02):** *"Why would the torque law need changing? Isn't that a law?"* Correct. The Lighthill reactive-thrust law is NOT changed by any task here. Every fix makes the model MORE faithful: (1) feed the law the physically-correct velocity (undulatory crossflow, not rigid spin), (2) fix a dimensional bug + wrong `Cd` in the drag *approximation* and restore the dropped dissipative drag, (3) give the steering a physical control policy. If any proposed change reads as "soften the physics so it behaves," it is the wrong change.

**Tech Stack:** Unity C# (`ProceduralWorld.Life`, `SwimEval.cs`). EditMode tests (pure, deterministic) are the spec for the physics invariants; live `[EBT]` telemetry is the USER-RUN acceptance gate.

## Global Constraints

- **GOLDEN untouched.** `StepLive` (the live path) is never run at `maxAvatars=0`, so the `[LIFE]` D=39 golden is unaffected. The one-shot MEASUREMENT path (`Step`/`Evaluate`/`RunEpisode`) MUST stay bit-identical — at `ω=0, turnCmd=0` the live step already reduces exactly onto it, and no task may touch `Step`. `SwimEvalTests` stay bit-identical.
- **This re-baselines the EBT trajectory hash.** These fixes change the `StepLive` dynamics by design, so `EbtBodyDeterminismTests.EbtBody_GoldenHash` (currently `EXPECTED=0x5603AA8Eu`) WILL change — re-seed it from a green USER-RUN in the final task. `EbtBody_SameGenome_SameTrajectory_TwoRuns` (determinism) must still pass (still deterministic, just different values).
- **`SwimEval` stays Unity-LIGHT + pure** (`Vector3`/`Quaternion`/`Mathf` only; no RNG in mechanics; fixed `Dt`).
- **The acceptance gate is faithful, not cosmetic:** after the fix, the live `[EBT]` readout must show `max|ω|/MaxOmega < 1` (turns DRAG-set, `MaxOmega` never binding) AND `cruise` collapsing toward the eval's `~0.7 m/s` — the clamp must become a dead backstop, not the operating point.
- Targeted `git add`; no attribution trailers. Branch `embodied-substrate`.

---

## Task 1: Reproduce — a failing test that pins the runaway (systematic-debugging Phase 4)

**Files:** Test `Assets/ProceduralWorld/Tests/EbtBodyDeterminismTests.cs`. **No source change.**

The unit test passes today only because it homes to a FIXED heading (`turnCmd→0`). Add a test that reproduces the LIVE condition — a body held under SUSTAINED steering — and asserts the §11.1 invariant (drag-set, sub-clamp). It must FAIL on today's code.

- [ ] **Step 1: Write the failing test** — append to `EbtBodyDeterminismTests.cs` (reuses `Swimmer()`, `SwimEval.Sim`, `MaxOmegaMirror=8`):

```csharp
        [Test]
        public void EbtBody_SustainedTurn_IsDragSet_NotClampPinned()
        {
            // THE live-condition guard (§11.1). Hold a body under CONTINUOUS hard steering (a moving goal, the
            // real near-field case) and assert its yaw rate settles DRAG-SET below the MaxOmega backstop -- not
            // pinned at the clamp. Today the reactive thrust is fed the rigid ω×r spin, so tauYaw carries a
            // self-reinforcing +ω² and |ω| runs to the clamp: this test FAILS until the fidelity fix lands.
            var segs = SwimEval.Reconstruct(Swimmer(), out int tail);
            SwimEval.CenterOfMass(segs, out float mBody);
            var sim = SwimEval.Sim.CreateLive(segs, tail, mBody, 2f, Vector3.forward, Vector3.zero);

            float maxAbs = 0f;
            // Re-latch toward a SLOWLY ROTATING goal every tick (models a jittering food gradient the body chases).
            for (int t = 0; t < 1200; t++)
            {
                float ang = t * 0.03f;                                  // goal sweeps ~0.03 rad/tick -> never settles
                sim.SetDesiredHeading(new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)));
                sim.LatchTurnCmd();
                for (int s = 0; s < 2; s++) { sim.StepLive(); maxAbs = Mathf.Max(maxAbs, Mathf.Abs(sim.OmegaNow())); }
            }
            Assert.That(maxAbs, Is.LessThan(MaxOmegaMirror * 0.9f),
                $"a continuously-steering body must be DRAG-SET below the MaxOmega backstop, not clamp-pinned (§11.1). peak|ω|={maxAbs}");
        }
```

- [ ] **Step 2: Run, verify it FAILS** (USER-RUN EditMode): `peak|ω|` reaches ~8 (the clamp) → assertion fails. This is the reproduction; keep it RED until Task 2.
- [ ] **Step 3: Commit** (a documented failing test is a legitimate red checkpoint):

```bash
git add Assets/ProceduralWorld/Tests/EbtBodyDeterminismTests.cs
git commit -m "test(EBT): reproduce the sustained-turn yaw-clamp runaway (RED; §11.1 guard for the live re-steer case)"
```

---

## Task 2: PRIMARY FIX — the reactive crossflow is undulatory, not rigid spin

**Files:** Modify `Assets/ProceduralWorld/Scripts/Life/SwimEval.cs` (`StepLive`, the tail-sampling block ~:716–726). Test as in Task 1.

**The fidelity fix:** the reactive thrust's crossflow `Vt` must be the tail's **undulatory** lateral velocity (the gait, `∂h/∂t`), NOT the rigid whole-body rotation `Cross(omegaVec, rTip)`. Rigid spin is resisted by drag + the yaw form-drag (Task 3); it must not be credited as trailing-edge thrust. Concretely: build the reactive-thrust sampling velocity from `_vCom + gaitVel` (drop the `Cross(omegaVec, rTip)` term) so `tReact` is no longer quadratic in `ω`. Keep `Cross(omegaVec, rj)` in the per-segment DRAG velocity `uj` (that IS real — the body sweeps the water) and keep the rigid term in the yaw-inertia/torque bookkeeping; only the **reactive-thrust sampling** loses it.

**Invariant the fix must satisfy (the spec):** a rigidly-spinning, NON-undulating body (`jAmp=0`) must produce ~0 reactive thrust and a **net ω-restoring** yaw torque — so `EbtBody_SustainedTurn_IsDragSet_NotClampPinned` passes, while `EbtBody_AsymmetricGait_PathTurns_SignCoherent` still turns the right way (the turn now comes from the gait asymmetry's real crossflow, not the spin feedback).

- [ ] **Step 1: Implement.** In `StepLive`, split the tail velocity so the reactive term samples only the rigid-translation + gait crossflow (no `ω×r`):

```csharp
                Vector3 tipNow = TailTip();                                        // tail TIP at the new pose (body frame)
                Vector3 rTip = _orientation * (tipNow - comBF);                    // world tail-tip moment arm from COM
                Vector3 gaitVel = _orientation * ((tipNow - prevTip) / Dt);        // UNDULATORY tip velocity (gait ∂h/∂t)
                // REACTIVE thrust samples the undulatory crossflow relative to the through-flow -- NOT the rigid whole-
                // body spin (ω×rTip). Rigid rotation is resisted by drag + the yaw form-drag (below), never credited as
                // trailing-edge thrust; feeding ω×rTip here made tReact quadratic in ω -> a self-reinforcing +ω² yaw
                // torque -> clamp-pinned pinwheel (diagnosis 2026-07-02). The Lighthill law is unchanged; its INPUT is.
                Vector3 vReact = _vCom + gaitVel;                                  // (was: _vCom + Cross(omegaVec,rTip) + gaitVel)
                float U = Vector3.Dot(vReact, fwdWorld);
                float Vt = Vector3.Dot(vReact, latWorld);
                float s = Vector3.Dot(_orientation * (_rot[_tail] * Vector3.forward), latWorld);   // tail-backbone slope
                float tReact = ReactiveThrust(_mt, Vt, U, s);
                Vector3 fThrustW = tReact * fwdWorld;
```

*(The `omegaVec`/`rTip` still feed the per-segment drag `uj` and the `iYaw`/`tauYaw` bookkeeping — do NOT remove them there.)*

- [ ] **Step 2: Run** `EbtBody_SustainedTurn_IsDragSet_NotClampPinned` — should now move toward passing (drag-set), and `EbtBody_AsymmetricGait_PathTurns_SignCoherent` still turns sign-coherently. If the sustained-turn peak `|ω|` is still high, that residue is the drag under-scaling → Task 3. *(USER-RUN.)*
- [ ] **Step 3:** Coplay `check_compile_errors` clean. Commit:

```bash
git add Assets/ProceduralWorld/Scripts/Life/SwimEval.cs
git commit -m "fix(EBT): reactive thrust samples the UNDULATORY crossflow, not rigid ω×r spin (kills the +ω² yaw-torque runaway)"
```

---

## Task 3: RESTORING FIX — the yaw form-drag is a real torque, dimensionally and physically

**Files:** Modify `SwimEval.cs` (`ComputeCyaw` ~:452; the `DragCoeff`/broadside handling). Test as Task 1.

**The bug (H3):** `_Cyaw = 0.5·ρ·Cd·Σ areaX·r²` is dimensionally a **force** coefficient, not the **torque** coefficient the `−_Cyaw·ω|ω|` term needs. A yaw-drag torque is `Σ (½ρ Cd A_j (ω r_j)²)·r_j = ½ρ Cd ω² Σ A_j r_j³` → the coefficient must sum `areaX·r³` (one more moment arm), and use a **broadside** `Cd~1` (not the streamlined axial `0.1`). This makes the restoring drag credibly dominate the (now ω-independent, post-Task-2) driving torque, setting a genuine drag-limited steady turn rate below the clamp.

- [ ] **Step 1: Implement.** In `ComputeCyaw`, cube the moment arm and use a broadside drag coefficient (add a `const float YawCd = 1.0f;` broadside coefficient rather than reusing the axial `cd`):

```csharp
            const float YawCd = 1.0f;   // BROADSIDE crossflow drag coefficient for the yawing body (bluff-body ~1),
                                        // NOT the streamlined AXIAL DragCoeff=0.1 -- a body sweeping sideways as it
                                        // yaws is a bluff obstacle. Faithful magnitude, not a tuning dial.
            static float ComputeCyaw(List<Segment> segs, float cd)
            {
                if (segs.Count == 0) return 0f;
                Vector3 com = CenterOfMass(segs, out _);
                float sum = 0f;
                for (int j = 0; j < segs.Count; j++)
                {
                    float dx = segs[j].restPos.x - com.x;
                    float dz = segs[j].restPos.z - com.z;
                    float r = Mathf.Sqrt(dx * dx + dz * dz);        // planar moment arm
                    sum += segs[j].areaX * r * r * r;               // areaX·r³ -> a TORQUE coefficient (N·m·s²), not a force (was r²)
                }
                return 0.5f * RhoWater * YawCd * sum;               // broadside YawCd, not the axial cd
            }
```

*(Leave the `cd` parameter in the signature for call-site compatibility, but the yaw drag now uses the broadside `YawCd`; note the change in a comment.)*

- [ ] **Step 2: Run** the sustained-turn guard + `EbtBody_TurnRate_NotClampLimited` + `EbtBody_HomesToHeading_NoOvershoot`: the steady `|ω|` should now sit comfortably below `MaxOmega`, and turns should still complete (not over-damped to a standstill). If turns are sluggish, `YawCd` is the faithful knob to revisit (bounded to a bluff-body range ~0.8–1.2), never `MaxOmega`. *(USER-RUN.)*
- [ ] **Step 3:** Compile clean. Commit:

```bash
git add Assets/ProceduralWorld/Scripts/Life/SwimEval.cs
git commit -m "fix(EBT): _Cyaw is a true yaw-drag TORQUE coefficient (areaX·r³) with a broadside Cd~1 (drag now sets the steady turn rate)"
```

---

## Task 4: CONTROL FIX — a physical steering policy (the brain slot)

**Files:** Modify `SwimEval.cs` (`LatchTurnCmd` ~:632; a low-pass on the latched heading). Test as Task 1.

**The bug (H2):** `LatchTurnCmd` is undamped, dead-band-less, rate-limit-less, re-latched every tick toward a cardinal-quantized jittering `FoodHeadingFixed`, and compares `errRad·_gainK` (radians×gain) against `_maxTurnCmd` (deg/level) — a unit mismatch. Real steering doesn't hold max curvature while chasing jitter. Fix: (1) reconcile the units (make `_gainK` convert rad-error → the deg/level bias scale, or document the intended scale so saturation is intentional not accidental); (2) rate-limit / low-pass the change in `_turnCmd` per tick so a jittering goal cannot hold it saturated; (3) low-pass the latched `_desiredHeading` so the cardinal-quantized food probe is smoothed. Keep it a P(+damping) controller — this is the honest brain-slot placeholder, still explicitly a named frontier (not derived physics).

**Invariant:** `EbtBody_HomesToHeading_NoOvershoot` still converges to the goal without overshoot, AND the sustained-turn guard's `|ω|` stays drag-set (the controller no longer holds `turnCmd` saturated against a moving goal). Exact damping/rate constants are tuned against these two tests + the live `[EBT]` gate.

- [ ] **Step 1: Implement** the slew-limited, unit-consistent latch (exact form + constants proposed by the implementer to satisfy the two invariants; document each as a control-policy parameter, not physics). *(TDD against `EbtBody_HomesToHeading_NoOvershoot` + `EbtBody_SustainedTurn_IsDragSet_NotClampPinned`.)*
- [ ] **Step 2: Run** both tests green (USER-RUN). Compile clean.
- [ ] **Step 3: Commit** `fix(EBT): over-damped + unit-consistent steering latch (rate-limit + heading low-pass; no sustained turnCmd saturation)`.

---

## Task 5: Honest telemetry + the live acceptance gate + re-seed

**Files:** Modify `SwimEval.cs` (a net-displacement accessor if needed) / `SteerableEbtBody.cs` / `ColonyAvatars.cs` (`EbtStats`) / `OceanColony.cs` (`[EBT]` line); re-seed `EbtBodyDeterminismTests.cs`.

**H4 (refuted separate bug) → telemetry only:** the `[EBT]` `cruise` should report a windowed **net COM displacement / time** (apples-to-apples with the eval), alongside the instantaneous `|_vCom|`, so a circling artifact is never again mistaken for over-thrust.

- [ ] **Step 1:** Add a windowed net-displacement readout to `SteerableEbtBody`/`EbtStats` and extend the `[EBT]` log: `n | netCruise | |vCom| | mean|ω| | max|ω|/MaxOmega`. No dynamics change.
- [ ] **Step 2: Compile + GOLDEN (USER-RUN):** byte-identical at `maxAvatars=0` (all gated by `logEbt`/`useEbtBodies`).
- [ ] **Step 3: LIVE ACCEPTANCE (USER-RUN, the real gate):** `useEbtBodies=true`, `logEbt=true`, fly to a cluster and read `[EBT]`: **`max|ω|/MaxOmega < 1`** (drag-set; the clamp is a dead backstop) and **`netCruise` near the eval's ~0.7 m/s** (no pinwheel, real swimming). Watch the video-check: bodies swim in straightish paths and turn smoothly toward food, not spin in place.
- [ ] **Step 4: Re-seed the EBT trajectory hash.** With the dynamics changed, run `EbtBody_GoldenHash` (it prints `[EBTHASH] set EXPECTED = 0x…u;`), paste the new literal into `EXPECTED`, re-run green. Commit `test(EBT): re-seed EbtBody_GoldenHash after the turn-dynamics fidelity fix` + `feat(EBT): [EBT] net-cruise telemetry (net displacement vs |vCom|, apples-to-apples with the eval)`.

---

## Self-Review

- **Fidelity, not knobs:** Task 2 corrects the velocity fed to the (unchanged) Lighthill law; Task 3 fixes a dimensional bug (`r²→r³`) + wrong `Cd` and restores dropped dissipation; Task 4 fixes the placeholder brain; Task 5 fixes a reporting artifact. The reactive-thrust law is never edited. ✓ (Owner guardrail honored.)
- **Root-cause-addressing:** Task 2 removes the structural `+ω²` (the primary cause); Task 3 makes the restoring drag credibly dominate (the same inequality's other side); Task 4 stops the persistent forcing that kept every body in the runaway regime. Retuning `MaxOmega`/`_gainK` alone was explicitly REFUTED as insufficient — none of these tasks does that. ✓
- **Golden-safe:** `Step`/`Evaluate` untouched (measurement path bit-identical); `StepLive` off the `maxAvatars=0` golden path. The EBT trajectory hash is deliberately re-seeded (Task 5). ✓
- **Verifiable:** the `EbtBody_SustainedTurn_IsDragSet_NotClampPinned` reproduction is RED before Task 2 and GREEN after; the live `[EBT]` `max|ω|/MaxOmega < 1` + `netCruise≈0.7` is the honest acceptance gate. ✓
- **Ordering:** reproduce (1) → primary structural fix (2) → restoring drag (3) → control (4) → telemetry + re-seed + live gate (5). Each independently testable. ✓
