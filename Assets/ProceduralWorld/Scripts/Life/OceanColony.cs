using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using ProceduralWorld;

namespace ProceduralWorld.Life
{
    // Step 1, two tribes: graph-genome creatures living in the real ocean under LOCAL COMPETITION.
    //   * Drifters feed on photic (sunlight) food and compete by SHADING -- crowd the light layer and
    //     each body gets a thinner slice.
    //   * Rifters feed at the hydrothermal vents on the deep floor and compete by POSITION -- each vent
    //     emits a fixed flux, split among whoever crowds its mouth, weighted by proximity.
    // No fitness function: eat, pay metabolism for your mass, split a mutated child on surplus, die
    // when empty. Two orthogonal niches -> two selective regimes -> two lineages that evolve apart.
    // Passive drift for now (real buoyancy + hydro drag; surface currents carry drifters, the deep
    // rifters hold their vent); active swimming is the next rung.
    public class OceanColony : MonoBehaviour
    {
        [Header("Population")]
        public int sites = 6, driftPerSite = 4, riftPerSite = 3, maxCount = 110, seed = 20260621;

        [Header("Energy economy")]
        public float startEnergy = 6f, reproEnergy = 13f;
        public float metabolicRate = 0.25f, mutationRate = 0.12f, energyCap = 16f, disperseBase = 0.12f, disperseCostPerM = 0.002f;

        [Header("Drifters (photic / shading)")]
        public float feedRate = 5f;                 // energy/sec at full, unshaded light
        public float photicTarget = 12f, depthSpring = 0.6f, currentStrength = 2.5f;
        public float shadeRadius = 16f, shadeK = 0.7f;

        [Header("Rifters (vents / flux-sharing)")]
        public float ventEnergy = 8f;               // energy/sec a vent emits, split among claimants by proximity
        public float ventPin = 1.6f;                // spring holding a rifter at its vent

        public float hydroDensity = 2.0f;

        class Critter
        {
            public GameObject go; public Rigidbody rb; public BodyGenome genome; public float energy;
            public bool vent; public Vector3 home; public int ventIdx; public float prox; public int shade;
        }
        readonly List<Critter> pop = new List<Critter>();
        System.Random rng;
        OceanFood food; WorldSampler sampler; float seaY;
        OceanField field; volatile bool fieldReady;
        float[] sumProx;
        float logTimer;

        void Start()
        {
            rng = new System.Random(seed);
            food = FindFirstObjectByType<OceanFood>();
            var world = FindFirstObjectByType<InfiniteWorld>();
            if (world == null) { Debug.LogWarning("[COLONY] no InfiniteWorld; disabling"); enabled = false; return; }
            sampler = world.Sampler; seaY = world.seaLevelY;
            var oldPlankton = FindFirstObjectByType<Plankton>();
            if (oldPlankton != null) oldPlankton.enabled = false;   // retire the old player-tied plankton; this colony replaces it
            System.Threading.Tasks.Task.Run(() => { var f = new OceanField(sampler, sampler.Settings); field = f; fieldReady = true; });
            // Seeding is deferred to SeedColony() below: component Start order isn't guaranteed, so
            // reading OceanFood.Vents here can find an empty list (OceanFood places them in its own Start).
        }

        bool seeded; float seedWait;

        void SeedColony()
        {
            int nv = (food != null) ? food.Vents.Count : 0;
            sumProx = new float[Mathf.Max(1, nv)];

            // Founder colonies at the OPTIMAL spots: each of the first `sites` vents gets rifters at its
            // mouth and drifters in the sunlit column above it -- life spread across the ocean's hotspots.
            int s = Mathf.Clamp(nv > 0 ? nv : 1, 1, sites);
            for (int k = 0; k < s; k++)
            {
                Vector3 v = (nv > 0) ? food.Vents[k] : new Vector3(1739f, 0f, 8696f);
                Vector3 photic = new Vector3(v.x, seaY - photicTarget, v.z);
                for (int i = 0; i < driftPerSite; i++)
                    Spawn(BodyGenome.Random(rng), photic + new Vector3(Rand(22f), Rand(6f), Rand(22f)), startEnergy, false, Vector3.zero);
                for (int i = 0; i < riftPerSite; i++)
                    Spawn(BodyGenome.Random(rng), v + new Vector3(Rand(6f), 3f + Rand(2f), Rand(6f)), startEnergy, true, v);
            }
            Debug.Log($"[COLONY] seeded {s} founder sites ({driftPerSite} drifters + {riftPerSite} rifters each) across {nv} vents; sea y={seaY:F0}");
        }

