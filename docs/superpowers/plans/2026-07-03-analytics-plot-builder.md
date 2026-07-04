# Analytics Plot Builder Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the founding-tribe-centric F3 analytics panel with a builder-first *dashboard of custom plots* (line / histogram / scatter) composed from a registry-driven menu of data series.

**Architecture:** Two static registries — `Metric` (scalar-over-time, sampled each `AnalyticsEpoch` into `Graph.Series` ring buffers) and `Dimension` (per-creature value, read on demand through the colony's existing internal `IColonyView` seam). A `Plot`/`Dashboard` config model (JSON-persisted to `Application.persistentDataPath`, code-default dashboards) drives three generic renderers. `AnalyticsScreen` becomes the dashboard host; the tribe tabs are retired, Overview + LOG + TUNE kept.

**Tech Stack:** Unity (C#), IMGUI (`OnGUI`), `UnityEngine.JsonUtility`, the existing `ProceduralWorld.Graph` charting class, NUnit EditMode tests.

## Global Constraints

- **Assembly/namespace:** all new runtime files live in `Assets/ProceduralWorld/Scripts/` → assembly `ProceduralWorld.Life`. `Graph` and `AnalyticsScreen` are in namespace `ProceduralWorld`; sim types (`EntView`, `Snapshot`, `TrophyStats`, `MorphAgg`, `IColonyView`, `OceanColony`) are in `ProceduralWorld.Life`. New files that touch `EntView`/`IColonyView` use `namespace ProceduralWorld.Life`; the public `PlotModel` types use `namespace ProceduralWorld`.
- **`EntView` is an `internal readonly ref struct`** — it CANNOT be a generic type argument. Per-creature accessors MUST use the named delegate `internal delegate float DimAccessor(EntView e);`, never `Func<EntView,float>`. Anything referencing `EntView` or `DimAccessor` is `internal`.
- **Type names (renamed during implementation to avoid clashes):** the model enum is **`PlotFilter`** (NOT `FilterMode` — clashes with `UnityEngine.FilterMode`) and the dashboard class is **`PlotDashboard`** (NOT `Dashboard` — clashes with the existing HUD `Dashboard` MonoBehaviour). Every `FilterMode`/`Dashboard` reference in the task snippets below maps to these; the plot's field is still named `filterMode`.
- **Test visibility:** the test asmdef `ProceduralWorld.Life.Tests` has NO `InternalsVisibleTo`, so it sees only **public** types. Every unit-tested surface (plot model, JSON, registry key lists, `FilterEval`, histogram binning) must be `public`. Internal (`Dimension`/`DimAccessor`/`EntView` collection) is verified visually in-editor.
- **Determinism is sacred:** this is UI-only and adds NO `OceanColony` sim code. The `Life_census` golden and the embodied-oracle checksum (`EmbodiedOracleTests`) MUST be byte-unchanged. No RNG draws, no `Ent` mutation, all reads outside the fixed tick.
- **Git:** NEVER add attribution trailers (no `Co-Authored-By`, no "Generated with Claude Code"). NEVER `git add -A`. Stage only the exact files named in each task. NEVER stage `Assets/Scenes/SampleScene.unity`, `Assets/ProceduralWorld/Sky.mat`, or `.claude/settings.local.json`. Commit after each task.
- **No per-frame allocation** in the hot IMGUI path: reuse `List<float>` buffers, `Color32[]` scratch, `Graph.Series` instances, and `CachedText` (follow existing `AnalyticsScreen` conventions).
- **Build check:** after each task, `mcp__coplay-mcp__check_compile_errors` must be clean before committing. The test runner is USER-RUN (no MCP test tool) — write the tests, state the exact Test Runner path/filter, and mark test-execution steps as owner-run.

---

## File Structure

- **Create** `Assets/ProceduralWorld/Scripts/PlotModel.cs` — `namespace ProceduralWorld`, PUBLIC: `PlotType`, `FilterMode`, `PlotOptions`, `Plot`, `Dashboard`, `DashboardStore` (+ `ToJson`/`FromJson`), `DefaultDashboards`. No `EntView` dependency → unit-testable.
- **Create** `Assets/ProceduralWorld/Scripts/AnalyticsData.cs` — `namespace ProceduralWorld.Life`: PUBLIC `SeriesCategory`, `SeriesDef`, `ColonySample`, `Metric`, `AnalyticsRegistry` (public metric list + public `MetricKeys`/`DimensionKeys`/`HasMetric`/`HasDimension`); INTERNAL `DimAccessor`, `Dimension`, dimension list + `DimAccessorOf`. PUBLIC `FilterEval`. PUBLIC `Histogram` binning util.
- **Create** `Assets/ProceduralWorld/Scripts/PlotRenderers.cs` — `namespace ProceduralWorld.Life` (needs `IColonyView`): `PlotRenderers` (line/histogram/scatter draw into `Color32[]`/`Graph`), `DimensionCollector` (walks `IColonyView`, fills reusable buffers).
- **Modify** `Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs` — dashboard host: store load/save, per-metric `Graph.Series` dictionary + epoch `ColonySample` push, grid layout, plot-editor popup, retire tribe tabs, keep Overview/LOG/TUNE.
- **Create** tests under `Assets/ProceduralWorld/Tests/`: `PlotModelTests.cs`, `AnalyticsRegistryTests.cs`, `FilterEvalTests.cs`, `HistogramTests.cs`, `PlotSanitizeTests.cs`.

No `OceanColony.cs` changes. No scene changes.

---

## Task 1: Plot/Dashboard model + JSON round-trip

**Files:**
- Create: `Assets/ProceduralWorld/Scripts/PlotModel.cs`
- Test: `Assets/ProceduralWorld/Tests/PlotModelTests.cs`

**Interfaces:**
- Produces: `enum PlotType { Line, Histogram, Scatter }`; `enum FilterMode { All, Species, Vent }`; `[Serializable] class PlotOptions { bool normalize; int bins=24; bool logScale; bool dualAxis; }`; `[Serializable] class Plot { PlotType type; List<string> keys=new(); FilterMode filterMode; int filterArg; PlotOptions options=new(); string title=""; }`; `[Serializable] class Dashboard { string name=""; List<Plot> plots=new(); int columns=3; }`; `[Serializable] class DashboardStore { List<Dashboard> dashboards=new(); int active; static string ToJson(DashboardStore); static DashboardStore FromJson(string); }`.

- [ ] **Step 1: Write the failing test**

```csharp
// Assets/ProceduralWorld/Tests/PlotModelTests.cs
using System.Collections.Generic;
using NUnit.Framework;
using ProceduralWorld;

public class PlotModelTests
{
    [Test]
    public void DashboardStore_round_trips_through_json()
    {
        var store = new DashboardStore { active = 1 };
        store.dashboards.Add(new Dashboard {
            name = "Overview", columns = 2,
            plots = { new Plot { type = PlotType.Line, keys = { "pop.total", "energy.mean" } } }
        });
        store.dashboards.Add(new Dashboard {
            name = "Custom", columns = 3,
            plots = {
                new Plot { type = PlotType.Histogram, keys = { "mass" },
                           filterMode = FilterMode.Species, filterArg = 4,
                           options = new PlotOptions { bins = 32, logScale = true } },
                new Plot { type = PlotType.Scatter, keys = { "mass", "speed" },
                           filterMode = FilterMode.Vent, filterArg = 1 }
            }
        });

        var back = DashboardStore.FromJson(DashboardStore.ToJson(store));

        Assert.AreEqual(1, back.active);
        Assert.AreEqual(2, back.dashboards.Count);
        Assert.AreEqual("Custom", back.dashboards[1].name);
        var hist = back.dashboards[1].plots[0];
        Assert.AreEqual(PlotType.Histogram, hist.type);
        Assert.AreEqual("mass", hist.keys[0]);
        Assert.AreEqual(FilterMode.Species, hist.filterMode);
        Assert.AreEqual(4, hist.filterArg);
        Assert.AreEqual(32, hist.options.bins);
        Assert.IsTrue(hist.options.logScale);
        var scat = back.dashboards[1].plots[1];
        Assert.AreEqual(2, scat.keys.Count);
        Assert.AreEqual("speed", scat.keys[1]);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Owner-run (Unity Test Runner → EditMode → `PlotModelTests`). Expected: FAIL (types not defined / compile error).

- [ ] **Step 3: Write minimal implementation**

```csharp
// Assets/ProceduralWorld/Scripts/PlotModel.cs
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld
{
    public enum PlotType { Line, Histogram, Scatter }
    public enum FilterMode { All, Species, Vent }

    [Serializable]
    public class PlotOptions
    {
        public bool normalize;
        public int  bins = 24;
        public bool logScale;
        public bool dualAxis;
    }

    [Serializable]
    public class Plot
    {
        public PlotType type;
        public List<string> keys = new List<string>();   // Line: 1+ metric keys; Hist: 1 dim; Scatter: 2 dims
        public FilterMode filterMode;                     // Hist/Scatter only
        public int filterArg;                             // Species: cladeId; Vent: 0|1
        public PlotOptions options = new PlotOptions();
        public string title = "";
    }

    [Serializable]
    public class Dashboard
    {
        public string name = "";
        public List<Plot> plots = new List<Plot>();
        public int columns = 3;
    }

    [Serializable]
    public class DashboardStore
    {
        public List<Dashboard> dashboards = new List<Dashboard>();
        public int active;

        public static string ToJson(DashboardStore s) => JsonUtility.ToJson(s);

        // Returns null on null/blank/invalid JSON (caller falls back to defaults) — never throws.
        public static DashboardStore FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JsonUtility.FromJson<DashboardStore>(json); }
            catch { return null; }
        }
    }
}
```

- [ ] **Step 4: Run test to verify it passes**

Owner-run: EditMode → `PlotModelTests` → PASS. (`JsonUtility` serializes `[Serializable]` public-field types, `List<T>`, and enums-as-int; nested `Plot`/`PlotOptions` round-trip.)

- [ ] **Step 5: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/PlotModel.cs Assets/ProceduralWorld/Tests/PlotModelTests.cs
git commit -m "feat(analytics): plot/dashboard model + JSON round-trip"
```

