using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using static ProceduralWorld.Life.TraitSchema;

namespace ProceduralWorld
{
    // F3: a full-screen, live analytics view. Reacts to OceanColony.AnalyticsEpoch (0.5s colony clock)
    // via LateUpdate instead of maintaining its own timer -- single sample clock (M5).
    // 8 tabs: POPULATION · MORPHOLOGY · TRAITS · PLANTS · RADIATION · OUTLIERS · ECONOMY · LOG
    public class AnalyticsScreen : MonoBehaviour
    {
        bool show;
        int tab;
        static readonly string[] tabNames = { "POPULATION", "MORPHOLOGY", "TRAITS", "PLANTS", "RADIATION", "OUTLIERS", "ECONOMY", "LOG" };

        Life.OceanColony colony; Atmosphere atmo; FirstPersonController fpc; bool cursorWasLocked;
        int lastEpoch = -1;
        GUIStyle head, body, small, lbl;

        // --- CachedText primitive (design §7): rebuilds GUIContent only when the epoch stamp changes. ---
        sealed class CachedText
        {
            readonly StringBuilder sb = new StringBuilder();
            GUIContent _content = new GUIContent();
            int stamp = -1;
            public GUIContent Content => _content;
            public bool Dirty(int epoch) => epoch != stamp;
            public StringBuilder Begin(int epoch) { stamp = epoch; sb.Clear(); return sb; }
            public void End() { _content.text = sb.ToString(); }
        }

        // --- Population tab ---
        Graph.Series sPop, sDrift, sRift, sSnow, sBirthRate, sDeathRate, sStarve, sPred, sPress;
        Texture2D txPop, txNiche, txVital, txCause;
        Color32[] pxPop, pxNiche, pxVital, pxCause;
        // NOTE: lastBorn/lastDied/etc. kept for backward compat but deltas now come from Snap
        int lastBorn, lastDied, lastStarve, lastPred, lastPress;

        // --- Traits tab ---
        Graph.Series sCarn, sMass, sMouth, sBulk, sJaws, sSenses, sInvest;
        Texture2D txCarn, txBody, txEff; Color32[] pxCarn, pxBody, pxEff;

        // --- Morphology tab ---
        Graph.Series sMorphMass, sMorphBulk, sMorphMouth;   // body trends
        Graph.Series sMorphParts, sMorphArea, sMorphSegSurf; // form trends
        Graph.Series sMorphDensity;                           // density trend
        Texture2D txMorphBody, txMorphForm, txMorphDensity;
        Color32[] pxMorphBody, pxMorphForm, pxMorphDensity;

        // --- Life tab ---
        Graph.Series sLife; Texture2D txLife; Color32[] pxLife;

        // --- Radiation tab ---
        System.Collections.Generic.List<Life.OceanColony.Species> census;
        System.Collections.Generic.List<Life.OceanColony.PlantSpecies> plantCensus;

        // --- Economy tab ---
        Graph.Series sPlk, sSnowD, sTough, sToxic, sPLight; Texture2D txProd, txDef; Color32[] pxProd, pxDef;

        // --- Log tab ---
        Vector2 logScroll;
        const float LogRowH = 22f;

        // --- CachedText instances (pre-allocated; populated in RebuildCachedText on epoch edge) ---
        readonly CachedText cachedTraitsNow = new CachedText();
        readonly CachedText cachedMorphMap  = new CachedText();   // 6-row morph->function map

