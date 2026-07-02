using UnityEngine;

namespace ProceduralWorld.Life
{
    // A deterministic, self-steering rigid-body EBT swimmer behind the IAvatar seam (STEP 2a: yaw-only,
    // horizontal plane). NO GameObject / PhysX -- it wraps a SwimEval.Sim live body advanced on the colony's
    // fixed step (ColonyAvatars.FixedTick). Turning EMERGES from the asymmetric-gait force law; the P-controller
    // (LatchTurnCmd, steering on the COM travel direction) only biases the gait. Spec §7 (wrapper), §6.1/§6.3.
    internal sealed class SteerableEbtBody : IAvatar
    {
        readonly SwimEval.Sim _sim;
        Vector3 _waterVel;
        bool _alive = true;

        // Fixed-Dt ACCUMULATOR (spec §6.1, adapted to this project's clock): the eval Dt = 1/120 s does NOT
        // divide the project's fixedDeltaTime (0.02 s) into a whole N, so a fixed N would run the near body off
        // world time. Instead carry the sub-Dt remainder and run floor(accum / Dt) substeps per Tick -- a
        // DETERMINISTIC 2,2,3,... pattern (averaging 2.4) for the constant fixedDeltaTime, so the body advances
        // real time exactly while every substep is the eval-identical Dt. Per-body state; constant fixedDt =>
        // bit-reproducible substep sequence.
        float _accum;

        // Render (optional): a flat GameObject hierarchy -- one bone Transform per segment under _renderRoot --
        // driven each frame from the Sim pose. NULL for the GameObject-free unit tests (sim-only ctor).
        readonly GameObject _renderRoot;
        readonly Transform[] _bones;
        readonly Vector3[] _bonePos;
        readonly Quaternion[] _boneRot;
        readonly SkinnedMeshRenderer _smr;

        internal SteerableEbtBody(SwimEval.Sim sim) { _sim = sim; }   // sim-only (tests): no render

        internal SteerableEbtBody(SwimEval.Sim sim, GameObject renderRoot, Transform[] bones)
            : this(sim, renderRoot, bones, null) { }

        internal SteerableEbtBody(SwimEval.Sim sim, GameObject renderRoot, Transform[] bones, SkinnedMeshRenderer smr)
        {
            _sim = sim; _renderRoot = renderRoot; _bones = bones; _smr = smr;
            _bonePos = new Vector3[bones.Length];
            _boneRot = new Quaternion[bones.Length];
        }

        internal GameObject RenderRoot => _renderRoot;

        internal SkinnedMeshRenderer Smr => _smr;

        internal SwimEval.Sim Sim => _sim;

        // Mechanical work the body has done on the fluid so far (shed-wake KE + axial-drag dissipation),
        // accumulated by StepLive. SP2 debits energy from this; here it is exposed but consumed by nothing.
        internal float WorkDone => _sim.LiveWork;
        internal float YawRate => _sim.OmegaNow();                                  // rad/s (yaw)
        internal float Speed => _sim.Velocity.magnitude;                            // m/s (COM), INSTANTANEOUS -- misleading for a turning/circling body (H4)
        internal float OmegaRatio => Mathf.Abs(_sim.OmegaNow()) / SwimEval.Sim.MaxOmegaBackstop;   // |ω|/MaxOmega -- must stay < 1 (drag-set turns, §11.1)

        // [EBT] instrumentation (H4, telemetry only): windowed NET COM displacement / time, apples-to-apples
        // with SwimEval.Sim's Evaluate() cruiseSpeed (net displacement over its 5 s MeasureSeconds window,
        // not an instantaneous |v|). A circling body can hold a high instantaneous Speed while its net
        // displacement -- and this readout -- stays near zero, so this is the honest field cruise number; Speed
        // alone can never again be mistaken for over-thrust. Window timing accumulates off the fixed-step `Dt`
        // passed into Tick (deterministic, no Time.* here); the value updates once per CLOSED window and holds
        // between closes (a render-time readout is fine -- diagnostic-only, never fed back into `_sim`).
        const float NetCruiseWindowSeconds = 5f;   // mirrors SwimEval.Sim's private MeasureSeconds (the eval's measure window)
        Vector3 _netWindowStart;
        float _netWindowElapsed;
        bool _netWindowInit;
        float _netCruise;
        internal float NetCruise => _netCruise;    // m/s, |ΔCOM| / Δt over the last CLOSED window (0 until the first window closes)

        public bool IsAlive => _alive;
        internal void Kill() => _alive = false;

        // COM-direct (spec §11.3): the live Sim tracks the COM in _xCom, so this is the body's world position.
        public Vector3 Center => _sim.ComNow();

