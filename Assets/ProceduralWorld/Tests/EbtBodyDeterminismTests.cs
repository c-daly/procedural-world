using NUnit.Framework;
using UnityEngine;

namespace ProceduralWorld.Life.Tests
{
    // EditMode litmus for the STEP-2a LIVE rigid-body surface added to SwimEval.Sim (CreateLive / ComNow /
    // OrientationNow / the Pose turnCmd bias). Pure functions, no GameObjects, no scene -- the same fakes-only
    // precedent as SwimEvalTests. The one-shot measurement path (Evaluate/RunEpisode) is covered by
    // SwimEvalTests and must stay BIT-IDENTICAL; here we exercise ONLY the new, parallel live path.
    // Design: docs/superpowers/specs/2026-06-30-steerable-ebt-body-design-v2-dynamic-gait.md (§2, §4.1, §7, §11.3).
    public class EbtBodyDeterminismTests
    {
        static PartGene Seg(Vector3 size, float density, Vector3 attach, float jAmp = 0f)
            => new PartGene { type = PartType.Segment, size = size, density = density, attach = attach, orient = Vector3.zero, mirror = false, jAmp = jAmp };

        // A straight JOINTED 3-segment axial chain. swimWave = 0 => every joint is in phase, so the gait
        // angle at t=0 is ampDeg*sin(0) = 0 and the POSED body at t=0 is exactly the REST body. That gives an
        // independent COM oracle (CenterOfMass over the rest segments) for the "pose bias zero = identity"
        // claim, while the chain still carries jointed segments (where the +turnCmd*depth bias WOULD act).
        static BodyGenome JointedChain()
        {
            var g = new BodyGenome { swimFreq = 1.3f, swimWave = 0f };
            g.root = Seg(new Vector3(0.4f, 0.3f, 0.6f), 4f, Vector3.zero);
            var child = Seg(new Vector3(0.3f, 0.25f, 0.5f), 4f, new Vector3(0f, 0f, 0.5f), jAmp: 10f);
            var grand = Seg(new Vector3(0.2f, 0.2f, 0.4f), 4f, new Vector3(0f, 0f, 0.5f), jAmp: 20f);
            child.children.Add(grand);
            g.root.children.Add(child);
            return g;
        }

        [Test]
        public void EbtBody_CreateLive_SeedsComAtSpawn_AndPoseBiasZeroIsIdentity()
        {
            var g = JointedChain();
            var segs = SwimEval.Reconstruct(g, out int tail);
            Vector3 comBF = SwimEval.CenterOfMass(segs, out float mBody);
            Assert.That(segs.Count, Is.EqualTo(3));
            Assert.IsTrue(segs[1].hasJoint, "the chain must carry jointed segments (where the +turnCmd*depth bias lives)");

            // ---- (1) CreateLive seeds the COM at the requested spawn + faces the horizontal heading ----
            Vector3 spawnPos = new Vector3(5f, 0f, 7f);
            Vector3 fThrust = new Vector3(1f, 0f, 1f);   // horizontal diagonal heading
            var live = SwimEval.Sim.CreateLive(segs, tail, mBody, g.swimFreq, fThrust, spawnPos);

            Assert.That(live.ComNow(), Is.EqualTo(spawnPos).Using(Vec()),
                "ComNow() must be seeded exactly at spawnPos (COM-direct)");

            Vector3 fwd = live.OrientationNow() * Vector3.forward;
            Vector3 fHat = fThrust; fHat.y = 0f; fHat = fHat.normalized;
            Assert.That(fwd, Is.EqualTo(fHat).Using(Vec()), "OrientationNow() must face the horizontal fThrust");
            Assert.That(Mathf.Abs(fwd.y), Is.LessThan(1e-5f), "the seeded heading stays in the horizontal plane");

            // ---- (2) Pose bias zero = identity: with _turnCmd = 0 the t=0 pose is the unbiased/rest pose ----
            // The one-shot Sim (public ctor, _live=false, _turnCmd never set) runs the SAME Pose(0). Its COM at
            // t=0 (origin at 0) is the posed-body COM; with swimWave=0 the posed body == the rest body, so it
            // must equal the independent rest-COM oracle. If the +turnCmd*depth term were nonzero on this path,
            // joints would flex and this equality would break -- i.e. this asserts the bias term is +0 there.
            var oneShot = new SwimEval.Sim(segs, tail, mBody, g.swimFreq, fHat, 0f, Vector3.zero);
            Assert.That(oneShot.ComNow(), Is.EqualTo(comBF).Using(Vec()),
                "one-shot Pose(0) with turnCmd=0 is the rest pose (the +turnCmd*depth bias is +0) => COM == rest COM");

            // And the live COM-direct seeding reproduces exactly where the shared Pose code places the COM at
            // t=0: feed the one-shot t=0 COM as the live spawn and the live COM must land on it.
            var live2 = SwimEval.Sim.CreateLive(segs, tail, mBody, g.swimFreq, Vector3.forward, oneShot.ComNow());
            Assert.That(live2.ComNow(), Is.EqualTo(oneShot.ComNow()).Using(Vec()),
                "the live COM-direct seeding reproduces the one-shot posed COM at t=0 (pose bias zero = identity)");
        }

