using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Pure, deterministic uniform-grid neighbour index over Ent positions (XZ plane; y ignored -- 2a horizontal).
    // Build in the caller's list order (pop is id-ascending, so inserts are id-ordered); Query returns pop-indices
    // within a radius. No RNG, no Unity beyond Vector3. Rebuilt each fixed tick by OceanColony (SP3 predation sense).
    internal sealed class SpatialHash
    {
        readonly float _cell;
        readonly Dictionary<long, List<int>> _buckets;
        List<Ent> _pop;

        internal SpatialHash(float cellSize, int expectedCount)
        {
            _cell = Mathf.Max(1f, cellSize);
            _buckets = new Dictionary<long, List<int>>(Mathf.Max(16, expectedCount));
        }

        static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
        int C(float v) => Mathf.FloorToInt(v / _cell);

        internal void Build(List<Ent> pop)
        {
            _pop = pop;
            foreach (var b in _buckets.Values) b.Clear();
            for (int i = 0; i < pop.Count; i++)
            {
                var p = pop[i].pos;
                long k = Key(C(p.x), C(p.z));
                if (!_buckets.TryGetValue(k, out var list)) { list = new List<int>(4); _buckets[k] = list; }
                list.Add(i);
            }
        }

        // Fills outIdx with pop-indices whose XZ distance to `at` <= radius; returns count (clamped to outIdx.Length).
        internal int Query(Vector3 at, float radius, int[] outIdx)
        {
            int n = 0; float r2 = radius * radius;
            int minx = C(at.x - radius), maxx = C(at.x + radius);
            int minz = C(at.z - radius), maxz = C(at.z + radius);
            for (int cx = minx; cx <= maxx; cx++)
                for (int cz = minz; cz <= maxz; cz++)
                    if (_buckets.TryGetValue(Key(cx, cz), out var list))
                        for (int j = 0; j < list.Count; j++)
                        {
                            int idx = list[j];
                            var p = _pop[idx].pos;
                            float dx = p.x - at.x, dz = p.z - at.z;
                            if (dx * dx + dz * dz <= r2) { if (n < outIdx.Length) outIdx[n++] = idx; else return n; }
                        }
            return n;
        }
    }
}
