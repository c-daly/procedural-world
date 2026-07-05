using System.Diagnostics;
using NUnit.Framework;
using UnityEngine;

namespace ProceduralWorld.Life.Tests
{
    // EditMode litmus for the standalone EBT swim-evaluation module (SwimEval). Pure functions, no
    // GameObjects, no scene -- the same fakes-only precedent as ColonyAvatarsSyncTests. The physics
    // reference is docs/superpowers/plans/2026-06-29-form-is-function-movement-design.md (v2/EBT).
    public class SwimEvalTests
    {
        // ---------- genome builders ----------

        static PartGene Seg(Vector3 size, float density, Vector3 attach, float jAmp = 0f)
            => new PartGene { type = PartType.Segment, size = size, density = density, attach = attach, orient = Vector3.zero, mirror = false, jAmp = jAmp };

        // A straight 3-segment axial chain along +z: root -> child -> grandchild. No rotation, no mirror,
        // so the body-frame positions are exact sums along z -- easy to verify against BuildPart by hand.
        static BodyGenome AxialChain(float swimFreq = 1f, float swimWave = 1f)
        {
            var g = new BodyGenome { swimFreq = swimFreq, swimWave = swimWave };
            g.root = Seg(new Vector3(0.4f, 0.3f, 0.6f), 4f, Vector3.zero);
            var child = Seg(new Vector3(0.3f, 0.25f, 0.5f), 4f, new Vector3(0f, 0f, 0.5f), jAmp: 10f);
            var grand = Seg(new Vector3(0.2f, 0.2f, 0.4f), 4f, new Vector3(0f, 0f, 0.5f), jAmp: 0f);
            child.children.Add(grand);
            g.root.children.Add(child);
            return g;
        }

        // =====================================================================================
        // TASK 1 -- geometry reconstruction, clamps, tail identification, determinism, Lamb tensor
        // =====================================================================================

        [Test]
        public void Reconstruct_axial_chain_matches_BuildPart_placement_and_clamps()
        {
            var segs = SwimEval.ReconstructForTest(AxialChain(), out int tail);

            Assert.AreEqual(3, segs.Length, "DFS over root->child->grandchild yields 3 segments");

            // positions: identity rotations, attach summed along +z (== BuildPart wp at bodyScale=1).
            Assert.That(segs[0].restPos, Is.EqualTo(new Vector3(0f, 0f, 0f)).Using(Vec()));
            Assert.That(segs[1].restPos, Is.EqualTo(new Vector3(0f, 0f, 0.5f)).Using(Vec()));
            Assert.That(segs[2].restPos, Is.EqualTo(new Vector3(0f, 0f, 1.0f)).Using(Vec()));
            foreach (var s in segs)
                Assert.That(Quaternion.Angle(s.restRot, Quaternion.identity), Is.LessThan(1e-3f), "axial chain stays unrotated");

            // semi-axes = clamped(sc)/2. root sc=(0.4,0.3,0.6); none clamp here.
            Assert.That(segs[0].a, Is.EqualTo(0.20f).Within(1e-5f));
            Assert.That(segs[0].b, Is.EqualTo(0.15f).Within(1e-5f));
            Assert.That(segs[0].c, Is.EqualTo(0.30f).Within(1e-5f));
            // box inertial mass matches live rb.mass = max(0.1, sc.x*sc.y*sc.z*density).
            Assert.That(segs[0].mass, Is.EqualTo(0.4f * 0.3f * 0.6f * 4f).Within(1e-5f));

            // joints: root has none (amp 0); children carry a hinge with amp = clamp(jAmp,0,58) (floor removed 2026-07-02: jAmp maps directly).
            Assert.IsFalse(segs[0].hasJoint);
            Assert.AreEqual(0f, segs[0].ampDeg);
            Assert.IsTrue(segs[1].hasJoint);
            Assert.That(segs[1].ampDeg, Is.EqualTo(Mathf.Clamp(10f, 0f, 58f)).Within(1e-5f)); // = 10
            Assert.That(segs[2].ampDeg, Is.EqualTo(Mathf.Clamp(0f, 0f, 58f)).Within(1e-5f));  // = 0
            // phase lags tail-ward: phase = -depth * swimWave (swimWave = 1).
            Assert.That(segs[1].phase, Is.EqualTo(-1f).Within(1e-5f));
            Assert.That(segs[2].phase, Is.EqualTo(-2f).Within(1e-5f));

            // trailing edge = posterior-most segment (largest +z) = the grandchild, index 2.
            Assert.AreEqual(2, tail);
            Assert.IsTrue(segs[2].isTail);
            Assert.IsFalse(segs[0].isTail);
            Assert.IsFalse(segs[1].isTail);
        }

