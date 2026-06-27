# ColonyAvatars Extraction Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Extract the near-field LOD avatar subsystem out of the 3,137-line `OceanColony` God-class into a dedicated `ColonyAvatars` class behind a tiny host interface — behavior-preserving (byte-identical) — establishing the three patterns the rest of the engineering track follows: **responsibility-based decomposition** (real types, not partial classes), **IoC/DI** (constructor injection against interfaces, wired at the `OceanColony` composition root), and **automated testing** (a golden-master determinism test that replaces the manual seed-locked diff, plus DI seams that make the extracted logic unit-testable).

**Architecture:** `ColonyAvatars` owns the `avatars` dictionary, the visual body construction (`MakeAvatar`/`Tint`/materials/skinned-loft), the plankton haze, and the hunt-kill flash. `OceanColony` keeps the entity list and becomes the avatar subsystem's **host** via `IAvatarHost` (`FoodHeading`/`CurrentVel`/`SeaY`), calling `_avatars.Sync(...)` each `Update`, and `_avatars.Has(id)` / `_avatars.HuntFlashAt(pos)` from `FarTick`. The `Ent` record moves to its own file as the seed of the eventual `ColonyState`. **Determinism is preserved structurally:** the avatar subsystem draws no value from the simulation `rng`, so it cannot perturb draw-order; the only two simulation couplings — the physics→data `e.pos` write-back and the `FarTick` `Move`-gate — are relocated verbatim.

