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
        }

        public void SetActive(bool active)
        {
            if (gameObject != null) gameObject.SetActive(active);
        }

        public void Destroy()
        {
            if (mesh != null) Object.Destroy(mesh);
            if (gameObject != null) Object.Destroy(gameObject);
            gameObject = null;
        }
    }
}
