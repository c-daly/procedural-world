# SP0b — Render Skin for the Embodied EBT Body Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make the headless deterministic EBT body (SP0a) *visible* — give each near-field `SteerableEbtBody` a render skin driven each frame from the Sim's per-segment pose, so an embodied creature (Sir Robin) is drawn swimming, without any GameObject or PhysX feeding back into the deterministic sim.

**Architecture:** The near-field render path already lofts a smooth `SkinnedMeshRenderer` (`CreatureSkin`) over the *part rigidbody transforms* of a PhysX `Swimmer`. An EBT body has no GameObjects — just the pure `SwimEval.Sim` pose arrays. So we build the *same flat GameObject hierarchy minus physics* (one bone Transform per segment under a root), and each render frame pump each bone's world pose from `Sim.FillSegmentPoses` (deterministic sim → render; never the reverse). Task 1 lands a visible per-segment ellipsoid body; Task 2 lofts the `CreatureSkin` skin over those bones; Task 3 adds tint / highlight / skin-budget behind `IAvatar`.

**Tech Stack:** Unity C# (`ProceduralWorld.Life`). EditMode tests for the pure pose math (`SwimEval.FillSegmentPoses`); the render itself is **visual USER-RUN** (fly the camera to a cluster with `useEbtBodies=true`). Coplay `check_compile_errors` per task.

## Global Constraints

