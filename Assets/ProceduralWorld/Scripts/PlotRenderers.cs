using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Walks the colony's existing internal IColonyView read seam once, applying the per-creature filter and
    // appending each dimension value into a reusable buffer. EntView never escapes (the accessor returns a
    // float). No sim state is mutated -> determinism-neutral.
    internal static class DimensionCollector
    {
        public static void Collect(IColonyView view, string dimKey, ProceduralWorld.PlotFilter mode, int arg, List<float> outBuf)
        {
            outBuf.Clear();
            var acc = AnalyticsRegistry.DimAccessorOf(dimKey);
            if (view == null || acc == null) return;
            int n = view.EntCount;
            for (int i = 0; i < n; i++)
            {
                var e = view.ViewAt(i);
                if (FilterEval.Matches(e.Plan, e.Vent, mode, arg)) outBuf.Add(acc(e));
            }
        }

        public static void Collect2(IColonyView view, string xKey, string yKey, ProceduralWorld.PlotFilter mode, int arg,
                                    List<float> outX, List<float> outY)
        {
            outX.Clear(); outY.Clear();
            var ax = AnalyticsRegistry.DimAccessorOf(xKey);
            var ay = AnalyticsRegistry.DimAccessorOf(yKey);
            if (view == null || ax == null || ay == null) return;
            int n = view.EntCount;
            for (int i = 0; i < n; i++)
            {
                var e = view.ViewAt(i);
                if (FilterEval.Matches(e.Plan, e.Vent, mode, arg)) { outX.Add(ax(e)); outY.Add(ay(e)); }
            }
        }
    }

    // GC-free pixel fills into a Color32[] scratch buffer, mirroring Graph.Render's style. Line plots reuse
    // Graph.Render directly (in AnalyticsScreen); only histogram/scatter need bespoke rasterization.
    internal static class PlotRenderers
    {
        static readonly Color32 Bg     = new Color32(12, 16, 22, 220);
        static readonly Color32 Axis   = new Color32(40, 48, 58, 255);
        static readonly Color32 BarCol = new Color32(120, 190, 230, 255);
        static readonly Color32 DotCol = new Color32(150, 210, 160, 255);

        public static void DrawHistogram(Texture2D tex, Color32[] px, IReadOnlyList<float> vals, int bins,
                                         int[] counts, out float lo, out float hi, out int nb)
        {
            int W = Graph.GW, H = Graph.GH;
            for (int i = 0; i < px.Length; i++) px[i] = Bg;
            for (int x = 0; x < W; x++) px[x] = Axis;   // baseline

            nb = Mathf.Clamp(bins, 1, Mathf.Min(W, counts.Length));
            Histogram.Bin(vals, nb, counts, out lo, out hi);
            int maxC = 1; for (int i = 0; i < nb; i++) if (counts[i] > maxC) maxC = counts[i];

            int colW = Mathf.Max(1, W / nb);
            for (int b = 0; b < nb; b++)
            {
                int barH = Mathf.Clamp(Mathf.RoundToInt((float)counts[b] / maxC * (H - 2)), 0, H - 1);
                int x0 = b * colW, x1 = Mathf.Min(W, x0 + colW - 1);
                for (int x = x0; x < x1; x++)
                    for (int y = 0; y <= barH; y++) px[y * W + x] = BarCol;
            }
            tex.SetPixels32(px); tex.Apply();
        }

        public static void DrawScatter(Texture2D tex, Color32[] px, IReadOnlyList<float> xs, IReadOnlyList<float> ys,
                                       out float xlo, out float xhi, out float ylo, out float yhi)
        {
            int W = Graph.GW, H = Graph.GH;
            for (int i = 0; i < px.Length; i++) px[i] = Bg;
            xlo = 0f; xhi = 0f; ylo = 0f; yhi = 0f;
            int n = Mathf.Min(xs.Count, ys.Count);
            if (n == 0) { tex.SetPixels32(px); tex.Apply(); return; }

            xlo = float.MaxValue; xhi = float.MinValue; ylo = float.MaxValue; yhi = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                if (xs[i] < xlo) xlo = xs[i]; if (xs[i] > xhi) xhi = xs[i];
                if (ys[i] < ylo) ylo = ys[i]; if (ys[i] > yhi) yhi = ys[i];
            }
            float xs2 = Mathf.Max(xhi - xlo, 1e-6f), ys2 = Mathf.Max(yhi - ylo, 1e-6f);
            for (int i = 0; i < n; i++)
            {
                int cx = Mathf.Clamp(Mathf.RoundToInt((xs[i] - xlo) / xs2 * (W - 1)), 0, W - 1);
                int cy = Mathf.Clamp(Mathf.RoundToInt((ys[i] - ylo) / ys2 * (H - 1)), 0, H - 1);
                px[cy * W + cx] = DotCol;
            }
            tex.SetPixels32(px); tex.Apply();
        }
    }
}
