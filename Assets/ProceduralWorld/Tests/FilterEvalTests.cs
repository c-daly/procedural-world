using NUnit.Framework;
using ProceduralWorld;

namespace ProceduralWorld.Life.Tests
{
    public class FilterEvalTests
    {
        [Test]
        public void All_matches_everything()
        {
            Assert.IsTrue(FilterEval.Matches(3, false, PlotFilter.All, 0));
            Assert.IsTrue(FilterEval.Matches(-1, true, PlotFilter.All, 99));
        }

        [Test]
        public void Species_matches_only_that_clade()
        {
            Assert.IsTrue(FilterEval.Matches(7, false, PlotFilter.Species, 7));
            Assert.IsFalse(FilterEval.Matches(8, false, PlotFilter.Species, 7));
        }

        [Test]
        public void Vent_matches_by_flag()
        {
            Assert.IsTrue(FilterEval.Matches(0, true,  PlotFilter.Vent, 1));
            Assert.IsFalse(FilterEval.Matches(0, false, PlotFilter.Vent, 1));
            Assert.IsTrue(FilterEval.Matches(0, false, PlotFilter.Vent, 0));
        }
    }
}