        [Test]
        public void Reconstruct_applies_physics_clamps_to_tiny_and_surface_parts()
        {
            var g = new BodyGenome { swimFreq = 1f, swimWave = 1f };
            // tiny segment: x,y below 0.12 and z below 0.3 -> all clamp up.
            g.root = Seg(new Vector3(0.05f, 0.05f, 0.1f), 4f, Vector3.zero);
            // a thin Surface child: y is forced to SurfaceThickness 0.1 regardless of size.y.
            var surf = new PartGene { type = PartType.Surface, size = new Vector3(0.05f, 0.5f, 0.05f), density = 2f, attach = new Vector3(0f, 0f, 0.4f) };
            g.root.children.Add(surf);
            var segs = SwimEval.ReconstructForTest(g, out _);

            // root clamps: scx=0.12, scy=0.12, scz=0.3 -> a=0.06,b=0.06,c=0.15
            Assert.That(segs[0].a, Is.EqualTo(0.06f).Within(1e-5f));
            Assert.That(segs[0].b, Is.EqualTo(0.06f).Within(1e-5f));
            Assert.That(segs[0].c, Is.EqualTo(0.15f).Within(1e-5f));
            // surface: ey = SurfaceThickness 0.1 -> b = 0.05; x clamps to 0.12 -> a=0.06; z clamps to 0.3 -> c=0.15
            Assert.That(segs[1].b, Is.EqualTo(0.05f).Within(1e-5f));
            Assert.That(segs[1].a, Is.EqualTo(0.06f).Within(1e-5f));
            Assert.That(segs[1].c, Is.EqualTo(0.15f).Within(1e-5f));
        }

        [Test]
        public void Tail_is_chosen_by_max_z_not_by_dfs_order()
        {
            // root with two children: childA reaches far +z, childB (built later) is near. Tail must be A.
            var g = new BodyGenome { swimFreq = 1f, swimWave = 1f };
            g.root = Seg(new Vector3(0.4f, 0.3f, 0.6f), 4f, Vector3.zero);
            var childA = Seg(new Vector3(0.3f, 0.25f, 0.5f), 4f, new Vector3(0f, 0f, 1.0f));
            var childB = Seg(new Vector3(0.3f, 0.25f, 0.5f), 4f, new Vector3(0f, 0f, 0.2f));
            g.root.children.Add(childA);   // DFS index 1, z = 1.0
            g.root.children.Add(childB);   // DFS index 2, z = 0.2
            var segs = SwimEval.ReconstructForTest(g, out int tail);
            Assert.AreEqual(3, segs.Length);
            Assert.AreEqual(1, tail, "trailing edge is the posterior-most (max +z) segment, not the last DFS node");
        }

        [Test]
        public void Mirror_doubles_the_mirrored_subtree()
        {
            var g = new BodyGenome { swimFreq = 1f, swimWave = 1f };
            g.root = Seg(new Vector3(0.4f, 0.3f, 0.6f), 4f, Vector3.zero);
            var fin = new PartGene { type = PartType.Surface, size = new Vector3(0.6f, 0.04f, 0.4f), density = 2f, attach = new Vector3(0.3f, 0f, 0.3f), mirror = true };
            g.root.children.Add(fin);
            var segs = SwimEval.ReconstructForTest(g, out _);
            // root + fin(side +1) + fin(side -1) = 3, and the mirror flips attach.x sign.
            Assert.AreEqual(3, segs.Length);
            Assert.That(segs[1].restPos.x, Is.GreaterThan(0f));
            Assert.That(segs[2].restPos.x, Is.LessThan(0f));
            Assert.That(segs[1].restPos.x, Is.EqualTo(-segs[2].restPos.x).Within(1e-5f));
        }

