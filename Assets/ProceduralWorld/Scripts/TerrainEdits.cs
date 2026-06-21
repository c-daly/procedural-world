using System.Collections.Concurrent;
using UnityEngine;

namespace ProceduralWorld
{
    /// <summary>
    /// Sparse, persistent height-deformation layer shared by all chunks. Lets the player
    /// dig (lower) or raise the terrain; edits survive chunk unload/reload because they
    /// live here, not on the chunk. Heightmap-based, so craters/mounds but no caves.
    /// </summary>
    public static class TerrainEdits
    {
        public const float Cell = 1.5f;   // deformation grid resolution (metres)
        // Concurrent so worker threads can read deltas during chunk generation while the main thread digs.
        static readonly ConcurrentDictionary<long, float> edits = new();

        static long Key(int gx, int gz) => ((long)gx << 32) ^ (uint)gz;
        static float Get(int gx, int gz) => edits.TryGetValue(Key(gx, gz), out float v) ? v : 0f;

        public static int Count => edits.Count;

        /// <summary>Bilinearly-interpolated height delta at a world position.</summary>
        public static float Delta(float x, float z)
        {
            if (edits.Count == 0) return 0f;
            float fx = x / Cell, fz = z / Cell;
            int x0 = Mathf.FloorToInt(fx), z0 = Mathf.FloorToInt(fz);
            float tx = fx - x0, tz = fz - z0;
            float d00 = Get(x0, z0), d10 = Get(x0 + 1, z0);
            float d01 = Get(x0, z0 + 1), d11 = Get(x0 + 1, z0 + 1);
            return Mathf.Lerp(Mathf.Lerp(d00, d10, tx), Mathf.Lerp(d01, d11, tx), tz);
        }

        /// <summary>Raise (amount &gt; 0) or dig (amount &lt; 0) a smooth circular area.</summary>
        public static void Modify(float wx, float wz, float radius, float amount)
        {
            int cx = Mathf.RoundToInt(wx / Cell), cz = Mathf.RoundToInt(wz / Cell);
            int r = Mathf.CeilToInt(radius / Cell);
            for (int gz = cz - r; gz <= cz + r; gz++)
                for (int gx = cx - r; gx <= cx + r; gx++)
                {
                    float px = gx * Cell, pz = gz * Cell;
                    float dist = Mathf.Sqrt((px - wx) * (px - wx) + (pz - wz) * (pz - wz));
                    if (dist > radius) continue;
                    float fall = Mathf.Cos(dist / radius * Mathf.PI * 0.5f); // 1 centre -> 0 edge
                    edits[Key(gx, gz)] = Get(gx, gz) + amount * fall;
                }
        }
    }
}
