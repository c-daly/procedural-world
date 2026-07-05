using UnityEngine;
using ProceduralWorld;

namespace ProceduralWorld.Life
{
    // The defined ocean as a global, persistent structure: where the sea is, plus its surface-current
    // field. Currents are wind-driven gyres, solved as a stream function (Poisson) so the flow is
    // divergence-free (water is conserved) and parallel to coasts (psi = 0 over land). Life queries this.
    public class OceanField
    {
        public readonly int N;
        public readonly float worldSize;
        public readonly bool[] ocean;
        public readonly Vector2[] current;   // normalized 0..1 surface velocity per cell

        public OceanField(WorldSampler s, WorldSettings cfg, int res = 128, int iters = 2500)
        {
            N = res; worldSize = cfg.worldSize;
            ocean = new bool[N * N];
            var F = new float[N * N];

            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    float x = (i + 0.5f) / N * worldSize, z = (j + 0.5f) / N * worldSize;
                    var sm = s.Sample(x, z);
                    ocean[j * N + i] = sm.isWater && sm.waterLevel < 2f;
                    // wind-stress-curl forcing: latitude-banded (trade vs westerly shear) -> alternating gyres
                    float latA = (z - cfg.equatorZ) / Mathf.Max(cfg.poleDistance, 1f) * 1.5707963f;
                    F[j * N + i] = Mathf.Sin(latA * 2f);
                }

            // Gauss-Seidel solve of Laplace(psi) = F, psi = 0 over land
            var psi = new float[N * N];
            for (int it = 0; it < iters; it++)
                for (int j = 0; j < N; j++)
                    for (int i = 0; i < N; i++)
                    {
                        int idx = j * N + i;
                        if (!ocean[idx]) { psi[idx] = 0f; continue; }
                        psi[idx] = 0.25f * (P(psi, i - 1, j) + P(psi, i + 1, j) + P(psi, i, j - 1) + P(psi, i, j + 1) - F[idx]);
                    }

            // velocity = perpendicular gradient of psi  ->  divergence-free, follows coasts
            current = new Vector2[N * N];
            float mx = 0f;
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    int idx = j * N + i; if (!ocean[idx]) continue;
                    float dpx = P(psi, i + 1, j) - P(psi, i - 1, j);
                    float dpz = P(psi, i, j + 1) - P(psi, i, j - 1);
                    var v = new Vector2(dpz, -dpx);
                    current[idx] = v; mx = Mathf.Max(mx, v.magnitude);
                }
            if (mx > 1e-6f) for (int k = 0; k < N * N; k++) current[k] /= mx;
        }

        float P(float[] a, int i, int j) { int ii = (i % N + N) % N, jj = (j % N + N) % N; int idx = jj * N + ii; return ocean[idx] ? a[idx] : 0f; }

        public Vector2 CurrentAt(float x, float z)
        {
            // Mathf.Repeat can return exactly N at a float boundary -> FloorToInt(N)=N -> OOB. Clamp like GridMath.CellOf.
            int i = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(x / worldSize * N, N)), 0, N - 1);
            int j = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(z / worldSize * N, N)), 0, N - 1);
            return current[j * N + i];
        }
    }
}
