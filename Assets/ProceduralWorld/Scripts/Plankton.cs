using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using ProceduralWorld.Life;

namespace ProceduralWorld
{
    /// <summary>
    /// Passive drifting life. Each plankton has a form — buoyancy (float toward sunlight / sink toward
    /// vents) and coupling (how strongly the current carries it) — and that form decides where it drifts.
    /// It feeds on the food field (sunlit surface + vents), reproduces when fat, dies when starved, so the
    /// form distribution evolves toward whatever rides the currents into food. Two food sources => two
    /// niches (surface floaters vs deep vent-feeders) should emerge on their own. Rendered as a drifting
    /// cloud of specks kept around the viewer so it's visible. Metrics are exposed for the dashboard.
    /// </summary>
    public class Plankton : MonoBehaviour
    {
        public int count = 1200;
        public float radius = 130f;        // cloud kept within this of the viewer
        public float driftScale = 10f;     // current advection speed
        public float buoyScale = 2.2f;     // vertical speed per unit buoyancy
        public float feedRate = 0.8f;
        public float metabolism = 0.06f;
        public float reproEnergy = 1.7f;

        struct Agent { public Vector3 pos; public float buoyancy, coupling, size, energy, bedY; public bool alive; }
        Agent[] a;
        ParticleSystem ps; ParticleSystem.Particle[] parts;
        Transform viewer; WorldSampler sampler; OceanFood food; float seaY;
        OceanField currents; Task<OceanField> currentsTask;
        System.Random rng = new System.Random(1234);
        int frame; float logTimer;

        // live metrics for the dashboard
        public int Alive { get; private set; }
        public int Surface { get; private set; }
        public int Deep { get; private set; }
        public float AvgEnergy { get; private set; }
        public bool CurrentsReady => currents != null;

        void Start()
        {
            var world = FindFirstObjectByType<InfiniteWorld>();
            if (world == null) { enabled = false; return; }
            sampler = world.Sampler; seaY = world.seaLevelY;
            food = FindFirstObjectByType<OceanFood>();
            var fpc = FindFirstObjectByType<FirstPersonController>(); if (fpc != null) viewer = fpc.transform;

            var cfg = sampler.Settings;
            currentsTask = Task.Run(() => new OceanField(sampler, cfg, 96, 1400));   // currents on a worker thread

            a = new Agent[count];
            Vector3 p = ViewerPos();
            for (int i = 0; i < count; i++) a[i] = SpawnNear(p);
            BuildRenderer();
        }

        Vector3 ViewerPos() => viewer != null ? viewer.position : Vector3.zero;

        Agent SpawnNear(Vector3 c)
        {
            for (int t = 0; t < 3; t++)
            {
                float ang = (float)rng.NextDouble() * 6.2832f, r = (float)rng.NextDouble() * radius;
                float x = c.x + Mathf.Cos(ang) * r, z = c.z + Mathf.Sin(ang) * r;
                var sm = sampler.Sample(x, z);
                if (sm.isWater && sm.waterLevel < 2f)
                {
                    float bed = sm.height;
                    float y = Mathf.Lerp(bed + 1f, seaY - 0.5f, (float)rng.NextDouble());
                    return new Agent
                    {
                        pos = new Vector3(x, y, z), bedY = bed, alive = true,
                        buoyancy = (float)(rng.NextDouble() * 2.0 - 1.0),
                        coupling = 0.3f + (float)rng.NextDouble() * 0.7f,
                        size = 0.6f + (float)rng.NextDouble() * 1.4f,
                        energy = 0.6f + (float)rng.NextDouble() * 0.5f,
                    };
                }
            }
            return default;   // alive == false: no water nearby (e.g. viewer over land)
        }

