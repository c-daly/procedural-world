using NUnit.Framework;
using ProceduralWorld;

namespace ProceduralWorld.Life.Tests
{
    public class PlotSanitizeTests
    {
        [Test]
        public void Unknown_metric_keys_are_dropped_known_kept()
        {
            var d = new PlotDashboard {
                plots = { new Plot { type = PlotType.Line, keys = { "pop.total", "bogus.key" } } }
            };
            PlotSanitizer.Sanitize(d);
            Assert.AreEqual(1, d.plots.Count);
            CollectionAssert.AreEqual(new[] { "pop.total" }, d.plots[0].keys);
        }

        [Test]
        public void Plot_with_no_valid_keys_is_removed()
        {
            var d = new PlotDashboard {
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
}