**Tech Stack:** Unity (C#), namespace `ProceduralWorld.Life`. Runtime verification via the Coplay Unity MCP (`check_compile_errors`, `play_game`, `get_unity_logs`, `stop_game`, `get_worst_gc_frames`) — there is **no unit-test harness**; the test cycle is a **seed-locked byte-identical `[LIFE]` hard-diff**.

## Global Constraints

- **Seeded determinism is a hard contract.** Master RNG is `rng = new System.Random(seed)` with `seed = 20260621` (`OceanColony.cs:20,339`). Never add, remove, or reorder a draw on `rng`. This refactor must draw **zero** sim RNG (the avatar subsystem already draws none).
- **Byte-neutral verification.** The diffable line is the periodic `[LIFE]` census at `OceanColony.cs:2657` — the only project line containing the token `' | fps '`. "Byte-identical" means the line is identical **after stripping everything from the literal `' | fps '` (leading space, pipe, space) onward** (the trailing fps value is the only non-deterministic token). `Log()` runs every 8 s (`OceanColony.cs:840`); the startup `[LIFE]` founder line (`:428`) has no fps token and is excluded by the `' | fps '` filter.
- **Verification conditions must match the baseline exactly:** `OceanColony.seed = 20260621`; the F3 **analytics screen CLOSED** (the `[SPECIES]` line branches on `AnalyticsWanted`); the **camera not moved** during capture (avatar membership depends on camera proximity); identical play duration.
- **Edit while STOPPED**, then `check_compile_errors`, then `play_game`. Read perf via `get_worst_gc_frames`/`get_worst_cpu_frames`, never the fps HUD.
- **One task = one commit.** Render Forward-only. **No git attribution trailers** in commit messages (Co-Authored-By, "Generated with", etc.).
- **The Task-0 golden-master PlayMode test is the regression oracle for every task below.** Where a later task's "Verify byte-identical" step describes a manual `play_game` → strip-at-`' | fps '` → compare flow, that is now superseded by **run `GoldenMasterDeterminismTests` → green**; the manual MCP diff remains only a fast optional smoke check.
- **IoC/DI = manual constructor injection against interfaces** (no reflection container — IL2CPP/AOT-safe). `OceanColony` is the composition root; extracted units take collaborators by constructor and are resolved once, never per frame.

---

### Task 0: Stand up the test assembly + the golden-master determinism test (PlayMode)

**Why this replaces a manual baseline:** instead of capturing the `[LIFE]` prefix to a `.log` for a human to eyeball-diff, this captures the **same** stripped prefix as an **automated PlayMode test** that every later task (and all of A0/A1) re-runs in one command. It is the keystone of the spec's A-Test pillar, and from here it — not an eyeball diff — is the extraction oracle.

**Files:**
- Create: `Assets/ProceduralWorld/ProceduralWorld.Life.asmdef` (runtime asmdef wrapping the `ProceduralWorld` scripts — none exists today; a Unity test assembly **cannot** reference the predefined `Assembly-CSharp`, so this split is the real prerequisite).
- Create: `Assets/ProceduralWorld/Tests/ProceduralWorld.Life.Tests.asmdef` (EditMode+PlayMode; references `ProceduralWorld.Life`, `UnityEngine.TestRunner`, `UnityEditor.TestRunner`; `"defineConstraints": ["UNITY_INCLUDE_TESTS"]`).
- Create: `Assets/ProceduralWorld/Tests/GoldenMasterDeterminismTests.cs`
- Create (committed once, from a known-good run): `Assets/ProceduralWorld/Tests/Golden/life-census.seed20260621.golden.txt`
- Modify: one runtime file to add `[assembly: InternalsVisibleTo("ProceduralWorld.Life.Tests")]`.

**Interfaces / determinism:** drives only real `FixedUpdate`s; reads only the `[LIFE]` log; draws no sim `rng`. The committed golden is the regression oracle for Tasks 1–5.

- [ ] **Step 1: Add the runtime asmdef.** Create `ProceduralWorld.Life.asmdef` covering `Assets/ProceduralWorld/Scripts`. **Highest-risk step:** the code is currently the predefined `Assembly-CSharp`, so wrapping it forces every cross-reference (URP, Unity modules, InputSystem) to resolve as explicit assembly references — expect a compile-error pass. Run `check_compile_errors` and add the missing assembly references until clean. This regroups compilation, **not** runtime draw-order.

- [ ] **Step 2: Add the test asmdef + `InternalsVisibleTo`.** Create the Tests asmdef. Add to one runtime file (e.g. top of `Ent.cs` from Task 1, or a new `AssemblyInfo.cs`): `using System.Runtime.CompilerServices; [assembly: InternalsVisibleTo("ProceduralWorld.Life.Tests")]`. Keep the asmdef name and this string in sync (a rename silently breaks internal visibility).

- [ ] **Step 3: Expose the readiness flag.** Ensure `OceanColony.CurrentsReady` (the existing currents-ready flag, ~`:2849`) is `public` (add `public bool CurrentsReady => ...` if it is not). `seed` is already a public field.

- [ ] **Step 4: Write the PlayMode golden-master test.**

```csharp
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
            _life.Add(cut >= 0 ? msg.Substring(0, cut) : msg);
        }

        [UnityTest]
        public IEnumerator Life_census_is_byte_identical_at_seed_20260621()
        {
            Time.fixedDeltaTime = 0.02f;                 // pin the physics clock the sim rides on
            Application.logMessageReceived += OnLog;
            yield return SceneManager.LoadSceneAsync("SampleScene", LoadSceneMode.Single);

            var colony = Object.FindFirstObjectByType<OceanColony>();
            Assert.IsNotNull(colony, "SampleScene must contain an OceanColony.");
            Assert.AreEqual(20260621, colony.seed, "Golden master is pinned to seed 20260621.");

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
            return System.Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(s)));
        }
    }
}
```

- [ ] **Step 5: Capture & commit the golden.** Open **Test Runner → PlayMode**, run once (writes the `.txt`, asserts Inconclusive). Inspect it; the first epoch should read ≈ `D=39 R=105` at seed 20260621 (the docs' old `D≈355` is stale — the sim's balance evolved; the real oracle is run-to-run reproducibility + the committed golden, not a fixed `D`). Re-run: it must now pass green. **Determinism prerequisite (now satisfied on `dev`):** the test relies on the data tier being reproducible — that holds only with the currents seed-gate (`21215c6`) + the `navRng`/`_geneRng` resets (`eaa7bbd`) + the test's own `maxAvatars=0`.

```bash
git add Assets/ProceduralWorld/ProceduralWorld.Life.asmdef \
        Assets/ProceduralWorld/Tests/ProceduralWorld.Life.Tests.asmdef \
        Assets/ProceduralWorld/Tests/GoldenMasterDeterminismTests.cs \
        Assets/ProceduralWorld/Tests/Golden/
git commit -m "test: golden-master [LIFE] determinism test (seed 20260621) + Life/Tests asmdefs"
```

- [ ] **Step 6 (optional thin step seam):** add `public void StepOnce(float dt)` on `OceanColony` wrapping the existing `FarTick(dt)`/`SampleBirthRate`/`SampleAnalytics`/`Log()` body of `FixedUpdate` (`:837-841`), so a coroutine can drive ticks directly. This thin seam can land now; the fully-driven **headless EditMode** golden-master graduates **with** the A1 `PopulationSim` carve-out (it needs the sim-clock / synchronous-currents / atmo / RNG / vent injection — ~70–80% of that extraction).

> **Golden maintenance (document for the team):** a *legitimate* behavior change (any biology epoch that alters the `[LIFE]` census) requires deleting the golden, re-running (capture-once Inconclusive path), inspecting, and re-committing it — a real intended change must be *re-blessed*, never met by deleting the test.

---

### Task 1: Move `Ent` to its own file (seed of `ColonyState`)

`Ent` is a `private` nested class of `OceanColony`, so no other type can reference it. Promote it to a top-level `internal` class in the same namespace so `ColonyAvatars` (Task 2) can take it by name. Pure relocation — same namespace, so every existing `Ent` reference in `OceanColony` still resolves; no behavior change.

**Files:**
- Create: `Assets/ProceduralWorld/Scripts/Life/Ent.cs`
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs:257-278` (remove the nested class)

**Interfaces:**
- Produces: `internal class ProceduralWorld.Life.Ent` (all fields `public`, unchanged) — referenced by `OceanColony` and (Task 2) `ColonyAvatars`.

- [ ] **Step 1: Create `Ent.cs` with the verbatim class body**

Create `Assets/ProceduralWorld/Scripts/Life/Ent.cs`:

```csharp
using UnityEngine;

namespace ProceduralWorld.Life
{
    // One entity = one data record. No GameObject, no Rigidbody (the near-field LOD adds a transient
    // Swimmer body via ColonyAvatars). Moved out of OceanColony 2026-06-26 as the first decomposition
    // step (seed of the future ColonyState); internal so same-assembly subsystems can read it.
    internal class Ent
    {
        public int id; public Vector3 pos; public float speed; public float energy; public float mass;
        public BodyGenome genome; public bool vent; public int ventIdx; public float prox; public int parts; public float[] eff; public int gen; public float area; public float carnivory; public float integrity; public float density; public float mouth; public float bulk; public float bornTime;
        public float intakeThisTick, burnThisTick;   // per-tick scratch for [CAP] log (overwritten each tick; no reset needed on reuse)
        // OBSERVATION-ONLY (byte-neutral): per-source intake this tick, indexed by Src. Allocated lazily in
        // ResetEnt and zeroed each tick alongside intakeThisTick. ~SrcCount*4B/Ent; never read by selection.
        public float[] inSrc;
        public int births;   // analytics counter: how many offspring this individual has produced (never read by selection)
        // Leg A form cache (Task 11): cached from Morpho at birth, consumed by FarTick form-fitness terms (Tasks 12+)
        public float fineness, girth, propArea, asymmetry, compactness, swimProxy, agility;
        public int plan = -1;   // Leg C cosine cluster index (unbounded); -1 = not yet assigned
        public float[] genoVec; // cached whole-genome fingerprint (body-plan + eff + carnivory genes, fixed for life) for species clustering / centroid
        // Perf cache: pre-move plankton cell shared by PASS 1b/1c (hoisted; same value, computed once).
        public int cellPre;
        // Perf cache: eff[]-immutable invariants. eff never mutates during a creature's life (reproduction
        // allocates a NEW child array via MutateEff; the parent's eff is never written), so InvestSum/TrophyOf
        // are constant per creature. Set once in ResetEnt (the single live-creature chokepoint). == the
        // function-of-c.eff values everywhere they replace.
        public float invSum;
        public int troph;
    }
}
```

- [ ] **Step 2: Remove the nested `Ent` class from `OceanColony.cs`**

Delete lines 257-278 (the `class Ent { ... }` block, from `        class Ent` through its closing `        }`). Leave the surrounding `Src` enum and other nested types intact.

- [ ] **Step 3: Compile**

Run `check_compile_errors`.
Expected: no errors (every `Ent` reference resolves to the new top-level type in the same namespace).

- [ ] **Step 4: Verify byte-identical**

`play_game` (seed 20260621, analytics closed, camera still) ~50 s → `get_unity_logs` → filter `[LIFE]` + `' | fps '`, truncate at `' | fps '` → run `GoldenMasterDeterminismTests` (the Task-0 golden master), expect green.
Expected: **identical** line sequence. `stop_game`.

- [ ] **Step 5: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/Life/Ent.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "refactor: move Ent to its own file (internal), the ColonyState seed"
```

