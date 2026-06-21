using UnityEngine;

namespace ProceduralWorld
{
    // The plankton layer: simple photosynthetic primary producers drifting in the sunlit surface.
    // A coarse grid of biomass that regrows logistically toward a patchy (noise-based) carrying
    // capacity and is grazed down locally by the creatures. Depletion is the grazers' competition and
    // the reason they must keep moving: graze a bloom out, swim to the next. The world loops, so the
    // grid wraps. This is the FOOD; the creatures are the animals that eat it.
    public class PlanktonField
    {
        readonly int n;
        readonly float worldSize, cell;
        readonly float[] density, cap;
        public float growth = 0.12f;     // logistic regrowth rate
        public float seedRate = 0.0015f; // lets a fully-grazed cell recover from zero

        public PlanktonField(float worldSize, int n, int seed, float capScale)
        {
            this.worldSize = worldSize; this.n = Mathf.Max(8, n); cell = worldSize / this.n;
            density = new float[this.n * this.n]; cap = new float[this.n * this.n];
            var rng = new System.Random(seed);
            float ox = (float)rng.NextDouble() * 1000f, oz = (float)rng.NextDouble() * 1000f;
            for (int z = 0; z < this.n; z++)
                for (int x = 0; x < this.n; x++)
                {
                    float bloom = Mathf.PerlinNoise(ox + x * 0.05f, oz + z * 0.05f);   // patchy blooms
                    float c = Mathf.Lerp(0.2f, 1f, bloom) * capScale;
                    int i = z * this.n + x;
                    cap[i] = c; density[i] = c * 0.6f;   // start partway grown
                }
        }

        int Idx(float x, float z)
        {
            int ix = Mathf.FloorToInt(Mathf.Repeat(x, worldSize) / cell);
            int iz = Mathf.FloorToInt(Mathf.Repeat(z, worldSize) / cell);
            ix = Mathf.Clamp(ix, 0, n - 1); iz = Mathf.Clamp(iz, 0, n - 1);
            return iz * n + ix;
        }

        public void Tick(float dt)
        {
            for (int i = 0; i < density.Length; i++)
            {
                float d = density[i], c = cap[i];
                d += growth * d * (1f - d / Mathf.Max(c, 1e-3f)) * dt + seedRate * c * dt;
                density[i] = Mathf.Clamp(d, 0f, c);
            }
        }

        public float DensityAt(float x, float z) => density[Idx(x, z)];
        public float CapAt(float x, float z) => cap[Idx(x, z)];

        // graze: remove a little biomass from the local cell. One grazer barely dents a bloom; it takes
        // a crowd to strip it -- so depletion is the grazers' competition without starving a lone feeder.
        public void Deplete(float x, float z, float amount)
        {
            int i = Idx(x, z);
            density[i] = Mathf.Max(0f, density[i] - amount);
        }

        public float AverageDensity()
        {
            float s = 0f; for (int i = 0; i < density.Length; i++) s += density[i];
            return s / density.Length;
        }
    }
}
