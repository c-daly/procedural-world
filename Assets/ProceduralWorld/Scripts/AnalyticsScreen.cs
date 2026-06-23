using UnityEngine;
using UnityEngine.InputSystem;
using static ProceduralWorld.Life.TraitSchema;

namespace ProceduralWorld
{
    // F3: a full-screen, live analytics view. Samples OceanColony on a 0.5s timer into ring buffers and
    // draws tabbed time-series graphs. The sim keeps running underneath. F2 stays the orientation HUD.
    public class AnalyticsScreen : MonoBehaviour
    {
        public float sampleInterval = 0.5f;
        bool show;
        int tab;   // 0 Population · 1 Traits · 2 Life · 3 Radiation · 4 Economy
        static readonly string[] tabNames = { "POPULATION", "TRAITS", "LIFE", "RADIATION", "ECONOMY" };

        Life.OceanColony colony; Atmosphere atmo; FirstPersonController fpc; bool cursorWasLocked;
        float timer; GUIStyle head, body, small, lbl;

        // --- Population tab ---
        Graph.Series sPop, sDrift, sRift, sSnow, sBirthRate, sDeathRate, sStarve, sPred, sPress;
        Texture2D txPop, txNiche, txVital, txCause;
        Color32[] pxPop, pxNiche, pxVital, pxCause;
        int lastBorn, lastDied, lastStarve, lastPred, lastPress;

        // --- Traits tab (Task 3) ---
        Graph.Series sCarn, sMass, sMouth, sBulk, sJaws, sSenses, sInvest;
        Texture2D txCarn, txBody, txEff; Color32[] pxCarn, pxBody, pxEff;

        // --- Life tab (Task 4) ---
        Graph.Series sLife; Texture2D txLife; Color32[] pxLife;

        // --- Radiation tab (Task 5) ---
        System.Collections.Generic.List<Life.OceanColony.Species> census;
        System.Collections.Generic.List<Life.OceanColony.PlantSpecies> plantCensus;

        // --- Economy tab (Task 6) ---
        Graph.Series sPlk, sSnowD, sTough, sToxic, sPLight; Texture2D txProd, txDef; Color32[] pxProd, pxDef;

        void Start()
        {
            colony = FindFirstObjectByType<Life.OceanColony>();
            atmo = FindFirstObjectByType<Atmosphere>();
            fpc = FindFirstObjectByType<FirstPersonController>();
            sPop = new Graph.Series(50); sDrift = new Graph.Series(50); sRift = new Graph.Series(50); sSnow = new Graph.Series(50);
            sBirthRate = new Graph.Series(10); sDeathRate = new Graph.Series(10);
            sStarve = new Graph.Series(10); sPred = new Graph.Series(10); sPress = new Graph.Series(10);
            txPop = Graph.NewTex(); txNiche = Graph.NewTex(); txVital = Graph.NewTex(); txCause = Graph.NewTex();
            pxPop = new Color32[Graph.GW * Graph.GH]; pxNiche = new Color32[Graph.GW * Graph.GH];
            pxVital = new Color32[Graph.GW * Graph.GH]; pxCause = new Color32[Graph.GW * Graph.GH];

            sCarn = new Graph.Series(1f); sMass = new Graph.Series(3f); sMouth = new Graph.Series(1f); sBulk = new Graph.Series(3f);
            sJaws = new Graph.Series(1f); sSenses = new Graph.Series(1f); sInvest = new Graph.Series(3f);
            txCarn = Graph.NewTex(); txBody = Graph.NewTex(); txEff = Graph.NewTex();
            pxCarn = new Color32[Graph.GW * Graph.GH]; pxBody = new Color32[Graph.GW * Graph.GH]; pxEff = new Color32[Graph.GW * Graph.GH];

            sLife = new Graph.Series(10f); txLife = Graph.NewTex(); pxLife = new Color32[Graph.GW * Graph.GH];

            sPlk = new Graph.Series(0.5f); sSnowD = new Graph.Series(0.5f); sTough = new Graph.Series(0.5f); sToxic = new Graph.Series(0.5f); sPLight = new Graph.Series(1f);
            txProd = Graph.NewTex(); txDef = Graph.NewTex(); pxProd = new Color32[Graph.GW * Graph.GH]; pxDef = new Color32[Graph.GW * Graph.GH];
        }

