using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Plot-builder data registries (design: docs/superpowers/specs/2026-07-03-analytics-plot-builder-design.md).
    // Two catalogs: Metrics (scalar-over-time, sampled each epoch) and Dimensions (per-creature, read on demand).
    // Metadata (keys/labels) is static and colony-free -> unit-testable; the value delegates read already-computed
    // sim data (Snapshot/TrophyStats for metrics, EntView for dimensions), so this adds NO sim code.
    public enum SeriesCategory { Population, VitalRates, Energy, TraitMean, Movement, Body, Trait, Form, State }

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
        public float locoNetCruise, locoSpeed, locoYaw;   // embodied-body mean locomotion (m/s, m/s, rad/s)
        public int embodiedCount;                          // creatures currently running the full EBT physics body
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
    }

    public sealed class Metric
    {
        public readonly SeriesDef def;
        public readonly Func<ColonySample, float> sample;
        public Metric(SeriesDef def, Func<ColonySample, float> sample) { this.def = def; this.sample = sample; }
    }

    // Named delegate (NOT Func<EntView,float>): EntView is an internal ref struct and cannot be a generic type
    // argument, so the accessor must be a hand-declared delegate whose parameter is the ref struct.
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

        // One-line explanations surfaced in the plot editor (hover a series). Kept separate from the SeriesDef
        // so registration stays terse; look up with Describe(key).
        static readonly Dictionary<string, string> _desc = new Dictionary<string, string>();
        static void Desc(string key, string text) => _desc[key] = text;
        public static string Describe(string key) => (key != null && _desc.TryGetValue(key, out var d)) ? d : "";

        static AnalyticsRegistry()
        {
            // ---- Metrics: population ----
            M("pop.total",      "Population",        "n", SeriesCategory.Population, s => s.snap.pop);
            M("pop.diet.photo", "Diet: photo",       "n", SeriesCategory.Population, s => s.trophy.dietPhoto);
            M("pop.diet.chemo", "Diet: chemo",       "n", SeriesCategory.Population, s => s.trophy.dietChemo);
            M("pop.diet.snow",  "Diet: detritus",    "n", SeriesCategory.Population, s => s.trophy.dietSnow);
            M("pop.tribe.photo","Tribe: photo",      "n", SeriesCategory.Population, s => s.trophy.traitPhoto);
            M("pop.tribe.chemo","Tribe: chemo",      "n", SeriesCategory.Population, s => s.trophy.traitChemo);
            M("pop.tribe.snow", "Tribe: detritus",   "n", SeriesCategory.Population, s => s.trophy.traitSnow);
            M("pop.inTransit",  "Diet != tribe",     "n", SeriesCategory.Population, s => s.trophy.inTransit);
            M("species.count",  "Species",           "n", SeriesCategory.Population, s => s.speciesCount);
            // ---- Metrics: vital rates ----
            M("births/s",       "Births/s",          "1/s", SeriesCategory.VitalRates, s => s.RateBorn);
            M("deaths/s",       "Deaths/s",          "1/s", SeriesCategory.VitalRates, s => s.RateDied);
            M("death.starve/s", "Starvation/s",      "1/s", SeriesCategory.VitalRates, s => s.RateStarve);
            M("death.pred/s",   "Predation/s",       "1/s", SeriesCategory.VitalRates, s => s.RatePred);
            M("death.crush/s",  "Crush/s",           "1/s", SeriesCategory.VitalRates, s => s.RateCrush);
            M("death.age/s",    "Senescence/s",      "1/s", SeriesCategory.VitalRates, s => s.RateAge);
            M("death.lysis/s",  "Lysis/s",           "1/s", SeriesCategory.VitalRates, s => s.RateLysis);
            // ---- Metrics: energy / environment / diet mix ----
            M("energy.mean",    "Mean energy",       "E", SeriesCategory.Energy, s => s.G0.AvgEnergy);
            M("lifespan.mean",  "Mean lifespan",     "s", SeriesCategory.Energy, s => s.avgLifespan);
            M("plankton.avg",   "Plankton",          "c", SeriesCategory.Energy, s => s.planktonAvg);
            M("snow.avg",       "Marine snow",       "c", SeriesCategory.Energy, s => s.snowAvg);
            M("vent.biomass",   "Vent biomass",      "c", SeriesCategory.Energy, s => s.ventBiomass);
            M("mix.photo",      "Intake: photo",     "f", SeriesCategory.Energy, s => s.trophy.mixPhoto);
            M("mix.deep",       "Intake: deep",      "f", SeriesCategory.Energy, s => s.trophy.mixDeep);
            M("mix.chemo",      "Intake: chemo",     "f", SeriesCategory.Energy, s => s.trophy.mixChemo);
            M("mix.snow",       "Intake: snow",      "f", SeriesCategory.Energy, s => s.trophy.mixSnow);
            M("mix.hunt",       "Intake: hunt",      "f", SeriesCategory.Energy, s => s.trophy.mixHunt);
            M("mix.bacteria",   "Intake: bacteria",  "f", SeriesCategory.Energy, s => s.trophy.mixBacteria);
            M("purity",         "Diet purity",       "f", SeriesCategory.Energy, s => s.trophy.purity);
            M("switches",       "Lineage crossings", "n", SeriesCategory.Energy, s => s.trophy.switches);
            // ---- Metrics: trait means (population, from guild[0]) ----
            M("carnivory.mean", "Mean carnivory",    "f", SeriesCategory.TraitMean, s => s.G0.AvgCarnivory);
            M("mouth.mean",     "Mean mouth",        "f", SeriesCategory.TraitMean, s => s.G0.AvgMouth);
            M("mass.mean",      "Mean mass",         "M", SeriesCategory.TraitMean, s => s.G0.AvgMass);
            M("bulk.mean",      "Mean bulk",         "f", SeriesCategory.TraitMean, s => s.G0.AvgBulk);
            M("area.mean",      "Mean area",         "A", SeriesCategory.TraitMean, s => s.G0.AvgArea);
            M("density.mean",   "Mean density",      "d", SeriesCategory.TraitMean, s => s.G0.Density);
            M("swimProxy.mean", "Mean swim proxy",   "f", SeriesCategory.TraitMean, s => s.G0.AvgSwimProxy);
            M("fineness.mean",  "Mean fineness",     "f", SeriesCategory.TraitMean, s => s.G0.AvgFineness);
            M("propArea.mean",  "Mean prop area",    "f", SeriesCategory.TraitMean, s => s.G0.AvgPropArea);
            // ---- Metrics: locomotion (embodied EBT bodies -- the real swimming physics, not the swimProxy trait) ----
            M("loco.netCruise", "Net cruise speed",  "u/s", SeriesCategory.Movement,   s => s.locoNetCruise);
            M("loco.speed",     "Instant speed",     "u/s", SeriesCategory.Movement,   s => s.locoSpeed);
            M("loco.yaw",       "Mean |yaw rate|",   "r/s", SeriesCategory.Movement,   s => s.locoYaw);
            M("pop.embodied",   "Embodied bodies",   "n",   SeriesCategory.Population, s => s.embodiedCount);

            // ---- Dimensions: per-creature (EntView) ----
            D("mass",        "Body mass",   "M",   SeriesCategory.Body,  e => e.Mass);
            D("energy",      "Energy",      "E",   SeriesCategory.State, e => e.Energy);
            D("area",        "Area",        "A",   SeriesCategory.Body,  e => e.Area);
            D("carnivory",   "Carnivory",   "f",   SeriesCategory.Trait, e => e.Carnivory);
            D("density",     "Density",     "d",   SeriesCategory.Body,  e => e.Density);
            D("mouth",       "Mouth",       "f",   SeriesCategory.Trait, e => e.Mouth);
            D("bulk",        "Bulk",        "f",   SeriesCategory.Trait, e => e.Bulk);
            D("fineness",    "Fineness",    "f",   SeriesCategory.Form,  e => e.Fineness);
            D("girth",       "Girth",       "f",   SeriesCategory.Form,  e => e.Girth);
            D("propArea",    "Prop area",   "f",   SeriesCategory.Form,  e => e.PropArea);
            D("asymmetry",   "Asymmetry",   "f",   SeriesCategory.Form,  e => e.Asymmetry);
            D("compactness", "Compactness", "f",   SeriesCategory.Form,  e => e.Compactness);
            D("swimProxy",   "Swim proxy",  "f",   SeriesCategory.Movement, e => e.SwimProxy);
            D("agility",     "Agility",     "f",   SeriesCategory.Movement, e => e.Agility);
            D("speed",       "Speed",       "u/s", SeriesCategory.Movement, e => e.Speed);
            D("parts",       "Segments",    "n",   SeriesCategory.Body,  e => e.Parts);
            D("gen",         "Generation",  "n",   SeriesCategory.State, e => e.Gen);
            D("depth",       "Depth (y)",   "m",   SeriesCategory.State, e => e.Pos.y);

            // --- One-line explanations (shown in the plot editor when you hover a series) ---
            Desc("pop.total",       "Total living creatures.");
            Desc("pop.diet.photo",  "Creatures whose REALIZED diet is dominated by photosynthesis-derived food (sunlit plankton + deep microbes). Diet guild = argmax over the 3 base energy niches.");
            Desc("pop.diet.chemo",  "Creatures whose realized diet is dominated by vent chemosynthesis.");
            Desc("pop.diet.snow",   "Creatures whose realized diet is dominated by marine snow (detritus).");
            Desc("pop.tribe.photo", "Creatures GENETICALLY born into the photo tribe (trait trophy), regardless of what they actually eat.");
            Desc("pop.tribe.chemo", "Creatures genetically born into the chemo tribe (born-as, not necessarily realized).");
            Desc("pop.tribe.snow",  "Creatures genetically born into the detritus tribe (born-as).");
            Desc("pop.inTransit",   "Creatures whose realized diet differs from their genetic tribe -- trophic mobility in action.");
            Desc("species.count",   "Number of distinct live species (genome clusters).");
            Desc("births/s",        "Births per second (0.5s window).");
            Desc("deaths/s",        "Deaths per second, all causes.");
            Desc("death.starve/s",  "Deaths per second from starvation.");
            Desc("death.pred/s",    "Deaths per second from predation (being hunted).");
            Desc("death.crush/s",   "Deaths per second from pressure crushing (deeper than pressure tolerance).");
            Desc("death.age/s",     "Deaths per second from old age (senescence).");
            Desc("death.lysis/s",   "Deaths per second from viral lysis.");
            Desc("energy.mean",     "Mean stored energy per creature.");
            Desc("lifespan.mean",   "Mean lifespan (seconds) of the living population.");
            Desc("plankton.avg",    "Average plankton concentration across the world.");
            Desc("snow.avg",        "Average marine-snow (detritus) concentration.");
            Desc("vent.biomass",    "Total vent microbial biomass (the chemosynthetic food base).");
            Desc("mix.photo",       "Population fraction of intake energy from photosynthesis (sunlit plankton). The six mix.* fractions sum to ~1.");
            Desc("mix.deep",        "Population intake fraction from deep microbes (dark photo-equivalent).");
            Desc("mix.chemo",       "Population intake fraction from vent chemosynthesis.");
            Desc("mix.snow",        "Population intake fraction from marine snow (detritus).");
            Desc("mix.hunt",        "Population intake fraction from HUNTING other creatures -- this is carnivory as a diet. Hunting is a behavior layered on any base guild, so it is a fraction, not a separate diet-guild count.");
            Desc("mix.bacteria",    "Population intake fraction from grazing microbial mats (bacteria).");
            Desc("purity",          "Diet specialization index: 1 = pure specialists, lower = generalists with mixed diets.");
            Desc("switches",        "Lineage trophic crossings this window (offspring whose trophy differs from the parent's).");
            Desc("carnivory.mean",  "Population mean of the carnivory trait (hunting propensity / ability).");
            Desc("mouth.mean",      "Population mean mouth / gape size.");
            Desc("mass.mean",       "Population mean body mass.");
            Desc("bulk.mean",       "Population mean bulk (armor / robustness).");
            Desc("area.mean",       "Population mean body surface area.");
            Desc("density.mean",    "Population mean body density (buoyancy).");
            Desc("swimProxy.mean",  "Population mean swim-performance proxy.");
            Desc("fineness.mean",   "Population mean fineness ratio (streamlining).");
            Desc("propArea.mean",   "Population mean propulsive surface area.");

            Desc("mass",        "Body mass of one creature.");
            Desc("energy",      "Stored energy of one creature.");
            Desc("area",        "Body surface area.");
            Desc("carnivory",   "Carnivory trait -- propensity / ability to hunt and eat other creatures.");
            Desc("density",     "Body density (controls buoyancy).");
            Desc("mouth",       "Mouth / gape size.");
            Desc("bulk",        "Body bulk (armor / robustness).");
            Desc("fineness",    "Fineness ratio (streamlining).");
            Desc("girth",       "Body girth.");
            Desc("propArea",    "Propulsive surface area (fins / paddles).");
            Desc("asymmetry",   "Body asymmetry (left-right imbalance).");
            Desc("compactness", "Body compactness.");
            Desc("swimProxy",   "Swim-performance proxy (derived speed capability).");
            Desc("agility",     "Turning agility.");
            Desc("speed",       "Current swimming speed.");
            Desc("parts",       "Number of body segments / parts.");
            Desc("gen",         "Generation number (lineage depth since founding).");
            Desc("depth",       "Vertical position / depth (y). Deeper = more negative.");

            Desc("loco.netCruise", "Population mean NET cruise speed of embodied bodies (windowed |dCOM|/dt over ~5s) -- the REAL physics forward speed, distinct from the swimProxy trait.");
            Desc("loco.speed",     "Population mean instantaneous speed of embodied bodies (m/s).");
            Desc("loco.yaw",       "Population mean |yaw rate| of embodied bodies (rad/s) -- turning/recoil; high = wobbly, low = straight-tracking.");
            Desc("pop.embodied",   "Number of creatures currently running the full embodied EBT physics body.");
            Desc("swimProxy",      "Scale-free cruise-speed proxy from body shape (a TRAIT); compare against loco.netCruise which is the measured physics speed.");
        }
    }

    // Pure per-creature filter predicate over extracted primitives (EntView is a ref struct and cannot be
    // captured). Species keys on the emergent clade id (EntView.Plan); Vent on EntView.Vent.
    public static class FilterEval
    {
        public static bool Matches(int plan, bool vent, ProceduralWorld.PlotFilter mode, int arg)
        {
            switch (mode)
            {
                case ProceduralWorld.PlotFilter.Species: return plan == arg;
                case ProceduralWorld.PlotFilter.Vent:    return vent == (arg != 0);
                default:                                  return true;   // All
            }
        }
    }

    // Histogram binning: fills counts[0..bins) over the data's [min,max] range. Empty input -> all zero.
    // Degenerate (single distinct value) -> nudged non-zero span so there is no divide-by-zero.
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
            if (span < 1e-9f) { hi = lo + 1e-6f; span = hi - lo; }

            int nb = Mathf.Min(bins, counts.Length);
            for (int i = 0; i < vals.Count; i++)
            {
                int b = Mathf.Clamp((int)((vals[i] - lo) / span * nb), 0, nb - 1);
                counts[b]++;
            }
        }
    }
}