        [Test]
        public void Reconstruction_is_bit_identical_across_runs()
        {
            var g = AxialChain(1.3f, 0.9f);
            var a = SwimEval.ReconstructForTest(g, out int ta);
            var b = SwimEval.ReconstructForTest(g, out int tb);
            Assert.AreEqual(ta, tb);
            Assert.AreEqual(a.Length, b.Length);
            for (int i = 0; i < a.Length; i++)
            {
                Assert.AreEqual(a[i].restPos, b[i].restPos);     // exact (bit-identical) float equality
                Assert.AreEqual(a[i].restRot, b[i].restRot);
                Assert.AreEqual(a[i].maX, b[i].maX);
                Assert.AreEqual(a[i].maY, b[i].maY);
                Assert.AreEqual(a[i].maZ, b[i].maZ);
                Assert.AreEqual(a[i].volume, b[i].volume);
                Assert.AreEqual(a[i].mass, b[i].mass);
            }
        }

        [Test]
        public void LambK_sphere_is_half_on_every_axis()
        {
            SwimEval.LambKForTest(1f, 1f, 1f, out float kx, out float ky, out float kz);
            Assert.That(kx, Is.EqualTo(0.5f).Within(1e-3f));
            Assert.That(ky, Is.EqualTo(0.5f).Within(1e-3f));
            Assert.That(kz, Is.EqualTo(0.5f).Within(1e-3f));
        }

        [Test]
        public void LambK_prolate_matches_lamb_table_and_slender_limit()
        {
            // 2:1 prolate spheroid (a=b=1, c=2): Lamb's table -> transverse ~0.70, axial ~0.21.
            SwimEval.LambKForTest(1f, 1f, 2f, out float kx2, out float ky2, out float kz2);
            Assert.That(kx2, Is.EqualTo(0.704f).Within(0.02f));
            Assert.That(ky2, Is.EqualTo(0.704f).Within(0.02f));
            Assert.That(kz2, Is.EqualTo(0.210f).Within(0.02f));
            Assert.That(kz2, Is.LessThan(kx2), "axial added mass is far smaller than transverse for a slender body");

            // more slender (c=10): transverse -> ~1, axial -> ~0.
            SwimEval.LambKForTest(1f, 1f, 10f, out float kx10, out float ky10, out float kz10);
            Assert.That(kx10, Is.GreaterThan(0.9f));
            Assert.That(kz10, Is.LessThan(0.1f));
            Assert.That(kx10, Is.GreaterThan(kx2), "transverse k grows toward 1 as the body slims");
        }

        // =====================================================================================
        // TASK 2 -- the EBT trailing-edge force law (thrust + wake cost), no coherence penalty
        // =====================================================================================

        // Cycle-accurate mean of a per-step quantity over an integer number of gait cycles. Over whole
        // cycles the discrete mean of cos^2 / sin^2 is EXACTLY 0.5 and <cos*sin> is EXACTLY 0, so these
        // means equal the analytic cycle averages to floating-point precision.
        const int SamplesPerCycle = 720, Cycles = 8;

        [Test]
        public void Traveling_wave_thrust_matches_Lighthill_quarter_mt_a2_k2_c2_minus_U2()
        {
            float a = 0.04f, lambda = 0.6f, freq = 2f, mt = 2.0f;
            float k = 2f * Mathf.PI / lambda;
            float omega = 2f * Mathf.PI * freq;
            float c = omega / k;

            // several U < c, plus the feathering limit U -> c where thrust must vanish.
            float[] ratios = { 0f, 0.3f, 0.6f, 0.85f, 1.0f };
            foreach (float r in ratios)
            {
                float U = r * c;
                int S = SamplesPerCycle * Cycles;
                double dt = (2.0 * Mathf.PI / omega) / SamplesPerCycle;
                double sum = 0.0;
                for (int n = 0; n < S; n++)
                {
                    double phi = -omega * (n * dt);                  // kx - wt at the tail (x = 0)
                    float Vt = (float)(-a * omega * System.Math.Cos(phi));   // dh/dt
                    float s = (float)(a * k * System.Math.Cos(phi));         // dh/dx
                    sum += SwimEval.ReactiveThrust(mt, Vt, U, s);
                }
                float mean = (float)(sum / S);
                float expected = 0.25f * mt * a * a * k * k * (c * c - U * U);

                if (r >= 1.0f)
                    Assert.That(Mathf.Abs(mean), Is.LessThan(1e-4f), "U -> c: thrust feathers to zero");
                else
                {
                    Assert.That(expected, Is.GreaterThan(0f));
                    Assert.That(mean, Is.EqualTo(expected).Within(0.05f * expected),
                        $"U/c={r}: mean thrust must match 1/4 m_t a^2 k^2 (c^2-U^2)");
                }
            }
        }

