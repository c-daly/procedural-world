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
        static readonly string[] tabNames = { "POPULATION", "MORPHOLOGY", "TRAITS", "PLANTS", "RADIATION", "OUTLIERS", "ECONOMY", "LOG", "MOBILITY", "TUNE", "VIRUS", "SPECIATION", "SPATIAL", "DASHBOARD" };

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
            s.epochSeconds = 0.5f;   // AnalyticsEpoch cadence (matches the 0.5s colony scan clock)
            return s;
        }

        // --- Plot-builder dashboards: config store (user JSON file or code defaults) + pooled render targets ---
        DashboardStore _store;
        int _activeDash;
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

            // Toolbar: one button per saved dashboard, then + plot / + dash / save.
            float bx = x, rh = RowHeight;
            for (int i = 0; i < _store.dashboards.Count; i++)
            {
                string nm = _store.dashboards[i].name;
                var gc = new GUIContent(i == _activeDash ? "<b><color=#9fe0ff>" + nm + "</color></b>" : "<color=#9aa6b2>" + nm + "</color>");
                float bw = body.CalcSize(gc).x + 24f;
                if (GUI.Button(new Rect(bx, y, bw, rh), gc, tabBtn)) { _activeDash = i; EnsureMetricSeries(); }
                bx += bw;
            }
            bx += 16f;
            if (GUI.Button(new Rect(bx, y, 96f, rh), "<color=#8cffa6>+ plot</color>", tabBtn)) OpenPlotEditor(-1); bx += 100f;
            if (GUI.Button(new Rect(bx, y, 96f, rh), "+ dash", tabBtn)) AddDashboard(); bx += 100f;
            if (GUI.Button(new Rect(bx, y, 70f, rh), "save", tabBtn)) SaveStore();
            float gy = y + rh + SectionGap;

            var dash = _store.dashboards[_activeDash];
            var plots = dash.plots;
            if (plots.Count == 0) { GUI.Label(new Rect(x, gy, w, 40f), "empty dashboard — click <color=#8cffa6>+ plot</color> to add one", small); return; }

            int cols = Mathf.Max(1, dash.columns);
            int rows = (plots.Count + cols - 1) / cols;
            EnsurePlotTargets(plots.Count);
            float savedGridTop = gridTop; gridTop = gy;   // size grid rows from gy downward (shared convention)
            int pendingRemove = -1;
            for (int idx = 0; idx < plots.Count; idx++)
            {
                Rect cell = GraphRect(x, gy, w, idx % cols, cols, idx / cols, rows);
                DrawPlotOnGrid(idx, cell, plots[idx]);
                // Per-plot controls (top-right of the cell).
                float cbw = 48f, cbh = lbl.fontSize + 6f;
                if (GUI.Button(new Rect(cell.xMax - cbw * 2f - 4f, cell.y, cbw, cbh), "edit", tabBtn)) OpenPlotEditor(idx);
                if (GUI.Button(new Rect(cell.xMax - cbw, cell.y, cbw, cbh), "<color=#ff8080>x</color>", tabBtn)) pendingRemove = idx;
            }
            gridTop = savedGridTop;
            if (pendingRemove >= 0 && pendingRemove < plots.Count) { plots.RemoveAt(pendingRemove); SaveStore(); }
        }

        void AddDashboard()
        {
            _store.dashboards.Add(new PlotDashboard { name = "Dashboard " + (_store.dashboards.Count + 1), columns = 2 });
            _activeDash = _store.dashboards.Count - 1;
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
            Life.PlotRenderers.DrawHistogram(_plotTex[slot], _plotPx[slot], _dimX, p.options.bins);
            _plotHdr.Clear();
            _plotHdr.Append(string.IsNullOrEmpty(p.title) ? DimLabel(p.keys[0]) : p.title);
            _plotHdr.Append("  <color=#67727f>").Append(FilterLabel(p)).Append(" · n=").Append(_dimX.Count).Append("</color>");
            Graph.Draw(cell, _plotTex[slot], lbl, _plotHdr.ToString());
        }

        void DrawPlotScatter(int slot, Rect cell, Plot p)
        {
            if (p.keys.Count < 2) { GUI.Label(new Rect(cell.x, cell.y, cell.width, 30f), "scatter — pick X and Y (edit)", small); return; }
            var view = colony as Life.IColonyView;
            Life.DimensionCollector.Collect2(view, p.keys[0], p.keys[1], p.filterMode, p.filterArg, _dimX, _dimY);
            Life.PlotRenderers.DrawScatter(_plotTex[slot], _plotPx[slot], _dimX, _dimY);
            _plotHdr.Clear();
            _plotHdr.Append(string.IsNullOrEmpty(p.title) ? (DimLabel(p.keys[1]) + " vs " + DimLabel(p.keys[0])) : p.title);
            _plotHdr.Append("  <color=#67727f>").Append(FilterLabel(p)).Append(" · n=").Append(_dimX.Count).Append("</color>");
            Graph.Draw(cell, _plotTex[slot], lbl, _plotHdr.ToString());
        }

        static string DimLabel(string key)
        {
            foreach (var d in Life.AnalyticsRegistry.DimensionDefs) if (d.key == key) return d.label;
            return key;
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
                    title = s.title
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

            float ew = Mathf.Min(820f, Screen.width - 80f);
            float eh = Mathf.Min(Screen.height - 80f, 680f);
            var area = new Rect((Screen.width - ew) / 2f, (Screen.height - eh) / 2f, ew, eh);
            GUI.color = new Color(0.07f, 0.10f, 0.14f, 0.99f);
            GUI.DrawTexture(area, Texture2D.whiteTexture);
            GUI.color = prev;

            GUILayout.BeginArea(new Rect(area.x + 18f, area.y + 16f, area.width - 36f, area.height - 32f));
            GUILayout.Label(_editIndex >= 0 ? "<b>Edit plot</b>" : "<b>New plot</b>", head);

            // Type
            GUILayout.BeginHorizontal();
            GUILayout.Label("Type", lbl, GUILayout.Width(70f));
            if (GUILayout.Button(_editDraft.type == PlotType.Line ? "[Line]" : "Line", tabBtn)) SetDraftType(PlotType.Line);
            if (GUILayout.Button(_editDraft.type == PlotType.Histogram ? "[Histogram]" : "Histogram", tabBtn)) SetDraftType(PlotType.Histogram);
            if (GUILayout.Button(_editDraft.type == PlotType.Scatter ? "[Scatter]" : "Scatter", tabBtn)) SetDraftType(PlotType.Scatter);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // Series / dimension menu (categorized)
            GUILayout.Label(_editDraft.type == PlotType.Line ? "Series (metrics — pick one or more)"
                          : _editDraft.type == PlotType.Scatter ? "Dimensions (pick X then Y)" : "Dimension (pick one)", small);
            _editSeriesScroll = GUILayout.BeginScrollView(_editSeriesScroll, GUILayout.Height(eh * 0.42f));
            var defs = _editDraft.type == PlotType.Line ? Life.AnalyticsRegistry.MetricDefs : Life.AnalyticsRegistry.DimensionDefs;
            Life.SeriesCategory lastCat = (Life.SeriesCategory)(-1); bool firstCat = true;
            foreach (var d in defs)
            {
                if (firstCat || d.category != lastCat) { GUILayout.Label("<color=#67727f>" + d.category + "</color>", small); lastCat = d.category; firstCat = false; }
                bool sel = _editDraft.keys.Contains(d.key);
                string mark = "     ";
                if (sel) mark = _editDraft.type == PlotType.Scatter ? (_editDraft.keys.IndexOf(d.key) == 0 ? "[X]  " : "[Y]  ") : "[+]  ";
                string col = sel ? "#9fe0ff" : "#c8ccd2";
                if (GUILayout.Button("<color=" + col + ">" + mark + d.label + "</color>   <color=#5a6470>" + d.key + "</color>", tabBtn))
                    ToggleDraftKey(d.key);
            }
            GUILayout.EndScrollView();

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

            // Options
            GUILayout.BeginHorizontal();
            if (_editDraft.type == PlotType.Line)
                _editDraft.options.normalize = GUILayout.Toggle(_editDraft.options.normalize, " normalize each series", body);
            if (_editDraft.type == PlotType.Histogram)
            {
                GUILayout.Label("bins " + _editDraft.options.bins, lbl, GUILayout.Width(90f));
                _editDraft.options.bins = Mathf.RoundToInt(GUILayout.HorizontalSlider(_editDraft.options.bins, 4f, 64f, GUILayout.Width(220f)));
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // Title
            GUILayout.BeginHorizontal();
            GUILayout.Label("Title", lbl, GUILayout.Width(70f));
            _editDraft.title = GUILayout.TextField(_editDraft.title ?? "", GUILayout.Width(360f));
            GUILayout.Label("<color=#67727f>(optional; blank = auto)</color>", small);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.Space(10f);
            GUILayout.BeginHorizontal();
            int need = _editDraft.type == PlotType.Scatter ? 2 : 1;
            bool canSave = _editDraft.keys.Count >= need;
            GUI.enabled = canSave;
            if (GUILayout.Button(_editIndex >= 0 ? "Save changes" : "Add plot", GUILayout.Width(150f))) CommitDraft();
            GUI.enabled = true;
            if (GUILayout.Button("Cancel", GUILayout.Width(110f))) _editorOpen = false;
            if (!canSave) GUILayout.Label("<color=#c98a5a>  pick " + need + " " + (need == 1 ? "series" : "dimensions") + "</color>", small);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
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
            RebuildCachedText();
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
                case 0: RenderPopulationTextures();  break;   // audit #12: only these textures rebuilt this epoch
                case 1: RenderMorphologyTextures();  break;
                case 2: RenderTraitsTextures();      break;
                case 3: RenderPlantsTextures(); break;
                // 4 RADIATION: no graph textures; census rows drawn from cached colony data
                // 5 OUTLIERS: coming soon
                case 6: RenderEconomyTextures();     break;
                // 7 LOG: no graph textures (virtualized row draw reads pre-formatted disp strings)
                case 8: RenderMobilityTextures();    break;
                case 10: RenderVirusTextures();      break;
                case 11: RenderSpeciationTextures(); break;
            }
        }

        void RenderPopulationTextures()
        {
            float popMax = Mathf.Max(sPop.vmax, 1f);
            Graph.Render(txPop, pxPop, (sPop, Color.white, popMax));
            Graph.Render(txNiche, pxNiche, (sDrift, new Color(0.5f, 1f, 0.6f), popMax), (sRift, new Color(1f, 0.62f, 0.3f), popMax), (sSnow, new Color(0.82f, 0.85f, 0.92f), popMax));
            float rMax = Mathf.Max(sBirthRate.vmax, sDeathRate.vmax, 1f);
            Graph.Render(txVital, pxVital, (sBirthRate, new Color(0.5f, 1f, 0.6f), rMax), (sDeathRate, new Color(1f, 0.5f, 0.5f), rMax));
            // deaths-by-cause: 5 causes — starve / pred / press / age / lysis (virus).
            float cMax = Mathf.Max(sStarve.vmax, sPred.vmax, sPress.vmax, sSenesce.vmax, sLysis.vmax, 1f);
            Graph.Render(txCause, pxCause,
                (sStarve,  new Color(0.8f, 0.8f, 0.4f), cMax),
                (sPred,    new Color(1f,   0.6f, 0.3f), cMax),
                (sPress,   new Color(0.6f, 0.7f, 1f),  cMax),
                (sSenesce, new Color(0.79f,0.63f,1f),  cMax),
                (sLysis,   new Color(1f,   0.38f,0.5f), cMax));
            // avg-lifespan trend (sLife is fed in PushAllSeries; was never rendered before).
            Graph.Render(txLife, pxLife, (sLife, new Color(0.7f, 0.85f, 1f), Mathf.Max(sLife.vmax, 1f)));
            // Birth composition: 3-line chart (photic green / vent orange / snow grey). Auto-scale.
            float bcMax = Mathf.Max(sBirthPhotic.vmax, sBirthVent.vmax, sBirthSnow.vmax, 1f);
            Graph.Render(txBirthComp, pxBirthComp,
                (sBirthPhotic, new Color(0.5f,  1f,    0.6f),  bcMax),
                (sBirthVent,   new Color(1f,    0.62f, 0.3f),  bcMax),
                (sBirthSnow,   new Color(0.82f, 0.85f, 0.92f), bcMax));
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
            float trMax = Mathf.Max(sEye.vmax, sPhoto.vmax, sChemo.vmax, 0.1f);   // low floor -> the windowed vmax fills the cell (0..1 traits often sit in 0..0.3)
            Graph.Render(txTrophy, pxTrophy,
                (sEye,   new Color(0.7f, 0.9f, 1f),  trMax),
                (sPhoto, new Color(1f,   0.95f,0.5f),trMax),
                (sChemo, new Color(0.6f, 1f,   0.7f),trMax));
            // DARK SENSES: smell / lateral line / electroreception / baroreception
            float dkMax = Mathf.Max(sSmell.vmax, sLateral.vmax, sElectro.vmax, sBaro.vmax, 0.1f);   // low floor -> dark-sense traits (0..0.3) fill the cell instead of squashing under a 1.0 axis
            Graph.Render(txDark, pxDark,
                (sSmell,   new Color(0.8f, 0.6f, 1f),  dkMax),
                (sLateral, new Color(0.5f, 0.85f,0.9f),dkMax),
                (sElectro, new Color(1f,   0.85f,0.4f),dkMax),
                (sBaro,    new Color(0.6f, 0.7f, 0.85f),dkMax));
            // survival kit: detox / pressure tolerance
            float enMax = Mathf.Max(sDetox.vmax, sPressTrait.vmax, 0.1f);   // low floor -> survival traits fill the cell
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
            // Carrying-capacity drift (graphId 70): fixed vmax 2f — 1.0 sits mid-chart, drift above/below visible.
            Graph.Render(txCap, pxCap,
                (sCapD, new Color(0.5f,  1f,    0.6f),  2f),
                (sCapR, new Color(1f,    0.62f, 0.3f),  2f),
                (sCapS, new Color(0.75f, 0.78f, 0.85f), 2f));
        }

        void RenderMobilityTextures()
        {
            // Diet-mix stacked area: photo (green) / vent chemo (orange) / bacteria (amber) / snow (grey) / hunt (red), bottom to top.
            Graph.RenderStacked(txMobDiet, pxMobDiet,
                (sMobPhoto,    new Color(0.4f,  0.85f, 0.5f)),   // photo+deep — green
                (sMobVent,     new Color(1f,    0.62f, 0.2f)),   // vent chemo (symbiosis) — orange
                (sMobBacteria, new Color(0.85f, 0.72f, 0.3f)),   // bacteria mat-grazing — amber
                (sMobSnow,     new Color(0.72f, 0.75f, 0.82f)),  // snow/detritus — cool grey
                (sMobHunt,     new Color(1f,    0.35f, 0.35f))); // hunting — red
            // Switch% line chart (auto-scaled so a run with rare crossings isn't a flat-zero)
            Graph.Render(txMobSwitch, pxMobSwitch,
                (sMobSwitch, new Color(0.62f, 0.88f, 1f), Mathf.Max(sMobSwitch.vmax, 1f)));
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
                        // Establishment gate uses the R1 one-way latch (Species.established) set by OceanColony.
                        // Incipient = latch never yet fired (never reached minPop); dim + tag them, don't hide.
                        bool established = s.established;
                        string hex = !established ? "6b7682" : (s.vent ? "ff9e4d" : "8cffa6");
                        var sb = ct.Begin(epoch);
                        sb.Append("<color=#"); sb.Append(hex); sb.Append(">");
                        sb.Append(s.genus); sb.Append(" "); sb.Append(s.species);
                        sb.Append("</color> <b>×"); sb.Append(s.count); sb.Append("</b>  ");
                        if (!established) sb.Append("<color=#5a6470>(incipient)</color>");
                        else { sb.Append("<color=#9aa6b2>"); sb.Append(s.desc); sb.Append("</color>"); }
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
        void BuildAnimalDetailTip(Life.Species s, int epoch)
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
                case 0: DrawPopulation(x, y, w); break;
                case 1: DrawMorphology(x, y, w); break;
                case 2: DrawTraits(x, y, w); break;
                case 3: DrawPlants(x, y, w); break;
                case 4: DrawRadiation(x, y, w, mouse); break;
                case 5: DrawOutliers(x, y, w); break;
                case 6: DrawEconomy(x, y, w); break;
                case 7: DrawLog(x, y, w); break;
                case 8: DrawMobility(x, y, w); break;
                case 9: DrawTune(x, y, w);    break;
                case 10: DrawVirus(x, y, w);      break;
                case 11: DrawSpeciation(x, y, w); break;
                case 12: DrawSpatial(x, y, w);    break;
                case 13: DrawDashboard(x, y, w);  break;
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

        void DrawPopulation(float x, float y, float w)
        {
            // 2 cols × 4 rows: row0 totals/niche, row1 vitals/cause, row2 avg-lifespan/histogram, row3 birth composition.
            DrawGraphHover(GraphRect(x, y, w, 0, 2, 0, 4), txPop,   "total population",                                                                                          0,  (sPop, "pop"));
            DrawGraphHover(GraphRect(x, y, w, 1, 2, 0, 4), txNiche, "<color=#8cffa6>drifters</color> / <color=#ff9e4d>rifters</color> / <color=#d2d8e2>snow-eaters</color>",     1,  (sDrift, "drift"), (sRift, "rift"), (sSnow, "snow"));
            DrawGraphHover(GraphRect(x, y, w, 0, 2, 1, 4), txVital, "<color=#8cffa6>births</color> / <color=#ff8080>deaths</color> per 0.5s",                                    2,  (sBirthRate, "born"), (sDeathRate, "died"));
            DrawGraphHover(GraphRect(x, y, w, 1, 2, 1, 4), txCause, "deaths by cause — <color=#cccc66>starve</color> / <color=#ff9e4d>predation</color> / <color=#99b3ff>pressure</color> / <color=#c9a0ff>old age</color> / <color=#ff6080>lysis</color>", 3, (sStarve, "starve"), (sPred, "pred"), (sPress, "press"), (sSenesce, "age"), (sLysis, "lysis"));
            // Row 2: avg lifespan trend + lifespan histogram.
            DrawGraphHover(GraphRect(x, y, w, 0, 2, 2, 4), txLife, "average lifespan (s)", 4, (sLife, "lifespan"));
            DrawLifeHistogram(GraphRect(x, y, w, 1, 2, 2, 4));
            // Row 3: birth composition — births/sec by child guild (graphId 71).
            DrawGraphHover(GraphRect(x, y, w, 0, 2, 3, 4), txBirthComp,
                "births/s by guild — <color=#8cffa6>photic</color> / <color=#ff9e4d>vent</color> / <color=#d2d8e2>snow</color>",
                71, (sBirthPhotic, "photic"), (sBirthVent, "vent"), (sBirthSnow, "snow"));
        }

        // Lifespan histogram: stacked-by-cause bar diagram of colony.LifeHistogram.
        // Full range: covers ALL populated buckets (no clamp). Each bar stacks 5 cause segments.
        // Per-bucket hover: shows age range, total count, and per-cause breakdown via DrawTip.
        // Zero per-frame alloc when not hovered; tip string rebuilt only on bucket change.
        //
        // Cause colour key (matches DeathCauseNames order):
        //   0 starve     #cccc55  yellow
        //   1 hunted     #ff9e4d  orange
        //   2 pressure   #99b3ff  blue
        //   3 old age    #c9a0ff  purple
        //   4 lysis      #ff6080  pink-red
        static readonly Color[] _causeColors =
        {
            new Color(0.80f, 0.80f, 0.33f, 0.90f),  // 0 starve
            new Color(1.00f, 0.62f, 0.30f, 0.90f),  // 1 hunted
            new Color(0.60f, 0.70f, 1.00f, 0.90f),  // 2 pressure
            new Color(0.79f, 0.63f, 1.00f, 0.90f),  // 3 old age
            new Color(1.00f, 0.38f, 0.50f, 0.90f),  // 4 lysis
        };
        void DrawLifeHistogram(Rect r)
        {
            GUI.Label(new Rect(r.x, r.y, r.width, lbl.fontSize + 4f), "lifespan histogram <color=#67727f>(age at death, 5s buckets — full range)</color>", lbl);
            float topY = r.y + lbl.fontSize + 6f;
            float plotH = r.height - lbl.fontSize - 6f;
            var hist = colony != null ? colony.LifeHistogram : null;
            if (hist == null || hist.Count == 0 || plotH < 16f) return;
            int n = hist.Count;

            // Compute per-bucket totals to find the max (for bar height normalization).
            int maxTotal = 1;
            for (int i = 0; i < n; i++)
            {
                var bkt = hist[i]; int tot = 0;
                for (int c = 0; c < 5; c++) tot += bkt[c];
                if (tot > maxTotal) maxTotal = tot;
            }

            float labelBand = small.fontSize + 4f;   // axis label strip at bottom
            float barMaxH = Mathf.Max(plotH - labelBand, 8f);
            float slot = r.width / n;
            float barW = Mathf.Max(slot - 2f, 1f);

            var prevC = GUI.color;
            int hoveredBucket = -1;
            var mouse = _mouse;

            for (int i = 0; i < n; i++)
            {
                var bkt = hist[i];
                int tot = 0; for (int c = 0; c < 5; c++) tot += bkt[c];
                float totalH = barMaxH * ((float)tot / maxTotal);
                float bx = r.x + i * slot + 1f;
                float barBottom = topY + barMaxH;

                // Stacked segments drawn bottom-to-top in cause order.
                float segBottom = barBottom;
                for (int c = 0; c < 5; c++)
                {
                    if (bkt[c] <= 0) continue;
                    float segH = barMaxH * ((float)bkt[c] / maxTotal);
                    segBottom -= segH;
                    GUI.color = _causeColors[c];
                    GUI.DrawTexture(new Rect(bx, segBottom, barW, Mathf.Max(segH, 1f)), Texture2D.whiteTexture);
                }

                // Detect hover: the full bar column rect (from top of tallest bar to the bottom of the plot area).
                float colTop = topY + (barMaxH - totalH);
                var colRect = new Rect(bx, colTop, barW, totalH > 0f ? totalH : barMaxH);
                if (colRect.Contains(mouse) || (totalH <= 0f && new Rect(bx, topY, barW, barMaxH).Contains(mouse)))
                    hoveredBucket = i;
            }
            GUI.color = prevC;

            // Axis labels: 0s at left, last bucket start at right.
            float axisY = topY + barMaxH + 1f;
            float bs = Life.OceanColony.LifeBucketSeconds;
            GUI.Label(new Rect(r.x, axisY, slot * 3f, labelBand), "<color=#67727f>0s</color>", small);
            int lastBkt = n - 1;
            string lastLabel = $"<color=#67727f>{(int)(lastBkt * bs)}s</color>";
            GUI.Label(new Rect(r.x + slot * Mathf.Max(0, n - 3), axisY, slot * 3f + 20f, labelBand), lastLabel, small);

            // Cause colour legend: tiny chips + labels, right-aligned in the label band.
            {
                float chipW = small.fontSize - 2f, chipH = chipW;
                float lx = r.x + r.width;
                for (int c = 4; c >= 0; c--)
                {
                    string cname = Life.OceanColony.DeathCauseNames[c];
                    float textW = small.CalcSize(new GUIContent(cname)).x;
                    lx -= textW + chipW + 6f;
                    GUI.color = _causeColors[c];
                    GUI.DrawTexture(new Rect(lx, axisY + (labelBand - chipH) * 0.5f, chipW, chipH), Texture2D.whiteTexture);
                    GUI.color = prevC;
                    GUI.Label(new Rect(lx + chipW + 2f, axisY, textW + 4f, labelBand), cname, small);
                }
                GUI.color = prevC;
            }

            // Hover tooltip: rebuild tip string only when the hovered bucket changes (no per-frame alloc).
            if (hoveredBucket >= 0)
            {
                if (hoveredBucket != _lifeHistHoverBucket)
                {
                    _lifeHistHoverBucket = hoveredBucket;
                    var bkt = hist[hoveredBucket];
                    int tot = 0; for (int c = 0; c < 5; c++) tot += bkt[c];
                    int lo = (int)(hoveredBucket * bs), hi = (int)((hoveredBucket + 1) * bs);
                    _lifeHistTipSb.Clear();
                    _lifeHistTipSb.Append(lo).Append("–").Append(hi).Append(" s   total ").Append(tot);
                    bool first = true;
                    for (int c = 0; c < 5; c++)
                    {
                        if (bkt[c] <= 0) continue;
                        _lifeHistTipSb.Append(first ? "\n" : " · ");
                        _lifeHistTipSb.Append(Life.OceanColony.DeathCauseNames[c]).Append(' ').Append(bkt[c]);
                        first = false;
                    }
                    _lifeHistTipContent.text = _lifeHistTipSb.ToString();
                }
                DrawTip(mouse, _lifeHistTipContent, small);
            }
            else
            {
                _lifeHistHoverBucket = -1;   // reset so tip rebuilds fresh on next hover
            }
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
            Life.Species hoveredSpecies = null;
            Life.PlantSpecies hoveredPlant = null;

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
                DrawTip(mouse, radDetailTip.Content, small, 1);   // pin RIGHT (animals are the left column) so the tip never covers the species you're reading
            }
            else if (hoveredPlant != null)
            {
                BuildPlantDetailTip(hoveredPlant, lastEpoch);
                DrawTip(mouse, plantDetailTip.Content, small, -1);   // pin LEFT (plants are the right column here)
            }
        }

        // ECONOMY tab (slimmed, Task 5.4): producers graph (plankton/snow/vent) + supply-vs-demand readout.
        // Plant defense graphs moved to the PLANTS tab. CapRatios validate Area-1 (~1.0 at equilibrium).
        // Row 0 left: producer biomass. Row 1 left: carrying-capacity drift (D/R/S i/m ratio, ref line at 1.0).
        // Right col: supply-vs-demand readout (CachedText).
        void DrawEconomy(float x, float y, float w)
        {
            EnsureStyles();
            // Left col row 0: producer biomass trend (plankton / snow / vent).
            DrawGraphHover(GraphRect(x, y, w, 0, 2, 0, 2), txProd,
                "producers — <color=#80e68c>plankton</color> / <color=#d2d8e2>snow</color> / <color=#ffb366>vent</color>",
                30, (sPlk, "plankton"), (sSnowD, "snow"), (sVentBio, "vent"));

            // Left col row 1: carrying-capacity drift chart (graphId 70) + reference line at 1.0 ("at K").
            var capRect = GraphRect(x, y, w, 0, 2, 1, 2);
            DrawGraphHover(capRect,
                txCap,
                "K-drift — <color=#80ff99>D i/m</color> / <color=#ff9e4d>R i/m</color> / <color=#c0c4cc>S i/m</color>  <color=#67727f>(~1.0 = at K)</color>",
                70, (sCapD, "D i/m"), (sCapR, "R i/m"), (sCapS, "S i/m"));
            // Reference line at y=1.0 (vmax is fixed 2f, so frac = 0.5 always).
            if (sCapD.cnt > 0)
            {
                float texY = capRect.y + lbl.fontSize + 6f;
                float texH = capRect.height - lbl.fontSize - 6f;
                float lineY = texY + texH * 0.5f;   // 1.0 / 2.0 vmax = 0.5 from top
                var prevColor = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, 0.45f);
                GUI.DrawTexture(new Rect(capRect.x, lineY, capRect.width, 2f), Texture2D.whiteTexture);
                GUI.color = prevColor;
                GUI.Label(new Rect(capRect.x + 6f, lineY - lbl.fontSize - 2f, 60f, lbl.fontSize + 4f),
                    "<color=#a0a8b0>K</color>", lbl);
            }

            // Right col: supply-vs-demand + [CAP] ratios readout (CachedText, zero per-frame $"...")
            float readoutX = RightColX(x, w);
            GUI.Label(new Rect(readoutX, y, ColW(w), Screen.height - y - BottomPad), cachedEconReadout.Content, small);
        }

        // --- LOG tab (design §6 tab7, Task 1.6) ---
        // Virtualized: only visible rows are drawn. Newest entries shown first (LogAt(LogCount-1-i)).
        // disp is pre-formatted in EmitLog -- zero per-frame string allocation in the render loop.
        // Rows with linkId >= 0 are buttons that warp to the linked entity (false return = entity dead, no-op).
        // Filter chips at the top: one toggle per LogKind (9 kinds). Membership test inline — no per-frame list alloc.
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
                switch ((Life.OutDim)k)
                {
                    case Life.OutDim.Speed:      sb.Append(sn.swimProxy.ToString("F2")); sb.Append(" m/s"); break;
                    case Life.OutDim.Mass:       sb.Append(sn.mass.ToString("F2")); sb.Append(" mass"); break;
                    case Life.OutDim.Bulk:       sb.Append(sn.bulk.ToString("F2")); sb.Append(" bulk"); break;
                    case Life.OutDim.Mouth:      sb.Append(sn.mouth.ToString("F2")); sb.Append(" mouth"); break;
                    case Life.OutDim.Lifespan:   sb.Append((Time.time - sn.bornTime).ToString("F1")); sb.Append("s"); break;   // FIX 2: age from bornTime captured in EntSnap
                    case Life.OutDim.Generation: sb.Append("gen "); sb.Append(sn.gen.ToString()); break;
                    case Life.OutDim.Carnivory:  sb.Append(sn.carnivory.ToString("F2")); sb.Append(" carn"); break;
                }
                sb.Append("  <color=#67727f>[gen "); sb.Append(sn.gen);
                sb.Append(", mass "); sb.Append(sn.mass.ToString("F2")); sb.Append("]</color>");
                sb.Append("  <color=#9fe0ff><b>→ fly</b></color>");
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
                        spb.Append(spName); spb.Append(")  </color><color=#9fe0ff><b>→ fly species</b></color>");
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

                string dimName = ((Life.Notable)k).ToString();
                bool alive = sn.alive && !notableRowDead[k];

                if (alive)
                {
                    sb.Append("<color=#9fe0ff>"); sb.Append(dimName); sb.Append("</color>  ");
                    sb.Append(sn.name ?? "—");
                    sb.Append("  <color=#67727f>"); sb.Append(rec.why); sb.Append("</color>");
                    sb.Append("  <color=#9fe0ff><b>→ fly</b></color>");
                }
                else
                {
                    sb.Append("<color=#67727f>"); sb.Append(dimName); sb.Append("  ");
                    sb.Append(sn.name ?? "—");
                    sb.Append("  gen "); sb.Append(sn.gen);
                    sb.Append("  "); sb.Append(rec.why);
                    sb.Append("</color>");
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
            float headH = body.fontSize + 6f;
            GUI.Label(new Rect(x,      y, colW, headH), "<b>OUTLIERS</b>  <color=#67727f>live-population extremes (click to fly)</color>", body);
            GUI.Label(new Rect(rightX, y, colW, headH), "<b>HALL OF FAME</b>  <color=#67727f>all-time records</color>", body);
            float listTop = y + headH + SectionGap;
            float viewH   = Screen.height - listTop - BottomPad;

            // -- Left: Outlier rows (scrollable, small style) --
            var outliers = colony.Outliers;
            if (outliers != null)
            {
                // Measure total content height: each outlier can have a sub-row, plus a spacing gap.
                float leftContentH = 0f;
                for (int k = 0; k < 7 && k < outliers.Length; k++)
                {
                    leftContentH += rh;   // main row
                    if (outlierSpPlan[k] >= 0) leftContentH += rh;  // sp sub-row
                }
                leftContentH += SectionGap;  // bottom breathing room

                var leftView    = new Rect(x, listTop, colW, viewH);
                var leftContent = new Rect(0, 0, colW - 16f, Mathf.Max(leftContentH, viewH));
                outlierLeftScroll = GUI.BeginScrollView(leftView, outlierLeftScroll, leftContent);
                float ay = 0f;

                for (int k = 0; k < 7 && k < outliers.Length; k++)
                {
                    var sn = outliers[k];
                    bool hasData = sn.name != null && sn.name.Length > 0;
                    var rowRect = new Rect(0f, ay, leftContent.width, rh);

                    if (hasData && cachedOutlierRows[k] != null)
                    {
                        if (GUI.Button(rowRect, cachedOutlierRows[k].Content, small))
                        {
                            // WarpToId returns false if creature died since the scan -> just close (Outliers refresh next scan).
                            if (colony.WarpToId(sn.id)) { GUI.EndScrollView(); ToggleShow(); return; }
                        }
                        ay += rh;
                        // Species-extreme sub-row: its OWN clickable button -> WarpToSpecies(genus, plan) + close.
                        if (outlierSpPlan[k] >= 0 && cachedOutlierSpRows[k] != null)
                        {
                            if (GUI.Button(new Rect(0f, ay, leftContent.width, rh), cachedOutlierSpRows[k].Content, small))
                            {
                                if (colony.WarpToSpecies(outlierSpGenus[k], outlierSpPlan[k])) { GUI.EndScrollView(); ToggleShow(); return; }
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
                GUI.EndScrollView();
            }

            // -- Right: Notable rows (hall of fame, scrollable, small style) --
            var notables = colony.Notables;
            if (notables != null)
            {
                float rightContentH = Mathf.Min(9, notables.Length) * rh + SectionGap;
                var rightView    = new Rect(rightX, listTop, colW, viewH);
                var rightContent = new Rect(0, 0, colW - 16f, Mathf.Max(rightContentH, viewH));
                outlierRightScroll = GUI.BeginScrollView(rightView, outlierRightScroll, rightContent);
                float ry = 0f;

                for (int k = 0; k < 9 && k < notables.Length; k++)
                {
                    var rec = notables[k];
                    bool hasRecord = rec.why != null && rec.why.Length > 0;
                    var rowRect = new Rect(0f, ry, rightContent.width, rh);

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
                            else { GUI.EndScrollView(); ToggleShow(); return; }
                        }
                    }
                    else
                    {
                        // Dead row: greyed label, no button
                        GUI.Label(rowRect, rowContent, small);
                    }
                    ry += rh;
                }
                GUI.EndScrollView();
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
        void BuildPlantDetailTip(Life.PlantSpecies p, int epoch)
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
            Life.PlantSpecies hoveredPlant = null;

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
        // Charts at the top (diet-mix stacked-area + switch% line), text tables below.
        // Reads colony.Trophy (TrophyStats snapshot populated each [TROPHY] census window, ~8s unconditionally).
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

            // ── CHARTS: diet-mix stacked-area (left) + switch% line (right) ─
            // Shift gridTop to cy so ChartRowHeight sizes charts relative to the space below the header.
            float savedGridTop = gridTop; gridTop = cy;
            float chartH = ChartRowHeight(2);
            Rect dietRect   = GraphRect(x, cy, w, 0, 2, 0, 2);
            Rect switchRect = GraphRect(x, cy, w, 1, 2, 0, 2);
            gridTop = savedGridTop;

            // Diet-mix stacked area (no hover tooltip for stacked; use Graph.Draw directly with a legend title)
            Graph.Draw(dietRect, txMobDiet, lbl,
                "diet mix  <color=#66d97a>photo</color> / <color=#ff9e33>vent</color> / <color=#d9b84d>bacteria</color> / <color=#b8bfd1>snow</color> / <color=#ff5959>hunt</color>  <color=#67727f>(stacked area, sums to 1)</color>");
            // quarter-height gridlines
            {   float labelH = lbl.fontSize + 6f;
                var texR = new Rect(dietRect.x, dietRect.y + labelH, dietRect.width, dietRect.height - labelH);
                var prevC = GUI.color; GUI.color = new Color(1f, 1f, 1f, 0.09f);
                GUI.DrawTexture(new Rect(texR.x, texR.y + texR.height * 0.25f, texR.width, 1f), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(texR.x, texR.y + texR.height * 0.50f, texR.width, 1f), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(texR.x, texR.y + texR.height * 0.75f, texR.width, 1f), Texture2D.whiteTexture);
                GUI.color = prevC; }

            // Switch% line chart with hover
            DrawGraphHover(switchRect, txMobSwitch,
                "lineage crossings  <color=#9fe0ff>switch%</color>  <color=#67727f>(off-diagonal births ÷ total births per ~8s window)</color>",
                50, (sMobSwitch, "switch%"));

            cy += chartH + RowGap;

            GUI.Label(new Rect(x, cy, w, rh), "<color=#67727f>Are lineages switching food types?  (snapshot from last 8-second census window)</color>", small);
            cy += rh + 4f;

            // ── SECTION: who eats what ────────────────────────────────────────
            GUI.Label(new Rect(x, cy, w, rh), "<b>WHO EATS WHAT</b>  <color=#67727f>(realized diet)</color>  vs  <b>BORN AS</b>  <color=#67727f>(genetic tribe)</color>", small);
            cy += rh;

            // Rect-positioned columns: fixed x-offsets from x so alignment holds at any font size.
            // c0=guild name+description, c1=realized count header, c2=born-as count header.
            float mob_c0 = x + 6f;
            float mob_c1 = x + w * 0.52f;   // "realized" column
            float mob_c2 = x + w * 0.68f;   // "born-as" column
            float mob_cw = w * 0.15f;        // width per numeric cell

            // Column headers
            GUI.Label(new Rect(mob_c1, cy, mob_cw, rh), "<color=#67727f>realized</color>", small);
            GUI.Label(new Rect(mob_c2, cy, mob_cw, rh), "<color=#67727f>born-as</color>",  small);
            cy += rh;

            // drifters (photo)
            GUI.Label(new Rect(mob_c0, cy, mob_c1 - mob_c0, rh), "<color=#ffe87a>drifters</color>  (photo-trophy)",   small);
            GUI.Label(new Rect(mob_c1, cy, mob_cw, rh), "<b>" + t.dietPhoto + "</b>",  small);
            GUI.Label(new Rect(mob_c2, cy, mob_cw, rh), t.traitPhoto.ToString(),        small);
            cy += rh;

            // rifters (chemo / vent)
            GUI.Label(new Rect(mob_c0, cy, mob_c1 - mob_c0, rh), "<color=#ffb366>rifters</color>   (chemo-trophy)",   small);
            GUI.Label(new Rect(mob_c1, cy, mob_cw, rh), "<b>" + t.dietChemo + "</b>",  small);
            GUI.Label(new Rect(mob_c2, cy, mob_cw, rh), t.traitChemo.ToString(),        small);
            cy += rh;

            // snow (detritus)
            GUI.Label(new Rect(mob_c0, cy, mob_c1 - mob_c0, rh), "<color=#c8d4e8>snow</color>      (detritus-trophy)", small);
            GUI.Label(new Rect(mob_c1, cy, mob_cw, rh), "<b>" + t.dietSnow + "</b>",   small);
            GUI.Label(new Rect(mob_c2, cy, mob_cw, rh), t.traitSnow.ToString(),         small);
            cy += rh;

            // in-transit count (spans full width — a single-cell annotation)
            GUI.Label(new Rect(mob_c0, cy, w, rh),
                "<color=#9fe0ff>in transit</color>  (eating off-trait):  <b>" + t.inTransit + "</b>", small);
            cy += rh + 6f;

            // ── SECTION: diet mix fractions ──────────────────────────────────
            GUI.Label(new Rect(x, cy, w, rh), "<b>POPULATION DIET MIX</b>  <color=#67727f>(fraction of total intake by source)</color>", small);
            cy += rh;
            GUI.Label(new Rect(x, cy, w, rh),
                $"  <color=#ffe87a>photo</color> {t.mixPhoto:P0}  " +
                $"<color=#80cce6>deep-microbe</color> {t.mixDeep:P0}  " +
                $"<color=#ffb366>vent</color> {t.mixChemo:P0}  " +
                $"<color=#d9b84d>bacteria</color> {t.mixBacteria:P0}  " +
                $"<color=#c8d4e8>snow</color> {t.mixSnow:P0}  " +
                $"<color=#ff8080>hunting</color> {t.mixHunt:P0}", small);
            cy += rh;
            GUI.Label(new Rect(x, cy, w, rh),
                $"  guild purity  <b>{t.purity:F2}</b>  <color=#67727f>(1.0 = pure specialists; lower = broader generalists)</color>", small);
            cy += rh + 6f;

            // ── SECTION: transition matrix ───────────────────────────────────
            GUI.Label(new Rect(x, cy, w, rh), "<b>TRANSITIONS THIS WINDOW</b>  <color=#67727f>(parent trophy → child trophy; off-diagonal = lineage crossing food types)</color>", small);
            cy += rh;

            // Rect-positioned matrix columns: row-label col + three data cols.
            float mx_row = x + 6f;
            float mx_c0  = x + w * 0.34f;   // → photo column
            float mx_c1  = x + w * 0.50f;   // → chemo column
            float mx_c2  = x + w * 0.66f;   // → detritus column
            float mx_cw  = w * 0.15f;

            // Column headers
            GUI.Label(new Rect(mx_c0, cy, mx_cw, rh), "<color=#67727f>→ photo</color>",    small);
            GUI.Label(new Rect(mx_c1, cy, mx_cw, rh), "<color=#67727f>→ chemo</color>",    small);
            GUI.Label(new Rect(mx_c2, cy, mx_cw, rh), "<color=#67727f>→ detritus</color>", small);
            cy += rh;

            int t00 = t.trans[0], t01 = t.trans[1], t02 = t.trans[2];
            int t10 = t.trans[3], t11 = t.trans[4], t12 = t.trans[5];
            int t20 = t.trans[6], t21 = t.trans[7], t22 = t.trans[8];

            // photo → row
            GUI.Label(new Rect(mx_row, cy, mx_c0 - mx_row, rh), "<color=#ffe87a>photo  →</color>",    small);
            GUI.Label(new Rect(mx_c0,  cy, mx_cw, rh), t00.ToString(), small);
            GUI.Label(new Rect(mx_c1,  cy, mx_cw, rh), t01.ToString(), small);
            GUI.Label(new Rect(mx_c2,  cy, mx_cw, rh), t02.ToString(), small);
            cy += rh;

            // chemo → row
            GUI.Label(new Rect(mx_row, cy, mx_c0 - mx_row, rh), "<color=#ffb366>chemo  →</color>",    small);
            GUI.Label(new Rect(mx_c0,  cy, mx_cw, rh), t10.ToString(), small);
            GUI.Label(new Rect(mx_c1,  cy, mx_cw, rh), t11.ToString(), small);
            GUI.Label(new Rect(mx_c2,  cy, mx_cw, rh), t12.ToString(), small);
            cy += rh;

            // detritus → row
            GUI.Label(new Rect(mx_row, cy, mx_c0 - mx_row, rh), "<color=#c8d4e8>detritus→</color>",   small);
            GUI.Label(new Rect(mx_c0,  cy, mx_cw, rh), t20.ToString(), small);
            GUI.Label(new Rect(mx_c1,  cy, mx_cw, rh), t21.ToString(), small);
            GUI.Label(new Rect(mx_c2,  cy, mx_cw, rh), t22.ToString(), small);
            cy += rh + 4f;

            // ── HEADLINE: crossings ──────────────────────────────────────────
            string pctStr = t.births > 0
                ? $"{(t.switches * 100f / t.births):F0}%"
                : "—";
            GUI.Label(new Rect(x, cy, w, rh),
                $"  crossings:  <b><color=#9fe0ff>{t.switches}</color></b>  of  {t.births}  births  <b>({pctStr})</b>" +
                "  <color=#67727f>← headline: is there mobility?</color>", small);
            cy += rh + 10f;

            // ── SECTION: VIRUS ───────────────────────────────────────────────
            GUI.Label(new Rect(x, cy, w, rh), "<b>VIRUS</b>  <color=#67727f>(animal-virus field; kill-the-winner; virulenceA=0 → inactive)</color>", small);
            cy += rh;
            var v = colony.Virus;
            GUI.Label(new Rect(x, cy, w, rh),
                $"  virulenceA <b>{v.virulenceA:F3}</b>   avg load <b>{v.avgLoad:F2}</b>   lysis deaths/s <b>{v.lysisPerSec:F2}</b>", small);
            cy += rh;
            if (v.virulenceA <= 0f)
                GUI.Label(new Rect(x, cy, w, rh), "  <color=#67727f>off — set virulenceA > 0 to activate (byte-identical at 0)</color>", small);
        }

        // TUNE tab (tab 9): live dial tuning. Reflects OceanColony public float/int/bool fields once
        // (cached in _tuneGroups), then reads/writes values per-frame via FieldInfo.GetValue/SetValue.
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
