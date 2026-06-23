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
        // CachedText rows keyed by species name (genus+species or plant name) -- rebuilt on epoch edge, NOT per-frame.
        readonly System.Collections.Generic.Dictionary<string, CachedText> radAnimalRows  = new();
        readonly System.Collections.Generic.Dictionary<string, CachedText> radPlantRows   = new();
        // DetailTip: single CachedText for the currently-hovered row; keyed on species name string.
        readonly CachedText radDetailTip = new CachedText();
        string hoverNameBuilt = null;   // the species key whose detail tip is currently built

        // --- Economy tab ---
        Graph.Series sPlk, sSnowD, sTough, sToxic, sPLight; Texture2D txProd, txDef; Color32[] pxProd, pxDef;

        // --- Log tab ---
        Vector2 logScroll;
        const float LogRowH = 22f;

        // --- CachedText instances (pre-allocated; populated in RebuildCachedText on epoch edge) ---
        readonly CachedText cachedTraitsNow = new CachedText();
        readonly CachedText cachedMorphMap  = new CachedText();   // 6-row morph->function map

        // --- Graph hover bubbles (H1): one CachedText per graphId; stamp = (graphId<<16)|sampleAgo ---
        // Rebuilds only when the integer sample column changes -- no per-mouse-move alloc.
        readonly System.Collections.Generic.Dictionary<int, CachedText> graphHoverBubbles = new();
        Vector2 _mouse;   // captured once per OnGUI call; passed to DrawGraphHover via field (avoids threading mouse through every Draw* call)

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

            // RADIATION rows: pre-build each row as a CachedText keyed on species name (genus+species or plant name).
            // Keying on NAME (not row index) means re-sorts between samples never show stale or rebuilt tips (H2).
            RebuildRadiationRows(epoch);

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

        // Rebuild RADIATION row CachedTexts on the epoch edge. One CachedText per species (keyed on name).
        // Zero per-frame $"..." (H3). Census re-sorts each sample, so we key on name, not index.
        void RebuildRadiationRows(int epoch)
        {
            if (colony == null) return;
            var cen  = colony.CensusCached;
            var pCen = colony.PlantCensusCached;
            if (cen != null)
            {
                foreach (var s in cen)
                {
                    string key = s.genus + " " + s.species;
                    if (!radAnimalRows.TryGetValue(key, out var ct)) { ct = new CachedText(); radAnimalRows[key] = ct; }
                    if (ct.Dirty(epoch))
                    {
                        string hex = s.vent ? "ff9e4d" : "8cffa6";
                        var sb = ct.Begin(epoch);
                        sb.Append("<color=#"); sb.Append(hex); sb.Append(">");
                        sb.Append(s.genus); sb.Append(" "); sb.Append(s.species);
                        sb.Append("</color> <b>×"); sb.Append(s.count); sb.Append("</b>  <color=#9aa6b2>");
                        sb.Append(s.desc); sb.Append("</color>");
                        ct.End();
                    }
                }
            }
            if (pCen != null)
            {
                foreach (var p in pCen)
                {
                    if (!radPlantRows.TryGetValue(p.name, out var ct)) { ct = new CachedText(); radPlantRows[p.name] = ct; }
                    if (ct.Dirty(epoch))
                    {
                        var sb = ct.Begin(epoch);
                        sb.Append("<color=#9be7a0>"); sb.Append(p.name); sb.Append("</color>  <color=#9aa6b2>");
                        sb.Append((p.frac * 100f).ToString("F0")); sb.Append("%</color>");
                        ct.End();
                    }
                }
            }
        }

        // Build the DetailTip CachedText for a hovered animal species row. Keyed on species name (not row index).
        // Rebuilds only when the hovered name changes. Uses Species averages from the census.
        void BuildAnimalDetailTip(Life.OceanColony.Species s, int epoch)
        {
            string key = s.genus + " " + s.species;
            // Use a compound stamp: combine epoch with a hash of the key so name-changes also invalidate.
            int tipStamp = epoch ^ (key.GetHashCode() & 0x7FFF);
            if (!radDetailTip.Dirty(tipStamp) && hoverNameBuilt == key) return;
            hoverNameBuilt = key;
            var sb = radDetailTip.Begin(tipStamp);
            sb.Append("<b>"); sb.Append(s.genus); sb.Append(" "); sb.Append(s.species); sb.AppendLine("</b>");
            // Speed row (modeled, reads avgSwimProxy)
            float spd = s.avgSwimProxy > 0f ? s.avgSwimProxy : s.avgSpeed;
            sb.Append("cruise speed (modeled) "); sb.Append(spd.ToString("F2")); sb.AppendLine(" m/s");
            // Body averages from Phase 3.1 fields
            sb.Append("mass "); sb.Append(s.avgMass.ToString("F2"));
            sb.Append("  bulk "); sb.Append(s.avgBulk.ToString("F2"));
            sb.Append("  mouth "); sb.Append(s.avgMouth.ToString("F2")); sb.AppendLine();
            sb.Append("parts "); sb.Append(s.avgParts.ToString("F1"));
            sb.Append("  area "); sb.Append(s.avgArea.ToString("F2")); sb.AppendLine();
            sb.Append("avg age "); sb.Append(s.avgAge.ToString("F1")); sb.AppendLine("s");
            // Gen + density
            sb.Append("gen "); sb.Append(s.avgGen.ToString("F1"));
            sb.Append("  density "); sb.Append(s.avgDensity.ToString("F2")); sb.AppendLine();
            // Full eff[14] via TraitSchema.Names, senses broken out
            if (s.avgEff != null)
            {
                sb.AppendLine("<color=#67727f>— traits —</color>");
                for (int i = 0; i < F_Count && i < s.avgEff.Length; i++)
                {
                    sb.Append(Names[i]); sb.Append(" "); sb.Append(s.avgEff[i].ToString("F2"));
                    if (i % 2 == 1) sb.AppendLine(); else sb.Append("  ");
                }
            }
            radDetailTip.End();
        }

        // DrawTip: CalcSize → clamp to screen → GUI.Box. ≤1 CalcSize per frame (called at most once).
        void DrawTip(Vector2 mouse, GUIContent content, GUIStyle style)
        {
            Vector2 sz = style.CalcSize(content);
            sz.x = Mathf.Min(sz.x + 16f, Screen.width * 0.45f);
            sz.y += 12f;
            float tx = Mathf.Clamp(mouse.x + 14f, 0f, Screen.width  - sz.x);
            float ty = Mathf.Clamp(mouse.y - sz.y * 0.5f, 0f, Screen.height - sz.y);
            var prev = GUI.color; GUI.color = new Color(0.05f, 0.08f, 0.12f, 0.96f);
            GUI.Box(new Rect(tx, ty, sz.x, sz.y), GUIContent.none);
            GUI.color = prev;
            GUI.Label(new Rect(tx + 8f, ty + 6f, sz.x - 16f, sz.y - 12f), content, style);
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
            // One mouse capture per frame -- shared by all tabs that need hover (H2, H1).
            Vector2 mouse = Event.current.mousePosition;
            _mouse = mouse;   // also stored as field so DrawGraphHover (called from DrawPopulation etc.) can read it
            switch (tab)
            {
                case 0: DrawPopulation(x, y, w); break;
                case 1: DrawMorphology(x, y, w); break;
                case 2: DrawTraits(x, y, w); break;
                case 3: DrawComingSoon(x, y, w); break;    // PLANTS (Phase 5)
                case 4: DrawRadiation(x, y, w, mouse); break;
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

        // DrawGraphHover: draws the graph (Graph.Draw), then if mouse is inside the texture rect:
        //   - draws a 1px white crosshair (zero alloc: GUI.DrawTexture on whiteTexture)
        //   - draws a hover bubble whose CachedText is keyed on (graphId<<16)|sampleAgo
        //     so it rebuilds only when the integer sample column changes (H1).
        // mouse is captured once per frame in OnGUI and passed in (no per-call Event.current).
        void DrawGraphHover(Rect r, Texture2D tex, string title, int graphId, params (Graph.Series s, string name)[] lines)
        {
            Graph.Draw(r, tex, lbl, title);

            // The texture sub-rect (below the label) is what Graph.Draw draws into.
            float labelH = lbl.fontSize + 6f;
            var texRect = new Rect(r.x, r.y + labelH, r.width, r.height - labelH);
            var mouse = _mouse;   // read field set once per OnGUI call

            if (!texRect.Contains(mouse) || lines == null || lines.Length == 0) return;

            // Draw 1px crosshair using whiteTexture (zero alloc).
            float cx = mouse.x;
            float cy = mouse.y;
            var prevCol = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0.55f);
            GUI.DrawTexture(new Rect(cx, texRect.y, 1f, texRect.height), Texture2D.whiteTexture);     // vertical bar
            GUI.DrawTexture(new Rect(texRect.x, cy, texRect.width, 1f),  Texture2D.whiteTexture);     // horizontal bar
            GUI.color = prevCol;

            // Sample the primary series to get sampleAgo (integer column index from right).
            if (!Graph.ValueAt(texRect, lines[0].s, mouse, out float _, out int sampleAgo)) return;

            int bubbleStamp = (graphId << 16) | Mathf.Clamp(sampleAgo, 0, 0xFFFF);
            if (!graphHoverBubbles.TryGetValue(graphId, out var bubble))
            {
                bubble = new CachedText(); graphHoverBubbles[graphId] = bubble;
            }

            if (bubble.Dirty(bubbleStamp))
            {
                float secsAgo = sampleAgo * 0.5f;   // 0.5s per sample epoch
                var sb = bubble.Begin(bubbleStamp);
                sb.Append(secsAgo.ToString("F1")); sb.Append("s ago");
                foreach (var (s, name) in lines)
                {
                    Graph.ValueAt(texRect, s, mouse, out float v, out int _);
                    sb.Append(" · "); sb.Append(name); sb.Append(" "); sb.Append(v.ToString("F0"));
                }
                bubble.End();
            }

            DrawTip(mouse, bubble.Content, small);
        }

        void DrawPopulation(float x, float y, float w)
        {
            float gh = Mathf.Min(220f, (Screen.height - y - 40f) / 2f - 18f);
            DrawGraphHover(GraphRect(x, y, w, 0, 0, gh), txPop,   "total population",                                                                                          0,  (sPop, "pop"));
            DrawGraphHover(GraphRect(x, y, w, 1, 0, gh), txNiche, "<color=#8cffa6>drifters</color> / <color=#ff9e4d>rifters</color> / <color=#d2d8e2>snow-eaters</color>",     1,  (sDrift, "drift"), (sRift, "rift"), (sSnow, "snow"));
            DrawGraphHover(GraphRect(x, y, w, 0, 1, gh), txVital, "<color=#8cffa6>births</color> / <color=#ff8080>deaths</color> per 0.5s",                                    2,  (sBirthRate, "born"), (sDeathRate, "died"));
            DrawGraphHover(GraphRect(x, y, w, 1, 1, gh), txCause, "deaths by cause — <color=#cccc66>starve</color> / <color=#ff9e4d>predation</color> / <color=#99b3ff>pressure</color>", 3, (sStarve, "starve"), (sPred, "pred"), (sPress, "press"));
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
            DrawGraphHover(GraphRect(x, y, w, 0, 0, gh), txMorphBody, "body — <color=#99ccff>mass</color> / <color=#ffcc66>bulk</color> / <color=#80ff99>mouth</color>", 10, (sMorphMass, "mass"), (sMorphBulk, "bulk"), (sMorphMouth, "mouth"));
            DrawGraphHover(GraphRect(x, y, w, 1, 0, gh), txMorphForm, "form — <color=#e5b3ff>parts</color> / <color=#80e5e5>area</color> / <color=#ffe580>seg/surf</color>",  11, (sMorphParts, "parts"), (sMorphArea, "area"), (sMorphSegSurf, "seg/surf"));

            // Row 1 col 0: density graph + reference line at neutralDensity
            var densRect = GraphRect(x, y, w, 0, 1, gh);
            DrawGraphHover(densRect, txMorphDensity, "density (mass/area proxy)", 12, (sMorphDensity, "density"));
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
            DrawGraphHover(GraphRect(x, y, w, 0, 0, gh), txCarn, "<color=#ff8066>carnivory</color> / <color=#b3b3b3>investment</color>",          20, (sCarn, "carn"), (sInvest, "invest"));
            DrawGraphHover(GraphRect(x, y, w, 1, 0, gh), txBody, "body — <color=#99ccff>mass</color> / <color=#ffcc66>bulk</color> / <color=#80ff99>mouth</color>", 21, (sMass, "mass"), (sBulk, "bulk"), (sMouth, "mouth"));
            DrawGraphHover(GraphRect(x, y, w, 0, 1, gh), txEff,  "<color=#ff9980>jaws</color> / <color=#b3e0ff>senses</color> (avg invest)",       22, (sJaws, "jaws"), (sSenses, "senses"));
            // now: block reads from cachedTraitsNow (zero per-frame $"...", H3)
            GUI.Label(new Rect(x + (w - 24f) / 2f + 24f, y + gh + 18f, (w - 24f) / 2f, 200f), cachedTraitsNow.Content, body);
        }

        // RADIATION tab: rows drawn from CachedText (rebuilt on epoch edge, NOT per-frame).
        // DetailTip on animal hover: keyed on genus+species name, NOT row index (H2).
        // ≤1 CalcSize per frame (DrawTip called at most once after the loop).
        void DrawRadiation(float x, float y, float w, Vector2 mouse)
        {
            float colW = (w - 24f) / 2f, rh = small.fontSize + 6f;
            GUI.Label(new Rect(x, y, colW, rh), "<b>ANIMALS</b>  <color=#67727f>(click to fly)</color>", body);
            GUI.Label(new Rect(x + colW + 24f, y, colW, rh), "<b><color=#9be7a0>PLANTS</color></b>  <color=#67727f>(click to fly)</color>", body);
            float ay = y + body.fontSize + 8f, py = ay;

            var cen  = colony.CensusCached;
            var pCen = colony.PlantCensusCached;

            // Track which species the mouse is over this frame (animal column only).
            Life.OceanColony.Species hoveredSpecies = null;

            if (cen != null)
            {
                foreach (var s in cen)
                {
                    if (ay > Screen.height - 40f) break;
                    string key = s.genus + " " + s.species;
                    var rowRect = new Rect(x, ay, colW, rh);

                    // Check hover BEFORE button so we don't miss it on click frames.
                    if (rowRect.Contains(mouse)) hoveredSpecies = s;

                    GUIContent rowContent = radAnimalRows.TryGetValue(key, out var ct) ? ct.Content : new GUIContent(key);
                    if (GUI.Button(rowRect, rowContent, small) && colony != null)
                    {
                        colony.WarpTo(s.genus, s.species, s.plan); ToggleShow(); return;
                    }
                    ay += rh;
                }
            }

            if (pCen != null)
            {
                foreach (var p in pCen)
                {
                    if (py > Screen.height - 40f) break;
                    var rowRect = new Rect(x + colW + 24f, py, colW, rh);
                    GUIContent rowContent = radPlantRows.TryGetValue(p.name, out var ct) ? ct.Content : new GUIContent(p.name);
                    if (GUI.Button(rowRect, rowContent, small) && colony != null)
                    {
                        colony.WarpToPlant(p.name); ToggleShow(); return;
                    }
                    py += rh;
                }
            }

            // DetailTip: drawn ONCE after the loop (≤1 CalcSize/frame).
            if (hoveredSpecies != null)
            {
                BuildAnimalDetailTip(hoveredSpecies, lastEpoch);
                DrawTip(mouse, radDetailTip.Content, small);
            }
        }

        void DrawEconomy(float x, float y, float w)
        {
            float gh = Mathf.Min(240f, (Screen.height - y - 40f) / 2f - 18f);
            DrawGraphHover(GraphRect(x, y, w, 0, 0, gh), txProd, "producers — <color=#80e68c>plankton</color> / <color=#d2d8e2>snow</color> / <color=#fff080>plant light</color>", 30, (sPlk, "plankton"), (sSnowD, "snow"), (sPLight, "light"));
            DrawGraphHover(GraphRect(x, y, w, 1, 0, gh), txDef,  "plant defenses — <color=#99b3bf>tough</color> / <color=#b866c7>toxic</color>",                                   31, (sTough, "tough"), (sToxic, "toxic"));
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
