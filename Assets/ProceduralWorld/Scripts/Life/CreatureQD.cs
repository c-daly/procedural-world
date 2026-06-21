using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Rung 3b: QUALITY-DIVERSITY (MAP-Elites-lite) over the body graph.
    //
    // A single "max glide" objective collapses to one minimal wing. That's optimization, not the
    // open-ended diversity we want. So instead of keeping the single best, we keep an ARCHIVE binned
    // by a morphological descriptor -- built part count x total lifting-surface area -- and store the
    // best glider in each niche. Mutating from random filled cells fills the grid, so the output is a
    // SPREAD of evolved morphologies (simple parts, surprising diversity), each the local champion of
    // its own body plan. This is the "no single fitness function / local competition" intent.
    public static class CreatureQD
    {
        public const int PartBins = 8;   // built-part-count niches (~3 parts wide)
        public const int AreaBins = 5;   // total lifting-surface-area niches

        public struct Cell { public BodyGenome genome; public float fit, dist, mass, area; public int parts; public bool filled; }

        public static Cell[,] Run(int batches, int batchSize, int seed, out string log)
        {
            var sb = new System.Text.StringBuilder();
            var rng = new System.Random(seed);
            var archive = new Cell[PartBins, AreaBins];

            var init = new List<BodyGenome>();
            for (int i = 0; i < batchSize * 2; i++) init.Add(BodyGenome.Random(rng));
            Insert(archive, init);

            for (int b = 0; b < batches; b++)
            {
                var elites = Filled(archive);
                var batch = new List<BodyGenome>();
                for (int i = 0; i < batchSize; i++)
                    batch.Add(elites.Count == 0 ? BodyGenome.Random(rng) : elites[rng.Next(elites.Count)].genome.Mutate(rng, 0.13f));
                Insert(archive, batch);
            }

            var filled = Filled(archive);
            sb.AppendLine($"[QD] archive {filled.Count}/{PartBins * AreaBins} niches filled");
            sb.AppendLine($"[QD] best glide-fitness anywhere: {(filled.Count == 0 ? 0f : filled.Max(c => c.fit)):F1}");
            sb.AppendLine("[QD] niche map  (rows = part count, cols = surface area;  d = glide dist, m = mass):");
            for (int p = PartBins - 1; p >= 0; p--)
            {
                var row = new System.Text.StringBuilder($"  parts~{p * 3 + 1,2}: ");
                for (int a = 0; a < AreaBins; a++)
                    row.Append(archive[p, a].filled ? $"[d{archive[p, a].dist,4:F0} m{archive[p, a].mass,4:F1}]" : "[    --    ]");
                sb.AppendLine(row.ToString());
            }
            log = sb.ToString();
            return archive;
        }

        static List<Cell> Filled(Cell[,] a)
        {
            var list = new List<Cell>();
            foreach (var c in a) if (c.filled) list.Add(c);
            return list;
        }

        static int PartBin(int parts) => Mathf.Clamp((parts - 1) / 3, 0, PartBins - 1);
        static int AreaBin(float area) => Mathf.Clamp((int)(area / 1.2f), 0, AreaBins - 1);

        static void Insert(Cell[,] archive, List<BodyGenome> genomes)
        {
            var fit = Evaluate(genomes, out var dist, out var mass, out var parts, out var area);
            for (int i = 0; i < genomes.Count; i++)
            {
                int pb = PartBin(parts[i]), ab = AreaBin(area[i]);
                if (!archive[pb, ab].filled || fit[i] > archive[pb, ab].fit)
                    archive[pb, ab] = new Cell { genome = genomes[i].Clone(), fit = fit[i], dist = dist[i], mass = mass[i], parts = parts[i], area = area[i], filled = true };
            }
        }

        static float[] Evaluate(List<BodyGenome> genomes, out float[] dist, out float[] mass, out int[] parts, out float[] area)
        {
            var prevMode = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;

            int n = genomes.Count;
            var go = new GameObject[n]; var aero = new AeroForce[n];
            var start = new Vector3[n]; var landed = new bool[n];
            dist = new float[n]; mass = new float[n]; parts = new int[n]; area = new float[n];

            for (int i = 0; i < n; i++)
            {
                go[i] = CreatureBuilder.Develop(genomes[i], out var surf, out int built);
                parts[i] = built; area[i] = surf.Sum(s => s.area);
                go[i].transform.position = new Vector3(i * 16f, CreatureEvo.DropHeight, 0f);
                aero[i] = go[i].AddComponent<AeroForce>(); aero[i].surfaces = surf;
                var rb = go[i].GetComponent<Rigidbody>();
                rb.linearVelocity = new Vector3(0f, 0f, CreatureEvo.LaunchSpeed);
                mass[i] = rb.mass;
                start[i] = go[i].transform.position;
            }

            for (int s = 0; s < CreatureEvo.MaxSteps; s++)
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
                Physics.Simulate(CreatureEvo.Dt);
            }
            for (int i = 0; i < n; i++)
            {
                if (!landed[i]) { var d = go[i].transform.position - start[i]; dist[i] = new Vector2(d.x, d.z).magnitude; }
                Object.DestroyImmediate(go[i]);
            }

            var fit = new float[n];
            for (int i = 0; i < n; i++) fit[i] = dist[i] - CreatureEvo.CostPerMass * mass[i];
            Physics.simulationMode = prevMode;
            return fit;
        }
    }
}
