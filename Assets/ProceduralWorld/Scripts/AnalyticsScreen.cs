using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using static ProceduralWorld.Life.TraitSchema;

namespace ProceduralWorld
{
    // F3: a full-screen, live analytics view. Reacts to OceanColony.AnalyticsEpoch (0.5s colony clock)
    // via LateUpdate instead of maintaining its own timer -- single sample clock (M5).
    // 13 tabs: POPULATION · MORPHOLOGY · TRAITS · PLANTS · RADIATION · OUTLIERS · ECONOMY · LOG · MOBILITY · TUNE · VIRUS · SPECIATION · SPATIAL
    public class AnalyticsScreen : MonoBehaviour
    {
        bool show;
        public bool Showing => show;   // read by the Minimap so it hides itself while the analytics view is open
        int tab;
        // Builder-first (2026-07-04): DASHBOARD is the default landing view. The former founding-tribe / trait
        // time-series tabs are retired (the plot builder reproduces them as custom plots); the views the builder
        // CANNOT reproduce are kept -- SPATIAL (per-cell heatmaps), SPECIATION (lineage churn), VIRUS -- plus LOG + TUNE.
        static readonly string[] tabNames = { "DASHBOARD", "SPATIAL", "SPECIATION", "VIRUS", "LOG", "TUNE" };

        Life.OceanColony colony; Atmosphere atmo; FirstPersonController fpc; bool cursorWasLocked;
        int lastEpoch = -1;
        GUIStyle head, body, small, lbl, tiny, tabBtn;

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
        Graph.Series sPop, sDrift, sRift, sSnow, sBirthRate, sDeathRate, sStarve, sPred, sPress, sSenesce, sLysis;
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

        // --- Lifespan histogram hover state (per-bucket tooltip, POPULATION tab row 2 right) ---
        // Stores the last hovered bucket index so we rebuild the tip string only on bucket change (no per-frame alloc).
        int _lifeHistHoverBucket = -1;
        readonly GUIContent _lifeHistTipContent = new GUIContent();
        readonly System.Text.StringBuilder _lifeHistTipSb = new System.Text.StringBuilder();

        // --- Radiation tab ---
        System.Collections.Generic.List<Life.Species> census;
        System.Collections.Generic.List<Life.PlantSpecies> plantCensus;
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
        // Carrying-capacity drift: per-guild intake/metabolism ratios (D/R/S), pushed on AnalyticsEpoch edge.
        // graphId 70. Fixed vmax 2f so the 1.0 "at K" line sits mid-chart; drift is visible above and below.
        Graph.Series sCapD, sCapR, sCapS; Texture2D txCap; Color32[] pxCap;

        // --- Population births-by-guild chart (task 2) ---
        // Per-guild birth rates (photic/vent/snow, births/sec) pushed on AnalyticsEpoch edge. graphId 71.
        Graph.Series sBirthPhotic, sBirthVent, sBirthSnow; Texture2D txBirthComp; Color32[] pxBirthComp;

        // --- Mobility tab (tab 8) — time-series charts ---
        // Diet-mix stacked-area: photo / vent(chemo) / bacteria(mat) / snow(detritus) / hunt.
        // Sampled on TrophyEpoch edge (every ~8s Log() window, unconditionally — regardless of F3 open).
        Graph.Series sMobPhoto, sMobVent, sMobSnow, sMobHunt, sMobBacteria;
        Texture2D txMobDiet; Color32[] pxMobDiet;
        // Crossings/switch% over time: off-diagonal births as % of total births.
        Graph.Series sMobSwitch;
        Texture2D txMobSwitch; Color32[] pxMobSwitch;
        int lastTrophyEpoch = -1;   // tracks TrophyEpoch to push mobility series on the 8s edge (always-running)

        // --- VIRUS tab (tab 10) — time-series charts ---
        // Pushed on TrophyEpoch edge (same ~8s Log() window as Virus snapshot; no extra epoch needed).
        Graph.Series sVirusLoad, sVirusLysis, sVirusVirulence;
        Texture2D txVirusLoad; Color32[] pxVirusLoad;
        Texture2D txVirusLysis; Color32[] pxVirusLysis;

        // --- SPECIATION tab (tab 11) — time-series charts ---
        // Pushed on TrophyEpoch edge (same ~8s Log() window as [BINS]/[CHURN]).
        Graph.Series sSpeciesClusters, sSpeciesInherit, sSpeciesBuds, sSpeciesExtinct;
        Texture2D txSpeciesCount; Color32[] pxSpeciesCount;
        Texture2D txSpeciesChurn; Color32[] pxSpeciesChurn;

        // --- SPATIAL tab (tab 12) — per-cell heatmaps (crowding + virus load + depth side-view) ---
        // Textures created lazily once N is known; scratch buffers allocated once at that N.
        // Refresh throttled to ~2 Hz using an accumulator updated in DrawSpatial.
        Texture2D heatCrowd, heatVirus;
        Color32[] heatPx;        // N*N scratch; reused for both top-down maps
        float[] _spatialBufCrowd, _spatialBufVirus;  // N*N cell reads; reused across refreshes
        byte[] _coastMask;       // N*N geography (static): 0 = open sea, 1 = land, 2 = coast (sea cell touching land)
        Color32[] _geoBase;      // N*N minimap-palette geography, built once on lazy-alloc (depth-graded ocean + Biome land)
        WorldSampler _geoSampler;   // sampler reference, cached at lazy-alloc time (world is static)
        float _geoWorldSize;        // worldSize, cached at lazy-alloc time
        float _spatialRefreshAcc;   // accumulator in seconds; rebuild textures when >= 0.5s
        // Side-view heatmap: depth (vertical, surface=top) × east-west (horizontal), creature mass.
        // Fixed nx×ndepth dimensions independent of the plankton grid resolution.
        const int SideNX = 128, SideNDepth = 48;
        Texture2D heatSide;
        float[] _spatialBufSide;     // SideNX * SideNDepth scratch for ReadSideView
        Color32[] _sideHeatPx;       // SideNX * SideNDepth pixel scratch; separate from heatPx (different size)

        // --- Log tab (row pitch is the shared legible RowHeight; old fixed LogRowH removed) ---
        Vector2 logScroll;
        // Log filter chips: one toggle per LogKind. Default all enabled. Static so no per-frame alloc.
        // The label array mirrors LogKind enum order: Info=0..Milestone=8.
        static readonly string[] LogKindLabels = { "INFO", "BIRTH", "DEATH", "BLOOM", "CRASH", "EMERGE", "EXTINCT", "RECORD", "MILESTONE" };
        readonly bool[] logKindEnabled = { true, true, true, true, true, true, true, true, true };
        // Pre-allocated GUIContent per chip — avoids per-frame new GUIContent alloc inside DrawLog.
        static readonly GUIContent[] _logChipContent;
        static readonly float[]      _logChipWidths = new float[9];   // measured lazily in EnsureStyles or first DrawLog call
        bool _logChipWidthsDirty = true;   // recompute once after EnsureStyles sets small font

        // --- TUNE tab (tab 9): live dial tuning via reflection ---
        Vector2 tuneScroll;
        bool _tuneBuilt;
        // Cached reflected structure: list of (groupLabel, list of (FieldInfo, displayLabel, minVal, maxVal))
        // Built once on first DrawTune call; never allocated per-frame.
        struct TuneDial { public FieldInfo field; public string label; public float min; public float max; }
        List<(string group, List<TuneDial> dials)> _tuneGroups;
        // Boom-bust sensitive dials: prefixed with ⚠ and tinted warm.
        static readonly HashSet<string> _boomBustFields = new HashSet<string>
        {
            "reproEnergy", "metabolicRate", "grazeRate", "assimGraze", "snowGrazeRate", "assimSnow",
            "predGain", "predLethality", "predConserve", "predKillBoost",
            "densityBrake", "larvalScatter",
            "senesceRate", "virulenceA", "avBurst", "ventEnergy", "ventGrazeRate",
            "pressPenalty", "crushRate", "effUpkeep", "huntBase",
            "formSelectionStrength", "baseGrowth", "growthGain", "lightGain",
            "chemGain", "heteroGain", "seasonAmp"
        };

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
        // Scroll offsets for the two Outliers columns (Task 3).
        Vector2 outlierLeftScroll, outlierRightScroll;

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
        // Tab-click hit-test rects: computed once in EnsureStyles (when font size changes) -- zero per-frame GC.
        // Each tab button rect starts at (Pad, tabBarY) with width = body.CalcSize per static tab name.
        // tabBarY is set in OnGUI each frame (cheap: just Pad + headerH + SectionGap).
        readonly float[]  _tabWidths = new float[tabNames.Length];   // measured x-widths, one per tab
        // Pre-allocated GUIContent[] for tab buttons -- avoids new GUIContent(...) every frame.
        static readonly GUIContent[] _tabContent;
        static AnalyticsScreen()
        {
            _tabContent = new GUIContent[tabNames.Length];
            for (int i = 0; i < _tabContent.Length; i++) _tabContent[i] = new GUIContent();
            _logChipContent = new GUIContent[9];
            for (int i = 0; i < 9; i++) _logChipContent[i] = new GUIContent(LogKindLabels[i]);
        }

        // --- Graph hover bubbles (H1): one CachedText per graphId; stamp = (graphId<<16)|sampleAgo ---
        // Rebuilds only when the integer sample column changes -- no per-mouse-move alloc.
        readonly System.Collections.Generic.Dictionary<int, CachedText> graphHoverBubbles = new();
        Vector2 _mouse;   // captured once per OnGUI call; passed to DrawGraphHover via field (avoids threading mouse through every Draw* call)

        // --- Plot builder: per-metric ring buffers, created lazily for each metric key a Line plot references ---
        readonly System.Collections.Generic.Dictionary<string, Graph.Series> _metricSeries =
            new System.Collections.Generic.Dictionary<string, Graph.Series>();
        Graph.Series MetricSeries(string key)
        {
            if (!_metricSeries.TryGetValue(key, out var s)) { s = new Graph.Series(1f); _metricSeries[key] = s; }
            return s;
        }

        // Bundle the epoch's already-computed data for the metric lambdas (no new sim pass; all O(1) reads).
        Life.ColonySample BuildSample()
        {
            var s = new Life.ColonySample();
            if (colony == null) return s;
            s.snap         = colony.Snap;
            s.trophy       = colony.Trophy;
            s.planktonAvg  = colony.PlanktonDensity;
            s.snowAvg      = colony.SnowDensity;
            s.ventBiomass  = colony.VentBiomass;
            s.avgLifespan  = colony.AvgLifespan;
            s.speciesCount = colony.CensusCached != null ? colony.CensusCached.Count : 0;
            colony.EmbodiedLocoStats(out s.embodiedCount, out s.locoNetCruise, out s.locoSpeed, out s.locoYaw);
            s.epochSeconds = 0.5f;   // AnalyticsEpoch cadence (matches the 0.5s colony scan clock)
            return s;
        }