        [Test]
        public void Flux_form_equals_reduced_Lighthill_form()
        {
            // The raw shed-momentum flux m_t(V_t W_t - 1/2 W_t^2) must equal 1/2 m_t (V_t^2 - U^2 s^2).
            (float mt, float Vt, float U, float s)[] cases =
            {
                (2f, 0.3f, 0.5f, 0.2f), (1.3f, -0.4f, 0.9f, -0.15f), (3f, 0.05f, 0.0f, 0.4f),
            };
            foreach (var (mt, Vt, U, s) in cases)
                Assert.That(SwimEval.ReactiveThrustFlux(mt, Vt, U, s),
                    Is.EqualTo(SwimEval.ReactiveThrust(mt, Vt, U, s)).Within(1e-5f));
        }

        [Test]
        public void Rigid_tail_produces_no_positive_thrust_L1()
        {
            // No lateral velocity AND straight tail (V_t = 0, s = 0) -> zero thrust.
            Assert.That(SwimEval.ReactiveThrust(2f, 0f, 0.8f, 0f), Is.EqualTo(0f).Within(1e-6f));
            // A steadily yawed but non-undulating tail (V_t = 0, s != 0) makes only induced DRAG (<= 0),
            // never positive thrust -- no undulation, no propulsion.
            float drag = SwimEval.ReactiveThrust(2f, 0f, 0.8f, 0.3f);
            Assert.That(drag, Is.LessThan(0f));
            Assert.That(drag, Is.EqualTo(-0.5f * 2f * 0.8f * 0.8f * 0.3f * 0.3f).Within(1e-6f));
        }

        [Test]
        public void Standing_wave_nets_zero_thrust_but_keeps_wake_cost_L2()
        {
            // Standing/incoherent gait: lateral velocity and slope are 90 deg out of phase
            // (V_t = Av cos, s = As sin), so <V_t * s> = 0 -- there is no traveling-wave coherence.
            float mt = 2f, Av = 0.3f, As = 0.2f;
            float omega = 2f * Mathf.PI * 1.5f;
            float Ustar = Av / As;             // operating speed where <V_t^2> = U^2 <s^2> -> net thrust 0
            int S = SamplesPerCycle * Cycles;
            double dt = (2.0 * Mathf.PI / omega) / SamplesPerCycle;

            double sumT = 0, sumWake = 0, sumWakeCoherent = 0;
            for (int n = 0; n < S; n++)
            {
                double ph = omega * (n * dt);
                float Vt = (float)(Av * System.Math.Cos(ph));
                float s = (float)(As * System.Math.Sin(ph));            // standing: 90 deg out of phase
                sumT += SwimEval.ReactiveThrust(mt, Vt, Ustar, s);
                sumWake += SwimEval.WakePower(mt, Ustar, SwimEval.Crossflow(Vt, Ustar, s));

                // a COHERENT traveling wave of the same amplitudes (V_t, s in phase, propulsive sign)
                // is feathered (W_t = 0) at this same speed -> essentially no wake cost.
                float VtC = (float)(-Av * System.Math.Cos(ph));
                float sC = (float)(As * System.Math.Cos(ph));
                sumWakeCoherent += SwimEval.WakePower(mt, Ustar, SwimEval.Crossflow(VtC, Ustar, sC));
            }
            float meanT = (float)(sumT / S);
            float meanWake = (float)(sumWake / S);
            float meanWakeCoherent = (float)(sumWakeCoherent / S);

            Assert.That(Mathf.Abs(meanT), Is.LessThan(1e-3f), "standing wave nets ~0 thrust at its operating speed (EMERGES)");
            Assert.That(meanWake, Is.GreaterThan(0.01f), "yet it keeps dumping KE into the wake -> COT -> infinity");
            Assert.That(meanWakeCoherent, Is.LessThan(0.05f * meanWake), "the coherent wave feathers (tiny wake) at the same point");
        }

        [Test]
        public void Energy_closes_exactly_P_in_equals_thrust_work_plus_wake()
        {
            // Instantaneous, exact: P_in = T_react*U + P_wake for arbitrary kinematics.
            (float mt, float Vt, float U, float s)[] cases =
            {
                (2f, 0.3f, 0.5f, 0.2f), (1.7f, -0.25f, 1.1f, 0.33f), (0.8f, 0.6f, 0.2f, -0.5f),
            };
            foreach (var (mt, Vt, U, s) in cases)
            {
                float Wt = SwimEval.Crossflow(Vt, U, s);
                float lhs = SwimEval.InputPower(mt, U, Vt, Wt);
                float rhs = SwimEval.ReactiveThrust(mt, Vt, U, s) * U + SwimEval.WakePower(mt, U, Wt);
                Assert.That(lhs, Is.EqualTo(rhs).Within(1e-5f), "P_in = T_react*U + P_wake (term-by-term)");
            }
        }

