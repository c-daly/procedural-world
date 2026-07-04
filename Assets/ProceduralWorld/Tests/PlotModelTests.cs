using NUnit.Framework;
using ProceduralWorld;

namespace ProceduralWorld.Life.Tests
{
    public class PlotModelTests
    {
        [Test]
        public void DashboardStore_round_trips_through_json()
        {
            var store = new DashboardStore { active = 1 };
            store.dashboards.Add(new PlotDashboard {
                name = "Overview", columns = 2,
                plots = { new Plot { type = PlotType.Line, keys = { "pop.total", "energy.mean" } } }
            });
            store.dashboards.Add(new PlotDashboard {
                name = "Custom", columns = 3,
                plots = {
                    new Plot { type = PlotType.Histogram, keys = { "mass" },
                               filterMode = PlotFilter.Species, filterArg = 4,
                               options = new PlotOptions { bins = 32, logScale = true } },
                    new Plot { type = PlotType.Scatter, keys = { "mass", "speed" },
                               filterMode = PlotFilter.Vent, filterArg = 1 }
                }
            });

            var back = DashboardStore.FromJson(DashboardStore.ToJson(store));

            Assert.AreEqual(1, back.active);
            Assert.AreEqual(2, back.dashboards.Count);
            Assert.AreEqual("Custom", back.dashboards[1].name);
            var hist = back.dashboards[1].plots[0];
            Assert.AreEqual(PlotType.Histogram, hist.type);
            Assert.AreEqual("mass", hist.keys[0]);
            Assert.AreEqual(PlotFilter.Species, hist.filterMode);
            Assert.AreEqual(4, hist.filterArg);
            Assert.AreEqual(32, hist.options.bins);
            Assert.IsTrue(hist.options.logScale);
            var scat = back.dashboards[1].plots[1];
            Assert.AreEqual(2, scat.keys.Count);
            Assert.AreEqual("speed", scat.keys[1]);
        }

        [Test]
        public void FromJson_returns_null_on_garbage()
        {
            Assert.IsNull(DashboardStore.FromJson(null));
            Assert.IsNull(DashboardStore.FromJson("   "));
            Assert.IsNull(DashboardStore.FromJson("{not valid json"));
        }
    }
}
