using System.Linq;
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

        Life.OceanColony colony; Atmosphere atmo; OceanFood food; StatsScreen stats;
        float timer; GUIStyle head, body, small;
        public int tab = 1;   // 0 World · 1 Life · 2 Evolution  (cycle with Tab)
        static readonly string[] tabNames = { "WORLD", "LIFE", "EVOLUTION", "EVENTS" };
        System.Collections.Generic.List<Life.OceanColony.Species> census;
        Life.OceanColony.Species hoverSpecies;

        void Start()
        {
            colony = FindFirstObjectByType<Life.OceanColony>();
            atmo = FindFirstObjectByType<Atmosphere>();
            food = FindFirstObjectByType<OceanFood>();
            stats = FindFirstObjectByType<StatsScreen>();
            if (stats != null) stats.standalone = false;   // fold its readout into the World tab; one panel, not two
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
            if (kb != null && kb.tabKey.wasPressedThisFrame) tab = (tab + 1) % 4;

            timer += Time.unscaledDeltaTime;
            if (timer < sampleInterval) return;
            timer = 0f;

            if (colony != null)
            {
                sAlive.Push(colony.Population);
                sSurf.Push(colony.Drifters);
                sDeep.Push(colony.Rifters);
                sEnergy.Push(colony.AvgEnergy);
                census = colony.Census();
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
                small = new GUIStyle(body) { fontSize = Mathf.Max(11, fs - 4) };
            }

            float lineH = body.fontSize + 6f, graphH = lineH * 2.4f, smH = small.fontSize + 5f;
            float w = Mathf.Clamp(fs * 22f, 400f, Screen.width - 28f);
            float x = Screen.width - w - 14f, y = Screen.height * 0.29f + 8f;   // sits below the minimap

            float barH = (head.fontSize + 6f) + lineH + (lineH + 8f);
            float panelH = barH + ContentHeight(w, lineH, graphH, smH) + 24f;

            var prev = GUI.color; GUI.color = new Color(0f, 0f, 0f, 0.66f);
            GUI.DrawTexture(new Rect(x - 10, y - 8, w + 20, panelH), Texture2D.whiteTexture); GUI.color = prev;

            // ---- GLOBAL BAR (always shown) ----
            int alive = colony != null ? colony.Population : 0;
            float days = atmo != null ? atmo.WorldDays : 0f, temp = atmo != null ? atmo.CurrentTemperature : 0f;
            float fps = 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-5f);
            GUI.Label(new Rect(x, y, w, lineH), "<b>OCEAN SIM</b>", head); y += head.fontSize + 6f;
            GUI.Label(new Rect(x, y, w, lineH), $"creatures <b>{alive}</b>    day {days:F1}    {Mathf.Lerp(-20f, 40f, temp):F0}°C    fps {fps:F0}", body); y += lineH;

            // ---- TAB ROW ----
            var tb = new System.Text.StringBuilder();
            for (int t = 0; t < tabNames.Length; t++)
            {
                if (t > 0) tb.Append("   ");
                tb.Append(t == tab ? $"<b><color=#9fe0ff>{tabNames[t]}</color></b>" : $"<color=#67727f>{tabNames[t]}</color>");
            }
            tb.Append("   <color=#67727f>[Tab]</color>");
            GUI.Label(new Rect(x, y, w, lineH), tb.ToString(), body); y += lineH + 8f;

            // ---- ACTIVE TAB ----
            if (tab == 0) DrawWorld(ref y, x, w, lineH);
            else if (tab == 1) DrawLife(ref y, x, w, lineH, graphH);
            else if (tab == 2) DrawEvolution(ref y, x, w, lineH, smH);
            else DrawEvents(ref y, x, w, smH);
        }

        float ContentHeight(float w, float lineH, float graphH, float smH)
        {
            if (tab == 0)
            {
                float sh = (stats != null) ? body.CalcHeight(new GUIContent(stats.Readout), w) : lineH * 8f;
                return sh + lineH * 1.8f;
            }
            if (tab == 1) return lineH * 2.5f + (lineH + graphH + 10f) * 3f + lineH * 5f;
            if (tab == 3) return lineH + 15f * smH;   // events feed
            int rows = census != null ? Mathf.Min(census.Count, 12) : 0;
            return lineH * 1.5f + (rows + 4) * smH + smH;
        }

        void DrawWorld(ref float y, float x, float w, float lineH)
        {
            if (stats != null)   // the full local-environment readout (time, biome, depth, weather...) folded in here
            {
                var content = new GUIContent(stats.Readout);
                float h = body.CalcHeight(content, w);
                GUI.Label(new Rect(x, y, w, h), content, body); y += h + 2f;
            }
            bool cur = colony != null && colony.CurrentsReady;
            int vents = food != null ? food.Vents.Count : 0, cols = colony != null ? colony.Colonies : 0;
            GUI.Label(new Rect(x, y, w, lineH), $"<color=#8cffa6>currents</color> {(cur ? "flowing" : "warming up")}    vents <b>{vents}</b>    colonies <b>{cols}</b>", body); y += lineH;
        }

        void DrawLife(ref float y, float x, float w, float lineH, float graphH)
        {
            int surf = colony != null ? colony.Drifters : 0, deep = colony != null ? colony.Rifters : 0;
            float avgE = colony != null ? colony.AvgEnergy : 0f;
            float dm = colony != null ? colony.DrifterMass : 0f, rm = colony != null ? colony.RifterMass : 0f;
            GUI.Label(new Rect(x, y, w, lineH), $"<color=#8cffa6>drifters {surf}  m{dm:F1}</color>    <color=#ff9e4d>rifters {deep}  m{rm:F1}</color>    energy <b>{avgE:F1}</b>", body); y += lineH + 4f;
            DrawGraph(ref y, x, w - 24f, graphH, "population", texPop);
            DrawGraph(ref y, x, w - 24f, graphH, "<color=#8cffa6>drifters</color> / <color=#ff9e4d>rifters</color>", texNiche);
            DrawGraph(ref y, x, w - 24f, graphH, "avg energy", texEnergy);
            var eff = colony != null ? colony.AvgEffAll() : null;
            if (eff != null && eff.Length >= 7)
            {
                GUI.Label(new Rect(x, y, w, lineH), "<b>evolving</b>", body); y += lineH;
                GUI.Label(new Rect(x, y, w, lineH), $"jaws {eff[3]:F2}  detox {eff[4]:F2}  pressure {eff[5]:F2}  senses {eff[6]:F2}", body); y += lineH;
                GUI.Label(new Rect(x, y, w, lineH), $"carnivory {colony.AvgCarnivory:F2}/{colony.MaxCarnivory:F2}    invest {colony.AvgInvest:F2}", body); y += lineH;
                GUI.Label(new Rect(x, y, w, lineH), $"plankton  density {colony.PlanktonDensity:F2}  tough {colony.PlanktonTough:F2}  toxic {colony.PlanktonToxic:F2}", body); y += lineH;
            }
        }

        void DrawEvolution(ref float y, float x, float w, float lineH, float smH)
        {
            hoverSpecies = null;
            int forms = census != null ? census.Count : 0;
            GUI.Label(new Rect(x, y, w, lineH), $"<b>THE RADIATION</b>  <color=#67727f>({forms} forms · hold Alt: hover for stats, click to fly)</color>", body); y += lineH + 2f;
            if (census == null) return;
            int shown = 0;
            foreach (var gg in census.GroupBy(s => s.genus).OrderByDescending(g => g.Sum(s => s.count)))
            {
                var sp = gg.OrderByDescending(s => s.count).ToList();
                string hex = sp[0].vent ? "ff9e4d" : "8cffa6";
                GUI.Label(new Rect(x, y, w, smH), $"<color=#{hex}><b>{gg.Key}</b></color>  <color=#67727f>({(sp[0].vent ? "vent" : "photic")}, {gg.Sum(s => s.count)})</color>", small); y += smH;
                foreach (var s in sp)
                {
                    if (shown >= 12) break;
                    var rr = new Rect(x + 16f, y, w - 16f, smH);
                    if (GUI.Button(rr, $"· {s.species} <b>×{s.count}</b>  <color=#9aa6b2>{s.desc}</color>", small) && colony != null)
                        colony.WarpTo(s.genus, s.species);
                    if (rr.Contains(Event.current.mousePosition)) hoverSpecies = s;
                    y += smH;
                    shown++;
                }
            }
            if (hoverSpecies != null) DrawSpeciesTip(hoverSpecies);
        }

        void DrawSpeciesTip(Life.OceanColony.Species s)
        {
            var eff = s.avgEff; if (eff == null || eff.Length < 13) return;
            string t =
                $"<b>{s.genus} {s.species}</b>   ×{s.count}\n" +
                $"energy {s.avgEnergy:F1}   mass {s.avgMass:F2}   density {s.avgDensity:F1}\n" +
                $"gen {s.avgGen:F0}   speed {s.avgSpeed:F1}   carnivory {s.avgCarn:F2}\n" +
                $"feed {eff[1]:F2}  loco {eff[2]:F2}  jaws {eff[3]:F2}  detox {eff[4]:F2}  press {eff[5]:F2}\n" +
                $"senses  eye {eff[6]:F2}  nose {eff[10]:F2}  line {eff[11]:F2}  spark {eff[12]:F2}  baro {eff[9]:F2}";
            var content = new GUIContent(t);
            float tw = Mathf.Clamp(small.fontSize * 28f, 360f, 580f), th = 5f * (small.fontSize + 5f) + 10f;
            Vector2 m = Event.current.mousePosition;
            float tx = Mathf.Max(8f, m.x - tw - 12f), ty = Mathf.Clamp(m.y - th * 0.5f, 8f, Screen.height - th - 8f);
            var prev = GUI.color; GUI.color = new Color(0.04f, 0.06f, 0.09f, 0.96f);
            GUI.DrawTexture(new Rect(tx - 6f, ty - 6f, tw + 12f, th + 12f), Texture2D.whiteTexture); GUI.color = prev;
            GUI.Label(new Rect(tx, ty, tw, th), content, small);
        }

        void DrawEvents(ref float y, float x, float w, float smH)
        {
            var ev = colony != null ? colony.Events : null;
            if (ev == null || ev.Count == 0) { GUI.Label(new Rect(x, y, w, smH), "<color=#67727f>(no events yet — they accrue every few seconds)</color>", small); y += smH; return; }
            int start = Mathf.Max(0, ev.Count - 14);
            for (int i = start; i < ev.Count; i++)
            {
                var e = ev[i];
                string hex = e.cat == 1 ? "8cffa6" : e.cat == 2 ? "ff9e4d" : e.cat == 3 ? "ff6a6a" : "c8d0d8";
                GUI.Label(new Rect(x, y, w, smH), $"<color=#5b6470>{e.t:F0}s</color>  <color=#{hex}>{e.msg}</color>", small); y += smH;
            }
        }

        void DrawGraph(ref float y, float x, float gw, float h, string title, Texture2D tex)
        {
            GUI.Label(new Rect(x, y, gw, body.fontSize + 4f), title, body); y += body.fontSize + 6f;
            GUI.DrawTexture(new Rect(x, y, gw, h), tex, ScaleMode.StretchToFill, true);
            y += h + 10f;
        }
    }
}