        // =====================================================================================
        // TASK 3 -- integrator + episode + Evaluate entry
        // =====================================================================================

        // A straight tapering axial undulator: tail-ward traveling wave (swimWave>0), increasing
        // amplitude toward the tail. Reaches a finite thrust=drag cruise.
        static BodyGenome Undulator()
        {
            var g = new BodyGenome { swimFreq = 1.5f, swimWave = 1.0f };
            g.root = Seg(new Vector3(0.5f, 0.30f, 0.70f), 4f, Vector3.zero);
            var s1 = Seg(new Vector3(0.40f, 0.28f, 0.60f), 4f, new Vector3(0f, 0f, 0.55f), jAmp: 15f);
            var s2 = Seg(new Vector3(0.30f, 0.22f, 0.50f), 4f, new Vector3(0f, 0f, 0.50f), jAmp: 25f);
            var s3 = Seg(new Vector3(0.20f, 0.16f, 0.45f), 4f, new Vector3(0f, 0f, 0.45f), jAmp: 35f);
            s2.children.Add(s3); s1.children.Add(s2); g.root.children.Add(s1);
            return g;
        }

        // An all-SPHERE undulator. Every part is a 0.3^3 box -> after the physics clamps a=b=c=0.15 (a sphere),
        // so each segment's added-mass tensor is ISOTROPIC (maX==maY==maZ, exact for a=b=c) and therefore
        // rotation-invariant: R*diag(m,m,m)*R^T = m*I. Hence the body's effective mass matrix
        // M_eff = (M_body + Sum m_a)*I is CONSTANT throughout the episode, which lets the L6 test compare the
        // integrator's forward-momentum gain against a CLOSED-FORM effective mass derived independently from
        // the segments -- a check a corrupted M_eff folding cannot satisfy.
        static BodyGenome SphereUndulator()
        {
            var g = new BodyGenome { swimFreq = 1.5f, swimWave = 1.0f };
            g.root = Seg(new Vector3(0.3f, 0.3f, 0.3f), 4f, Vector3.zero);
            var s1 = Seg(new Vector3(0.3f, 0.3f, 0.3f), 4f, new Vector3(0f, 0f, 0.4f), jAmp: 40f);
            var s2 = Seg(new Vector3(0.3f, 0.3f, 0.3f), 4f, new Vector3(0f, 0f, 0.4f), jAmp: 40f);
            s1.children.Add(s2); g.root.children.Add(s1);
            return g;
        }