        // A forward-swimming tapering chain WITH a real traveling wave (swimWave=1) and amplitude growing
        // head->tail -- a proper undulator, so StepLive produces genuine cruise + (under a turnCmd bias) a
        // genuine emergent yaw. swimFreq=2 with 600 steps @ Dt=1/120 == 5.0 s == exactly 10 gait cycles, so
        // the symmetric (turnCmd=0) gait completes whole cycles => its net mean lateral tail offset ~ 0 =>
        // ~zero net yaw (the "straight" oracle).
        static BodyGenome Swimmer()
        {
            var g = new BodyGenome { swimFreq = 2f, swimWave = 1f };
            g.root = Seg(new Vector3(0.5f, 0.35f, 0.7f), 4f, Vector3.zero);
            var s1 = Seg(new Vector3(0.4f, 0.30f, 0.6f), 4f, new Vector3(0f, 0f, 0.55f), jAmp: 15f);
            var s2 = Seg(new Vector3(0.3f, 0.25f, 0.5f), 4f, new Vector3(0f, 0f, 0.50f), jAmp: 25f);
            var s3 = Seg(new Vector3(0.2f, 0.20f, 0.4f), 4f, new Vector3(0f, 0f, 0.45f), jAmp: 35f);
            s2.children.Add(s3);
            s1.children.Add(s2);
            g.root.children.Add(s1);
            return g;
        }

        // Drive a persistent live body for `steps` substeps with a fixed `turnCmd` (Task 3 has no LatchTurnCmd
        // yet -- SetTurnCmd is the test seam), recording the COM + orientation AFTER each StepLive. Seeded at
        // the origin facing +Z, so the initial heading yaw is 0 (used by CumulativeYawDeg). Pure: no navRng,
        // no Time.*, no GameObjects -- only the SwimEval live surface.
        static void RunEbtTrajectory(BodyGenome g, int steps, float turnCmd, out Vector3[] pos, out Quaternion[] rot)
        {
            var segs = SwimEval.Reconstruct(g, out int tail);
            SwimEval.CenterOfMass(segs, out float mBody);
            var sim = SwimEval.Sim.CreateLive(segs, tail, mBody, g.swimFreq, Vector3.forward, Vector3.zero);
            sim.SetTurnCmd(turnCmd);
            pos = new Vector3[steps];
            rot = new Quaternion[steps];
            for (int i = 0; i < steps; i++)
            {
                sim.StepLive();
                pos[i] = sim.ComNow();
                rot[i] = sim.OrientationNow();
            }
        }

