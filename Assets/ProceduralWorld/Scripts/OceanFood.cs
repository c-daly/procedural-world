using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProceduralWorld
{
    /// <summary>
    /// The ocean's food field. Two sources, mirroring early life: photosynthetic food in the sunlit
    /// surface layer (the photic zone, fading to dark with depth), and chemosynthetic food around
    /// hydrothermal vents on the deep floor — energy without the sun. <see cref="FoodAt"/> is the query
    /// drifting creatures will feed on; vents are placed deterministically and shown as glowing plumes.
    /// </summary>
    public class OceanFood : MonoBehaviour
    {
        [Header("Photic (sunlit) food")]
        public float photicDepth = 40f;       // food fades to dark by this depth below the surface (m)

        [Header("Hydrothermal vents")]
        public float ventScan = 700f;         // world grid spacing for vent candidates
        [Range(0f, 1f)] public float ventChance = 0.08f;  // fraction of deep cells that spawn a vent
        [Range(0f, 1f)] public float minVentDepth = 0.5f; // waterDepth (0..1) a cell needs to host a vent
        public float ventRadius = 70f;        // food influence radius around a vent

        public readonly List<Vector3> Vents = new();

        [Header("Vent resource")]
        public float ventFlux = 30f;   // energy/sec a vent emits — constant; split among whoever crowds the mouth

        WorldSampler sampler;
        float seaY;

        void Start()
        {
            var world = FindFirstObjectByType<InfiniteWorld>();
            if (world == null) return;
            sampler = world.Sampler; seaY = world.seaLevelY;
            PlaceVents();
            SpawnVisuals();
            var nearest = Nearest(Vector3.zero);
            Debug.Log($"[OCEANFOOD] {Vents.Count} vents on the deep floor | photic depth {photicDepth}m | nearest vent ~({nearest.x:F0}, {nearest.z:F0}) at y {nearest.y:F0}");
        }

        void PlaceVents()
        {
            var s = sampler.Settings;
            int n = Mathf.Max(1, Mathf.RoundToInt(s.worldSize / ventScan));
            for (int gz = 0; gz < n; gz++)
                for (int gx = 0; gx < n; gx++)
                {
                    float wx = (gx + 0.5f) / n * s.worldSize;
                    float wz = (gz + 0.5f) / n * s.worldSize;
                    var sm = sampler.Sample(wx, wz);
                    if (!sm.isWater || sm.waterDepth < minVentDepth) continue;       // deep ocean only
                    if (Hash(gx, gz, s.seed) > ventChance) continue;                 // sparse + deterministic
                    Vents.Add(new Vector3(wx, sm.height, wz));                        // seated on the seabed
                }
        }

        Vector3 Nearest(Vector3 p)
        {
            Vector3 best = p; float bd = float.MaxValue;
            foreach (var v in Vents) { float d = (v - p).sqrMagnitude; if (d < bd) { bd = d; best = v; } }
            return best;
        }

        static float Hash(int a, int b, int seed)
        {
            int h = (a * 73856093) ^ (b * 19349663) ^ seed;
            return ((h & 0x7fffffff) % 10000) / 10000f;
        }

        /// <summary>Photosynthetic food — sunlight in the surface layer, fading to dark with depth.</summary>
        public float PhoticAt(float x, float y, float z)
            => y <= seaY ? Mathf.Clamp01(1f - (seaY - y) / Mathf.Max(photicDepth, 1f)) : 0f;

        /// <summary>Chemosynthetic food — the sum of nearby vent output. Sun-independent.</summary>
        public float VentAt(float x, float y, float z)
        {
            float f = 0f, r2 = ventRadius * ventRadius;
            for (int i = 0; i < Vents.Count; i++)
            {
                Vector3 v = Vents[i];
                float dx = x - v.x, dy = y - v.y, dz = z - v.z;
                float d2 = dx * dx + dy * dy + dz * dz;
                if (d2 < r2) f += 1f - Mathf.Sqrt(d2) / ventRadius;
            }
            return f;
        }

        /// <summary>Total food (both sources) at a point.</summary>
        public float FoodAt(float x, float y, float z) => PhoticAt(x, y, z) + VentAt(x, y, z);

        public int VentCount => Vents.Count;

        /// <summary>Index of the vent whose plume a point sits in, with proximity 0..1 (1 = at the mouth), or -1.
        /// Vents don't deplete — the flux is constant — so competition is purely positional: who gets the best seat.</summary>
        public int NearestVent(float x, float y, float z, out float prox)
        {
            int best = -1; float bestD2 = ventRadius * ventRadius; prox = 0f;
            for (int i = 0; i < Vents.Count; i++)
            {
                Vector3 v = Vents[i];
                float dx = x - v.x, dy = y - v.y, dz = z - v.z, d2 = dx * dx + dy * dy + dz * dz;
                if (d2 < bestD2) { bestD2 = d2; best = i; }
            }
            if (best >= 0) prox = 1f - Mathf.Sqrt(bestD2) / ventRadius;
            return best;
        }

        // ---------- visuals: a glowing mouth + a dark rising plume at each vent ----------
        Material glowMat, plumeMat;

        void SpawnVisuals()
        {
            glowMat = new Material(Shader.Find("Sprites/Default")) { color = new Color(1f, 0.45f, 0.12f) };
            foreach (var v in Vents)
            {
                var go = new GameObject("Vent");
                go.transform.SetParent(transform, false);
                go.transform.position = v;

                var mouth = GameObject.CreatePrimitive(PrimitiveType.Quad);
                var col = mouth.GetComponent<Collider>(); if (col != null) Destroy(col);
                mouth.transform.SetParent(go.transform, false);
                mouth.transform.localPosition = new Vector3(0f, 0.6f, 0f);
                mouth.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                mouth.transform.localScale = Vector3.one * 6f;
                mouth.GetComponent<MeshRenderer>().sharedMaterial = glowMat;

                BuildPlume(go.transform);
            }
        }

        void BuildPlume(Transform parent)
        {
            var go = new GameObject("Plume");
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true; main.startLifetime = 6f; main.startSpeed = 4f;
            main.startSize = new ParticleSystem.MinMaxCurve(4f, 11f);
            main.startColor = new Color(0.10f, 0.10f, 0.12f, 0.7f);   // black-smoker plume
            main.gravityModifier = -0.03f;                            // gently buoyant, rises
            main.maxParticles = 40;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 12f; sh.radius = 2f; sh.rotation = new Vector3(-90f, 0f, 0f);
            var em = ps.emission; em.rateOverTime = 7f;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.material = plumeMat ??= SoftSprite();
            rend.shadowCastingMode = ShadowCastingMode.Off;
        }

        static Material SoftSprite()
        {
            const int S = 32; var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            var px = new Color32[S * S]; Vector2 ctr = new Vector2(S * 0.5f, S * 0.5f);
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), ctr) / (S * 0.5f);
                    px[y * S + x] = new Color(1f, 1f, 1f, Mathf.SmoothStep(1f, 0f, Mathf.Clamp01(d)));
                }
            tex.SetPixels32(px); tex.Apply();
            return new Material(Shader.Find("Sprites/Default")) { mainTexture = tex };
        }
    }
}