        public Vector3 DesiredHeading { set => _sim.SetDesiredHeading(value); }
        public Vector3 WaterVel { set { _waterVel = value; _sim.SetWaterVel(value); } }

        // Deterministic fixed-step advance (spec §6.3, 2a horizontal subset). Latch the P-controller ONCE per
        // Tick (re-deriving per substep would make the policy input non-constant as the body rotates), then run
        // the accumulated whole-Dt substeps, carrying the passive water transport into the COM each substep
        // (drift is transport into _xCom, NOT a _vCom impulse the drag would fight -- spec §6.3).
        public void Tick(float fixedDt)
        {
            _sim.LatchTurnCmd();
            _accum += fixedDt;
            int steps = (int)(_accum / SwimEval.Dt);
            _accum -= steps * SwimEval.Dt;
            for (int k = 0; k < steps; k++)
            {
                _sim.StepLive();
                _sim.AddWorldDrift(_waterVel * SwimEval.Dt);
            }
            TickNetCruise(fixedDt);
        }

        // [EBT] instrumentation (H4): advance the net-displacement window by the same fixedDt Tick was driven
        // with (not Time.*), and close+re-open the window once it reaches NetCruiseWindowSeconds. Read-only on
        // `_sim` (Center is a pure COM read) -- no dynamics change, cannot perturb the trajectory hash.
        void TickNetCruise(float fixedDt)
        {
            if (!_netWindowInit) { _netWindowStart = Center; _netWindowInit = true; return; }
            _netWindowElapsed += fixedDt;
            if (_netWindowElapsed >= NetCruiseWindowSeconds)
            {
                Vector3 now = Center;
                _netCruise = (now - _netWindowStart).magnitude / _netWindowElapsed;
                _netWindowStart = now;
                _netWindowElapsed = 0f;
            }
        }

        // Render pump (called from ColonyAvatars.Sync, Update): drive each bone Transform from the deterministic
        // Sim pose, and keep the render root at the COM so the (static-bounds) renderer never false-culls. Render
        // ONLY -- reads sim state, writes Transforms; never the reverse. No-op when there is no render (tests).
        public void SyncRender()
        {
            if (_renderRoot == null) return;
            _sim.FillSegmentPoses(_bonePos, _boneRot);
            _renderRoot.transform.position = _sim.ComNow();   // move the PARENT first, so the child bones' world poses below land exactly (setting a child's world pose is relative to the current parent)
            for (int j = 0; j < _bones.Length; j++)
                if (_bones[j] != null) _bones[j].SetPositionAndRotation(_bonePos[j], _boneRot[j]);
        }

        // Depth safety clamp (matches SwimmerAvatar / Move): keep the COM below the surface. In 2a there is no
        // vertical DOF (_vCom.y == 0), so the COM holds its spawn depth -- this only bites if spawned too shallow.
        public void ClampBelowSurface(float seaY) => _sim.ClampColumn(seaY - 320f, seaY - 1.5f);

        static readonly int ID_Highlight = Shader.PropertyToID("_Highlight");
        public void SetHighlight(float v)
        {
            if (_renderRoot == null) return;
            var mpb = new MaterialPropertyBlock();
            foreach (var r in _renderRoot.GetComponentsInChildren<Renderer>()) { r.GetPropertyBlock(mpb); mpb.SetFloat(ID_Highlight, v); r.SetPropertyBlock(mpb); mpb.Clear(); }
        }
    }

    // Builds SteerableEbtBody instances from an Ent's genome -- PURE / deterministic, NO GameObjects/PhysX and
    // NO navigation draw. FoodHeading draws navRng and MUST stay on the fixed step (spec §6.5, the core coupling
    // bug), so the initial facing is a fixed default (+Z); the P-controller aims the body at food on the first
    // FixedTick. Spec §7.
    internal sealed class EbtAvatarFactory : IAvatarFactory
    {
        readonly Transform _root;   // null => headless (unit tests); non-null => build a render body
        static Material _mat;

        int _skinnedCount;
        const int MaxSkins = 18;
        static readonly int ID_GuildColor = Shader.PropertyToID("_GuildColor");
        static readonly int ID_Thickness  = Shader.PropertyToID("_Thickness");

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
            var builds = new System.Collections.Generic.List<PartBuild>(segs.Count);
            for (int j = 0; j < segs.Count; j++)
                builds.Add(new PartBuild { gene = segs[j].gene, xf = bones[j], rb = null, parentIndex = segs[j].parentIndex, depth = segs[j].depth, side = segs[j].side });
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
        }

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
}