        void Update()
        {
            var kb = Keyboard.current; if (kb == null) return;
            if (kb.f3Key.wasPressedThisFrame) ToggleShow();
            if (show && kb.tabKey.wasPressedThisFrame) tab = (tab + 1) % tabNames.Length;
            if (!show || colony == null) return;

            timer += Time.unscaledDeltaTime;
            if (timer < sampleInterval) return;
            timer = 0f;
            Sample();
        }

        void ToggleShow()
        {
            show = !show;
            if (fpc != null) fpc.enabled = !show;            // free the mouse for clicks while open
            if (show) { cursorWasLocked = Cursor.lockState == CursorLockMode.Locked; Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
            else { Cursor.lockState = cursorWasLocked ? CursorLockMode.Locked : CursorLockMode.None; Cursor.visible = !cursorWasLocked; }
        }

        void Sample()
        {
            sPop.Push(colony.Population); sDrift.Push(colony.Drifters); sRift.Push(colony.Rifters); sSnow.Push(colony.Detritivores);
            int b = colony.BornTotal, d = colony.DiedTotal, st = colony.StarvedTotal, pr = colony.PredDiedTotal, ps = colony.CrushDiedTotal;
            sBirthRate.Push(Mathf.Max(0, b - lastBorn)); sDeathRate.Push(Mathf.Max(0, d - lastDied));
            sStarve.Push(Mathf.Max(0, st - lastStarve)); sPred.Push(Mathf.Max(0, pr - lastPred)); sPress.Push(Mathf.Max(0, ps - lastPress));
            lastBorn = b; lastDied = d; lastStarve = st; lastPred = pr; lastPress = ps;

            float popMax = Mathf.Max(sPop.vmax, 1f);
            Graph.Render(txPop, pxPop, (sPop, Color.white, popMax));
            Graph.Render(txNiche, pxNiche, (sDrift, new Color(0.5f, 1f, 0.6f), popMax), (sRift, new Color(1f, 0.62f, 0.3f), popMax), (sSnow, new Color(0.82f, 0.85f, 0.92f), popMax));
            float rMax = Mathf.Max(sBirthRate.vmax, sDeathRate.vmax, 1f);
            Graph.Render(txVital, pxVital, (sBirthRate, new Color(0.5f, 1f, 0.6f), rMax), (sDeathRate, new Color(1f, 0.5f, 0.5f), rMax));
            float cMax = Mathf.Max(sStarve.vmax, sPred.vmax, sPress.vmax, 1f);
            Graph.Render(txCause, pxCause, (sStarve, new Color(0.8f, 0.8f, 0.4f), cMax), (sPred, new Color(1f, 0.6f, 0.3f), cMax), (sPress, new Color(0.6f, 0.7f, 1f), cMax));

            SampleTraits(); SampleLife(); SampleEconomy(); SampleRadiation();
        }

        void SampleTraits()
        {
            sCarn.Push(colony.AvgCarnivory); sInvest.Push(colony.AvgInvest);
            sMass.Push((colony.DrifterMass + colony.RifterMass) * 0.5f); sMouth.Push(colony.AvgMouth); sBulk.Push(colony.AvgBulk);
            var eff = colony.AvgEffAll();
            if (eff != null && eff.Length >= F_Count) { sJaws.Push(eff[F_Crack]); sSenses.Push(eff[F_Sense]); }   // F_Crack=3 (jaws), F_Sense=6
            Graph.Render(txCarn, pxCarn, (sCarn, new Color(1f, 0.5f, 0.4f), 1f), (sInvest, new Color(0.7f, 0.7f, 0.7f), Mathf.Max(sInvest.vmax, 1f)));
            float bMax = Mathf.Max(sMass.vmax, sBulk.vmax, sMouth.vmax, 1f);
            Graph.Render(txBody, pxBody, (sMass, new Color(0.6f, 0.8f, 1f), bMax), (sBulk, new Color(1f, 0.8f, 0.4f), bMax), (sMouth, new Color(0.5f, 1f, 0.6f), bMax));
            Graph.Render(txEff, pxEff, (sJaws, new Color(1f, 0.6f, 0.5f), 1f), (sSenses, new Color(0.7f, 0.9f, 1f), 1f));
        }
        void SampleLife() { sLife.Push(colony.AvgLifespan); Graph.Render(txLife, pxLife, (sLife, new Color(0.8f, 1f, 0.8f), Mathf.Max(sLife.vmax, 10f))); }
        void SampleEconomy()
        {
            sPlk.Push(colony.PlanktonDensity); sSnowD.Push(colony.SnowDensity); sPLight.Push(colony.PlanktonLight);
            sTough.Push(colony.PlanktonTough); sToxic.Push(colony.PlanktonToxic);
            float pMax = Mathf.Max(sPlk.vmax, sSnowD.vmax, 0.5f);
            Graph.Render(txProd, pxProd, (sPlk, new Color(0.5f, 0.9f, 0.55f), pMax), (sSnowD, new Color(0.82f, 0.85f, 0.92f), pMax), (sPLight, new Color(1f, 0.95f, 0.5f), 1f));
            Graph.Render(txDef, pxDef, (sTough, new Color(0.6f, 0.66f, 0.72f), 1f), (sToxic, new Color(0.72f, 0.4f, 0.78f), 1f));
        }
        void SampleRadiation() { census = colony.Census(); plantCensus = colony.PlantCensus(); }

        void OnGUI()
        {
            if (!show) return;
            EnsureStyles();
            var prev = GUI.color; GUI.color = new Color(0.03f, 0.05f, 0.07f, 0.97f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture); GUI.color = prev;

            float pad = 24f, x = pad, y = pad, w = Screen.width - pad * 2f;
            float days = atmo != null ? atmo.WorldDays : 0f;
            GUI.Label(new Rect(x, y, w, head.fontSize + 6f), $"<b>ANALYTICS</b>   day {days:F1}   creatures {(colony != null ? colony.Population : 0)}   <color=#67727f>[F3 close · Tab cycle]</color>", head);
            y += head.fontSize + 14f;

            var tb = new System.Text.StringBuilder();
            for (int t = 0; t < tabNames.Length; t++) { if (t > 0) tb.Append("    "); tb.Append(t == tab ? $"<b><color=#9fe0ff>{tabNames[t]}</color></b>" : $"<color=#67727f>{tabNames[t]}</color>"); }
            GUI.Label(new Rect(x, y, w, body.fontSize + 6f), tb.ToString(), body); y += body.fontSize + 16f;

            if (tab == 0) DrawPopulation(x, y, w);
            else if (tab == 1) DrawTraits(x, y, w);
            else if (tab == 2) DrawLife(x, y, w);
            else if (tab == 3) DrawRadiation(x, y, w);
            else DrawEconomy(x, y, w);
        }

        void EnsureStyles()
        {
            int fs = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 48f), 14, 28);
            if (body != null && body.fontSize == fs) return;
            body = new GUIStyle(GUI.skin.label) { fontSize = fs, richText = true }; body.normal.textColor = Color.white;
            head = new GUIStyle(body) { fontStyle = FontStyle.Bold, fontSize = fs + 8 };
            small = new GUIStyle(body) { fontSize = Mathf.Max(11, fs - 3) };
            lbl = new GUIStyle(body) { fontSize = Mathf.Max(11, fs - 2) };
        }