        float Rand(float a) => (float)(rng.NextDouble() - 0.5) * 2f * a;

        // pick a nearby vent (nearest of a few random samples) so dispersal is a survivable local hop
        Vector3 NearbyVent(Vector3 from)
        {
            int n = food.Vents.Count, best = rng.Next(n); float bestD = float.MaxValue;
            for (int t = 0; t < 6; t++) { int idx = rng.Next(n); float d = (food.Vents[idx] - from).sqrMagnitude; if (d < bestD) { bestD = d; best = idx; } }
            return food.Vents[best];
        }

        void Spawn(BodyGenome g, Vector3 at, float energy, bool vent, Vector3 home)
        {
            var go = CreatureBuilder.Develop(g, out var surf);
            foreach (var col in go.GetComponentsInChildren<Collider>()) Destroy(col);   // drifters never collide: drop the compound colliders (big physics + memory saving)
            go.name = vent ? "Rifter" : "Drifter";
            go.transform.SetParent(transform, true);
            go.transform.position = at;
            var rb = go.GetComponent<Rigidbody>();
            rb.useGravity = false; rb.linearDamping = 1.2f; rb.angularDamping = 1.5f;
            rb.detectCollisions = false; rb.inertiaTensor = Vector3.one * 0.5f;   // no colliders -> skip collision, set a sane inertia
            var aero = go.AddComponent<AeroForce>(); aero.surfaces = surf; aero.airDensity = hydroDensity;
            Tint(go, vent ? new Color(1f, 0.5f, 0.2f) : new Color(0.45f, 0.85f, 0.55f));
            pop.Add(new Critter { go = go, rb = rb, genome = g, energy = energy, vent = vent, home = home });
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (!seeded)
            {
                seedWait += dt;
                if ((food != null && food.Vents.Count > 0) || seedWait > 3f) { SeedColony(); seeded = true; }
                return;   // wait until OceanFood has actually placed the vents
            }
            if (sumProx != null) for (int k = 0; k < sumProx.Length; k++) sumProx[k] = 0f;

            // PASS 1 -- competition state: shading counts for drifters, flux claims for rifters
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i]; if (c.go == null || c.rb == null) continue;
                Vector3 p = c.rb.position;
                if (c.vent)
                {
                    c.ventIdx = (food != null) ? food.NearestVent(p.x, p.y, p.z, out c.prox) : -1;
                    if (c.ventIdx >= 0 && c.ventIdx < sumProx.Length) sumProx[c.ventIdx] += c.prox;
                }
                else
                {
                    int n = 0;
                    for (int j = 0; j < pop.Count; j++)
                    {
                        if (j == i) continue; var o = pop[j]; if (o.vent || o.rb == null) continue;
                        if ((o.rb.position - p).sqrMagnitude < shadeRadius * shadeRadius) n++;
                    }
                    c.shade = n;
                }
            }

