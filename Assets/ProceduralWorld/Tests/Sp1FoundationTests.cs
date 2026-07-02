using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace ProceduralWorld.Life.Tests
{
    // SP1 Wave 1 (embodiment foundation): config knobs + embody-everyone coverage + always-on analytics toggle.
    // EditMode-only, no play mode. The smallWorld tuple is applied in OceanColony.Start (not exercised here) so
    // these read defaults; the flag-off golden safety is a USER-RUN step in the plan.
    public class Sp1FoundationTests
    {
        [Test]
        public void SmallWorld_DefaultsOff_FieldRes256()
        {
            var go = new GameObject("colony");
            var c = go.AddComponent<OceanColony>();
            Assert.IsFalse(c.smallWorld, "smallWorld must default OFF so the legacy golden stays valid");
            Assert.AreEqual(256, c.fieldRes, "fieldRes must default to the legacy 256 grid");
            Object.DestroyImmediate(go);
        }

        // Embody-everyone (Task 2): with a world-spanning nearRadius and maxAvatars > pop, EVERY creature gets an
        // avatar -> the far Move fork (OceanColony `if (!_avatars.Has(c.id)) Move(...)`) short-circuits for all.
        // Reuses the FakeFactory/FakeHost fakes from ColonyAvatarsSyncTests (same test namespace). A regression
        // lock on the config-driven embody-everyone behavior (no ColonyAvatars code change).
        [Test]
        public void EmbodyEveryone_AllPopHasAvatar_WhenRadiusSpansWorld()
        {
            var f = new FakeFactory();
            var av = new ColonyAvatars(null, new FakeHost(), f);
            var pop = new List<Ent>();
            for (int i = 0; i < 20; i++)
                pop.Add(new Ent { id = i, pos = new Vector3(i * 500f, -50f, i * 500f), genome = null, eff = new float[1] });

            av.Sync(pop, Vector3.zero, nearRadius: 1_000_000f, maxAvatars: 4000, plankton: null);

            Assert.AreEqual(20, av.Count, "every creature within a world-spanning nearRadius must be embodied");
            foreach (var e in pop) Assert.IsTrue(av.Has(e.id), $"creature {e.id} not embodied");
        }

        // Always-on analytics (Task 3): an INDEPENDENT toggle (default OFF, not implied by smallWorld) that ungates
        // the O(N) analytics scan so all F3 tabs accumulate from play start. Byte-neutral; live-flippable.
        [Test]
        public void AlwaysScanAnalytics_IsIndependentToggle_DefaultOff()
        {
            var go = new GameObject("colony");
            var c = go.AddComponent<OceanColony>();
            Assert.IsFalse(c.alwaysScanAnalytics, "always-scan must default OFF (O(N) scan stays gated at full scale)");
            c.smallWorld = true;
            Assert.IsFalse(c.alwaysScanAnalytics, "always-scan is an INDEPENDENT toggle, not implied by smallWorld");
            c.alwaysScanAnalytics = true;   // user flips it (inspector / set_property / key-bind)
            Assert.IsTrue(c.alwaysScanAnalytics);
            Object.DestroyImmediate(go);
        }
    }
}