---

## Task 2: Data registry — metric/dimension catalog

**Files:**
- Create: `Assets/ProceduralWorld/Scripts/AnalyticsData.cs`
- Test: `Assets/ProceduralWorld/Tests/AnalyticsRegistryTests.cs`

**Interfaces:**
- Consumes: `ProceduralWorld.Life.Snapshot`, `TrophyStats`, `MorphAgg`, `EntView` (Task uses their public members / the internal ref struct).
- Produces:
  - PUBLIC `enum SeriesCategory { Population, VitalRates, Energy, TraitMean, Body, Trait, Form, State }`
  - PUBLIC `sealed class SeriesDef { string key,label,unit; SeriesCategory category; }`
  - PUBLIC `struct ColonySample { Snapshot snap; TrophyStats trophy; float planktonAvg, snowAvg, ventBiomass, avgLifespan, epochSeconds; int speciesCount; MorphAgg G0 {get;} }`
  - PUBLIC `sealed class Metric { SeriesDef def; Func<ColonySample,float> sample; }`
  - INTERNAL `delegate float DimAccessor(EntView e);`
  - INTERNAL `sealed class Dimension { SeriesDef def; DimAccessor value; }`
  - PUBLIC `static class AnalyticsRegistry` with: `IReadOnlyList<Metric> Metrics`; `IReadOnlyList<SeriesDef> MetricDefs`; `IReadOnlyList<SeriesDef> DimensionDefs`; `IReadOnlyList<string> MetricKeys`; `IReadOnlyList<string> DimensionKeys`; `bool HasMetric(string)`; `bool HasDimension(string)`; `Metric MetricByKey(string)`; INTERNAL `DimAccessor DimAccessorOf(string)`.

- [ ] **Step 1: Write the failing test**

```csharp
// Assets/ProceduralWorld/Tests/AnalyticsRegistryTests.cs
using System.Collections.Generic;
using NUnit.Framework;
using ProceduralWorld.Life;

public class AnalyticsRegistryTests
{
    [Test]
    public void Metric_keys_are_unique_and_nonempty()
    {
        var seen = new HashSet<string>();
        foreach (var d in AnalyticsRegistry.MetricDefs)
        {
            Assert.IsFalse(string.IsNullOrEmpty(d.key), "metric key blank");
            Assert.IsFalse(string.IsNullOrEmpty(d.label), $"metric {d.key} label blank");
            Assert.IsTrue(seen.Add(d.key), $"duplicate metric key {d.key}");
        }
        Assert.Greater(AnalyticsRegistry.MetricKeys.Count, 20);
    }

    [Test]
    public void Dimension_keys_are_unique_and_nonempty()
    {
        var seen = new HashSet<string>();
        foreach (var d in AnalyticsRegistry.DimensionDefs)
        {
            Assert.IsFalse(string.IsNullOrEmpty(d.key), "dim key blank");
            Assert.IsTrue(seen.Add(d.key), $"duplicate dim key {d.key}");
        }
        Assert.Greater(AnalyticsRegistry.DimensionKeys.Count, 10);
    }

    [Test]
    public void Has_lookups_match_key_lists()
    {
        foreach (var k in AnalyticsRegistry.MetricKeys) Assert.IsTrue(AnalyticsRegistry.HasMetric(k));
        foreach (var k in AnalyticsRegistry.DimensionKeys) Assert.IsTrue(AnalyticsRegistry.HasDimension(k));
        Assert.IsFalse(AnalyticsRegistry.HasMetric("nope.not.real"));
        Assert.IsFalse(AnalyticsRegistry.HasDimension("nope"));
    }

    [Test]
    public void Metric_sample_reads_bundled_data_without_a_colony()
    {
        var snap = new Snapshot { pop = 123, guild = new MorphAgg[1] };
        var s = new ColonySample { snap = snap, planktonAvg = 0.4f, epochSeconds = 0.5f };
        Assert.AreEqual(123f, AnalyticsRegistry.MetricByKey("pop.total").sample(s));
        Assert.AreEqual(0.4f, AnalyticsRegistry.MetricByKey("plankton.avg").sample(s));
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Owner-run: EditMode → `AnalyticsRegistryTests` → FAIL (registry not defined).

- [ ] **Step 3: Write minimal implementation**

```csharp
// Assets/ProceduralWorld/Scripts/AnalyticsData.cs
using System;
using System.Collections.Generic;
using UnityEngine;
using static ProceduralWorld.Life.TraitSchema;

namespace ProceduralWorld.Life
{
    public enum SeriesCategory { Population, VitalRates, Energy, TraitMean, Body, Trait, Form, State }

    public sealed class SeriesDef
    {
        public readonly string key, label, unit;
        public readonly SeriesCategory category;
        public SeriesDef(string key, string label, string unit, SeriesCategory cat)
        { this.key = key; this.label = label; this.unit = unit; category = cat; }
    }

