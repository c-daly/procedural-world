using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Rung 2: a genetic algorithm over glider genomes. Each generation is evaluated headless and fast
    // via manual Physics.Simulate (the whole population at once, no waiting on real time), then selected
    // and mutated. Fitness = how far the body's FORM carries it from a fixed drop.
    public class Evolver : MonoBehaviour
    {
        public int population = 24, generations = 30;
        public float dropHeight = 60f, launchSpeed = 11f, dt = 0.02f;
        public int maxSteps = 850;
        public float mutationRate = 0.12f;
        public float costPerMass = 18f;   // metabolic cost (token energy-OUT): a body must earn its mass

        List<GliderGenome> pop;
        float[] lastDist, lastMass;        // for logging the champion's raw distance + mass
        readonly System.Random rng = new System.Random(20260620);
        int gen;
        GliderGenome best; float bestFit = -1f;

        void Start()
        {
            BuildGround();
            pop = new List<GliderGenome>();
            for (int i = 0; i < population; i++) pop.Add(GliderGenome.Random(rng));
            Debug.Log($"[EVO] start: pop {population}, {generations} generations");
        }

        void Update()
        {
            if (gen > generations) return;
            if (gen == generations) { Finish(); gen++; return; }

            float[] fit = Evaluate(pop);
            var order = Enumerable.Range(0, pop.Count).OrderByDescending(i => fit[i]).ToArray();
            float bf = fit[order[0]], avg = fit.Average();
            var champ = pop[order[0]];
            if (bf > bestFit) { bestFit = bf; best = champ.Clone(); }
            Debug.Log($"[EVO] gen {gen,2}  bestFit {bf,6:F1}  (dist {lastDist[order[0]],5:F0}m  mass {lastMass[order[0]]:F2})  avgFit {avg,6:F1}  wings {champ.wings.Count}");

            int elites = Mathf.Max(2, population / 6);
            var next = new List<GliderGenome>();
            for (int i = 0; i < elites; i++) next.Add(pop[order[i]].Clone());     // keep the best as-is
            while (next.Count < population)
            {
                var parent = pop[order[rng.Next(Mathf.Min(pop.Count, elites * 2))]];
                next.Add(parent.Mutate(rng, mutationRate));                        // mutate the top tier
            }
            pop = next;
            gen++;
        }

        float[] Evaluate(List<GliderGenome> genomes)
        {
            var prevMode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;

            int n = genomes.Count;
            var go = new GameObject[n]; var aero = new AeroForce[n];
            var start = new Vector3[n]; var landed = new bool[n]; var dist = new float[n]; var mass = new float[n];
            for (int i = 0; i < n; i++)
            {
                go[i] = GliderBuilder.Develop(genomes[i], out var surf);
                go[i].transform.position = new Vector3(i * 12f, dropHeight, 0f);
                aero[i] = go[i].AddComponent<AeroForce>(); aero[i].surfaces = surf;
                var rb = go[i].GetComponent<Rigidbody>();
                rb.linearVelocity = new Vector3(0f, 0f, launchSpeed);
                mass[i] = rb.mass;
                start[i] = go[i].transform.position;
            }

            for (int s = 0; s < maxSteps; s++)
            {
                bool all = true;
                for (int i = 0; i < n; i++)
                {
                    if (landed[i]) continue;
                    aero[i].Step();
                    if (go[i].transform.position.y <= 1.5f)
                    {
                        landed[i] = true;
                        var d = go[i].transform.position - start[i];
                        dist[i] = new Vector2(d.x, d.z).magnitude;
                    }
                    else all = false;
                }
                if (all) break;
                Physics.Simulate(dt);
            }
            for (int i = 0; i < n; i++)
            {
                if (!landed[i]) { var d = go[i].transform.position - start[i]; dist[i] = new Vector2(d.x, d.z).magnitude; }
                Destroy(go[i]);
            }

            // fitness = net distance after paying the metabolic cost of carrying this mass
            var fit = new float[n];
            for (int i = 0; i < n; i++) fit[i] = dist[i] - costPerMass * mass[i];
            lastDist = dist; lastMass = mass;

            Physics.simulationMode = prevMode;
            return fit;
        }

        void Finish()
        {
            if (best == null) return;
            string json = JsonUtility.ToJson(best);
            File.WriteAllText(Path.Combine(Application.dataPath, "..", "Temp", "best_glider.json"), json);
            Debug.Log($"[EVO] DONE  bestFit {bestFit:F1}  wings {best.wings.Count}");
            Debug.Log($"[EVO] saved best_glider.json {json}");
        }

        void BuildGround()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground"; ground.transform.position = new Vector3(150f, 0f, 40f);
            ground.transform.localScale = new Vector3(80f, 1f, 80f);
        }
    }
}