        void Start()
        {
            colony = FindFirstObjectByType<Life.OceanColony>();
            atmo = FindFirstObjectByType<Atmosphere>();
            fpc = FindFirstObjectByType<FirstPersonController>();

            // Population series + textures
            sPop = new Graph.Series(50); sDrift = new Graph.Series(50); sRift = new Graph.Series(50); sSnow = new Graph.Series(50);
            sBirthRate = new Graph.Series(10); sDeathRate = new Graph.Series(10);
            sStarve = new Graph.Series(10); sPred = new Graph.Series(10); sPress = new Graph.Series(10);
            txPop = Graph.NewTex(); txNiche = Graph.NewTex(); txVital = Graph.NewTex(); txCause = Graph.NewTex();
            pxPop = new Color32[Graph.GW * Graph.GH]; pxNiche = new Color32[Graph.GW * Graph.GH];
            pxVital = new Color32[Graph.GW * Graph.GH]; pxCause = new Color32[Graph.GW * Graph.GH];

            // Traits series + textures
            sCarn = new Graph.Series(1f); sMass = new Graph.Series(3f); sMouth = new Graph.Series(1f); sBulk = new Graph.Series(3f);
            sJaws = new Graph.Series(1f); sSenses = new Graph.Series(1f); sInvest = new Graph.Series(3f);
            txCarn = Graph.NewTex(); txBody = Graph.NewTex(); txEff = Graph.NewTex();
            pxCarn = new Color32[Graph.GW * Graph.GH]; pxBody = new Color32[Graph.GW * Graph.GH]; pxEff = new Color32[Graph.GW * Graph.GH];

            // Morphology series + textures
            sMorphMass = new Graph.Series(3f); sMorphBulk = new Graph.Series(3f); sMorphMouth = new Graph.Series(1f);
            sMorphParts = new Graph.Series(10f); sMorphArea = new Graph.Series(5f); sMorphSegSurf = new Graph.Series(5f);
            sMorphDensity = new Graph.Series(10f);
            txMorphBody = Graph.NewTex(); txMorphForm = Graph.NewTex(); txMorphDensity = Graph.NewTex();
            pxMorphBody = new Color32[Graph.GW * Graph.GH]; pxMorphForm = new Color32[Graph.GW * Graph.GH];
            pxMorphDensity = new Color32[Graph.GW * Graph.GH];

            // Life series + texture
            sLife = new Graph.Series(10f); txLife = Graph.NewTex(); pxLife = new Color32[Graph.GW * Graph.GH];

            // Economy series + textures
            sPlk = new Graph.Series(0.5f); sSnowD = new Graph.Series(0.5f); sTough = new Graph.Series(0.5f); sToxic = new Graph.Series(0.5f); sPLight = new Graph.Series(1f);
            txProd = Graph.NewTex(); txDef = Graph.NewTex(); pxProd = new Color32[Graph.GW * Graph.GH]; pxDef = new Color32[Graph.GW * Graph.GH];
        }

        void Update()
        {
            var kb = Keyboard.current; if (kb == null) return;
            if (kb.f3Key.wasPressedThisFrame) ToggleShow();
            if (show && kb.tabKey.wasPressedThisFrame)
            {
                bool shift = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                int n = tabNames.Length;
                tab = (tab + (shift ? -1 : 1) + n) % n;
            }
        }

        // LateUpdate: react to the colony epoch edge (single clock, M5). Screen has no own timer.
        void LateUpdate()
        {
            if (!show || colony == null) return;
            int epoch = colony.AnalyticsEpoch;
            if (epoch == lastEpoch) return;
            lastEpoch = epoch;
            PushAllSeries();
            RenderActiveTab();
            RebuildCachedText();
        }

