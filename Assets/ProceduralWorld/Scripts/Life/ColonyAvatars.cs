using System.Collections.Generic;
using UnityEngine;
using ProceduralWorld;   // PlanktonField lives in namespace ProceduralWorld (not .Life)

namespace ProceduralWorld.Life
{
    // The simulation provides navigation + sea level to the near-field bodies through this seam.
    internal interface IAvatarHost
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
    internal class ColonyAvatars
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
