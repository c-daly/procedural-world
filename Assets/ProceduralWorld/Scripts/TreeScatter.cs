using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProceduralWorld
{
    /// <summary>
    /// Scatters trees (real imported 3D models, combined per species per chunk) plus procedural
    /// props (cactus / dead shrub / boulder / bush) and grass billboards. Everything is gated by
    /// biome / slope / height and combined into a few meshes per chunk so it streams cheaply.
    /// </summary>
    public static class TreeScatter
    {
        /// <summary>One tree species, baked to normalised (base y=0, height 1) parts — one combined
        /// mesh per material so multi-material store trees (bark + alpha-cut leaves) render correctly.</summary>
        public struct BakedTree
        {
            public Mesh[] meshes;
            public Material[] mats;
            public bool Valid => meshes != null && meshes.Length > 0;
        }

        public struct Mats
        {
            public Material prop, grass;                          // procedural props + grass billboards
            public BakedTree oak, pine, palm, birch;             // baked tree species (multi-material capable)
            public Mesh[] rockMeshes;                            // baked store boulders (random variant per instance)
            public Material rockMat;
            public Mesh bushMesh;                                // baked store bush
            public Material bushMat;
            public GameObject wolfPrefab;                        // animated animal, instantiated (not combined)
            public GameObject mountainModel;                     // rocky outcrop mesh placed on high, steep ground
            public Material   waterMaterial;                     // lake surface material (per-chunk water mesh)
            public bool Any => prop || grass || oak.Valid || pine.Valid || palm.Valid || birch.Valid || rockMat || bushMat || wolfPrefab || mountainModel;
        }

        // Pick the cheapest real LOD mesh from an imported model's LODGroup (skipping the flat billboard
        // level). Distant procedural trees don't need LOD0 detail; this slashes the per-chunk vertex load.
        static HashSet<Renderer> PickLodRenderers(LODGroup lodGroup)
        {
            if (lodGroup == null) return null;
            var lods = lodGroup.GetLODs();
            if (lods.Length == 0) return null;
            int pick = 0;
            for (int i = lods.Length - 1; i >= 0; i--)
                if (lods[i].renderers != null && lods[i].renderers.Length > 0) { pick = i; break; }
            if (lods.Length >= 3 && pick == lods.Length - 1) pick = lods.Length - 2;  // avoid the billboard level
            var set = new HashSet<Renderer>();
            if (lods[pick].renderers != null)
                foreach (var r in lods[pick].renderers) if (r != null) set.Add(r);
            return set.Count > 0 ? set : null;
        }

        /// <summary>Bake an imported model into one normalised mesh (base at y=0, height 1) + its material.</summary>
        public static bool BakeModel(GameObject model, out Mesh mesh, out Material mat)
        {
            mesh = null; mat = null;
            if (model == null) return false;
            var inst = Object.Instantiate(model);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            inst.transform.localScale = Vector3.one;

            // Imported store prefabs (e.g. Fantasy Kingdom trees/bushes) ship as LODGroups:
            // several LOD meshes plus a billboard, all overlapping in space. Bake only the
            // highest-detail LOD0 renderers — otherwise every LOD stacks into one bloated mesh.
            // LOD0 of these assets uses a single atlas material, so the single-material combine
            // below stays correct.
            HashSet<Renderer> lod0 = PickLodRenderers(inst.GetComponentInChildren<LODGroup>());

            var combines = new List<CombineInstance>();
            foreach (var mf in inst.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null) continue;
                if (lod0 != null && !lod0.Contains(mr)) continue;   // skip lower LODs + billboard
                if (mat == null) mat = mr.sharedMaterial;
                combines.Add(new CombineInstance
                {
                    mesh = mf.sharedMesh,
                    transform = inst.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix
                });
            }
            Object.DestroyImmediate(inst);
            if (combines.Count == 0) return false;

            mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            mesh.CombineMeshes(combines.ToArray(), true, true);
            Bounds b = mesh.bounds;
            float h = Mathf.Max(b.size.y, 0.001f);
            var verts = mesh.vertices;
            var off = new Vector3(b.center.x, b.min.y, b.center.z);
            for (int i = 0; i < verts.Length; i++) verts[i] = (verts[i] - off) / h;
            mesh.vertices = verts;
            mesh.RecalculateBounds();
            return mat != null;
        }

        /// <summary>Bake an imported model into one normalised mesh PER MATERIAL (base y=0, height 1),
        /// keeping bark/leaf/etc. on their own materials so multi-material trees render correctly.
        /// LOD0 only; all parts share one normalisation so they stay aligned.</summary>
        public static bool BakeModelMulti(GameObject model, out BakedTree baked)
        {
            baked = default;
            if (model == null) return false;
            var inst = Object.Instantiate(model);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            inst.transform.localScale = Vector3.one;

            HashSet<Renderer> lod0 = PickLodRenderers(inst.GetComponentInChildren<LODGroup>());

            // Group every sub-mesh by its material.
            var byMat = new Dictionary<Material, List<CombineInstance>>();
            var order = new List<Material>();
            foreach (var mf in inst.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null) continue;
                if (lod0 != null && !lod0.Contains(mr)) continue;
                var sm = mr.sharedMaterials;
                var src = mf.sharedMesh;
                var mtx = inst.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                for (int s = 0; s < src.subMeshCount; s++)
                {
                    Material mat = (sm != null && s < sm.Length) ? sm[s] : (sm != null && sm.Length > 0 ? sm[0] : null);
                    if (mat == null) continue;
                    if (!byMat.TryGetValue(mat, out var lst)) { lst = new List<CombineInstance>(); byMat[mat] = lst; order.Add(mat); }
                    lst.Add(new CombineInstance { mesh = src, subMeshIndex = s, transform = mtx });
                }
            }
            Object.DestroyImmediate(inst);
            if (order.Count == 0) return false;

            var meshes = new List<Mesh>(); var mats = new List<Material>();
            foreach (var mat in order)
            {
                var m = new Mesh { indexFormat = IndexFormat.UInt32 };
                m.CombineMeshes(byMat[mat].ToArray(), true, true);
                meshes.Add(m); mats.Add(mat);
            }

            // Normalise every part by the whole tree's bounds so they stay aligned (base y=0, height 1).
            Bounds total = meshes[0].bounds;
            for (int i = 1; i < meshes.Count; i++) total.Encapsulate(meshes[i].bounds);
            float h = Mathf.Max(total.size.y, 0.001f);
            var off = new Vector3(total.center.x, total.min.y, total.center.z);
            foreach (var m in meshes)
            {
                var verts = m.vertices;
                for (int i = 0; i < verts.Length; i++) verts[i] = (verts[i] - off) / h;
                m.vertices = verts;
                m.RecalculateBounds();
            }

            baked = new BakedTree { meshes = meshes.ToArray(), mats = mats.ToArray() };
            return true;
        }

        // ---------- procedural prop meshes ----------
        class MB
        {
            public readonly List<Vector3> v = new(); public readonly List<int> t = new(); public readonly List<Color> c = new();
            public void Cylinder(Vector3 b, float rB, float rT, float h, int sides, Color col)
            {
                int s = v.Count;
                for (int i = 0; i <= sides; i++) { float a = i / (float)sides * 6.28318f, cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                    v.Add(b + new Vector3(cs * rB, 0, sn * rB)); c.Add(col); v.Add(b + new Vector3(cs * rT, h, sn * rT)); c.Add(col); }
                for (int i = 0; i < sides; i++) { int q = s + i * 2; t.Add(q); t.Add(q + 1); t.Add(q + 2); t.Add(q + 1); t.Add(q + 3); t.Add(q + 2); }
            }
            public void Sphere(Vector3 ctr, float r, Color col, float yScale, float jitter, System.Random rng)
            {
                const int rings = 5, segs = 8, cols = segs + 1; int s = v.Count;
                for (int ri = 0; ri <= rings; ri++) { float phi = Mathf.PI * ri / rings, y = Mathf.Cos(phi), rr = Mathf.Sin(phi);
                    for (int si = 0; si <= segs; si++) { float th = 6.28318f * si / segs; float j = jitter > 0 ? 1f + (float)(rng.NextDouble() - 0.5) * jitter : 1f;
                        v.Add(ctr + new Vector3(Mathf.Cos(th) * rr * r * j, y * r * yScale * j, Mathf.Sin(th) * rr * r * j)); c.Add(col); } }
                for (int ri = 0; ri < rings; ri++) for (int si = 0; si < segs; si++) { int a = s + ri * cols + si, b2 = a + cols;
                    t.Add(a); t.Add(b2); t.Add(a + 1); t.Add(a + 1); t.Add(b2); t.Add(b2 + 1); }
            }
            public void ConeDir(Vector3 baseC, Vector3 dir, float len, float r, int sides, Color col)
            {
                dir = dir.normalized; Vector3 up = Mathf.Abs(dir.y) > 0.9f ? Vector3.right : Vector3.up;
                Vector3 right = Vector3.Cross(dir, up).normalized, fwd = Vector3.Cross(right, dir);
                int apex = v.Count; v.Add(baseC + dir * len); c.Add(col); int ring = v.Count;
                for (int i = 0; i <= sides; i++) { float a = i / (float)sides * 6.28318f; v.Add(baseC + (Mathf.Cos(a) * right + Mathf.Sin(a) * fwd) * r); c.Add(col); }
                for (int i = 0; i < sides; i++) { t.Add(apex); t.Add(ring + i); t.Add(ring + i + 1); }
            }
            public Mesh ToMesh() { var m = new Mesh { indexFormat = IndexFormat.UInt32 }; m.SetVertices(v); m.SetColors(c); m.SetTriangles(t, 0); m.RecalculateNormals(); m.RecalculateBounds(); return m; }
        }

        const float LEAF = 0f, BARK = 0.5f, ROCK = 1f;
        static readonly Color Cactus = new(0.34f, 0.50f, 0.28f, LEAF);
        static readonly Color Dead = new(0.40f, 0.33f, 0.24f, BARK);
        static readonly Color RockCol = new(0.48f, 0.46f, 0.43f, ROCK);
        static readonly Color BushCol = new(0.27f, 0.46f, 0.22f, LEAF);

        static Mesh _cactus, _dead, _rock, _bush, _grass;
        static Mesh CactusMesh => _cactus != null ? _cactus : (_cactus = MakeCactus());
        static Mesh DeadMesh   => _dead   != null ? _dead   : (_dead   = MakeDead());
        static Mesh RockMesh   => _rock   != null ? _rock   : (_rock   = MakeRock());
        static Mesh BushMesh   => _bush   != null ? _bush   : (_bush   = MakeBush());
        static Mesh GrassMesh  => _grass  != null ? _grass  : (_grass  = MakeGrass());

        static Mesh MakeCactus()
        {
            var mb = new MB();
            mb.Cylinder(Vector3.zero, 0.13f, 0.12f, 0.75f, 8, Cactus);
            mb.Sphere(new Vector3(0, 0.75f, 0), 0.12f, Cactus, 1f, 0f, new System.Random(3));
            mb.ConeDir(new Vector3(0.12f, 0.35f, 0), new Vector3(0.7f, 0.7f, 0), 0.32f, 0.07f, 6, Cactus);
            mb.Cylinder(new Vector3(0.30f, 0.52f, 0), 0.06f, 0.05f, 0.25f, 6, Cactus);
            mb.ConeDir(new Vector3(-0.12f, 0.45f, 0.05f), new Vector3(-0.7f, 0.7f, 0), 0.28f, 0.06f, 6, Cactus);
            mb.Cylinder(new Vector3(-0.28f, 0.6f, 0.05f), 0.05f, 0.045f, 0.22f, 6, Cactus);
            return mb.ToMesh();
        }
        static Mesh MakeDead()
        {
            var mb = new MB(); mb.Cylinder(Vector3.zero, 0.05f, 0.035f, 0.18f, 5, Dead); var rng = new System.Random(5);
            for (int i = 0; i < 6; i++) { float a = i / 6f * 6.28318f; mb.ConeDir(new Vector3(0, 0.15f, 0), new Vector3(Mathf.Cos(a) * 0.6f, 0.9f, Mathf.Sin(a) * 0.6f), 0.3f, 0.025f, 4, Dead); }
            return mb.ToMesh();
        }
        static Mesh MakeRock() { var mb = new MB(); mb.Sphere(new Vector3(0, 0.25f, 0), 0.5f, RockCol, 0.6f, 0.55f, new System.Random(99)); return mb.ToMesh(); }
        static Mesh MakeBush()
        {
            var rng = new System.Random(23); var mb = new MB();
            mb.Sphere(new Vector3(0, 0.35f, 0), 0.4f, BushCol, 0.85f, 0.45f, rng);
            mb.Sphere(new Vector3(0.28f, 0.28f, 0.08f), 0.28f, BushCol, 0.85f, 0.5f, rng);
            mb.Sphere(new Vector3(-0.24f, 0.3f, -0.1f), 0.26f, BushCol, 0.85f, 0.5f, rng);
            return mb.ToMesh();
        }
        static Mesh MakeGrass()
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>(); var t = new List<int>();
            for (int q = 0; q < 3; q++) { float ang = q * 60f * Mathf.Deg2Rad; Vector3 r = new Vector3(Mathf.Cos(ang), 0, Mathf.Sin(ang)) * 0.4f; int b = v.Count;
                v.Add(-r); v.Add(r); v.Add(r + Vector3.up * 0.7f); v.Add(-r + Vector3.up * 0.7f);
                uv.Add(new(0, 0)); uv.Add(new(1, 0)); uv.Add(new(1, 1)); uv.Add(new(0, 1));
                for (int k = 0; k < 4; k++) n.Add(Vector3.up);
                t.Add(b); t.Add(b + 2); t.Add(b + 1); t.Add(b); t.Add(b + 3); t.Add(b + 2); }
            var m = new Mesh(); m.SetVertices(v); m.SetUVs(0, uv); m.SetNormals(n); m.SetTriangles(t, 0); m.RecalculateBounds(); return m;
        }

        public static void Build(Transform root, WorldSampler sampler, Vector2Int coord, Mats mats)
        {
            var s = sampler.Settings;
            var rng = new System.Random((coord.x * 73856093) ^ (coord.y * 19349663) ^ s.seed);
            float ox = coord.x * s.chunkSize, oz = coord.y * s.chunkSize;

            var props = new List<CombineInstance>(); var grass = new List<CombineInstance>();
            var rocks = new List<CombineInstance>(); var bushes = new List<CombineInstance>();
            var treeByMat = new Dictionary<Material, List<CombineInstance>>();
            int treeCount = 0;

            void Scatter(float step, System.Action<WorldSample, float, float> place)
            {
                for (float lz = step * 0.5f; lz < s.chunkSize; lz += step)
                for (float lx = step * 0.5f; lx < s.chunkSize; lx += step)
                {
                    float jx = (float)(rng.NextDouble() - 0.5) * step, jz = (float)(rng.NextDouble() - 0.5) * step;
                    WorldSample p = sampler.Sample(ox + lx + jx, oz + lz + jz);
                    if (!p.isWater) place(p, lx + jx, lz + jz);
                }
            }
            float Slope(float lx, float lz) => sampler.SlopeAt(ox + lx, oz + lz);
            float Noise(float lx, float lz, float sc, float off) => Mathf.PerlinNoise((ox + lx + off) / sc, (oz + lz - off) / sc);
            CombineInstance T(Mesh m, float lx, float y, float lz, float scale) => new()
            { mesh = m, transform = Matrix4x4.TRS(new Vector3(lx, y, lz), Quaternion.Euler(0, (float)rng.NextDouble() * 360f, 0), Vector3.one * scale) };
            // Rock variant: seat the mesh flush on the terrain by aligning its up-axis to the
            // surface normal (then random yaw around that), and sink the base in so boulders
            // don't jut out of hillsides at impossible angles.
            CombineInstance TR(Mesh m, float lx, float worldY, float lz, float sink, float scale)
            {
                Vector3 n = sampler.NormalAt(ox + lx, oz + lz);
                Quaternion rot = Quaternion.AngleAxis((float)rng.NextDouble() * 360f, n) * Quaternion.FromToRotation(Vector3.up, n);
                return new() { mesh = m, transform = Matrix4x4.TRS(new Vector3(lx, worldY - sink * scale, lz), rot, Vector3.one * scale) };
            }

            // Trees (real models, normalised to height 1; combined per material per chunk so
            // multi-material species like the beech bake correctly).
            void PlaceTree(BakedTree bt, float lx, float y, float lz, float scale)
            {
                var mtx = Matrix4x4.TRS(new Vector3(lx, y, lz), Quaternion.Euler(0, (float)rng.NextDouble() * 360f, 0), Vector3.one * scale);
                for (int i = 0; i < bt.meshes.Length; i++)
                {
                    var mat = bt.mats[i]; if (mat == null || bt.meshes[i] == null) continue;
                    if (!treeByMat.TryGetValue(mat, out var lst)) { lst = new List<CombineInstance>(); treeByMat[mat] = lst; }
                    lst.Add(new CombineInstance { mesh = bt.meshes[i], transform = mtx });
                }
                treeCount++;
            }

            if (mats.oak.Valid || mats.pine.Valid || mats.palm.Valid || mats.birch.Valid)
            Scatter(9f, (p, lx, lz) =>
            {
                if (treeCount >= 250 || p.height < 2.5f || p.height > 82f || Slope(lx, lz) > 0.40f) return;  // sparser scatter + lower cap keeps the vertex load sane
                // Trees concentrated into small, tight groves where the forest noise peaks; fewer and
                // smaller stands (high threshold + small scale), open ground everywhere else.
                float forest = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.60f, 0.74f, Noise(lx, lz, 120f, 9000f)));
                if (forest <= 0.001f) return;
                float t = p.temperature, m = p.moisture;
                BakedTree bt; float lo, hi, biome;
                if (t < 0.34f)      { bt = mats.pine; lo = 8; hi = 14; biome = Mathf.Clamp01(m + 0.35f); }   // dense boreal
                else if (t < 0.66f) {
                    if (p.height > 46f)        { bt = mats.pine; lo = 8; hi = 14; }
                    else if (mats.birch.Valid && Noise(lx, lz, 120f, 500f) > 0.6f) { bt = mats.birch; lo = 7; hi = 11; }
                    else if (mats.oak.Valid)   { bt = mats.oak;  lo = 7; hi = 11; }
                    else                       { bt = mats.pine; lo = 8; hi = 14; }
                    biome = m > 0.4f ? 1f : 0.45f;
                }
                else if (m > 0.45f)
                {
                    if (p.height < 30f)            { bt = mats.palm; lo = 7; hi = 11; }   // palms only in hot LOWLANDS (coasts/jungle floor)
                    else if (mats.oak.Valid)       { bt = mats.oak;  lo = 7; hi = 11; }   // tropical highland -> broadleaf, not palm
                    else                           { bt = mats.pine; lo = 8; hi = 14; }
                    biome = m;
                }
                else return;
                if (!bt.Valid || rng.NextDouble() > biome * forest) return;   // ~full density in moist stands
                PlaceTree(bt, lx, p.height - 0.2f, lz, Mathf.Lerp(lo, hi, (float)rng.NextDouble()));
            });

            // Cacti (hot, dry)
            if (mats.prop)
            Scatter(11f, (p, lx, lz) => {
                if (p.height < 2.5f || p.height > 50f || Slope(lx, lz) > 0.38f) return;
                if (!(p.temperature > 0.62f && p.moisture < 0.32f && p.height < 40f) || rng.NextDouble() > 0.14) return;  // hot LOWLAND desert only
                props.Add(T(CactusMesh, lx, p.height - 0.1f, lz, Mathf.Lerp(2f, 4f, (float)rng.NextDouble())));
            });
            // Dead shrubs (cold, dry)
            if (mats.prop)
            Scatter(9f, (p, lx, lz) => {
                if (p.height < 2.5f || p.height > 64f || Slope(lx, lz) > 0.5f) return;
                if (!(p.temperature < 0.36f && p.moisture < 0.45f) || rng.NextDouble() > 0.3 * Noise(lx, lz, 100f, 2000f)) return;
                props.Add(T(DeadMesh, lx, p.height - 0.05f, lz, Mathf.Lerp(1.2f, 2.2f, (float)rng.NextDouble())));
            });
            // Bushes (real store bush if one is assigned, else the procedural blob)
            bool haveBush = mats.bushMesh != null;
            if (haveBush || mats.prop)
            Scatter(8f, (p, lx, lz) => {
                if (p.height < 2.5f || p.height > 60f || Slope(lx, lz) > 0.5f) return;
                float m = p.moisture, t = p.temperature; if (t > 0.66f && m < 0.35f) return;
                if (rng.NextDouble() > (m > 0.3f ? 0.45f : 0.16f) * Noise(lx, lz, 90f, -3000f)) return;
                if (haveBush) { if (bushes.Count < 300) bushes.Add(T(mats.bushMesh, lx, p.height - 0.1f, lz, Mathf.Lerp(1.0f, 2.0f, (float)rng.NextDouble()))); }
                else if (props.Count < 500) props.Add(T(BushMesh, lx, p.height - 0.1f, lz, Mathf.Lerp(1.0f, 2.2f, (float)rng.NextDouble())));
            });
            // Boulders (real store rocks if assigned, else the procedural blob)
            bool haveRocks = mats.rockMeshes != null && mats.rockMeshes.Length > 0;
            if (haveRocks || mats.prop)
            Scatter(13f, (p, lx, lz) => {
                if (p.height < 2.5f) return;
                float chance = 0.06f + Slope(lx, lz) * 0.4f + Mathf.Clamp01((p.height - 40f) / 60f) * 0.15f;
                if (rng.NextDouble() > chance) return;
                if (haveRocks) { if (rocks.Count < 240) { float sc = Mathf.Lerp(1.0f, 2.6f, (float)rng.NextDouble()); rocks.Add(TR(mats.rockMeshes[rng.Next(mats.rockMeshes.Length)], lx, p.height, lz, 0.35f, sc)); } }
                else if (props.Count < 650) props.Add(T(RockMesh, lx, p.height - 0.3f, lz, Mathf.Lerp(1f, 3.5f, (float)rng.NextDouble())));
            });
            // Grass tufts
            if (mats.grass)
            Scatter(4.5f, (p, lx, lz) => {
                if (grass.Count >= 380 || p.height < 2.5f || p.height > 55f || Slope(lx, lz) > 0.45f) return;
                float m = p.moisture, t = p.temperature; if (t > 0.66f && m < 0.3f) return;
                if (rng.NextDouble() > (m > 0.25f ? 0.8f : 0.25f)) return;
                grass.Add(T(GrassMesh, lx, p.height - 0.05f, lz, Mathf.Lerp(0.6f, 1.3f, (float)rng.NextDouble())));
            });

            // Wolves — sparse, instantiated as live prefabs so they keep their Animator (not combined).
            // Forest/plains only, on gentle ground; parented to the chunk so they unload with it.
            if (mats.wolfPrefab != null)
            {
                int wolves = 0;
                Scatter(55f, (p, lx, lz) =>
                {
                    if (wolves >= 2 || p.height < 4f || p.height > 58f || Slope(lx, lz) > 0.30f) return;
                    if (p.temperature > 0.70f && p.moisture < 0.32f) return;     // skip hot desert
                    if (rng.NextDouble() > 0.05) return;
                    var w = Object.Instantiate(mats.wolfPrefab, root);
                    w.transform.localPosition = new Vector3(lx, p.height, lz);
                    w.transform.localRotation = Quaternion.Euler(0, (float)rng.NextDouble() * 360f, 0);
                    sampler.SeatOnGround(w.transform);                            // one ground API
                    wolves++;
                });
            }

            // Rocky mountain outcrops (Mountain Terrain mesh) on high, steep ground — solid, craggy
            // geometry the smooth procedural surface lacks; embedded into the slope and collidable.
            if (mats.mountainModel != null)
            {
                int outcrops = 0;
                Scatter(58f, (p, lx, lz) =>
                {
                    if (outcrops >= 2 || p.height < 72f || Slope(lx, lz) < 0.20f) return;
                    if (rng.NextDouble() > 0.22) return;
                    var o = Object.Instantiate(mats.mountainModel, root);
                    o.transform.localPosition = new Vector3(lx, p.height, lz);
                    o.transform.localRotation = Quaternion.Euler(0, (float)rng.NextDouble() * 360f, 0);
                    o.transform.localScale = Vector3.one * Mathf.Lerp(0.7f, 1.8f, (float)rng.NextDouble());
                    var orends = o.GetComponentsInChildren<Renderer>();
                    if (orends.Length > 0)
                    {
                        Bounds b = orends[0].bounds;
                        for (int i = 1; i < orends.Length; i++) b.Encapsulate(orends[i].bounds);
                        // Seat to the LOWEST terrain across the mesh's actual footprint (its bounds
                        // centre, not the possibly-offset pivot) and bury the base ~30% of its height,
                        // so it can never float on the downhill side of a slope.
                        float cx = b.center.x, cz = b.center.z, ex = b.size.x * 0.5f, ez = b.size.z * 0.5f;
                        float minH = sampler.HeightAt(cx, cz);
                        minH = Mathf.Min(minH, sampler.HeightAt(cx - ex, cz - ez));
                        minH = Mathf.Min(minH, sampler.HeightAt(cx + ex, cz - ez));
                        minH = Mathf.Min(minH, sampler.HeightAt(cx - ex, cz + ez));
                        minH = Mathf.Min(minH, sampler.HeightAt(cx + ex, cz + ez));
                        o.transform.position += new Vector3(0, (minH - b.size.y * 0.30f) - b.min.y, 0);
                    }
                    var omf = o.GetComponentInChildren<MeshFilter>();
                    if (omf != null && omf.GetComponent<Collider>() == null)
                        omf.gameObject.AddComponent<MeshCollider>();
                    outcrops++;
                });
            }

            foreach (var kv in treeByMat) MakeChild(root, kv.Key.name, kv.Value, kv.Key);
            MakeChild(root, "Props", props, mats.prop);
            MakeChild(root, "Rocks", rocks, mats.rockMat);
            MakeChild(root, "Bushes", bushes, mats.bushMat);
            MakeChild(root, "Grass", grass, mats.grass);
        }

        static void MakeChild(Transform parent, string name, List<CombineInstance> items, Material mat)
        {
            if (mat == null || items.Count == 0) return;
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            mesh.CombineMeshes(items.ToArray(), true, true);
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.On;
        }
    }
}