        // Direction of a horizontal displacement (deg) about world up, from +Z. This is the direction of TRAVEL
        // -- what "swimming straight / turning" MEANS for the COM. The nose orientation recoils about it and is
        // NOT the heading (spec §4.1/§4.2): a symmetric gait's nose wags +-~17 deg while the COM tracks straight.
        static float TravelDirDeg(Vector3 disp) => Mathf.Atan2(disp.x, disp.z) * Mathf.Rad2Deg;

        // Mean travel direction (deg) over the next `steps` substeps: the direction of the net COM displacement,
        // which averages out the per-stroke lateral weave. Advances the sim `steps` substeps.
        static float WindowTravelDir(SwimEval.Sim sim, int steps)
        {
            Vector3 a = sim.ComNow();
            for (int i = 0; i < steps; i++) sim.StepLive();
            return TravelDirDeg(sim.ComNow() - a);
        }

        // Signed change (deg) in the COM travel direction between an early and a late window, after a warmup past
        // the rest->cruise startup transient. ~0 => the path is straight; large => the path curves (a real turn).
        static float PathCurvatureDeg(BodyGenome g, float turnCmd, int warmup = 300, int window = 600, int gap = 600)
        {
            var segs = SwimEval.Reconstruct(g, out int tail);
            SwimEval.CenterOfMass(segs, out float mBody);
            var sim = SwimEval.Sim.CreateLive(segs, tail, mBody, g.swimFreq, Vector3.forward, Vector3.zero);
            sim.SetTurnCmd(turnCmd);
            for (int i = 0; i < warmup; i++) sim.StepLive();
            float early = WindowTravelDir(sim, window);
            for (int i = 0; i < gap; i++) sim.StepLive();
            float late = WindowTravelDir(sim, window);
            return Mathf.DeltaAngle(early, late);
        }

        [Test]
        public void EbtBody_SameGenome_SameTrajectory_TwoRuns()
        {
            // Two independent runs of the same genome + same turnCmd must be BIT-identical (deterministic,
            // allocation-free, no RNG/no Time.*). Self-contained: no committed literal, just run-vs-run.
            RunEbtTrajectory(Swimmer(), 600, 0.1f, out var posA, out var rotA);
            RunEbtTrajectory(Swimmer(), 600, 0.1f, out var posB, out var rotB);
            Assert.That(posA.Length, Is.EqualTo(600));
            for (int i = 0; i < posA.Length; i++)
            {
                AssertBitEqual(posA[i].x, posB[i].x, i, "pos.x");
                AssertBitEqual(posA[i].y, posB[i].y, i, "pos.y");
                AssertBitEqual(posA[i].z, posB[i].z, i, "pos.z");
                AssertBitEqual(rotA[i].x, rotB[i].x, i, "rot.x");
                AssertBitEqual(rotA[i].y, rotB[i].y, i, "rot.y");
                AssertBitEqual(rotA[i].z, rotB[i].z, i, "rot.z");
                AssertBitEqual(rotA[i].w, rotB[i].w, i, "rot.w");
            }
        }

        [Test]
        public void EbtBody_SymmetricGait_PathIsStraight()
        {
            // A symmetric gait (turnCmd=0) swims a STRAIGHT LINE: after a warmup past the rest->cruise startup,
            // the COM travel direction is constant window-to-window (zero steady yaw drift). The nose still
            // recoils +-~17 deg each stroke -- we assert the PATH (COM), NOT the nose (spec §4.1/§11).
            float curve = PathCurvatureDeg(Swimmer(), 0f);
            Assert.That(Mathf.Abs(curve), Is.LessThan(3f),
                "symmetric gait: COM travel direction is constant across windows (straight path, zero steady drift)");

            // and it makes net forward progress along its initial heading.
            RunEbtTrajectory(Swimmer(), 600, 0f, out var pos, out _);
            Assert.That(Vector3.Dot(pos[pos.Length - 1], Vector3.forward), Is.GreaterThan(0.001f),
                "the body must advance forward along its heading");
        }

