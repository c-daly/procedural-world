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

        // --- Plants tab (tab 3) ---
        Graph.Series sPlantLight, sPlantTough, sPlantToxic, sPlantStruct, sPlantGrowth;
        Texture2D txPlantTraits, txPlantBands; Color32[] pxPlantTraits, pxPlantBands;
        // Per-genus CachedText rows for the PLANTS table (keyed on plant name, rebuilt on epoch edge, H2).
        readonly System.Collections.Generic.Dictionary<string, CachedText> plantGenusRows = new();
        readonly CachedText plantDetailTip = new CachedText();
        string plantHoverNameBuilt = null;
        Vector2 plantGenusScroll;
        const int PlantTopN = 8;   // cap genus table rows (M3)

        // --- Economy tab (slimmed: producers + supply/demand readout; plant defense graphs moved to PLANTS) ---
        Graph.Series sPlk, sSnowD, sTough, sToxic, sPLight, sVentBio; Texture2D txProd, txDef; Color32[] pxProd, pxDef;
        // Supply-vs-demand readout text (CachedText, rebuilt on epoch edge).
        readonly CachedText cachedEconReadout = new CachedText();

        // --- Log tab ---
        Vector2 logScroll;
        const float LogRowH = 22f;

        // --- OUTLIERS & NOTABLE tab (tab 5) ---
        // Outlier rows: rebuilt on AnalyticsEpoch (live-population extremes change each scan).
        // Notable rows: rebuilt only on NotableEpoch (persistent records; bumped only when a record breaks).
        // Zero per-frame $"..." -- all strings are CachedText.
        readonly CachedText[] cachedOutlierRows  = new CachedText[7];   // one per OutDim
        readonly CachedText[] cachedNotableRows  = new CachedText[9];   // one per Notable
        // Track dead notable rows so we can grey them lazily at click time (M1).
        // If WarpToId returns false we mark the slot dead here; doesn't require a rebuild (just skip the button).
        readonly bool[] notableRowDead = new bool[9];
        // Last NotableEpoch we built the notable rows under -- detects record changes.
        int lastNotableEpoch = -1;

        // --- CachedText instances (pre-allocated; populated in RebuildCachedText on epoch edge) ---
        readonly CachedText cachedTraitsNow = new CachedText();
        readonly CachedText cachedMorphMap  = new CachedText();   // 6-row morph->function map
        // Header + tab bar: rebuilt on epoch (header) or tab change (tab bar). Zero per-frame $"..." (FIX 1).
        readonly CachedText cachedHeader = new CachedText();
        readonly CachedText cachedTabBar = new CachedText();
        int lastTabForTabBar = -1;   // detects tab change -> triggers tab bar rebuild

        // --- Graph hover bubbles (H1): one CachedText per graphId; stamp = (graphId<<16)|sampleAgo ---
        // Rebuilds only when the integer sample column changes -- no per-mouse-move alloc.
        readonly System.Collections.Generic.Dictionary<int, CachedText> graphHoverBubbles = new();
        Vector2 _mouse;   // captured once per OnGUI call; passed to DrawGraphHover via field (avoids threading mouse through every Draw* call)

        void Start()
        {
            colony = FindFirstObjectByType<Life.OceanColony>();
            atmo = FindFirstObjectByType<Atmosphere>();
            fpc = FindFirstObjectByType<FirstPersonController>();
            for (int k = 0; k < 7; k++) cachedOutlierRows[k] = new CachedText();
            for (int k = 0; k < 9; k++) cachedNotableRows[k] = new CachedText();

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

            // Plants series + textures (tab 3)
            sPlantLight = new Graph.Series(1f); sPlantTough = new Graph.Series(1f); sPlantToxic = new Graph.Series(1f);
            sPlantStruct = new Graph.Series(1f); sPlantGrowth = new Graph.Series(1f);
            txPlantTraits = Graph.NewTex(); txPlantBands = Graph.NewTex();
            pxPlantTraits = new Color32[Graph.GW * Graph.GH]; pxPlantBands = new Color32[Graph.GW * Graph.GH];

            // Economy series + textures
            sPlk = new Graph.Series(0.5f); sSnowD = new Graph.Series(0.5f); sTough = new Graph.Series(0.5f); sToxic = new Graph.Series(0.5f); sPLight = new Graph.Series(1f);
            sVentBio = new Graph.Series(1f);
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
            RebuildHeaderCache(epoch);   // header dynamic bits update per epoch
        }

        // Rebuild the OnGUI header CachedText (day + creature count). Called on epoch edge.
        void RebuildHeaderCache(int epoch)
        {
            if (!cachedHeader.Dirty(epoch)) return;
            float days = atmo != null ? atmo.WorldDays : 0f;
            int pop = colony != null ? colony.Snap.pop : 0;
            var sb = cachedHeader.Begin(epoch);
            sb.Append("<b>ANALYTICS</b>   day "); sb.Append(days.ToString("F1"));
            sb.Append("   creatures "); sb.Append(pop);
            sb.Append("   <color=#67727f>[F3 close · Tab/Shift+Tab cycle]</color>");
            cachedHeader.End();
        }

        // Rebuild the tab bar CachedText when tab selection changes.
        void RebuildTabBarCache(int currentTab)
        {
            if (lastTabForTabBar == currentTab) return;
            lastTabForTabBar = currentTab;
            // Use epoch=-1 as a sentinel that is always "dirty"; stamp with tab index instead.
            var sb = cachedTabBar.Begin(currentTab);
            for (int t = 0; t < tabNames.Length; t++)
            {
                if (t > 0) sb.Append("    ");
                if (t == currentTab) { sb.Append("<b><color=#9fe0ff>"); sb.Append(tabNames[t]); sb.Append("</color></b>"); }
                else { sb.Append("<color=#67727f>"); sb.Append(tabNames[t]); sb.Append("</color>"); }
            }
            cachedTabBar.End();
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

            // Guard: guild array is null until the first ScanPopulation (~0.5s after startup/domain-reload).
            // Pop counts above are safe (int defaults). Skip guild-dependent pushes until the scan lands.
            if (snap.guild == null) return;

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

            // Plants -- O(1) property reads (all mirrored in OceanColony, no direct plankton access)
            sPlantLight.Push(colony.PlanktonLight);
            sPlantTough.Push(colony.PlanktonTough);
            sPlantToxic.Push(colony.PlanktonToxic);
            sPlantStruct.Push(colony.PlanktonStructure);
            sPlantGrowth.Push(colony.PlanktonGrowth);

            // Economy -- read from colony properties (these are O(1) field reads, not LINQ)
            sPlk.Push(colony.PlanktonDensity); sSnowD.Push(colony.SnowDensity); sPLight.Push(colony.PlanktonLight);
            sTough.Push(colony.PlanktonTough); sToxic.Push(colony.PlanktonToxic);
            sVentBio.Push(colony.VentBiomass);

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
                case 3: RenderPlantsTextures(); break;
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

        void RenderPlantsTextures()
        {
            float trMax = Mathf.Max(sPlantLight.vmax, sPlantTough.vmax, sPlantToxic.vmax, sPlantStruct.vmax, sPlantGrowth.vmax, 0.1f);
            Graph.Render(txPlantTraits, pxPlantTraits,
                (sPlantLight,  new Color(1f,   0.95f, 0.5f),  trMax),
                (sPlantTough,  new Color(0.6f, 0.66f, 0.72f), trMax),
                (sPlantToxic,  new Color(0.72f,0.4f,  0.78f), trMax),
                (sPlantStruct, new Color(0.5f, 0.9f,  0.55f), trMax),
                (sPlantGrowth, new Color(0.9f, 0.7f,  0.4f),  trMax));
        }

        void RenderEconomyTextures()
        {
            // Slimmed ECONOMY (Task 5.4): producer graph only. Plant defense graphs moved to PLANTS tab.
            float pMax = Mathf.Max(sPlk.vmax, sSnowD.vmax, sVentBio.vmax, 0.5f);
            Graph.Render(txProd, pxProd,
                (sPlk,     new Color(0.5f, 0.9f,  0.55f), pMax),
                (sSnowD,   new Color(0.82f,0.85f, 0.92f), pMax),
                (sVentBio, new Color(1f,   0.7f,  0.3f),  pMax));
        }

        // Rebuild CachedText blocks on the epoch edge. Zero per-frame $"..." (H3).
        void RebuildCachedText()
        {
            if (colony == null) return;
            int epoch = lastEpoch;
            var snap = colony.Snap;
            // Guard: guild array is null until the first ScanPopulation (~0.5s after startup/domain-reload).
            if (snap.guild == null) return;
            var g = snap.guild[0];

            // OUTLIERS: rebuild live-population extreme rows every epoch (extremes change each scan).
            RebuildOutlierRows(epoch);

            // NOTABLE: rebuild persistent record rows only when NotableEpoch changes.
            int ne = colony.NotableEpoch;
            if (ne != lastNotableEpoch) { lastNotableEpoch = ne; RebuildNotableRows(ne); }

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

            // PLANTS genus rows: per-genus rows for the PLANTS tab table (keyed on plant name, H2).
            RebuildPlantGenusRows(epoch);

            // ECONOMY readout: supply-vs-demand + CapRatios (rebuilt on epoch edge)
            RebuildEconReadout(epoch);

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
            // Header and tab bar are CachedText -- zero per-frame $"..." (FIX 1).
            // Header rebuilds on epoch edge (RebuildHeaderCache in LateUpdate).
            // Tab bar rebuilds only when tab changes (RebuildTabBarCache called here, no-op if unchanged).
            RebuildTabBarCache(tab);
            GUI.Label(new Rect(x, y, w, head.fontSize + 6f), cachedHeader.Content, head);
            y += head.fontSize + 14f;
            GUI.Label(new Rect(x, y, w, body.fontSize + 6f), cachedTabBar.Content, body); y += body.fontSize + 16f;

            if (colony == null) return;
            // One mouse capture per frame -- shared by all tabs that need hover (H2, H1).
            Vector2 mouse = Event.current.mousePosition;
            _mouse = mouse;   // also stored as field so DrawGraphHover (called from DrawPopulation etc.) can read it
            switch (tab)
            {
                case 0: DrawPopulation(x, y, w); break;
                case 1: DrawMorphology(x, y, w); break;
                case 2: DrawTraits(x, y, w); break;
                case 3: DrawPlants(x, y, w); break;
                case 4: DrawRadiation(x, y, w, mouse); break;
                case 5: DrawOutliers(x, y, w); break;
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

        // ECONOMY tab (slimmed, Task 5.4): producers graph (plankton/snow/vent) + supply-vs-demand readout.
        // Plant defense graphs moved to the PLANTS tab. CapRatios validate Area-1 (~1.0 at equilibrium).
        void DrawEconomy(float x, float y, float w)
        {
            EnsureStyles();
            float gh = Mathf.Min(240f, (Screen.height - y - 40f) / 2f - 18f);
            float colW = (w - 24f) / 2f;

            // Left: producer biomass trend graph (plankton / snow / vent)
            DrawGraphHover(GraphRect(x, y, w, 0, 0, gh), txProd,
                "producers — <color=#80e68c>plankton</color> / <color=#d2d8e2>snow</color> / <color=#ffb366>vent</color>",
                30, (sPlk, "plankton"), (sSnowD, "snow"), (sVentBio, "vent"));

            // Right: supply-vs-demand + [CAP] ratios readout (CachedText, zero per-frame $"...")
            float readoutX = x + colW + 24f;
            float readoutY = y;
            GUI.Label(new Rect(readoutX, readoutY, colW, Screen.height - readoutY - 16f), cachedEconReadout.Content, small);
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

        // Rebuild OUTLIER row CachedTexts on every epoch edge (live-population extremes, 7 dims).
        // Format: "FASTEST · <name> · 2.8 m/s [gen 9, mass 1.9]  →fly"
        // Species extreme alongside in dim text: max of matching Species.avg* over CensusCached.
        static readonly string[] OutlierLabel = { "FASTEST", "BIGGEST", "BULKIEST", "WIDEST MOUTH", "OLDEST", "DEEPEST GEN", "MOST CARNIVOR" };
        static readonly string[] OutlierUnit  = { "swimProxy", "mass", "bulk", "mouth", "age (s)", "gen", "carnivory" };
        void RebuildOutlierRows(int epoch)
        {
            var outliers = colony?.Outliers;
            if (outliers == null) return;
            var cen = colony.CensusCached;

            for (int k = 0; k < 7 && k < outliers.Length; k++)
            {
                if (cachedOutlierRows[k] == null) cachedOutlierRows[k] = new CachedText();
                if (!cachedOutlierRows[k].Dirty(epoch)) continue;

                var sn = outliers[k];
                var sb = cachedOutlierRows[k].Begin(epoch);

                // Main creature extreme
                sb.Append("<color=#9fe0ff>"); sb.Append(OutlierLabel[k]); sb.Append("</color>  ");
                sb.Append(sn.name ?? "—");
                sb.Append("  ");

                // Value formatted by dim
                switch ((Life.OceanColony.OutDim)k)
                {
                    case Life.OceanColony.OutDim.Speed:      sb.Append(sn.swimProxy.ToString("F2")); sb.Append(" m/s"); break;
                    case Life.OceanColony.OutDim.Mass:       sb.Append(sn.mass.ToString("F2")); sb.Append(" mass"); break;
                    case Life.OceanColony.OutDim.Bulk:       sb.Append(sn.bulk.ToString("F2")); sb.Append(" bulk"); break;
                    case Life.OceanColony.OutDim.Mouth:      sb.Append(sn.mouth.ToString("F2")); sb.Append(" mouth"); break;
                    case Life.OceanColony.OutDim.Lifespan:   sb.Append((Time.time - sn.bornTime).ToString("F1")); sb.Append("s"); break;   // FIX 2: age from bornTime captured in EntSnap
                    case Life.OceanColony.OutDim.Generation: sb.Append("gen "); sb.Append(sn.gen.ToString()); break;
                    case Life.OceanColony.OutDim.Carnivory:  sb.Append(sn.carnivory.ToString("F2")); sb.Append(" carn"); break;
                }
                sb.Append("  <color=#67727f>[gen "); sb.Append(sn.gen);
                sb.Append(", mass "); sb.Append(sn.mass.ToString("F2")); sb.Append("]</color>");

                // Species extreme (max of matching avg* across CensusCached)
                if (cen != null && cen.Count > 0)
                {
                    float spExtreme = float.MinValue;
                    string spName = null; string spGenus = null; string spSpecies = null; int spPlan = -1;
                    foreach (var s in cen)
                    {
                        float sv = k switch {
                            0 => s.avgSwimProxy,
                            1 => s.avgMass,
                            2 => s.avgBulk,
                            3 => s.avgMouth,
                            4 => s.avgAge,
                            5 => s.avgGen,
                            6 => s.avgCarn,
                            _ => 0f
                        };
                        if (sv > spExtreme) { spExtreme = sv; spName = s.genus + " " + s.species; spGenus = s.genus; spSpecies = s.species; spPlan = s.plan; }
                    }
                    if (spName != null)
                    {
                        sb.Append("  <color=#67727f>sp.max "); sb.Append(spExtreme.ToString("F2")); sb.Append(" (");
                        sb.Append(spName); sb.Append(")</color>");
                    }
                }

                sb.Append("  <color=#67727f>→ fly</color>");
                cachedOutlierRows[k].End();
            }
        }

        // Rebuild NOTABLE row CachedTexts when NotableEpoch changes (persistent hall-of-fame, 9 dims).
        // Living rows: bright text. Dead rows: greyed "lived to gen N, <why>".
        void RebuildNotableRows(int notableEpoch)
        {
            var notables = colony?.Notables;
            if (notables == null) return;

            for (int k = 0; k < 9 && k < notables.Length; k++)
            {
                if (cachedNotableRows[k] == null) cachedNotableRows[k] = new CachedText();

                var rec = notables[k];
                bool hasRecord = rec.why != null && rec.why.Length > 0;
                if (!hasRecord) { cachedNotableRows[k].Begin(notableEpoch).Append("<color=#67727f>—</color>"); cachedNotableRows[k].End(); continue; }

                var sn = rec.snap;
                var sb = cachedNotableRows[k].Begin(notableEpoch);

                string dimName = ((Life.OceanColony.Notable)k).ToString();
                bool alive = sn.alive && !notableRowDead[k];

                if (alive)
                {
                    sb.Append("<color=#9fe0ff>"); sb.Append(dimName); sb.Append("</color>  ");
                    sb.Append(sn.name ?? "—");
                    sb.Append("  <color=#67727f>"); sb.Append(rec.why); sb.Append("</color>");
                    sb.Append("  <color=#67727f>→ fly</color>");
                }
                else
                {
                    sb.Append("<color=#67727f>"); sb.Append(dimName); sb.Append("  ");
                    sb.Append(sn.name ?? "—");
                    sb.Append("  lived to gen "); sb.Append(sn.gen);
                    sb.Append(",  "); sb.Append(rec.why); sb.Append("</color>");
                }

                // Dim annotation for MostFecund: note the coarse births count
                if (k == (int)Life.OceanColony.Notable.MostFecund)
                {
                    sb.Append("  <color=#67727f>(coarse births count)</color>");
                }
                cachedNotableRows[k].End();
            }
        }

        // OUTLIERS & NOTABLE tab (tab 5, Task 4.4).
        // Left column: 7 live-population extremes (Outliers[]) with species-extreme in dim text and → fly warp.
        // Right column: 9 persistent hall-of-fame records (Notables[]); dead rows greyed; M1 lazy liveness.
        void DrawOutliers(float x, float y, float w)
        {
            EnsureStyles();
            if (colony == null) return;

            float colW = (w - 24f) / 2f;
            float rh = small.fontSize + 8f;

            // -- Headers --
            GUI.Label(new Rect(x, y, colW, body.fontSize + 6f), "<b>OUTLIERS</b>  <color=#67727f>live-population extremes (click to fly)</color>", body);
            GUI.Label(new Rect(x + colW + 24f, y, colW, body.fontSize + 6f), "<b>HALL OF FAME</b>  <color=#67727f>all-time records</color>", body);
            float ay = y + body.fontSize + 10f;
            float ry = ay;

            // -- Left: Outlier rows --
            var outliers = colony.Outliers;
            var cen = colony.CensusCached;
            if (outliers != null)
            {
                for (int k = 0; k < 7 && k < outliers.Length; k++)
                {
                    if (ay > Screen.height - 40f) break;
                    var sn = outliers[k];
                    bool hasData = sn.name != null && sn.name.Length > 0;
                    var rowRect = new Rect(x, ay, colW, rh);

                    if (hasData && cachedOutlierRows[k] != null)
                    {
                        if (GUI.Button(rowRect, cachedOutlierRows[k].Content, small))
                        {
                            // WarpToId returns false if creature died since the scan
                            if (!colony.WarpToId(sn.id))
                            {
                                // creature gone -- just close (no warp, no grey needed for Outliers; they refresh next scan)
                            }
                            else ToggleShow();
                        }
                        // Also draw the species extreme warp: find the dim text region and let the species name be a button
                        // (simplified: the fly click on the main row warps to the individual; species extreme is display-only)
                    }
                    else
                    {
                        GUI.Label(rowRect, "<color=#67727f>—</color>", small);
                    }
                    ay += rh;
                }
            }

            // -- Right: Notable rows (hall of fame) --
            var notables = colony.Notables;
            if (notables != null)
            {
                for (int k = 0; k < 9 && k < notables.Length; k++)
                {
                    if (ry > Screen.height - 40f) break;
                    var rec = notables[k];
                    bool hasRecord = rec.why != null && rec.why.Length > 0;
                    var rowRect = new Rect(x + colW + 24f, ry, colW, rh);

                    if (!hasRecord)
                    {
                        GUI.Label(rowRect, "<color=#67727f>—</color>", small);
                        ry += rh; continue;
                    }

                    var sn = rec.snap;
                    bool alive = sn.alive && !notableRowDead[k];
                    GUIContent rowContent = cachedNotableRows[k] != null ? cachedNotableRows[k].Content : new GUIContent("—");

                    if (alive)
                    {
                        // Living row: button → WarpToId; if returns false, grey lazily (M1)
                        if (GUI.Button(rowRect, rowContent, small))
                        {
                            bool found = colony.WarpToId(sn.id);
                            if (!found)
                            {
                                // Lazy grey: mark dead, force Notable row rebuild
                                notableRowDead[k] = true;
                                RebuildNotableRows(lastNotableEpoch);
                            }
                            else ToggleShow();
                        }
                    }
                    else
                    {
                        // Dead row: greyed label, no button
                        GUI.Label(rowRect, rowContent, small);
                    }
                    ry += rh;
                }
            }
        }

        // Rebuild per-genus CachedText rows for the PLANTS tab table. Keyed on plant name (H2).
        // Top-N by frac (PlantTopN cap, M3). Rebuilt on epoch edge only.
        void RebuildPlantGenusRows(int epoch)
        {
            var pCen = colony?.PlantCensusCached;
            if (pCen == null) return;
            int shown = 0;
            foreach (var p in pCen)
            {
                if (shown >= PlantTopN) break;
                if (!plantGenusRows.TryGetValue(p.name, out var ct)) { ct = new CachedText(); plantGenusRows[p.name] = ct; }
                if (ct.Dirty(epoch))
                {
                    var sb = ct.Begin(epoch);
                    sb.Append("<color=#9be7a0>"); sb.Append(p.name); sb.Append("</color>  ");
                    sb.Append((p.frac * 100f).ToString("F1")); sb.Append("%");
                    ct.End();
                }
                shown++;
            }
        }

        // Build the DetailTip CachedText for a hovered plant genus row. Keyed on plant name (H2).
        void BuildPlantDetailTip(Life.OceanColony.PlantSpecies p, int epoch)
        {
            int tipStamp = epoch ^ (p.name.GetHashCode() & 0x7FFF);
            if (!plantDetailTip.Dirty(tipStamp) && plantHoverNameBuilt == p.name) return;
            plantHoverNameBuilt = p.name;
            var sb = plantDetailTip.Begin(tipStamp);
            sb.Append("<b>"); sb.Append(p.name); sb.AppendLine("</b>");
            sb.Append("abundance "); sb.Append((p.frac * 100f).ToString("F1")); sb.AppendLine("%");
            if (p.avgEff != null && p.avgEff.Length >= PlanktonField.P_Count)
            {
                sb.Append("light "); sb.Append(p.avgEff[PlanktonField.P_Light].ToString("F2")); sb.AppendLine();
                sb.Append("structure "); sb.Append(p.avgEff[PlanktonField.P_Structure].ToString("F2"));
                sb.Append("  growth "); sb.Append(p.avgEff[PlanktonField.P_Growth].ToString("F2")); sb.AppendLine();
                sb.Append("tough "); sb.Append(p.avgEff[PlanktonField.P_Tough].ToString("F2"));
                sb.Append("  toxic "); sb.Append(p.avgEff[PlanktonField.P_Toxic].ToString("F2")); sb.AppendLine();
                sb.Append("disperse "); sb.Append(p.avgEff[PlanktonField.P_Disperse].ToString("F2")); sb.AppendLine();
            }
            // band name from PlantBands if available
            var bands = colony?.PlantBands;
            if (bands != null && p.band >= 0 && p.band < bands.Length)
                sb.Append("zone: ").Append(colony.PlanktonBandName(p.band)).AppendLine();
            plantDetailTip.End();
        }

        // PLANTS tab (tab 3, Task 5.3):
        // Row0 — plant-trait trend graphs (light/tough/toxic/structure/growth) + band-breakdown bars.
        // Row1 — per-genus table (top-N by frac, M3) with hover DetailTip + depth-profile column diagram.
        void DrawPlants(float x, float y, float w)
        {
            EnsureStyles();
            if (colony == null) return;
            float gh = Mathf.Min(200f, (Screen.height - y - 40f) / 2.5f - 18f);
            var mouse = _mouse;

            // Row 0 left: plant trait trend graph
            var traitRect = GraphRect(x, y, w, 0, 0, gh);
            DrawGraphHover(traitRect, txPlantTraits,
                "<color=#fff080>light</color> / <color=#99b3bf>tough</color> / <color=#b866c7>toxic</color> / <color=#80e68c>struct</color> / <color=#e8b266>growth</color>",
                40, (sPlantLight, "light"), (sPlantTough, "tough"), (sPlantToxic, "toxic"),
                    (sPlantStruct, "struct"), (sPlantGrowth, "growth"));

            // Row 0 right: band-breakdown bars from PlantBands[]
            var bandRect = GraphRect(x, y, w, 1, 0, gh);
            DrawBandBreakdown(bandRect, mouse);

            // Row 1 left: per-genus table (top-N, CachedText rows, hover DetailTip, click WarpToPlant)
            float row1Y = y + gh + 18f;
            float colW = (w - 24f) / 2f;
            GUI.Label(new Rect(x, row1Y, colW, body.fontSize + 6f), "<b><color=#9be7a0>PLANTS</color></b>  <color=#67727f>top genera (click to fly)</color>", body);
            row1Y += body.fontSize + 8f;
            float rh = small.fontSize + 6f;

            var pCen = colony.PlantCensusCached;
            Life.OceanColony.PlantSpecies hoveredPlant = null;

            if (pCen != null)
            {
                int shown = 0;
                foreach (var p in pCen)
                {
                    if (shown >= PlantTopN) break;
                    if (row1Y > Screen.height - 40f) break;
                    var rowRect = new Rect(x, row1Y, colW, rh);
                    if (rowRect.Contains(mouse)) hoveredPlant = p;
                    GUIContent rowContent = plantGenusRows.TryGetValue(p.name, out var ct) ? ct.Content : new GUIContent(p.name);
                    if (GUI.Button(rowRect, rowContent, small))
                    {
                        colony.WarpToPlant(p.name); ToggleShow(); return;
                    }
                    row1Y += rh;
                    shown++;
                }
            }

            // DetailTip: drawn ONCE after the loop (≤1 CalcSize/frame).
            if (hoveredPlant != null)
            {
                BuildPlantDetailTip(hoveredPlant, lastEpoch);
                DrawTip(mouse, plantDetailTip.Content, small);
            }

            // Row 1 right: depth-profile column diagram from PlantBands[].biomass by depth
            DrawDepthProfile(x + colW + 24f, y + gh + 18f, colW, gh + (Screen.height - (y + gh * 2f + 36f)) * 0.5f);
        }

        // Draw per-band biomass-share bars + light/tough/toxic colour swatches.
        void DrawBandBreakdown(Rect r, Vector2 mouse)
        {
            var bands = colony?.PlantBands;
            if (bands == null || bands.Length == 0)
            {
                GUI.Label(r, "<color=#67727f>band data pending…</color>", small);
                return;
            }
            GUI.Label(new Rect(r.x, r.y, r.width, small.fontSize + 4f), "<b>band breakdown</b>  <color=#67727f>biomass share</color>", small);
            float startY = r.y + small.fontSize + 6f;
            float availH = r.height - small.fontSize - 6f;
            float bh = bands.Length > 0 ? availH / bands.Length - 4f : 40f;
            bh = Mathf.Max(bh, 14f);
            for (int bi = 0; bi < bands.Length; bi++)
            {
                var b2 = bands[bi];
                float rowY = startY + bi * (bh + 4f);
                if (rowY + bh > r.y + r.height) break;

                // Bar background
                GUI.Label(new Rect(r.x, rowY, 70f, bh), "<color=#67727f>" + colony.PlanktonBandName(bi) + " " + b2.depth.ToString("F0") + "m</color>", small);
                // Biomass fraction bar
                float barX = r.x + 72f;
                float barW = (r.width - 72f - 60f) * Mathf.Clamp01(b2.frac);
                var prevC = GUI.color;
                GUI.color = new Color(0.3f, 0.75f, 0.35f, 0.7f);
                GUI.DrawTexture(new Rect(barX, rowY + 2f, Mathf.Max(barW, 2f), bh - 4f), Texture2D.whiteTexture);
                // Light swatch (yellow)
                GUI.color = new Color(1f, 0.95f, 0.5f, b2.light);
                GUI.DrawTexture(new Rect(r.x + r.width - 54f, rowY + 2f, 14f, bh - 4f), Texture2D.whiteTexture);
                // Tough swatch (blue-grey)
                GUI.color = new Color(0.6f, 0.66f, 0.72f, b2.tough);
                GUI.DrawTexture(new Rect(r.x + r.width - 36f, rowY + 2f, 14f, bh - 4f), Texture2D.whiteTexture);
                // Toxic swatch (purple)
                GUI.color = new Color(0.72f, 0.4f, 0.78f, b2.toxic);
                GUI.DrawTexture(new Rect(r.x + r.width - 18f, rowY + 2f, 14f, bh - 4f), Texture2D.whiteTexture);
                GUI.color = prevC;
                // Fraction label
                GUI.Label(new Rect(barX + barW + 4f, rowY, 50f, bh), (b2.frac * 100f).ToString("F0") + "%", small);
            }
        }

        // Depth-profile column diagram: PlantBands[].biomass by depth (bar chart, deepest at bottom).
        void DrawDepthProfile(float x, float y, float w, float h)
        {
            var bands = colony?.PlantBands;
            if (bands == null || bands.Length == 0) return;
            GUI.Label(new Rect(x, y, w, small.fontSize + 4f), "<b>depth profile</b>  <color=#67727f>biomass by band</color>", small);
            float startY = y + small.fontSize + 8f;
            float availH = h - small.fontSize - 8f;
            if (availH < 20f) return;

            float maxBio = 0f;
            for (int bi = 0; bi < bands.Length; bi++) if (bands[bi].biomass > maxBio) maxBio = bands[bi].biomass;
            if (maxBio < 1e-6f) maxBio = 1f;

            float bh = availH / bands.Length - 2f;
            bh = Mathf.Max(bh, 10f);
            for (int bi = 0; bi < bands.Length; bi++)
            {
                var b2 = bands[bi];
                float rowY = startY + bi * (bh + 2f);
                if (rowY + bh > y + h) break;
                float barW = (w - 60f) * Mathf.Clamp01(b2.biomass / maxBio);
                var prevC = GUI.color;
                GUI.color = new Color(0.3f, 0.75f, 0.35f, 0.65f);
                GUI.DrawTexture(new Rect(x, rowY + 1f, Mathf.Max(barW, 2f), bh - 2f), Texture2D.whiteTexture);
                GUI.color = prevC;
                GUI.Label(new Rect(x + barW + 4f, rowY, 60f, bh), b2.biomass.ToString("F2"), small);
            }
        }

        // Rebuild ECONOMY readout CachedText (supply-vs-demand + CapRatios). Called on epoch edge.
        void RebuildEconReadout(int epoch)
        {
            if (colony == null) return;
            if (!cachedEconReadout.Dirty(epoch)) return;
            var sb = cachedEconReadout.Begin(epoch);
            var snap = colony.Snap;

            // Producer summary
            sb.Append("<b>producers</b>\n");
            sb.Append("plankton biomass "); sb.Append(colony.PlanktonDensity.ToString("F3")); sb.AppendLine();
            sb.Append("snow density ");     sb.Append(colony.SnowDensity.ToString("F3")); sb.AppendLine();
            sb.Append("vent biomass ");     sb.Append(colony.VentBiomass.ToString("F3")); sb.AppendLine();
            sb.AppendLine();

            // Supply-vs-demand
            sb.AppendLine("<b>supply vs demand</b>");
            sb.Append("consumers pop: "); sb.Append(snap.pop); sb.AppendLine();
            sb.Append("drifters: "); sb.Append(snap.drifters);
            sb.Append("  rifters: "); sb.Append(snap.rifters);
            sb.Append("  snow-eaters: "); sb.Append(snap.detritivores); sb.AppendLine();
            sb.AppendLine();

            // [CAP] intake/metabolism ratios (~1.0 at equilibrium)
            sb.AppendLine("<b>[CAP] intake/metabolism ratios</b>  <color=#67727f>(~1.0 = at K)</color>");
            var ratios = colony.CapRatios;
            void AppendRatio(string label, float r2)
            {
                sb.Append(label); sb.Append(" ");
                if (r2 < 0f) sb.Append("<color=#67727f>—</color>");
                else { sb.Append("<b>"); sb.Append(r2.ToString("F2")); sb.Append("</b>"); }
                sb.AppendLine();
            }
            if (ratios != null && ratios.Length == 3)
            {
                AppendRatio("drift (D):", ratios[0]);
                AppendRatio("rift  (R):", ratios[1]);
                AppendRatio("snow  (S):", ratios[2]);
            }
            else sb.AppendLine("<color=#67727f>—</color>");
            cachedEconReadout.End();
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