---

### Task 2: Create `ColonyAvatars.cs` (new, not yet wired)

Create the new class with the avatar subsystem's state and methods, moved verbatim from `OceanColony` (transforms adapted: `transform`→`_root`, `TrophyOf(e)`→`TraitSchema.TrophyOf(e.eff)`, host calls via `_host`). It compiles standalone and is **not referenced yet**, so `OceanColony` is unchanged and the diff is trivially identical.

**Files:**
- Create: `Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs`

**Interfaces:**
- Produces: `interface IAvatarHost { Vector3 FoodHeading(Ent e); Vector3 CurrentVel(Vector3 pos); float SeaY { get; } }`
- Produces: `class ColonyAvatars` with public API:
  - `ColonyAvatars(Transform root, IAvatarHost host)` — builds the haze.
  - `bool Has(int id)` / `bool TryGet(int id, out Swimmer sw)` / `int Count`
  - `void Sync(List<Ent> pop, Vector3 center, float nearRadius, int maxAvatars, PlanktonField plankton)`
  - `void HuntFlashAt(Vector3 pos)`
  - `void SetHighlight(int curId)`

- [ ] **Step 1: Create `ColonyAvatars.cs`**

Create `Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs`:

```csharp
using System.Collections.Generic;
using UnityEngine;
using ProceduralWorld;   // PlanktonField lives in namespace ProceduralWorld (not .Life)

namespace ProceduralWorld.Life
{
    // The simulation provides navigation + sea level to the near-field bodies through this seam.
    public interface IAvatarHost
    {
        Vector3 FoodHeading(Ent e);
        Vector3 CurrentVel(Vector3 pos);
        float SeaY { get; }
    }

    // Owns the near-field LOD: which entities have a visible physics Swimmer body, building/culling them,
    // writing their physics position back into the data record, plus the ambient plankton haze and the
    // hunt-kill flash. Extracted from OceanColony 2026-06-26. Draws NO simulation rng -> cannot perturb
    // seeded draw-order; the only sim couplings are the e.pos write-back (here, in Sync) and the
    // FarTick Move-gate (OceanColony reads Has()).
    public class ColonyAvatars
    {
        readonly Transform _root;
        readonly IAvatarHost _host;
        readonly Dictionary<int, Swimmer> _avatars = new();
        readonly HashSet<int> _nearIds = new();
        readonly List<int> _toCull = new();
        ParticleSystem _haze;

        static readonly int ID_GuildColor = Shader.PropertyToID("_GuildColor");
        static readonly int ID_Thickness  = Shader.PropertyToID("_Thickness");
        static readonly int ID_Highlight  = Shader.PropertyToID("_Highlight");
        int _highlightedId = -1;
        int _skinnedCount; const int MaxSkins = 18;   // cap concurrent skinned-loft bodies; the rest stay phase-1 ellipsoids

        // --- hunt-kill flash: a brief red pop at a NEAR-FIELD predation kill so kills read as events ---
        HuntFlash[] _flashPool; int _flashNext; const int FlashPoolN = 24;

        public ColonyAvatars(Transform root, IAvatarHost host)
        {
            _root = root; _host = host;
            BuildHaze();
        }

        public bool Has(int id) => _avatars.ContainsKey(id);
        public bool TryGet(int id, out Swimmer sw) => _avatars.TryGetValue(id, out sw);
        public int Count => _avatars.Count;

        // Near-field LOD sweep (was OceanColony.Update's LOD loop): add bodies within nearRadius (hysteresis),
        // drive physics->data position write-back + navigation, cull out-of-range/dead bodies, update the haze.
        public void Sync(List<Ent> pop, Vector3 center, float nearRadius, int maxAvatars, PlanktonField plankton)
        {
            float seaY = _host.SeaY;
            float addR2 = nearRadius * nearRadius, keepR2 = (nearRadius * 1.15f) * (nearRadius * 1.15f);   // hysteresis: add within nearRadius, keep until 1.15x -> no rebuild churn at the view edge

            _nearIds.Clear();
            for (int i = 0; i < pop.Count; i++)
            {
                var e = pop[i];
                float d2 = (e.pos - center).sqrMagnitude;
                if (d2 >= keepR2) continue;
                _nearIds.Add(e.id);
                if (_avatars.TryGetValue(e.id, out var sw)) { if (sw != null) { e.pos = SwimCenter(sw); float over = e.pos.y - (seaY - 1.5f); if (over > 0f) { for (int k = 0; k < sw.drags.Count; k++) { var prb = sw.drags[k].rb; if (prb == null) continue; prb.position -= new Vector3(0f, over, 0f); var pv = prb.linearVelocity; if (pv.y > 0f) { pv.y = 0f; prb.linearVelocity = pv; } } e.pos.y = seaY - 1.5f; } sw.desiredHeading = _host.FoodHeading(e); sw.waterVel = _host.CurrentVel(e.pos); } }   // physics drives position; the current CARRIES the body (drift) and the gait pushes against the water (swim)
                else if (d2 < addR2 && _avatars.Count < maxAvatars) _avatars[e.id] = MakeAvatar(e);
            }

            // Always reap avatars whose entity is no longer in range OR has died (orphans).
            _toCull.Clear();
            foreach (var kv in _avatars) if (!_nearIds.Contains(kv.Key)) _toCull.Add(kv.Key);
            for (int i = 0; i < _toCull.Count; i++)
            {
                var id = _toCull[i]; var sw = _avatars[id];
                if (sw != null) { var smr = sw.GetComponentInChildren<SkinnedMeshRenderer>(); if (smr != null) { CreatureSkin.Return(smr.sharedMesh); _skinnedCount--; } Object.Destroy(sw.gameObject); }
                _avatars.Remove(id);
            }

            // plankton haze around the player -- thicker where the bloom is richer
            if (_haze != null && plankton != null)
            {
                _haze.transform.position = new Vector3(center.x, seaY - 4f, center.z);
                int hband = plankton.BandOf(seaY - center.y);
                var em = _haze.emission; em.rateOverTime = plankton.DensityAt(center.x, center.z, hband) * 700f;
                float tg = plankton.ToughAt(center.x, center.z, hband), tx = plankton.ToxicAt(center.x, center.z, hband);
                Color hc = new Color(0.42f, 0.85f, 0.5f, 0.5f);                  // soft green
                hc = Color.Lerp(hc, new Color(0.60f, 0.66f, 0.72f, 0.55f), tg);  // grey = tough
                hc = Color.Lerp(hc, new Color(0.72f, 0.40f, 0.78f, 0.55f), tx);  // purple = toxic
                var hm = _haze.main; hm.startColor = hc;
            }
        }

        // a swimmer's true position is the centroid of its articulated parts (the root holds no rigidbody)
        Vector3 SwimCenter(Swimmer sw)
        {
            Vector3 c = Vector3.zero; int n = 0;
            for (int i = 0; i < sw.drags.Count; i++) if (sw.drags[i].rb != null) { c += sw.drags[i].rb.position; n++; }
            return n > 0 ? c / n : sw.transform.position;
        }

        public void HuntFlashAt(Vector3 pos)
        {
            if (_flashPool == null)   // lazy build a small round-robin pool of unlit-red spheres
            {
                _flashPool = new HuntFlash[FlashPoolN];
                var sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Universal Render Pipeline/Lit");
                var mat = new Material(sh) { color = new Color(1f, 0.18f, 0.12f) };
                for (int i = 0; i < FlashPoolN; i++)
                {
                    var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    go.name = "HuntFlash";
                    var cl = go.GetComponent<Collider>(); if (cl != null) Object.Destroy(cl);   // visual only, no physics
                    go.GetComponent<Renderer>().sharedMaterial = mat;
                    go.transform.SetParent(_root, false);
                    go.SetActive(false);
                    _flashPool[i] = go.AddComponent<HuntFlash>();
                }
            }
            _flashPool[_flashNext].Pop(pos);
            _flashNext = (_flashNext + 1) % FlashPoolN;
        }

        Swimmer MakeAvatar(Ent e)
        {
            var go = SwimmerBuilder.Develop(e.genome, e.pos, 1f, out var sw);   // size is intrinsic to the (now larger) parts -> no extra mass-scaling; mass stays visible
            int troph = TraitSchema.TrophyOf(e.eff);
            go.name = e.vent ? "Rifter~" : (troph == 2 ? "Snow~" : "Drifter~");
            go.transform.SetParent(_root, true);
            Color col = e.vent ? new Color(1f, 0.5f, 0.2f) : (troph == 2 ? new Color(0.82f, 0.85f, 0.92f) : new Color(0.45f, 0.85f, 0.55f));
            // HUNTER TINT: blend the guild colour toward predator-red by carnivory, so hunters are visible at a glance.
            col = Color.Lerp(col, new Color(0.95f, 0.13f, 0.1f), Mathf.Clamp01(e.carnivory * 1.5f));
            if (_skinnedCount < MaxSkins && CreatureSkin.Build(sw.builds, go.transform, CreatureMat(), out _))
            {
                _skinnedCount++;
                foreach (var mr in go.GetComponentsInChildren<MeshRenderer>()) mr.enabled = false;   // smooth skinned body replaces the phase-1 ellipsoids (cap bounds the cost; the rest stay ellipsoids)
            }
            Tint(go, col);
            return sw;
        }

        static Material _creatureMat;
        static Material CreatureMat()
        {
            if (_creatureMat == null)
            {
                var sh = Shader.Find("ProceduralWorld/CreatureLit") ?? Shader.Find("Universal Render Pipeline/Lit");
                _creatureMat = new Material(sh) { enableInstancing = true };
            }
            return _creatureMat;
        }

        void Tint(GameObject go, Color c)
        {
            var mpb = new MaterialPropertyBlock();
            foreach (var r in go.GetComponentsInChildren<Renderer>())   // MeshRenderer (phase 1) AND SkinnedMeshRenderer (phase 2)
            {
                r.GetPropertyBlock(mpb);
                mpb.SetColor(ID_GuildColor, c);
                mpb.SetFloat(ID_Thickness, ThicknessOf(r));
                r.SetPropertyBlock(mpb);
                mpb.Clear();
            }
        }

        // Thin Surface plates read as translucent fins (~0); chunky Segments opaque (~1).
        static float ThicknessOf(Renderer r)
        {
            if (r is SkinnedMeshRenderer) return 1f;
            Vector3 s = r.transform.localScale;
            float footprint = Mathf.Max(0.001f, 0.5f * (Mathf.Abs(s.x) + Mathf.Abs(s.z)));
            return Mathf.Clamp01(Mathf.InverseLerp(0.12f, 0.6f, Mathf.Abs(s.y) / footprint));
        }

        public void SetHighlight(int curId)
        {
            if (curId != _highlightedId) { ApplyHighlight(_highlightedId, 0f); _highlightedId = curId; }
            if (curId != -1) ApplyHighlight(curId, 1f);   // (re)apply each frame in case the avatar was rebuilt
        }

        void ApplyHighlight(int id, float v)
        {
            if (id < 0) return;
            if (!_avatars.TryGetValue(id, out var sw) || sw == null) return;
            var mpb = new MaterialPropertyBlock();
            foreach (var r in sw.GetComponentsInChildren<Renderer>())
            {
                r.GetPropertyBlock(mpb);
                mpb.SetFloat(ID_Highlight, v);
                r.SetPropertyBlock(mpb);
                mpb.Clear();
            }
        }

        // The plankton made visible: a drifting green haze of motes in the surface layer around the player.
        void BuildHaze()
        {
            var go = new GameObject("PlanktonHaze");
            go.transform.SetParent(_root, false);
            _haze = go.AddComponent<ParticleSystem>();
            var main = _haze.main;
            main.loop = true; main.startLifetime = 4.5f; main.startSpeed = 0.25f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 1.3f);
            main.startColor = new Color(0.42f, 0.85f, 0.5f, 0.5f);   // green plankton motes
            main.maxParticles = 1400;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = 0f;
            var sh = _haze.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(150f, 16f, 150f);
            var em = _haze.emission; em.rateOverTime = 0f;
            var rend = _haze.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.material = HazeSprite();
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        static Material _hazeMat;
        static Material HazeSprite()
        {
            if (_hazeMat != null) return _hazeMat;
            const int S = 16; var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            var px = new Color32[S * S]; Vector2 ctr = new Vector2(S * 0.5f, S * 0.5f);
            for (int y = 0; y < S; y++) for (int x = 0; x < S; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), ctr) / (S * 0.5f);
                px[y * S + x] = new Color(1f, 1f, 1f, Mathf.SmoothStep(1f, 0f, Mathf.Clamp01(d)));
            }
            tex.SetPixels32(px); tex.Apply();
            return _hazeMat = new Material(Shader.Find("Sprites/Default")) { mainTexture = tex };
        }
    }
}
```