        [Test]
        public void EbtBody_AsymmetricGait_PathTurns_SignCoherent()
        {
            // THE emergent-turn proof, on the TRAJECTORY. A held turnCmd curves the COM PATH: the travel
            // direction keeps rotating (a circling turn), well beyond the ~straight symmetric baseline, and
            // opposite commands curve OPPOSITE ways (sign-coherent). Measured on the COM path, not the nose.
            float baseCurve = PathCurvatureDeg(Swimmer(), 0f);
            float curveP = PathCurvatureDeg(Swimmer(), +1f);
            float curveM = PathCurvatureDeg(Swimmer(), -1f);

            Assert.That(Mathf.Abs(baseCurve), Is.LessThan(3f), "sanity: the symmetric path is straight");
            Assert.That(Mathf.Abs(curveP), Is.GreaterThan(15f),
                "turnCmd=+1 must curve the COM path well beyond the straight baseline");
            Assert.That(Mathf.Abs(curveM), Is.GreaterThan(15f),
                "turnCmd=-1 must curve the COM path well beyond the straight baseline");
            Assert.That(Mathf.Sign(curveP), Is.Not.EqualTo(Mathf.Sign(curveM)),
                "opposite turnCmd must curve the path in opposite directions");
        }

        // FNV-1a golden hash over the full pos+rot float sequence (bit-exact via SingleToInt32Bits). This
        // pins the force/torque/inertia math + integration against any silent regression. The literal is
        // SEEDED BY THE OWNER after the first green USER-RUN (StepLive is USER-RUN, never run by the agent);
        // until then EXPECTED==0u and the test self-ignores rather than red-failing on an unseeded literal.
        const uint EXPECTED = 0x3DD9CFC1u;   // re-seeded 2026-07-03 after the gait-floor removal + M_eff SI fix changed the StepLive trajectory BY DESIGN (RunEbtTrajectory uses a fixed SetTurnCmd, so the LatchTurnCmd sign fix does NOT affect this hash). Captured from a green USER-RUN [EBTHASH]. Prior: 0xC45F3118.

        [Test]
        public void EbtBody_GoldenHash()
        {
            RunEbtTrajectory(Swimmer(), 600, 0.1f, out var pos, out var rot);
            uint hash = Fnv1a(pos, rot);
            if (EXPECTED == 0u)
            {
                // Not seeded yet: compute + PRINT the literal (StepLive is USER-RUN), then self-ignore rather than
                // red-fail. Copy the value into EXPECTED above to arm the trajectory guard.
                Debug.Log($"[EBTHASH] EbtBody_GoldenHash not seeded -- set EXPECTED = 0x{hash:X8}u;");
                Assert.Ignore($"golden hash not yet seeded -- set EXPECTED = 0x{hash:X8}u; (also in the [EBTHASH] console log).");
            }
            Assert.That(hash, Is.EqualTo(EXPECTED));
        }

        // ==========================================================================================
        // TASK 4 -- the CONTROL LAYER (motor policy + drift + saturation) and the §11.1 faithfulness guard.
        // These drive the LIVE surface through LatchTurnCmd (the deterministic P-controller) rather than the
        // raw SetTurnCmd hook, so they exercise the real turn loop end-to-end. Still pure: no navRng, no
        // Time.*, no GameObjects. Numerical thresholds/gains are PROVISIONAL (Task 7 calibrates); the SHAPE
        // of each assertion (monotone, sub-clamp, transport-not-impulse) is the durable contract.
        // ==========================================================================================

        // MaxOmega mirror (Sim.MaxOmega is private): the numerical yaw-rate backstop that a DRAG-set turn must
        // never reach (§11.1). Kept in sync with SwimEval.Sim.MaxOmega by hand.
        const float MaxOmegaMirror = 8f;

