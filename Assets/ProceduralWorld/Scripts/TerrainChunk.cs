using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProceduralWorld
{
    /// <summary>
    /// A single square patch of terrain. The heavy work — sampling the climate grid and building the
    /// vertex/normal/colour/triangle arrays — is pure and lives in <see cref="Compute"/>, which can run
    /// on a worker thread. <see cref="Apply"/> uploads that result to Unity meshes on the main thread.
    /// Normals come from the world height field (with a one-cell border) so lighting is seamless.
    /// </summary>
    public class TerrainChunk
    {
        public readonly Vector2Int coord;
        public GameObject gameObject;
        public bool Built { get; private set; }

        readonly MeshFilter meshFilter;
        readonly MeshCollider meshCollider;
        readonly TreeScatter.Mats mats;
        Mesh mesh;
        UnityEngine.EntityId meshEntityId; // entity ID captured on main thread, used by off-thread bake
        GameObject waterGO;
        MeshFilter waterFilter;
        Mesh waterMesh;

        /// <summary>Pure, thread-safe product of sampling + meshing a chunk — holds no Unity objects.</summary>
        public class ChunkData
        {
            public Vector3 position;
            public Vector3[] verts, norms;
            public Color[] cols;
            public int[] tris;
            public List<Vector3> wVerts;
            public List<Vector2> wUv;
            public List<int> wTris;
        }

        public TerrainChunk(Vector2Int coord, Transform parent, Material material, bool addCollider,
                            TreeScatter.Mats mats = default)
        {
            this.coord = coord;
            this.mats = mats;
            gameObject = new GameObject($"Chunk {coord.x},{coord.y}");
            gameObject.transform.SetParent(parent, false);

            meshFilter = gameObject.AddComponent<MeshFilter>();
            var mr = gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.shadowCastingMode = ShadowCastingMode.On;

            if (addCollider)
                meshCollider = gameObject.AddComponent<MeshCollider>();
        }

        // ---------- Threadable: pure sampling + array building, touches no Unity API ----------
        public static ChunkData Compute(WorldSampler sampler, Vector2Int coord)
        {
            WorldSettings s = sampler.Settings;
            int res  = s.resolution;
            int vpl  = res + 1;              // vertices per line
            float step = s.chunkSize / res;
            float ox = coord.x * s.chunkSize;
            float oz = coord.y * s.chunkSize;

            // Sample a grid with a one-cell border so edge normals match neighbour chunks.
            int gs = vpl + 2;
            var grid = new WorldSample[gs * gs];
            for (int gz = 0; gz < gs; gz++)
                for (int gx = 0; gx < gs; gx++)
                    grid[gz * gs + gx] = sampler.Sample(ox + (gx - 1) * step, oz + (gz - 1) * step);

            var d = new ChunkData
            {
                position = new Vector3(ox, 0f, oz),
                verts = new Vector3[vpl * vpl],
                norms = new Vector3[vpl * vpl],
                cols  = new Color[vpl * vpl],
                tris  = new int[res * res * 6],
            };
            int ti = 0;

            for (int z = 0; z < vpl; z++)
            {
                for (int x = 0; x < vpl; x++)
                {
                    int gx = x + 1, gz = z + 1;
                    WorldSample c = grid[gz * gs + gx];

                    float hL = grid[gz * gs + (gx - 1)].height;
                    float hR = grid[gz * gs + (gx + 1)].height;
                    float hD = grid[(gz - 1) * gs + gx].height;
                    float hU = grid[(gz + 1) * gs + gx].height;
                    Vector3 n = new Vector3(hL - hR, 2f * step, hD - hU).normalized;

                    int vi = z * vpl + x;
                    d.verts[vi] = new Vector3(x * step, c.height, z * step);
                    d.norms[vi] = n;
                    // r=temperature, g=moisture for biome selection in the shader.
                    d.cols[vi]  = new Color(c.temperature, c.moisture, 0f, 0f);

                    if (x < res && z < res)
                    {
                        // Wound so the surface faces UP (the MeshCollider needs the solid side up).
                        int v = vi;
                        d.tris[ti++] = v;            d.tris[ti++] = v + vpl;     d.tris[ti++] = v + vpl + 1;
                        d.tris[ti++] = v + vpl + 1;  d.tris[ti++] = v + 1;       d.tris[ti++] = v;
                    }
                }
            }

            ComputeWater(d, grid, gs, res, step);
            return d;
        }

        // Pure water-surface build (sea level 0 + inland lakes), filling the ChunkData lists. Water DEPTH
        // (surface - bed) and a sea flag are baked into each vertex UV so the shader needs no depth texture.
        static void ComputeWater(ChunkData d, WorldSample[] grid, int gs, int res, float step)
        {
            d.wVerts = new List<Vector3>();
            d.wUv = new List<Vector2>();
            d.wTris = new List<int>();
            const float margin = 2.5f;
            for (int z = 0; z < res; z++)
            {
                for (int x = 0; x < res; x++)
                {
                    WorldSample a  = grid[(z + 1) * gs + (x + 1)];
                    WorldSample b  = grid[(z + 1) * gs + (x + 2)];
                    WorldSample c  = grid[(z + 2) * gs + (x + 1)];
                    WorldSample dd = grid[(z + 2) * gs + (x + 2)];

                    float maxLake = Mathf.Max(Mathf.Max(a.waterLevel, b.waterLevel), Mathf.Max(c.waterLevel, dd.waterLevel));
                    float sa, sb, sc, sd, isSea;
                    bool include;
                    if (maxLake > 2f)
                    {
                        sa = a.waterLevel > 2f ? a.waterLevel : maxLake; sb = b.waterLevel > 2f ? b.waterLevel : maxLake;
                        sc = c.waterLevel > 2f ? c.waterLevel : maxLake; sd = dd.waterLevel > 2f ? dd.waterLevel : maxLake;
                        isSea = 0f;
                        include = (a.waterLevel > 2f && a.height < a.waterLevel + margin) || (b.waterLevel > 2f && b.height < b.waterLevel + margin)
                               || (c.waterLevel > 2f && c.height < c.waterLevel + margin) || (dd.waterLevel > 2f && dd.height < dd.waterLevel + margin);
                    }
                    else
                    {
                        sa = sb = sc = sd = 0f; isSea = 1f;
                        include = a.isWater || b.isWater || c.isWater || dd.isWater;
                    }
                    if (!include) continue;

                    int bi = d.wVerts.Count;
                    d.wVerts.Add(new Vector3(x * step,       sa, z * step));       d.wUv.Add(new Vector2(Mathf.Max(sa - a.height, 0f), isSea));
                    d.wVerts.Add(new Vector3((x + 1) * step, sb, z * step));       d.wUv.Add(new Vector2(Mathf.Max(sb - b.height, 0f), isSea));
                    d.wVerts.Add(new Vector3(x * step,       sc, (z + 1) * step)); d.wUv.Add(new Vector2(Mathf.Max(sc - c.height, 0f), isSea));
                    d.wVerts.Add(new Vector3((x + 1) * step, sd, (z + 1) * step)); d.wUv.Add(new Vector2(Mathf.Max(sd - dd.height, 0f), isSea));
                    d.wTris.Add(bi); d.wTris.Add(bi + 2); d.wTris.Add(bi + 3);
                    d.wTris.Add(bi + 3); d.wTris.Add(bi + 1); d.wTris.Add(bi);
                }
            }
        }

        // ---------- Main thread: upload the computed arrays to Unity meshes ----------

        /// <summary>True when a visual mesh is present but the collider has not yet been assigned.</summary>
        public bool ColliderPending =>
            meshCollider != null && meshCollider.sharedMesh == null && meshFilter.sharedMesh != null;

        /// <summary>Assign the collider mesh (budgeted per frame by InfiniteWorld).</summary>
        public void ApplyCollider()
        {
            if (meshCollider != null && meshFilter.sharedMesh != null)
                meshCollider.sharedMesh = meshFilter.sharedMesh;
        }

        /// <summary>
        /// Bake the PhysX collision mesh off the main thread by entity ID.
        /// Safe to call from a worker thread — only uses the captured <see cref="meshEntityId"/>,
        /// not any Unity Object reference. Call only after <see cref="Apply"/> has run.
        /// </summary>
        public Task BakeColliderAsync() => Task.Run(() => Physics.BakeMesh(meshEntityId, false));

        /// <summary>
        /// Upload computed chunk data to Unity meshes on the main thread.
        /// </summary>
        /// <param name="d">Computed chunk data.</param>
        /// <param name="sampler">World sampler (for tree scatter).</param>
        /// <param name="withTrees">Whether to scatter trees.</param>
        /// <param name="deferCollider">
        /// When true, skip assigning the collider mesh so InfiniteWorld can assign it later in a
        /// budgeted loop. The synchronous spawn path passes false so spawn ground is solid on frame 0.
        /// </param>
        public void Apply(ChunkData d, WorldSampler sampler, bool withTrees, bool deferCollider = false)
        {
            if (gameObject == null) return;
            gameObject.transform.position = d.position;

            if (mesh == null) mesh = new Mesh { name = $"ChunkMesh {coord.x},{coord.y}" };
            mesh.Clear();
            mesh.indexFormat = d.verts.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.vertices  = d.verts;
            mesh.normals   = d.norms;
            mesh.colors    = d.cols;
            mesh.triangles = d.tris;
            mesh.RecalculateBounds();

            meshFilter.sharedMesh = mesh;
            meshEntityId = mesh.GetEntityId(); // capture on main thread before any off-thread bake

            if (!deferCollider && meshCollider != null)
                meshCollider.sharedMesh = mesh; // synchronous path: solid on frame 0

            ApplyWater(d);

            if (withTrees && mats.Any)
                TreeScatter.Build(gameObject.transform, sampler, coord, mats);

            Built = true;
        }

        void ApplyWater(ChunkData d)
        {
            if (mats.waterMaterial == null) return;
            if (d.wVerts == null || d.wVerts.Count == 0) { if (waterGO != null) waterGO.SetActive(false); return; }

            if (waterGO == null)
            {
                waterGO = new GameObject("Water");
                waterGO.transform.SetParent(gameObject.transform, false);
                waterFilter = waterGO.AddComponent<MeshFilter>();
                var wmr = waterGO.AddComponent<MeshRenderer>();
                wmr.sharedMaterial = mats.waterMaterial;
                wmr.shadowCastingMode = ShadowCastingMode.Off;
            }
            waterGO.SetActive(true);

            if (waterMesh == null) waterMesh = new Mesh { name = $"Water {coord.x},{coord.y}" };
            waterMesh.Clear();
            waterMesh.indexFormat = d.wVerts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            waterMesh.SetVertices(d.wVerts);
            waterMesh.SetUVs(0, d.wUv);
            waterMesh.SetTriangles(d.wTris, 0);
            waterMesh.RecalculateNormals();
            waterMesh.RecalculateBounds();
            waterFilter.sharedMesh = waterMesh;
        }

        /// <summary>Synchronous build (used at spawn so the player has frame-0 ground).</summary>
        public void Build(WorldSampler sampler) => Apply(Compute(sampler, coord), sampler, true);

        /// <summary>Rebuild only the terrain + water mesh (after terraforming) — leaves trees.</summary>
        public void RebuildTerrain(WorldSampler sampler)
        {
            if (gameObject != null) Apply(Compute(sampler, coord), sampler, false);
        }

        public void SetActive(bool active)
        {
            if (gameObject != null) gameObject.SetActive(active);
        }

        public void Destroy()
        {
            if (mesh != null) Object.Destroy(mesh);
            if (waterMesh != null) Object.Destroy(waterMesh);
            if (gameObject != null) Object.Destroy(gameObject);
            gameObject = null;
        }
    }
}
