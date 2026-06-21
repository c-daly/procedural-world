using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Rung 3 driver: a GA over the graph-based BodyGenome. Same headless batch evaluation as Evolver
    // (the whole population is simulated at once via Physics.Simulate; fitness = glide distance minus
    // the metabolic cost of mass), but over recursive body graphs instead of the flat glider genome.
    //
    // CreatureEvo.Run is a pure static method so it can be driven head-less from an editor script
    // (no play mode needed). CreatureEvolver is a thin MonoBehaviour for interactive runs / viewing.
    public static class CreatureEvo
    {
        public const float DropHeight = 60f, LaunchSpeed = 11f, Dt = 0.02f, CostPerMass = 18f;
        public const int MaxSteps = 850;

        public struct Result { public BodyGenome best; public float bestFit, bestDist, bestMass; public int bestParts; public string log; }

        public static Result Run(int population, int generations, int seed)
        {
            var sb = new System.Text.StringBuilder();
            var rng = new System.Random(seed);
            var pop = new List<BodyGenome>();
            for (int i = 0; i < population; i++) pop.Add(BodyGenome.Random(rng));

            BodyGenome best = null; float bestFit = -1e9f, bDist = 0f, bMass = 0f; int bParts = 0;
            const float mutationRate = 0.12f;

            for (int gen = 0; gen <= generations; gen++)
            {
                var fit = Evaluate(pop, out var dist, out var mass);
                var order = Enumerable.Range(0, pop.Count).OrderByDescending(i => fit[i]).ToArray();
                int top = order[0];
                if (fit[top] > bestFit) { bestFit = fit[top]; best = pop[top].Clone(); bDist = dist[top]; bMass = mass[top]; bParts = pop[top].PartCount(); }

                float avgParts = (float)pop.Average(g => g.PartCount());
                sb.AppendLine($"[CEVO] gen {gen,2}  bestFit {fit[top],7:F1}  (dist {dist[top],5:F0}m  mass {mass[top]:F2}  parts {pop[top].PartCount(),2})  avgFit {fit.Average(),7:F1}  avgParts {avgParts:F1}");

                if (gen == generations) break;

                int elites = Mathf.Max(2, population / 6);
                var next = new List<BodyGenome>();
                for (int i = 0; i < elites; i++) next.Add(pop[order[i]].Clone());                 // carry the best as-is
                while (next.Count < population)
                {
                    var parent = pop[order[rng.Next(Mathf.Min(pop.Count, elites * 2))]];
                    next.Add(parent.Mutate(rng, mutationRate));                                     // mutate the top tier
                }
                pop = next;
            }

            sb.AppendLine($"[CEVO] DONE  bestFit {bestFit:F1}  dist {bDist:F0}m  mass {bMass:F2}  parts {bParts}");
            return new Result { best = best, bestFit = bestFit, bestDist = bDist, bestMass = bMass, bestParts = bParts, log = sb.ToString() };
        }

        static float[] Evaluate(List<BodyGenome> genomes, out float[] dist, out float[] mass)
        {
            var prevMode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;

            int n = genomes.Count;
            var go = new GameObject[n]; var aero = new AeroForce[n];
            var start = new Vector3[n]; var landed = new bool[n];
            dist = new float[n]; mass = new float[n];

            for (int i = 0; i < n; i++)
            {
                go[i] = CreatureBuilder.Develop(genomes[i], out var surf);
                go[i].transform.position = new Vector3(i * 16f, DropHeight, 0f);
                aero[i] = go[i].AddComponent<AeroForce>(); aero[i].surfaces = surf;
                var rb = go[i].GetComponent<Rigidbody>();
                rb.linearVelocity = new Vector3(0f, 0f, LaunchSpeed);
                mass[i] = rb.mass;
                start[i] = go[i].transform.position;
            }

            for (int s = 0; s < MaxSteps; s++)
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
                Physics.Simulate(Dt);
            }
            for (int i = 0; i < n; i++)
            {
                if (!landed[i]) { var d = go[i].transform.position - start[i]; dist[i] = new Vector2(d.x, d.z).magnitude; }
                Object.DestroyImmediate(go[i]);
            }

            var fit = new float[n];
            for (int i = 0; i < n; i++) fit[i] = dist[i] - CostPerMass * mass[i];

            Physics.simulationMode = prevMode;
            return fit;
        }
    }

    // Interactive driver: run the GA on Start, then leave the champion standing in the scene to view.
    public class CreatureEvolver : MonoBehaviour
    {
        public int population = 24, generations = 30, seed = 20260621;

        void Start()
        {
            var res = CreatureEvo.Run(population, generations, seed);
            Debug.Log(res.log);
            if (res.best != null)
            {
                var champ = CreatureBuilder.Develop(res.best, out _);
                champ.name = "Champion";
                champ.transform.position = new Vector3(0f, 6f, 0f);
                var rb = champ.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = true;
                Debug.Log($"[CEVO] champion standing: parts {res.bestParts}  dist {res.bestDist:F0}m  mass {res.bestMass:F2}");
            }
        }
    }
}