> Note vs. the original: `Destroy(...)` becomes `Object.Destroy(...)` (this is a plain class, not a `MonoBehaviour`); `transform`→`_root`; `TrophyOf(e)`→`TraitSchema.TrophyOf(e.eff)` (computed once into `troph`); the static `_creatureMat`/`_hazeMat` carry over unchanged (note `SwimmerBuilder` keeps its *own* separate `_creatureMat` — leave it). The `Sync` body, `MakeAvatar`, `Tint`, `ThicknessOf`, `BuildHaze`, `HazeSprite`, `SwimCenter`, `HuntFlashAt` are otherwise verbatim.

- [ ] **Step 2: Compile**

Run `check_compile_errors`.
Expected: no errors. (`ColonyAvatars` is defined but not referenced; `OceanColony` is unchanged.)

- [ ] **Step 3: Verify byte-identical**

`play_game` (seed 20260621, analytics closed, camera still) ~50 s → capture/strip `[LIFE]` → run `GoldenMasterDeterminismTests` (the Task-0 golden master), expect green.
Expected: **identical** (a new, unreferenced file changes no behavior). `stop_game`.

- [ ] **Step 4: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs
git commit -m "refactor: add ColonyAvatars + IAvatarHost (not yet wired)"
```

---

### Task 3: Rewire `OceanColony` to use `ColonyAvatars`; delete the moved members

Switch `OceanColony` to delegate to `_avatars` and remove the now-duplicated state and methods. This is the behavior-preserving move — keep it **atomic** (an intermediate half-wired state would not compile). The `Move`-gate and hunt-flash relocate verbatim; the avatar set membership at every read point is unchanged.

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (fields ~324-331; `Start` :397; `Update` :867-910; `UpdateInspector` :933-936; `ApplyHighlight`/`PickNearest`; `FarTick` :1270, :1437; the avatar method cluster :1022-1147)

**Interfaces:**
- Consumes: `ColonyAvatars` + `IAvatarHost` from Task 2; `Ent` from Task 1.
- Produces: `OceanColony : MonoBehaviour, IAvatarHost` holding `ColonyAvatars _avatars`.

- [ ] **Step 1: Implement `IAvatarHost` on `OceanColony` and add the field**

In the class declaration, add the interface. Change:

```csharp
    public class OceanColony : MonoBehaviour
