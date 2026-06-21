using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using ProceduralWorld;

namespace ProceduralWorld.Life
{
    // Step 1 of getting evolution into the real world: a living colony of graph-genome creatures
    // adrift in the actual ocean. No batch fitness -- each one eats from the OceanFood field, pays
    // metabolism for the mass it carries, splits off a mutated child when it banks a surplus, and
    // dies when it empties. Selection is implicit: bodies that gather more than they spend leave more
    // offspring. Passive drift for now -- real hydro drag (AeroForce) + buoyancy from the real body,
    // carried by the OceanField currents; active swimming is the next rung. Keep the population modest:
    // these are real compound rigidbodies, not cheap particles.
    public class OceanColony : MonoBehaviour
    {
        [Header("Population")]
        public int startCount = 24, maxCount = 60, seed = 20260621;

        [Header("Energy economy")]
        public float startEnergy = 6f, reproEnergy = 13f;
        public float feedRate = 5f;          // energy/sec at full food
        public float metabolicRate = 0.08f;  // energy/sec per unit mass
        public float mutationRate = 0.12f;

        [Header("Drift physics")]
        public float photicTarget = 12f;     // hover this far below the surface (in the photic food)
        public float depthSpring = 0.6f;
        public float currentStrength = 2.5f;
        public float hydroDensity = 2.0f;    // AeroForce's "air" density, used here as water

        class Critter { public GameObject go; public Rigidbody rb; public BodyGenome genome; public float energy; }
        readonly List<Critter> pop = new List<Critter>();
        System.Random rng;
        OceanFood food; WorldSampler sampler; float seaY;
        OceanField field; volatile bool fieldReady;
        Vector3 seedCenter;
        float logTimer;

        void Start()
        {
            rng = new System.Random(seed);
            food = FindFirstObjectByType<OceanFood>();
            var world = FindFirstObjectByType<InfiniteWorld>();
            if (world == null) { Debug.LogWarning("[COLONY] no InfiniteWorld; disabling"); enabled = false; return; }
            sampler = world.Sampler; seaY = world.seaLevelY;

            // build the current field off-thread (heavy Poisson solve), like the plankton do
            System.Threading.Tasks.Task.Run(() => { var f = new OceanField(sampler, sampler.Settings); field = f; fieldReady = true; });

            // seed in the photic zone over a guaranteed-ocean column (a vent's x/z, but up near the light)
            Vector3 col = (food != null && food.Vents.Count > 0) ? food.Vents[0] : new Vector3(1739f, 0f, 8696f);
            seedCenter = new Vector3(col.x, seaY - photicTarget, col.z);
            for (int i = 0; i < startCount; i++)
                Spawn(BodyGenome.Random(rng), seedCenter + new Vector3(Rand(50f), Rand(8f), Rand(50f)), startEnergy);

            Debug.Log($"[COLONY] seeded {pop.Count} graph-genome drifters at ({seedCenter.x:F0},{seedCenter.y:F0},{seedCenter.z:F0}); sea y={seaY:F0}");
        }

        float Rand(float a) => (float)(rng.NextDouble() - 0.5) * 2f * a;

        void Spawn(BodyGenome g, Vector3 at, float energy)
        {
            var go = CreatureBuilder.Develop(g, out var surf);
            go.name = "Drifter";
            go.transform.SetParent(transform, true);
            go.transform.position = at;
            var rb = go.GetComponent<Rigidbody>();
            rb.useGravity = false;
            rb.linearDamping = 1.2f; rb.angularDamping = 1.5f;
            var aero = go.AddComponent<AeroForce>();   // applies real per-surface hydro forces each FixedUpdate
            aero.surfaces = surf; aero.airDensity = hydroDensity;
            pop.Add(new Critter { go = go, rb = rb, genome = g, energy = energy });
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            for (int i = pop.Count - 1; i >= 0; i--)
            {
                var c = pop[i];
                if (c.go == null || c.rb == null) { pop.RemoveAt(i); continue; }
                Vector3 p = c.rb.position;

                // hover in the photic band (gentle restoring toward the food layer)
                c.rb.AddForce(Vector3.up * depthSpring * (seaY - photicTarget - p.y), ForceMode.Acceleration);
                // drift with the surface currents
                if (fieldReady && field != null)
                {
                    Vector2 cur = field.CurrentAt(p.x, p.z);
                    c.rb.AddForce(new Vector3(cur.x, 0f, cur.y) * currentStrength, ForceMode.Acceleration);
                }

                // energy: eat the food field, pay metabolism for the mass carried
                float f = food != null ? Mathf.Clamp01(food.FoodAt(p.x, p.y, p.z)) : 0f;
                c.energy += feedRate * f * dt;
                c.energy -= metabolicRate * c.rb.mass * dt;

                if (c.energy <= 0f) { Destroy(c.go); pop.RemoveAt(i); continue; }
                if (c.energy >= reproEnergy && pop.Count < maxCount)
                {
                    c.energy *= 0.5f;
                    Spawn(c.genome.Mutate(rng, mutationRate), p + new Vector3(Rand(3f), Rand(2f), Rand(3f)), c.energy);
                }
            }

            logTimer += dt;
            if (logTimer >= 3f)
            {
                logTimer = 0f;
                if (pop.Count == 0) { Debug.Log("[COLONY] extinct"); return; }
                float e = pop.Average(c => c.energy);
                float m = pop.Average(c => c.rb != null ? c.rb.mass : 0f);
                float pr = (float)pop.Average(c => c.genome.PartCount());
                Debug.Log($"[COLONY] pop {pop.Count,3}  avgEnergy {e,5:F1}  avgMass {m:F2}  avgParts {pr:F1}  currents {(fieldReady ? "on" : "warming")}");
            }
        }

        public int Population => pop.Count;
    }
}
