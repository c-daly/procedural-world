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
            public Series(float initMax) { vmax = Mathf.Max(initMax, 1e-3f); }
            public void Push(float v) { buf[head] = v; head = (head + 1) % N; if (cnt < N) cnt++; if (v > vmax) vmax = v; }
            public float Latest => cnt == 0 ? 0f : buf[(head - 1 + N) % N];
        }

        public static Texture2D NewTex() => new Texture2D(GW, GH, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };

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
