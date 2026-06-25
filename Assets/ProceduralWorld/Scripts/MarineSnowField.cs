using UnityEngine;

namespace ProceduralWorld
{
    // Marine snow: the rain of detritus -- dead plankton and dead animals -- sinking from the productive
    // sunlit surface into the dark below. A 2D field, one column per surface cell (aligned to the plankton
    // grid), holding standing detritus. It is PRODUCED at the top (plankton turnover + creature deaths),
    // REMINERALIZED as it sinks (decay), and GRAZED by detritivores. This is the deep's second food base,
    // derived from the sun above -- the biological pump that couples the lit surface to the lightless deep.
    public class MarineSnowField
    {
        readonly int n;
        readonly float worldSize, cell;
        readonly float[] snow;
        public float remin = 0.08f;        // fraction remineralized (lost) per second; keeps standing snow modest so the detritivore guild stays bounded
        public float fromPlankton = 0.6f;  // share of plankton turnover that becomes snow
        public float cap = 4f;             // max standing snow per column (bounds it)

        public MarineSnowField(float worldSize, int n)
        {
            this.worldSize = worldSize; this.n = Mathf.Max(8, n); cell = worldSize / this.n;
            snow = new float[this.n * this.n];
            // no starting layer: the guild must live off real fallout from the start (a free pool causes an instant detritivore bloom)
        }

        int Idx(float x, float z) => GridMath.CellOf(x, z, worldSize, cell, n);

        // planktonLoss: the plankton field's per-cell turnover THIS tick (already a per-tick amount,
        // same resolution & indexing -> index-aligned). Adds fallout, then remineralizes.
        public void Tick(float dt, float[] planktonLoss)
        {
            Tick(dt, planktonLoss, null, 0f, 8f, 0f);   // delegate: lagBlend=0 -> lossSupply only (byte-identical to original)
        }

        // Extended overload: blends today's loss-based supply with a first-order EMA of the overhead
        // plankton column standing biomass. At lagBlend=0 collapses exactly to the 2-arg overload.
        // lagBlend=1 -> pure EMA (snow tracks the column with time constant lagTau seconds).
        // Snow remains a DEPLETABLE STOCK in both modes; the grazing/Deplete path is unchanged.
        public void Tick(float dt, float[] planktonLoss, float[] planktonColumn, float snowYield, float lagTau, float lagBlend)
        {
            float invTau = 1f / Mathf.Max(0.1f, lagTau);
            int m = Mathf.Min(snow.Length, planktonLoss != null ? planktonLoss.Length : snow.Length);
            int mc = planktonColumn != null ? Mathf.Min(snow.Length, planktonColumn.Length) : 0;
            for (int i = 0; i < snow.Length; i++)
            {
                float s = snow[i];
                float lossSupply = (i < m) ? fromPlankton * planktonLoss[i] : 0f;            // today's supply (loss-based)
                float emaSupply  = (i < mc) ? (snowYield * planktonColumn[i] - s) * (dt * invTau) : 0f;  // first-order lag toward column target
                s += Mathf.Lerp(lossSupply, emaSupply, lagBlend);
                s -= remin * s * dt;
                snow[i] = Mathf.Clamp(s, 0f, cap);
            }
        }

        public void Produce(float x, float z, float amount) { if (float.IsNaN(amount) || float.IsInfinity(amount) || amount <= 0f) return; int i = Idx(x, z); snow[i] = Mathf.Min(cap, snow[i] + amount); }   // guard: never inject NaN/Inf into the shared snow field
        public float ConcentrationAt(float x, float z) => snow[Idx(x, z)];
        public float ConcentrationAtCell(int ci) => snow[ci];   // index-aligned read (for PlanktonField's organic resource column)
        public void Deplete(float x, float z, float amount) { if (float.IsNaN(amount) || float.IsInfinity(amount) || amount <= 0f) return; int i = Idx(x, z); snow[i] = Mathf.Max(0f, snow[i] - amount); }   // guard: never inject NaN/Inf into the shared snow field
        public int Cells => n * n;
        public int CellOf(float x, float z) => Idx(x, z);
        public float Average() { float s = 0f; for (int i = 0; i < snow.Length; i++) s += snow[i]; return s / snow.Length; }
    }
}