        [Test]
        public void Undulating_body_momentum_ledger_closes_through_M_eff_L6()
        {
            // ---- SANITY (necessary, NOT sufficient): zero gait + zero drag => no streamwise force => exact
            // coast. SolveSym3(M_eff, 0) == 0 for ANY M_eff, so this passes even with a CORRUPTED added-mass
            // tensor -- it can only catch a gross integrator bug that injects momentum out of nothing. The
            // real M_eff validation is the ledger below.
            var rigid = new BodyGenome { swimFreq = 0f, swimWave = 0f };
            rigid.root = Seg(new Vector3(0.4f, 0.3f, 0.6f), 4f, Vector3.zero);
            var c1 = Seg(new Vector3(0.3f, 0.25f, 0.5f), 4f, new Vector3(0f, 0f, 0.5f));
            var c2 = Seg(new Vector3(0.25f, 0.2f, 0.45f), 4f, new Vector3(0f, 0f, 0.5f));
            c1.children.Add(c2); rigid.root.children.Add(c1);
            Vector3 v0 = new Vector3(0f, 0f, -0.5f);                 // head-ward, along the body axis
            Vector3 vEnd = SwimEval.CoastTest(rigid, v0, steps: 600); // 5 s
            Assert.That((vEnd - v0).magnitude, Is.LessThan(1e-4f),
                "zero-force coast: the integrator must inject no momentum (sanity; holds for ANY M_eff)");

            // ---- L6 PROPER: an ACTIVELY undulating all-sphere body with Cd=0. The trailing-edge reactive
            // thrust is the ONLY streamwise force, so each step M_eff*dv = T_react*fHat*Dt. The body's forward
            // momentum gain (folded through the TRUE M_eff) must equal the thrust impulse it was fed -- i.e.
            // the forward momentum shed rearward into the wake. This EXERCISES the added-mass folding.
            var g = SphereUndulator();
            SwimEval.MomentumLedger(g, steps: 600, out Vector3 vFinal, out Vector3 fHat, out float impulse);

            // Derive the TRUE effective mass INDEPENDENTLY from the reconstructed segments (NOT from the Sim).
            // Every part is a sphere, so M_eff = (M_body + Sum m_a)*I and the streamwise effective mass is
            // M_body + Sum maX. The asserts confirm the spheres really are isotropic (so the closed form is valid).
            var segs = SwimEval.ReconstructForTest(g, out _);
            float mBody = 0f, mAdded = 0f;
            foreach (var sp in segs)
            {
                Assert.That(sp.a, Is.EqualTo(sp.c).Within(1e-6f), "L6 body must be spheres (a==c) for the closed-form M_eff");
                Assert.That(sp.maX, Is.EqualTo(sp.maZ).Within(1e-6f), "sphere added mass must be isotropic (maX==maZ)");
                mBody += sp.mass;
                mAdded += sp.maX;
            }
            float mEff = mBody * 250f + mAdded;   // KgPerSimMass=250: production scales STRUCTURAL mass to SI kg (M_eff SI fix 2026-07-02, SwimEval.cs:643) to match the already-SI added-mass tensor; added mass unscaled

            // The body actually sheds momentum (guards against a degenerate 0 == 0 pass -- the exact defect
            // the old, force-free L6 had).
            Assert.That(Mathf.Abs(impulse), Is.GreaterThan(1e-3f),
                "active undulation must produce a nonzero thrust impulse (else the ledger is vacuous)");

            // THE CHECK: forward momentum the body gained, folded through the INDEPENDENT M_eff, must equal the
            // thrust impulse it was fed. vFinal is produced by the PRODUCTION M_eff folding; mEff here is
            // recomputed from the segments. A wrong M_eff (dropped/extra/mis-rotated/mis-signed/mis-normalised
            // added mass) makes vFinal inconsistent with `impulse` and FAILS this assertion -- which the old
            // force-free L6 could never do.
            float bodyForwardMomentum = Vector3.Dot(vFinal, fHat) * mEff;
            Assert.That(bodyForwardMomentum, Is.EqualTo(impulse).Within(1e-3f * Mathf.Abs(impulse) + 1e-6f),
                "(vFinal . fHat)*M_eff must equal Sum(T_react*Dt): forward momentum conserved against the wake");
        }

        [Test]
        public void Undulator_reaches_finite_positive_cruise_with_cost_and_gamma()
        {
            var perf = SwimEval.Evaluate(Undulator());

            Assert.That(perf.cruiseSpeed, Is.GreaterThan(0f), "a coherent undulator self-propels forward");
            Assert.That(perf.cruiseSpeed, Is.LessThan(50f).And.GreaterThan(0f));
            Assert.IsFalse(float.IsNaN(perf.cruiseSpeed) || float.IsInfinity(perf.cruiseSpeed));
            Assert.That(perf.costOfTransport, Is.GreaterThan(0f), "self-propulsion costs energy");
            Assert.IsFalse(float.IsNaN(perf.costOfTransport) || float.IsInfinity(perf.costOfTransport));
            Assert.That(perf.reactiveRatio, Is.GreaterThan(0f).And.LessThanOrEqualTo(1f), "Gamma is a reported fraction");
        }

        [Test]
        public void Evaluate_is_bit_identical_across_calls()
        {
            var g = Undulator();
            var a = SwimEval.Evaluate(g);
            var b = SwimEval.Evaluate(g);
            Assert.AreEqual(a.cruiseSpeed, b.cruiseSpeed);          // exact (bit-identical) determinism
            Assert.AreEqual(a.costOfTransport, b.costOfTransport);
            Assert.AreEqual(a.reactiveRatio, b.reactiveRatio);
        }

