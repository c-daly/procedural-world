using System.Collections.Generic;
using UnityEngine;
using ProceduralWorld;   // PlanktonField lives in namespace ProceduralWorld (not .Life)

namespace ProceduralWorld.Life
{
    // The simulation provides navigation + sea level to the near-field bodies through this seam.
    internal interface IAvatarHost
    {
        Vector3 FoodHeading(Ent e);          // shared-navRng heading (Update path / SwimmerAvatars, FarTick.Move)
        Vector3 FoodHeadingFixed(Ent e);     // dedicated-ebtNavRng heading, drawn on the FIXED step (EBT bodies)
        Vector3 CurrentVel(Vector3 pos);
        float SeaY { get; }
    }

    // A near-field body handle: exactly what Sync touches on an avatar (no GameObject leaks to Sync).
    internal interface IAvatar
    {
        bool IsAlive { get; }                    // was: sw != null
        Vector3 Center { get; }                  // was: SwimCenter(sw)
        void ClampBelowSurface(float seaY);      // was: the per-rigidbody over-surface push-down loop
        Vector3 DesiredHeading { set; }          // was: sw.desiredHeading = ...
        Vector3 WaterVel { set; }                // was: sw.waterVel = ...
        void Tick(float fixedDt);                // deterministic near-field fixed-step advance (self-steering EBT bodies); PhysX Swimmers no-op (they self-tick in FixedUpdate)
        void SyncRender();                       // render-only per-frame pose pump (EBT bodies); PhysX Swimmers no-op
        void SetHighlight(float v);              // set the _Highlight shader prop on this body's renderers
    }

    internal interface IAvatarFactory
    {
        IAvatar Make(Ent e);       // was: MakeAvatar(e)
        void Destroy(IAvatar a);   // was: skin-return + _skinnedCount-- + Object.Destroy(sw.gameObject)
    }

    // Wraps a Swimmer for the IAvatar seam; the internal Sw property lets SwimmerAvatarFactory (same file)
    // reach the Swimmer's renderers/gameObject for skin-return + destroy without leaking Swimmer through the interface.
    internal class SwimmerAvatar : IAvatar
    {
        readonly Swimmer _sw;
        internal Swimmer Sw => _sw;

        public SwimmerAvatar(Swimmer sw) { _sw = sw; }

        public bool IsAlive => _sw != null;

        public Vector3 Center
        {
            get
            {
                if (_sw == null) return Vector3.zero;
                Vector3 c = Vector3.zero; int n = 0;
                for (int i = 0; i < _sw.drags.Count; i++) if (_sw.drags[i].rb != null) { c += _sw.drags[i].rb.position; n++; }
                return n > 0 ? c / n : _sw.transform.position;
            }
        }

        public void ClampBelowSurface(float seaY)
        {
            if (_sw == null) return;
            float over = Center.y - (seaY - 1.5f);
            if (over <= 0f) return;
            for (int k = 0; k < _sw.drags.Count; k++)
            {
                var prb = _sw.drags[k].rb;
                if (prb == null) continue;
                prb.position -= new Vector3(0f, over, 0f);
                var pv = prb.linearVelocity;
                if (pv.y > 0f) { pv.y = 0f; prb.linearVelocity = pv; }
            }
        }

        public Vector3 DesiredHeading { set { if (_sw != null) _sw.desiredHeading = value; } }
        public Vector3 WaterVel { set { if (_sw != null) _sw.waterVel = value; } }

        // No-op: a PhysX Swimmer integrates itself inside its own FixedUpdate; the colony's fixed-step
        // near-field drive (ColonyAvatars.FixedTick) only advances self-steering EBT bodies, never Swimmers.
        public void Tick(float fixedDt) { }
        public void SyncRender() { }             // PhysX drives the Swimmer's own part transforms

        static readonly int ID_Highlight = Shader.PropertyToID("_Highlight");
        public void SetHighlight(float v)
        {
            if (_sw == null) return;
            var mpb = new MaterialPropertyBlock();
            foreach (var r in _sw.GetComponentsInChildren<Renderer>()) { r.GetPropertyBlock(mpb); mpb.SetFloat(ID_Highlight, v); r.SetPropertyBlock(mpb); mpb.Clear(); }
        }
    }

    // Owns all GameObject/physics construction for near-field swimmers; holds _skinnedCount so
    // the skinned-body budget survives avatar rebuilds without touching ColonyAvatars or Sync.
    internal class SwimmerAvatarFactory : IAvatarFactory
    {
        readonly Transform _root;
        int _skinnedCount;
        const int MaxSkins = 18;   // cap concurrent skinned-loft bodies; the rest stay phase-1 ellipsoids

        static readonly int ID_GuildColor = Shader.PropertyToID("_GuildColor");
        static readonly int ID_Thickness  = Shader.PropertyToID("_Thickness");

        public SwimmerAvatarFactory(Transform root) { _root = root; }

        public IAvatar Make(Ent e)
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
            return new SwimmerAvatar(sw);
        }

        public void Destroy(IAvatar a)
        {
            if (!(a is SwimmerAvatar sa)) return;
            var sw = sa.Sw;
            if (sw != null)
            {
                var smr = sw.GetComponentInChildren<SkinnedMeshRenderer>();
                if (smr != null) { CreatureSkin.Return(smr.sharedMesh); _skinnedCount--; }
                Object.Destroy(sw.gameObject);
            }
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
    }