    // Plain by-value bundle of the epoch's already-computed data. No colony ref -> metrics are pure lambdas,
    // and the registry is constructible/testable in EditMode with no scene.
    public struct ColonySample
    {
        public Snapshot snap;
        public TrophyStats trophy;
        public float planktonAvg, snowAvg, ventBiomass, avgLifespan, epochSeconds;
        public int speciesCount;
        // guild[0] or a zeroed MorphAgg (count==0 -> every Avg* returns 0) so metrics need no null guard.
        public MorphAgg G0 => (snap.guild != null && snap.guild.Length > 0) ? snap.guild[0] : default;
        float PerSec(int delta) => epochSeconds > 1e-6f ? delta / epochSeconds : 0f;
        public float RateBorn   => PerSec(snap.bornDelta);
        public float RateDied   => PerSec(snap.diedDelta);
        public float RateStarve => PerSec(snap.starvedDelta);
        public float RatePred   => PerSec(snap.predDiedDelta);
        public float RateCrush  => PerSec(snap.crushDiedDelta);
        public float RateAge    => PerSec(snap.ageDiedDelta);
        public float RateLysis  => PerSec(snap.lysisDiedDelta);
        public float Eff(int f) => (snap.avgEff != null && f >= 0 && f < snap.avgEff.Length) ? snap.avgEff[f] : 0f;
    }

    public sealed class Metric
    {
        public readonly SeriesDef def;
        public readonly Func<ColonySample, float> sample;
        public Metric(SeriesDef def, Func<ColonySample, float> sample) { this.def = def; this.sample = sample; }
    }

    // Named delegate (NOT Func<EntView,float>): EntView is a ref struct and cannot be a generic type arg.
    internal delegate float DimAccessor(EntView e);

    internal sealed class Dimension
    {
        public readonly SeriesDef def;
        public readonly DimAccessor value;
        public Dimension(SeriesDef def, DimAccessor value) { this.def = def; this.value = value; }
    }

    public static class AnalyticsRegistry
    {
        static readonly List<Metric> _metrics = new List<Metric>();
        static readonly List<Dimension> _dims = new List<Dimension>();
        static readonly Dictionary<string, Metric> _metricByKey = new Dictionary<string, Metric>();
        static readonly Dictionary<string, DimAccessor> _dimByKey = new Dictionary<string, DimAccessor>();
        static readonly List<SeriesDef> _metricDefs = new List<SeriesDef>();
        static readonly List<SeriesDef> _dimDefs = new List<SeriesDef>();
        static readonly List<string> _metricKeys = new List<string>();
        static readonly List<string> _dimKeys = new List<string>();

        public static IReadOnlyList<Metric> Metrics => _metrics;
        public static IReadOnlyList<SeriesDef> MetricDefs => _metricDefs;
        public static IReadOnlyList<SeriesDef> DimensionDefs => _dimDefs;
        public static IReadOnlyList<string> MetricKeys => _metricKeys;
        public static IReadOnlyList<string> DimensionKeys => _dimKeys;
        public static bool HasMetric(string k) => k != null && _metricByKey.ContainsKey(k);
        public static bool HasDimension(string k) => k != null && _dimByKey.ContainsKey(k);
        public static Metric MetricByKey(string k) => _metricByKey.TryGetValue(k, out var m) ? m : null;
        internal static DimAccessor DimAccessorOf(string k) => _dimByKey.TryGetValue(k, out var a) ? a : null;

        static void M(string key, string label, string unit, SeriesCategory cat, Func<ColonySample, float> f)
        {
            var def = new SeriesDef(key, label, unit, cat);
            var m = new Metric(def, f);
            _metrics.Add(m); _metricDefs.Add(def); _metricKeys.Add(key); _metricByKey[key] = m;
        }
        static void D(string key, string label, string unit, SeriesCategory cat, DimAccessor f)
        {
            var def = new SeriesDef(key, label, unit, cat);
            _dims.Add(new Dimension(def, f)); _dimDefs.Add(def); _dimKeys.Add(key); _dimByKey[key] = f;
        }