        [Test]
        public void Evaluate_is_performance_bounded()
        {
            var g = Undulator();
            SwimEval.Evaluate(g);                                   // warm (JIT) -- exclude from timing
            var sw = Stopwatch.StartNew();
            SwimEval.Evaluate(g);
            sw.Stop();
            Assert.That(sw.Elapsed.TotalMilliseconds, Is.LessThan(50.0),
                $"one Evaluate (O(parts*steps)) took {sw.Elapsed.TotalMilliseconds:F2} ms");
        }

        // =====================================================================================
        // EFFICIENCY GUARD -- the permanent lock on the lateral-form-drag double-count.
        //
        // Before the fix, SwimEval charged bluff-body BROADSIDE form drag (Cd=1.0) on every undulating
        // segment's lateral tail-wag velocity (2-5 m/s, far above the ~0.4 m/s cruise). That re-counted the
        // EBT reactive / added-mass lateral momentum (already in m_t / pWake / tReact) AND blew up as
        // v_lateral^2, inflating mechanical power by ~10^5-10^6x (P_mech ~ 250 kW for a body whose real
        // mechanical cruise power is single-digit-to-tens of watts) -> implied Froude efficiency ~1e-5.
        //
        // The fix keeps ONLY the axial (streamwise) friction. This test asserts that a representative
        // coherent cruiser's implied efficiency and SI cost-of-transport land back in physical bands. It is
        // SCALE-sensitive on cruise (CoT ~ cruise^2, and cruise is set by the new thrust=axial-drag balance),
        // so the efficiency band is the tight, scale-INVARIANT lock; the CoT band is generous-but-bug-
        // -excluding (the pre-fix over-scale put SI CoT at ~10^3, excluded here by >500x).
        // =====================================================================================
        [Test]
        public void Coherent_cruise_has_physical_efficiency_and_cost_EFFICIENCY_GUARD()
        {
            var d = SwimEval.EvaluateDiag(Undulator());

            Assert.That(d.cruiseSpeed, Is.GreaterThan(0f), "the coherent undulator self-propels forward");
            Assert.That(d.mechWork, Is.GreaterThan(0f), "self-propulsion dissipates energy (wake + axial friction)");
            Assert.That(d.measureTime, Is.GreaterThan(0f));

            // Implied Froude efficiency eta = P_useful / P_mech.
            //   P_useful = <forward drag force> * U     (the power that actually overcomes drag at cruise)
            //   P_mech   = (pWake + axial wDrag) / time (the total mechanical power the body injects)
            // wDrag >= P_useful always (it also dissipates the wag motion) so eta < 1 by construction; the
            // pre-fix double-count drove P_mech ~10^5x too high -> eta ~1e-5. Physical swimmers: ~[0.1, 0.8].
            float pUseful = (d.dragImpulse / d.measureTime) * d.cruiseSpeed;
            float pMech = d.mechWork / d.measureTime;
            float eta = pUseful / pMech;
            Assert.That(eta, Is.GreaterThanOrEqualTo(0.1f).And.LessThanOrEqualTo(0.8f),
                $"implied Froude efficiency must be physical [0.1,0.8] (pre-fix bug gives ~1e-5); got {eta:F4}");

            // Mechanical cost-of-transport in SI J/(kg*m). SwimPerf.costOfTransport is ~250x the SI value
            // because mBody carries the ABSTRACT density gene (KgPerSimMass = 1000/4 = 250); that 250x cancels
            // inside COT*mBody (= real SI Joules), so SI CoT = COT_eval / 250 (see SwimPerf doc). The physical
            // mechanical CoT for swimmers is ~0.1-1 J/(kg*m) at gentle cruise, rising with speed (CoT ~ cruise^2).
            // The eta band ABOVE is the tight, scale-INVARIANT physical lock; THIS ceiling is a generous gross-
            // over-scale excluder (NOT a tight physical assertion). Post-fix the body cruises faster than the
            // pre-fix over-drag regime, so SI CoT lands ~2.3 here -- physical (eta passes); the 5.0 ceiling still
            // excludes the pre-fix ~10^3 over-scale by >150x.
            float cotSI = d.costOfTransport / 250f;
            Assert.That(cotSI, Is.GreaterThanOrEqualTo(0.005f).And.LessThanOrEqualTo(5.0f),
                $"SI mechanical cost-of-transport must be physical (pre-fix over-scale ~10^3, excluded by >150x); got {cotSI:F4} J/(kg*m)");
        }

        // =====================================================================================
        // TASK 18 -- latent morphology heuristics (byte-neutral at each gain=0 default)
        // =====================================================================================

