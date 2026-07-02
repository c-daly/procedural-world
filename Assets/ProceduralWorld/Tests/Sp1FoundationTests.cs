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

        // Passive filter-intake (Wave 2): inert at gain 0 (economy safety), proportional above it, and
        // mouth/travel-free by signature (no such args). Conservation/depletion is in the FarTick block (live-verified).
        [Test]
        public void FilterIntake_InertAtZeroGain_ProportionalAbove()
        {
            // Inert default: gain 0 => exactly 0 (the guarded FarTick block won't fire -> byte-identical economy).
            Assert.AreEqual(0f, OceanColony.FilterIntake(density: 5f, propArea: 2f, filterGain: 0f, dt: 0.02f));
            // Proportional to density * propArea * gain * dt; no mouth/travel args exist -> gape/travel-independent.
            float a = OceanColony.FilterIntake(density: 4f, propArea: 2f, filterGain: 0.5f, dt: 0.02f);
            Assert.That(a, Is.EqualTo(4f * 2f * 0.5f * 0.02f).Within(1e-6f));
            // Linear in propArea (the filter-area term).
            Assert.That(OceanColony.FilterIntake(4f, 4f, 0.5f, 0.02f), Is.EqualTo(2f * a).Within(1e-6f));
            // Empty/negative density yields no intake (clamped).
            Assert.AreEqual(0f, OceanColony.FilterIntake(density: -3f, propArea: 2f, filterGain: 0.5f, dt: 0.02f));
        }

        // W3 Task 1: MakeBody reconstructs a live per-creature Sim from the genome, RNG-free (same reconstruction the
        // factory uses). This is the per-Ent physics the fixed-step loop (Task 2) will drive.
        [Test]
        public void MakeBody_ReconstructsLiveSim_FromGenome()
        {
            var go = new GameObject("colony");
            var c = go.AddComponent<OceanColony>();
            var g = new BodyGenome { swimFreq = 2f, swimWave = 1f };
            g.root = new PartGene { type = PartType.Segment, size = new Vector3(0.5f, 0.35f, 0.7f), density = 4f, attach = Vector3.zero };
            var e = new Ent { id = 1, genome = g, pos = new Vector3(0f, -50f, 0f) };
            var sim = c.MakeBody(e);
            Assert.IsNotNull(sim, "a valid genome must reconstruct a live Sim (RNG-free)");
            Object.DestroyImmediate(go);
        }
    }
}
