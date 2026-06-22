using UnityEngine;

namespace ProceduralWorld
{
    // The plankton layer: photosynthetic producers as a grid of biomass that regrows toward a patchy
    // carrying capacity and is grazed down locally. Each cell carries TWO evolving defenses --
    // toughness (mechanical armor) and toxicity (chemical poison). They are DIFFERENT defenses: a grazer
    // needs crushing power to beat toughness and detox to beat toxicity, so a grazer adapted to one is
    // helpless against the other. Both cost growth; the densest local strain colonizes recovering water,
    // so defenses track the grazers -- a coevolutionary race in two dimensions.
    public class PlanktonField
    {
        readonly int n;
        readonly float worldSize, cell;
        readonly float[] density, cap, tough, toxic;
        readonly System.Random rng;
        public float growth = 0.30f;       // faster logistic regrowth
        public float seedRate = 0.02f;      // density-INDEPENDENT recovery: stripped patches bounce back instead of staying dead -> damps the grazer boom-bust
        public float defenseCost = 0.45f;    // how much armor+toxin together slow growth
        public float defenseSpread = 0.06f;  // how fast the winning strain colonizes neighbours
        public float defenseMut = 0.03f;     // mutation in each defense

        public PlanktonField(float worldSize, int n, int seed, float capScale)
        {
            this.worldSize = worldSize; this.n = Mathf.Max(8, n); cell = worldSize / this.n;
            int m = this.n * this.n;
            density = new float[m]; cap = new float[m]; tough = new float[m]; toxic = new float[m];
            rng = new System.Random(seed);
            float ox = (float)rng.NextDouble() * 1000f, oz = (float)rng.NextDouble() * 1000f;
            for (int z = 0; z < this.n; z++)
                for (int x = 0; x < this.n; x++)
                {
                    float bloom = Mathf.PerlinNoise(ox + x * 0.05f, oz + z * 0.05f);
                    float c = Mathf.Lerp(0.2f, 1f, bloom) * capScale;
                    int i = z * this.n + x;
                    cap[i] = c; density[i] = c * 0.6f;
                    tough[i] = 0.04f + 0.04f * (float)rng.NextDouble();
                    toxic[i] = 0.04f + 0.04f * (float)rng.NextDouble();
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
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    int i = z * n + x;
                    float d = density[i], c = cap[i];
                    float g = growth * (1f - defenseCost * (tough[i] + toxic[i]));   // both defenses slow growth
                    d += g * d * (1f - d / Mathf.Max(c, 1e-3f)) * dt + seedRate * c * dt;
                    density[i] = Mathf.Clamp(d, 0f, c);

                    // the densest neighbour (the local winner) colonizes this cell's strain -- both defenses
                    int xe = (x + 1) % n, xw = (x - 1 + n) % n, zn = (z + 1) % n, zs = (z - 1 + n) % n;
                    int best = i; float bd = density[i];
                    int e = z * n + xe; if (density[e] > bd) { bd = density[e]; best = e; }
                    int w = z * n + xw; if (density[w] > bd) { bd = density[w]; best = w; }
                    int north = zn * n + x; if (density[north] > bd) { bd = density[north]; best = north; }
                    int south = zs * n + x; if (density[south] > bd) { best = south; }
                    if (best != i)
                    {
                        tough[i] += (tough[best] - tough[i]) * defenseSpread * dt;
                        toxic[i] += (toxic[best] - toxic[i]) * defenseSpread * dt;
                    }
                    tough[i] = Mathf.Clamp(tough[i] + (float)(rng.NextDouble() - 0.5) * defenseMut * dt, 0f, 1f);
                    toxic[i] = Mathf.Clamp(toxic[i] + (float)(rng.NextDouble() - 0.5) * defenseMut * dt, 0f, 1f);
                }
        }

        public float DensityAt(float x, float z) => density[Idx(x, z)];
        public float CapAt(float x, float z) => cap[Idx(x, z)];
        public float ToughAt(float x, float z) => tough[Idx(x, z)];
        public float ToxicAt(float x, float z) => toxic[Idx(x, z)];

        public int Cells => n * n;                       // so predation can reuse this grid as a prey-biomass layer
        public int CellOf(float x, float z) => Idx(x, z);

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

        public float AverageTough()   // density-weighted: the armor of the standing biomass
        {
            float s = 0f, w = 0f;
            for (int i = 0; i < density.Length; i++) { s += tough[i] * density[i]; w += density[i]; }
            return w > 1e-3f ? s / w : 0f;
        }

        public float AverageToxic()
        {
            float s = 0f, w = 0f;
            for (int i = 0; i < density.Length; i++) { s += toxic[i] * density[i]; w += density[i]; }
            return w > 1e-3f ? s / w : 0f;
        }
    }
}