        // --- Plot-builder dashboards: config store (user JSON file or code defaults) + pooled render targets ---
        DashboardStore _store;
        int _activeDash;
        bool _confirmDelDash;   // two-click guard so delete-dashboard can't be hit accidentally
        static string StorePath => System.IO.Path.Combine(Application.persistentDataPath, "analytics-dashboards.json");

        void LoadStore()
        {
            _store = null;
            try { if (System.IO.File.Exists(StorePath)) _store = DashboardStore.FromJson(System.IO.File.ReadAllText(StorePath)); }
            catch { _store = null; }
            if (_store == null || _store.dashboards == null || _store.dashboards.Count == 0)
                _store = DefaultDashboards.Create();
            foreach (var d in _store.dashboards) PlotSanitizer.Sanitize(d);   // drop keys stale vs the current registry
            _activeDash = Mathf.Clamp(_store.active, 0, Mathf.Max(0, _store.dashboards.Count - 1));
            EnsureMetricSeries();
        }

        void SaveStore()
        {
            if (_store == null) return;
            _store.active = _activeDash;
            try { System.IO.File.WriteAllText(StorePath, DashboardStore.ToJson(_store)); }
            catch (System.Exception e) { Debug.LogWarning($"[Analytics] dashboard save failed: {e.Message}"); }
        }

        // Register a ring buffer for every metric key referenced by any Line plot in any dashboard.
        void EnsureMetricSeries()
        {
            if (_store == null) return;
            foreach (var d in _store.dashboards)
                foreach (var p in d.plots)
                    if (p.type == PlotType.Line)
                        foreach (var k in p.keys)
                            if (Life.AnalyticsRegistry.HasMetric(k)) MetricSeries(k);
        }

        // Pooled render targets, grown to the max plots shown in one frame (never shrunk).
        readonly System.Collections.Generic.List<Texture2D> _plotTex = new System.Collections.Generic.List<Texture2D>();
        readonly System.Collections.Generic.List<Color32[]> _plotPx  = new System.Collections.Generic.List<Color32[]>();
        void EnsurePlotTargets(int n)
        {
            while (_plotTex.Count < n) { _plotTex.Add(Graph.NewTex()); _plotPx.Add(new Color32[Graph.GW * Graph.GH]); }
        }

        static string PlotTitle(Plot p) => string.IsNullOrEmpty(p.title) ? string.Join(" · ", p.keys) : p.title;

        static Color PlotPalette(int i)
        {
            switch (i % 6)
            {
                case 0:  return new Color(0.55f, 0.85f, 1f);
                case 1:  return new Color(0.55f, 1f, 0.65f);
                case 2:  return new Color(1f, 0.65f, 0.35f);
                case 3:  return new Color(0.9f, 0.6f, 0.95f);
                case 4:  return new Color(0.95f, 0.9f, 0.5f);
                default: return new Color(0.8f, 0.85f, 0.92f);
            }
        }

        // DASHBOARD tab: a dashboard switcher row + a grid of the active dashboard's plots (Line only this task;
        // Histogram/Scatter land in the next task). Textures render every frame here (correctness-first; a later
        // pass can gate the render to epoch edges like RenderActiveTab does).
        void DrawDashboard(float x, float y, float w)
        {
            if (_store == null || _store.dashboards.Count == 0) { GUI.Label(new Rect(x, y, w, 40f), "no dashboards", body); return; }
            _activeDash = Mathf.Clamp(_activeDash, 0, _store.dashboards.Count - 1);
            // While the modal editor is open it owns the screen (drawn later in OnGUI); skip the grid entirely so
            // no toolbar/switcher/per-plot button behind the modal can receive a click-through.
            if (_editorOpen) return;

            // Toolbar: a button per saved dashboard, then + plot / + dash / (del dash, two-click) / save.
            // Every button auto-sizes to its text (+padding) so nothing clips at large font sizes.
            float bx = x, rh = RowHeight;
            for (int i = 0; i < _store.dashboards.Count; i++)
            {
                string nm = _store.dashboards[i].name;
                var gc = new GUIContent(i == _activeDash ? "<b><color=#9fe0ff>" + nm + "</color></b>" : "<color=#9aa6b2>" + nm + "</color>");
                float bw = body.CalcSize(gc).x + 24f;
                if (GUI.Button(new Rect(bx, y, bw, rh), gc, tabBtn)) { _activeDash = i; _confirmDelDash = false; EnsureMetricSeries(); }
                bx += bw + 4f;
            }
            bx += 14f;
            float BtnW(string s) => tabBtn.CalcSize(new GUIContent(s)).x + 22f;
            string sPlot = "<color=#8cffa6>+ plot</color>";
            if (GUI.Button(new Rect(bx, y, BtnW(sPlot), rh), sPlot, tabBtn)) OpenPlotEditor(-1); bx += BtnW(sPlot) + 6f;
            if (GUI.Button(new Rect(bx, y, BtnW("+ dash"), rh), "+ dash", tabBtn)) { AddDashboard(); _confirmDelDash = false; } bx += BtnW("+ dash") + 6f;
            if (!_confirmDelDash)
            {
                string sDel = "<color=#c99a9a>del dash</color>";
                if (GUI.Button(new Rect(bx, y, BtnW(sDel), rh), sDel, tabBtn)) _confirmDelDash = true; bx += BtnW(sDel) + 6f;
            }
            else
            {
                string sCf = "<color=#ff6a6a>delete '" + _store.dashboards[_activeDash].name + "' ?</color>";
                if (GUI.Button(new Rect(bx, y, BtnW(sCf), rh), sCf, tabBtn)) { RemoveDashboard(); _confirmDelDash = false; } bx += BtnW(sCf) + 6f;
                string sKeep = "<color=#8cffa6>keep</color>";
                if (GUI.Button(new Rect(bx, y, BtnW(sKeep), rh), sKeep, tabBtn)) _confirmDelDash = false; bx += BtnW(sKeep) + 6f;
            }
            if (GUI.Button(new Rect(bx, y, BtnW("save"), rh), "save", tabBtn)) SaveStore();
            float gy = y + rh + SectionGap;

            var dash = _store.dashboards[_activeDash];
            var plots = dash.plots;
            if (plots.Count == 0) { GUI.Label(new Rect(x, gy, w, 40f), "empty dashboard — click <color=#8cffa6>+ plot</color> to add one", small); return; }

            // Masonry layout: each plot is 1 (half) / 2 (full) / 4 (tall) half-row units; pack each into the
            // currently-shortest column so mixed sizes tile without gaps.
            int cols = Mathf.Max(1, dash.columns);
            EnsurePlotTargets(plots.Count);
            float colW = (w - ColGap * (cols - 1)) / cols;
            float availH = Screen.height - gy - BottomPad;
            float unitH = Mathf.Max((availH - RowGap) / 4f, 60f);   // 4 half-units tall per column; a "full" plot = 2 units
            var colY = new float[cols];
            for (int i = 0; i < cols; i++) colY[i] = gy;
            int pendingRemove = -1;
            for (int idx = 0; idx < plots.Count; idx++)
            {
                var p = plots[idx];
                int units = p.heightUnits <= 0 ? 2 : Mathf.Clamp(p.heightUnits, 1, 4);
                float cellH = units * unitH + (units - 1) * RowGap;
                Rect cell;
                if (p.fullWidth)
                {
                    // Full-row plot: span all columns at a barrier below everything placed so far.
                    float rowY = colY[0]; for (int k = 1; k < cols; k++) if (colY[k] > rowY) rowY = colY[k];
                    cell = new Rect(x, rowY, w, cellH);
                    for (int k = 0; k < cols; k++) colY[k] = rowY + cellH + RowGap;
                }
                else
                {
                    int c = 0; for (int k = 1; k < cols; k++) if (colY[k] < colY[c]) c = k;   // shortest column
                    cell = new Rect(x + c * (colW + ColGap), colY[c], colW, cellH);
                    colY[c] += cellH + RowGap;
                }
                DrawPlotOnGrid(idx, cell, p);
                // Per-plot controls (top-right of the cell), auto-sized so labels don't clip.
                float cbh = lbl.fontSize + 8f;
                var editGc = new GUIContent("edit"); var xGc = new GUIContent("<color=#ff8080>x</color>");
                float ew2 = tabBtn.CalcSize(editGc).x + 14f, xw2 = tabBtn.CalcSize(xGc).x + 16f;
                if (GUI.Button(new Rect(cell.xMax - ew2 - xw2 - 4f, cell.y, ew2, cbh), editGc, tabBtn)) OpenPlotEditor(idx);
                if (GUI.Button(new Rect(cell.xMax - xw2, cell.y, xw2, cbh), xGc, tabBtn)) pendingRemove = idx;
            }
            if (pendingRemove >= 0 && pendingRemove < plots.Count) { plots.RemoveAt(pendingRemove); SaveStore(); }
        }

        void AddDashboard()
        {
            _store.dashboards.Add(new PlotDashboard { name = "Dashboard " + (_store.dashboards.Count + 1), columns = 2 });
            _activeDash = _store.dashboards.Count - 1;
            SaveStore();
        }

        void RemoveDashboard()
        {
            if (_store == null || _store.dashboards.Count == 0) return;
            _store.dashboards.RemoveAt(Mathf.Clamp(_activeDash, 0, _store.dashboards.Count - 1));
            if (_store.dashboards.Count == 0) _store.dashboards.Add(new PlotDashboard { name = "Custom", columns = 2 });   // always keep one
            _activeDash = Mathf.Clamp(_activeDash, 0, _store.dashboards.Count - 1);
            EnsureMetricSeries();
            SaveStore();
        }

        void DrawPlotOnGrid(int slot, Rect cell, Plot p)
        {
            switch (p.type)
            {
                case PlotType.Line:      DrawPlotLine(slot, cell, p);    break;
                case PlotType.Histogram: DrawPlotHist(slot, cell, p);    break;
                case PlotType.Scatter:   DrawPlotScatter(slot, cell, p); break;
            }
        }

        // Reused buffers for line-plot assembly (avoids per-plot List/array alloc each frame).
        readonly System.Collections.Generic.List<(Graph.Series s, Color c, string name)> _lineSeries =
            new System.Collections.Generic.List<(Graph.Series, Color, string)>(8);
        readonly System.Text.StringBuilder _plotHdr = new System.Text.StringBuilder(128);

        void DrawPlotLine(int slot, Rect cell, Plot p)
        {
            _lineSeries.Clear();
            float shared = 1e-3f;
            for (int i = 0; i < p.keys.Count; i++)
            {
                var m = Life.AnalyticsRegistry.MetricByKey(p.keys[i]);
                if (m == null) continue;
                var s = MetricSeries(p.keys[i]);
                if (s.vmax > shared) shared = s.vmax;
                _lineSeries.Add((s, PlotPalette(_lineSeries.Count), m.def.label));
            }
            if (_lineSeries.Count == 0)
            { GUI.Label(new Rect(cell.x, cell.y, cell.width, 30f), PlotTitle(p) + "  (no data)", small); return; }

            // Render the texture (per-series vmax when normalized, else a shared scale so magnitudes compare).
            var rlines = new (Graph.Series, Color, float)[_lineSeries.Count];
            for (int i = 0; i < _lineSeries.Count; i++)
            {
                float vmax = p.options.normalize ? _lineSeries[i].s.vmax : shared;
                rlines[i] = (_lineSeries[i].s, _lineSeries[i].c, Mathf.Max(vmax, 1e-3f));
            }
            Graph.Render(_plotTex[slot], _plotPx[slot], rlines);

            // Title carries a color-coded legend (matches the line colors) -> always-visible labeling.
            _plotHdr.Clear();
            if (!string.IsNullOrEmpty(p.title)) { _plotHdr.Append(p.title); if (_lineSeries.Count > 0) _plotHdr.Append("  "); }
            for (int i = 0; i < _lineSeries.Count; i++)
            {
                if (i > 0) _plotHdr.Append(" · ");
                _plotHdr.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(_lineSeries[i].c)).Append('>')
                        .Append(_lineSeries[i].name).Append("</color>");
            }

