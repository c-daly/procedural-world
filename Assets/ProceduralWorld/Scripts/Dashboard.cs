using UnityEngine;
using UnityEngine.InputSystem;

namespace ProceduralWorld
{
    /// <summary>
    /// A sim-wide dashboard (toggle F2): current numbers plus scrolling time-series graphs, so you can
    /// watch population, the niche split, and health at a glance — especially when the sim is fast-forwarded
    /// or you just need to see everything at once. Samples on a real-time timer and redraws the graph
    /// textures only when a new sample lands, so it's cheap. Reads live metrics off Plankton / Atmosphere.
    /// </summary>
    public class Dashboard : MonoBehaviour
    {
        public float sampleInterval = 0.5f;
        public float panelScale = 1.3f;   // live-tunable with = / - keys
        bool show = true;

        const int N = 240, GW = 256, GH = 54;

        class Series
        {
            public readonly float[] buf = new float[N];
            public int head, cnt; public float vmax;
            public Series(float initMax) { vmax = initMax; }
            public void Push(float v) { buf[head] = v; head = (head + 1) % N; if (cnt < N) cnt++; if (v > vmax) vmax = v; }
            public float Latest => cnt == 0 ? 0f : buf[(head - 1 + N) % N];
        }

        Series sAlive, sSurf, sDeep, sEnergy;
        Texture2D texPop, texNiche, texEnergy;
        Color32[] pop, niche, energy;

        Life.OceanColony colony; Atmosphere atmo; OceanFood food;
        float timer; GUIStyle head, body;

        void Start()
        {
            colony = FindFirstObjectByType<Life.OceanColony>();
            atmo = FindFirstObjectByType<Atmosphere>();
            food = FindFirstObjectByType<OceanFood>();
            sAlive = new Series(50); sSurf = new Series(50); sDeep = new Series(50); sEnergy = new Series(2f);
            texPop = NewTex(); texNiche = NewTex(); texEnergy = NewTex();
            pop = new Color32[GW * GH]; niche = new Color32[GW * GH]; energy = new Color32[GW * GH];
        }

        static Texture2D NewTex() => new Texture2D(GW, GH, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f2Key.wasPressedThisFrame) show = !show;
            if (kb != null && kb.equalsKey.wasPressedThisFrame) panelScale = Mathf.Min(2.5f, panelScale + 0.1f);
            if (kb != null && kb.minusKey.wasPressedThisFrame) panelScale = Mathf.Max(0.6f, panelScale - 0.1f);

            timer += Time.unscaledDeltaTime;
            if (timer < sampleInterval) return;
            timer = 0f;

            if (colony != null)
            {
                sAlive.Push(colony.Population);
                sSurf.Push(colony.Drifters);
                sDeep.Push(colony.Rifters);
                sEnergy.Push(colony.AvgEnergy);
            }

            float popMax = Mathf.Max(sAlive.vmax, 1f);
            Redraw(texPop, pop, (sAlive, Color.white, popMax));
            Redraw(texNiche, niche, (sSurf, new Color(0.5f, 1f, 0.6f), popMax), (sDeep, new Color(1f, 0.62f, 0.3f), popMax));
            Redraw(texEnergy, energy, (sEnergy, new Color(0.6f, 0.8f, 1f), Mathf.Max(sEnergy.vmax, 0.5f)));
        }

        void Redraw(Texture2D tex, Color32[] px, params (Series s, Color c, float vmax)[] lines)
        {
            var bg = new Color32(12, 16, 22, 210);
            for (int i = 0; i < px.Length; i++) px[i] = bg;
            // baseline
            for (int x = 0; x < GW; x++) px[x] = new Color32(40, 48, 58, 255);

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

        void OnGUI()
        {
            if (!show) return;
            int fs = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 40f * panelScale), 16, 44);
            if (body == null || body.fontSize != fs)
            {
                body = new GUIStyle(GUI.skin.label) { fontSize = fs, richText = true }; body.normal.textColor = Color.white;
                head = new GUIStyle(body) { fontStyle = FontStyle.Bold, fontSize = fs + 2 };
            }

            float w = Mathf.Clamp(fs * 20f, 380f, Screen.width - 28f);   // widen with the font so lines never clip on the right
            float gx = w - 24f;   // graphs span the panel width
            float x = Screen.width - w - 14f, y = Screen.height * 0.29f + 8f;   // sits below the minimap
            float lineH = body.fontSize + 6f, graphH = lineH * 2.4f;
            float panelH = lineH * 8f + graphH * 3f + 56f;   // sized to the actual content (5 text rows + 3 titled graphs)

            var prev = GUI.color; GUI.color = new Color(0f, 0f, 0f, 0.62f);
            GUI.DrawTexture(new Rect(x - 10, y - 8, w + 20, panelH), Texture2D.whiteTexture); GUI.color = prev;

            int alive = colony != null ? colony.Population : 0;
            int surf = colony != null ? colony.Drifters : 0;
            int deep = colony != null ? colony.Rifters : 0;
            float avgE = colony != null ? colony.AvgEnergy : 0f;
            bool cur = colony != null && colony.CurrentsReady;
            int vents = food != null ? food.Vents.Count : 0;
            int cols = colony != null ? colony.Colonies : 0;
            float dm = colony != null ? colony.DrifterMass : 0f, rm = colony != null ? colony.RifterMass : 0f;
            float days = atmo != null ? atmo.WorldDays : 0f;
            float temp = atmo != null ? atmo.CurrentTemperature : 0f;
            float fps = 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-5f);

            GUI.Label(new Rect(x, y, w, lineH), "<b>OCEAN SIM</b>", head); y += lineH + 4f;
            GUI.Label(new Rect(x, y, w, lineH), $"creatures  <b>{alive}</b>     avg energy <b>{avgE:F1}</b>", body); y += lineH;
            GUI.Label(new Rect(x, y, w, lineH), $"<color=#8cffa6>drifters {surf}  m{dm:F1}</color>   <color=#ff9e4d>rifters {deep}  m{rm:F1}</color>", body); y += lineH;
            GUI.Label(new Rect(x, y, w, lineH), $"colonies {cols}/{vents}    currents {(cur ? "on" : "warming")}", body); y += lineH;
            GUI.Label(new Rect(x, y, w, lineH), $"day {days:F1}    felt {Mathf.Lerp(-20f, 40f, temp):F0}°C    fps {fps:F0}", body); y += lineH + 8f;

            DrawGraph(ref y, x, gx, graphH, "population", texPop);
            DrawGraph(ref y, x, gx, graphH, "<color=#8cffa6>drifters</color> / <color=#ff9e4d>rifters</color>", texNiche);
            DrawGraph(ref y, x, gx, graphH, "avg energy", texEnergy);
        }

        void DrawGraph(ref float y, float x, float gw, float h, string title, Texture2D tex)
        {
            GUI.Label(new Rect(x, y, gw, body.fontSize + 4f), title, body); y += body.fontSize + 6f;
            GUI.DrawTexture(new Rect(x, y, gw, h), tex, ScaleMode.StretchToFill, true);
            y += h + 10f;
        }
    }
}