        static AnalyticsRegistry()
        {
            // ---- Metrics: population ----
            M("pop.total",      "Population",       "n", SeriesCategory.Population, s => s.snap.pop);
            M("pop.diet.photo", "Diet: photo",      "n", SeriesCategory.Population, s => s.trophy.dietPhoto);
            M("pop.diet.chemo", "Diet: chemo",      "n", SeriesCategory.Population, s => s.trophy.dietChemo);
            M("pop.diet.snow",  "Diet: detritus",   "n", SeriesCategory.Population, s => s.trophy.dietSnow);
            M("pop.tribe.photo","Tribe: photo",     "n", SeriesCategory.Population, s => s.trophy.traitPhoto);
            M("pop.tribe.chemo","Tribe: chemo",     "n", SeriesCategory.Population, s => s.trophy.traitChemo);
            M("pop.tribe.snow", "Tribe: detritus",  "n", SeriesCategory.Population, s => s.trophy.traitSnow);
            M("pop.inTransit",  "Diet != tribe",    "n", SeriesCategory.Population, s => s.trophy.inTransit);
            M("species.count",  "Species",          "n", SeriesCategory.Population, s => s.speciesCount);
            // ---- Metrics: vital rates ----
            M("births/s",       "Births/s",         "1/s", SeriesCategory.VitalRates, s => s.RateBorn);
            M("deaths/s",       "Deaths/s",         "1/s", SeriesCategory.VitalRates, s => s.RateDied);
            M("death.starve/s", "Starvation/s",     "1/s", SeriesCategory.VitalRates, s => s.RateStarve);
            M("death.pred/s",   "Predation/s",      "1/s", SeriesCategory.VitalRates, s => s.RatePred);
            M("death.crush/s",  "Crush/s",          "1/s", SeriesCategory.VitalRates, s => s.RateCrush);
            M("death.age/s",    "Senescence/s",     "1/s", SeriesCategory.VitalRates, s => s.RateAge);
            M("death.lysis/s",  "Lysis/s",          "1/s", SeriesCategory.VitalRates, s => s.RateLysis);
            // ---- Metrics: energy / environment / diet mix ----
            M("energy.mean",    "Mean energy",      "E", SeriesCategory.Energy, s => s.G0.AvgEnergy);
            M("lifespan.mean",  "Mean lifespan",    "s", SeriesCategory.Energy, s => s.avgLifespan);
            M("plankton.avg",   "Plankton",         "c", SeriesCategory.Energy, s => s.planktonAvg);
            M("snow.avg",       "Marine snow",      "c", SeriesCategory.Energy, s => s.snowAvg);
            M("vent.biomass",   "Vent biomass",     "c", SeriesCategory.Energy, s => s.ventBiomass);
            M("mix.photo",      "Intake: photo",    "f", SeriesCategory.Energy, s => s.trophy.mixPhoto);
            M("mix.deep",       "Intake: deep",     "f", SeriesCategory.Energy, s => s.trophy.mixDeep);
            M("mix.chemo",      "Intake: chemo",    "f", SeriesCategory.Energy, s => s.trophy.mixChemo);
            M("mix.snow",       "Intake: snow",     "f", SeriesCategory.Energy, s => s.trophy.mixSnow);
            M("mix.hunt",       "Intake: hunt",     "f", SeriesCategory.Energy, s => s.trophy.mixHunt);
            M("mix.bacteria",   "Intake: bacteria", "f", SeriesCategory.Energy, s => s.trophy.mixBacteria);
            M("purity",         "Diet purity",      "f", SeriesCategory.Energy, s => s.trophy.purity);
            M("switches",       "Lineage crossings","n", SeriesCategory.Energy, s => s.trophy.switches);
            // ---- Metrics: trait means (population, from guild[0]) ----
            M("carnivory.mean", "Mean carnivory",   "f", SeriesCategory.TraitMean, s => s.G0.AvgCarnivory);
            M("mouth.mean",     "Mean mouth",       "f", SeriesCategory.TraitMean, s => s.G0.AvgMouth);
            M("mass.mean",      "Mean mass",        "M", SeriesCategory.TraitMean, s => s.G0.AvgMass);
            M("bulk.mean",      "Mean bulk",        "f", SeriesCategory.TraitMean, s => s.G0.AvgBulk);
            M("area.mean",      "Mean area",        "A", SeriesCategory.TraitMean, s => s.G0.AvgArea);
            M("density.mean",   "Mean density",     "d", SeriesCategory.TraitMean, s => s.G0.Density);
            M("swimProxy.mean", "Mean swim proxy",  "f", SeriesCategory.TraitMean, s => s.G0.AvgSwimProxy);
            M("fineness.mean",  "Mean fineness",    "f", SeriesCategory.TraitMean, s => s.G0.AvgFineness);
            M("propArea.mean",  "Mean prop area",   "f", SeriesCategory.TraitMean, s => s.G0.AvgPropArea);

            // ---- Dimensions: per-creature (EntView) ----
            D("mass",        "Body mass",   "M", SeriesCategory.Body,  e => e.Mass);
            D("energy",      "Energy",      "E", SeriesCategory.State, e => e.Energy);
            D("area",        "Area",        "A", SeriesCategory.Body,  e => e.Area);
            D("carnivory",   "Carnivory",   "f", SeriesCategory.Trait, e => e.Carnivory);
            D("density",     "Density",     "d", SeriesCategory.Body,  e => e.Density);
            D("mouth",       "Mouth",       "f", SeriesCategory.Trait, e => e.Mouth);
            D("bulk",        "Bulk",        "f", SeriesCategory.Trait, e => e.Bulk);
            D("fineness",    "Fineness",    "f", SeriesCategory.Form,  e => e.Fineness);
            D("girth",       "Girth",       "f", SeriesCategory.Form,  e => e.Girth);
            D("propArea",    "Prop area",   "f", SeriesCategory.Form,  e => e.PropArea);
            D("asymmetry",   "Asymmetry",   "f", SeriesCategory.Form,  e => e.Asymmetry);
            D("compactness", "Compactness", "f", SeriesCategory.Form,  e => e.Compactness);
            D("swimProxy",   "Swim proxy",  "f", SeriesCategory.Form,  e => e.SwimProxy);
            D("agility",     "Agility",     "f", SeriesCategory.Trait, e => e.Agility);
            D("speed",       "Speed",       "u/s", SeriesCategory.State, e => e.Speed);
            D("parts",       "Segments",    "n", SeriesCategory.Body,  e => e.Parts);
            D("gen",         "Generation",  "n", SeriesCategory.State, e => e.Gen);
            D("depth",       "Depth (y)",   "m", SeriesCategory.State, e => e.Pos.y);
        }
    }
}
```

- [ ] **Step 4: Run test to verify it passes**

Owner-run: EditMode → `AnalyticsRegistryTests` → PASS. (Delegates are not invoked during registration; the `MorphAgg`/`Snapshot`/`TrophyStats` members are all public; `TraitSchema` `F_*` constants aren't needed here but the `using static` is harmless.)

- [ ] **Step 5: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/AnalyticsData.cs Assets/ProceduralWorld/Tests/AnalyticsRegistryTests.cs
git commit -m "feat(analytics): metric/dimension registry catalog"
```

---

## Task 3: FilterEval

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/AnalyticsData.cs` (append `FilterEval`)
- Test: `Assets/ProceduralWorld/Tests/FilterEvalTests.cs`

**Interfaces:**
- Consumes: `ProceduralWorld.FilterMode`.
- Produces: PUBLIC `static class FilterEval { bool Matches(int plan, bool vent, FilterMode mode, int arg); }` — pure over extracted primitives (NOT `EntView`, which can't be captured).

- [ ] **Step 1: Write the failing test**

```csharp
// Assets/ProceduralWorld/Tests/FilterEvalTests.cs
using NUnit.Framework;
using ProceduralWorld;
using ProceduralWorld.Life;

public class FilterEvalTests
{
    [Test]
    public void All_matches_everything()
    {
        Assert.IsTrue(FilterEval.Matches(3, false, FilterMode.All, 0));
        Assert.IsTrue(FilterEval.Matches(-1, true, FilterMode.All, 99));
    }

    [Test]
    public void Species_matches_only_that_clade()
    {
        Assert.IsTrue(FilterEval.Matches(7, false, FilterMode.Species, 7));
        Assert.IsFalse(FilterEval.Matches(8, false, FilterMode.Species, 7));
    }