            // Hover crosshair + value-at-cursor bubble (per-series names). graphId 1000+slot avoids clashing
            // with the fixed tab graphIds (<100).
            var hlines = new (Graph.Series, string)[_lineSeries.Count];
            for (int i = 0; i < _lineSeries.Count; i++) hlines[i] = (_lineSeries[i].s, _lineSeries[i].name);
            DrawGraphHover(cell, _plotTex[slot], _plotHdr.ToString(), 1000 + slot, hlines);
        }

        // Reusable per-creature value buffers for histogram (x) and scatter (x,y). Filled on demand each frame
        // from the live IColonyView (one pass); shared across plots since only one draws per plot per frame.
        readonly System.Collections.Generic.List<float> _dimX = new System.Collections.Generic.List<float>(1024);
        readonly System.Collections.Generic.List<float> _dimY = new System.Collections.Generic.List<float>(1024);

        void DrawPlotHist(int slot, Rect cell, Plot p)
        {
            if (p.keys.Count < 1) { GUI.Label(new Rect(cell.x, cell.y, cell.width, 30f), "histogram — pick a dimension (edit)", small); return; }
            var view = colony as Life.IColonyView;
            Life.DimensionCollector.Collect(view, p.keys[0], p.filterMode, p.filterArg, _dimX);
            Life.PlotRenderers.DrawHistogram(_plotTex[slot], _plotPx[slot], _dimX, p.options.bins, _histCounts, out float hlo, out float hhi, out int hnb);
            _plotHdr.Clear();
            _plotHdr.Append(string.IsNullOrEmpty(p.title) ? DimLabel(p.keys[0]) : p.title);
            _plotHdr.Append("  <color=#67727f>").Append(FilterLabel(p)).Append(" · n=").Append(_dimX.Count).Append("</color>");
            DrawPlotTex(cell, _plotTex[slot], _plotHdr.ToString());
            HistHover(cell, p, hlo, hhi, hnb);
        }

        void DrawPlotScatter(int slot, Rect cell, Plot p)
        {
            if (p.keys.Count < 2) { GUI.Label(new Rect(cell.x, cell.y, cell.width, 30f), "scatter — pick X and Y (edit)", small); return; }
            var view = colony as Life.IColonyView;
            Life.DimensionCollector.Collect2(view, p.keys[0], p.keys[1], p.filterMode, p.filterArg, _dimX, _dimY);
            Life.PlotRenderers.DrawScatter(_plotTex[slot], _plotPx[slot], _dimX, _dimY, out float xlo, out float xhi, out float ylo, out float yhi);
            _plotHdr.Clear();
            _plotHdr.Append(string.IsNullOrEmpty(p.title) ? (DimLabel(p.keys[1]) + " vs " + DimLabel(p.keys[0])) : p.title);
            _plotHdr.Append("  <color=#67727f>").Append(FilterLabel(p)).Append(" · n=").Append(_dimX.Count).Append("</color>");
            DrawPlotTex(cell, _plotTex[slot], _plotHdr.ToString());
            ScatterHover(cell, p, xlo, xhi, ylo, yhi);
        }

        // Reusable hover scratch (histogram bin counts + tip text/content).
        readonly int[] _histCounts = new int[64];
        readonly System.Text.StringBuilder _hoverTip = new System.Text.StringBuilder(96);
        readonly GUIContent _hoverTipGc = new GUIContent();

        void HistHover(Rect cell, Plot p, float lo, float hi, int nb)
        {
            if (nb <= 0 || _dimX.Count == 0) return;
            float labelH = lbl.fontSize + 6f;
            var texRect = new Rect(cell.x, cell.y + labelH, cell.width, cell.height - labelH);
            if (!texRect.Contains(_mouse)) return;
            float fx = Mathf.Clamp01((_mouse.x - texRect.x) / Mathf.Max(texRect.width, 1e-3f));
            int b = Mathf.Clamp((int)(fx * nb), 0, nb - 1);
            float span = (hi - lo) / nb, bLo = lo + b * span, bHi = bLo + span, colW = texRect.width / nb;
            var pc = GUI.color; GUI.color = new Color(1f, 1f, 1f, 0.12f);
            GUI.DrawTexture(new Rect(texRect.x + b * colW, texRect.y, colW, texRect.height), Texture2D.whiteTexture);
            GUI.color = pc;
            _hoverTip.Clear();
            _hoverTip.Append(DimLabel(p.keys[0])).Append("  ").Append(bLo.ToString(Mathf.Abs(bLo) < 100f ? "F2" : "F0"))
                     .Append(" – ").Append(bHi.ToString(Mathf.Abs(bHi) < 100f ? "F2" : "F0"))
                     .Append("\ncount ").Append(_histCounts[b]);
            _hoverTipGc.text = _hoverTip.ToString();
            DrawTip(_mouse, _hoverTipGc, small);
        }

        void ScatterHover(Rect cell, Plot p, float xlo, float xhi, float ylo, float yhi)
        {
            int n = Mathf.Min(_dimX.Count, _dimY.Count);
            if (n == 0) return;
            float labelH = lbl.fontSize + 6f;
            var texRect = new Rect(cell.x, cell.y + labelH, cell.width, cell.height - labelH);
            if (!texRect.Contains(_mouse)) return;
            float xs2 = Mathf.Max(xhi - xlo, 1e-6f), ys2 = Mathf.Max(yhi - ylo, 1e-6f);
            int best = -1; float bestD = 26f * 26f, bx = 0f, by = 0f;
            for (int i = 0; i < n; i++)
            {
                float pxn = texRect.x + (_dimX[i] - xlo) / xs2 * texRect.width;
                float pyn = texRect.y + (1f - (_dimY[i] - ylo) / ys2) * texRect.height;
                float dx = pxn - _mouse.x, dy = pyn - _mouse.y, d = dx * dx + dy * dy;
                if (d < bestD) { bestD = d; best = i; bx = pxn; by = pyn; }
            }
            if (best < 0) return;
            var pc = GUI.color; GUI.color = new Color(1f, 0.95f, 0.4f, 0.95f);
            GUI.DrawTexture(new Rect(bx - 3f, by - 3f, 6f, 6f), Texture2D.whiteTexture);
            GUI.color = pc;
            _hoverTip.Clear();
            _hoverTip.Append(DimLabel(p.keys[0])).Append(' ').Append(_dimX[best].ToString(Mathf.Abs(_dimX[best]) < 100f ? "F2" : "F0"))
                     .Append("\n").Append(DimLabel(p.keys[1])).Append(' ').Append(_dimY[best].ToString(Mathf.Abs(_dimY[best]) < 100f ? "F2" : "F0"));
            _hoverTipGc.text = _hoverTip.ToString();
            DrawTip(_mouse, _hoverTipGc, small);
        }

        static string DimLabel(string key)
        {
            foreach (var d in Life.AnalyticsRegistry.DimensionDefs) if (d.key == key) return d.label;
            return key;
        }

        // Draw the plot texture then its title ON TOP (histogram/scatter) so the title can never be covered.
        void DrawPlotTex(Rect cell, Texture2D tex, string title)
        {
            float th = lbl.fontSize + 6f;
            GUI.DrawTexture(new Rect(cell.x, cell.y + th, cell.width, Mathf.Max(1f, cell.height - th)), tex, ScaleMode.StretchToFill, true);
            GUI.Label(new Rect(cell.x, cell.y, cell.width, th), title, lbl);
        }

        string FilterLabel(Plot p)
        {
            switch (p.filterMode)
            {
                case PlotFilter.Vent:    return p.filterArg != 0 ? "vent only" : "non-vent";
                case PlotFilter.Species: return SpeciesName(p.filterArg);
                default:                 return "all";
            }
        }

        string SpeciesName(int plan)
        {
            var cen = colony != null ? colony.CensusCached : null;
            if (cen != null) foreach (var s in cen) if (s.plan == plan) return s.genus + " " + s.species;
            return "clade " + plan;
        }

        // --- Plot editor (modal overlay) ---
        bool _editorOpen;
        int  _editIndex = -1;      // -1 = new plot; else index into the active dashboard's plots
        Plot _editDraft;
        Vector2 _editSeriesScroll, _editFilterScroll;

        System.Collections.Generic.List<Plot> CurrentPlots() =>
            (_store != null && _store.dashboards.Count > 0)
                ? _store.dashboards[Mathf.Clamp(_activeDash, 0, _store.dashboards.Count - 1)].plots : null;

        void OpenPlotEditor(int index)
        {
            var plots = CurrentPlots();
            _editIndex = index;
            _editorOpen = true;
            _editSeriesScroll = Vector2.zero; _editFilterScroll = Vector2.zero;
            if (plots != null && index >= 0 && index < plots.Count)
            {
                var s = plots[index];
                _editDraft = new Plot {
                    type = s.type,
                    keys = new System.Collections.Generic.List<string>(s.keys),
                    filterMode = s.filterMode, filterArg = s.filterArg,
                    options = new PlotOptions { normalize = s.options.normalize, bins = s.options.bins, logScale = s.options.logScale, dualAxis = s.options.dualAxis },
                    title = s.title, heightUnits = s.heightUnits, fullWidth = s.fullWidth
                };
            }
            else _editDraft = new Plot { type = PlotType.Line };
        }

        void SetDraftType(PlotType t)
        {
            if (_editDraft.type == t) return;
            _editDraft.type = t;
            _editDraft.keys.Clear();   // metric keys and dimension keys are disjoint namespaces
        }

        void ToggleDraftKey(string key)
        {
            var keys = _editDraft.keys;
            if (keys.Contains(key)) { keys.Remove(key); return; }
            int max = _editDraft.type == PlotType.Line ? 8 : (_editDraft.type == PlotType.Scatter ? 2 : 1);
            if (keys.Count >= max) { if (max == 1) keys.Clear(); else return; }
            keys.Add(key);
        }

        void CommitDraft()
        {
            var plots = CurrentPlots();
            if (plots != null)
            {
                if (_editIndex >= 0 && _editIndex < plots.Count) plots[_editIndex] = _editDraft;
                else plots.Add(_editDraft);
                EnsureMetricSeries();
                SaveStore();
            }
            _editorOpen = false;
        }

