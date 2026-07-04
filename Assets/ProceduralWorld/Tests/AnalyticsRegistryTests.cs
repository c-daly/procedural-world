using System.Collections.Generic;
using NUnit.Framework;

namespace ProceduralWorld.Life.Tests
{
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
}