```
to:
```csharp
    public class OceanColony : MonoBehaviour, IAvatarHost
```

Add the explicit interface members (place near `FoodHeading`/`CurrentVel`, e.g. just above `Vector3 FoodHeading(Ent c)` at ~:1525). `FoodHeading`/`CurrentVel` stay private; `seaY` is the existing field:

```csharp
        // --- IAvatarHost: the near-field bodies read navigation + sea level through this seam ---
        Vector3 IAvatarHost.FoodHeading(Ent e) => FoodHeading(e);
        Vector3 IAvatarHost.CurrentVel(Vector3 pos) => CurrentVel(pos);
        float IAvatarHost.SeaY => seaY;
```

- [ ] **Step 2: Replace the avatar fields with the subsystem handle**

At lines 327-331, replace:

```csharp
        readonly Dictionary<int, Swimmer> avatars = new();
        readonly HashSet<int> nearIds = new();
        readonly List<int> toCull = new();
        Transform viewer;
        ParticleSystem haze;
```
with:
```csharp
        ColonyAvatars _avatars;
        Transform viewer;
```
(`nearIds`/`toCull`/`avatars`/`haze` now live in `ColonyAvatars`; `viewer` stays — it is the camera transform used here and by the inspector.)

- [ ] **Step 3: Construct the subsystem in `Start`**

At line 397, replace `BuildHaze();` with:

```csharp
            _avatars = new ColonyAvatars(transform, this);   // owns the near-field bodies + haze (builds the haze)