        void DrawPlotEditor()
        {
            var prev = GUI.color;
            // Dim the whole screen. The grid is NOT drawn while the editor is open (DrawDashboard early-outs on
            // _editorOpen), so there are no controls behind the modal to steal clicks -- the panel's own buttons
            // are the only controls on screen and receive events normally.
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);

            float ew = Mathf.Min(900f, Screen.width - 60f);
            float eh = Mathf.Min(Screen.height - 60f, 820f);
            var area = new Rect((Screen.width - ew) / 2f, (Screen.height - eh) / 2f, ew, eh);
            GUI.color = new Color(0.07f, 0.10f, 0.14f, 0.99f);
            GUI.DrawTexture(area, Texture2D.whiteTexture);
            GUI.color = prev;

            GUILayout.BeginArea(new Rect(area.x + 18f, area.y + 16f, area.width - 36f, area.height - 32f - 46f));
            GUILayout.Label(_editIndex >= 0 ? "<b>Edit plot</b>" : "<b>New plot</b>", head);

            // --- Fixed control rows up top (always visible); the long series list scrolls below them ---
            // Type
            GUILayout.BeginHorizontal();
            GUILayout.Label("Type", lbl, GUILayout.Width(70f));
            if (GUILayout.Button(_editDraft.type == PlotType.Line ? "[Line]" : "Line", tabBtn)) SetDraftType(PlotType.Line);
            if (GUILayout.Button(_editDraft.type == PlotType.Histogram ? "[Histogram]" : "Histogram", tabBtn)) SetDraftType(PlotType.Histogram);
            if (GUILayout.Button(_editDraft.type == PlotType.Scatter ? "[Scatter]" : "Scatter", tabBtn)) SetDraftType(PlotType.Scatter);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // Title
            GUILayout.BeginHorizontal();
            GUILayout.Label("Title", lbl, GUILayout.Width(70f));
            _editDraft.title = GUILayout.TextField(_editDraft.title ?? "", GUILayout.Width(360f));
            GUILayout.Label("<color=#67727f>(optional; blank = auto)</color>", small);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // Size: height (half/full/tall) + width (single column / full row)
            GUILayout.BeginHorizontal();
            GUILayout.Label("Height", lbl, GUILayout.Width(70f));
            int hu = _editDraft.heightUnits <= 0 ? 2 : _editDraft.heightUnits;
            if (GUILayout.Button(hu == 1 ? "[half]" : "half", tabBtn)) _editDraft.heightUnits = 1;
            if (GUILayout.Button(hu == 2 ? "[full]" : "full", tabBtn)) _editDraft.heightUnits = 2;
            if (GUILayout.Button(hu == 4 ? "[tall]" : "tall", tabBtn)) _editDraft.heightUnits = 4;
            GUILayout.Space(24f);
            GUILayout.Label("Width", lbl, GUILayout.Width(56f));
            if (GUILayout.Button(!_editDraft.fullWidth ? "[column]" : "column", tabBtn)) _editDraft.fullWidth = false;
            if (GUILayout.Button(_editDraft.fullWidth ? "[full row]" : "full row", tabBtn)) _editDraft.fullWidth = true;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // Options (type-specific)
            if (_editDraft.type == PlotType.Line || _editDraft.type == PlotType.Histogram)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Options", lbl, GUILayout.Width(70f));
                if (_editDraft.type == PlotType.Line)
                    _editDraft.options.normalize = GUILayout.Toggle(_editDraft.options.normalize, " normalize each series", body);
                if (_editDraft.type == PlotType.Histogram)
                {
                    GUILayout.Label("bins " + _editDraft.options.bins, lbl, GUILayout.Width(90f));
                    _editDraft.options.bins = Mathf.RoundToInt(GUILayout.HorizontalSlider(_editDraft.options.bins, 4f, 64f, GUILayout.Width(220f)));
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
            }

            // Filter (hist/scatter only)
            if (_editDraft.type != PlotType.Line)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Filter", lbl, GUILayout.Width(70f));
                if (GUILayout.Button(_editDraft.filterMode == PlotFilter.All ? "[all]" : "all", tabBtn)) _editDraft.filterMode = PlotFilter.All;
                if (GUILayout.Button(_editDraft.filterMode == PlotFilter.Vent ? "[vent]" : "vent", tabBtn)) _editDraft.filterMode = PlotFilter.Vent;
                if (GUILayout.Button(_editDraft.filterMode == PlotFilter.Species ? "[species]" : "species", tabBtn)) _editDraft.filterMode = PlotFilter.Species;
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();