        // Signed heading error (deg) from the current orientation's forward to the goal heading, about world up.
        static float HeadingErrDeg(Quaternion orient, Vector3 desired)
            => Vector3.SignedAngle(orient * Vector3.forward, desired, Vector3.up);

        // Drive one live body toward a fixed goal heading for `ticks` FixedTicks. Per tick: LatchTurnCmd() once,
        // then StepLive()xN (N substeps). Records the per-tick signed heading error (deg) and EVERY substep's
        // yaw rate ω (rad/s). Seeded at the origin facing +Z, so the initial error is SignedAngle(+Z, desired).
        static void RunHoming(BodyGenome g, Vector3 desired, int ticks, int N,
                              out float[] errDeg, out float[] omega)
        {
            var segs = SwimEval.Reconstruct(g, out int tail);
            SwimEval.CenterOfMass(segs, out float mBody);
            var sim = SwimEval.Sim.CreateLive(segs, tail, mBody, g.swimFreq, Vector3.forward, Vector3.zero);
            sim.SetDesiredHeading(desired);
            errDeg = new float[ticks];
            omega = new float[ticks * N];
            int k = 0;
            for (int t = 0; t < ticks; t++)
            {
                sim.LatchTurnCmd();                                   // P-controller: read current heading vs goal
                for (int s = 0; s < N; s++) { sim.StepLive(); omega[k++] = sim.OmegaNow(); }
                errDeg[t] = HeadingErrDeg(sim.OrientationNow(), desired);
            }
        }

        [Test]
        public void EbtBody_HomesToHeading_ConvergesWithoutWrongWay()
        {
            // Closed loop on the TRAVEL direction (spec §4.2): goal +X, 90° off the +Z seed. LatchTurnCmd steers the
            // COM VELOCITY toward the goal. Against the (correct, heavy) post-M_eff-fix yaw inertia the placeholder
            // P-controller is UNDER-DAMPED: it homes 90->0, overshoots ~34°, then damped-oscillates and SETTLES to the
            // goal. We assert the properties that MATTER -- HOMES, CONVERGES, never turns the WRONG WAY -- NOT
            // zero-overshoot. Demanding zero overshoot would require adding a control damping/lead term to suppress a
            // form-determined behavior (the inertial coast); crisper homing is the EVOLVABLE control layer's job, not a
            // hand-tuned knob. This still catches the real failure fixed 2026-07-03: the inverted feedback sign that ran
            // err to -180 (turned AWAY from the goal).
            Vector3 goal = Vector3.right;
            const int ticks = 3000, N = 2;                              // ~50 s -- long enough for the under-damped oscillation to settle
            var g = Swimmer();
            var segs = SwimEval.Reconstruct(g, out int tail);
            SwimEval.CenterOfMass(segs, out float mBody);
            var sim = SwimEval.Sim.CreateLive(segs, tail, mBody, g.swimFreq, Vector3.forward, Vector3.zero);
            sim.SetDesiredHeading(goal);

            float minErr = 999f, worst = 999f, lastErr = 0f;
            for (int t = 0; t < ticks; t++)
            {
                sim.LatchTurnCmd();
                for (int s = 0; s < N; s++) sim.StepLive();
                Vector3 v = sim.Velocity;
                Vector3 head = v.sqrMagnitude > 0.04f ? v.normalized : sim.OrientationNow() * Vector3.forward;
                float err = Vector3.SignedAngle(head, goal, Vector3.up);
                minErr = Mathf.Min(minErr, Mathf.Abs(err));
                if (err < worst) worst = err;
                lastErr = err;
            }
            Assert.That(minErr, Is.LessThan(10f), "HOMES: the travel direction reaches the goal (within 10°)");
            Assert.That(worst, Is.GreaterThan(-60f),
                "no WRONG-WAY / runaway turn (guards the LatchTurnCmd feedback sign; a bounded under-damped overshoot is faithful placeholder-controller physics)");
            Assert.That(Mathf.Abs(lastErr), Is.LessThan(15f),
                "CONVERGES: the under-damped oscillation settles near the goal by the end (stable, not circling)");
        }

