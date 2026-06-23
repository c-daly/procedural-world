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
    }
}