        [Test]
        public void Task18a_streamline_fineness_identity_at_gain0_and_Ucurve_at_gain1()
        {
            // (a) gain 0 reproduces today's monotone Lerp(0.7,1.3) over fineness [1.5,8] EXACTLY.
            foreach (float f in new[] { 1f, 2f, 4.5f, 6f, 8f, 12f })
            {
                float monotone = Mathf.Lerp(0.7f, 1.3f, Mathf.InverseLerp(1.5f, 8f, f));
                Assert.That(BodyGenome.StreamlineFineness(f, 0f), Is.EqualTo(monotone).Within(1e-6f),
                    $"gain 0 must reproduce the monotone streamline exactly (f={f})");
            }
            Assert.That(BodyGenome.fineUcurveGain, Is.EqualTo(0f), "the shipped default knob must be byte-neutral");

            // (b) gain 1 is a U-curve PEAKED at ~4.5: the optimum beats BOTH a stubbier and a much slenderer body,
            // inverting the monotone verdict (which rated fineness 12 highest).
            float atOpt = BodyGenome.StreamlineFineness(4.5f, 1f);
            float atStubby = BodyGenome.StreamlineFineness(1.5f, 1f);
            float atSlender = BodyGenome.StreamlineFineness(12f, 1f);
            Assert.That(atOpt, Is.GreaterThan(atStubby), "U-curve peaks above the stubby end");
            Assert.That(atOpt, Is.GreaterThan(atSlender), "U-curve peaks above the over-slender end (monotone did the opposite)");
        }

        [Test]
        public void Task18b_agility_fineness_identity_at_gain0_and_inverted_sign_at_gain1()
        {
            // (a) gain 0 -> the blended factor IS the streamline factor (byte-identical).
            Assert.That(OceanColony.AgilityFinenessFactor(0.9f, 5f, 0f), Is.EqualTo(0.9f).Within(1e-6f));

            // (b) gain 1 -> agility DECREASES with fineness (slender = sluggish), the OPPOSITE sign to swim-speed's
            // streamline response -- proving speed and agility use split fineness responses.
            float agilStubby = OceanColony.AgilityFinenessFactor(0.9f, 1.5f, 1f);
            float agilSlender = OceanColony.AgilityFinenessFactor(0.9f, 8f, 1f);
            Assert.That(agilStubby, Is.GreaterThan(agilSlender), "agility must fall as fineness rises at gain 1");

            // swim-speed streamline RISES from fineness 1.5->8 while agility FALLS -> opposite signs (the split).
            float speedStubby = BodyGenome.StreamlineFineness(1.5f, 0f);
            float speedSlender = BodyGenome.StreamlineFineness(8f, 0f);
            Assert.That(speedSlender, Is.GreaterThan(speedStubby), "swim-speed streamline rises with fineness");
        }

        [Test]
        public void Task18d_segment_ellipsoid_mass_identity_at_gain0_and_pi6_at_gain1()
        {
            float box = 2.5f;
            Assert.That(SwimEval.SegmentMass(box, 0f), Is.EqualTo(box).Within(1e-6f), "gain 0 == box mass (byte-identical)");
            Assert.That(SwimEval.SegmentMass(box, 1f), Is.EqualTo(box * Mathf.PI / 6f).Within(1e-5f), "gain 1 == (pi/6) ellipsoid mass");
            Assert.That(SwimEval.ellipMassGain, Is.EqualTo(0f), "shipped default byte-neutral");
        }

        [Test]
        public void Task18d_body_radius_identity_at_gain0_and_geometry_at_gain1()
        {
            float mBody = 0.5f, girth = 0.3f, length = 2.4f;   // slender body
            float cube = 0.5f * Mathf.Pow(mBody, 1f / 3f);
            Assert.That(OceanColony.BodyRadiusOf(mBody, girth, length, 0f), Is.EqualTo(cube).Within(1e-6f),
                "gain 0 == today's unit-density-cube half-side (byte-identical)");

            float geom = 0.5f * Mathf.Pow(girth * girth * length, 1f / 3f);
            Assert.That(OceanColony.BodyRadiusOf(mBody, girth, length, 1f), Is.EqualTo(geom).Within(1e-6f),
                "gain 1 == spheroid equivalent-sphere radius from girth+length");
            Assert.That(geom, Is.Not.EqualTo(cube).Within(1e-3f), "a slender body's geometry radius differs from the cube estimate -- the mis-sizing the fix targets");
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
