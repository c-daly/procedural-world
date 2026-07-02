using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace ProceduralWorld.Life.Tests
{
    // Task 1 (tick seam, inert): verifies IAvatar.Tick + ColonyAvatars.FixedTick exist and are TRUE no-ops.
    // Reuses the avatar fakes from ColonyAvatarsSyncTests (same assembly/namespace): FakeFactory, FakeAvatar.
    // FakeAvatar is NOT a SwimmerAvatar, so it is the strongest available stand-in for a future EBT body:
    // if FixedTick drove ANY non-Swimmer avatar or drew ANY navigation, these would fail.
    public class ColonyAvatarsFixedTickTests
    {
        static Ent At(int id, Vector3 p) => new Ent { id = id, pos = p, genome = null, eff = new float[1] };

        // Counts navigation draws so a test can assert FixedTick pulls NOTHING from the host (no navRng path).
        class CountingHost : IAvatarHost
        {
            public int foodHeadingCalls, foodHeadingFixedCalls, currentVelCalls;
            public Vector3 FoodHeading(Ent e) { foodHeadingCalls++; return Vector3.forward; }
            public Vector3 FoodHeadingFixed(Ent e) { foodHeadingFixedCalls++; return Vector3.forward; }
            public Vector3 CurrentVel(Vector3 pos) { currentVelCalls++; return Vector3.zero; }
            public float SeaY => 100f;
        }

        [Test]
        public void FixedTick_WithNoAvatars_DoesNotThrow_AndDrivesNothing()
        {
            var host = new CountingHost();
            var f = new FakeFactory();
            var av = new ColonyAvatars(null, host, f);
            var pop = new List<Ent> { At(1, new Vector3(0, 0, 5)), At(2, new Vector3(0, 0, 8)) };

            // No Sync() has run -> zero near-field avatars (this is the maxAvatars=0 shape).
            Assert.AreEqual(0, av.Count);
            Assert.DoesNotThrow(() => av.FixedTick(pop, 1f / 60f));

            Assert.AreEqual(0, av.Count);                 // no bodies created
            Assert.AreEqual(0, f.made);                   // factory untouched
            Assert.AreEqual(0, f.destroyed);
            Assert.AreEqual(0, host.foodHeadingCalls);    // drew NO navigation (no navRng path)
            Assert.AreEqual(0, host.currentVelCalls);
        }

        [Test]
        public void FixedTick_DrivesEbtBodies_OnTheFixedStep_UsingFixedHeading()
        {
            var host = new CountingHost();
            var f = new FakeFactory();
            var av = new ColonyAvatars(null, host, f);
            var pop = new List<Ent> { At(1, new Vector3(0, 0, 2)), At(2, new Vector3(0, 0, 3)) };

            av.Sync(pop, Vector3.zero, 10f, 8, null);     // create fake (non-Swimmer) near-field bodies
            Assert.AreEqual(2, av.Count);
            host.foodHeadingCalls = 0; host.foodHeadingFixedCalls = 0; host.currentVelCalls = 0;
            foreach (var a in f.live) a.ticks = 0;

            av.FixedTick(pop, 1f / 60f);

            // Each non-Swimmer body is advanced ONCE and latched from the FIXED-STEP heading (dedicated ebtNavRng),
            // never the shared Update-path FoodHeading.
            foreach (var a in f.live) Assert.AreEqual(1, a.ticks, "FixedTick advances each non-Swimmer body once");
            Assert.AreEqual(2, host.foodHeadingFixedCalls, "FixedTick draws the FIXED-STEP heading once per EBT body");
            Assert.AreEqual(0, host.foodHeadingCalls, "FixedTick must NOT draw the shared (Update-path) FoodHeading");
            Assert.AreEqual(2, host.currentVelCalls, "FixedTick latches the current once per EBT body");
        }

        [Test]
        public void SwimmerAvatar_Tick_IsNoOp()
        {
            // A null Swimmer is fine: Tick() is an empty body, so it must neither touch _sw nor advance Center.
            var sw = new SwimmerAvatar(null);
            var before = sw.Center;
            Assert.DoesNotThrow(() => sw.Tick(1f / 60f));
            Assert.AreEqual(before, sw.Center);   // observably advanced nothing
        }
    }
}
