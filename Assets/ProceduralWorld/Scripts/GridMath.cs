using UnityEngine;

namespace ProceduralWorld
{
    // Shared cell-index math for wrap-grid fields (PlanktonField, MarineSnowField).
    // Both fields use the same formula so snow[i] += plankton.Loss[i] is index-aligned.
    public static class GridMath
    {
        // Returns the flat cell index for world position (x, z) in an n x n grid of given
        // worldSize and cell size. Wraps x/z into [0, worldSize) then clamps to [0, n-1].
        public static int CellOf(float x, float z, float worldSize, float cell, int n)
        {
            int ix = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(x, worldSize) / cell), 0, n - 1);
            int iz = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(z, worldSize) / cell), 0, n - 1);
            return iz * n + ix;
        }

        // Task 14: bilinear interpolation of a single-band flat field [iz*n + ix] at world (x, z), wrapping on the
        // torus. Mirrors PlanktonField.DensityBilinearAt (fractional position measured from cell CENTRES) but for a
        // band-less array, so prey / snow FORAGING can read a smooth sub-cell gradient using the SAME grid params as
        // GridMath.CellOf -> the bilinear read stays index-aligned with the cell-quantized read.
        public static float BilinearAt(float[] arr, float x, float z, float worldSize, float cell, int n)
        {
            float gx = Mathf.Repeat(x, worldSize) / cell - 0.5f;
            float gz = Mathf.Repeat(z, worldSize) / cell - 0.5f;
            int fi = Mathf.FloorToInt(gx), fj = Mathf.FloorToInt(gz);
            float tx = gx - fi, tz = gz - fj;
            int i0 = ((fi % n) + n) % n, i1 = (((fi + 1) % n) + n) % n;   // wrap columns onto the torus
            int j0 = ((fj % n) + n) % n, j1 = (((fj + 1) % n) + n) % n;   // wrap rows onto the torus
            float d00 = arr[j0 * n + i0], d10 = arr[j0 * n + i1];
            float d01 = arr[j1 * n + i0], d11 = arr[j1 * n + i1];
            return Mathf.Lerp(Mathf.Lerp(d00, d10, tx), Mathf.Lerp(d01, d11, tx), tz);
        }
    }
}
