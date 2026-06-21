using UnityEngine;

namespace ProceduralWorld.Life
{
    // Drop this on an empty GameObject and press Play: it evolves a quality-diversity archive and
    // lays the diverse champions out in a row, kinematic, to walk around and inspect. The evolved
    // menagerie, live -- one best glider per morphological niche, simplest on the left.
    public class CreatureArchiveViewer : MonoBehaviour
    {
        public int batches = 40, batchSize = 24, seed = 20260621;
        public float spacing = 6f;

        void Start()
        {
            var archive = CreatureQD.Run(batches, batchSize, seed, out string log);
            Debug.Log(log);

            int col = 0;
            for (int p = 0; p < CreatureQD.PartBins; p++)
            {
                CreatureQD.Cell? best = null;
                for (int a = 0; a < CreatureQD.AreaBins; a++)
                {
                    var c = archive[p, a];
                    if (c.filled && (best == null || c.fit > best.Value.fit)) best = c;
                }
                if (best == null) continue;

                var go = CreatureBuilder.Develop(best.Value.genome, out _);
                go.name = $"Champ_{best.Value.parts}p_{best.Value.dist:F0}m";
                var rb = go.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = true;
                go.transform.position = new Vector3(col * spacing, 2.5f, 0f);
                col++;
            }
            Debug.Log($"[VIEWER] {col} evolved champions laid out along +X; walk the row to inspect.");
        }
    }
}
