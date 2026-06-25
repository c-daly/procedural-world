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
        public bool Showing => show;   // read by the Minimap so it hides itself while the analytics view is open
        int tab;
        static readonly string[] tabNames = { "POPULATION", "MORPHOLOGY", "TRAITS", "PLANTS", "RADIATION", "OUTLIERS", "ECONOMY", "LOG", "MOBILITY" };

        Life.OceanColony colony; Atmosphere atmo; FirstPersonController fpc; bool cursorWasLocked;
        int lastEpoch = -1;
        GUIStyle head, body, small, lbl;

        // --- Shared legible-layout constants (LEGIBILITY OVERHAUL). Established here so every tab inherits them. ---
        // Charts size from the ACTUAL available area (Screen.height - header - tab bar - paddings) / rowCount;
        // no hard chart-height cap -> charts grow to fill, no large empty regions. Generous gaps everywhere.
        const float Pad        = 24f;   // outer page padding
        const float ColGap     = 28f;   // gap between the two chart/table columns
        const float RowGap     = 26f;   // gap between chart rows (generous so charts aren't smushed)
        const float SectionGap = 16f;   // gap below header / tab bar / section titles
        const float BottomPad  = 28f;   // breathing room at the very bottom
        float headerH, tabBarH; // measured each OnGUI from style font sizes (header/tab-bar band heights)
        float gridTop;          // y where the chart grid begins (below header + tab bar) -- set in OnGUI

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
        Graph.Series sPop, sDrift, sRift, sSnow, sBirthRate, sDeathRate, sStarve, sPred, sPress, sSenesce;
        Texture2D txPop, txNiche, txVital, txCause;
        Color32[] pxPop, pxNiche, pxVital, pxCause;

        // --- Traits tab ---
        // sMass/sMouth/sBulk are body trends owned by MORPHOLOGY (kept here only for back-compat pushes; the
        // duplicate body graph was dropped from TRAITS). TRAITS now surfaces the FULL sensory + survival kit.
        Graph.Series sCarn, sMass, sMouth, sBulk, sJaws, sSenses, sInvest;
        // Dark senses (work without light): smell(F_Smell) / lateral(F_Lateral) / electro(F_Electro) / baro(F_Baro).
        Graph.Series sSmell, sLateral, sElectro, sBaro;
        // Vision + trophy: eye(F_Sense, light-gated) / photo(F_Photo) / chemo(F_Chemo).
        Graph.Series sEye, sPhoto, sChemo;
        // Survival kit: detox(F_Detox) / pressure tolerance(F_Press).
        Graph.Series sDetox, sPressTrait;
        Texture2D txCarn, txTrophy, txDark, txEnv; Color32[] pxCarn, pxTrophy, pxDark, pxEnv;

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
        // RADIATION per-column scroll offsets (both columns virtualized like DrawLog so rows past the screen
        // bottom are reachable). Separate plant detail tip mirrors the animal-row hover (BuildPlantDetailTip).
        Vector2 radAnimalScroll, radPlantScroll;

        // --- Plants tab (tab 3) ---
        Graph.Series sPlantLight, sPlantTough, sPlantToxic, sPlantStruct, sPlantGrowth, sPlantDisperse;
        Texture2D txPlantTraits, txPlantBands; Color32[] pxPlantTraits, pxPlantBands;
        // Per-genus CachedText rows for the PLANTS table (keyed on plant name, rebuilt on epoch edge, H2).
        readonly System.Collections.Generic.Dictionary<string, CachedText> plantGenusRows = new();
        readonly CachedText plantDetailTip = new CachedText();
        string plantHoverNameBuilt = null;
        Vector2 plantGenusScroll;
        // Per-band hover tip for the band-breakdown bars (keyed on band index, rebuilt only when hovered band changes).
        readonly CachedText plantBandTip = new CachedText();
        int plantBandHoverBuilt = -1;
        const int PlantTopN = 8;   // cap genus table rows (M3)

        // --- Economy tab (slimmed: producers + supply/demand readout; plant defense graphs moved to PLANTS) ---
        Graph.Series sPlk, sSnowD, sPLight, sVentBio; Texture2D txProd; Color32[] pxProd;
        // Supply-vs-demand readout text (CachedText, rebuilt on epoch edge).
        readonly CachedText cachedEconReadout = new CachedText();

        // --- Log tab (row pitch is the shared legible RowHeight; old fixed LogRowH removed) ---
        Vector2 logScroll;

        // --- OUTLIERS & NOTABLE tab (tab 5) ---
        // Outlier rows: rebuilt on AnalyticsEpoch (live-population extremes change each scan).
        // Notable rows: rebuilt only on NotableEpoch (persistent records; bumped only when a record breaks).
        // Zero per-frame $"..." -- all strings are CachedText.
        readonly CachedText[] cachedOutlierRows  = new CachedText[7];   // one per OutDim (main creature extreme)
        readonly CachedText[] cachedOutlierSpRows = new CachedText[7];  // one per OutDim (SPECIES extreme -- own clickable button)
        // Per-row species-extreme warp target captured on the epoch (genus+plan -> WarpToSpecies). -1 plan = no target.
        readonly string[] outlierSpGenus = new string[7];
        readonly int[]    outlierSpPlan  = new int[7];
        readonly CachedText[] cachedNotableRows  = new CachedText[9];   // one per Notable
        // Track dead notable rows so we can grey them lazily at click time (M1).
        // If WarpToId returns false we mark the slot dead here; doesn't require a rebuild (just skip the button).
        readonly bool[] notableRowDead = new bool[9];
        // Last NotableEpoch we built the notable rows under -- detects record changes.
        int lastNotableEpoch = -1;

        // --- CachedText instances (pre-allocated; populated in RebuildCachedText on epoch edge) ---
        readonly CachedText cachedTraitsNow = new CachedText();
        readonly CachedText cachedMorphMap  = new CachedText();   // 6-row morph->function map (per-guild)
        readonly CachedText cachedNeutralDensity = new CachedText();   // density-graph "neutral N.N" ref label (was per-frame $"...")
        // MORPHOLOGY per-guild toggle: 0=overall 1=drift 2=rift 3=detritivore. Indexes Snap.guild[activeGuild]
        // for the morph series + the morph->function map. Changing it forces the morph CachedText to rebuild.
        int activeGuild = 0;
        static readonly string[] GuildNames = { "overall", "drifters", "rifters", "snow-eaters" };
        int lastGuildForMap = -1;   // detects guild toggle -> morph map / neutral label rebuild
        // Cached morph-map data captured on the epoch the map was built under (so the lo/hi bar can be drawn
        // per-frame without re-reading MorphFunction or formatting strings).
        struct MorphRow { public float val, lo, hi; }
        readonly MorphRow[] morphRowData = new MorphRow[6];
        int morphRowCount;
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
            for (int k = 0; k < 7; k++) { cachedOutlierRows[k] = new CachedText(); cachedOutlierSpRows[k] = new CachedText(); outlierSpPlan[k] = -1; }
            for (int k = 0; k < 9; k++) cachedNotableRows[k] = new CachedText();

            // Population series + textures
            sPop = new Graph.Series(50); sDrift = new Graph.Series(50); sRift = new Graph.Series(50); sSnow = new Graph.Series(50);
            sBirthRate = new Graph.Series(10); sDeathRate = new Graph.Series(10);
            sStarve = new Graph.Series(10); sPred = new Graph.Series(10); sPress = new Graph.Series(10); sSenesce = new Graph.Series(10);
            txPop = Graph.NewTex(); txNiche = Graph.NewTex(); txVital = Graph.NewTex(); txCause = Graph.NewTex();
            pxPop = new Color32[Graph.GW * Graph.GH]; pxNiche = new Color32[Graph.GW * Graph.GH];
            pxVital = new Color32[Graph.GW * Graph.GH]; pxCause = new Color32[Graph.GW * Graph.GH];

            // Traits series + textures
            sCarn = new Graph.Series(1f); sMass = new Graph.Series(3f); sMouth = new Graph.Series(1f); sBulk = new Graph.Series(3f);
            sJaws = new Graph.Series(1f); sSenses = new Graph.Series(1f); sInvest = new Graph.Series(3f);
            // dark senses + vision/trophy + survival kit (eff is 0..1-ish per slot -> initMax 1f)
            sSmell = new Graph.Series(1f); sLateral = new Graph.Series(1f); sElectro = new Graph.Series(1f); sBaro = new Graph.Series(1f);
            sEye = new Graph.Series(1f); sPhoto = new Graph.Series(1f); sChemo = new Graph.Series(1f);
            sDetox = new Graph.Series(1f); sPressTrait = new Graph.Series(1f);
            txCarn = Graph.NewTex(); txTrophy = Graph.NewTex(); txDark = Graph.NewTex(); txEnv = Graph.NewTex();
            pxCarn = new Color32[Graph.GW * Graph.GH]; pxTrophy = new Color32[Graph.GW * Graph.GH];
            pxDark = new Color32[Graph.GW * Graph.GH]; pxEnv = new Color32[Graph.GW * Graph.GH];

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
            sPlantStruct = new Graph.Series(1f); sPlantGrowth = new Graph.Series(1f); sPlantDisperse = new Graph.Series(1f);
            txPlantTraits = Graph.NewTex(); txPlantBands = Graph.NewTex();
            pxPlantTraits = new Color32[Graph.GW * Graph.GH]; pxPlantBands = new Color32[Graph.GW * Graph.GH];

            // Economy series + textures
            sPlk = new Graph.Series(0.5f); sSnowD = new Graph.Series(0.5f); sPLight = new Graph.Series(1f);
            sVentBio = new Graph.Series(1f);
            txProd = Graph.NewTex(); pxProd = new Color32[Graph.GW * Graph.GH];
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
            sStarve.Push(snap.starvedDelta); sPred.Push(snap.predDiedDelta); sPress.Push(snap.crushDiedDelta); sSenesce.Push(snap.ageDiedDelta);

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
            // avgEff is the FULL F_Count overall mean vector -- the only source of per-trait means (it has no
            // per-guild variant). Eff() guards the array + length so a short/null buffer can't throw.
            var eff = snap.avgEff;
            float Eff(int idx) => eff != null && eff.Length > idx ? eff[idx] : 0f;
            float avgJaws  = Eff(F_Crack);
            float avgSense = Eff(F_Sense);
            sCarn.Push(avgCarn); sInvest.Push(avgInvest);
            sMass.Push(avgMass); sMouth.Push(avgMouth); sBulk.Push(avgBulk);
            sJaws.Push(avgJaws); sSenses.Push(avgSense);
            // Dark senses + vision/trophy + survival kit (all from the full avgEff vector).
            sSmell.Push(Eff(F_Smell)); sLateral.Push(Eff(F_Lateral)); sElectro.Push(Eff(F_Electro)); sBaro.Push(Eff(F_Baro));
            sEye.Push(Eff(F_Sense)); sPhoto.Push(Eff(F_Photo)); sChemo.Push(Eff(F_Chemo));
            sDetox.Push(Eff(F_Detox)); sPressTrait.Push(Eff(F_Press));

            // Morphology series -- body/form/density from the SELECTED guild (activeGuild toggle: overall/drift/rift/snow).
            int gi = Mathf.Clamp(activeGuild, 0, snap.guild.Length - 1);
            var mg = snap.guild[gi];
            sMorphMass.Push(mg.AvgMass); sMorphBulk.Push(mg.AvgBulk); sMorphMouth.Push(mg.AvgMouth);
            sMorphParts.Push(mg.AvgParts); sMorphArea.Push(mg.AvgArea); sMorphSegSurf.Push(mg.SegSurf);
            // REAL evolved density (g.Density aggregates Ent.density; matches FarTick buoyancy physics) -- not a mass/area proxy.
            float avgDensity = mg.count > 0 ? mg.Density : colony.neutralDensity;
            sMorphDensity.Push(avgDensity);

            // Life
            sLife.Push(colony.AvgLifespan);

            // Plants -- O(1) property reads (all mirrored in OceanColony, no direct plankton access)
            sPlantLight.Push(colony.PlanktonLight);
            sPlantTough.Push(colony.PlanktonTough);
            sPlantToxic.Push(colony.PlanktonToxic);
            sPlantStruct.Push(colony.PlanktonStructure);
            sPlantGrowth.Push(colony.PlanktonGrowth);
            sPlantDisperse.Push(colony.PlanktonDisperse);   // dispersal/spread trend (colony.PlanktonDisperse -> AverageDisperse)

            // Economy -- read from colony properties (these are O(1) field reads, not LINQ)
            sPlk.Push(colony.PlanktonDensity); sSnowD.Push(colony.SnowDensity); sPLight.Push(colony.PlanktonLight);
            sVentBio.Push(colony.VentBiomass);

            // Radiation census -- read cached (already built by colony ScanPopulation)
            census = colony.CensusCached;
            plantCensus = colony.PlantCensusCached;
        }

        // Gate Graph.Render to the ACTIVE tab only (audit #12).
        // PushAllSeries() ran unconditionally above -- vmax is always current for every series.
        // Only the active tab's textures are rebuilt; off-screen tabs are <=0.5s stale on switch -- acceptable.
        // NOTE: RADIATION (tab 4) + OUTLIERS (tab 5) have no graph textures; their rows are CachedText drawn
        // per-frame from cached colony data. PLANTS (tab 3) renders txPlantTraits; its tables are CachedText.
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
            // deaths-by-cause now includes a 4th 'senescence/old age' series (purple).
            float cMax = Mathf.Max(sStarve.vmax, sPred.vmax, sPress.vmax, sSenesce.vmax, 1f);
            Graph.Render(txCause, pxCause,
                (sStarve,  new Color(0.8f, 0.8f, 0.4f), cMax),
                (sPred,    new Color(1f,   0.6f, 0.3f), cMax),
                (sPress,   new Color(0.6f, 0.7f, 1f),  cMax),
                (sSenesce, new Color(0.79f,0.63f,1f),  cMax));
            // avg-lifespan trend (sLife is fed in PushAllSeries; was never rendered before).
            Graph.Render(txLife, pxLife, (sLife, new Color(0.7f, 0.85f, 1f), Mathf.Max(sLife.vmax, 1f)));
        }

        void RenderTraitsTextures()
        {
            // carnivory + investment + jaws (the "appetite + cost" row)
            float carnMax = Mathf.Max(sInvest.vmax, 1f);
            Graph.Render(txCarn, pxCarn,
                (sCarn,   new Color(1f,   0.5f, 0.4f), 1f),
                (sJaws,   new Color(1f,   0.7f, 0.5f), 1f),
                (sInvest, new Color(0.7f, 0.7f, 0.7f), carnMax));
            // vision + trophy: eye (light-gated vision) / photo / chemo
            float trMax = Mathf.Max(sEye.vmax, sPhoto.vmax, sChemo.vmax, 1f);
            Graph.Render(txTrophy, pxTrophy,
                (sEye,   new Color(0.7f, 0.9f, 1f),  trMax),
                (sPhoto, new Color(1f,   0.95f,0.5f),trMax),
                (sChemo, new Color(0.6f, 1f,   0.7f),trMax));
            // DARK SENSES: smell / lateral line / electroreception / baroreception
            float dkMax = Mathf.Max(sSmell.vmax, sLateral.vmax, sElectro.vmax, sBaro.vmax, 1f);
            Graph.Render(txDark, pxDark,
                (sSmell,   new Color(0.8f, 0.6f, 1f),  dkMax),
                (sLateral, new Color(0.5f, 0.85f,0.9f),dkMax),
                (sElectro, new Color(1f,   0.85f,0.4f),dkMax),
                (sBaro,    new Color(0.6f, 0.7f, 0.85f),dkMax));
            // survival kit: detox / pressure tolerance
            float enMax = Mathf.Max(sDetox.vmax, sPressTrait.vmax, 1f);
            Graph.Render(txEnv, pxEnv,
                (sDetox,      new Color(0.7f, 1f,   0.6f), enMax),
                (sPressTrait, new Color(0.55f,0.7f, 1f),  enMax));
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
            // densMax is shared with the neutral-buoyancy reference line in DrawMorphology (one source of truth)
            // so the line sits at the exact height the texture was rendered with.
            Graph.Render(txMorphDensity, pxMorphDensity,
                (sMorphDensity, new Color(0.7f, 0.85f, 1f), MorphDensMax()));
        }

        // Shared density-axis max for the morphology density graph: used BOTH to render the texture and to place
        // the neutral-buoyancy reference line, so they can never disagree.
        float MorphDensMax() => Mathf.Max(sMorphDensity.vmax, colony != null ? colony.neutralDensity * 1.6f : 10f, 1f);

        void RenderPlantsTextures()
        {
            float trMax = Mathf.Max(sPlantLight.vmax, sPlantTough.vmax, sPlantToxic.vmax, sPlantStruct.vmax, sPlantGrowth.vmax, sPlantDisperse.vmax, 0.1f);
            Graph.Render(txPlantTraits, pxPlantTraits,
                (sPlantLight,    new Color(1f,   0.95f, 0.5f),  trMax),
                (sPlantTough,    new Color(0.6f, 0.66f, 0.72f), trMax),
                (sPlantToxic,    new Color(0.72f,0.4f,  0.78f), trMax),
                (sPlantStruct,   new Color(0.5f, 0.9f,  0.55f), trMax),
                (sPlantGrowth,   new Color(0.9f, 0.7f,  0.4f),  trMax),
                (sPlantDisperse, new Color(0.45f,0.78f, 1f),    trMax));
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

            // Traits now: read from Snap means + the full avgEff vector (now includes the dark senses).
            if (cachedTraitsNow.Dirty(epoch))
            {
                var eff = snap.avgEff;
                float Eff(int idx) => eff != null && eff.Length > idx ? eff[idx] : 0f;
                var sb = cachedTraitsNow.Begin(epoch);
                sb.Append("<b>now</b>   carnivory "); sb.Append(g.AvgCarnivory.ToString("F2"));
                sb.Append("   investment "); sb.Append(g.AvgInvest.ToString("F2"));
                sb.Append("   crack "); sb.Append(Eff(F_Crack).ToString("F2"));
                sb.Append("\nvision/trophy:  eye "); sb.Append(Eff(F_Sense).ToString("F2"));
                sb.Append("   photo "); sb.Append(Eff(F_Photo).ToString("F2"));
                sb.Append("   chemo "); sb.Append(Eff(F_Chemo).ToString("F2"));
                sb.Append("\ndark senses:  smell "); sb.Append(Eff(F_Smell).ToString("F2"));
                sb.Append("   lateral "); sb.Append(Eff(F_Lateral).ToString("F2"));
                sb.Append("   electro "); sb.Append(Eff(F_Electro).ToString("F2"));
                sb.Append("   baro "); sb.Append(Eff(F_Baro).ToString("F2"));
                sb.Append("\nsurvival:  detox "); sb.Append(Eff(F_Detox).ToString("F2"));
                sb.Append("   pressure "); sb.Append(Eff(F_Press).ToString("F2"));
                cachedTraitsNow.End();
            }

            // RADIATION rows: pre-build each row as a CachedText keyed on species name (genus+species or plant name).
            // Keying on NAME (not row index) means re-sorts between samples never show stale or rebuilt tips (H2).
            RebuildRadiationRows(epoch);

            // PLANTS genus rows: per-genus rows for the PLANTS tab table (keyed on plant name, H2).
            RebuildPlantGenusRows(epoch);

            // ECONOMY readout: supply-vs-demand + CapRatios (rebuilt on epoch edge)
            RebuildEconReadout(epoch);

            // Morphology -> function map: fixed 6 rows from MorphFunction (M2; live coefficients).
            // Rebuilt on the epoch edge OR when the per-guild toggle changes (lastGuildForMap). Each row now
            // surfaces the coefficient-embedded morph formula (ml.morph), the input mean (ml.morphVal) and the
            // lo/hi reference range; morphRowData captures val/lo/hi so DrawMorphology can draw a lo/hi bar
            // per-frame with NO string work.
            bool guildChanged = lastGuildForMap != activeGuild;
            if (cachedMorphMap.Dirty(epoch) || guildChanged)
            {
                lastGuildForMap = activeGuild;
                var mf = colony.MorphFunction;
                var sb = cachedMorphMap.Begin(epoch);
                sb.Append("<b>morph  →  function</b>   <color=#67727f>["); sb.Append(GuildNames[Mathf.Clamp(activeGuild, 0, 3)]); sb.AppendLine("]</color>");
                morphRowCount = 0;
                // fixed 6 rows -- no per-frame enumeration
                if (mf != null && mf.Length == 6)
                {
                    for (int i = 0; i < 6; i++)
                    {
                        var ml = mf[i];
                        sb.Append("<color=#9fe0ff>"); sb.Append(ml.trait); sb.Append("</color>");
                        sb.Append(" <b>"); sb.Append(ml.morphVal.ToString("F2")); sb.Append("</b>");
                        sb.Append("  →  "); sb.Append(ml.function);
                        sb.Append("  <b>"); sb.Append(ml.funcVal.ToString("F2")); sb.Append("</b>");
                        sb.AppendLine();
                        // coefficient-embedded formula (live dials baked in)
                        sb.Append("  <color=#8aa0b4>"); sb.Append(ml.morph); sb.AppendLine("</color>");
                        sb.Append("  <color=#67727f>"); sb.Append(ml.pressure);
                        sb.Append("   [lo "); sb.Append(ml.lo.ToString("F1"));
                        sb.Append(" · hi "); sb.Append(ml.hi.ToString("F1")); sb.AppendLine("]</color>");
                        morphRowData[i] = new MorphRow { val = ml.funcVal, lo = ml.lo, hi = ml.hi };
                    }
                    morphRowCount = 6;
                }
                cachedMorphMap.End();
            }

            // Density-graph neutral-buoyancy reference label (was a per-frame $"..." in DrawMorphology -> now CachedText).
            if (cachedNeutralDensity.Dirty(epoch))
            {
                var sb = cachedNeutralDensity.Begin(epoch);
                sb.Append("<color=#66ccff>neutral "); sb.Append(colony.neutralDensity.ToString("F1")); sb.Append("</color>");
                cachedNeutralDensity.End();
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
            // Senses grouped by how they work (not the flat Names[] loop): dark senses (work without light) vs
            // vision (light-gated / chemical). Survival + appetite kit on its own line.
            var eff = s.avgEff;
            if (eff != null)
            {
                float E(int idx) => idx < eff.Length ? eff[idx] : 0f;
                sb.AppendLine("<color=#67727f>— dark senses (smell/lateral/electro/baro) —</color>");
                sb.Append("smell "); sb.Append(E(F_Smell).ToString("F2"));
                sb.Append("  lateral "); sb.Append(E(F_Lateral).ToString("F2"));
                sb.Append("  electro "); sb.Append(E(F_Electro).ToString("F2"));
                sb.Append("  baro "); sb.Append(E(F_Baro).ToString("F2")); sb.AppendLine();
                sb.AppendLine("<color=#67727f>— vision (eye/photo/chemo) —</color>");
                sb.Append("eye "); sb.Append(E(F_Sense).ToString("F2"));
                sb.Append("  photo "); sb.Append(E(F_Photo).ToString("F2"));
                sb.Append("  chemo "); sb.Append(E(F_Chemo).ToString("F2")); sb.AppendLine();
                sb.AppendLine("<color=#67727f>— kit —</color>");
                sb.Append("crack "); sb.Append(E(F_Crack).ToString("F2"));
                sb.Append("  detox "); sb.Append(E(F_Detox).ToString("F2"));
                sb.Append("  pressure "); sb.Append(E(F_Press).ToString("F2"));
            }
            radDetailTip.End();
        }

        // DrawTip: CalcSize → position BESIDE the cursor → clamp to screen → GUI.Box. ≤1 CalcSize per frame.
        // NO OVERLAP/HIDING: the box sits to the RIGHT of the cursor by default; if it would run off the right
        // edge it flips to the LEFT so it never covers what the cursor is pointing at. Vertically clamped on-screen.
        void DrawTip(Vector2 mouse, GUIContent content, GUIStyle style)
        {
            Vector2 sz = style.CalcSize(content);
            sz.x = Mathf.Min(sz.x + 18f, Screen.width * 0.5f);
            sz.y += 14f;
            const float gap = 18f;
            // Prefer the right of the cursor; flip left if it would overflow the right edge (never covers the row).
            float tx = mouse.x + gap;
            if (tx + sz.x > Screen.width - 4f) tx = mouse.x - gap - sz.x;
            tx = Mathf.Clamp(tx, 4f, Screen.width - sz.x - 4f);
            float ty = Mathf.Clamp(mouse.y - sz.y * 0.5f, 4f, Screen.height - sz.y - 4f);
            var prev = GUI.color; GUI.color = new Color(0.05f, 0.08f, 0.12f, 0.97f);
            GUI.Box(new Rect(tx, ty, sz.x, sz.y), GUIContent.none);
            GUI.color = prev;
            GUI.Label(new Rect(tx + 9f, ty + 7f, sz.x - 18f, sz.y - 14f), content, style);
        }

        void OnGUI()
        {
            if (!show) return;
            EnsureStyles();
            var prev = GUI.color; GUI.color = new Color(0.03f, 0.05f, 0.07f, 0.97f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture); GUI.color = prev;

            float x = Pad, y = Pad, w = Screen.width - Pad * 2f;
            // Header and tab bar are CachedText -- zero per-frame $"..." (FIX 1).
            // Header rebuilds on epoch edge (RebuildHeaderCache in LateUpdate).
            // Tab bar rebuilds only when tab changes (RebuildTabBarCache called here, no-op if unchanged).
            RebuildTabBarCache(tab);
            // Header + tab-bar band heights are measured from the (now larger) style fonts so the grid below
            // never overlaps them. gridTop is the single source of truth for where charts/tables begin.
            headerH = head.fontSize + 8f;
            tabBarH = body.fontSize + 8f;
            GUI.Label(new Rect(x, y, w, headerH), cachedHeader.Content, head);
            y += headerH + SectionGap;
            GUI.Label(new Rect(x, y, w, tabBarH), cachedTabBar.Content, body);
            y += tabBarH + SectionGap;
            gridTop = y;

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
                case 8: DrawMobility(x, y, w); break;
            }
        }

        // EnsureStyles: raise the base font and line spacing so nothing is cramped (LEGIBILITY OVERHAUL).
        // body ~ Screen.height/38 clamped 16..34 (was /48 clamped 14..28). small/lbl stay close to body so
        // table rows, log lines, radiation rows and graph labels all read clearly. richWordWrap off (single-line rows).
        void EnsureStyles()
        {
            int fs = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 38f), 16, 34);
            if (body != null && body.fontSize == fs) return;
            body = new GUIStyle(GUI.skin.label) { fontSize = fs, richText = true }; body.normal.textColor = Color.white;
            head = new GUIStyle(body) { fontStyle = FontStyle.Bold, fontSize = fs + 10 };
            small = new GUIStyle(body) { fontSize = Mathf.Max(14, fs - 2) };
            lbl = new GUIStyle(body) { fontSize = Mathf.Max(14, fs - 1) };
        }

        // RowHeight: shared, generous row pitch for tables / lists / radiation rows so lines are NOT smushed.
        // Used by every tab's row loops + the log so spacing is consistent across the screen.
        float RowHeight => small.fontSize + 12f;

        // ChartRowHeight: height of ONE chart row when the grid has `rowCount` rows. Sized from the ACTUAL
        // available area (gridTop..bottom) -> charts grow to fill; NO hard cap (removes the old Min(220,...)).
        float ChartRowHeight(int rowCount)
        {
            float avail = Screen.height - gridTop - BottomPad;
            return Mathf.Max((avail - RowGap * (rowCount - 1)) / Mathf.Max(rowCount, 1), 80f);
        }

        // GraphRect: a cell in a `cols`×`rowCount` grid that FILLS the page width and the available height.
        // Width = full (w) split into `cols` columns (ColGap between); height = ChartRowHeight(rowCount).
        Rect GraphRect(float x, float y, float w, int col, int cols, int row, int rowCount)
        {
            float gh = ChartRowHeight(rowCount);
            float gw = (w - ColGap * (cols - 1)) / cols;
            return new Rect(x + col * (gw + ColGap), y + row * (gh + RowGap), gw, gh);
        }

        // Two-column helpers (used by the right-hand text panels: morph map, traits-now, econ readout, radiation).
        float ColW(float w)              => (w - ColGap) / 2f;          // width of one of two equal columns
        float RightColX(float x, float w) => x + ColW(w) + ColGap;      // x of the right column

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
            // 2 cols × 3 rows: row0 totals/niche, row1 vitals/cause, row2 avg-lifespan / lifespan histogram.
            DrawGraphHover(GraphRect(x, y, w, 0, 2, 0, 3), txPop,   "total population",                                                                                          0,  (sPop, "pop"));
            DrawGraphHover(GraphRect(x, y, w, 1, 2, 0, 3), txNiche, "<color=#8cffa6>drifters</color> / <color=#ff9e4d>rifters</color> / <color=#d2d8e2>snow-eaters</color>",     1,  (sDrift, "drift"), (sRift, "rift"), (sSnow, "snow"));
            DrawGraphHover(GraphRect(x, y, w, 0, 2, 1, 3), txVital, "<color=#8cffa6>births</color> / <color=#ff8080>deaths</color> per 0.5s",                                    2,  (sBirthRate, "born"), (sDeathRate, "died"));
            DrawGraphHover(GraphRect(x, y, w, 1, 2, 1, 3), txCause, "deaths by cause — <color=#cccc66>starve</color> / <color=#ff9e4d>predation</color> / <color=#99b3ff>pressure</color> / <color=#c9a0ff>old age</color>", 3, (sStarve, "starve"), (sPred, "pred"), (sPress, "press"), (sSenesce, "age"));
            // Row 2: avg lifespan trend + lifespan histogram (both were wired but never drawn).
            DrawGraphHover(GraphRect(x, y, w, 0, 2, 2, 3), txLife, "average lifespan (s)", 4, (sLife, "lifespan"));
            DrawLifeHistogram(GraphRect(x, y, w, 1, 2, 2, 3));
        }

        // Lifespan histogram: bar diagram of colony.LifeHistogram (12 buckets, 5s each, last = 55s+).
        // Zero per-frame $"..." -- bucket labels are static; only the F0 counts format (small, bounded).
        void DrawLifeHistogram(Rect r)
        {
            GUI.Label(new Rect(r.x, r.y, r.width, lbl.fontSize + 4f), "lifespan histogram <color=#67727f>(age at death, 5s buckets)</color>", lbl);
            float topY = r.y + lbl.fontSize + 6f;
            float plotH = r.height - lbl.fontSize - 6f;
            var hist = colony != null ? colony.LifeHistogram : null;
            if (hist == null || hist.Length == 0 || plotH < 16f) return;
            int n = hist.Length;
            int maxC = 1; for (int i = 0; i < n; i++) if (hist[i] > maxC) maxC = hist[i];
            float slot = r.width / n;
            float barW = Mathf.Max(slot - 4f, 2f);
            float labelBand = lbl.fontSize + 2f;          // reserve a strip at the bottom for the bucket axis labels
            float barMaxH = Mathf.Max(plotH - labelBand, 8f);
            var prevC = GUI.color;
            for (int i = 0; i < n; i++)
            {
                float h = barMaxH * ((float)hist[i] / maxC);
                float bx = r.x + i * slot + 2f;
                float by = topY + (barMaxH - h);
                GUI.color = new Color(0.55f, 0.75f, 1f, 0.85f);
                GUI.DrawTexture(new Rect(bx, by, barW, Mathf.Max(h, 1f)), Texture2D.whiteTexture);
            }
            GUI.color = prevC;
            // Axis labels: 0, mid, 55s+ (static strings -> no per-frame alloc).
            float axisY = topY + barMaxH + 1f;
            GUI.Label(new Rect(r.x, axisY, slot * 3f, labelBand), "<color=#67727f>0s</color>", small);
            GUI.Label(new Rect(r.x + slot * (n - 3), axisY, slot * 3f, labelBand), "<color=#67727f>55s+</color>", small);
        }

        // MORPHOLOGY tab (Task 2.5; legibility + per-guild):
        // Toggle bar: overall / drifters / rifters / snow-eaters -> drives the morph series + the morph map.
        // Row0: body trends (mass/bulk/mouth) + form trends (parts/area/segSurf)
        // Row1col0: REAL evolved-density trend with a neutral-buoyancy reference line on the SAME densMax scale.
        // Row1col1: morph->function map (CachedText: morphVal + coefficient formula + lo/hi bars).
        void DrawMorphology(float x, float y, float w)
        {
            EnsureStyles();

            // -- Per-guild toggle bar (overall/drift/rift/snow). Drives series + map; rebuilds the map on change. --
            float togH = RowHeight;
            float tx = x;
            for (int gi = 0; gi < GuildNames.Length; gi++)
            {
                var c = new GUIContent(activeGuild == gi ? "<b><color=#9fe0ff>" + GuildNames[gi] + "</color></b>" : "<color=#9aa6b2>" + GuildNames[gi] + "</color>");
                float bw = body.CalcSize(c).x + 22f;
                if (GUI.Button(new Rect(tx, gridTop, bw, togH), c, small)) activeGuild = gi;
                tx += bw + 8f;
            }
            float gy = gridTop + togH + 10f;   // grid starts below the toggle bar
            float savedGridTop = gridTop; gridTop = gy;   // shift the grid down for THIS tab's chart sizing

            // Row 0
            DrawGraphHover(GraphRect(x, gy, w, 0, 2, 0, 2), txMorphBody, "body — <color=#99ccff>mass</color> / <color=#ffcc66>bulk</color> / <color=#80ff99>mouth</color>", 10, (sMorphMass, "mass"), (sMorphBulk, "bulk"), (sMorphMouth, "mouth"));
            DrawGraphHover(GraphRect(x, gy, w, 1, 2, 0, 2), txMorphForm, "form — <color=#e5b3ff>parts</color> / <color=#80e5e5>area</color> / <color=#ffe580>seg/surf</color>",  11, (sMorphParts, "parts"), (sMorphArea, "area"), (sMorphSegSurf, "seg/surf"));

            // Row 1 col 0: density graph + reference line at neutralDensity (shared densMax scale)
            var densRect = GraphRect(x, gy, w, 0, 2, 1, 2);
            DrawGraphHover(densRect, txMorphDensity, "density <color=#67727f>(real evolved)</color>", 12, (sMorphDensity, "density"));
            if (colony != null && sMorphDensity.cnt > 0)
            {
                float nd = colony.neutralDensity;
                float densMax = MorphDensMax();   // SAME scale the texture is rendered with
                float refFrac = Mathf.Clamp01(nd / densMax);
                float texY = densRect.y + lbl.fontSize + 6f;
                float texH = densRect.height - lbl.fontSize - 6f;
                float lineY = texY + texH * (1f - refFrac);
                var prevColor = GUI.color;
                GUI.color = new Color(0.4f, 0.8f, 1f, 0.7f);
                GUI.DrawTexture(new Rect(densRect.x, lineY, densRect.width, 2f), Texture2D.whiteTexture);
                GUI.color = prevColor;
                GUI.Label(new Rect(densRect.x + 6f, lineY - lbl.fontSize - 2f, 180f, lbl.fontSize + 4f),
                    cachedNeutralDensity.Content, lbl);
            }

            // Row 1 col 1: morph->function map (CachedText) + per-row lo/hi bars (drawn from morphRowData).
            float mapX = RightColX(x, w);
            float mapW = ColW(w);
            float mapY = gy + ChartRowHeight(2) + RowGap;
            float mapH = Screen.height - mapY - BottomPad;
            GUI.Label(new Rect(mapX, mapY, mapW, mapH), cachedMorphMap.Content, small);
            DrawMorphLoHiBars(mapX, mapY, mapW, mapH);

            gridTop = savedGridTop;   // restore for any later same-frame readers
        }

        // Draw a lo..hi reference bar with a marker at funcVal for each morph row, down the right edge of the
        // map column. Zero string work (values captured in morphRowData on the epoch the map was built).
        void DrawMorphLoHiBars(float mapX, float mapY, float mapW, float mapH)
        {
            if (morphRowCount <= 0) return;
            float titleH = small.fontSize + 6f;
            float rowsTop = mapY + titleH;
            float perRow = (mapH - titleH) / morphRowCount;   // each row = 3 text lines in the map
            float barW = Mathf.Min(140f, mapW * 0.4f);
            float barX = mapX + mapW - barW - 4f;
            float barH = Mathf.Max(6f, small.fontSize * 0.5f);
            var prevC = GUI.color;
            for (int i = 0; i < morphRowCount; i++)
            {
                var d = morphRowData[i];
                float cy = rowsTop + i * perRow + perRow * 0.5f - barH * 0.5f;
                // track
                GUI.color = new Color(0.25f, 0.3f, 0.36f, 0.8f);
                GUI.DrawTexture(new Rect(barX, cy, barW, barH), Texture2D.whiteTexture);
                // marker
                float span = Mathf.Max(d.hi - d.lo, 1e-3f);
                float f = Mathf.Clamp01((d.val - d.lo) / span);
                GUI.color = new Color(0.55f, 0.85f, 1f, 0.95f);
                GUI.DrawTexture(new Rect(barX + f * (barW - 3f), cy - 2f, 3f, barH + 4f), Texture2D.whiteTexture);
            }
            GUI.color = prevC;
        }

        // TRAITS tab: the FULL sensory + survival kit. 2 cols × 2 chart rows fill the upper space; the extended
        // "now" block (carnivory + body + the dark senses) spans the bottom strip. Duplicate body graph dropped
        // (that lives in MORPHOLOGY). graphIds kept distinct (20-23) for the hover-bubble cache.
        void DrawTraits(float x, float y, float w)
        {
            // 3 grid rows: row0/row1 are charts; row2 is the now-block strip.
            DrawGraphHover(GraphRect(x, y, w, 0, 2, 0, 3), txCarn,   "adaptations — <color=#ff8066>carnivory</color> / <color=#ffb380>crack</color> / <color=#b3ff99>detox</color>", 20, (sCarn, "carn"), (sJaws, "crack"), (sDetox, "detox"));   // 3 evolving 0-1 traits on their own scale (investment SUM removed -- it ran ~1.8 and squished these flat; the sum stays in the now-block)
            DrawGraphHover(GraphRect(x, y, w, 1, 2, 0, 3), txTrophy, "vision/trophy — <color=#b3e6ff>eye</color> / <color=#fff080>photo</color> / <color=#99ffb3>chemo</color>", 21, (sEye, "eye"), (sPhoto, "photo"), (sChemo, "chemo"));
            DrawGraphHover(GraphRect(x, y, w, 0, 2, 1, 3), txDark,   "dark senses — <color=#cc99ff>smell</color> / <color=#80d9e6>lateral</color> / <color=#ffd966>electro</color> / <color=#99b3d9>baro</color>", 22, (sSmell, "smell"), (sLateral, "lateral"), (sElectro, "electro"), (sBaro, "baro"));
            DrawGraphHover(GraphRect(x, y, w, 1, 2, 1, 3), txEnv,    "survival — <color=#8cb3ff>pressure</color> / <color=#99b3d9>baro</color>", 23, (sPressTrait, "press"), (sBaro, "baro"));   // detox moved to the adaptations graph; depth-survival pair here

            // now: block reads from cachedTraitsNow (zero per-frame $"...", H3). Full-width bottom strip.
            float nowY = gridTop + (ChartRowHeight(3) + RowGap) * 2f;
            GUI.Label(new Rect(x, nowY, w, Screen.height - nowY - BottomPad), cachedTraitsNow.Content, body);
        }

        // RADIATION tab: rows drawn from CachedText (rebuilt on epoch edge, NOT per-frame).
        // DetailTip on animal hover: keyed on genus+species name, NOT row index (H2).
        // ≤1 CalcSize per frame (DrawTip called at most once after the loop).
        void DrawRadiation(float x, float y, float w, Vector2 mouse)
        {
            float colW = ColW(w), rh = RowHeight;
            float rightX = RightColX(x, w);
            float headH = body.fontSize + 6f;
            GUI.Label(new Rect(x, y, colW, headH), "<b>ANIMALS</b>  <color=#67727f>(scroll · click to fly · hover for detail)</color>", body);
            GUI.Label(new Rect(rightX, y, colW, headH), "<b><color=#9be7a0>PLANTS</color></b>  <color=#67727f>(scroll · click to fly · hover for detail)</color>", body);
            float listTop = y + headH + SectionGap;
            float viewH   = Screen.height - listTop - BottomPad;   // both columns fill the available height

            var cen  = colony.CensusCached;
            var pCen = colony.PlantCensusCached;

            // Hover targets resolved inside the scroll views (tips drawn after, in screen space, <=1 CalcSize each).
            Life.OceanColony.Species hoveredSpecies = null;
            Life.OceanColony.PlantSpecies hoveredPlant = null;

            // --- Animals column: scroll-virtualized (same first/last culling as DrawLog) ---
            if (cen != null && cen.Count > 0)
            {
                int n = cen.Count;
                var viewRect = new Rect(x, listTop, colW, viewH);
                var contentRect = new Rect(0, 0, colW - 16f, Mathf.Max(n * rh, viewH));
                radAnimalScroll = GUI.BeginScrollView(viewRect, radAnimalScroll, contentRect);
                int first = Mathf.Max(0, Mathf.FloorToInt(radAnimalScroll.y / rh));
                int last  = Mathf.Min(n, first + Mathf.CeilToInt(viewH / rh) + 1);
                for (int i = first; i < last; i++)
                {
                    var s = cen[i];
                    string key = s.genus + " " + s.species;
                    var rowRect = new Rect(0f, i * rh, contentRect.width, rh);
                    // Hover test in content space: shift the screen mouse by view origin - scroll offset.
                    var localMouse = new Vector2(mouse.x - x + radAnimalScroll.x, mouse.y - listTop + radAnimalScroll.y);
                    if (rowRect.Contains(localMouse)) hoveredSpecies = s;
                    GUIContent rowContent = radAnimalRows.TryGetValue(key, out var ct) ? ct.Content : new GUIContent(key);
                    if (GUI.Button(rowRect, rowContent, small) && colony != null)
                    {
                        GUI.EndScrollView();
                        colony.WarpToSpecies(s.genus, s.plan); ToggleShow(); return;
                    }
                }
                GUI.EndScrollView();
            }

            // --- Plants column: scroll-virtualized + plant-row hover (mirrors the animal column) ---
            if (pCen != null && pCen.Count > 0)
            {
                int n = pCen.Count;
                var viewRect = new Rect(rightX, listTop, colW, viewH);
                var contentRect = new Rect(0, 0, colW - 16f, Mathf.Max(n * rh, viewH));
                radPlantScroll = GUI.BeginScrollView(viewRect, radPlantScroll, contentRect);
                int first = Mathf.Max(0, Mathf.FloorToInt(radPlantScroll.y / rh));
                int last  = Mathf.Min(n, first + Mathf.CeilToInt(viewH / rh) + 1);
                for (int i = first; i < last; i++)
                {
                    var p = pCen[i];
                    var rowRect = new Rect(0f, i * rh, contentRect.width, rh);
                    var localMouse = new Vector2(mouse.x - rightX + radPlantScroll.x, mouse.y - listTop + radPlantScroll.y);
                    if (rowRect.Contains(localMouse)) hoveredPlant = p;
                    GUIContent rowContent = radPlantRows.TryGetValue(p.name, out var ct) ? ct.Content : new GUIContent(p.name);
                    if (GUI.Button(rowRect, rowContent, small) && colony != null)
                    {
                        GUI.EndScrollView();
                        colony.WarpToPlant(p.name); ToggleShow(); return;
                    }
                }
                GUI.EndScrollView();
            }

            // DetailTips: drawn ONCE after the scroll views, in SCREEN space, so they sit beside the cursor and
            // never under the scroll clip. At most one of each builds a CachedText this frame (<=1 CalcSize each).
            if (hoveredSpecies != null)
            {
                BuildAnimalDetailTip(hoveredSpecies, lastEpoch);
                DrawTip(mouse, radDetailTip.Content, small);
            }
            else if (hoveredPlant != null)
            {
                BuildPlantDetailTip(hoveredPlant, lastEpoch);
                DrawTip(mouse, plantDetailTip.Content, small);
            }
        }

        // ECONOMY tab (slimmed, Task 5.4): producers graph (plankton/snow/vent) + supply-vs-demand readout.
        // Plant defense graphs moved to the PLANTS tab. CapRatios validate Area-1 (~1.0 at equilibrium).
        void DrawEconomy(float x, float y, float w)
        {
            EnsureStyles();
            // Left: producer biomass trend graph (plankton / snow / vent) -- one tall chart filling the column.
            DrawGraphHover(GraphRect(x, y, w, 0, 2, 0, 1), txProd,
                "producers — <color=#80e68c>plankton</color> / <color=#d2d8e2>snow</color> / <color=#ffb366>vent</color>",
                30, (sPlk, "plankton"), (sSnowD, "snow"), (sVentBio, "vent"));

            // Right: supply-vs-demand + [CAP] ratios readout (CachedText, zero per-frame $"...")
            float readoutX = RightColX(x, w);
            GUI.Label(new Rect(readoutX, y, ColW(w), Screen.height - y - BottomPad), cachedEconReadout.Content, small);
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
            float rowH = RowHeight;   // shared generous row pitch (was a cramped fixed 22px) -- lines no longer smushed
            float viewH = Screen.height - y - BottomPad;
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
                    // Clickable row: warp to linked entity. Match RADIATION/OUTLIERS -- close on a successful warp;
                    // WarpToId returns false if the entity is dead (no-op, stay open).
                    if (GUI.Button(rowRect, entry.disp, small))
                    {
                        if (colony.WarpToId(entry.linkId)) { GUI.EndScrollView(); ToggleShow(); return; }
                    }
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
                sb.Append("  <color=#67727f>→ fly</color>");
                cachedOutlierRows[k].End();

                // Species extreme (max of matching avg* across CensusCached) -- its OWN clickable button row.
                // We capture spGenus/spPlan into per-row fields so DrawOutliers can warp via WarpToSpecies.
                if (cachedOutlierSpRows[k] == null) cachedOutlierSpRows[k] = new CachedText();
                var spb = cachedOutlierSpRows[k].Begin(epoch);
                outlierSpPlan[k] = -1; outlierSpGenus[k] = null;
                if (cen != null && cen.Count > 0)
                {
                    float spExtreme = float.MinValue;
                    string spName = null; string spGenus = null; int spPlan = -1;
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
                        if (sv > spExtreme) { spExtreme = sv; spName = s.genus + " " + s.species; spGenus = s.genus; spPlan = s.plan; }
                    }
                    if (spName != null)
                    {
                        outlierSpGenus[k] = spGenus; outlierSpPlan[k] = spPlan;
                        spb.Append("<color=#67727f>   sp.max "); spb.Append(spExtreme.ToString("F2")); spb.Append(" (");
                        spb.Append(spName); spb.Append(")  → fly species</color>");
                    }
                }
                cachedOutlierSpRows[k].End();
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
                // FIX sticky dead-row bug: a freshly-recorded living record (snap.alive) must clear the lazy
                // dead flag, otherwise a new record in this slot stays permanently greyed after a prior death.
                if (sn.alive) notableRowDead[k] = false;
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
                    sb.Append(",  "); sb.Append(rec.why);
                    // Surface when the record was set (recordedAt is a Time.time stamp; show as @Ns -- the
                    // world-day rate is variable (fast-mode), so a raw seconds stamp is the accurate readout).
                    sb.Append("  @"); sb.Append(rec.recordedAt.ToString("F0")); sb.Append("s");
                    sb.Append("</color>");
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

            float colW = ColW(w);
            float rightX = RightColX(x, w);
            float rh = RowHeight;

            // -- Headers --
            GUI.Label(new Rect(x, y, colW, body.fontSize + 6f), "<b>OUTLIERS</b>  <color=#67727f>live-population extremes (click to fly)</color>", body);
            GUI.Label(new Rect(rightX, y, colW, body.fontSize + 6f), "<b>HALL OF FAME</b>  <color=#67727f>all-time records</color>", body);
            float ay = y + body.fontSize + SectionGap;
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
                            // WarpToId returns false if creature died since the scan -> just close (Outliers refresh next scan).
                            if (colony.WarpToId(sn.id)) ToggleShow();
                        }
                        ay += rh;
                        // Species-extreme sub-row: now its OWN clickable button -> WarpToSpecies(genus, plan) + close.
                        if (outlierSpPlan[k] >= 0 && cachedOutlierSpRows[k] != null && ay <= Screen.height - 40f)
                        {
                            if (GUI.Button(new Rect(x, ay, colW, rh), cachedOutlierSpRows[k].Content, small))
                            {
                                if (colony.WarpToSpecies(outlierSpGenus[k], outlierSpPlan[k])) ToggleShow();
                            }
                            ay += rh;
                        }
                    }
                    else
                    {
                        GUI.Label(rowRect, "<color=#67727f>—</color>", small);
                        ay += rh;
                    }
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
                    var rowRect = new Rect(rightX, ry, colW, rh);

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
            var mouse = _mouse;
            float colW = ColW(w);
            float rightX = RightColX(x, w);
            float gh = ChartRowHeight(2);   // top charts take one of two grid rows; tables fill the second.

            // Row 0 left: plant trait trend graph
            DrawGraphHover(GraphRect(x, y, w, 0, 2, 0, 2), txPlantTraits,
                "<color=#fff080>harvest</color> / <color=#99b3bf>tough</color> / <color=#b866c7>toxic</color> / <color=#80e68c>struct</color> / <color=#e8b266>growth</color> / <color=#73c7ff>disperse</color>   <color=#67727f>(evolved traits — depth-light is in the band bars →)</color>",
                40, (sPlantLight, "harvest"), (sPlantTough, "tough"), (sPlantToxic, "toxic"),
                    (sPlantStruct, "struct"), (sPlantGrowth, "growth"), (sPlantDisperse, "disperse"));

            // Row 0 right: band-breakdown bars from PlantBands[]
            DrawBandBreakdown(GraphRect(x, y, w, 1, 2, 0, 2), mouse);

            // Row 1 left: per-genus table (top-N, CachedText rows, hover DetailTip, click WarpToPlant)
            float row1Y = y + gh + RowGap;
            float tableTop = row1Y;
            GUI.Label(new Rect(x, row1Y, colW, body.fontSize + 6f), "<b><color=#9be7a0>PLANTS</color></b>  <color=#67727f>top genera (click to fly)</color>", body);
            row1Y += body.fontSize + SectionGap;
            float rh = RowHeight;

            var pCen = colony.PlantCensusCached;
            Life.OceanColony.PlantSpecies hoveredPlant = null;

            if (pCen != null)
            {
                int shown = 0;
                foreach (var p in pCen)
                {
                    if (shown >= PlantTopN) break;
                    if (row1Y > Screen.height - BottomPad) break;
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
            DrawDepthProfile(rightX, tableTop, colW, Screen.height - tableTop - BottomPad);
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
            GUI.Label(new Rect(r.x, r.y, r.width, small.fontSize + 4f), "<b>band breakdown</b>  <color=#67727f>biomass share (hover for detail)</color>", small);
            float startY = r.y + small.fontSize + 6f;
            float availH = r.height - small.fontSize - 6f;
            float bh = bands.Length > 0 ? availH / bands.Length - 4f : 40f;
            bh = Mathf.Max(bh, 14f);
            int hoveredBand = -1;
            for (int bi = 0; bi < bands.Length; bi++)
            {
                var b2 = bands[bi];
                float rowY = startY + bi * (bh + 4f);
                if (rowY + bh > r.y + r.height) break;

                // Per-band hover: capture the band whose full row rect contains the cursor.
                if (new Rect(r.x, rowY, r.width, bh).Contains(mouse)) hoveredBand = bi;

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

            // Per-band hover tip: drawn ONCE after the loop (<=1 CalcSize/frame; CachedText keyed on band index).
            if (hoveredBand >= 0 && hoveredBand < bands.Length)
            {
                BuildBandTip(bands[hoveredBand], hoveredBand, lastEpoch);
                DrawTip(mouse, plantBandTip.Content, small);
            }
        }

        // Build the per-band detail tip CachedText (biomass / frac / light / tough / toxic). Keyed on band index;
        // rebuilds only when the hovered band OR the epoch changes (zero per-frame $"...").
        void BuildBandTip(PlanktonField.BandStats b2, int band, int epoch)
        {
            int stamp = epoch ^ ((band + 1) * 131);
            if (!plantBandTip.Dirty(stamp) && plantBandHoverBuilt == band) return;
            plantBandHoverBuilt = band;
            var sb = plantBandTip.Begin(stamp);
            sb.Append("<b>"); sb.Append(colony != null ? colony.PlanktonBandName(band) : "band");
            sb.Append("  "); sb.Append(b2.depth.ToString("F0")); sb.AppendLine("m</b>");
            sb.Append("biomass "); sb.Append(b2.biomass.ToString("F2"));
            sb.Append("  share "); sb.Append((b2.frac * 100f).ToString("F0")); sb.AppendLine("%");
            sb.Append("depth-light "); sb.Append(b2.light.ToString("F2"));
            sb.Append("  tough "); sb.Append(b2.tough.ToString("F2"));
            sb.Append("  toxic "); sb.Append(b2.toxic.ToString("F2"));
            plantBandTip.End();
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

        // --- MOBILITY tab (tab 8) ---
        // Text/table only — no chart textures; no case needed in RenderActiveTab.
        // Reads colony.Trophy (TrophyStats snapshot populated each [TROPHY] census window).
        void DrawMobility(float x, float y, float w)
        {
            if (colony == null) { GUI.Label(new Rect(x, y, w, RowHeight), "<color=#67727f>no colony</color>", small); return; }
            EnsureStyles();

            var t = colony.Trophy;
            if (t.trans == null)
            {
                GUI.Label(new Rect(x, y, w, RowHeight * 2f), "<color=#67727f>warming up — waiting for first [TROPHY] census window…</color>", small);
                return;
            }

            float rh = RowHeight;
            float cy = y;   // cursor y

            // ── SECTION: header ──────────────────────────────────────────────
            GUI.Label(new Rect(x, cy, w, head.fontSize + 6f), "<b>TROPHIC MOBILITY</b>", head);
            cy += head.fontSize + 10f;
            GUI.Label(new Rect(x, cy, w, rh), "<color=#67727f>Are lineages switching food types?  (snapshot from last 8-second census window)</color>", small);
            cy += rh + 4f;

            // ── SECTION: who eats what ────────────────────────────────────────
            GUI.Label(new Rect(x, cy, w, rh), "<b>WHO EATS WHAT</b>  <color=#67727f>(realized diet)</color>  vs  <b>BORN AS</b>  <color=#67727f>(genetic tribe)</color>", small);
            cy += rh;

            // Column header
            string col1 = "                          realized    born-as";
            GUI.Label(new Rect(x, cy, w, rh), "<color=#67727f>" + col1 + "</color>", small);
            cy += rh;

            // drifters (photo)
            GUI.Label(new Rect(x, cy, w, rh),
                $"  <color=#ffe87a>drifters</color>  (photo-trophy)       <b>{t.dietPhoto,5}</b>       {t.traitPhoto,5}", small);
            cy += rh;

            // rifters (chemo / vent)
            GUI.Label(new Rect(x, cy, w, rh),
                $"  <color=#ffb366>rifters</color>   (chemo-trophy)       <b>{t.dietChemo,5}</b>       {t.traitChemo,5}", small);
            cy += rh;

            // snow (detritus)
            GUI.Label(new Rect(x, cy, w, rh),
                $"  <color=#c8d4e8>snow</color>      (detritus-trophy)    <b>{t.dietSnow,5}</b>       {t.traitSnow,5}", small);
            cy += rh;

            // in-transit count
            GUI.Label(new Rect(x, cy, w, rh),
                $"  <color=#9fe0ff>in transit</color>  (eating off-trait):  <b>{t.inTransit}</b>", small);
            cy += rh + 6f;

            // ── SECTION: diet mix fractions ──────────────────────────────────
            GUI.Label(new Rect(x, cy, w, rh), "<b>POPULATION DIET MIX</b>  <color=#67727f>(fraction of total intake by source)</color>", small);
            cy += rh;
            GUI.Label(new Rect(x, cy, w, rh),
                $"  <color=#ffe87a>photo</color> {t.mixPhoto:P0}  " +
                $"<color=#80cce6>deep-microbe</color> {t.mixDeep:P0}  " +
                $"<color=#ffb366>vent</color> {t.mixChemo:P0}  " +
                $"<color=#c8d4e8>snow</color> {t.mixSnow:P0}  " +
                $"<color=#ff8080>hunting</color> {t.mixHunt:P0}", small);
            cy += rh;
            GUI.Label(new Rect(x, cy, w, rh),
                $"  guild purity  <b>{t.purity:F2}</b>  <color=#67727f>(1.0 = pure specialists; lower = broader generalists)</color>", small);
            cy += rh + 6f;

            // ── SECTION: transition matrix ───────────────────────────────────
            GUI.Label(new Rect(x, cy, w, rh), "<b>TRANSITIONS THIS WINDOW</b>  <color=#67727f>(parent trophy → child trophy; off-diagonal = lineage crossing food types)</color>", small);
            cy += rh;
            GUI.Label(new Rect(x, cy, w, rh), "<color=#67727f>                  → photo     → chemo    → detritus</color>", small);
            cy += rh;

            int t00 = t.trans[0], t01 = t.trans[1], t02 = t.trans[2];
            int t10 = t.trans[3], t11 = t.trans[4], t12 = t.trans[5];
            int t20 = t.trans[6], t21 = t.trans[7], t22 = t.trans[8];

            GUI.Label(new Rect(x, cy, w, rh),
                $"  <color=#ffe87a>photo  →</color>   {t00,6}      {t01,6}      {t02,6}", small);
            cy += rh;
            GUI.Label(new Rect(x, cy, w, rh),
                $"  <color=#ffb366>chemo  →</color>   {t10,6}      {t11,6}      {t12,6}", small);
            cy += rh;
            GUI.Label(new Rect(x, cy, w, rh),
                $"  <color=#c8d4e8>detritus→</color>  {t20,6}      {t21,6}      {t22,6}", small);
            cy += rh + 4f;

            // ── HEADLINE: crossings ──────────────────────────────────────────
            string pctStr = t.births > 0
                ? $"{(t.switches * 100f / t.births):F0}%"
                : "—";
            GUI.Label(new Rect(x, cy, w, rh),
                $"  crossings:  <b><color=#9fe0ff>{t.switches}</color></b>  of  {t.births}  births  <b>({pctStr})</b>" +
                "  <color=#67727f>← headline: is there mobility?</color>", small);
        }

        // Rebuild ECONOMY readout CachedText (supply-vs-demand + CapRatios). Called on epoch edge.
        void RebuildEconReadout(int epoch)
        {
            if (colony == null) return;
            if (!cachedEconReadout.Dirty(epoch)) return;
            var sb = cachedEconReadout.Begin(epoch);
            var snap = colony.Snap;

            // Producer biomass (the SUPPLY side). Sum the three sources so the readout tells a carrying-capacity
            // STORY rather than three disconnected numbers: total biomass B feeds the consumer pop N.
            float plk = colony.PlanktonDensity, snow = colony.SnowDensity, vent = colony.VentBiomass;
            float totalBio = plk + snow + vent;
            sb.Append("<b>producer biomass (supply)</b>\n");
            sb.Append("plankton "); sb.Append(plk.ToString("F3"));
            sb.Append("  snow ");   sb.Append(snow.ToString("F3"));
            sb.Append("  vent ");   sb.Append(vent.ToString("F3")); sb.AppendLine();
            sb.Append("<b>total biomass </b>"); sb.Append(totalBio.ToString("F3")); sb.AppendLine();
            sb.AppendLine();

            // Supply-vs-demand STORY: consumers per unit producer biomass = the carrying-capacity pressure.
            // High ratio -> many mouths chasing little biomass (overgrazed / above K); low -> biomass to spare.
            sb.AppendLine("<b>supply vs demand</b>");
            sb.Append("consumers pop "); sb.Append(snap.pop);
            sb.Append("  vs biomass "); sb.Append(totalBio.ToString("F3")); sb.AppendLine();
            sb.Append("  <color=#9fe0ff>load = pop / biomass = ");
            if (totalBio > 1e-4f) { sb.Append((snap.pop / totalBio).ToString("F1")); sb.Append(" mouths / unit biomass"); }
            else sb.Append("—");
            sb.AppendLine("</color>");
            sb.Append("<color=#67727f>guilds: drift "); sb.Append(snap.drifters);
            sb.Append("  rift "); sb.Append(snap.rifters);
            sb.Append("  snow "); sb.Append(snap.detritivores); sb.AppendLine("</color>");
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
    }
}