        Rect GraphRect(float x, float y, float w, int col, int row, float gh)
        {
            float gw = (w - 24f) / 2f;
            return new Rect(x + col * (gw + 24f), y + row * (gh + 18f), gw, gh);
        }

        void DrawPopulation(float x, float y, float w)
        {
            float gh = Mathf.Min(220f, (Screen.height - y - 40f) / 2f - 18f);
            Graph.Draw(GraphRect(x, y, w, 0, 0, gh), txPop, lbl, "total population");
            Graph.Draw(GraphRect(x, y, w, 1, 0, gh), txNiche, lbl, "<color=#8cffa6>drifters</color> / <color=#ff9e4d>rifters</color> / <color=#d2d8e2>snow-eaters</color>");
            Graph.Draw(GraphRect(x, y, w, 0, 1, gh), txVital, lbl, "<color=#8cffa6>births</color> / <color=#ff8080>deaths</color> per 0.5s");
            Graph.Draw(GraphRect(x, y, w, 1, 1, gh), txCause, lbl, "deaths by cause — <color=#cccc66>starve</color> / <color=#ff9e4d>predation</color> / <color=#99b3ff>pressure</color>");
        }

        void DrawTraits(float x, float y, float w)
        {
            float gh = Mathf.Min(220f, (Screen.height - y - 40f) / 2f - 18f);
            Graph.Draw(GraphRect(x, y, w, 0, 0, gh), txCarn, lbl, "<color=#ff8066>carnivory</color> / <color=#b3b3b3>investment</color>");
            Graph.Draw(GraphRect(x, y, w, 1, 0, gh), txBody, lbl, "body — <color=#99ccff>mass</color> / <color=#ffcc66>bulk</color> / <color=#80ff99>mouth</color>");
            Graph.Draw(GraphRect(x, y, w, 0, 1, gh), txEff, lbl, "<color=#ff9980>jaws</color> / <color=#b3e0ff>senses</color> (avg invest)");
            GUI.Label(new Rect(x + (w - 24f) / 2f + 24f, y + gh + 18f, (w - 24f) / 2f, 200f),
                $"now:\ncarnivory {colony.AvgCarnivory:F2} (max {colony.MaxCarnivory:F2})\nmass {(colony.DrifterMass + colony.RifterMass) * 0.5f:F2}  bulk {colony.AvgBulk:F2}  mouth {colony.AvgMouth:F2}\ninvestment {colony.AvgInvest:F2}", body);
        }
        void DrawLife(float x, float y, float w)
        {
            float gh = Mathf.Min(240f, (Screen.height - y - 40f) / 2f - 18f);
            Graph.Draw(GraphRect(x, y, w, 0, 0, gh), txLife, lbl, $"average lifespan (s) — now {colony.AvgLifespan:F1}");
            var h = colony.LifeHistogram; int max = 1; for (int i = 0; i < h.Length; i++) max = Mathf.Max(max, h[i]);
            var rr = GraphRect(x, y, w, 1, 0, gh);
            GUI.Label(new Rect(rr.x, rr.y, rr.width, lbl.fontSize + 4f), "lifespan distribution (5s buckets, 55s+ last)", lbl);
            float bx = rr.x, by = rr.y + lbl.fontSize + 6f, bw = rr.width / h.Length, bh = rr.height - lbl.fontSize - 6f;
            var prev = GUI.color;
            for (int i = 0; i < h.Length; i++)
            {
                float barH = (float)h[i] / max * bh;
                GUI.color = new Color(0.5f, 0.85f, 0.6f, 0.9f);
                GUI.DrawTexture(new Rect(bx + i * bw + 1f, by + bh - barH, bw - 2f, barH), Texture2D.whiteTexture);
            }
            GUI.color = prev;
        }
        void DrawRadiation(float x, float y, float w)
        {
            float colW = (w - 24f) / 2f, rh = small.fontSize + 6f;
            GUI.Label(new Rect(x, y, colW, rh), "<b>ANIMALS</b>  <color=#67727f>(click to fly)</color>", body);
            GUI.Label(new Rect(x + colW + 24f, y, colW, rh), "<b><color=#9be7a0>PLANTS</color></b>  <color=#67727f>(click to fly)</color>", body);
            float ay = y + body.fontSize + 8f, py = ay;
            if (census != null)
                foreach (var s in census)
                {
                    if (ay > Screen.height - 40f) break;
                    string hex = s.vent ? "ff9e4d" : "8cffa6";
                    if (GUI.Button(new Rect(x, ay, colW, rh), $"<color=#{hex}>{s.genus} {s.species}</color> <b>×{s.count}</b>  <color=#9aa6b2>{s.desc}</color>", small) && colony != null) { colony.WarpTo(s.genus, s.species, s.plan); ToggleShow(); break; }
                    ay += rh;
                }
            if (plantCensus != null)
                foreach (var p in plantCensus)
                {
                    if (py > Screen.height - 40f) break;
                    if (GUI.Button(new Rect(x + colW + 24f, py, colW, rh), $"<color=#9be7a0>{p.name}</color>  <color=#9aa6b2>{(p.frac * 100f):F0}%</color>", small) && colony != null) { colony.WarpToPlant(p.name); ToggleShow(); break; }
                    py += rh;
                }
        }
        void DrawEconomy(float x, float y, float w)
        {
            float gh = Mathf.Min(240f, (Screen.height - y - 40f) / 2f - 18f);
            Graph.Draw(GraphRect(x, y, w, 0, 0, gh), txProd, lbl, "producers — <color=#80e68c>plankton</color> / <color=#d2d8e2>snow</color> / <color=#fff080>plant light</color>");
            Graph.Draw(GraphRect(x, y, w, 1, 0, gh), txDef, lbl, "plant defenses — <color=#99b3bf>tough</color> / <color=#b866c7>toxic</color>");
        }
    }
}