        void ToggleShow()
        {
            show = !show;
            if (colony != null) colony.AnalyticsWanted = show;
            if (fpc != null) fpc.enabled = !show;
            if (show) { cursorWasLocked = Cursor.lockState == CursorLockMode.Locked; Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
            else { Cursor.lockState = cursorWasLocked ? CursorLockMode.Locked : CursorLockMode.None; Cursor.visible = !cursorWasLocked; }
        }

        // Push ALL series every epoch -- this drives vmax/auto-scale and must NOT be gated (audit #12).
        // Only Graph.Render (texture rebuild) is gated to the active tab (RenderActiveTab).
        void PushAllSeries()
        {
            if (colony == null) return;
            var snap = colony.Snap;

            // Population series -- read from Snap (single clock, M5)
            sPop.Push(snap.pop); sDrift.Push(snap.drifters); sRift.Push(snap.rifters); sSnow.Push(snap.detritivores);
            sBirthRate.Push(snap.bornDelta); sDeathRate.Push(snap.diedDelta);
            sStarve.Push(snap.starvedDelta); sPred.Push(snap.predDiedDelta); sPress.Push(snap.crushDiedDelta);

            // Traits series -- read from Snap means (no LINQ, no per-frame $"...")
            var g = snap.guild[0];
            float avgMass  = g.AvgMass;
            float avgMouth = g.AvgMouth;
            float avgBulk  = g.AvgBulk;
            float avgInvest = g.AvgInvest;
            float avgCarn  = g.AvgCarnivory;
            float avgJaws  = snap.avgEff != null && snap.avgEff.Length > F_Crack  ? snap.avgEff[F_Crack]  : 0f;
            float avgSense = snap.avgEff != null && snap.avgEff.Length > F_Sense  ? snap.avgEff[F_Sense]  : 0f;
            sCarn.Push(avgCarn); sInvest.Push(avgInvest);
            sMass.Push(avgMass); sMouth.Push(avgMouth); sBulk.Push(avgBulk);
            sJaws.Push(avgJaws); sSenses.Push(avgSense);

            // Morphology series -- body/form/density from Snap overall guild
            sMorphMass.Push(g.AvgMass); sMorphBulk.Push(g.AvgBulk); sMorphMouth.Push(g.AvgMouth);
            sMorphParts.Push(g.AvgParts); sMorphArea.Push(g.AvgArea); sMorphSegSurf.Push(g.SegSurf);
            // avgDensity approximated from overall guild (mass/area proxy); real density sum not in MorphAgg, use fineness ratio
            float avgDensity = snap.guild[0].count > 0
                ? snap.guild[0].sumMass / Mathf.Max(snap.guild[0].sumArea, 1e-3f)
                : colony.neutralDensity;
            sMorphDensity.Push(avgDensity);

            // Life
            sLife.Push(colony.AvgLifespan);

            // Economy -- read from colony properties (these are O(1) field reads, not LINQ)
            sPlk.Push(colony.PlanktonDensity); sSnowD.Push(colony.SnowDensity); sPLight.Push(colony.PlanktonLight);
            sTough.Push(colony.PlanktonTough); sToxic.Push(colony.PlanktonToxic);

            // Radiation census -- read cached (already built by colony ScanPopulation)
            census = colony.CensusCached;
            plantCensus = colony.PlantCensusCached;
        }

        // Gate Graph.Render to the ACTIVE tab only (audit #12).
        // PushAllSeries() ran unconditionally above -- vmax is always current for every series.
        // Only the active tab's textures are rebuilt; off-screen tabs are <=0.5s stale on switch -- acceptable.
        // NOTE: RADIATION (tab 4) has no graph textures; its census rows read colony.CensusCached per-draw.
        // NOTE: PLANTS (tab 3) and OUTLIERS (tab 5) are "coming soon" -- no textures yet.
        // Phase 3.2 will add per-row CachedText gating for RADIATION rows (currently plain per-draw reads).
        void RenderActiveTab()
        {
            switch (tab)
            {
                case 0: RenderPopulationTextures();  break;   // audit #12: only these textures rebuilt this epoch
                case 1: RenderMorphologyTextures();  break;
                case 2: RenderTraitsTextures();      break;
                // 3 PLANTS: coming soon
                // 4 RADIATION: no graph textures; census rows drawn from cached colony data
                // 5 OUTLIERS: coming soon
                case 6: RenderEconomyTextures();     break;
                // 7 LOG: no graph textures (virtualized row draw reads pre-formatted disp strings)
            }
        }

        void RenderPopulationTextures()
        {
            float popMax = Mathf.Max(sPop.vmax, 1f);
            Graph.Render(txPop, pxPop, (sPop, Color.white, popMax));
            Graph.Render(txNiche, pxNiche, (sDrift, new Color(0.5f, 1f, 0.6f), popMax), (sRift, new Color(1f, 0.62f, 0.3f), popMax), (sSnow, new Color(0.82f, 0.85f, 0.92f), popMax));
            float rMax = Mathf.Max(sBirthRate.vmax, sDeathRate.vmax, 1f);
            Graph.Render(txVital, pxVital, (sBirthRate, new Color(0.5f, 1f, 0.6f), rMax), (sDeathRate, new Color(1f, 0.5f, 0.5f), rMax));
            float cMax = Mathf.Max(sStarve.vmax, sPred.vmax, sPress.vmax, 1f);
            Graph.Render(txCause, pxCause, (sStarve, new Color(0.8f, 0.8f, 0.4f), cMax), (sPred, new Color(1f, 0.6f, 0.3f), cMax), (sPress, new Color(0.6f, 0.7f, 1f), cMax));
        }

        void RenderTraitsTextures()
        {
            Graph.Render(txCarn, pxCarn, (sCarn, new Color(1f, 0.5f, 0.4f), 1f), (sInvest, new Color(0.7f, 0.7f, 0.7f), Mathf.Max(sInvest.vmax, 1f)));
            float bMax = Mathf.Max(sMass.vmax, sBulk.vmax, sMouth.vmax, 1f);
            Graph.Render(txBody, pxBody, (sMass, new Color(0.6f, 0.8f, 1f), bMax), (sBulk, new Color(1f, 0.8f, 0.4f), bMax), (sMouth, new Color(0.5f, 1f, 0.6f), bMax));
            Graph.Render(txEff, pxEff, (sJaws, new Color(1f, 0.6f, 0.5f), 1f), (sSenses, new Color(0.7f, 0.9f, 1f), 1f));
        }

        void RenderMorphologyTextures()
        {
            float bodyMax = Mathf.Max(sMorphMass.vmax, sMorphBulk.vmax, sMorphMouth.vmax, 1f);
            Graph.Render(txMorphBody, pxMorphBody,
                (sMorphMass,  new Color(0.6f, 0.8f, 1f),   bodyMax),
                (sMorphBulk,  new Color(1f,   0.8f, 0.4f), bodyMax),
                (sMorphMouth, new Color(0.5f, 1f,   0.6f), bodyMax));
            float formMax = Mathf.Max(sMorphParts.vmax, sMorphArea.vmax, sMorphSegSurf.vmax, 1f);
            Graph.Render(txMorphForm, pxMorphForm,
                (sMorphParts,   new Color(0.9f, 0.7f, 1f),   formMax),
                (sMorphArea,    new Color(0.5f, 0.9f, 0.9f), formMax),
                (sMorphSegSurf, new Color(1f,   0.9f, 0.5f), formMax));
            float densMax = Mathf.Max(sMorphDensity.vmax, colony != null ? colony.neutralDensity * 2f : 10f, 1f);
            Graph.Render(txMorphDensity, pxMorphDensity,
                (sMorphDensity, new Color(0.7f, 0.85f, 1f), densMax));
        }

        void RenderEconomyTextures()
        {
            float pMax = Mathf.Max(sPlk.vmax, sSnowD.vmax, 0.5f);
            Graph.Render(txProd, pxProd, (sPlk, new Color(0.5f, 0.9f, 0.55f), pMax), (sSnowD, new Color(0.82f, 0.85f, 0.92f), pMax), (sPLight, new Color(1f, 0.95f, 0.5f), 1f));
            Graph.Render(txDef, pxDef, (sTough, new Color(0.6f, 0.66f, 0.72f), 1f), (sToxic, new Color(0.72f, 0.4f, 0.78f), 1f));
        }

        // Rebuild CachedText blocks on the epoch edge. Zero per-frame $"..." (H3).
        void RebuildCachedText()
        {
            if (colony == null) return;
            int epoch = lastEpoch;
            var snap = colony.Snap;
            var g = snap.guild[0];

            // Traits now: read from Snap means
            if (cachedTraitsNow.Dirty(epoch))
            {
                var sb = cachedTraitsNow.Begin(epoch);
                sb.Append("now:\ncarnivory "); sb.Append(g.AvgCarnivory.ToString("F2"));
                sb.Append("\nmass ");   sb.Append(g.AvgMass.ToString("F2"));
                sb.Append("  bulk ");  sb.Append(g.AvgBulk.ToString("F2"));
                sb.Append("  mouth "); sb.Append(g.AvgMouth.ToString("F2"));
                sb.Append("\ninvestment "); sb.Append(g.AvgInvest.ToString("F2"));
                cachedTraitsNow.End();
            }

            // Morphology -> function map: fixed 6 rows from MorphFunction (M2; live coefficients)
            if (cachedMorphMap.Dirty(epoch))
            {
                var mf = colony.MorphFunction;
                var sb = cachedMorphMap.Begin(epoch);
                sb.AppendLine("<b>morph  →  function</b>");
                // fixed 6 rows -- no per-frame enumeration
                if (mf != null && mf.Length == 6)
                {
                    for (int i = 0; i < 6; i++)
                    {
                        var ml = mf[i];
                        sb.Append("<color=#9fe0ff>"); sb.Append(ml.trait); sb.Append("</color>");
                        sb.Append("  →  "); sb.Append(ml.function);
                        sb.Append("  <b>"); sb.Append(ml.funcVal.ToString("F2")); sb.Append("</b>");
                        sb.AppendLine();
                        sb.Append("  <color=#67727f>"); sb.Append(ml.pressure); sb.AppendLine("</color>");
                    }
                }
                cachedMorphMap.End();
            }
        }

        void OnGUI()
        {
            if (!show) return;
            EnsureStyles();
            var prev = GUI.color; GUI.color = new Color(0.03f, 0.05f, 0.07f, 0.97f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture); GUI.color = prev;

            float pad = 24f, x = pad, y = pad, w = Screen.width - pad * 2f;
            float days = atmo != null ? atmo.WorldDays : 0f;
            GUI.Label(new Rect(x, y, w, head.fontSize + 6f), $"<b>ANALYTICS</b>   day {days:F1}   creatures {(colony != null ? colony.Snap.pop : 0)}   <color=#67727f>[F3 close · Tab/Shift+Tab cycle]</color>", head);
            y += head.fontSize + 14f;

            var tb = new System.Text.StringBuilder();
            for (int t = 0; t < tabNames.Length; t++) { if (t > 0) tb.Append("    "); tb.Append(t == tab ? $"<b><color=#9fe0ff>{tabNames[t]}</color></b>" : $"<color=#67727f>{tabNames[t]}</color>"); }
            GUI.Label(new Rect(x, y, w, body.fontSize + 6f), tb.ToString(), body); y += body.fontSize + 16f;

            if (colony == null) return;
            switch (tab)
            {
                case 0: DrawPopulation(x, y, w); break;
                case 1: DrawMorphology(x, y, w); break;
                case 2: DrawTraits(x, y, w); break;
                case 3: DrawComingSoon(x, y, w); break;    // PLANTS (Phase 5)
                case 4: DrawRadiation(x, y, w); break;
                case 5: DrawComingSoon(x, y, w); break;    // OUTLIERS (Phase 4)
                case 6: DrawEconomy(x, y, w); break;
                case 7: DrawLog(x, y, w); break;
            }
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

        // MORPHOLOGY tab (Task 2.5):
        // Row0: body trends (mass/bulk/mouth) + form trends (parts/area/segSurf)
        // Row1col0: density trend with neutral-buoyancy reference line at colony.neutralDensity
        // Row1col1: morph->function map (CachedText, rebuilt on epoch from MorphFunction[6])
        void DrawMorphology(float x, float y, float w)
        {
            EnsureStyles();
            float gh = Mathf.Min(200f, (Screen.height - y - 40f) / 2f - 18f);

            // Row 0
            Graph.Draw(GraphRect(x, y, w, 0, 0, gh), txMorphBody, lbl, "body — <color=#99ccff>mass</color> / <color=#ffcc66>bulk</color> / <color=#80ff99>mouth</color>");
            Graph.Draw(GraphRect(x, y, w, 1, 0, gh), txMorphForm, lbl, "form — <color=#e5b3ff>parts</color> / <color=#80e5e5>area</color> / <color=#ffe580>seg/surf</color>");

            // Row 1 col 0: density graph + reference line at neutralDensity
            var densRect = GraphRect(x, y, w, 0, 1, gh);
            Graph.Draw(densRect, txMorphDensity, lbl, "density (mass/area proxy)");
            // Draw a reference line for neutralDensity if the graph has data
            if (colony != null && sMorphDensity.cnt > 0)
            {
                float nd = colony.neutralDensity;
                float densMax = Mathf.Max(sMorphDensity.vmax, nd * 1.5f, 1f);
                float refFrac = Mathf.Clamp01(nd / densMax);
                // The graph texture sits below the label: compute its y range
                float texY = densRect.y + lbl.fontSize + 6f;
                float texH = densRect.height - lbl.fontSize - 6f;
                float lineY = texY + texH * (1f - refFrac);
                var prevColor = GUI.color;
                GUI.color = new Color(0.4f, 0.8f, 1f, 0.7f);
                GUI.DrawTexture(new Rect(densRect.x, lineY, densRect.width, 2f), Texture2D.whiteTexture);
                GUI.color = prevColor;
                GUI.Label(new Rect(densRect.x + 2f, lineY - lbl.fontSize - 2f, 120f, lbl.fontSize + 4f),
                    $"<color=#66ccff>neutral {nd:F1}</color>", lbl);
            }

            // Row 1 col 1: morph->function map (CachedText -- zero per-frame $"...")
            float mapX = x + (w - 24f) / 2f + 24f;
            float mapW = (w - 24f) / 2f;
            float mapY = y + gh + 18f;
            GUI.Label(new Rect(mapX, mapY, mapW, Screen.height - mapY - 16f), cachedMorphMap.Content, small);
        }

        void DrawTraits(float x, float y, float w)
        {
            float gh = Mathf.Min(220f, (Screen.height - y - 40f) / 2f - 18f);
            Graph.Draw(GraphRect(x, y, w, 0, 0, gh), txCarn, lbl, "<color=#ff8066>carnivory</color> / <color=#b3b3b3>investment</color>");
            Graph.Draw(GraphRect(x, y, w, 1, 0, gh), txBody, lbl, "body — <color=#99ccff>mass</color> / <color=#ffcc66>bulk</color> / <color=#80ff99>mouth</color>");
            Graph.Draw(GraphRect(x, y, w, 0, 1, gh), txEff, lbl, "<color=#ff9980>jaws</color> / <color=#b3e0ff>senses</color> (avg invest)");
            // now: block reads from cachedTraitsNow (zero per-frame $"...", H3)
            GUI.Label(new Rect(x + (w - 24f) / 2f + 24f, y + gh + 18f, (w - 24f) / 2f, 200f), cachedTraitsNow.Content, body);
        }

        void DrawRadiation(float x, float y, float w)
        {
            float colW = (w - 24f) / 2f, rh = small.fontSize + 6f;
            GUI.Label(new Rect(x, y, colW, rh), "<b>ANIMALS</b>  <color=#67727f>(click to fly)</color>", body);
            GUI.Label(new Rect(x + colW + 24f, y, colW, rh), "<b><color=#9be7a0>PLANTS</color></b>  <color=#67727f>(click to fly)</color>", body);
            float ay = y + body.fontSize + 8f, py = ay;
            // read census from CensusCached (already populated by colony on epoch edge)
            var cen = colony.CensusCached;
            var pCen = colony.PlantCensusCached;
            if (cen != null)
                foreach (var s in cen)
                {
                    if (ay > Screen.height - 40f) break;
                    string hex = s.vent ? "ff9e4d" : "8cffa6";
                    if (GUI.Button(new Rect(x, ay, colW, rh), $"<color=#{hex}>{s.genus} {s.species}</color> <b>×{s.count}</b>  <color=#9aa6b2>{s.desc}</color>", small) && colony != null) { colony.WarpTo(s.genus, s.species, s.plan); ToggleShow(); break; }
                    ay += rh;
                }
            if (pCen != null)
                foreach (var p in pCen)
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

        // --- LOG tab (design §6 tab7, Task 1.6) ---
        // Virtualized: only visible rows are drawn. Newest entries shown first (LogAt(LogCount-1-i)).
        // disp is pre-formatted in EmitLog -- zero per-frame string allocation in the render loop.
        // Rows with linkId >= 0 are buttons that warp to the linked entity (false return = entity dead, no-op).
        void DrawLog(float x, float y, float w)
        {
            if (colony == null) return;
            EnsureStyles();

            int count = colony.LogCount;
            float rowH = LogRowH;
            float viewH = Screen.height - y - 16f;
            float contentH = Mathf.Max(count * rowH, viewH);

            var viewRect = new Rect(x, y, w, viewH);
            var contentRect = new Rect(0, 0, w - 16f, contentH);

            logScroll = GUI.BeginScrollView(viewRect, logScroll, contentRect);

            // Visible-row culling: only draw rows whose screen rect overlaps the current scroll position.
            int first = Mathf.Max(0, Mathf.FloorToInt(logScroll.y / rowH));
            int last = Mathf.Min(count, first + Mathf.CeilToInt(viewH / rowH) + 1);

            for (int i = first; i < last; i++)
            {
                // i=0 newest (top of list), i=LogCount-1 oldest (bottom)
                var entry = colony.LogAt(count - 1 - i);
                var rowRect = new Rect(0f, i * rowH, contentRect.width, rowH);

                if (entry.linkId >= 0)
                {
                    // Clickable row: warp to linked entity (WarpToId returns false if entity is dead)
                    if (GUI.Button(rowRect, entry.disp, small))
                        colony.WarpToId(entry.linkId);
                }
                else
                {
                    GUI.Label(rowRect, entry.disp, small);
                }
            }

            GUI.EndScrollView();
        }

        // Temporary placeholder for tabs not yet implemented (PLANTS, OUTLIERS).
        void DrawComingSoon(float x, float y, float w)
        {
            EnsureStyles();
            float cx = x + w * 0.5f - 100f, cy = y + (Screen.height - y) * 0.35f;
            GUI.Label(new Rect(cx, cy, 200f, body.fontSize + 8f), "<color=#67727f>coming soon</color>", body);
        }
    }
}