```

- [ ] **Step 4: Replace the `Update` LOD loop with a `Sync` call**

Replace the body of `Update()` from line 871 (`Vector3 center = viewer.position;`) through line 908 (the end of the `if (haze != null ...)` haze block, i.e. the line `            }` closing it) with a single call. The method becomes:

```csharp
        void Update()
        {
            if (!seeded) return;
            if (viewer == null) { var cam = Camera.main; if (cam == null) return; viewer = cam.transform; }
            _avatars.Sync(pop, viewer.position, nearRadius, maxAvatars, plankton);
            UpdateInspector();
        }
```

- [ ] **Step 5: Route highlight + pick through the subsystem**

In `UpdateInspector()`, replace the highlight block (lines 933-936):

```csharp
            // glow the selected creature's body; clear the previously-highlighted one
            int curId = (inspecting && picked != null) ? picked.id : -1;
            if (curId != highlightedId) { ApplyHighlight(highlightedId, 0f); highlightedId = curId; }
            if (curId != -1) ApplyHighlight(curId, 1f);   // (re)apply each frame in case the avatar was rebuilt
```
with:
```csharp
            // glow the selected creature's body (clears the previously-highlighted one)
            _avatars.SetHighlight((inspecting && picked != null) ? picked.id : -1);
```

In `PickNearest()`, line 969, replace `if (!avatars.ContainsKey(e.id)) continue;` with `if (!_avatars.Has(e.id)) continue;`.

- [ ] **Step 6: Route the `FarTick` couplings through the subsystem**

Line 1270 — replace `if (!avatars.ContainsKey(c.id)) Move(c, cDt);` with `if (!_avatars.Has(c.id)) Move(c, cDt);`.

Line 1437 — within the death branch, replace `if (avatars.ContainsKey(c.id)) HuntFlashAt(c.pos);` with `if (_avatars.Has(c.id)) _avatars.HuntFlashAt(c.pos);`.

- [ ] **Step 7: Delete the moved members from `OceanColony`**

Delete these now-duplicated members (they live in `ColonyAvatars`):
- `Vector3 SwimCenter(Swimmer sw)` (was :1023-1028)
- the hunt-flash pool fields + `void HuntFlashAt(Vector3 pos)` (was :1031-1052)
- `Swimmer MakeAvatar(Ent e)` (was :1054-1070)
- `static Material _creatureMat;` + `static Material CreatureMat()` (was :1072-1081)
- `static readonly int ID_GuildColor/ID_Thickness/ID_Highlight`, `int highlightedId`, `int skinnedCount; const int MaxSkins` (was :1083-1087)
- `void Tint(GameObject go, Color c)` (was :1089-1100)
- `static float ThicknessOf(Renderer r)` (was :1104-1110)
- `void BuildHaze()` (was :1114-1132)
- `static Material _hazeMat;` + `static Material HazeSprite()` (was :1134-1147)
- `void ApplyHighlight(int id, float v)` (was :939-951)

- [ ] **Step 8: Compile**

Run `check_compile_errors`.
Expected: no errors. If "name does not exist" appears, a stray `avatars`/`haze`/`HuntFlashAt`/`ApplyHighlight`/`MakeAvatar`/`Tint`/`CreatureMat` reference was missed — grep `OceanColony.cs` for each token and route it through `_avatars` or delete it.

- [ ] **Step 9: Verify byte-identical (the load-bearing check)**

`play_game` (seed 20260621, analytics closed, **camera not moved**) ~50 s → capture/strip `[LIFE]` → run `GoldenMasterDeterminismTests` (the Task-0 golden master), expect green.
Expected: **identical** line sequence. The avatar subsystem draws no sim RNG, and the `e.pos` write-back, the `Move`-gate, and the hunt-flash were relocated verbatim, so the census must be unchanged.
If it differs: the most likely cause is a changed avatar-set membership or a dropped `e.pos` write-back — re-check Step 4's `Sync` body against the original loop line-for-line. `stop_game`.

- [ ] **Step 10: Perf sanity (no regression)**

`play_game`, run `get_worst_gc_frames` and `get_worst_cpu_frames`. Expected: no new per-frame allocation or CPU spike vs. before (the code is relocated, not changed). `stop_game`.

- [ ] **Step 11: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "refactor: move the near-field avatar subsystem out of OceanColony into ColonyAvatars"
```