                if (_editDraft.filterMode == PlotFilter.Vent)
                {
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button(_editDraft.filterArg != 0 ? "[vent only]" : "vent only", tabBtn)) _editDraft.filterArg = 1;
                    if (GUILayout.Button(_editDraft.filterArg == 0 ? "[non-vent]" : "non-vent", tabBtn)) _editDraft.filterArg = 0;
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                }
                else if (_editDraft.filterMode == PlotFilter.Species)
                {
                    _editFilterScroll = GUILayout.BeginScrollView(_editFilterScroll, GUILayout.Height(eh * 0.16f));
                    var cen = colony != null ? colony.CensusCached : null;
                    if (cen == null || cen.Count == 0) GUILayout.Label("<color=#67727f>no live species yet</color>", small);
                    else foreach (var sp in cen)
                    {
                        bool selp = _editDraft.filterArg == sp.plan;
                        if (GUILayout.Button((selp ? "[*] " : "     ") + sp.genus + " " + sp.species + "  <color=#5a6470>x" + sp.count + "</color>", tabBtn))
                            _editDraft.filterArg = sp.plan;
                    }
                    GUILayout.EndScrollView();
                }
            }

            // Series / dimension menu (categorized). GUILayout.ExpandHeight COLLAPSES inside BeginArea (the area
            // gives an unbounded-height layout, so there is nothing to expand into -> the picker shrinks to one
            // row). Size it EXPLICITLY instead: fill what is left after the fixed rows above + the footer below,
            // adapting to type/filter, so the picker is always many rows tall and usable.
            float rowH = lbl.fontSize + 12f;
            float reserve = (head.fontSize + 10f) + rowH * 4f + rowH * 1.6f;   // header + (type,title,size,series-label) + footer
            if (_editDraft.type == PlotType.Line || _editDraft.type == PlotType.Histogram) reserve += rowH;   // options row
            if (_editDraft.type != PlotType.Line) reserve += rowH;             // filter row
            if (_editDraft.type != PlotType.Line && _editDraft.filterMode == PlotFilter.Vent) reserve += rowH;
            if (_editDraft.type != PlotType.Line && _editDraft.filterMode == PlotFilter.Species) reserve += eh * 0.16f + rowH;
            float seriesH = Mathf.Max((eh - 78f) - reserve, rowH * 4f);
            GUILayout.Label(_editDraft.type == PlotType.Line ? "Series (metrics — pick one or more)"
                          : _editDraft.type == PlotType.Scatter ? "Dimensions (pick X then Y)" : "Dimension (pick one)", small);
            _editSeriesScroll = GUILayout.BeginScrollView(_editSeriesScroll, GUILayout.Height(seriesH));
            var defs = _editDraft.type == PlotType.Line ? Life.AnalyticsRegistry.MetricDefs : Life.AnalyticsRegistry.DimensionDefs;
            Life.SeriesCategory lastCat = (Life.SeriesCategory)(-1); bool firstCat = true;
            foreach (var d in defs)
            {
                if (firstCat || d.category != lastCat) { GUILayout.Label("<color=#67727f>" + d.category + "</color>", small); lastCat = d.category; firstCat = false; }
                bool sel = _editDraft.keys.Contains(d.key);
                string mark = "     ";
                if (sel) mark = _editDraft.type == PlotType.Scatter ? (_editDraft.keys.IndexOf(d.key) == 0 ? "[X]  " : "[Y]  ") : "[+]  ";
                string col = sel ? "#9fe0ff" : "#c8ccd2";
                var rowGc = new GUIContent("<color=" + col + ">" + mark + d.label + "</color>   <color=#5a6470>" + d.key + "</color>", Life.AnalyticsRegistry.Describe(d.key));
                if (GUILayout.Button(rowGc, tabBtn)) ToggleDraftKey(d.key);
            }
            GUILayout.EndScrollView();
            // Explanation of the hovered series (Unity fills GUI.tooltip from the hovered control's GUIContent.tooltip).
            {
                string tip = GUI.tooltip;
                GUILayout.Label(string.IsNullOrEmpty(tip) ? "<color=#67727f>hover a series above for its explanation</color>" : "<color=#aeb6c0>" + tip + "</color>", small);
            }

            GUILayout.EndArea();

            // Save/Cancel pinned to the panel bottom via GUI (not GUILayout) so they stay visible no matter how
            // tall the type-specific sections (filter list, species picker, options) push the flowing content.
            int need = _editDraft.type == PlotType.Scatter ? 2 : 1;
            bool canSave = _editDraft.keys.Count >= need;
            float byy = area.yMax - 46f;
            var saveGc = new GUIContent(_editIndex >= 0 ? "Save changes" : "Add plot");
            var cancelGc = new GUIContent("Cancel");
            float sw = tabBtn.CalcSize(saveGc).x + 30f, cw = tabBtn.CalcSize(cancelGc).x + 30f;
            GUI.enabled = canSave;
            if (GUI.Button(new Rect(area.x + 18f, byy, sw, 34f), saveGc, tabBtn)) CommitDraft();
            GUI.enabled = true;
            if (GUI.Button(new Rect(area.x + 18f + sw + 12f, byy, cw, 34f), cancelGc, tabBtn)) _editorOpen = false;
            if (!canSave) GUI.Label(new Rect(area.x + 18f + sw + cw + 34f, byy, area.width - (sw + cw + 90f), 34f),
                "<color=#c98a5a>pick " + need + " " + (need == 1 ? "series" : "dimensions") + "</color>", small);
        }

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
            sStarve = new Graph.Series(10); sPred = new Graph.Series(10); sPress = new Graph.Series(10); sSenesce = new Graph.Series(10); sLysis = new Graph.Series(10);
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
            // Carrying-capacity drift (graphId 70): fixed vmax 2f keeps 1.0 mid-chart (ratios ~0-2).
            sCapD = new Graph.Series(2f, 2f); sCapR = new Graph.Series(2f, 2f); sCapS = new Graph.Series(2f, 2f);
            txCap = Graph.NewTex(); pxCap = new Color32[Graph.GW * Graph.GH];
            // Birth composition (graphId 71): auto-scale births/sec per guild.
            sBirthPhotic = new Graph.Series(1f); sBirthVent = new Graph.Series(1f); sBirthSnow = new Graph.Series(1f);
            txBirthComp = Graph.NewTex(); pxBirthComp = new Color32[Graph.GW * Graph.GH];

            // Mobility series + textures (tab 8).  fixedMax=1f for fractions/percentages.
            sMobPhoto = new Graph.Series(1f, 1f); sMobVent = new Graph.Series(1f, 1f);
            sMobSnow  = new Graph.Series(1f, 1f); sMobHunt = new Graph.Series(1f, 1f); sMobBacteria = new Graph.Series(1f, 1f);
            txMobDiet   = Graph.NewTex(); pxMobDiet   = new Color32[Graph.GW * Graph.GH];
            sMobSwitch  = new Graph.Series(100f);   // auto-scale: switch% can range 0-100
            txMobSwitch = Graph.NewTex(); pxMobSwitch = new Color32[Graph.GW * Graph.GH];

            // Virus series + textures (tab 10).
            sVirusLoad      = new Graph.Series(1f);    // avg viral load 0..N (auto-scale)
            sVirusLysis     = new Graph.Series(1f);    // lysis/sec (auto-scale)
            sVirusVirulence = new Graph.Series(1f, 1f); // virulenceA 0..1 (fixed scale; it's a [0,1] dial)
            txVirusLoad  = Graph.NewTex(); pxVirusLoad  = new Color32[Graph.GW * Graph.GH];
            txVirusLysis = Graph.NewTex(); pxVirusLysis = new Color32[Graph.GW * Graph.GH];

            // Speciation series + textures (tab 11). Lineage-based model: count = live species; turnover = buds/extinctions.
            sSpeciesClusters = new Graph.Series(10f);        // live species (lineage) count (auto-scale)
            sSpeciesInherit  = new Graph.Series(100f, 100f); // lineage fidelity % 0..100 (fixed scale)
            sSpeciesBuds     = new Graph.Series(4f);         // new daughter species per 8s window (auto-scale)
            sSpeciesExtinct  = new Graph.Series(4f);         // species extinctions per 8s window (auto-scale)
            txSpeciesCount = Graph.NewTex(); pxSpeciesCount = new Color32[Graph.GW * Graph.GH];
            txSpeciesChurn = Graph.NewTex(); pxSpeciesChurn = new Color32[Graph.GW * Graph.GH];

            LoadStore();   // dashboards (user JSON or code defaults) + register their metric series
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

        // Persist user dashboards on disable (play-stop / domain reload / quit). No-op if never loaded.
        void OnDisable() { SaveStore(); }

        // LateUpdate: react to the colony epoch edge (single clock, M5). Screen has no own timer.
        void LateUpdate()
        {
            // Mobility series push runs regardless of F3 open state (Trophy is updated every ~8s in Log(),
            // unconditionally — so we must not gate it on `show`).
            if (colony != null)
            {
                int te = colony.TrophyEpoch;
                if (te != lastTrophyEpoch)
                {
                    lastTrophyEpoch = te;
                    PushMobilitySeries();
                    PushVirusSeries();
                    PushSpeciationSeries();
                }
            }

            // Series accumulation runs whenever the scan produced new data (AnalyticsEpoch advances). With the
            // alwaysScanAnalytics toggle the scan runs F3-closed, so PushAllSeries must NOT sit behind `show` -- else
            // the POPULATION/ECONOMY/[CAP] charts stay empty until first open (the owner-reported "fresh start").
            // Only the RENDER (texture rebuild + cached text) is gated on `show`. When alwaysScan is off + F3 closed
            // the scan is frozen (epoch == lastEpoch) so this early-returns exactly as before -- unchanged at full scale.
            if (colony == null) return;
            int epoch = colony.AnalyticsEpoch;
            if (epoch == lastEpoch) return;
            lastEpoch = epoch;
            PushAllSeries();
            if (!show) return;
            RenderActiveTab();
            RebuildHeaderCache(epoch);   // header dynamic bits update per epoch
        }

        // Push the mobility time-series from the Trophy snapshot.  Called on TrophyEpoch edge,
        // regardless of whether F3 is open (so the chart history accumulates during normal gameplay).
        void PushMobilitySeries()
        {
            var t = colony.Trophy;
            if (t.trans == null) return;   // Trophy not populated yet (first ~8s)
            sMobPhoto.Push(t.mixPhoto + t.mixDeep);   // photo band = photosynthetic + deep-microbe (same trophy guild)
            sMobVent.Push(t.mixChemo);
            sMobBacteria.Push(t.mixBacteria);
            sMobSnow.Push(t.mixSnow);
            sMobHunt.Push(t.mixHunt);
            float switchPct = t.births > 0 ? t.switches * 100f / t.births : 0f;
            sMobSwitch.Push(switchPct);
        }

        // Push VIRUS time-series from the Virus snapshot (set each ~8s Log() pass unconditionally).
        void PushVirusSeries()
        {
            var v = colony.Virus;
            sVirusLoad.Push(v.avgLoad);
            sVirusLysis.Push(v.lysisPerSec);
            sVirusVirulence.Push(v.virulenceA);
        }

        // Push SPECIATION time-series from the speciation properties (set each ~8s Log() pass, gated on logBins).
        void PushSpeciationSeries()
        {
            sSpeciesClusters.Push(colony.SpeciesLiveClusters);
            sSpeciesInherit.Push(colony.SpeciesInheritPct);
            sSpeciesBuds.Push(colony.SpeciesBudsWindow);
            sSpeciesExtinct.Push(colony.SpeciesExtinctWindow);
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
        // Also refreshes _tabContent[t] per-tab GUIContent for the clickable tab buttons (Task 1).
        void RebuildTabBarCache(int currentTab)
        {
            if (lastTabForTabBar == currentTab) return;
            lastTabForTabBar = currentTab;
            for (int t = 0; t < tabNames.Length; t++)
            {
                if (t == currentTab) _tabContent[t].text = "<b><color=#9fe0ff>" + tabNames[t] + "</color></b>";
                else                 _tabContent[t].text = "<color=#67727f>" + tabNames[t] + "</color>";
            }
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
            sStarve.Push(snap.starvedDelta); sPred.Push(snap.predDiedDelta); sPress.Push(snap.crushDiedDelta); sSenesce.Push(snap.ageDiedDelta); sLysis.Push(snap.lysisDiedDelta);

            // Plot-builder: push every metric referenced by a Line plot. Runs every epoch, even before the guild
            // scan lands (guild-dependent metrics read a zeroed MorphAgg via ColonySample.G0 until then). No-op
            // until a dashboard registers metric keys (EnsureMetricSeries, Task 8).
            if (_metricSeries.Count > 0)
            {
                var sample = BuildSample();
                foreach (var kv in _metricSeries)
                {
                    var m = Life.AnalyticsRegistry.MetricByKey(kv.Key);
                    if (m != null) kv.Value.Push(m.sample(sample));
                }
            }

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
            // Carrying-capacity drift (graphId 70): push -1 sentinel values as 0 (no data yet).
            var cr = colony.CapRatios;
            sCapD.Push(cr[0] >= 0f ? cr[0] : 0f);
            sCapR.Push(cr[1] >= 0f ? cr[1] : 0f);
            sCapS.Push(cr[2] >= 0f ? cr[2] : 0f);
            // Birth composition (graphId 71): birth rates by child guild (births/sec). -1 = not yet sampled -> push 0.
            sBirthPhotic.Push(colony.BirthRatePhotic >= 0f ? colony.BirthRatePhotic : 0f);
            sBirthVent.Push(colony.BirthRateVent     >= 0f ? colony.BirthRateVent   : 0f);
            sBirthSnow.Push(colony.BirthRateSnow     >= 0f ? colony.BirthRateSnow   : 0f);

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
                case 2: RenderSpeciationTextures(); break;
                case 3: RenderVirusTextures();      break;
                // 0 DASHBOARD renders its plot textures inline; 1 SPATIAL rebuilds heatmaps in DrawSpatial;
                // 4 LOG / 5 TUNE have no graph textures.
            }
        }

        void RenderVirusTextures()
        {
            // Avg load line (auto-scale; 0 when virus inactive).
            Graph.Render(txVirusLoad, pxVirusLoad,
                (sVirusLoad, new Color(0.85f, 0.4f, 1f), Mathf.Max(sVirusLoad.vmax, 0.01f)));
            // Lysis/sec line (auto-scale; 0 when no lysis).
            Graph.Render(txVirusLysis, pxVirusLysis,
                (sVirusLysis, new Color(1f, 0.45f, 0.45f), Mathf.Max(sVirusLysis.vmax, 0.01f)),
                (sVirusVirulence, new Color(1f, 0.78f, 0.2f), 1f));   // virulenceA overlaid on lysis chart as context line
        }

        void RenderSpeciationTextures()
        {
            // Left: live species count (teal). Heritable membership -> occupied lineages ≈ live species, so one line.
            float countMax = Mathf.Max(sSpeciesClusters.vmax, 1f);
            Graph.Render(txSpeciesCount, pxSpeciesCount,
                (sSpeciesClusters, new Color(0.4f, 0.9f, 0.85f), countMax));
            // Right: turnover per 8s window — new daughter species (green) vs extinctions (red), shared auto-scale.
            float turnMax = Mathf.Max(sSpeciesBuds.vmax, sSpeciesExtinct.vmax, 1f);
            Graph.Render(txSpeciesChurn, pxSpeciesChurn,
                (sSpeciesBuds,    new Color(0.45f, 0.85f, 0.45f), turnMax),
                (sSpeciesExtinct, new Color(0.9f,  0.45f, 0.4f),  turnMax));
        }

        // Rebuild CachedText blocks on the epoch edge. Zero per-frame $"..." (H3).
        void DrawTip(Vector2 mouse, GUIContent content, GUIStyle style, int pinSide = 0)   // pinSide: 0 = roomy quadrant by the cursor (charts); +1 = pin right edge; -1 = pin left edge (list tips, so they cover the OPPOSITE column)
        {
            Vector2 sz = style.CalcSize(content);
            sz.x = Mathf.Min(sz.x + 18f, Screen.width * 0.5f);
            sz.y += 14f;
            const float gap = 18f;
            // Place the tip in the roomy quadrant AWAY from the cursor so it never covers the point/row/creature being read.
            // Horizontal: cursor in the left half -> tip right; right half -> tip left. Vertical: top half -> below; bottom half -> above.
            float tx, ty;
            if (pinSide != 0)
            {
                tx = pinSide > 0 ? Screen.width - sz.x - 6f : 6f;   // pinned to a screen edge -> covers the OPPOSITE column, never the row being read
                ty = Mathf.Clamp(mouse.y - sz.y * 0.5f, 4f, Screen.height - sz.y - 4f);
            }
            else
            {
                tx = mouse.x < Screen.width * 0.5f ? mouse.x + gap : mouse.x - gap - sz.x;
                tx = Mathf.Clamp(tx, 4f, Screen.width - sz.x - 4f);
                ty = mouse.y < Screen.height * 0.5f ? mouse.y + gap : mouse.y - gap - sz.y;
                ty = Mathf.Clamp(ty, 4f, Screen.height - sz.y - 4f);
            }
            var prev = GUI.color; GUI.color = new Color(0.06f, 0.09f, 0.13f, 1f);   // FULLY opaque
            GUI.DrawTexture(new Rect(tx, ty, sz.x, sz.y), Texture2D.whiteTexture);   // SOLID backing -- GUI.Box used a semi-transparent skin texture, so it read as translucent no matter the color alpha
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
            // Clickable tab bar (Task 1): one GUI.Button per tab, zero per-frame GC.
            // _tabContent[t] is rebuilt in RebuildTabBarCache only when the active tab changes.
            // _tabWidths[t] is measured in EnsureStyles only when the font size changes.
            // tabBtn style has transparent backgrounds so the rendered text looks identical to the old label.
            {
                float tx = x;
                for (int t = 0; t < tabNames.Length; t++)
                {
                    float tw = _tabWidths[t];
                    if (GUI.Button(new Rect(tx, y, tw, tabBarH), _tabContent[t], tabBtn))
                    {
                        tab = t;
                        RebuildTabBarCache(tab);
                    }
                    tx += tw;
                }
            }
            y += tabBarH + SectionGap;
            gridTop = y;

            if (colony == null) return;
            // One mouse capture per frame -- shared by all tabs that need hover (H2, H1).
            Vector2 mouse = Event.current.mousePosition;
            _mouse = mouse;   // also stored as field so DrawGraphHover (called from DrawPopulation etc.) can read it
            switch (tab)
            {
                case 0: DrawDashboard(x, y, w);  break;
                case 1: DrawSpatial(x, y, w);    break;
                case 2: DrawSpeciation(x, y, w); break;
                case 3: DrawVirus(x, y, w);      break;
                case 4: DrawLog(x, y, w);        break;
                case 5: DrawTune(x, y, w);       break;
            }

            if (_editorOpen) DrawPlotEditor();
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
            tiny = new GUIStyle(body) { fontSize = Mathf.Max(12, fs - 7) };
            // tabBtn: a transparent-background button style with richText so the active-tab color markup renders.
            tabBtn = new GUIStyle(GUI.skin.button) { fontSize = fs, richText = true };
            tabBtn.normal.background   = null; tabBtn.hover.background    = null;
            tabBtn.active.background   = null; tabBtn.focused.background  = null;
            tabBtn.normal.textColor    = Color.white;
            tabBtn.hover.textColor     = new Color(0.9f, 0.95f, 1f, 1f);
            tabBtn.active.textColor    = new Color(0.62f, 0.88f, 1f, 1f);
            // Measure each tab's rendered width (amortized: only when font size changes).
            // Use a temporary plain-style GUIContent for measuring (the GUIContent text is overwritten in OnGUI).
            var measure = new GUIStyle(GUI.skin.label) { fontSize = fs };
            var tmp = new GUIContent();
            const float tabGap = 20f;  // gap between tab buttons in the bar
            for (int t = 0; t < tabNames.Length; t++)
            {
                tmp.text = tabNames[t];
                _tabWidths[t] = measure.CalcSize(tmp).x + tabGap;
            }
            _logChipWidthsDirty = true;   // chip widths must be re-measured at the new font size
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

            // Always-on faint gridlines at quarter heights -> a visual scale reference without hovering. GC-free (no strings/GUIContent).
            var gridPrev = GUI.color; GUI.color = new Color(1f, 1f, 1f, 0.09f);
            GUI.DrawTexture(new Rect(texRect.x, texRect.y + texRect.height * 0.25f, texRect.width, 1f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(texRect.x, texRect.y + texRect.height * 0.50f, texRect.width, 1f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(texRect.x, texRect.y + texRect.height * 0.75f, texRect.width, 1f), Texture2D.whiteTexture);
            GUI.color = gridPrev;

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
                    sb.Append(" · "); sb.Append(name); sb.Append(" "); sb.Append(v.ToString(Mathf.Abs(v) < 10f ? "F2" : "F0"));   // adaptive: sub-1 traits/plant values read as 0.23 not "0"
                }
                bubble.End();
            }

            DrawTip(mouse, bubble.Content, small);
        }

        void DrawLog(float x, float y, float w)
        {
            if (colony == null) return;
            EnsureStyles();

            // --- Filter chips: one small toggle per LogKind (9 total). Rendered ABOVE the scroll view. ---
            // Chip widths are measured once (lazily after EnsureStyles sets the font) and cached in _logChipWidths.
            // GUIContent instances are pre-allocated in the static ctor — zero per-frame alloc.
            float chipH   = small.fontSize + 8f;
            float chipPad = 6f;
            if (_logChipWidthsDirty && small != null)
            {
                for (int k = 0; k < 9; k++) _logChipWidths[k] = small.CalcSize(_logChipContent[k]).x + 12f;
                _logChipWidthsDirty = false;
            }
            float cx = x;
            for (int k = 0; k < 9; k++)
            {
                float cw = _logChipWidths[k] > 0f ? _logChipWidths[k] : 60f;
                bool wasOn = logKindEnabled[k];
                GUI.color = wasOn ? Color.white : new Color(0.45f, 0.45f, 0.45f, 0.8f);
                bool nowOn = GUI.Toggle(new Rect(cx, y, cw, chipH), wasOn, LogKindLabels[k], small);
                GUI.color = Color.white;
                logKindEnabled[k] = nowOn;
                cx += cw + chipPad;
            }

            float chipRowH = chipH + 4f;   // reserve this many pixels below the chip strip
            float listY    = y + chipRowH;
            float rowH     = RowHeight;
            float viewH    = Screen.height - listY - BottomPad;

            int count = colony.LogCount;

            // Count visible rows to correctly size the scroll content (no List<> alloc — just a loop count).
            int visibleCount = 0;
            for (int i = 0; i < count; i++)
            {
                var e = colony.LogAt(count - 1 - i);
                if (logKindEnabled[(int)e.kind]) visibleCount++;
            }

            float contentH = Mathf.Max(visibleCount * rowH, viewH);
            var viewRect    = new Rect(x, listY, w, viewH);
            var contentRect = new Rect(0, 0, w - 16f, contentH);

            logScroll = GUI.BeginScrollView(viewRect, logScroll, contentRect);

            // Visible-row culling: walk the full log top-to-bottom (newest first), skipping filtered kinds.
            // Track a draw index 'di' (position in the filtered sequence) to compute rowRect.y.
            // Only draw rows whose screen rect overlaps [logScroll.y .. logScroll.y+viewH].
            float scrollTop = logScroll.y, scrollBot = logScroll.y + viewH;
            int di = 0;
            for (int i = 0; i < count; i++)
            {
                var entry = colony.LogAt(count - 1 - i);
                if (!logKindEnabled[(int)entry.kind]) continue;   // membership test, no alloc

                float rowTop = di * rowH;
                float rowBot = rowTop + rowH;
                di++;

                if (rowBot  < scrollTop) continue;   // above the viewport
                if (rowTop  > scrollBot) break;       // below the viewport (rest is even further down)

                var rowRect = new Rect(0f, rowTop, contentRect.width, rowH);
                if (entry.linkId >= 0)
                {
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
        void BuildTuneDials()
        {
            _tuneGroups = new List<(string, List<TuneDial>)>();
            string currentGroup = "General";
            List<TuneDial> currentList = new List<TuneDial>();

            var fields = typeof(Life.OceanColony).GetFields(BindingFlags.Public | BindingFlags.Instance);
            foreach (var fi in fields)
            {
                var ft = fi.FieldType;
                bool isTunable = ft == typeof(float) || ft == typeof(int) || ft == typeof(bool);
                if (!isTunable) continue;

                // Check for a Header attribute to start a new group.
                var header = fi.GetCustomAttribute<UnityEngine.HeaderAttribute>();
                if (header != null)
                {
                    if (currentList.Count > 0)
                        _tuneGroups.Add((currentGroup, currentList));
                    currentGroup = header.header;
                    currentList = new List<TuneDial>();
                }

                // Determine range.
                float minVal = 0f, maxVal = 1f;
                if (ft == typeof(bool))
                {
                    minVal = 0f; maxVal = 1f; // unused for toggles but kept consistent
                }
                else
                {
                    var range = fi.GetCustomAttribute<UnityEngine.RangeAttribute>();
                    if (range != null)
                    {
                        minVal = range.min; maxVal = range.max;
                    }
                    else if (ft == typeof(float))
                    {
                        float cur = colony != null ? (float)fi.GetValue(colony) : 0f;
                        maxVal = Mathf.Max(2f * cur, 1f);
                    }
                    else // int
                    {
                        int cur = colony != null ? (int)fi.GetValue(colony) : 0;
                        maxVal = Mathf.Max(2 * cur, 4);
                    }
                }

                bool isBB = _boomBustFields.Contains(fi.Name);
                string displayLabel = (isBB ? "⚠ " : "") + fi.Name;

                currentList.Add(new TuneDial { field = fi, label = displayLabel, min = minVal, max = maxVal });
            }
            if (currentList.Count > 0)
                _tuneGroups.Add((currentGroup, currentList));

            _tuneBuilt = true;
        }

        void DrawTune(float x, float y, float w)
        {
            if (colony == null) { GUI.Label(new Rect(x, y, w, RowHeight), "<color=#67727f>no colony</color>", small); return; }
            EnsureStyles();

            if (!_tuneBuilt) BuildTuneDials();

            // Header note.
            float noteH = RowHeight;
            GUI.Label(new Rect(x, y, w, noteH), "<color=#ffcc66>Live tuning — ⚠ dials can destabilize the economy; nudge in small steps.</color>", small);
            y += noteH + RowGap;

            float viewH   = Screen.height - y - BottomPad;
            float sliderW = w * 0.45f;
            float labelW  = w * 0.35f;
            float valueW  = w - labelW - sliderW - ColGap * 2f;
            float rh      = RowHeight;

            // Measure total content height.
            float contentH = 0f;
            foreach (var (grp, dials) in _tuneGroups)
                contentH += rh + RowGap + dials.Count * (rh + RowGap) + SectionGap;
            contentH = Mathf.Max(contentH, viewH);

            var viewRect    = new Rect(x, y, w, viewH);
            var contentRect = new Rect(0, 0, w - 16f, contentH);
            tuneScroll = GUI.BeginScrollView(viewRect, tuneScroll, contentRect);

            float cy = 0f;
            Color savedColor = GUI.color;

            foreach (var (grp, dials) in _tuneGroups)
            {
                // Group header.
                GUI.Label(new Rect(0f, cy, contentRect.width, rh), "<b>" + grp + "</b>", body);
                cy += rh + RowGap;

                foreach (var dial in dials)
                {
                    bool isBB = dial.label.StartsWith("⚠");
                    if (isBB) GUI.color = new Color(1f, 0.8f, 0.4f, 1f); // warm #ffcc66-ish

                    // Label column.
                    GUI.Label(new Rect(0f, cy, labelW, rh), dial.label, small);

                    var ft = dial.field.FieldType;
                    if (ft == typeof(bool))
                    {
                        bool cur = (bool)dial.field.GetValue(colony);
                        bool next = GUI.Toggle(new Rect(labelW + ColGap, cy + (rh - 16f) * 0.5f, sliderW, 16f), cur, "");
                        if (next != cur) dial.field.SetValue(colony, next);
                        GUI.Label(new Rect(labelW + ColGap + sliderW + ColGap, cy, valueW, rh), next ? "on" : "off", small);
                    }
                    else if (ft == typeof(int))
                    {
                        int cur = (int)dial.field.GetValue(colony);
                        float sliderVal = GUI.HorizontalSlider(new Rect(labelW + ColGap, cy + (rh - 16f) * 0.5f, sliderW, 16f), (float)cur, dial.min, dial.max);
                        int next = Mathf.RoundToInt(sliderVal);
                        if (next != cur) dial.field.SetValue(colony, next);
                        GUI.Label(new Rect(labelW + ColGap + sliderW + ColGap, cy, valueW, rh), next.ToString(), small);
                    }
                    else // float
                    {
                        float cur = (float)dial.field.GetValue(colony);
                        float next = GUI.HorizontalSlider(new Rect(labelW + ColGap, cy + (rh - 16f) * 0.5f, sliderW, 16f), cur, dial.min, dial.max);
                        if (!Mathf.Approximately(next, cur)) dial.field.SetValue(colony, next);
                        GUI.Label(new Rect(labelW + ColGap + sliderW + ColGap, cy, valueW, rh), next.ToString("F4"), small);
                    }

                    if (isBB) GUI.color = savedColor;
                    cy += rh + RowGap;
                }
                cy += SectionGap;
            }

            GUI.color = savedColor;
            GUI.EndScrollView();
        }

        void DrawVirus(float x, float y, float w)
        {
            if (colony == null) { GUI.Label(new Rect(x, y, w, RowHeight), "<color=#67727f>no colony</color>", small); return; }
            EnsureStyles();

            float rh = RowHeight;
            float cy = y;

            // ── Header ──────────────────────────────────────────────────────────────
            GUI.Label(new Rect(x, cy, w, head.fontSize + 6f), "<b>VIRAL DYNAMICS</b>", head);
            cy += head.fontSize + 10f;

            var v = colony.Virus;

            // ── Inactive notice ─────────────────────────────────────────────────────
            if (v.virulenceA <= 0f)
            {
                GUI.Label(new Rect(x, cy, w, rh * 2f),
                    "<color=#67727f>virus inactive — set <b>virulenceA</b> > 0 in the TUNE tab to enable</color>", small);
                cy += rh * 2f + RowGap;
            }

            // ── Charts ──────────────────────────────────────────────────────────────
            // Left: avg viral load over time.  Right: lysis/sec + virulenceA (context overlay).
            float savedGridTop = gridTop; gridTop = cy;
            Rect loadRect  = GraphRect(x, cy, w, 0, 2, 0, 2);
            Rect lysisRect = GraphRect(x, cy, w, 1, 2, 0, 2);
            gridTop = savedGridTop;

            DrawGraphHover(loadRect, txVirusLoad,
                "avg viral load  <color=#cc66ff>per host cell</color>  <color=#67727f>(0 = no active hosts)</color>",
                60, (sVirusLoad, "load"));

            DrawGraphHover(lysisRect, txVirusLysis,
                "lysis/sec  <color=#ff7373>deaths</color>  ·  virulence dial  <color=#ffc933>virulenceA</color>",
                61, (sVirusLysis, "lysis/s"), (sVirusVirulence, "virulenceA"));

            cy += ChartRowHeight(2) + RowGap;

            // ── Snapshot readout ────────────────────────────────────────────────────
            GUI.Label(new Rect(x, cy, w, rh),
                $"  <color=#cc66ff>avg load</color> <b>{v.avgLoad:F3}</b>   " +
                $"<color=#ff7373>lysis/s</color> <b>{v.lysisPerSec:F3}</b>   " +
                $"<color=#ffc933>virulenceA</color> <b>{v.virulenceA:F3}</b>   " +
                "<color=#67727f>(snapshot from last 8s window)</color>", small);
        }

        void DrawSpeciation(float x, float y, float w)
        {
            if (colony == null) { GUI.Label(new Rect(x, y, w, RowHeight), "<color=#67727f>no colony</color>", small); return; }
            EnsureStyles();

            float rh = RowHeight;
            float cy = y;

            // ── Header ──────────────────────────────────────────────────────────────
            GUI.Label(new Rect(x, cy, w, head.fontSize + 6f), "<b>SPECIATION</b>", head);
            cy += head.fontSize + 10f;

            if (sSpeciesClusters.vmax < 0.5f && colony.SpeciesLiveClusters == 0)
            {
                GUI.Label(new Rect(x, cy, w, rh * 2f),
                    "<color=#67727f>warming up — waiting for first [BINS] census window…</color>", small);
                return;
            }

            // ── Charts ──────────────────────────────────────────────────────────────
            // Left: live species count (lineage-true). Right: turnover (new species vs extinctions per 8s).
            float savedGridTop = gridTop; gridTop = cy;
            Rect countRect = GraphRect(x, cy, w, 0, 2, 0, 2);
            Rect churnRect = GraphRect(x, cy, w, 1, 2, 0, 2);
            gridTop = savedGridTop;

            DrawGraphHover(countRect, txSpeciesCount,
                "species count  <color=#66e5db>established lineages</color>  <color=#67727f>(≥ minPop members; incipient buds promote in)</color>",
                62, (sSpeciesClusters, "species"));

            DrawGraphHover(churnRect, txSpeciesChurn,
                "turnover / 8s  <color=#73d973>buds</color> / <color=#e67366>extinctions</color>",
                63, (sSpeciesBuds, "buds"), (sSpeciesExtinct, "extinct"));

            cy += ChartRowHeight(2) + RowGap;

            // ── Snapshot readout ────────────────────────────────────────────────────
            GUI.Label(new Rect(x, cy, w, rh),
                $"  <color=#66e5db>established species</color> <b>{colony.SpeciesLiveClusters}</b>  <color=#67727f>+{colony.SpeciesIncipient} incipient</color>   " +
                $"<color=#e6cc66>lineage fidelity</color> <b>{colony.SpeciesInheritPct:F0}%</b>   " +
                $"<color=#73d973>buds</color> <b>{colony.SpeciesBudsWindow}</b>   " +
                $"<color=#e67366>extinct</color> <b>{colony.SpeciesExtinctWindow}</b>   " +
                "<color=#67727f>(last 8s — offspring inherit their parent's species; a bud = real divergence past the cosine threshold)</color>", small);
        }

        void DrawSpatial(float x, float y, float w)
        {
            if (colony == null) { GUI.Label(new Rect(x, y, w, RowHeight), "<color=#67727f>no colony</color>", small); return; }
            EnsureStyles();

            float rh = RowHeight;
            float cy = y;

            // ── Header ──────────────────────────────────────────────────────────────
            GUI.Label(new Rect(x, cy, w, head.fontSize + 6f), "<b>SPATIAL</b>", head);
            cy += head.fontSize + 10f;

            int n = colony.SpatialGridN;
            if (n == 0)
            {
                GUI.Label(new Rect(x, cy, w, rh * 2f),
                    "<color=#67727f>warming up — grid not yet initialised…</color>", small);
                return;
            }

            // ── Lazy allocation ──────────────────────────────────────────────────────
            int cells = n * n;
            if (_spatialBufCrowd == null || _spatialBufCrowd.Length != cells)
            {
                _spatialBufCrowd  = new float[cells];
                _spatialBufVirus  = new float[cells];
                heatPx            = new Color32[cells];
                heatCrowd = new Texture2D(n, n, TextureFormat.RGBA32, false)
                    { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                heatVirus = new Texture2D(n, n, TextureFormat.RGBA32, false)
                    { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                _spatialRefreshAcc = 999f;   // force immediate refresh on first draw

                // Geography overlay: classify each cell once (the coastline is static). coast = a sea cell with a
                // land 4-neighbour, drawn as a 1-cell ring on the seaward side so the continents read clearly.
                _coastMask = new byte[cells];
                for (int i = 0; i < cells; i++)
                {
                    if (!colony.IsOceanCell(i)) { _coastMask[i] = 1; continue; }   // land
                    int ix = i % n, iz = i / n;
                    bool coast = (ix > 0     && !colony.IsOceanCell(i - 1)) ||
                                 (ix < n - 1 && !colony.IsOceanCell(i + 1)) ||
                                 (iz > 0     && !colony.IsOceanCell(i - n)) ||
                                 (iz < n - 1 && !colony.IsOceanCell(i + n));
                    _coastMask[i] = (byte)(coast ? 2 : 0);
                }

                // Geography base (minimap palette): sample the WorldSampler once at n×n resolution.
                // Depth-graded blue for ocean, Biome() palette for land — identical to Minimap.Build().
                // 65k samples run once and are cached; result drives the heat-overlay blend below.
                {
                    var world = FindFirstObjectByType<InfiniteWorld>();
                    if (world != null)
                    {
                        _geoSampler   = world.Sampler;
                        _geoWorldSize = _geoSampler.Settings.worldSize;
                        _geoBase = new Color32[cells];
                        for (int i = 0; i < cells; i++)
                        {
                            int gix = i % n, giz = i / n;
                            float gx = (gix + 0.5f) / n * _geoWorldSize;
                            float gz = (giz + 0.5f) / n * _geoWorldSize;
                            var sm = _geoSampler.Sample(gx, gz);
                            _geoBase[i] = (sm.isWater && sm.waterLevel < 2f)
                                ? (Color32)Color.Lerp(new Color(0.32f, 0.6f, 0.85f), new Color(0.03f, 0.12f, 0.4f), Mathf.Clamp01(sm.waterDepth))
                                : SpatialBiome(sm.temperature, sm.moisture, sm.height);
                        }
                    }
                }

                // Side-view alloc: fixed-dimension, independent of plankton grid n.
                // Allocated alongside the top-down maps so a single _spatialRefreshAcc=999 forces all three to refresh together.
                _spatialBufSide = new float[SideNX * SideNDepth];
                _sideHeatPx     = new Color32[SideNX * SideNDepth];
                heatSide = new Texture2D(SideNX, SideNDepth, TextureFormat.RGBA32, false)
                    { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            }
            bool hasGeo     = _coastMask != null && _coastMask.Length == cells;
            bool hasGeoBase = _geoBase  != null && _geoBase.Length  == cells;

            // ── Throttled refresh (~2 Hz) ────────────────────────────────────────────
            _spatialRefreshAcc += Time.deltaTime;
            if (_spatialRefreshAcc >= 0.5f)
            {
                _spatialRefreshAcc = 0f;

                // -- Crowding heatmap --
                if (colony.ReadPreyMass(_spatialBufCrowd))
                {
                    float maxVal = 0f;
                    for (int i = 0; i < cells; i++) if (_spatialBufCrowd[i] > maxVal) maxVal = _spatialBufCrowd[i];
                    float inv = maxVal > 1e-6f ? 1f / maxVal : 0f;
                    for (int i = 0; i < cells; i++)
                    {
                        float t = _spatialBufCrowd[i] * inv;
                        if (hasGeoBase)
                            heatPx[i] = (hasGeo && _coastMask[i] == 1)
                                ? _geoBase[i]                                                   // land: show biome colour unchanged
                                : Color32.Lerp(_geoBase[i], _heatHotCol, t * 0.85f);            // ocean: geo base + warm heat overlay
                        else
                            heatPx[i] = hasGeo ? SpatialPixel(_coastMask[i], t) : HeatColor(t);
                    }
                    heatCrowd.SetPixels32(heatPx);
                    heatCrowd.Apply();
                }

                // -- Virus load heatmap --
                if (colony.ReadVirusLoad(_spatialBufVirus))
                {
                    float maxVal = 0f;
                    for (int i = 0; i < cells; i++) if (_spatialBufVirus[i] > maxVal) maxVal = _spatialBufVirus[i];
                    float inv = maxVal > 1e-6f ? 1f / maxVal : 0f;
                    for (int i = 0; i < cells; i++)
                    {
                        float t = _spatialBufVirus[i] * inv;
                        if (hasGeoBase)
                            heatPx[i] = (hasGeo && _coastMask[i] == 1)
                                ? _geoBase[i]                                                   // land: show biome colour unchanged
                                : Color32.Lerp(_geoBase[i], _heatHotCol, t * 0.85f);            // ocean: geo base + warm heat overlay
                        else
                            heatPx[i] = hasGeo ? SpatialPixel(_coastMask[i], t) : HeatColor(t);
                    }
                    heatVirus.SetPixels32(heatPx);
                    heatVirus.Apply();
                }

                // -- Side-view heatmap (depth × east-west, creature mass) --
                // Surface-at-top: Unity texture row 0 = bottom, so depth bin d=0 (surface) maps to
                // texture row (SideNDepth - 1) via texRow = SideNDepth - 1 - d.
                if (_spatialBufSide != null && heatSide != null &&
                    colony.ReadSideView(_spatialBufSide, SideNX, SideNDepth))
                {
                    float maxVal = 0f;
                    int sideTotal = SideNX * SideNDepth;
                    for (int i = 0; i < sideTotal; i++) if (_spatialBufSide[i] > maxVal) maxVal = _spatialBufSide[i];
                    float inv = maxVal > 1e-6f ? 1f / maxVal : 0f;
                    for (int d = 0; d < SideNDepth; d++)
                    {
                        int texRow = SideNDepth - 1 - d;   // flip: d=0 (surface) → top of displayed image
                        for (int xi = 0; xi < SideNX; xi++)
                            _sideHeatPx[texRow * SideNX + xi] = HeatColor(_spatialBufSide[d * SideNX + xi] * inv);
                    }
                    heatSide.SetPixels32(_sideHeatPx);
                    heatSide.Apply();
                }
            }

            // ── Layout: two equal heatmap tiles side by side ─────────────────────────
            float tileW  = (w - 24f) * 0.5f;   // 24px gap between the two maps
            float tileH  = tileW;               // square
            float labelH = rh;

            Rect leftLabel  = new Rect(x,               cy, tileW, labelH);
            Rect rightLabel = new Rect(x + tileW + 24f, cy, tileW, labelH);
            cy += labelH;

            Rect leftRect  = new Rect(x,               cy, tileW, tileH);
            Rect rightRect = new Rect(x + tileW + 24f, cy, tileW, tileH);

            GUI.Label(leftLabel,  "<b>crowding</b>  <color=#67727f>(creature mass / cell)</color>",  small);
            GUI.Label(rightLabel, "<b>virus load</b>  <color=#67727f>(avLoad / cell)</color>",       small);

            if (heatCrowd != null) GUI.DrawTexture(leftRect,  heatCrowd, ScaleMode.ScaleToFit, false);
            if (heatVirus != null) GUI.DrawTexture(rightRect, heatVirus, ScaleMode.ScaleToFit, false);

            // ── Player locator + minimap view-box (both top-down tiles) ─────────────────
            // Drawn in screen space after the textures, Repaint-only.
            // u = world-x fraction, v = world-z fraction; GUI-y is flipped so v=0 (south) → rect bottom.
            if (Event.current.type == EventType.Repaint && fpc != null && _geoWorldSize > 0f)
            {
                var   pos     = fpc.transform.position;
                float pu      = Mathf.Repeat(pos.x / _geoWorldSize, 1f);
                float pv      = Mathf.Repeat(pos.z / _geoWorldSize, 1f);

                float heading = 0f;
                var   cam     = Camera.main;
                if (cam != null) { var f = cam.transform.forward; heading = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }

                var prevColor = GUI.color;
                var prevMtx   = GUI.matrix;

                // Draw on both tiles (left = crowding, right = virus load).
                for (int pass = 0; pass < 2; pass++)
                {
                    var   tr  = pass == 0 ? leftRect : rightRect;
                    float mx2 = tr.x + pu * tr.width;
                    float my2 = tr.y + (1f - pv) * tr.height;

                    // Heading stem: thin vertical bar rotated to camera heading, pointing forward.
                    GUI.color  = new Color(1f, 0.95f, 0.3f, 0.9f);
                    GUI.matrix = prevMtx;
                    GUIUtility.RotateAroundPivot(heading, new Vector2(mx2, my2));
                    GUI.DrawTexture(new Rect(mx2 - 1.5f, my2 - 13f, 3f, 13f), Texture2D.whiteTexture);
                    GUI.matrix = prevMtx;

                    // Player dot (bright yellow, centred on world position).
                    GUI.color = new Color(1f, 0.95f, 0.3f, 1f);
                    GUI.DrawTexture(new Rect(mx2 - 4f, my2 - 4f, 8f, 8f), Texture2D.whiteTexture);

                    // View-box: outlined rectangle matching the minimap's zoom crop (zoom = 0.38f).
                    const float zoom2 = 0.38f;
                    float vbW = zoom2 * tr.width;
                    float vbH = zoom2 * tr.height;
                    float vbX = mx2 - vbW * 0.5f;
                    float vbY = my2 - vbH * 0.5f;
                    const float bw = 1.5f;
                    GUI.color = new Color(1f, 1f, 1f, 0.7f);
                    GUI.DrawTexture(new Rect(vbX,             vbY,             vbW, bw),  Texture2D.whiteTexture);
                    GUI.DrawTexture(new Rect(vbX,             vbY + vbH - bw,  vbW, bw),  Texture2D.whiteTexture);
                    GUI.DrawTexture(new Rect(vbX,             vbY,             bw,  vbH), Texture2D.whiteTexture);
                    GUI.DrawTexture(new Rect(vbX + vbW - bw,  vbY,             bw,  vbH), Texture2D.whiteTexture);
                }

                GUI.color  = prevColor;
                GUI.matrix = prevMtx;
            }

            // Click-to-warp: clicking either top-down tile flies you to that world XZ at your current altitude.
            // Inverse of the player-locator mapping above (u = world-x fraction, v = world-z fraction, GUI-y flipped).
            var spEv = Event.current;
            if (spEv.type == EventType.MouseDown && spEv.button == 0 && _geoWorldSize > 0f && colony != null)
            {
                Rect hit = leftRect.Contains(spEv.mousePosition)  ? leftRect
                         : rightRect.Contains(spEv.mousePosition) ? rightRect
                         : default;
                if (hit.width > 0f)
                {
                    float u =       (spEv.mousePosition.x - hit.x) / hit.width;
                    float v = 1f -  (spEv.mousePosition.y - hit.y) / hit.height;
                    colony.WarpToPosition(u * _geoWorldSize, v * _geoWorldSize);
                    spEv.Use();   // consume so the click doesn't fall through to other tab controls
                }
            }

            cy += tileH + 10f;

            // ── Side-view heatmap: depth (vertical) × east-west (horizontal) ─────────
            // Height is proportional to the aspect ratio of the side-view texture so pixels
            // aren't too squashed; clamped to a readable minimum of 3 × RowHeight.
            float sideH = Mathf.Max(rh * 3f, (float)SideNDepth / SideNX * w);
            GUI.Label(new Rect(x, cy, w, rh),
                "<b>side view</b>  <color=#67727f>(depth × east–west · creature mass · surface=top)</color>",
                small);
            cy += rh;
            if (heatSide != null) GUI.DrawTexture(new Rect(x, cy, w, sideH), heatSide, ScaleMode.StretchToFill, false);
            cy += sideH + 8f;

            // ── Legend (below all three maps) ────────────────────────────────────────
            GUI.Label(new Rect(x, cy, w, rh),
                "<color=#67727f>minimap palette · heat = warm overlay · ▢ = minimap view, • = you  ·  side-view: depthSpan = pressDepth (180 m)  ·  ~2 Hz  ·  grid " + n + "×" + n + "</color>",
                small);
        }

        // Geography overlay colours (SPATIAL): land = neutral slate, coast = light steel-blue outline.
        static readonly Color32 _landCol    = new Color32(64,  68,  76,  255);
        static readonly Color32 _coastCol   = new Color32(165, 200, 225, 255);
        // Heat overlay target: deep red, blended over the geo base for ocean cells in the heatmaps.
        static readonly Color32 _heatHotCol = new Color32(235, 60,  40,  255);
        // One SPATIAL pixel: land/coast geography overrides the heat ramp; open sea shows the heat value.
        static Color32 SpatialPixel(byte mask, float t) => mask == 1 ? _landCol : mask == 2 ? _coastCol : HeatColor(t);

        // Heat ramp: 0 → dark blue, 0.5 → yellow-green, 1 → red.  Piecewise lerp; no GC; static so OnGUI can call it.
        static Color32 HeatColor(float t)
        {
            t = t < 0f ? 0f : t > 1f ? 1f : t;
            if (t < 0.5f)
            {
                float s = t * 2f;   // 0..1 over first half
                // dark blue (10,16,40) → yellow-green (180,220,40)
                return new Color32(
                    (byte)Mathf.RoundToInt(10  + s * 170f),
                    (byte)Mathf.RoundToInt(16  + s * 204f),
                    (byte)40,
                    255);
            }
            else
            {
                float s = (t - 0.5f) * 2f;   // 0..1 over second half
                // yellow-green (180,220,40) → red (230,60,40)
                return new Color32(
                    (byte)Mathf.RoundToInt(180 + s *  50f),
                    (byte)Mathf.RoundToInt(220 - s * 160f),
                    (byte)40,
                    255);
            }
        }

        // Biome palette for the SPATIAL geo base — verbatim copy of Minimap.Biome (private static there).
        // Returns the land biome colour for a given temperature / moisture / height sample.
        static Color32 SpatialBiome(float t, float m, float h)
        {
            Color c;
            if      (h > 95f)   c = new Color(0.95f, 0.95f, 0.97f);
            else if (t < 0.34f) c = new Color(0.78f, 0.80f, 0.82f);
            else if (t > 0.66f) c = m < 0.33f ? new Color(0.82f, 0.73f, 0.46f)
                                    : m > 0.60f ? new Color(0.13f, 0.42f, 0.14f)
                                                : new Color(0.62f, 0.60f, 0.30f);
            else                c = m < 0.35f ? new Color(0.55f, 0.62f, 0.34f)
                                    : m > 0.60f ? new Color(0.24f, 0.48f, 0.24f)
                                                : new Color(0.40f, 0.58f, 0.30f);
            return (Color32)c;
        }

        // Rebuild ECONOMY readout CachedText (supply-vs-demand + CapRatios). Called on epoch edge.
    }
}