        [Test]
        public void EbtBody_TurnRate_NotClampLimited()
        {
            // THE §11.1 faithfulness guard. During a normal 90° turn the steady yaw rate is set by the yaw
            // FORM-DRAG torque (Cyaw·ω²), NOT by the MaxOmega numerical clamp. Assert |ω| NEVER reaches
            // MaxOmega across the whole turn. FAILS BY DESIGN if the turn were clamp-set (ω would peg MaxOmega)
            // -- which is exactly the covert kinematic fiat the momentum-integrated form-drag torque removes.
            RunHoming(Swimmer(), Vector3.right, 60, 2, out _, out var omega);

            float maxAbs = 0f;
            for (int i = 0; i < omega.Length; i++)
            {
                float a = Mathf.Abs(omega[i]);
                if (a > maxAbs) maxAbs = a;
                Assert.That(a, Is.LessThan(MaxOmegaMirror),
                    $"yaw rate must be DRAG-set, never reach the numerical clamp (§11.1) -- substep {i}: |ω|={a} >= {MaxOmegaMirror}");
            }
            // and the turn was REAL (non-vacuous): the body actually developed a yaw rate well above float noise,
            // yet still sat comfortably below the clamp (drag-set, not clamp-set).
            Assert.That(maxAbs, Is.GreaterThan(0.01f), "the turn must actually produce a yaw rate (non-vacuous guard)");
            Assert.That(maxAbs, Is.LessThan(MaxOmegaMirror),
                $"peak |ω| ({maxAbs}) sits below the MaxOmega backstop -- the rate is drag-set (§11.1)");
        }

        [Test]
        public void EbtBody_Drift_IsTransportNotImpulse()
        {
            // Passive water transport advances the COM but must NOT enter the velocity (spec §6.3): AddWorldDrift
            // adds to _xCom, never to _vCom. Two identical bodies (turnCmd=0, same seed, same substeps); the
            // second ALSO gets AddWorldDrift(waterVel·Dt·N). Its COM must lead by EXACTLY that transport while
            // its velocity stays bit-identical to the undrifted control (drift is transport, not an impulse).
            var g = Swimmer();
            var segs = SwimEval.Reconstruct(g, out int tail);
            SwimEval.CenterOfMass(segs, out float mBody);
            const int N = 2;
            Vector3 waterVel = new Vector3(1f, 0f, 0f);

            var ctrl = SwimEval.Sim.CreateLive(segs, tail, mBody, g.swimFreq, Vector3.forward, Vector3.zero);
            ctrl.SetTurnCmd(0f); ctrl.SetWaterVel(waterVel);
            for (int s = 0; s < N; s++) ctrl.StepLive();

            var drift = SwimEval.Sim.CreateLive(segs, tail, mBody, g.swimFreq, Vector3.forward, Vector3.zero);
            drift.SetTurnCmd(0f); drift.SetWaterVel(waterVel);
            for (int s = 0; s < N; s++) drift.StepLive();
            Vector3 transport = waterVel * SwimEval.Dt * N;
            drift.AddWorldDrift(transport);

            Vector3 comDelta = drift.ComNow() - ctrl.ComNow();
            Assert.That(comDelta, Is.EqualTo(transport).Using(Vec()),
                "AddWorldDrift must advance the COM by exactly waterVel·Dt·N (passive transport)");

            // velocity is unchanged by the drift (transport, NOT an impulse the drag would then fight):
            AssertBitEqual(drift.Velocity.x, ctrl.Velocity.x, 0, "vCom.x unchanged by drift");
            AssertBitEqual(drift.Velocity.y, ctrl.Velocity.y, 0, "vCom.y unchanged by drift");
            AssertBitEqual(drift.Velocity.z, ctrl.Velocity.z, 0, "vCom.z unchanged by drift");
        }