---

### Task 4: Introduce `IAvatarFactory` + `IAvatar` so `Sync` is unit-testable (byte-identical)

**Goal:** pull GameObject/physics construction (`SwimmerBuilder.Develop`, `CreatePrimitive`, `CreatureSkin`, `Object.Destroy`, `_skinnedCount`) out of `ColonyAvatars`, behind a factory, so the **membership lifecycle** in `Sync` (add / keep-hysteresis / cap / cull + the `e.pos` write-back) runs with no real GameObjects. Pure relocation of construction — same operations, new home — verified by the Task 0 golden master.

**Files:** Modify `Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs`; modify `OceanColony.Start` (the `new ColonyAvatars(...)` call).

**Interfaces:**

```csharp
// A near-field body handle: exactly what Sync touches on an avatar (no GameObject leaks to Sync).
public interface IAvatar
{
    bool IsAlive { get; }                    // was: sw != null
    Vector3 Center { get; }                  // was: SwimCenter(sw)
    void ClampBelowSurface(float seaY);      // was: the per-rigidbody over-surface push-down loop
    Vector3 DesiredHeading { set; }          // was: sw.desiredHeading = ...
    Vector3 WaterVel { set; }                // was: sw.waterVel = ...
}
public interface IAvatarFactory
{
    IAvatar Make(Ent e);                     // was: MakeAvatar(e)
    void Destroy(IAvatar a);                 // was: skin-return + _skinnedCount-- + Object.Destroy(sw.gameObject)
}
```

