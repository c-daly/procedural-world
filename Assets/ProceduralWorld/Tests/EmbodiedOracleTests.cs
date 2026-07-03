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
        const uint EXPECTED = 0u;   // RE-SEED PENDING (2026-07-03): the plankton/snow feeding economy was rewritten (concentration/functional-response model) + grazers re-seeded into blooms -> the embodied trajectory changed BY DESIGN. Run this test to capture the new hash from the [EMBHASH] log and set it here. Prior: 0x848982D8u.
        const uint EXPECTED_PRIOR = 0x848982D8u;   // (=2223604440) previous seed, after the LatchTurnCmd steering SIGN FIX:
                                             // the closed-loop feedback was inverted (bodies steered AWAY from foraging goals,
                                             // err ran to -180); now they home. The embodied foraging trajectory changed BY
                                             // DESIGN. Prior: 0x042D6EE1 (=70086369, M_eff structural-mass fix); before that
                                             // 0x0EE1BC97 (gait floor removal); 0x53727248 (pre-gait-fix).

        static OceanColony EnsureColony()
        {
            var colony = Object.FindFirstObjectByType<OceanColony>();
            Assert.IsNotNull(colony, "SampleScene must contain an OceanColony.");
            Assert.AreEqual(1, Object.FindObjectsByType<OceanColony>(FindObjectsSortMode.None).Length,
                "Exactly one OceanColony must run.");
            Assert.AreEqual(20260621, colony.seed, "Embodied oracle is pinned to seed 20260621.");
            // Embodied-env guard on the INPUT flag smallWorld (not the tuple OUTPUT useEbtBodies): EnsureColony runs
            // BEFORE OceanColony.Start(), so the Start-latched tuple hasn't set useEbtBodies/fieldRes yet -- reading
            // those here yields their pre-Start serialized values (useEbtBodies=false always). smallWorld IS the
            // serialized input and is read correctly pre-Start; the test loads SampleScene fresh (Single) so this is
            // the DISK value, immune to the editor's in-memory toggle churn.
            Assert.IsTrue(colony.smallWorld,
                "This EMBODIED oracle needs smallWorld=true on DISK (the test loads SampleScene fresh). Set " +
                "smallWorld=true in the scene and SAVE it, then run this test.");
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
            // ALWAYS load fresh from disk (Single -> exactly one colony), like CaptureAt below. The old
            // "reuse the open editor colony if present" path read the EDIT-scene's in-memory smallWorld, which can
            // drift from the saved (smallWorld=true) disk value under set_property/domain-reload churn -> the oracle
            // silently ran the LEGACY tier. Loading fresh makes the env come from disk, not the editor's live state.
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