*(Every task's requirements implicitly include this section.)*

- **BYTE-IDENTICAL golden preserved.** All SP0b code runs ONLY for a live near-field `SteerableEbtBody` (i.e. `useEbtBodies=true` AND `maxAvatars>0`). At `maxAvatars=0` (the golden, `seed=20260621`, D=39) `_avatars` is empty → no avatar, no render. At `useEbtBodies=false` the factory makes `SwimmerAvatar`s and no EBT render code runs. Golden USER-RUN each render-behaviour task (should be trivially identical).
- **Render is one-way and never feeds the sim.** Bones are driven FROM `Sim` pose; nothing reads a Transform back into sim state. The render pump runs in `Sync` (Update, variable framerate) — that is fine because it only reads the deterministic sim pose. No `Time.*` in sim logic; no new RNG.
- **`SwimEval` stays Unity-LIGHT.** The pose accessor added to `Sim` uses `Vector3`/`Quaternion`/`Mathf` ONLY (it fills caller-owned `Vector3[]`/`Quaternion[]`); no `Transform`/`GameObject`/render type enters `SwimEval.cs`.
- **The GameObject-free unit tests stay green.** `SteerableEbtBodyTests` / `EbtBodyDeterminismTests` construct `EbtAvatarFactory` and `SteerableEbtBody` with NO scene. Keep a render-free construction path (a null render root) so those tests build no GameObjects and still pass.
- Targeted `git add` (only the named files); no attribution trailers. Branch `embodied-substrate`. Forward-only render.

---

## File Structure

- **Modify `Assets/ProceduralWorld/Scripts/Life/SwimEval.cs`** — add `PartGene gene` to `Segment` (set in `BuildPart`); add `Sim.SegCount` + `Sim.FillSegmentPoses(Vector3[] pos, Quaternion[] rot)` (live-path world poses, Unity-light).
- **Modify `Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs`** — add `void SyncRender()` to `IAvatar` (no-op on `SwimmerAvatar`); call it from `Sync`; `EbtAvatarFactory` gains an optional render root + builds/destroys the render objects; add `void SetHighlight(float)` to `IAvatar`; route `ApplyHighlight` through it.
- **Modify `Assets/ProceduralWorld/Scripts/Life/SteerableEbtBody.cs`** — hold the render root + bones (nullable); implement `SyncRender` (pump bones from `Sim.FillSegmentPoses`, root follows COM) and `SetHighlight`; a render-aware constructor.
- **Modify `Assets/ProceduralWorld/Scripts/Life/CreatureSkin.cs`** — bind bones via `builds[i].xf` instead of `builds[i].rb.transform` (Task 2).
- **Modify `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs`** — pass the colony `transform` to `EbtAvatarFactory` in the gated factory swap.
- **Modify `Assets/ProceduralWorld/Tests/EbtBodyDeterminismTests.cs`** — a `FillSegmentPoses` correctness test.

---

## Task 1: Visible per-segment ellipsoid body driven by the Sim pose

**Files:**
- Modify: `SwimEval.cs` (`Segment` struct; `BuildPart`; `Sim` accessor)
- Modify: `SteerableEbtBody.cs` (render fields + `SyncRender` + render ctor + `EbtAvatarFactory` render build/destroy)
- Modify: `ColonyAvatars.cs` (`IAvatar.SyncRender`; `SwimmerAvatar.SyncRender`; `Sync` call)
- Modify: `OceanColony.cs` (factory ctor arg)
- Test: `EbtBodyDeterminismTests.cs`

**Interfaces — Produces:** `SwimEval.Segment.gene`; `Sim.SegCount`; `Sim.FillSegmentPoses(Vector3[],Quaternion[])`; `IAvatar.SyncRender()`; `EbtAvatarFactory(Transform root)` (root nullable) + a render-aware `SteerableEbtBody` ctor.

- [ ] **Step 1: Write the failing test** — append to `EbtBodyDeterminismTests.cs` (uses existing `Seg`/`Swimmer`/`Vec()` helpers):

```csharp
        [Test]
        public void EbtBody_FillSegmentPoses_MatchesComAndSegmentCount()
        {
            var segs = SwimEval.Reconstruct(Swimmer(), out int tail);
            SwimEval.CenterOfMass(segs, out float mBody);
            Vector3 spawn = new Vector3(5f, -2f, 7f);
            var sim = SwimEval.Sim.CreateLive(segs, tail, mBody, 2f, Vector3.forward, spawn);

            Assert.That(sim.SegCount, Is.EqualTo(segs.Count), "one pose per reconstructed segment");
            var pos = new Vector3[sim.SegCount]; var rot = new Quaternion[sim.SegCount];
            sim.FillSegmentPoses(pos, rot);

            // At t=0 (before any StepLive) the mass-weighted mean of the segment world positions is the COM (spawn).
            Vector3 mean = Vector3.zero; float mt = 0f;
            for (int j = 0; j < segs.Count; j++) { mean += segs[j].mass * pos[j]; mt += segs[j].mass; }
            mean /= Mathf.Max(mt, 1e-6f);
            Assert.That(mean, Is.EqualTo(sim.ComNow()).Using(Vec()), "mass-weighted mean of segment world poses == COM");
            Assert.That(sim.ComNow(), Is.EqualTo(spawn).Using(Vec()), "COM seeded at spawn");

            // deterministic: two fills are bit-identical
            var pos2 = new Vector3[sim.SegCount]; var rot2 = new Quaternion[sim.SegCount];
            sim.FillSegmentPoses(pos2, rot2);
            for (int j = 0; j < segs.Count; j++) Assert.That(pos2[j], Is.EqualTo(pos[j]).Using(Vec()));
        }
```

- [ ] **Step 2: Run, verify it FAILS** (USER-RUN EditMode): `Sim` has no `SegCount`/`FillSegmentPoses`, `Segment` has no `gene` — compile error.

- [ ] **Step 3: Add `Segment.gene`.** In `SwimEval.cs`, add to the `Segment` struct (after `isTail`):

```csharp
            public bool isTail;           // the trailing edge (posterior-most segment, largest +z reach)
            public PartGene gene;         // the source part gene (render/skin metadata: size, type); no float coupling
```

And set it in `BuildPart`'s `ctx.segs.Add(new Segment { ... })`, adding one line to the initializer:

```csharp
                hasJoint = hasJoint,
                isTail = false,
                gene = p,
```

- [ ] **Step 4: Add the pose accessor to `Sim`.** In `SwimEval.cs`, next to `OmegaNow()` / `MaxTurnCmd`:

```csharp
            // Segment count (== reconstructed parts). Render/skin bone count.
            internal int SegCount => _pos.Length;

            // Fill the per-segment WORLD pose for the LIVE path (COM-direct), Unity-light (writes caller arrays).
            // World pos = COM + orientation*(bodyFrameSegPos - bodyFrameCom); world rot = orientation*bodyFrameSegRot.
            // Reads the current gait pose (set by the last Pose(_t) in StepLive). Render-only accessor.
            internal void FillSegmentPoses(Vector3[] pos, Quaternion[] rot)
            {
                Vector3 comBF = Vector3.zero;
                for (int j = 0; j < _segs.Count; j++) comBF += _segs[j].mass * _pos[j];
                comBF = _mBody > 1e-6f ? comBF / _mBody : Vector3.zero;
                for (int j = 0; j < _pos.Length; j++)
                {
                    pos[j] = _xCom + _orientation * (_pos[j] - comBF);
                    rot[j] = _orientation * _rot[j];
                }
            }
```

- [ ] **Step 5: Run, verify it PASSES** (USER-RUN). Also confirm `SwimEvalTests` + the rest of `EbtBodyDeterminismTests` stay green (the `gene` field is additive; no float op changes).

- [ ] **Step 6: Add the render layer to `SteerableEbtBody`.** In `SteerableEbtBody.cs`, add render fields + a render ctor + `SyncRender` (the existing sim-only ctor stays for tests):

```csharp
        readonly SwimEval.Sim _sim;
        Vector3 _waterVel;
        bool _alive = true;
        float _accum;

        // Render (optional): a flat GameObject hierarchy -- one bone Transform per segment under _renderRoot --
        // driven each frame from the Sim pose. NULL for the GameObject-free unit tests (sim-only ctor).
        readonly GameObject _renderRoot;
        readonly Transform[] _bones;
        readonly Vector3[] _bonePos;
        readonly Quaternion[] _boneRot;

        internal SteerableEbtBody(SwimEval.Sim sim) { _sim = sim; }   // sim-only (tests): no render

        internal SteerableEbtBody(SwimEval.Sim sim, GameObject renderRoot, Transform[] bones)
        {
            _sim = sim; _renderRoot = renderRoot; _bones = bones;
            _bonePos = new Vector3[bones.Length];
            _boneRot = new Quaternion[bones.Length];
        }

        internal GameObject RenderRoot => _renderRoot;
```

Add `SyncRender` (after `Tick`):

```csharp
        // Render pump (called from ColonyAvatars.Sync, Update): drive each bone Transform from the deterministic
        // Sim pose, and keep the render root at the COM so the (static-bounds) renderer never false-culls. Render
        // ONLY -- reads sim state, writes Transforms; never the reverse. No-op when there is no render (tests).
        public void SyncRender()
        {
            if (_renderRoot == null) return;
            _sim.FillSegmentPoses(_bonePos, _boneRot);
            for (int j = 0; j < _bones.Length; j++)
                if (_bones[j] != null) _bones[j].SetPositionAndRotation(_bonePos[j], _boneRot[j]);
            _renderRoot.transform.position = _sim.ComNow();
        }
```

- [ ] **Step 7: Build/destroy the render objects in `EbtAvatarFactory`.** In `SteerableEbtBody.cs`, give `EbtAvatarFactory` an optional root and build ellipsoid bones:

```csharp
    internal sealed class EbtAvatarFactory : IAvatarFactory
    {
        readonly Transform _root;   // null => headless (unit tests); non-null => build a render body
        static Material _mat;

        internal EbtAvatarFactory() { _root = null; }
        internal EbtAvatarFactory(Transform root) { _root = root; }

        public IAvatar Make(Ent e)
        {
            var segs = SwimEval.Reconstruct(e.genome, out int tail);
            SwimEval.CenterOfMass(segs, out float mBody);
            var sim = SwimEval.Sim.CreateLive(segs, tail, mBody, e.genome.swimFreq, Vector3.forward, e.pos);
            if (_root == null) return new SteerableEbtBody(sim);   // headless (tests)

            var root = new GameObject("EbtSwimmer");
            root.transform.SetParent(_root, true);
            root.transform.SetPositionAndRotation(e.pos, Quaternion.identity);
            var bones = new Transform[segs.Count];
            for (int j = 0; j < segs.Count; j++)
            {
                var go = CreatureMeshes.MakeSphereGO("EbtPart");
                go.transform.SetParent(root.transform, true);
                var g = segs[j].gene;
                float ey = (g.type == PartType.Surface) ? 0.1f : Mathf.Max(0.12f, g.size.y);
                go.transform.localScale = new Vector3(Mathf.Max(0.12f, g.size.x), ey, Mathf.Max(0.3f, g.size.z));
                go.GetComponent<Renderer>().sharedMaterial = Mat();
                bones[j] = go.transform;
            }
            return new SteerableEbtBody(sim, root, bones);
        }

        public void Destroy(IAvatar a)
        {
            if (a is SteerableEbtBody b)
            {
                b.Kill();
                if (b.RenderRoot != null) Object.Destroy(b.RenderRoot);
            }
        }

        static Material Mat()
        {
            if (_mat == null)
            {
                var sh = Shader.Find("ProceduralWorld/CreatureLit") ?? Shader.Find("Universal Render Pipeline/Lit");
                _mat = new Material(sh) { enableInstancing = true };
            }
            return _mat;
        }
    }
```

- [ ] **Step 8: Add `SyncRender` to the seam + call it in `Sync`.** In `ColonyAvatars.cs`, add to `IAvatar` (after `Tick`):

```csharp
        void Tick(float fixedDt);                // deterministic near-field fixed-step advance ...
        void SyncRender();                       // render-only per-frame pose pump (EBT bodies); PhysX Swimmers no-op
```

Add the no-op to `SwimmerAvatar` (after its `Tick`):

```csharp
        public void Tick(float fixedDt) { }
        public void SyncRender() { }             // PhysX drives the Swimmer's own part transforms
```

And call it in `Sync`'s per-avatar branch (extend the `if (a.IsAlive)` body added in SP0a):

```csharp
                if (_avatars.TryGetValue(e.id, out var a)) { if (a.IsAlive) { e.pos = a.Center; if (e.pos.y > seaY - 1.5f) { a.ClampBelowSurface(seaY); e.pos.y = seaY - 1.5f; } if (a is SwimmerAvatar) { a.DesiredHeading = _host.FoodHeading(e); a.WaterVel = _host.CurrentVel(e.pos); } a.SyncRender(); } }   // ... a.SyncRender() pumps EBT bones from the sim pose (render-only); Swimmer no-ops
```

- [ ] **Step 9: Pass the root to `EbtAvatarFactory`.** In `OceanColony.cs`, the gated factory swap:

```csharp
            IAvatarFactory avatarFactory = useEbtBodies
                ? (IAvatarFactory)new EbtAvatarFactory(transform)
                : new SwimmerAvatarFactory(transform);
```

- [ ] **Step 10: Compile + GOLDEN (USER-RUN).** Coplay `check_compile_errors` clean. `[LIFE]` census byte-identical at `maxAvatars=0` (no avatars → no render). *(Batched for the owner.)*

- [ ] **Step 11: Visual (USER-RUN).** `useEbtBodies=true`, `maxAvatars=8`, fly to a cluster: near creatures are drawn as a chain of ellipsoids that undulate and swim (Sir Robin, phase-1 look). Nothing throws; culling looks right (bodies stay visible as they move).

- [ ] **Step 12: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/SwimEval.cs Assets/ProceduralWorld/Scripts/Life/SteerableEbtBody.cs Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs Assets/ProceduralWorld/Tests/EbtBodyDeterminismTests.cs
git commit -m "feat(EBT render): visible per-segment ellipsoid body driven by the Sim pose (SegCount/FillSegmentPoses + SyncRender)"
```

---

## Task 2: Loft the `CreatureSkin` smooth skin over the EBT bones

**Files:**
- Modify: `CreatureSkin.cs` (bind via `.xf`)
- Modify: `SteerableEbtBody.cs` (`EbtAvatarFactory.Make` builds the skin; hold the `SkinnedMeshRenderer`)

**Interfaces — Consumes:** Task 1's `segs[j].gene`, the bone Transforms, `PartBuild`. **Produces:** a `SkinnedMeshRenderer` on the EBT render root.

- [ ] **Step 1: Decouple `CreatureSkin` from the Rigidbody.** In `CreatureSkin.cs:39`, bind via the transform field that both paths carry (`xf == rb.transform` for the PhysX path):

```csharp
                for (int i = 0; i < n; i++) { bones[i] = builds[i].xf; bind[i] = bones[i].worldToLocalMatrix * meshL2W; }
```

- [ ] **Step 2: Build the skin in `EbtAvatarFactory.Make`.** After the ellipsoid bone loop (Task 1 Step 7), before `return`, build `PartBuild`s (rb = null; `xf` = the bones) and loft the skin; disable the per-part `MeshRenderer`s when it succeeds (matching `SwimmerAvatarFactory`):

```csharp
            var builds = new System.Collections.Generic.List<PartBuild>(segs.Count);
            for (int j = 0; j < segs.Count; j++)
                builds.Add(new PartBuild { gene = segs[j].gene, xf = bones[j], rb = null, parentIndex = segs[j].parentIndex, depth = segs[j].depth, side = segs[j].side });
            SkinnedMeshRenderer smr = null;
            if (CreatureSkin.Build(builds, root.transform, Mat(), out smr))
                foreach (var mr in root.GetComponentsInChildren<MeshRenderer>()) mr.enabled = false;   // smooth skin replaces the ellipsoids
            return new SteerableEbtBody(sim, root, bones, smr);
```

- [ ] **Step 3: Hold the `smr` on `SteerableEbtBody`.** In `SteerableEbtBody.cs`, add an overload ctor that also stores the skinned renderer (for Task 3 highlight + the skin-return in Destroy):

```csharp
        readonly SkinnedMeshRenderer _smr;

        internal SteerableEbtBody(SwimEval.Sim sim, GameObject renderRoot, Transform[] bones)
            : this(sim, renderRoot, bones, null) { }

        internal SteerableEbtBody(SwimEval.Sim sim, GameObject renderRoot, Transform[] bones, SkinnedMeshRenderer smr)
        {
            _sim = sim; _renderRoot = renderRoot; _bones = bones; _smr = smr;
            _bonePos = new Vector3[bones.Length];
            _boneRot = new Quaternion[bones.Length];
        }

        internal SkinnedMeshRenderer Smr => _smr;
```

*(The `SkinnedMeshRenderer` follows the bones automatically each frame — `SyncRender` already moves the bones, so no extra pump is needed. The static generous `localBounds` set by `CreatureSkin.Build` + the root following the COM keep it from false-culling.)*

- [ ] **Step 4: Compile + Visual (USER-RUN).** `check_compile_errors` clean. `useEbtBodies=true`, fly to a cluster: the ellipsoid chain is replaced by ONE smooth skinned body that undulates. Golden unaffected (render-only, `maxAvatars=0` untouched).

- [ ] **Step 5: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/CreatureSkin.cs Assets/ProceduralWorld/Scripts/Life/SteerableEbtBody.cs
git commit -m "feat(EBT render): loft the CreatureSkin smooth skin over the EBT bones (bind via PartBuild.xf, no Rigidbody)"
```

---

## Task 3: Tint + highlight + skin-return budget behind `IAvatar`

**Files:**
- Modify: `ColonyAvatars.cs` (`IAvatar.SetHighlight`; `ApplyHighlight` routes through it; `SwimmerAvatar.SetHighlight`)
- Modify: `SteerableEbtBody.cs` (`SetHighlight`; `EbtAvatarFactory` tint + `MaxSkins` budget + skin-return in `Destroy`)

**Interfaces — Produces:** `IAvatar.SetHighlight(float)`.

- [ ] **Step 1: Add `SetHighlight` to the seam.** In `ColonyAvatars.cs`, add to `IAvatar`:

```csharp
        void SyncRender();                       // render-only per-frame pose pump ...
        void SetHighlight(float v);              // set the _Highlight shader prop on this body's renderers
```

Implement on `SwimmerAvatar` (moves the existing `ApplyHighlight` body onto the avatar):

```csharp
        public void SyncRender() { }
        static readonly int ID_Highlight = Shader.PropertyToID("_Highlight");
        public void SetHighlight(float v)
        {
            if (_sw == null) return;
            var mpb = new MaterialPropertyBlock();
            foreach (var r in _sw.GetComponentsInChildren<Renderer>()) { r.GetPropertyBlock(mpb); mpb.SetFloat(ID_Highlight, v); r.SetPropertyBlock(mpb); mpb.Clear(); }
        }
```

Route `ColonyAvatars.ApplyHighlight` through the seam (no hard-cast to `SwimmerAvatar`):

```csharp
        void ApplyHighlight(int id, float v)
        {
            if (id < 0) return;
            if (!_avatars.TryGetValue(id, out var a) || !a.IsAlive) return;
            a.SetHighlight(v);
        }
```

- [ ] **Step 2: Implement `SetHighlight` on `SteerableEbtBody`.** In `SteerableEbtBody.cs`:

```csharp
        static readonly int ID_Highlight = Shader.PropertyToID("_Highlight");
        public void SetHighlight(float v)
        {
            if (_renderRoot == null) return;
            var mpb = new MaterialPropertyBlock();
            foreach (var r in _renderRoot.GetComponentsInChildren<Renderer>()) { r.GetPropertyBlock(mpb); mpb.SetFloat(ID_Highlight, v); r.SetPropertyBlock(mpb); mpb.Clear(); }
        }
```

- [ ] **Step 3: Tint + skin budget + skin-return in `EbtAvatarFactory`.** In `SteerableEbtBody.cs`, mirror `SwimmerAvatarFactory`: an instance `_skinnedCount` + `const int MaxSkins = 18`; only loft the skin when under budget; tint the guild colour; return the mesh + decrement on `Destroy`:

```csharp
        int _skinnedCount;
        const int MaxSkins = 18;
        static readonly int ID_GuildColor = Shader.PropertyToID("_GuildColor");
        static readonly int ID_Thickness  = Shader.PropertyToID("_Thickness");
```

In `Make`, gate the skin loft on the budget and tint after building (replaces Task 2 Step 2's unconditional loft):

```csharp
            SkinnedMeshRenderer smr = null;
            if (_skinnedCount < MaxSkins && CreatureSkin.Build(builds, root.transform, Mat(), out smr))
            {
                _skinnedCount++;
                foreach (var mr in root.GetComponentsInChildren<MeshRenderer>()) mr.enabled = false;
            }
            int troph = TraitSchema.TrophyOf(e.eff);
            Color col = e.vent ? new Color(1f, 0.5f, 0.2f) : (troph == 2 ? new Color(0.82f, 0.85f, 0.92f) : new Color(0.45f, 0.85f, 0.55f));
            col = Color.Lerp(col, new Color(0.95f, 0.13f, 0.1f), Mathf.Clamp01(e.carnivory * 1.5f));
            Tint(root, col);
            return new SteerableEbtBody(sim, root, bones, smr);
```

Add `Tint` (mirrors `SwimmerAvatarFactory.Tint`) and make `Destroy` return the mesh + decrement:

```csharp
        public void Destroy(IAvatar a)
        {
            if (a is SteerableEbtBody b)
            {
                b.Kill();
                if (b.Smr != null && b.Smr.sharedMesh != null) { CreatureSkin.Return(b.Smr.sharedMesh); _skinnedCount--; }
                if (b.RenderRoot != null) Object.Destroy(b.RenderRoot);
            }
        }

        void Tint(GameObject go, Color c)
        {
            var mpb = new MaterialPropertyBlock();
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                r.GetPropertyBlock(mpb);
                mpb.SetColor(ID_GuildColor, c);
                mpb.SetFloat(ID_Thickness, r is SkinnedMeshRenderer ? 1f : 0.6f);
                r.SetPropertyBlock(mpb);
                mpb.Clear();
            }
        }
```

- [ ] **Step 4: Compile + Visual (USER-RUN).** `check_compile_errors` clean. Fly to a cluster: EBT bodies are guild-coloured (vent orange / snow pale / drifter green, hunters red-tinted); inspecting one highlights it; over `MaxSkins` bodies the excess fall back to ellipsoids; culling out of range returns the mesh (no leak). Golden unaffected.

- [ ] **Step 5: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs Assets/ProceduralWorld/Scripts/Life/SteerableEbtBody.cs
git commit -m "feat(EBT render): tint + highlight + skin-return budget behind IAvatar (generalize off SwimmerAvatar)"
```

---

## Self-Review

- **Spec coverage (§7 SP0b):** expose the Sim per-segment pose → Task 1 (`FillSegmentPoses`); pump into skin bones each frame → Task 1 (`SyncRender`) + Task 2 (the loft); generalize highlight + skin-return behind `IAvatar` → Task 3. ✓
- **Golden-safety:** every render path is gated by a live near-field `SteerableEbtBody` (needs `useEbtBodies=true` + `maxAvatars>0`); at `maxAvatars=0` there is no avatar, so no render — golden trivially identical. `Segment.gene` is additive (no float op). ✓
- **Unity-light `SwimEval`:** `FillSegmentPoses` writes caller `Vector3[]`/`Quaternion[]`; no Transform/GameObject in `SwimEval.cs`. ✓
- **Tests stay GameObject-free:** the sim-only `EbtAvatarFactory()` / `SteerableEbtBody(sim)` ctors build no render, so `SteerableEbtBodyTests`/`EbtBodyDeterminismTests` are unaffected; only `FillSegmentPoses` (pure) gets a new EditMode test. ✓
- **Placeholder scan:** every step shows the exact code. Visual verification is honestly marked USER-RUN (the render cannot be asserted in EditMode). ✓
- **Type consistency:** `Segment.gene`, `SegCount`/`FillSegmentPoses`, `SyncRender`/`SetHighlight` on `IAvatar` + both impls, `EbtAvatarFactory(Transform)`, `SteerableEbtBody(sim, root, bones[, smr])`, `RenderRoot`/`Smr`, `CreatureSkin` binding via `.xf`. Consistent across tasks. ✓
- **Scope:** render only. Vertical DOF, sensing, and everything else remain out (SP1+ / frontiers). ✓
