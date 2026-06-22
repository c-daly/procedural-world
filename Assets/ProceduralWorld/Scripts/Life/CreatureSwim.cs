using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Rung 4 driver: evolve swimmers. Headless batch -- build the articulated bodies, let them oscillate
    // in "water" (neutral buoyancy + anisotropic drag), measure how far each travels from rest. Fitness
    // is net displacement; nothing rewards HOW it swims, physics decides which gaits actually make thrust.
    public static class CreatureSwim
    {
        public const float Dt = 0.02f;
        public const int MaxSteps = 600;   // ~12 s of swimming

        public struct Result { public BodyGenome best; public float bestDist, bestMass; public string log; }

        public static Result Run(int population, int generations, int seed)
        {
            var sb = new System.Text.StringBuilder();
            var rng = new System.Random(seed);
            var pop = new List<BodyGenome>();
            for (int i = 0; i < population; i++) pop.Add(BodyGenome.Random(rng));

            BodyGenome best = null; float bestFit = -1e9f, bestDist = 0f, bMass = 0f;
            const float mutationRate = 0.14f, massCost = 0.1f;

            for (int gen = 0; gen <= generations; gen++)
            {
                var dist = Evaluate(pop, out var mass);
                var fit = new float[pop.Count];
                for (int i = 0; i < pop.Count; i++) fit[i] = dist[i] - massCost * mass[i];   // reward distance per unit mass
                var order = Enumerable.Range(0, pop.Count).OrderByDescending(i => fit[i]).ToArray();
                int top = order[0];
                if (fit[top] > bestFit) { bestFit = fit[top]; bestDist = dist[top]; best = pop[top].Clone(); bMass = mass[top]; }
                sb.AppendLine($"[SWIM] gen {gen,2}  best {dist[top],5:F1}m  (mass {mass[top]:F2})  avg {dist.Average(),5:F1}m");
                if (gen == generations) break;

                int elites = Mathf.Max(2, population / 6);
                var next = new List<BodyGenome>();
                for (int i = 0; i < elites; i++) next.Add(pop[order[i]].Clone());
                while (next.Count < population)
                    next.Add(pop[order[rng.Next(Mathf.Min(pop.Count, elites * 2))]].Mutate(rng, mutationRate));
                pop = next;
            }
            sb.AppendLine($"[SWIM] DONE  best swum {bestDist:F1}m  mass {bMass:F2}");
            return new Result { best = best, bestDist = bestDist, bestMass = bMass, log = sb.ToString() };
        }

        static float[] Evaluate(List<BodyGenome> genomes, out float[] mass)
        {
            var prevMode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;

            int n = genomes.Count;
            var go = new GameObject[n]; var sw = new Swimmer[n];
            var start = new Vector3[n];
            var dist = new float[n]; mass = new float[n];

            for (int i = 0; i < n; i++)
            {
                go[i] = SwimmerBuilder.Develop(genomes[i], new Vector3(i * 20f, 0f, 0f), out sw[i]);
                start[i] = Center(sw[i]);
                mass[i] = sw[i].drags.Sum(d => d.rb != null ? d.rb.mass : 0f);
            }

            for (int s = 0; s < MaxSteps; s++)
            {
                for (int i = 0; i < n; i++) if (sw[i] != null) sw[i].Step(Dt);
                Physics.Simulate(Dt);
            }

            for (int i = 0; i < n; i++)
            {
                Vector3 d = Center(sw[i]) - start[i];
                dist[i] = new Vector2(d.x, d.z).magnitude;
                Object.DestroyImmediate(go[i]);
            }

            Physics.simulationMode = prevMode;
            return dist;
        }

        static Vector3 Center(Swimmer sw)
        {
            if (sw == null || sw.drags.Count == 0) return Vector3.zero;
            Vector3 c = Vector3.zero; int n = 0;
            foreach (var d in sw.drags) if (d.rb != null) { c += d.rb.position; n++; }
            return n > 0 ? c / n : Vector3.zero;
        }
    }
}
