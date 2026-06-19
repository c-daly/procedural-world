using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProceduralWorld
{
    /// <summary>
    /// A single square patch of terrain. Builds its mesh, vertex colours and collider
    /// from the shared <see cref="WorldSampler"/>. Normals are computed from the world
    /// height field (with a one-cell border) so lighting is seamless across chunk edges.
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
        GameObject waterGO;
        MeshFilter waterFilter;
        Mesh waterMesh;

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

        public void Build(WorldSampler sampler)
        {
            BuildMesh(sampler);
            if (mats.Any)
                TreeScatter.Build(gameObject.transform, sampler, coord, mats);
            Built = true;
        }

        /// <summary>Rebuild only the terrain mesh (used after terraforming) — leaves trees.</summary>
        public void RebuildTerrain(WorldSampler sampler)
        {
            if (gameObject != null) BuildMesh(sampler);
        }

        void BuildMesh(WorldSampler sampler)
        {
            WorldSettings s = sampler.Settings;
            int res  = s.resolution;
            int vpl  = res + 1;              // vertices per line
            float step = s.chunkSize / res;
            float ox = coord.x * s.chunkSize;
            float oz = coord.y * s.chunkSize;
            gameObject.transform.position = new Vector3(ox, 0f, oz);

            // Sample a grid with a one-cell border so edge normals match neighbour chunks.
            int gs = vpl + 2;
            var grid = new WorldSample[gs * gs];
            for (int gz = 0; gz < gs; gz++)
                for (int gx = 0; gx < gs; gx++)
                    grid[gz * gs + gx] = sampler.Sample(ox + (gx - 1) * step, oz + (gz - 1) * step);

            var verts = new Vector3[vpl * vpl];
            var norms = new Vector3[vpl * vpl];
            var cols  = new Color[vpl * vpl];
            var tris  = new int[res * res * 6];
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
                    verts[vi] = new Vector3(x * step, c.height, z * step);
                    norms[vi] = n;
                    // r=temperature, g=moisture for biome selection in the shader.
                    cols[vi]  = new Color(c.temperature, c.moisture, 0f, 0f);

                    if (x < res && z < res)
                    {
                        // Wound so the surface faces UP — the renderer used Cull Off to hide the old
                        // inside-out winding, but the MeshCollider needs the solid side up so objects
                        // and rays don't pass straight through from above.
                        int v = vi;
                        tris[ti++] = v;            tris[ti++] = v + vpl;     tris[ti++] = v + vpl + 1;
                        tris[ti++] = v + vpl + 1;  tris[ti++] = v + 1;       tris[ti++] = v;
                    }
                }
            }

            if (mesh == null) mesh = new Mesh { name = $"ChunkMesh {coord.x},{coord.y}" };
            mesh.Clear();
            mesh.indexFormat = verts.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.vertices  = verts;
            mesh.normals   = norms;
            mesh.colors    = cols;
            mesh.triangles = tris;
            mesh.RecalculateBounds();

            meshFilter.sharedMesh = mesh;
            if (meshCollider != null) meshCollider.sharedMesh = mesh;

            BuildWater(grid, gs, vpl, res, step);
        }

        // Continuous water surface for both the sea (level 0) and inland lakes (their table), built as
        // one mesh. Water DEPTH (surface - bed) and a sea flag are baked into each vertex's UV so the
        // shader doesn't need the camera depth texture. The opaque terrain clips the sheet at the shore.
        void BuildWater(WorldSample[] grid, int gs, int vpl, int res, float step)
        {
            if (mats.waterMaterial == null) return;
            var wv = new List<Vector3>();
            var wuv = new List<Vector2>();
            var wt = new List<int>();
            const float margin = 2.5f;
            for (int z = 0; z < res; z++)
            {
                for (int x = 0; x < res; x++)
                {
                    WorldSample a = grid[(z + 1) * gs + (x + 1)];
                    WorldSample b = grid[(z + 1) * gs + (x + 2)];
                    WorldSample c = grid[(z + 2) * gs + (x + 1)];
                    WorldSample d = grid[(z + 2) * gs + (x + 2)];

                    float maxLake = Mathf.Max(Mathf.Max(a.waterLevel, b.waterLevel), Mathf.Max(c.waterLevel, d.waterLevel));
                    float sa, sb, sc, sd, isSea;
                    bool include;
                    if (maxLake > 2f)
                    {
                        // lake cell — per-vertex table (shore corners share the table for continuity)
                        sa = a.waterLevel > 2f ? a.waterLevel : maxLake; sb = b.waterLevel > 2f ? b.waterLevel : maxLake;
                        sc = c.waterLevel > 2f ? c.waterLevel : maxLake; sd = d.waterLevel > 2f ? d.waterLevel : maxLake;
                        isSea = 0f;
                        include = (a.waterLevel > 2f && a.height < a.waterLevel + margin) || (b.waterLevel > 2f && b.height < b.waterLevel + margin)
                               || (c.waterLevel > 2f && c.height < c.waterLevel + margin) || (d.waterLevel > 2f && d.height < d.waterLevel + margin);
                    }
                    else
                    {
                        // sea cell — flat surface at sea level (0)
                        sa = sb = sc = sd = 0f; isSea = 1f;
                        include = a.isWater || b.isWater || c.isWater || d.isWater;
                    }
                    if (!include) continue;

                    int bi = wv.Count;
                    wv.Add(new Vector3(x * step,       sa, z * step));       wuv.Add(new Vector2(Mathf.Max(sa - a.height, 0f), isSea));
                    wv.Add(new Vector3((x + 1) * step, sb, z * step));       wuv.Add(new Vector2(Mathf.Max(sb - b.height, 0f), isSea));
                    wv.Add(new Vector3(x * step,       sc, (z + 1) * step)); wuv.Add(new Vector2(Mathf.Max(sc - c.height, 0f), isSea));
                    wv.Add(new Vector3((x + 1) * step, sd, (z + 1) * step)); wuv.Add(new Vector2(Mathf.Max(sd - d.height, 0f), isSea));
                    wt.Add(bi); wt.Add(bi + 2); wt.Add(bi + 3);
                    wt.Add(bi + 3); wt.Add(bi + 1); wt.Add(bi);
                }
            }

            if (wv.Count == 0) { if (waterGO != null) waterGO.SetActive(false); return; }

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
            waterMesh.indexFormat = wv.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            waterMesh.SetVertices(wv);
            waterMesh.SetUVs(0, wuv);
            waterMesh.SetTriangles(wt, 0);
            waterMesh.RecalculateNormals();
            waterMesh.RecalculateBounds();
            waterFilter.sharedMesh = waterMesh;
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
