using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // SP1 W3: near-camera RENDER overlay for the embodied (smallWorld) config. Owns one GameObject rig per near
    // creature, bound to that creature's e.body (a sim-only SteerableEbtBody). Each frame it READS the body's live
    // segment pose (Sim.FillSegmentPoses) + COM and drives the bone Transforms -- it NEVER writes e.body / e.pos, so
    // it cannot perturb the deterministic fixed-step sim (render can run at variable framerate safely). Far creatures
    // get NO rig ("far = undrawn"); maxRender caps the drawn set -- the GPU win vs drawing all ~600. The mesh build is
    // the same as EbtAvatarFactory's (which the split orphans -- Sync is gated off under smallWorld; retired at Task 4).
    internal sealed class CreatureRender
    {
        readonly Transform _parent;
        static Material _mat;
        int _skinnedCount;
        const int MaxSkins = 18;
        static readonly int ID_GuildColor = Shader.PropertyToID("_GuildColor");
        static readonly int ID_Thickness  = Shader.PropertyToID("_Thickness");

        static readonly int ID_Highlight  = Shader.PropertyToID("_Highlight");

        sealed class Rig
        {
            public GameObject go;
            public Transform[] bones;
            public Vector3[] bonePos;
            public Quaternion[] boneRot;
            public SkinnedMeshRenderer smr;
            public Renderer[] renderers;   // cached at Build for the inspector highlight (avoid per-frame GetComponentsInChildren)
        }
        readonly Dictionary<int, Rig> _rigs = new Dictionary<int, Rig>();
        int _highlightedId = -1;
        readonly MaterialPropertyBlock _hlMpb = new MaterialPropertyBlock();
        readonly HashSet<int> _near = new HashSet<int>();
        readonly List<int> _cull = new List<int>();

        internal CreatureRender(Transform parent) { _parent = parent; }
        internal int DrawnCount => _rigs.Count;

        // SP2 inspector support (embodiment has no legacy avatars): ColonyInspector routes HasAvatar/SetHighlight here
        // under smallWorld, so picking + highlight work against the near-camera creatures that are actually drawn.
        internal bool Has(int id) => _rigs.ContainsKey(id);
        internal void SetHighlight(int id) => _highlightedId = id;   // applied per-rig in Pump so it survives rig rebuild/cull

        // Update (variable framerate) -- RENDER ONLY. Add rigs for near creatures (capped at maxRender), pump each
        // rig's bones from the live body pose, cull rigs that left range or whose creature died (e.body released).
        public void Sync(List<Ent> pop, Vector3 camPos, float nearRadius, int maxRender)
        {
            float addR2 = nearRadius * nearRadius, keepR2 = (nearRadius * 1.15f) * (nearRadius * 1.15f);   // hysteresis (matches ColonyAvatars)
            _near.Clear();
            for (int i = 0; i < pop.Count; i++)
            {
                var e = pop[i];
                if (e.body == null) continue;
                float d2 = (e.pos - camPos).sqrMagnitude;
                if (d2 >= keepR2) continue;
                _near.Add(e.id);
                if (_rigs.TryGetValue(e.id, out var rig)) Pump(rig, e);
                else if (d2 < addR2 && _rigs.Count < maxRender) { var r = Build(e); if (r != null) { _rigs[e.id] = r; Pump(r, e); } }
            }
            _cull.Clear();
            foreach (var kv in _rigs) if (!_near.Contains(kv.Key)) _cull.Add(kv.Key);
            for (int i = 0; i < _cull.Count; i++) { DestroyRig(_rigs[_cull[i]]); _rigs.Remove(_cull[i]); }
        }

        void Pump(Rig rig, Ent e)
        {
            e.body.Sim.FillSegmentPoses(rig.bonePos, rig.boneRot);
            rig.go.transform.position = e.body.Center;   // move the PARENT first so the child world poses below land exactly
            for (int j = 0; j < rig.bones.Length; j++)
                if (rig.bones[j] != null) rig.bones[j].SetPositionAndRotation(rig.bonePos[j], rig.boneRot[j]);
            // inspector highlight (re-applied each frame so it survives a rig rebuild/cull); glows the selected creature
            float hl = (e.id == _highlightedId) ? 1f : 0f;
            if (rig.renderers != null)
                for (int j = 0; j < rig.renderers.Length; j++)
                {
                    var rd = rig.renderers[j]; if (rd == null) continue;
                    rd.GetPropertyBlock(_hlMpb); _hlMpb.SetFloat(ID_Highlight, hl); rd.SetPropertyBlock(_hlMpb); _hlMpb.Clear();
                }
        }

        Rig Build(Ent e)
        {
            var segs = SwimEval.Reconstruct(e.genome, out int tail);   // pure/RNG-free; same genome the body was built from
            if (segs.Count == 0) return null;
            var root = new GameObject("EbtRender");
            root.transform.SetParent(_parent, true);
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
            var builds = new List<PartBuild>(segs.Count);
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
            return new Rig { go = root, bones = bones, bonePos = new Vector3[segs.Count], boneRot = new Quaternion[segs.Count], smr = smr, renderers = root.GetComponentsInChildren<Renderer>() };
        }

        void DestroyRig(Rig r)
        {
            if (r.smr != null && r.smr.sharedMesh != null) { CreatureSkin.Return(r.smr.sharedMesh); _skinnedCount--; }
            if (r.go != null) Object.Destroy(r.go);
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
