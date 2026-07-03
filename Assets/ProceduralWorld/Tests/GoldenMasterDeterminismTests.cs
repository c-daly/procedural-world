using System.Collections;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ProceduralWorld.Life.Tests
{
    public class GoldenMasterDeterminismTests
    {
        const int CaptureLines = 6;            // ~6 Log() epochs past seeding; fixed-tick-counted, so deterministic
        const string GoldenPath = "Assets/ProceduralWorld/Tests/Golden/life-census.seed20260621.golden.txt";

        readonly List<string> _life = new();
        void OnLog(string msg, string stack, LogType t)
        {
            if (!msg.StartsWith("[LIFE]")) return;
            int cut = msg.IndexOf(" | fps ");           // strip the only nondeterministic tail
            // Census-only: the periodic Log() line is the single "[LIFE] ... | fps ..." line. One-shot
            // "[LIFE] seeded"/notice lines have no " | fps " and are skipped, so capture is independent of
            // the fieldReady/seeding race (otherwise the "seeded" line would flakily land as line 1).
            if (cut < 0) return;
            _life.Add(msg.Substring(0, cut));
        }

        [TearDown]
        public void ClearForcedEnv() => OceanColony.ForcedSmallWorld = null;   // never leak the forced env to other tests

        [UnityTest]
        public IEnumerator Life_census_is_byte_identical_at_seed_20260621()
        {
            Time.fixedDeltaTime = 0.02f;                 // pin the physics clock the sim rides on
            Application.logMessageReceived += OnLog;

            // FORCE the legacy env at Start (independent of the disk smallWorld, which is TRUE for the embodied
            // oracle -> both tests load fresh from disk and can't share one serialized value). Always load fresh
            // (LoadSceneMode.Single -> exactly one colony, so no doubled [LIFE] lines). ForcedSmallWorld is cleared
            // in TearDown so it can't leak into the embodied oracle if the tests run in one session.
            OceanColony.ForcedSmallWorld = false;
            yield return SceneManager.LoadSceneAsync("SampleScene", LoadSceneMode.Single);

            var colony = Object.FindFirstObjectByType<OceanColony>();
            Assert.IsNotNull(colony, "SampleScene must contain an OceanColony.");
            Assert.AreEqual(1, Object.FindObjectsByType<OceanColony>(FindObjectsSortMode.None).Length,
                "Exactly one OceanColony must run during capture; a second doubles the [LIFE] census.");
            Assert.AreEqual(20260621, colony.seed, "Golden master is pinned to seed 20260621.");
            colony.maxAvatars = 0;  // isolate the deterministic data tier — no near-field physics bodies during capture
            // SP1: PIN the behavior-changing flags to the legacy path so a value serialized in the scene can't divert
            // this golden. smallWorld=true routes movement through the embodied StepBodies path (its OWN oracle, W3b),
            // not the D=39 legacy Move path; filterGain>0 would perturb intake. Both default off, but pin them anyway.
            colony.smallWorld = false;
            colony.filterGain = 0f;
            // CRITICAL: the pins above only affect the ONGOING ticks. smallWorld is latched ONCE in Start(), which
            // IRREVERSIBLY builds plankton at fieldRes=128 and sets carryingCap=600 if the colony Start()ed under
            // smallWorld=true (serialized in the scene, or a reused Play session that was flipped true). A post-Start
            // reset canNOT undo that -> the census would silently diverge (D~28 not D~39). So assert the LEGACY
            // environment and fail LOUDLY with a fix instruction rather than producing a misleading mismatch.
            // ROBUST smallWorld-latch guard: useEbtBodies is set true ONLY by the smallWorld tuple (Start), so
            // useEbtBodies==false <=> Start ran under smallWorld=false -- independent of fieldRes/carryingCap, whose
            // serialized values have drifted (fieldRes=128 now equals the smallWorld tuple value, so it can no longer
            // distinguish the two; carryingCap retuned). The census golden below is re-baselined to the CURRENT scene
            // config (2026-07-02); it will need re-capture if the economy knobs are retuned again.
            Assert.IsFalse(colony.useEbtBodies,
                "OceanColony.Start() latched the smallWorld=true tuple (useEbtBodies=true) -- smallWorld is Start-latched and " +
                "cannot be undone post-Start. Set smallWorld=false in the scene, then reload/replay from a FRESH Start() before this golden.");

            // Gate on CurrentsReady so the async OceanField (Start line 352) is active from a deterministic
            // tick before we trust any captured [LIFE] line.
            while (!colony.CurrentsReady) yield return new WaitForFixedUpdate();
            _life.Clear();                               // discard anything emitted pre-currents
            while (_life.Count < CaptureLines) yield return new WaitForFixedUpdate();

            Application.logMessageReceived -= OnLog;
            string actual = string.Join("\n", _life.GetRange(0, CaptureLines));

            string goldenFull = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), GoldenPath);
            if (!System.IO.File.Exists(goldenFull))      // first run: capture the oracle, then commit it
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(goldenFull));
                System.IO.File.WriteAllText(goldenFull, actual);
                Assert.Inconclusive("Golden captured. Inspect (first epoch ~D=39 R=105 at seed 20260621; the oracle is run-to-run reproducibility + this committed golden, NOT a fixed D) and commit it.");
                yield break;
            }
            string golden = System.IO.File.ReadAllText(goldenFull).Replace("\r\n", "\n");
            if (golden != actual)                        // dump actual next to golden for a human diff
                System.IO.File.WriteAllText(goldenFull + ".actual", actual);
            Assert.AreEqual(Sha(golden), Sha(actual),
                "Stripped [LIFE] census diverged from the golden master. See " + GoldenPath + ".actual");
        }

        static string Sha(string s)
        {
            using var sha = SHA256.Create();
            // BitConverter.ToString(...).Replace("-","") == Convert.ToHexString, but available under
            // Unity's .NET Standard 2.1 API surface (Convert.ToHexString needs .NET 5+).
            return System.BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", "");
        }
    }
}
