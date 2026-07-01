using NUnit.Framework;
using UnityEngine;

namespace ProceduralWorld.Life.Tests
{
    // Task 5: the IAvatar wrappers -- SteerableEbtBody + EbtAvatarFactory. Fakes only, NO GameObjects/PhysX.
    // The underlying physics (SwimEval.Sim live surface) is covered by EbtBodyDeterminismTests; here we assert
    // the WRAPPER contract: Make seeds the COM at the Ent's pos with no navigation draw, Tick advances the body
    // deterministically (accumulator substeps), water transport carries the COM, ClampBelowSurface bounds depth,
    // and Destroy flips IsAlive. Spec §7.
    public class SteerableEbtBodyTests
    {
        static PartGene Seg(Vector3 size, float density, Vector3 attach, float jAmp = 0f)
            => new PartGene { type = PartType.Segment, size = size, density = density, attach = attach, orient = Vector3.zero, mirror = false, jAmp = jAmp };

        // The same forward-swimming undulator used by EbtBodyDeterminismTests (real cruise + emergent yaw).
        static BodyGenome Swimmer()
        {
            var g = new BodyGenome { swimFreq = 2f, swimWave = 1f };
            g.root = Seg(new Vector3(0.5f, 0.35f, 0.7f), 4f, Vector3.zero);
            var s1 = Seg(new Vector3(0.4f, 0.30f, 0.6f), 4f, new Vector3(0f, 0f, 0.55f), jAmp: 15f);
            var s2 = Seg(new Vector3(0.3f, 0.25f, 0.5f), 4f, new Vector3(0f, 0f, 0.50f), jAmp: 25f);
            var s3 = Seg(new Vector3(0.2f, 0.20f, 0.4f), 4f, new Vector3(0f, 0f, 0.45f), jAmp: 35f);
            s2.children.Add(s3); s1.children.Add(s2); g.root.children.Add(s1);
            return g;
        }

        static Ent MakeEnt(Vector3 pos) => new Ent { id = 1, pos = pos, genome = Swimmer(), eff = new float[1] };

        const float FixedDt = 0.02f;   // the project's Time.fixedDeltaTime (50 Hz); does NOT divide Dt=1/120

        [Test]
        public void EbtAvatarFactory_Make_SeedsComAtEntPos_AndIsAlive()
        {
            var body = new EbtAvatarFactory().Make(MakeEnt(new Vector3(5f, -3f, 7f)));
            Assert.IsInstanceOf<SteerableEbtBody>(body, "factory makes a SteerableEbtBody (not a SwimmerAvatar)");
            Assert.IsTrue(body.IsAlive);
            Assert.That((body.Center - new Vector3(5f, -3f, 7f)).sqrMagnitude, Is.LessThan(1e-6f),
                "the COM is seeded exactly at the Ent's pos (COM-direct)");
        }

        [Test]
        public void SteerableEbtBody_Tick_AdvancesTheCom_Deterministically()
        {
            var a = new EbtAvatarFactory().Make(MakeEnt(Vector3.zero));
            var b = new EbtAvatarFactory().Make(MakeEnt(Vector3.zero));
            a.DesiredHeading = Vector3.forward; a.WaterVel = Vector3.zero;
            b.DesiredHeading = Vector3.forward; b.WaterVel = Vector3.zero;

            Vector3 before = a.Center;
            for (int t = 0; t < 60; t++) { a.Tick(FixedDt); b.Tick(FixedDt); }

            Assert.That((a.Center - before).sqrMagnitude, Is.GreaterThan(1e-4f), "Tick advances the COM (the body swims)");
            Assert.That(Mathf.Abs(a.Center.y - before.y), Is.LessThan(1e-5f), "no vertical DOF in 2a: COM.y is unchanged");
            // Two independent bodies, identical fixedDt sequence => bit-identical accumulator + trajectory.
            Assert.That(a.Center.x, Is.EqualTo(b.Center.x), "deterministic across bodies (x)");
            Assert.That(a.Center.z, Is.EqualTo(b.Center.z), "deterministic across bodies (z)");
        }

        [Test]
        public void SteerableEbtBody_WaterVel_CarriesTheCom_AsTransport()
        {
            var body = new EbtAvatarFactory().Make(MakeEnt(Vector3.zero));
            body.DesiredHeading = Vector3.forward;
            body.WaterVel = new Vector3(1f, 0f, 0f);          // steady +X current
            for (int t = 0; t < 60; t++) body.Tick(FixedDt);
            // ~60*0.02 s of transport at 1 u/s => ~1.2 u of passive +X drift on top of the +Z swim.
            Assert.That(body.Center.x, Is.GreaterThan(0.5f), "the +X current carries the COM in +X (passive transport)");
        }

        [Test]
        public void SteerableEbtBody_ClampBelowSurface_PushesComUnderTheSurface()
        {
            var body = new EbtAvatarFactory().Make(MakeEnt(new Vector3(0f, 50f, 0f)));   // spawned above seaY=10
            body.ClampBelowSurface(10f);
            Assert.That(body.Center.y, Is.LessThanOrEqualTo(10f - 1.5f + 1e-4f), "clamped to just below the surface");
        }

        [Test]
        public void EbtAvatarFactory_Destroy_FlipsIsAlive()
        {
            var f = new EbtAvatarFactory();
            var body = f.Make(MakeEnt(Vector3.zero));
            Assert.IsTrue(body.IsAlive);
            f.Destroy(body);
            Assert.IsFalse(body.IsAlive, "Destroy flips IsAlive (no GameObject to tear down)");
        }
    }
}