        void Update()
        {
            if (currents == null && currentsTask != null && currentsTask.IsCompleted)
                currents = currentsTask.IsFaulted ? null : currentsTask.Result;

            frame++;
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            Vector3 pc = ViewerPos();
            float farR2 = radius * radius * 4f;
            int alive = 0, surf = 0, deep = 0, reborn = 0; float esum = 0f;

            for (int i = 0; i < a.Length; i++)
            {
                ref Agent ag = ref a[i];
                if (!ag.alive)
                {
                    if (reborn < 25) { ag = SpawnNear(pc); reborn++; }   // repopulate near water, a few per frame
                    continue;
                }

                if (currents != null)
                {
                    Vector2 cur = currents.CurrentAt(ag.pos.x, ag.pos.z);
                    ag.pos.x += cur.x * driftScale * ag.coupling * dt;
                    ag.pos.z += cur.y * driftScale * ag.coupling * dt;
                }
                ag.pos.y += ag.buoyancy * buoyScale * dt;
                ag.pos.x += ((float)rng.NextDouble() - 0.5f) * dt * 3f;
                ag.pos.z += ((float)rng.NextDouble() - 0.5f) * dt * 3f;

                // refresh seabed / water occasionally (staggered so it's cheap)
                if (((frame + i) & 31) == 0)
                {
                    var sm = sampler.Sample(ag.pos.x, ag.pos.z);
                    if (!sm.isWater || sm.waterLevel >= 2f) { ag.alive = false; continue; }
                    ag.bedY = sm.height;
                }
                if (ag.pos.y < ag.bedY + 0.5f) ag.pos.y = ag.bedY + 0.5f;
                if (ag.pos.y > seaY - 0.3f) ag.pos.y = seaY - 0.3f;

                float f = food != null ? food.FoodAt(ag.pos.x, ag.pos.y, ag.pos.z) : 0f;
                ag.energy += f * feedRate * dt - metabolism * ag.size * dt;

                if (ag.energy > reproEnergy) { ag.energy *= 0.5f; SpawnChild(ag); }
                if (ag.energy <= 0f) { ag.alive = false; continue; }

                float dx = ag.pos.x - pc.x, dz = ag.pos.z - pc.z;
                if (dx * dx + dz * dz > farR2) { ag.alive = false; continue; }   // drifted out of view; slot reused near viewer

                alive++; esum += ag.energy;
                if (ag.buoyancy > 0f) surf++; else deep++;
            }

            Alive = alive; Surface = surf; Deep = deep; AvgEnergy = alive > 0 ? esum / alive : 0f;
            Render();

            logTimer += dt;
            if (logTimer > 3f) { logTimer = 0f; Debug.Log($"[PLANKTON] alive {alive} | surface {surf} / deep {deep} | avgEnergy {AvgEnergy:F2} | currents {(currents != null ? "on" : "warming up")}"); }
        }

        void SpawnChild(in Agent parent)
        {
            for (int i = 0; i < a.Length; i++)
                if (!a[i].alive)
                {
                    Agent c = parent;
                    c.alive = true;
                    c.buoyancy = Mathf.Clamp(parent.buoyancy + ((float)rng.NextDouble() - 0.5f) * 0.3f, -1f, 1f);
                    c.coupling = Mathf.Clamp(parent.coupling + ((float)rng.NextDouble() - 0.5f) * 0.2f, 0.1f, 1f);
                    c.size = Mathf.Clamp(parent.size + ((float)rng.NextDouble() - 0.5f) * 0.3f, 0.3f, 2.5f);
                    a[i] = c;
                    return;
                }
        }

        void BuildRenderer()
        {
            var go = new GameObject("PlanktonRender"); go.transform.SetParent(transform, false);
            ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true; main.playOnAwake = false; main.maxParticles = count;
            main.startLifetime = 1e9f; main.startSpeed = 0f; main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.enabled = false;
            var sh = ps.shape; sh.enabled = false;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.material = SoftSprite();
            rend.shadowCastingMode = ShadowCastingMode.Off;
            ps.Play();
            parts = new ParticleSystem.Particle[count];
        }

        void Render()
        {
            if (ps == null) return;
            int n = 0;
            for (int i = 0; i < a.Length; i++)
            {
                if (!a[i].alive) continue;
                Agent ag = a[i];
                parts[n].position = ag.pos;
                parts[n].startSize = ag.size * 0.9f;
                Color niche = ag.buoyancy > 0f ? new Color(0.55f, 1f, 0.65f) : new Color(1f, 0.62f, 0.3f);
                parts[n].startColor = niche * Mathf.Clamp01(0.45f + ag.energy * 0.4f);
                parts[n].remainingLifetime = 1e9f;
                parts[n].startLifetime = 1e9f;
                n++;
            }
            ps.SetParticles(parts, n);
        }

        static Material SoftSprite()
        {
            const int S = 16; var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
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
