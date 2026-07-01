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

        // Heading yaw (deg) about world up: angle of (q*forward) in the XZ plane, measured from +Z.
        static float YawDeg(Quaternion q) { Vector3 f = q * Vector3.forward; return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }

        // UNWRAPPED cumulative net yaw (deg) over rot[0..count), starting from the seeded +Z heading (yaw 0).
        // Per-substep steps are tiny (<< 180 deg), so summing Mathf.DeltaAngle recovers the true net rotation
        // through any number of wraps. A pure WAG (side-to-side, zero net) sums to ~0; a real TURN accumulates.
        static float CumulativeYawDeg(Quaternion[] rot, int count)
        {
            float cum = 0f, prev = 0f;   // prev = 0: the RunEbtTrajectory seed faces +Z (yaw 0)
            for (int i = 0; i < count; i++) { float cur = YawDeg(rot[i]); cum += Mathf.DeltaAngle(prev, cur); prev = cur; }
            return cum;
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
        public void EbtBody_StraightWhenTurnCmdZero()
        {
            // Symmetric gait (turnCmd=0) over 10 whole cycles => ~zero net yaw torque => the body swims
            // roughly STRAIGHT and ADVANCES forward (thrust is >=0 along the +Z heading).
            RunEbtTrajectory(Swimmer(), 600, 0f, out var pos, out var rot);
            float netYaw = CumulativeYawDeg(rot, 600);
            Assert.That(Mathf.Abs(netYaw), Is.LessThan(3f),
                "a symmetric gait must not net-turn (|net yaw| ~ 0)");
            float forward = Vector3.Dot(pos[pos.Length - 1], Vector3.forward);   // seeded at origin, heading +Z
            Assert.That(forward, Is.GreaterThan(0.001f), "the body must advance forward along its heading");
        }

        [Test]
        public void EbtBody_AsymmetricGait_NetTurns_SignCoherent()
        {
            // THE emergent-turn proof. An asymmetric gait (turnCmd != 0) accumulates a real NET yaw -- not a
            // zero-mean wag. Measured relative to the symmetric baseline (its residual + float noise), so the
            // claim is "NET turns beyond noise", and opposite commands turn OPPOSITE ways (sign-coherent).
            RunEbtTrajectory(Swimmer(), 600, 0f, out _, out var rot0);
            RunEbtTrajectory(Swimmer(), 600, +0.1f, out _, out var rotP);
            RunEbtTrajectory(Swimmer(), 600, -0.1f, out _, out var rotM);

            float baseline = Mathf.Abs(CumulativeYawDeg(rot0, 600));   // symmetric residual + noise floor
            float yawP = CumulativeYawDeg(rotP, 600);
            float yawM = CumulativeYawDeg(rotM, 600);

            // (1) NET turn well beyond the symmetric baseline (proves it TURNS, not merely WAGS):
            Assert.That(Mathf.Abs(yawP), Is.GreaterThan(baseline + 5f),
                "turnCmd=+0.1 must net a real turn, clear of the symmetric baseline+noise");
            Assert.That(Mathf.Abs(yawM), Is.GreaterThan(baseline + 5f),
                "turnCmd=-0.1 must net a real turn, clear of the symmetric baseline+noise");

            // (2) sign-coherent: opposite gait bias => opposite turn direction:
            Assert.That(Mathf.Sign(yawP), Is.Not.EqualTo(Mathf.Sign(yawM)),
                "opposite turnCmd must yaw in opposite directions");

            // (3) MONOTONIC net growth (the turn accumulates through the run, not a transient that cancels):
            float halfP = CumulativeYawDeg(rotP, 300);
            Assert.That(Mathf.Sign(halfP), Is.EqualTo(Mathf.Sign(yawP)), "the turn keeps the same sign as it grows");
            Assert.That(Mathf.Abs(yawP), Is.GreaterThan(Mathf.Abs(halfP)), "the net turn grows over the run");
        }

        // FNV-1a golden hash over the full pos+rot float sequence (bit-exact via SingleToInt32Bits). This
        // pins the force/torque/inertia math + integration against any silent regression. The literal is
        // SEEDED BY THE OWNER after the first green USER-RUN (StepLive is USER-RUN, never run by the agent);
        // until then EXPECTED==0u and the test self-ignores rather than red-failing on an unseeded literal.
        const uint EXPECTED = 0u;   // TODO: fill from the first USER-RUN green (owner seeds this literal)

        [Test]
        public void EbtBody_GoldenHash()
        {
            if (EXPECTED == 0u)
                Assert.Ignore("golden hash literal not yet seeded -- fill EXPECTED from the first USER-RUN green.");
            RunEbtTrajectory(Swimmer(), 600, 0.1f, out var pos, out var rot);
            Assert.That(Fnv1a(pos, rot), Is.EqualTo(EXPECTED));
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
        public void EbtBody_HomesToHeading_NoOvershoot()
        {
            // A 90°-off goal: seeded facing +Z, goal +X => initial signed error = +90°. Under the P-controller
            // + the drag-set yaw dynamics the heading must converge MONOTONICALLY toward the goal WITHOUT
            // oscillation: the error decreases each tick (within a small gait-wiggle tolerance), never crosses
            // to the far side (no overshoot), and nets real progress. ~1 s @ N=2 (Dt=1/120 -> fixedDt=1/60).
            Vector3 goal = Vector3.right;                              // +X, exactly 90° off the +Z seed heading
            const int ticks = 60, N = 2;                              // ~1.0 s of fixed steps
            RunHoming(Swimmer(), goal, ticks, N, out var err, out _);

            float initialErr = HeadingErrDeg(Quaternion.LookRotation(Vector3.forward, Vector3.up), goal); // +90
            Assert.That(initialErr, Is.GreaterThan(89f).And.LessThan(91f), "sanity: the goal is ~90° off the seed heading");

            const float tol = 1.0f;   // allow tiny per-tick gait-induced wiggle (the gait modulates ω within a cycle)
            float prev = initialErr;
            for (int t = 0; t < ticks; t++)
            {
                Assert.That(err[t], Is.LessThanOrEqualTo(prev + tol),
                    $"heading error must be (near-)monotonically DECREASING -- tick {t}: {err[t]} > prev {prev}");
                Assert.That(err[t], Is.GreaterThan(-tol),
                    $"no OVERSHOOT past the goal (error must not cross to the far side) -- tick {t}: {err[t]}");
                prev = err[t];
            }
            // net progress: the turn actually homed a meaningful amount (not merely 'did not diverge').
            Assert.That(err[ticks - 1], Is.LessThan(initialErr - 10f),
                $"the body must turn meaningfully toward the goal (final err {err[ticks - 1]} vs initial {initialErr})");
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