- [ ] **Step 1:** Add `SwimmerAvatar : IAvatar` wrapping a `Swimmer` — `IsAlive` = the underlying `Swimmer != null`; `Center` = the `SwimCenter` centroid; `ClampBelowSurface` = the existing per-rigidbody push-down loop from `Sync`; `DesiredHeading`/`WaterVel` set the `Swimmer` fields.

- [ ] **Step 2:** Add `SwimmerAvatarFactory : IAvatarFactory` holding `readonly Transform _root` + `int _skinnedCount`. `Make` = the verbatim body of the old `MakeAvatar` (Develop, name, parent, guild/hunter tint, `CreatureSkin.Build` under `MaxSkins`, `Tint`) returning `new SwimmerAvatar(sw)`. `Destroy` = the cull body (skin return, `_skinnedCount--`, `Object.Destroy(go)`). Move `MakeAvatar`/`Tint`/`ThicknessOf`/`CreatureMat`/`ID_*`/`_skinnedCount`/`MaxSkins` into the factory.

- [ ] **Step 3:** `ColonyAvatars` ctor becomes `ColonyAvatars(Transform root, IAvatarHost host, IAvatarFactory factory)`; store `_factory`. Change the dictionary to `Dictionary<int, IAvatar>`. In `Sync`: `_factory.Make(e)` replaces `MakeAvatar(e)`; the physics→data write-back block becomes —

```csharp
if (a.IsAlive) { e.pos = a.Center; if (e.pos.y > seaY - 1.5f) { a.ClampBelowSurface(seaY); e.pos.y = seaY - 1.5f; } a.DesiredHeading = _host.FoodHeading(e); a.WaterVel = _host.CurrentVel(e.pos); }
```

— and the cull loop calls `_factory.Destroy(a)`. Haze + hunt-flash stay in `ColonyAvatars`.

- [ ] **Step 4:** In `OceanColony.Start`: `var avatarFactory = new SwimmerAvatarFactory(transform); _avatars = new ColonyAvatars(transform, this, avatarFactory);`

- [ ] **Step 5:** `check_compile_errors`, run `GoldenMasterDeterminismTests` (must be **green** — proves the construction relocation is byte-neutral), perf sanity (`get_worst_gc_frames`), commit:

```bash
git add Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "refactor: IAvatarFactory/IAvatar seam — Sync membership testable without GameObjects"
```

---

### Task 5: EditMode unit test — `ColonyAvatars.Sync` add/cull lifecycle via fakes

**Goal:** the first true unit test of extracted sim logic — membership against plain `Ent` lists, a fake factory, a fake host, stub avatars. Zero GameObjects, zero physics, EditMode.

**Files:** Create `Assets/ProceduralWorld/Tests/ColonyAvatarsSyncTests.cs` (in the Tests asmdef from Task 0).

> **Ctor caveat:** `ColonyAvatars`'s ctor calls `BuildHaze()`, which instantiates a `ParticleSystem` and cannot run with a `null` root. Before this task, make `BuildHaze()` null-`root`-safe (`if (_root == null) return;`) or inject a no-op haze, so the ctor runs headless.

```csharp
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
```

- [ ] **Step 1:** Write the test file above. Adjust the exact hysteresis boundary numbers to the real `keepR = nearRadius*1.15` once running.
- [ ] **Step 2:** `check_compile_errors`, run the EditMode tests **green**, commit:

```bash
git add Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs Assets/ProceduralWorld/Tests/ColonyAvatarsSyncTests.cs
git commit -m "test: EditMode unit tests for ColonyAvatars.Sync lifecycle (fakes, no GameObjects)"
```

---

## Self-Review

- **Spec coverage:** Implements the spec's "A0 inert extraction — `ColonyAvatars`" via genuine class extraction (not partial classes), behind the spec's defined-interface principle (`IAvatarHost`), verified by the spec's seed-locked-diff method. The `Ent` promotion (Task 1) is the spec's `ColonyState` seed.
- **Placeholder scan:** none — every step shows the exact code or the exact tokens to change, with verbatim source.
- **Type consistency:** `IAvatarHost`/`ColonyAvatars` signatures (Task 2) match the call sites wired in Task 3 (`Sync(pop, viewer.position, nearRadius, maxAvatars, plankton)`, `Has`, `HuntFlashAt`, `SetHighlight`); `Ent` is the single type from Task 1.
- **Determinism:** the subsystem draws no `rng`; the two sim couplings (`e.pos` write-back, `Move`-gate at :1270, hunt-flash at :1437) are relocated verbatim and re-verified by the byte-identical `[LIFE]` diff at each task.

## Next plan (not in scope here)

`ColonyInspector` extraction (`OnGUI`/`UpdateInspector`/`PickNearest`/`StillPickable`/inspect-warp), then `ColonyAnalytics`/`Census` behind a read-only view, then (A1) `Genotype`/`TraitMath`, then the `PopulationSim` carve-out. Each follows this same Task-0-baseline → extract → seed-locked-diff pattern.
