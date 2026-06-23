using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace ProceduralWorld
{
    /// <summary>
    /// Streams terrain chunks around a viewer. Chunks within the view radius are created
    /// (built a few per frame to avoid hitches) and chunks left far behind are destroyed,
    /// so the world keeps generating outward as you travel toward the edges.
    /// </summary>
    public class InfiniteWorld : MonoBehaviour
    {
        [Header("World")]
        public WorldSettings settings = new WorldSettings();
        public Material terrainMaterial;
        public Material propMaterial;   // procedural props (PropLit, vertex-coloured)
        public Material grassMaterial;  // grass billboards (TreeCutout)
        public Material waterMaterial;  // open sea (global plane): deeper, wavier
        public Material lakeMaterial;   // inland lakes (per-chunk): calmer, clearer
        [Header("Tree models")]
        public GameObject oakModel;
        public GameObject pineModel;
        public GameObject palmModel;
        public GameObject birchModel;
        [Header("Prop models (store prefabs; optional)")]
        public GameObject[] rockModels;   // boulders — a random variant is placed per instance
        public GameObject bushModel;      // bush
        public GameObject wolfPrefab;     // animated animal, scattered sparsely as live instances
        public GameObject mountainModel;  // rocky outcrop mesh placed on high, steep ground
        TreeScatter.Mats treeMats;
        public float seaLevelY = 0f;
        public bool enableTrees = true;
        public bool generateColliders = true;

        Transform waterPlane;

        [Header("Streaming")]
        public Transform viewer;
        public float viewDistance = 480f;
        [Range(1, 8)] public int chunksBuiltPerFrame = 1;   // mesh UPLOADS applied per frame (cheap; gen is off-thread)
        [Range(1, 16)] public int maxConcurrentBuilds = 6;  // chunks sampled+meshed in parallel on worker threads
        [Range(1, 8)] public int collidersBakedPerFrame = 1; // collider assignments applied per frame after off-thread bake

        [Header("Auto setup (runtime fallback)")]
        public bool autoCreatePlayer = true;
        public bool autoCreateLight = true;

        [Header("Spawn override (e.g. the village valley)")]
        public bool useSpawnOverride = false;
        public Vector3 spawnOverride;

        WorldSampler sampler;
        readonly Dictionary<Vector2Int, TerrainChunk> chunks = new();
        readonly Queue<TerrainChunk> buildQueue = new();
        readonly Dictionary<TerrainChunk, Task<TerrainChunk.ChunkData>> computing = new();      // sampling+meshing off-thread
        readonly Queue<KeyValuePair<TerrainChunk, TerrainChunk.ChunkData>> applyQueue = new();   // computed, awaiting main-thread upload
        readonly List<TerrainChunk> finishedTmp = new();
        readonly Dictionary<TerrainChunk, Task> colliderBaking = new();  // off-thread PhysX bakes in flight
        readonly Queue<TerrainChunk> colliderReadyQueue = new();          // bake done, awaiting main-thread assign
        readonly List<TerrainChunk> bakeDoneTmp = new();
        Vector2Int lastCoord = new Vector2Int(int.MaxValue, int.MaxValue);
        int radius;

        public WorldSampler Sampler => sampler ??= new WorldSampler(settings);

        // Guarantees a world exists on Play, even on an empty/unsaved scene — no menu needed.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (FindFirstObjectByType<InfiniteWorld>() == null)
            {
                var go = new GameObject("Procedural World (auto)");
                go.AddComponent<InfiniteWorld>(); // defaults auto-create player, light, material
                Debug.Log("[PW] Bootstrap created a Procedural World automatically.");
            }
        }

        void Awake()
        {
            // Inspector-driven: the serialized `settings` field on this component is the single set of
            // dials for the world + climate. Editing them tunes the simulation (weather updates live;
            // terrain/vegetation changes show on newly streamed chunks).

            // Terrain chunks now carry MeshColliders so models, rigidbodies, raycasts and the
            // player's capsule physically interact with the ground. The player additionally keeps
            // a height-function floor (below) as a safety net for chunks that haven't baked yet.
            generateColliders = true;

            sampler = new WorldSampler(settings);
            radius  = Mathf.Max(1, Mathf.CeilToInt(viewDistance / settings.chunkSize));

            // Bake the imported tree models once for use by the chunk scatter.
            treeMats = new TreeScatter.Mats { prop = propMaterial, grass = grassMaterial, wolfPrefab = wolfPrefab, mountainModel = mountainModel, waterMaterial = waterMaterial };
            if (oakModel   && TreeScatter.BakeModelMulti(oakModel,   out var ob)) treeMats.oak   = ob;
            if (pineModel  && TreeScatter.BakeModelMulti(pineModel,  out var pb)) treeMats.pine  = pb;
            if (palmModel  && TreeScatter.BakeModelMulti(palmModel,  out var lb)) treeMats.palm  = lb;
            if (birchModel && TreeScatter.BakeModelMulti(birchModel, out var bb)) treeMats.birch = bb;

            // Bake store prop prefabs (boulders + bush) for the scatter, if assigned.
            if (rockModels != null && rockModels.Length > 0)
            {
                var rmeshes = new List<Mesh>(); Material rmat = null;
                foreach (var rmodel in rockModels)
                    if (rmodel && TreeScatter.BakeModel(rmodel, out var rmesh, out var rm)) { rmeshes.Add(rmesh); if (rmat == null) rmat = rm; }
                if (rmeshes.Count > 0) { treeMats.rockMeshes = rmeshes.ToArray(); treeMats.rockMat = rmat; }
            }
            if (bushModel && TreeScatter.BakeModel(bushModel, out var bushM, out var bushMat)) { treeMats.bushMesh = bushM; treeMats.bushMat = bushMat; }

            EnsureMaterial();
            if (autoCreateLight) EnsureLight();
            if (viewer == null) EnsureViewer();

            // Drop the viewer onto good land, or an explicit override (e.g. the village valley).
            if (viewer != null) viewer.position = useSpawnOverride ? spawnOverride : sampler.FindLandSpawn(Vector2.zero);
            // Sea + lakes are now rendered per-chunk (TerrainChunk.BuildWater) with baked depth.
        }

        void Start()
        {
            if (viewer == null) return;

            // Build the chunks around the spawn immediately (with colliders) so the
            // player has solid ground on frame 0 and doesn't fall through.
            Vector2Int coord = WorldToCoord(viewer.position);
            UpdateChunks(coord);
            lastCoord = coord;

            int immediate = 9; // the ~3x3 nearest chunks
            while (buildQueue.Count > 0 && immediate-- > 0)
            {
                TerrainChunk c = buildQueue.Dequeue();
                if (c.gameObject != null && !c.Built) { c.Build(sampler); c.SetActive(true); }
            }

            // Settle the viewer onto the freshly built surface.
            float h = sampler.HeightAt(viewer.position.x, viewer.position.z);
            viewer.position = new Vector3(viewer.position.x, h + 2f, viewer.position.z);
        }

        void Update()
        {
            if (viewer == null) return;

            Vector2Int coord = WorldToCoord(viewer.position);
            if (coord != lastCoord)
            {
                lastCoord = coord;
                UpdateChunks(coord);
            }

            // Kick off background generation (pure sampling + meshing) for queued chunks.
            while (buildQueue.Count > 0 && computing.Count < maxConcurrentBuilds)
            {
                TerrainChunk c = buildQueue.Dequeue();
                if (c.gameObject == null || c.Built || computing.ContainsKey(c)) continue;
                Vector2Int cc = c.coord; WorldSampler smp = sampler;
                computing[c] = Task.Run(() => TerrainChunk.Compute(smp, cc));
            }

            // Move finished background work into the apply queue.
            finishedTmp.Clear();
            foreach (var kv in computing) if (kv.Value.IsCompleted) finishedTmp.Add(kv.Key);
            foreach (var c in finishedTmp)
            {
                Task<TerrainChunk.ChunkData> t = computing[c];
                computing.Remove(c);
                if (t.IsFaulted) { Debug.LogException(t.Exception); continue; }
                applyQueue.Enqueue(new KeyValuePair<TerrainChunk, TerrainChunk.ChunkData>(c, t.Result));
            }

            // Upload finished chunks on the main thread (cheap), budgeted so tree scatter stays spread out.
            // Collider bake runs off the main thread (Physics.BakeMesh by entity ID); assign is budgeted below.
            int applied = 0;
            while (applyQueue.Count > 0 && applied < chunksBuiltPerFrame)
            {
                var kv = applyQueue.Dequeue();
                TerrainChunk c = kv.Key;
                if (c.gameObject != null && !c.Built)
                {
                    c.Apply(kv.Value, sampler, true, deferCollider: true);
                    c.SetActive(true);
                    applied++;
                    // Kick the PhysX bake off the main thread; entity ID was captured inside Apply.
                    colliderBaking[c] = c.BakeColliderAsync();
                }
            }

            // Move completed off-thread bakes into the budgeted assign queue.
            bakeDoneTmp.Clear();
            foreach (var kv in colliderBaking) if (kv.Value.IsCompleted) bakeDoneTmp.Add(kv.Key);
            foreach (var c in bakeDoneTmp)
            {
                Task t = colliderBaking[c];
                colliderBaking.Remove(c);
                if (t.IsFaulted) { Debug.LogException(t.Exception); continue; }
                colliderReadyQueue.Enqueue(c);
            }

            // Assign pre-baked colliders on the main thread — cheap because PhysX already cooked them.
            int collidersDone = 0;
            while (colliderReadyQueue.Count > 0 && collidersDone < collidersBakedPerFrame)
            {
                TerrainChunk c = colliderReadyQueue.Dequeue();
                if (c.gameObject != null) { c.ApplyCollider(); collidersDone++; }
            }
        }

        /// <summary>Dig (amount &lt; 0) or raise (amount &gt; 0) the terrain and rebuild affected chunks.</summary>
        public void ModifyTerrain(float wx, float wz, float radius, float amount)
        {
            TerrainEdits.Modify(wx, wz, radius, amount);

            float pad = radius + 2f;
            int minX = Mathf.FloorToInt((wx - pad) / settings.chunkSize);
            int maxX = Mathf.FloorToInt((wx + pad) / settings.chunkSize);
            int minZ = Mathf.FloorToInt((wz - pad) / settings.chunkSize);
            int maxZ = Mathf.FloorToInt((wz + pad) / settings.chunkSize);
            for (int cz = minZ; cz <= maxZ; cz++)
                for (int cx = minX; cx <= maxX; cx++)
                    if (chunks.TryGetValue(new Vector2Int(cx, cz), out var ch) && ch.Built)
                        ch.RebuildTerrain(sampler);
        }

        Vector2Int WorldToCoord(Vector3 p) => new Vector2Int(
            Mathf.FloorToInt(p.x / settings.chunkSize),
            Mathf.FloorToInt(p.z / settings.chunkSize));

        void UpdateChunks(Vector2Int center)
        {
            var needed = new List<Vector2Int>();
            for (int z = -radius; z <= radius; z++)
                for (int x = -radius; x <= radius; x++)
                {
                    var c = new Vector2Int(center.x + x, center.y + z);
                    needed.Add(c);
                    if (!chunks.ContainsKey(c))
                    {
                        var chunk = new TerrainChunk(c, transform, terrainMaterial, generateColliders,
                            enableTrees ? treeMats : default);
                        chunk.SetActive(false);
                        chunks.Add(c, chunk);
                    }
                }

            // Build nearest chunks first.
            needed.Sort((a, b) => (a - center).sqrMagnitude.CompareTo((b - center).sqrMagnitude));
            buildQueue.Clear();
            foreach (var c in needed)
            {
                var chunk = chunks[c];
                if (!chunk.Built) buildQueue.Enqueue(chunk);
            }

            // Drop chunks well outside the view radius.
            var toRemove = new List<Vector2Int>();
            foreach (var kv in chunks)
            {
                if (Mathf.Abs(kv.Key.x - center.x) > radius + 1 ||
                    Mathf.Abs(kv.Key.y - center.y) > radius + 1)
                    toRemove.Add(kv.Key);
            }
            foreach (var k in toRemove) { chunks[k].Destroy(); chunks.Remove(k); }
        }

        // ---------- runtime auto-setup (used when no scene wiring exists) ----------

        void EnsureMaterial()
        {
            if (terrainMaterial != null) return;
            Shader sh = Shader.Find("ProceduralWorld/VertexColorLit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
            terrainMaterial = new Material(sh);
        }

        void EnsureLight()
        {
            if (FindFirstObjectByType<Light>() != null) return;
            var go = new GameObject("Directional Light");
            var l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = new Color(1f, 0.96f, 0.88f);
            l.intensity = 1.1f;
            l.shadows = LightShadows.Soft;
            go.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }

        void EnsureViewer()
        {
            var existing = FindFirstObjectByType<FirstPersonController>();
            if (existing != null) { viewer = existing.transform; return; }

            var player = new GameObject("Player");
            player.transform.position = Sampler.FindLandSpawn(Vector2.zero);

            var cc = player.AddComponent<CharacterController>();
            cc.height = 2f; cc.radius = 0.4f; cc.center = new Vector3(0f, 1f, 0f);
            var fpc = player.AddComponent<FirstPersonController>();

            Camera cam = Camera.main;
            GameObject camGo;
            if (cam != null)
            {
                camGo = cam.gameObject;
            }
            else
            {
                camGo = new GameObject("PlayerCamera");
                cam = camGo.AddComponent<Camera>();
                camGo.AddComponent<AudioListener>();
                camGo.tag = "MainCamera";
            }
            camGo.transform.SetParent(player.transform);
            camGo.transform.localPosition = new Vector3(0f, 1.7f, 0f);
            camGo.transform.localRotation = Quaternion.identity;
            cam.farClipPlane = Mathf.Max(cam.farClipPlane, viewDistance + settings.chunkSize * 2f);

            fpc.cam = camGo.transform;
            viewer = player.transform;
        }
    }
}