            // PASS 2 -- physics + energy + birth/death
            for (int i = pop.Count - 1; i >= 0; i--)
            {
                var c = pop[i];
                if (c.go == null || c.rb == null) { pop.RemoveAt(i); continue; }
                Vector3 p = c.rb.position;

                float gain;
                if (c.vent)
                {
                    c.rb.AddForce((c.home - p) * ventPin, ForceMode.Acceleration);   // hold the vent (deep; no surface current)
                    gain = (c.ventIdx >= 0 && sumProx[c.ventIdx] > 1e-4f) ? ventEnergy * c.prox / sumProx[c.ventIdx] : 0f;
                }
                else
                {
                    c.rb.AddForce(Vector3.up * depthSpring * (seaY - photicTarget - p.y), ForceMode.Acceleration);
                    if (fieldReady && field != null) { Vector2 cur = field.CurrentAt(p.x, p.z); c.rb.AddForce(new Vector3(cur.x, 0f, cur.y) * currentStrength, ForceMode.Acceleration); }
                    float light = food != null ? Mathf.Clamp01(food.PhoticAt(p.x, p.y, p.z)) : 0f;
                    gain = feedRate * light / (1f + shadeK * c.shade);
                }

                c.energy += gain * dt;
                c.energy -= metabolicRate * c.rb.mass * dt;
                if (c.energy > energyCap) c.energy = energyCap;   // no hoarding your way to immortality

                if (c.energy <= 0f) { Destroy(c.go); pop.RemoveAt(i); continue; }
                if (c.energy >= reproEnergy && pop.Count < maxCount)
                {
                    c.energy *= 0.5f;
                    var child = c.genome.Mutate(rng, mutationRate);
                    // pressure = how crowded the parent is; pressured parents send pioneers to a fresh site
                    float pressure = c.vent
                        ? (c.ventIdx >= 0 && c.ventIdx < sumProx.Length ? sumProx[c.ventIdx] * 0.15f : 0f)
                        : c.shade * 0.06f;
                    int nvCount = (food != null) ? food.Vents.Count : 0;
                    if (nvCount > 0 && rng.NextDouble() < disperseBase + pressure)
                    {
                        Vector3 dest = NearbyVent(p);                            // a survivable hop, not a teleport across the map
                        float arriveE = c.energy - Vector3.Distance(p, dest) * disperseCostPerM;   // energy burned crossing the food-less deep
                        if (arriveE > 0.5f)                                      // made the crossing -> founds a colony
                        {
                            if (c.vent) Spawn(child, dest + new Vector3(Rand(6f), 3f + Rand(2f), Rand(6f)), arriveE, true, dest);
                            else Spawn(child, new Vector3(dest.x + Rand(20f), seaY - photicTarget, dest.z + Rand(20f)), arriveE, false, Vector3.zero);
                        }
                        // else: the pioneer starved on the way -- no colony founded
                    }
                    else Spawn(child, p + new Vector3(Rand(3f), Rand(2f), Rand(3f)), c.energy, c.vent, c.home);
                }
            }

            logTimer += dt;
            if (logTimer >= 4f) { logTimer = 0f; Log(); }
        }

        void Log()
        {
            var d = pop.Where(c => !c.vent).ToList();
            var r = pop.Where(c => c.vent).ToList();
            string ds = d.Count > 0 ? $"D {d.Count,3} e{d.Average(c => c.energy),4:F1} m{d.Average(c => c.rb.mass):F2} p{(float)d.Average(c => c.genome.PartCount()):F1}" : "D   0 (extinct)";
            string rs = r.Count > 0 ? $"R {r.Count,3} e{r.Average(c => c.energy),4:F1} m{r.Average(c => c.rb.mass):F2} p{(float)r.Average(c => c.genome.PartCount()):F1}" : "R   0 (extinct)";
            var occ = new HashSet<int>(); foreach (var c in r) if (c.ventIdx >= 0) occ.Add(c.ventIdx);
            Debug.Log($"[COLONY] {ds}  |  {rs}  | vents {occ.Count}/{(food != null ? food.Vents.Count : 0)} occupied  | currents {(fieldReady ? "on" : "warming")}");
        }

        void Tint(GameObject go, Color c)
        {
            var mpb = new MaterialPropertyBlock();
            mpb.SetColor("_BaseColor", c);
            foreach (var mr in go.GetComponentsInChildren<MeshRenderer>()) mr.SetPropertyBlock(mpb);
        }

        public int Population => pop.Count;
        public int Drifters { get { int n = 0; for (int i = 0; i < pop.Count; i++) if (!pop[i].vent) n++; return n; } }
        public int Rifters { get { int n = 0; for (int i = 0; i < pop.Count; i++) if (pop[i].vent) n++; return n; } }
        public float AvgEnergy { get { if (pop.Count == 0) return 0f; float e = 0f; for (int i = 0; i < pop.Count; i++) e += pop[i].energy; return e / pop.Count; } }
        public bool CurrentsReady => fieldReady;
        public int Colonies { get { var s = new HashSet<int>(); for (int i = 0; i < pop.Count; i++) if (pop[i].vent && pop[i].ventIdx >= 0) s.Add(pop[i].ventIdx); return s.Count; } }
        public float DrifterMass { get { float m = 0f; int n = 0; for (int i = 0; i < pop.Count; i++) if (!pop[i].vent && pop[i].rb != null) { m += pop[i].rb.mass; n++; } return n > 0 ? m / n : 0f; } }
        public float RifterMass { get { float m = 0f; int n = 0; for (int i = 0; i < pop.Count; i++) if (pop[i].vent && pop[i].rb != null) { m += pop[i].rb.mass; n++; } return n > 0 ? m / n : 0f; } }
    }
}
