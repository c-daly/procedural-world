using UnityEngine;

namespace ProceduralWorld
{
    // Shared time-series graphing: a ring-buffer Series + a texture renderer + a draw helper.
    // Used by AnalyticsScreen (and optionally Dashboard). Sampling cadence is the caller's choice.
    public static class Graph
    {
        public const int N = 480, GW = 320, GH = 80;   // 480 samples; at 0.5s = 4 min of history

        public class Series
        {
            public readonly float[] buf = new float[N];
            public int head, cnt; public float vmax;
            public readonly float fixedMax;   // >0: pin the scale here (e.g. 1 for a 0..1 trait) so it always fills the cell; 0: auto-scale to the visible window
            public Series(float initMax, float fixedMax = 0f) { this.fixedMax = fixedMax; vmax = fixedMax > 0f ? fixedMax : Mathf.Max(initMax, 1e-3f); }
            public void Push(float v)
            {
                buf[head] = v; head = (head + 1) % N; if (cnt < N) cnt++;
                if (fixedMax > 0f) { vmax = fixedMax; return; }
                // WINDOWED auto-scale: recompute the max over the visible buffer each push, so an old transient spike DECAYS
                // out of the ring instead of pinning the scale forever (the up-only ratchet was the #1 cause of charts that
                // sit flat against the floor after one birth/death burst). O(cnt) at a few Hz -> negligible, zero GC.
                float m = 1e-3f;
                for (int i = 0; i < cnt; i++) { float a = buf[(head - cnt + i + N * 2) % N]; if (a > m) m = a; }
                vmax = m * 1.08f;   // 8% headroom so the current peak isn't clipped to the top edge
            }
            public float Latest => cnt == 0 ? 0f : buf[(head - 1 + N) % N];
        }

        public static Texture2D NewTex() => new Texture2D(GW, GH, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };   // Point, not Bilinear: the texture is StretchToFill-scaled up, and Bilinear blurs the 1px lines into a fat fuzzy smear

        public static void Render(Texture2D tex, Color32[] px, params (Series s, Color c, float vmax)[] lines)
        {
            var bg = new Color32(12, 16, 22, 220);
            for (int i = 0; i < px.Length; i++) px[i] = bg;
            for (int x = 0; x < GW; x++) px[x] = new Color32(40, 48, 58, 255);   // baseline
            foreach (var (s, c, vmax) in lines)
            {
                Color32 col = c; int prevY = -1;
                for (int k = 0; k < s.cnt; k++)
                {
                    int idx = (s.head - s.cnt + k + N * 2) % N;
                    float v = s.buf[idx];
                    int x = s.cnt <= 1 ? GW - 1 : Mathf.RoundToInt((float)k / (s.cnt - 1) * (GW - 1));
                    int y = Mathf.Clamp(Mathf.RoundToInt(v / Mathf.Max(vmax, 1e-3f) * (GH - 2)), 0, GH - 1);
                    if (prevY < 0) prevY = y;
                    for (int yy = Mathf.Min(prevY, y); yy <= Mathf.Max(prevY, y); yy++) px[yy * GW + x] = col;
                    prevY = y;
                }
            }
            tex.SetPixels32(px); tex.Apply();
        }

        // RenderStacked: stacked-area chart.  Each layer (bottom-most first) is filled from the previous
        // cumulative top up to the new cumulative top.  Values are normalized per sample so the area always
        // spans the full chart height.  GC-free: operates on the Color32[] pixel buffer like Render does.
        // layers order: bottom band first (e.g. photo, then vent, then snow, then hunt on top).
        public static void RenderStacked(Texture2D tex, Color32[] px, params (Series s, Color c)[] layers)
        {
            var bg = new Color32(12, 16, 22, 220);
            for (int i = 0; i < px.Length; i++) px[i] = bg;
            for (int xb = 0; xb < GW; xb++) px[xb] = new Color32(40, 48, 58, 255);   // baseline

            if (layers == null || layers.Length == 0) { tex.SetPixels32(px); tex.Apply(); return; }

            int cnt = 0;
            foreach (var (s, _) in layers) if (s.cnt > cnt) cnt = s.cnt;
            if (cnt == 0) { tex.SetPixels32(px); tex.Apply(); return; }

            // For each pixel column, map to sample index k, compute per-layer total, then fill bands.
            for (int x = 0; x < GW; x++)
            {
                int k = cnt <= 1 ? cnt - 1 : Mathf.RoundToInt((float)x / (GW - 1) * (cnt - 1));
                if (k < 0) k = 0; if (k >= cnt) k = cnt - 1;

                // Total (for normalization)
                float total = 0f;
                foreach (var (ls, _) in layers)
                {
                    if (ls.cnt == 0) continue;
                    int li = (ls.head - ls.cnt + k + N * 2) % N;
                    float lv = ls.buf[li]; if (lv < 0f) lv = 0f;
                    total += lv;
                }
                float norm = total > 1e-6f ? total : 1f;

                float cumFrac = 0f;
                int   yPrev   = 0;
                foreach (var (ls, c) in layers)
                {
                    float lv = 0f;
                    if (ls.cnt > 0)
                    {
                        int li = (ls.head - ls.cnt + k + N * 2) % N;
                        lv = ls.buf[li]; if (lv < 0f) lv = 0f;
                    }
                    cumFrac += lv / norm;
                    int yTop = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(cumFrac) * (GH - 2)), 0, GH - 1);
                    Color32 col32 = c;
                    for (int yy = yPrev; yy <= yTop; yy++) px[yy * GW + x] = col32;
                    yPrev = yTop + 1;
                }
            }
            tex.SetPixels32(px); tex.Apply();
        }

        // Inverts Render's x-map to read a value under a mouse position (H4 graph hover, Phase 3).
        // cnt==0 -> false (nothing drawn yet). cnt==1 -> the single sample for any x (guards NaN at first open).
        // drawnTexRect is the GUI-space Rect where the texture was drawn (not the full graph rect).
        public static bool ValueAt(Rect drawnTexRect, Series s, Vector2 mouse, out float v, out int sampleAgo)
        {
            v = 0f; sampleAgo = 0;
            if (s == null || s.cnt == 0) return false;
            if (s.cnt == 1) { v = s.buf[(s.head - 1 + N) % N]; sampleAgo = 0; return true; }
            float fx = Mathf.Clamp01((mouse.x - drawnTexRect.x) / Mathf.Max(drawnTexRect.width, 1e-3f));
            int k = Mathf.Clamp(Mathf.RoundToInt(fx * (s.cnt - 1)), 0, s.cnt - 1);
            int idx = (s.head - s.cnt + k + N * 2) % N;
            v = s.buf[idx]; sampleAgo = s.cnt - 1 - k; return true;
        }

        // Draw a titled graph filling Rect r. The label style supplies the font.
        public static void Draw(Rect r, Texture2D tex, GUIStyle label, string title)
        {
            GUI.Label(new Rect(r.x, r.y, r.width, label.fontSize + 4f), title, label);
            GUI.DrawTexture(new Rect(r.x, r.y + label.fontSize + 6f, r.width, r.height - label.fontSize - 6f), tex, ScaleMode.StretchToFill, true);
        }
    }
}
