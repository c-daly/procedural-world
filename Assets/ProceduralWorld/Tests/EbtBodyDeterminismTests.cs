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

        // ---------- comparers ----------
        static System.Collections.Generic.IEqualityComparer<Vector3> Vec() => new VecCmp();
        sealed class VecCmp : System.Collections.Generic.IEqualityComparer<Vector3>
        {
            public bool Equals(Vector3 x, Vector3 y) => (x - y).sqrMagnitude < 1e-8f;
            public int GetHashCode(Vector3 v) => 0;
        }
    }
}