    [Test]
    public void Vent_matches_by_flag()
    {
        Assert.IsTrue(FilterEval.Matches(0, true,  FilterMode.Vent, 1));
        Assert.IsFalse(FilterEval.Matches(0, false, FilterMode.Vent, 1));
        Assert.IsTrue(FilterEval.Matches(0, false, FilterMode.Vent, 0));
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Owner-run: EditMode → `FilterEvalTests` → FAIL.

- [ ] **Step 3: Write minimal implementation** (append to `AnalyticsData.cs`, inside `namespace ProceduralWorld.Life`)

```csharp
    public static class FilterEval
    {
        // Pure predicate over extracted primitives (EntView is a ref struct and cannot be captured).
        public static bool Matches(int plan, bool vent, ProceduralWorld.FilterMode mode, int arg)
        {
            switch (mode)
            {
                case ProceduralWorld.FilterMode.Species: return plan == arg;
                case ProceduralWorld.FilterMode.Vent:    return vent == (arg != 0);
                default:                                  return true;   // All
            }
        }
    }
```

- [ ] **Step 4: Run test to verify it passes**

Owner-run: EditMode → `FilterEvalTests` → PASS.

- [ ] **Step 5: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/AnalyticsData.cs Assets/ProceduralWorld/Tests/FilterEvalTests.cs
git commit -m "feat(analytics): pure FilterEval predicate"
```

---

## Task 4: Histogram binning util

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/AnalyticsData.cs` (append `Histogram`)
- Test: `Assets/ProceduralWorld/Tests/HistogramTests.cs`

**Interfaces:**
- Produces: PUBLIC `static class Histogram { void Bin(IReadOnlyList<float> vals, int bins, int[] counts, out float lo, out float hi); }` — fills `counts` (length == bins), sets `lo`/`hi` to the data range. Empty input → all-zero counts, lo=hi=0. Single distinct value → all in one bin (hi bumped so the range is non-degenerate).

- [ ] **Step 1: Write the failing test**

```csharp
// Assets/ProceduralWorld/Tests/HistogramTests.cs
using System.Collections.Generic;
using NUnit.Framework;
using ProceduralWorld.Life;

public class HistogramTests
{
    [Test]
    public void Bins_spread_values_across_range()
    {
        var vals = new List<float> { 0f, 1f, 2f, 3f, 4f };   // range [0,4], 4 bins -> width 1
        var counts = new int[4];
        Histogram.Bin(vals, 4, counts, out float lo, out float hi);
        Assert.AreEqual(0f, lo);
        Assert.AreEqual(4f, hi);
        // bin i covers [lo + i*w, lo+(i+1)*w); the max value lands in the last bin.
        Assert.AreEqual(5, counts[0] + counts[1] + counts[2] + counts[3]);
        Assert.AreEqual(1, counts[3], "value at hi lands in last bin");
    }

    [Test]
    public void Empty_input_is_all_zero()
    {
        var counts = new int[8];
        Histogram.Bin(new List<float>(), 8, counts, out float lo, out float hi);
        Assert.AreEqual(0f, lo); Assert.AreEqual(0f, hi);
        foreach (var c in counts) Assert.AreEqual(0, c);
    }

    [Test]
    public void Single_value_does_not_divide_by_zero()
    {
        var counts = new int[4];
        Histogram.Bin(new List<float> { 2f, 2f, 2f }, 4, counts, out float lo, out float hi);
        Assert.AreEqual(3, counts[0] + counts[1] + counts[2] + counts[3]);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Owner-run: EditMode → `HistogramTests` → FAIL.

- [ ] **Step 3: Write minimal implementation** (append to `AnalyticsData.cs`)

```csharp
    public static class Histogram
    {
        public static void Bin(IReadOnlyList<float> vals, int bins, int[] counts, out float lo, out float hi)
        {
            for (int i = 0; i < counts.Length; i++) counts[i] = 0;
            lo = 0f; hi = 0f;
            if (vals == null || vals.Count == 0 || bins <= 0) return;

            lo = float.MaxValue; hi = float.MinValue;
            for (int i = 0; i < vals.Count; i++) { float v = vals[i]; if (v < lo) lo = v; if (v > hi) hi = v; }
            float span = hi - lo;
            if (span < 1e-9f) { hi = lo + 1e-6f; span = hi - lo; }   // degenerate -> one non-zero bin

            int nb = Mathf.Min(bins, counts.Length);
            for (int i = 0; i < vals.Count; i++)
            {
                int b = Mathf.Clamp((int)((vals[i] - lo) / span * nb), 0, nb - 1);   // hi maps to last bin
                counts[b]++;
            }
        }
    }
```

- [ ] **Step 4: Run test to verify it passes**

Owner-run: EditMode → `HistogramTests` → PASS.

- [ ] **Step 5: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/AnalyticsData.cs Assets/ProceduralWorld/Tests/HistogramTests.cs
git commit -m "feat(analytics): histogram binning util"
```

---

## Task 5: Plot.Sanitize (stale-key resilience) + DefaultDashboards

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/PlotModel.cs` (add `DefaultDashboards`, `PlotSanitizer`)
- Test: `Assets/ProceduralWorld/Tests/PlotSanitizeTests.cs`

**Interfaces:**
- Consumes: `ProceduralWorld.Life.AnalyticsRegistry` (`HasMetric`/`HasDimension`).
- Produces: PUBLIC `static class PlotSanitizer { void Sanitize(Dashboard d); }` — drops unknown keys from each plot (metric keys for Line, dimension keys for Hist/Scatter); a plot left with too few keys for its type is removed. PUBLIC `static class DefaultDashboards { DashboardStore Create(); }` — an "Overview" dashboard + an empty "Custom" dashboard.

- [ ] **Step 1: Write the failing test**

```csharp
// Assets/ProceduralWorld/Tests/PlotSanitizeTests.cs
using NUnit.Framework;
using ProceduralWorld;

public class PlotSanitizeTests
{
    [Test]
    public void Unknown_metric_keys_are_dropped_known_kept()
    {
        var d = new Dashboard {
            plots = { new Plot { type = PlotType.Line, keys = { "pop.total", "bogus.key" } } }
        };
        PlotSanitizer.Sanitize(d);
        Assert.AreEqual(1, d.plots.Count);
        CollectionAssert.AreEqual(new[] { "pop.total" }, d.plots[0].keys);
    }

    [Test]
    public void Plot_with_no_valid_keys_is_removed()
    {
        var d = new Dashboard {
            plots = {
                new Plot { type = PlotType.Scatter, keys = { "bogusX", "bogusY" } },
                new Plot { type = PlotType.Histogram, keys = { "mass" } }
            }
        };
        PlotSanitizer.Sanitize(d);
        Assert.AreEqual(1, d.plots.Count);
        Assert.AreEqual(PlotType.Histogram, d.plots[0].type);
    }

    [Test]
    public void Default_dashboards_survive_sanitize_unchanged()
    {
        var store = DefaultDashboards.Create();
        Assert.GreaterOrEqual(store.dashboards.Count, 2);
        foreach (var d in store.dashboards)
        {
            int before = 0; foreach (var p in d.plots) before += p.keys.Count;
            PlotSanitizer.Sanitize(d);
            int after = 0; foreach (var p in d.plots) after += p.keys.Count;
            Assert.AreEqual(before, after, $"default dashboard '{d.name}' has an unknown key");
        }
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Owner-run: EditMode → `PlotSanitizeTests` → FAIL.

- [ ] **Step 3: Write minimal implementation** (append to `PlotModel.cs`, `namespace ProceduralWorld`; note the cross-namespace call to the registry)

```csharp
    public static class PlotSanitizer
    {
        static bool Known(PlotType t, string key) =>
            t == PlotType.Line ? Life.AnalyticsRegistry.HasMetric(key)
                               : Life.AnalyticsRegistry.HasDimension(key);

        static int MinKeys(PlotType t) => t == PlotType.Scatter ? 2 : 1;

        public static void Sanitize(Dashboard d)
        {
            if (d == null || d.plots == null) return;
            for (int i = d.plots.Count - 1; i >= 0; i--)
            {
                var p = d.plots[i];
                p.keys.RemoveAll(k => !Known(p.type, k));
                if (p.keys.Count < MinKeys(p.type)) d.plots.RemoveAt(i);
            }
        }
    }

    public static class DefaultDashboards
    {
        public static DashboardStore Create()
        {
            var store = new DashboardStore { active = 0 };
            store.dashboards.Add(new Dashboard {
                name = "Overview", columns = 2,
                plots = {
                    new Plot { type = PlotType.Line, title = "Population",
                               keys = { "pop.total", "pop.diet.photo", "pop.diet.chemo", "pop.diet.snow" } },
                    new Plot { type = PlotType.Line, title = "Vital rates",
                               keys = { "births/s", "deaths/s" } },
                    new Plot { type = PlotType.Line, title = "Energy & food",
                               keys = { "energy.mean", "plankton.avg", "snow.avg" },
                               options = new PlotOptions { normalize = true } },
                    new Plot { type = PlotType.Line, title = "Diversity",
                               keys = { "species.count" } },
                }
            });
            store.dashboards.Add(new Dashboard { name = "Custom", columns = 3 });
            return store;
        }
    }
```

- [ ] **Step 4: Run test to verify it passes**

Owner-run: EditMode → `PlotSanitizeTests` → PASS. (If a default key ever fails the third test, that key is a typo against the registry — fix the default, not the test.)

- [ ] **Step 5: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/PlotModel.cs Assets/ProceduralWorld/Tests/PlotSanitizeTests.cs
git commit -m "feat(analytics): plot sanitize + default dashboards"
```

---

## Task 6: PlotRenderers + DimensionCollector

**Files:**
- Create: `Assets/ProceduralWorld/Scripts/PlotRenderers.cs`

**Interfaces:**
- Consumes: `ProceduralWorld.Graph` (`Series`, `Render`, `GW`, `GH`, `NewTex`), `ProceduralWorld.Plot`, `ProceduralWorld.Life.IColonyView`, `AnalyticsRegistry.DimAccessorOf`, `FilterEval`, `Histogram`.
- Produces:
  - INTERNAL `static class DimensionCollector { void Collect(IColonyView view, string dimKey, FilterMode mode, int arg, List<float> outBuf); void Collect2(IColonyView view, string xKey, string yKey, FilterMode mode, int arg, List<float> outX, List<float> outY); }` — walks the view once, applies the filter on `(e.Plan, e.Vent)`, appends `acc(e)` to the reusable buffer(s).
  - INTERNAL `static class PlotRenderers { void DrawHistogram(Texture2D tex, Color32[] px, IReadOnlyList<float> vals, int bins); void DrawScatter(Texture2D tex, Color32[] px, IReadOnlyList<float> xs, IReadOnlyList<float> ys); }` — GC-free pixel fills mirroring `Graph.Render`'s buffer style. (Line plots reuse `Graph.Render` directly in AnalyticsScreen; no new line renderer needed.)

This task is verified by **compile + in-editor visual** (IMGUI/texture output is not unit-testable; the binning it depends on is already covered by Task 4).

- [ ] **Step 1: Write the implementation**

```csharp
// Assets/ProceduralWorld/Scripts/PlotRenderers.cs
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    internal static class DimensionCollector
    {
        // Single pass over the live view; EntView never escapes (accessor returns a float).
        public static void Collect(IColonyView view, string dimKey, ProceduralWorld.FilterMode mode, int arg, List<float> outBuf)
        {
            outBuf.Clear();
            var acc = AnalyticsRegistry.DimAccessorOf(dimKey);
            if (view == null || acc == null) return;
            int n = view.EntCount;
            for (int i = 0; i < n; i++)
            {
                var e = view.ViewAt(i);
                if (FilterEval.Matches(e.Plan, e.Vent, mode, arg)) outBuf.Add(acc(e));
            }
        }

        public static void Collect2(IColonyView view, string xKey, string yKey, ProceduralWorld.FilterMode mode, int arg,
                                    List<float> outX, List<float> outY)
        {
            outX.Clear(); outY.Clear();
            var ax = AnalyticsRegistry.DimAccessorOf(xKey);
            var ay = AnalyticsRegistry.DimAccessorOf(yKey);
            if (view == null || ax == null || ay == null) return;
            int n = view.EntCount;
            for (int i = 0; i < n; i++)
            {
                var e = view.ViewAt(i);
                if (FilterEval.Matches(e.Plan, e.Vent, mode, arg)) { outX.Add(ax(e)); outY.Add(ay(e)); }
            }
        }
    }

    internal static class PlotRenderers
    {
        static readonly Color32 Bg = new Color32(12, 16, 22, 220);
        static readonly Color32 Axis = new Color32(40, 48, 58, 255);
        static readonly Color32 BarCol = new Color32(120, 190, 230, 255);
        static readonly Color32 DotCol = new Color32(150, 210, 160, 255);

        // Reuses a bins buffer sized to Graph.GW columns; caller passes a pre-binned vals list.
        public static void DrawHistogram(Texture2D tex, Color32[] px, IReadOnlyList<float> vals, int bins)
        {
            int W = Graph.GW, H = Graph.GH;
            for (int i = 0; i < px.Length; i++) px[i] = Bg;
            for (int x = 0; x < W; x++) px[x] = Axis;   // baseline

            int nb = Mathf.Clamp(bins, 1, W);
            var counts = new int[nb];   // small (<=W); acceptable one-off. (Callers may pool if profiling demands.)
            Histogram.Bin(vals, nb, counts, out _, out _);
            int maxC = 1; for (int i = 0; i < nb; i++) if (counts[i] > maxC) maxC = counts[i];

            int colW = Mathf.Max(1, W / nb);
            for (int b = 0; b < nb; b++)
            {
                int barH = Mathf.Clamp(Mathf.RoundToInt((float)counts[b] / maxC * (H - 2)), 0, H - 1);
                int x0 = b * colW, x1 = Mathf.Min(W, x0 + colW - 1);
                for (int x = x0; x < x1; x++)
                    for (int y = 0; y <= barH; y++) px[y * W + x] = BarCol;
            }
            tex.SetPixels32(px); tex.Apply();
        }

        public static void DrawScatter(Texture2D tex, Color32[] px, IReadOnlyList<float> xs, IReadOnlyList<float> ys)
        {
            int W = Graph.GW, H = Graph.GH;
            for (int i = 0; i < px.Length; i++) px[i] = Bg;
            int n = Mathf.Min(xs.Count, ys.Count);
            if (n == 0) { tex.SetPixels32(px); tex.Apply(); return; }

            float xlo = float.MaxValue, xhi = float.MinValue, ylo = float.MaxValue, yhi = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                if (xs[i] < xlo) xlo = xs[i]; if (xs[i] > xhi) xhi = xs[i];
                if (ys[i] < ylo) ylo = ys[i]; if (ys[i] > yhi) yhi = ys[i];
            }
            float xs2 = Mathf.Max(xhi - xlo, 1e-6f), ys2 = Mathf.Max(yhi - ylo, 1e-6f);
            for (int i = 0; i < n; i++)
            {
                int px2 = Mathf.Clamp(Mathf.RoundToInt((xs[i] - xlo) / xs2 * (W - 1)), 0, W - 1);
                int py2 = Mathf.Clamp(Mathf.RoundToInt((ys[i] - ylo) / ys2 * (H - 1)), 0, H - 1);
                px[py2 * W + px2] = DotCol;
            }
            tex.SetPixels32(px); tex.Apply();
        }
    }
}
```

- [ ] **Step 2: Compile check**

Run `mcp__coplay-mcp__check_compile_errors` → clean. (`DrawHistogram`'s `out lo/hi` shadow is fine; the `new int[nb]` is a known small alloc — a later optimization pass may pool it, but correctness-first here.)

- [ ] **Step 3: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/PlotRenderers.cs
git commit -m "feat(analytics): plot renderers + dimension collector"
```

---

## Task 7: AnalyticsScreen — dashboard data plumbing (ColonySample + per-metric series)

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs`

**Interfaces:**
- Consumes: `colony.Snap`, `colony.Trophy`, `colony.PlanktonDensity`, `colony.SnowDensity`, `colony.VentBiomass`, `colony.AvgLifespan`, `colony.CensusCached`, `colony.AnalyticsEpoch`; `AnalyticsRegistry`, `ColonySample`, `Graph.Series`.
- Produces (private fields/methods on `AnalyticsScreen`): `Dictionary<string, Graph.Series> _metricSeries`; `Graph.Series MetricSeries(string key)` (lazy create); `ColonySample BuildSample()`; a push in the existing `AnalyticsEpoch` edge handler that feeds every metric series currently referenced by any Line plot.

**Context:** `AnalyticsScreen` already samples per epoch in a `PushSeries`-style method invoked from the `AnalyticsEpoch` edge in `LateUpdate` (see the existing `sPop.Push(snap.pop)` block ~line 439). Add the generic push alongside it; do NOT remove the legacy tab pushes yet (that happens in Task 10).

- [ ] **Step 1: Add the fields + sample builder**

Add near the other series fields:

```csharp
        // --- Plot builder: per-metric ring buffers, created lazily for each metric key a Line plot references ---
        readonly Dictionary<string, Graph.Series> _metricSeries = new Dictionary<string, Graph.Series>();
        Graph.Series MetricSeries(string key)
        {
            if (!_metricSeries.TryGetValue(key, out var s)) { s = new Graph.Series(1f); _metricSeries[key] = s; }
            return s;
        }

        Life.ColonySample BuildSample()
        {
            var s = new Life.ColonySample();
            if (colony == null) return s;
            s.snap        = colony.Snap;
            s.trophy      = colony.Trophy;
            s.planktonAvg = colony.PlanktonDensity;
            s.snowAvg     = colony.SnowDensity;
            s.ventBiomass = colony.VentBiomass;
            s.avgLifespan = colony.AvgLifespan;
            s.speciesCount = colony.CensusCached != null ? colony.CensusCached.Count : 0;
            s.epochSeconds = 0.5f;   // AnalyticsEpoch cadence (matches the 0.5s colony scan clock)
            return s;
        }
```

- [ ] **Step 2: Push metric series on the epoch edge**

In the existing `AnalyticsEpoch`-edge push method (the one that begins `var snap = colony.Snap; sPop.Push(...)`), append:

```csharp
            // Generic builder series: push every metric that any current Line plot references.
            if (_metricSeries.Count > 0)
            {
                var sample = BuildSample();
                foreach (var kv in _metricSeries)
                {
                    var m = Life.AnalyticsRegistry.MetricByKey(kv.Key);
                    if (m != null) kv.Value.Push(m.sample(sample));
                }
            }
```

(The dictionary is populated lazily in Task 8 when a dashboard's Line plots are scanned; until then this loop is a no-op — safe to land now.)

- [ ] **Step 3: Compile check**

Run `mcp__coplay-mcp__check_compile_errors` → clean.

- [ ] **Step 4: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs
git commit -m "feat(analytics): per-metric series plumbing + ColonySample builder"
```

---

## Task 8: AnalyticsScreen — dashboard load/save + grid render (line plots)

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs`

**Interfaces:**
- Consumes: `DashboardStore`, `DefaultDashboards`, `PlotSanitizer`, `System.IO.File`, `Application.persistentDataPath`; the Task 7 `_metricSeries`/`MetricSeries`.
- Produces: `DashboardStore _store`; `string StorePath`; `void LoadStore()` / `void SaveStore()`; `void EnsureMetricSeries()` (registers every Line-plot metric key into `_metricSeries`); `void DrawDashboard(Rect area)` + `void DrawPlot(Rect cell, Plot p)` (Line branch only this task); a dashboard switcher header.

**Context:** Follow the existing chart layout conventions in `DrawPopulation` (uses `GraphRect(...)`, `DrawGraphHover(...)`, `Graph.Draw`). For the builder, a plain `Graph.Draw(cell, tex, lbl, title)` per plot is sufficient; hover bubbles are optional polish (defer).

- [ ] **Step 1: Store load/save + lifecycle**

```csharp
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
            _activeDash = Mathf.Clamp(_store.active, 0, _store.dashboards.Count - 1);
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
```

Call `LoadStore()` at the end of `Start()`. Call `SaveStore()` from `OnDisable()` (add if absent) and after every edit (Task 9).

- [ ] **Step 2: Grid + line-plot render**

Add a `DrawDashboard` that flows `_store.dashboards[_activeDash].plots` into a `columns`-wide grid (compute cell rects like the existing 2-col chart grid in `DrawPopulation`, generalized to N columns), and a `DrawPlot` Line branch. Allocate one `Texture2D`/`Color32[]` per visible plot slot, pooled by slot index (mirror `txPop`/`pxPop` allocation):

```csharp
        // Pooled render targets, grown to the max plots shown in one frame.
        readonly List<Texture2D> _plotTex = new List<Texture2D>();
        readonly List<Color32[]> _plotPx  = new List<Color32[]>();
        void EnsurePlotTargets(int n)
        {
            while (_plotTex.Count < n) { _plotTex.Add(Graph.NewTex()); _plotPx.Add(new Color32[Graph.GW * Graph.GH]); }
        }

        void DrawPlotLine(int slot, Rect cell, Plot p)
        {
            // Build the (Series, Color, vmax) list; normalize -> per-series vmax; else shared vmax across series.
            var lines = new List<(Graph.Series, Color, float)>(p.keys.Count);
            float shared = 1e-3f;
            for (int i = 0; i < p.keys.Count; i++)
            {
                if (!Life.AnalyticsRegistry.HasMetric(p.keys[i])) continue;
                var s = MetricSeries(p.keys[i]);
                if (s.vmax > shared) shared = s.vmax;
                lines.Add((s, PlotPalette(i), 0f));   // vmax filled below
            }
            for (int i = 0; i < lines.Count; i++)
            {
                float vmax = p.options.normalize ? lines[i].Item1.vmax : shared;
                lines[i] = (lines[i].Item1, lines[i].Item2, Mathf.Max(vmax, 1e-3f));
            }
            Graph.Render(_plotTex[slot], _plotPx[slot], lines.ToArray());
            Graph.Draw(cell, _plotTex[slot], lbl, PlotTitle(p));
        }

        static Color PlotPalette(int i)
        {
            // Deterministic distinct hues; matches the panel's existing green/orange/blue vocabulary.
            switch (i % 6)
            {
                case 0: return new Color(0.55f, 0.85f, 1f);
                case 1: return new Color(0.55f, 1f, 0.65f);
                case 2: return new Color(1f, 0.65f, 0.35f);
                case 3: return new Color(0.9f, 0.6f, 0.95f);
                case 4: return new Color(0.95f, 0.9f, 0.5f);
                default: return new Color(0.8f, 0.85f, 0.92f);
            }
        }
        static string PlotTitle(Plot p) => string.IsNullOrEmpty(p.title) ? string.Join(" · ", p.keys) : p.title;
```

`DrawDashboard` computes `cols = dashboard.columns`, `rows = ceil(plots/cols)`, cell size from `area`, calls `EnsurePlotTargets(plots.Count)`, and dispatches `DrawPlotLine` for `PlotType.Line` (Hist/Scatter added in Task 9). The `List` allocations in `DrawPlotLine` are per-plot-per-frame — acceptable for a first cut; note as a follow-up optimization (pool the arrays) if the panel shows GC spikes.

- [ ] **Step 3: Route the panel to the dashboard**

Add a "DASHBOARD" tab as tab 0 (temporary — becomes the default view in Task 10). Its draw calls `DrawDashboard(gridArea)` plus a top switcher row that renders `_store.dashboards[i].name` as clickable buttons setting `_activeDash` (and calling `EnsureMetricSeries()` on switch).

- [ ] **Step 4: Compile + visual check**

`check_compile_errors` clean. Then owner-run visual: `play_game`, open F3, DASHBOARD tab shows the Overview grid; lines populate within a few epochs. Confirm `analytics-dashboards.json` appears under `Application.persistentDataPath` after `SaveStore` (on disable).

- [ ] **Step 5: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs
git commit -m "feat(analytics): dashboard store load/save + line-plot grid"
```

---

## Task 9: AnalyticsScreen — plot editor + histogram/scatter render

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs`

**Interfaces:**
- Consumes: `PlotRenderers`, `DimensionCollector`, `AnalyticsRegistry.MetricDefs`/`DimensionDefs`, `((Life.IColonyView)colony)`.
- Produces: editor state + `void DrawPlotEditor()`; `DrawPlotHist`/`DrawPlotScatter`; reusable `List<float> _dimX, _dimY`; per-plot `+ new plot` / `edit` / `✕` controls; `SaveStore()` after each edit.

- [ ] **Step 1: Hist/scatter render branches**

```csharp
        readonly List<float> _dimX = new List<float>(1024);
        readonly List<float> _dimY = new List<float>(1024);

        void DrawPlotHist(int slot, Rect cell, Plot p)
        {
            var view = colony as Life.IColonyView;
            if (view == null || p.keys.Count < 1) return;
            Life.DimensionCollector.Collect(view, p.keys[0], p.filterMode, p.filterArg, _dimX);
            Life.PlotRenderers.DrawHistogram(_plotTex[slot], _plotPx[slot], _dimX, p.options.bins);
            Graph.Draw(cell, _plotTex[slot], lbl, PlotTitle(p));
        }

        void DrawPlotScatter(int slot, Rect cell, Plot p)
        {
            var view = colony as Life.IColonyView;
            if (view == null || p.keys.Count < 2) return;
            Life.DimensionCollector.Collect2(view, p.keys[0], p.keys[1], p.filterMode, p.filterArg, _dimX, _dimY);
            Life.PlotRenderers.DrawScatter(_plotTex[slot], _plotPx[slot], _dimX, _dimY);
            Graph.Draw(cell, _plotTex[slot], lbl, PlotTitle(p));
        }
```

Wire both branches into `DrawDashboard`'s dispatch (`PlotType.Histogram` → `DrawPlotHist`, `PlotType.Scatter` → `DrawPlotScatter`), alongside the Line branch from Task 8.

- [ ] **Step 2: Plot editor popup**

Add editor state (`bool _editorOpen; int _editIndex = -1; Plot _editDraft;`). `DrawPlotEditor()` renders (using existing `GUI`/`GUILayout` + the panel's styles):
- **Type** selector (Line/Histogram/Scatter) — segmented buttons.
- **Series menu**: iterate `AnalyticsRegistry.MetricDefs` (Line) or `DimensionDefs` (Hist/Scatter), grouped by `SeriesCategory`, each a toggle that adds/removes the key from `_editDraft.keys`. Enforce arity: Histogram keeps last-picked single key; Scatter keeps two (X then Y).
- **Filter** (Hist/Scatter): `FilterMode` dropdown; for `Species`, a scrollable list of live clades from `colony.CensusCached` (label `BinomialOf`/`GenusOf` via the plan id `Species.plan`; set `filterArg = plan`); for `Vent`, a 0/1 toggle.
- **Options**: normalize / bins slider / log toggle.
- **Save** → commit `_editDraft` into `_store.dashboards[_activeDash].plots` (add or replace at `_editIndex`), `EnsureMetricSeries()`, `SaveStore()`, close. **Cancel** → discard.

`+ new plot` opens the editor with a fresh `_editDraft`; each plot cell gets a small `edit`/`✕` control row (✕ removes the plot + `SaveStore()`). Dashboard controls: `+ dashboard` (append a named empty `Dashboard`), rename (text field), `save` (explicit `SaveStore()`).

- [ ] **Step 3: Compile + visual check**

`check_compile_errors` clean. Owner-run visual: build a Line plot from picked metrics; a Histogram of `mass` filtered by a species; a Scatter of `mass × speed`. Confirm live update, removal, dashboard switch, and that edits persist across a stop→play (JSON reloaded).

- [ ] **Step 4: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs
git commit -m "feat(analytics): plot editor + histogram/scatter rendering"
```

---

## Task 10: Retire tribe tabs; keep Overview + LOG + TUNE; determinism guard

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs`

**Context:** The panel has 13 tabs (`tabNames`). Retire the founder-tribe-centric ones; keep the builder DASHBOARD (now primary), LOG, and TUNE. This removes the per-guild breakdown views and their `Draw*` methods, guild toggles, and now-unused series/textures — but ONLY those exclusively owned by retired tabs. Series still referenced by metrics come from `colony.*` accessors, not the retired fields, so removing the legacy `sDrift`/`sRift`/etc. push block is safe.

- [ ] **Step 1: Decide the kept set**

Keep tabs: `DASHBOARD` (index 0), `LOG`, `TUNE`. Remove: POPULATION, MORPHOLOGY, TRAITS, PLANTS, RADIATION, OUTLIERS, ECONOMY, MOBILITY, VIRUS, SPECIATION, SPATIAL. Rewrite `tabNames` to `{ "DASHBOARD", "LOG", "TUNE" }` and update the `_tabWidths`/`_tabContent` sizes (13 → 3) and the `static AnalyticsScreen()` ctor loops.

- [ ] **Step 2: Delete retired draw methods + their exclusive state**

Remove `DrawPopulation`, `DrawMorphology`, `DrawTraits`, `DrawPlants`, `DrawRadiation`, `DrawOutliers`, `DrawEconomy`, `DrawMobility`, `DrawVirus`, `DrawSpeciation`, `DrawSpatial` and the fields used ONLY by them (their `Graph.Series`, `Texture2D`, `Color32[]`, CachedText, scroll offsets, the `activeGuild`/`GuildNames` morph-toggle machinery, `_boomBustFields` if only TUNE-independent — verify: `_boomBustFields` is used by TUNE, so KEEP it). Update the `OnGUI` tab-dispatch `switch` to the 3 kept tabs. Leave `LOG` and `TUNE` draw methods and the epoch/trophy push code they depend on intact.

  Caution: the epoch push method (Task 7 target) currently also pushes legacy series (`sPop`, `sDrift`, …). Remove only the pushes whose target series were deleted; keep `BuildSample()` + the `_metricSeries` push. Keep any `colony.*` reads still needed by LOG/TUNE.

- [ ] **Step 3: Make DASHBOARD the default**

Set initial `tab = 0` (DASHBOARD). Remove the temporary tab-0 wording from Task 8; the Overview dashboard is now the zero-setup landing view.

- [ ] **Step 4: Compile + visual check**

`check_compile_errors` clean. Owner-run: F3 opens to DASHBOARD; LOG and TUNE still work; no missing-method or null-texture errors in `get_unity_logs`.

- [ ] **Step 5: Determinism guard (owner-run)**

This feature adds no sim code, so the goldens MUST be unchanged. Owner runs:
- PlayMode → `GoldenMasterDeterminismTests` (the `Life_census` golden) → PASS unchanged.
- PlayMode → `EmbodiedOracleTests` → PASS unchanged (checksum identical).

If either changes, STOP — something touched sim state (it should not). Investigate before proceeding.

- [ ] **Step 6: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs
git commit -m "refactor(analytics): retire tribe tabs; dashboard-first panel (keep LOG + TUNE)"
```

---

## Self-Review Notes (author)

- **Spec coverage:** two registries (T2), three plot types (line T8, hist/scatter T9), filters All/Species/Vent (T3/T9), JSON persistence to user file + code defaults (T1/T5/T8), retire-tribe/keep-essentials (T10), determinism guard (T10). ✓
- **EntView ref-struct constraint** honored: `DimAccessor` named delegate (T2), `FilterEval` over primitives (T3), collection via `IColonyView` (T6). ✓
- **Test visibility:** all unit-tested surfaces are public (`Plot*`, `AnalyticsRegistry` keys, `FilterEval`, `Histogram`, `PlotSanitizer`, `DefaultDashboards`). Internal `Dimension`/collection verified visually. ✓
- **Type consistency:** `DrawHistogram` `out lo/hi` is discarded at call sites (T9 note); `MetricSeries`/`_metricSeries` names consistent T7→T9; `ColonySample`/`G0`/`RateBorn` used only in T2. ✓
- **Known first-cut allocations** (per-plot `List`/`int[]` in T6/T8) are flagged as follow-up optimizations, not silently shipped. ✓
