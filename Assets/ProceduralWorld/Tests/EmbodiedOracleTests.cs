using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ProceduralWorld.Life.Tests
{
    // SP1 W3b: the EMBODIED reproducibility gate. Two PlayMode tests that require the smallWorld=true environment
    // (fieldRes=128 -- latched in Start(); a scene serialized smallWorld=false fails LOUDLY, mirroring the D=39
    // golden which requires the legacy env). Because smallWorld is a Start()-time latch, run these with the scene's
    // OceanColony.smallWorld = TRUE (and the D=39 golden with it FALSE).
    public class EmbodiedOracleTests
    {
        const int Ticks = 900;        // fixed-updates past CurrentsReady before checksumming -- deterministic tick count
        const uint EXPECTED = 0x0EE1BC97u;   // re-baselined 2026-07-02 (=249674903) after the gait-amplitude FLOOR REMOVAL
                                             // (SwimEval ampDeg = clamp(jAmp,0,58); was clamp(jAmp+20,32,58)): the gentler
                                             // default gait changed the embodied trajectory BY DESIGN. Prior baseline: 0x53727248.

        static OceanColony EnsureColony()
        {
            var colony = Object.FindFirstObjectByType<OceanColony>();
            Assert.IsNotNull(colony, "SampleScene must contain an OceanColony.");
            Assert.AreEqual(1, Object.FindObjectsByType<OceanColony>(FindObjectsSortMode.None).Length,
                "Exactly one OceanColony must run.");
            Assert.AreEqual(20260621, colony.seed, "Embodied oracle is pinned to seed 20260621.");
            Assert.AreEqual(128, colony.fieldRes,
                "This EMBODIED oracle needs smallWorld=true (Start() latches fieldRes=128). Set smallWorld=true in the " +
                "scene, then reload/replay from a FRESH Start() before running this test.");
            colony.filterGain = 0f;
            return colony;
        }

        static IEnumerator Advance(OceanColony colony)
        {
            while (!colony.CurrentsReady) yield return new WaitForFixedUpdate();
            for (int t = 0; t < Ticks; t++) yield return new WaitForFixedUpdate();
        }

        [UnityTest]
        public IEnumerator Embodied_oracle_is_reproducible_at_seed_20260621()
        {
            Time.fixedDeltaTime = 0.02f;
            if (Object.FindFirstObjectByType<OceanColony>() == null)
                yield return SceneManager.LoadSceneAsync("SampleScene", LoadSceneMode.Single);
            var colony = EnsureColony();
            yield return Advance(colony);
            uint hash = colony.EmbodiedChecksum();
            if (EXPECTED == 0u)
            {
                Debug.Log($"[EMBHASH] embodied oracle not seeded -- set EXPECTED = 0x{hash:X8}u;");
                Assert.Ignore($"embodied oracle not yet seeded -- set EXPECTED = 0x{hash:X8}u; (also in the [EMBHASH] log).");
            }
            Assert.AreEqual(EXPECTED, hash, "embodied full-precision checksum diverged from the committed oracle.");
        }

        // Framerate independence: run the SAME seed at two Update cadences (captureDeltaTime forces the
        // Update:FixedUpdate ratio) -> identical checksum, since the sim is fixed-step-only after the split. The old
        // maxAvatars=0 golden structurally cannot test this. (Confirmatory: the controller already showed two-run
        // bit-identical census across the editor's natural framerate variation.)
        [UnityTest]
        public IEnumerator Embodied_run_is_update_cadence_independent()
        {
            uint a = 0u, b = 0u;
            yield return CaptureAt(1f / 60f, h => a = h);
            yield return CaptureAt(1f / 20f, h => b = h);
            Time.captureDeltaTime = 0f;   // release the forced cadence
            Assert.AreEqual(a, b,
                $"embodied checksum diverged between Update cadences (60fps=0x{a:X8}, 20fps=0x{b:X8}) -> the run is coupled to Update timing.");
        }

        static IEnumerator CaptureAt(float captureDt, System.Action<uint> sink)
        {
            Time.fixedDeltaTime = 0.02f;
            yield return SceneManager.LoadSceneAsync("SampleScene", LoadSceneMode.Single);   // fresh Start each run
            var colony = EnsureColony();
            Time.captureDeltaTime = captureDt;   // decouple from real time -> deterministic Update:FixedUpdate ratio
            yield return Advance(colony);
            sink(colony.EmbodiedChecksum());
        }
    }
}