        // A single-segment (root-only) body: no joints -> no gait -> no tail crossflow and (from rest) no motion,
        // so the live work ledger stays ~0. The strongest available "rigid" control for the work-ledger litmus.
        static BodyGenome RootOnly()
        {
            var g = new BodyGenome { swimFreq = 2f, swimWave = 1f };
            g.root = Seg(new Vector3(0.5f, 0.35f, 0.7f), 4f, Vector3.zero);
            return g;
        }

        [Test]
        public void EbtBody_StepLive_LedgersMechanicalWork_UndulatorPositive_RootOnlyZero()
        {
            // Undulator: does positive mechanical work on the fluid each StepLive (shed-wake KE + axial drag).
            var su = SwimEval.Reconstruct(Swimmer(), out int tu);
            SwimEval.CenterOfMass(su, out float mu);
            var u = SwimEval.Sim.CreateLive(su, tu, mu, 2f, Vector3.forward, Vector3.zero);
            for (int i = 0; i < 600; i++) u.StepLive();
            Assert.That(u.LiveWork, Is.GreaterThan(0f), "an undulator accumulates positive live mechanical work");

            // Root-only control: ~no work (no gait, no motion from rest).
            var sr = SwimEval.Reconstruct(RootOnly(), out int tr);
            SwimEval.CenterOfMass(sr, out float mr);
            var r = SwimEval.Sim.CreateLive(sr, tr, mr, 2f, Vector3.forward, Vector3.zero);
            for (int i = 0; i < 600; i++) r.StepLive();
            Assert.That(r.LiveWork, Is.LessThan(u.LiveWork * 0.05f), "a root-only body does ~no mechanical work");

            // Deterministic: two identical runs accumulate a BIT-identical ledger.
            var u2seg = SwimEval.Reconstruct(Swimmer(), out int tu2);
            SwimEval.CenterOfMass(u2seg, out float mu2);
            var u2 = SwimEval.Sim.CreateLive(u2seg, tu2, mu2, 2f, Vector3.forward, Vector3.zero);
            for (int i = 0; i < 600; i++) u2.StepLive();
            AssertBitEqual(u.LiveWork, u2.LiveWork, 600, "LiveWork");
        }

        // A moderately stiff, deep chain: ampDeg = clamp(jAmp+20,32,58) = 45 for jAmp=25, depth up to 5.
        static BodyGenome StiffChain()
        {
            var g = new BodyGenome { swimFreq = 1.3f, swimWave = 1f };
            g.root = Seg(new Vector3(0.5f, 0.35f, 0.7f), 4f, Vector3.zero);
            PartGene cur = g.root;
            for (int d = 0; d < 5; d++)   // depths 1..5
            {
                var ch = Seg(new Vector3(0.3f, 0.25f, 0.5f), 4f, new Vector3(0f, 0f, 0.5f), jAmp: 25f);
                cur.children.Add(ch); cur = ch;
            }
            return g;
        }

        [Test]
        public void EbtBody_MaxTurnCmd_KeepsBiasedGaitWithinAmpMax()
        {
            // Task 7: the DERIVED _maxTurnCmd must keep the biased peak joint angle (ampDeg_j + turnCmd*depth_j)
            // within the evolved gait clamp AmpMax=58 for EVERY jointed segment, on a stiff/deep genome.
            var segs = SwimEval.Reconstruct(StiffChain(), out int tail);
            SwimEval.CenterOfMass(segs, out float mBody);
            var sim = SwimEval.Sim.CreateLive(segs, tail, mBody, 1.3f, Vector3.forward, Vector3.zero);
            float cmd = sim.MaxTurnCmd;
            Assert.That(cmd, Is.GreaterThanOrEqualTo(0f), "the turn-bias cap is non-negative");
            for (int j = 0; j < segs.Count; j++)
                if (segs[j].hasJoint)
                    Assert.That(segs[j].ampDeg + cmd * segs[j].depth, Is.LessThanOrEqualTo(58f + 1e-3f),
                        $"seg {j}: biased peak {segs[j].ampDeg + cmd * segs[j].depth}° must be <= AmpMax (58°)");
            Assert.That(cmd, Is.GreaterThan(0f), "a non-maxed gait must retain SOME turn authority (non-trivial)");
        }

