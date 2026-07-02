using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace ProceduralWorld.Life.Tests
{
    class FakeAvatar : IAvatar
    {
        public bool Destroyed;
        public Vector3 center, lastHeading, lastWaterVel;
        public bool IsAlive => !Destroyed;
        public Vector3 Center => center;
        public void ClampBelowSurface(float seaY) { }
        public Vector3 DesiredHeading { set => lastHeading = value; }
        public Vector3 WaterVel { set => lastWaterVel = value; }
        public int ticks;
        public void Tick(float fixedDt) { ticks++; }
        public void SyncRender() { }
        public void SetHighlight(float v) { }
    }
    class FakeFactory : IAvatarFactory
    {
        public int made, destroyed;
        public readonly List<FakeAvatar> live = new();
        public IAvatar Make(Ent e) { made++; var a = new FakeAvatar { center = e.pos }; live.Add(a); return a; }
        public void Destroy(IAvatar a) { destroyed++; ((FakeAvatar)a).Destroyed = true; live.Remove((FakeAvatar)a); }
    }
    class FakeHost : IAvatarHost
    {
        public Vector3 FoodHeading(Ent e) => Vector3.forward;
        public Vector3 FoodHeadingFixed(Ent e) => Vector3.forward;
        public Vector3 CurrentVel(Vector3 pos) => Vector3.zero;
        public float SeaY => 100f;
    }

    public class ColonyAvatarsSyncTests
    {
        static Ent At(int id, Vector3 p) => new Ent { id = id, pos = p, genome = null, eff = new float[1] };

        [Test]
        public void Adds_within_nearRadius_and_culls_out_of_range()
        {
            var f = new FakeFactory();
            var av = new ColonyAvatars(null, new FakeHost(), f);
            var inR  = At(1, new Vector3(0, 0, 5));     // inside addR (nearRadius=10)
            var farR = At(2, new Vector3(0, 0, 50));    // outside keepR (1.15x)
            var pop = new List<Ent> { inR, farR };

            av.Sync(pop, Vector3.zero, 10f, 8, null);
            Assert.AreEqual(1, f.made);                 // only the in-range entity gets a body
            Assert.IsTrue(av.Has(1)); Assert.IsFalse(av.Has(2));

            inR.pos = new Vector3(0, 0, 14f);           // drifts past keepR (11.5) -> culls
            av.Sync(pop, Vector3.zero, 10f, 8, null);
            Assert.AreEqual(1, f.destroyed);
            Assert.IsFalse(av.Has(1));
        }

        [Test]
        public void Hysteresis_keeps_body_between_addR_and_keepR()
        {
            var f = new FakeFactory();
            var av = new ColonyAvatars(null, new FakeHost(), f);
            var e = At(1, new Vector3(0, 0, 5));
            var pop = new List<Ent> { e };
            av.Sync(pop, Vector3.zero, 10f, 8, null);   // added inside addR
            e.pos = new Vector3(0, 0, 10.8f);           // between addR(10) and keepR(11.5)
            av.Sync(pop, Vector3.zero, 10f, 8, null);
            Assert.AreEqual(0, f.destroyed);            // kept by hysteresis (no churn at the view edge)
            Assert.IsTrue(av.Has(1));
        }

        [Test]
        public void MaxAvatars_cap_is_respected()
        {
            var f = new FakeFactory();
            var av = new ColonyAvatars(null, new FakeHost(), f);
            var pop = new List<Ent>();
            for (int i = 0; i < 20; i++) pop.Add(At(i, new Vector3(0, 0, i * 0.1f)));
            av.Sync(pop, Vector3.zero, 10f, 5, null);
            Assert.LessOrEqual(av.Count, 5);
        }

        [Test]
        public void Pos_written_back_from_avatar_center_then_orphan_culled()
        {
            var f = new FakeFactory();
            var av = new ColonyAvatars(null, new FakeHost(), f);
            var e = At(1, new Vector3(0, 0, 5));
            var pop = new List<Ent> { e };
            av.Sync(pop, Vector3.zero, 10f, 8, null);
            f.live[0].center = new Vector3(1, 2, 3);    // "physics" moved the body
            av.Sync(pop, Vector3.zero, 10f, 8, null);
            Assert.AreEqual(new Vector3(1, 2, 3), e.pos); // e.pos write-back from a.Center
            pop.Clear();                                  // entity died / removed from population
            av.Sync(pop, Vector3.zero, 10f, 8, null);
            Assert.AreEqual(1, f.destroyed);              // orphan reaped
        }
    }
}