    // Owns the near-field LOD: which entities have a visible physics Swimmer body, building/culling them,
    // writing their physics position back into the data record, plus the ambient plankton haze and the
    // hunt-kill flash. Extracted from OceanColony 2026-06-26. Draws NO simulation rng -> cannot perturb
    // seeded draw-order; the only sim couplings are the e.pos write-back (here, in Sync) and the
    // FarTick Move-gate (OceanColony reads Has()).
    internal class ColonyAvatars
    {
        readonly Transform _root;
        readonly IAvatarHost _host;
        readonly IAvatarFactory _factory;
        readonly Dictionary<int, IAvatar> _avatars = new();
        readonly HashSet<int> _nearIds = new();
        readonly List<int> _toCull = new();
        ParticleSystem _haze;

        int _highlightedId = -1;

        // --- hunt-kill flash: a brief red pop at a NEAR-FIELD predation kill so kills read as events ---
        HuntFlash[] _flashPool; int _flashNext; const int FlashPoolN = 24;

        public ColonyAvatars(Transform root, IAvatarHost host, IAvatarFactory factory)
        {
            _root = root; _host = host; _factory = factory;
            BuildHaze();
        }

        public bool Has(int id) => _avatars.ContainsKey(id);
        public bool TryGet(int id, out IAvatar a) => _avatars.TryGetValue(id, out a);
        public int Count => _avatars.Count;

        // [EBT] instrumentation (diagnostic, order-independent): population count + mean WINDOWED net-displacement
        // cruise (H4: apples-to-apples with the eval's net-displacement cruiseSpeed -- a circling body cannot
        // inflate this) + mean instantaneous |vCom| + mean |yaw rate| + the worst |ω|/MaxOmega ratio across live
        // EBT bodies. The ratio must stay < 1 (turns are drag-set, §11.1).
        public void EbtStats(out int n, out float meanNetCruise, out float meanSpeed, out float meanAbsYaw, out float maxOmegaRatio)
        {
            n = 0; float sNetCruise = 0f, sSpeed = 0f, sYaw = 0f; maxOmegaRatio = 0f;
            foreach (var kv in _avatars)
                if (kv.Value is SteerableEbtBody b && b.IsAlive)
                {
                    n++; sNetCruise += b.NetCruise; sSpeed += b.Speed; sYaw += Mathf.Abs(b.YawRate);
                    if (b.OmegaRatio > maxOmegaRatio) maxOmegaRatio = b.OmegaRatio;
                }
            meanNetCruise = n > 0 ? sNetCruise / n : 0f;
            meanSpeed = n > 0 ? sSpeed / n : 0f;
            meanAbsYaw = n > 0 ? sYaw / n : 0f;
        }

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
                if (_avatars.TryGetValue(e.id, out var a)) { if (a.IsAlive) { e.pos = a.Center; if (e.pos.y > seaY - 1.5f) { a.ClampBelowSurface(seaY); e.pos.y = seaY - 1.5f; } if (a is SwimmerAvatar) { a.DesiredHeading = _host.FoodHeading(e); a.WaterVel = _host.CurrentVel(e.pos); } a.SyncRender(); } }   // ... a.SyncRender() pumps EBT bones from the sim pose (render-only); Swimmer no-ops
                else if (d2 < addR2 && _avatars.Count < maxAvatars) _avatars[e.id] = _factory.Make(e);
            }

            // Always reap avatars whose entity is no longer in range OR has died (orphans).
            _toCull.Clear();
            foreach (var kv in _avatars) if (!_nearIds.Contains(kv.Key)) _toCull.Add(kv.Key);
            for (int i = 0; i < _toCull.Count; i++)
            {
                var id = _toCull[i]; var a = _avatars[id];
                _factory.Destroy(a);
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

        // Deterministic fixed-step near-field drive, called from OceanColony.FixedUpdate BEFORE FarTick,
        // in pop[] order. Only self-steering EBT bodies are advanced here; PhysX Swimmers self-tick in
        // their own FixedUpdate and are skipped by type. At maxAvatars=0, _avatars is always empty and
        // this returns immediately -> golden byte-identical.
        public void FixedTick(List<Ent> pop, float fixedDt)
        {
            if (_avatars.Count == 0) return;   // nothing near-field (always true at maxAvatars=0) -> provably no side effects
            float seaY = _host.SeaY;
            for (int i = 0; i < pop.Count; i++)
            {
                var e = pop[i];
                if (!_avatars.TryGetValue(e.id, out var a) || !a.IsAlive) continue;
                if (a is SwimmerAvatar) continue;   // PhysX swimmers self-tick in their own FixedUpdate
                // Self-steering EBT body: latch navigation on the FIXED step (FoodHeadingFixed draws the DEDICATED
                // ebtNavRng -> the far-creature navRng order is invariant to embodiment), advance, then write the
                // physics COM back into the data record BEFORE FarTick reads e.pos.
                a.DesiredHeading = _host.FoodHeadingFixed(e);
                a.WaterVel = _host.CurrentVel(e.pos);
                a.Tick(fixedDt);
                e.pos = a.Center;
                if (e.pos.y > seaY - 1.5f) { a.ClampBelowSurface(seaY); e.pos.y = seaY - 1.5f; }
            }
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

        public void SetHighlight(int curId)
        {
            if (curId != _highlightedId) { ApplyHighlight(_highlightedId, 0f); _highlightedId = curId; }
            if (curId != -1) ApplyHighlight(curId, 1f);   // (re)apply each frame in case the avatar was rebuilt
        }

        void ApplyHighlight(int id, float v)
        {
            if (id < 0) return;
            if (!_avatars.TryGetValue(id, out var a) || !a.IsAlive) return;
            a.SetHighlight(v);
        }

        // The plankton made visible: a drifting green haze of motes in the surface layer around the player.
        void BuildHaze()
        {
            if (_root == null) return;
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