        [Test]
        public void EbtBody_FillSegmentPoses_MatchesComAndSegmentCount()
        {
            var segs = SwimEval.Reconstruct(Swimmer(), out int tail);
            SwimEval.CenterOfMass(segs, out float mBody);
            Vector3 spawn = new Vector3(5f, -2f, 7f);
            var sim = SwimEval.Sim.CreateLive(segs, tail, mBody, 2f, Vector3.forward, spawn);

            Assert.That(sim.SegCount, Is.EqualTo(segs.Count), "one pose per reconstructed segment");
            var pos = new Vector3[sim.SegCount]; var rot = new Quaternion[sim.SegCount];
            sim.FillSegmentPoses(pos, rot);

            // At t=0 (before any StepLive) the mass-weighted mean of the segment world positions is the COM (spawn).
            Vector3 mean = Vector3.zero; float mt = 0f;
            for (int j = 0; j < segs.Count; j++) { mean += segs[j].mass * pos[j]; mt += segs[j].mass; }
            mean /= Mathf.Max(mt, 1e-6f);
            Assert.That(mean, Is.EqualTo(sim.ComNow()).Using(Vec()), "mass-weighted mean of segment world poses == COM");
            Assert.That(sim.ComNow(), Is.EqualTo(spawn).Using(Vec()), "COM seeded at spawn");

            // deterministic: two fills are bit-identical
            var pos2 = new Vector3[sim.SegCount]; var rot2 = new Quaternion[sim.SegCount];
            sim.FillSegmentPoses(pos2, rot2);
            for (int j = 0; j < segs.Count; j++) Assert.That(pos2[j], Is.EqualTo(pos[j]).Using(Vec()));
        }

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

        // ---------- hashing / bit-exact helpers ----------
        static void AssertBitEqual(float a, float b, int i, string what)
            => Assert.That(System.BitConverter.SingleToInt32Bits(a), Is.EqualTo(System.BitConverter.SingleToInt32Bits(b)),
                $"run-to-run bit mismatch at step {i} ({what})");

        static uint Fnv1a(Vector3[] pos, Quaternion[] rot)
        {
            unchecked
            {
                uint h = 2166136261u;
                for (int i = 0; i < pos.Length; i++)
                {
                    h = MixFloat(h, pos[i].x); h = MixFloat(h, pos[i].y); h = MixFloat(h, pos[i].z);
                    h = MixFloat(h, rot[i].x); h = MixFloat(h, rot[i].y); h = MixFloat(h, rot[i].z); h = MixFloat(h, rot[i].w);
                }
                return h;
            }
        }

        static uint MixFloat(uint h, float f)
        {
            unchecked
            {
                int bits = System.BitConverter.SingleToInt32Bits(f);
                for (int b = 0; b < 4; b++)
                {
                    h ^= (uint)((bits >> (8 * b)) & 0xFF);
                    h *= 16777619u;
                }
                return h;
            }
        }

        // ---------- comparers ----------
        static System.Collections.Generic.IEqualityComparer<Vector3> Vec() => new VecCmp();
        sealed class VecCmp : System.Collections.Generic.IEqualityComparer<Vector3>
        {
            public bool Equals(Vector3 x, Vector3 y) => (x - y).sqrMagnitude < 1e-8f;
            public int GetHashCode(Vector3 v) => 0;
        }
    }
}
