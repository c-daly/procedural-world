using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld
{
    // Plot-builder data model (design: docs/superpowers/specs/2026-07-03-analytics-plot-builder-design.md).
    // Pure serializable config -- NO EntView / sim dependency, so it is unit-testable and JsonUtility-friendly.
    public enum PlotType { Line, Histogram, Scatter }

    // Per-creature filter for histogram/scatter. All axes are derivable from the existing EntView read seam:
    // Species keys on EntView.Plan (the emergent clade id); Vent on EntView.Vent. Realized-diet / tribe filters
    // are a documented follow-up (they need a new per-creature classifier the sim does not expose today).
    public enum PlotFilter { All, Species, Vent }

    [Serializable]
    public class PlotOptions
    {
        public bool normalize;      // line: rescale each series to its own max so different magnitudes coexist
        public int  bins = 24;      // histogram bin count
        public bool logScale;
        public bool dualAxis;
    }

    [Serializable]
    public class Plot
    {
        public PlotType type;
        public List<string> keys = new List<string>();   // Line: 1+ metric keys; Hist: 1 dim; Scatter: 2 dims (X,Y)
        public PlotFilter filterMode;                     // Hist/Scatter only
        public int filterArg;                             // Species: cladeId (EntView.Plan); Vent: 0|1
        public PlotOptions options = new PlotOptions();
        public string title = "";
        public int heightUnits = 2;   // grid height in half-row units: 1 = half, 2 = full, 4 = tall. 0 (old JSON) = full.
        public bool fullWidth;        // true = span all columns (a full-width row) instead of one column
    }

    [Serializable]
    public class PlotDashboard
    {
        public string name = "";
        public List<Plot> plots = new List<Plot>();
        public int columns = 3;
    }

    [Serializable]
    public class DashboardStore
    {
        public List<PlotDashboard> dashboards = new List<PlotDashboard>();
        public int active;

        public static string ToJson(DashboardStore s) => JsonUtility.ToJson(s);

        // Returns null on null/blank/invalid JSON (caller falls back to defaults) -- never throws.
        public static DashboardStore FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JsonUtility.FromJson<DashboardStore>(json); }
            catch { return null; }
        }
    }

    // Drops keys no longer in the registry (a persisted dashboard referencing a since-removed series degrades
    // gracefully instead of throwing) and removes any plot left with too few keys for its type.
    public static class PlotSanitizer
    {
        static bool Known(PlotType t, string key) =>
            t == PlotType.Line ? Life.AnalyticsRegistry.HasMetric(key)
                               : Life.AnalyticsRegistry.HasDimension(key);

        static int MinKeys(PlotType t) => t == PlotType.Scatter ? 2 : 1;

        public static void Sanitize(PlotDashboard d)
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

    // Code-default dashboards (committable, single source of truth -- the LifeEconomyConfig pattern). Shipped
    // when no user dashboard file exists yet: a zero-setup Overview + an empty Custom for the user to build on.
    public static class DefaultDashboards
    {
        public static DashboardStore Create()
        {
            var store = new DashboardStore { active = 0 };
            store.dashboards.Add(new PlotDashboard {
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
            store.dashboards.Add(new PlotDashboard { name = "Custom", columns = 3 });
            return store;
        }
    }
}
