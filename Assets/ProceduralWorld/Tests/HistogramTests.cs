using System.Collections.Generic;
using NUnit.Framework;

namespace ProceduralWorld.Life.Tests
{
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
            Assert.AreEqual(5, counts[0] + counts[1] + counts[2] + counts[3]);
            // Bin edges [0,1) [1,2) [2,3) [3,4]; the top edge is inclusive, so the last bin holds BOTH 3 and 4.
            Assert.AreEqual(1, counts[0]);
            Assert.AreEqual(1, counts[1]);
            Assert.AreEqual(1, counts[2]);
            Assert.AreEqual(2, counts[3], "hi value lands in the last (top-edge-inclusive) bin");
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
}
