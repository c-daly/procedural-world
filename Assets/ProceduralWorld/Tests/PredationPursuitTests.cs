using NUnit.Framework;

namespace ProceduralWorld.Life.Tests
{
    // SP3 P3: the grip integral is a pure static -> capture dynamics are EditMode-testable without the sim.
    public class PredationPursuitTests
    {
        [Test]
        public void Grip_accumulates_in_range_and_converts()
        {
            float g = 0f;
            for (int t = 0; t < 100 && g < 1.5f; t++)
                g = OceanColony.GripStep(g, dist: 1f, strikeRange: 2f, gripRate: 1f, releaseRate: 1.5f, gripThreshold: 1.5f, dt: 0.02f);
            Assert.GreaterOrEqual(g, 1.5f, "in-range contact converts to the capture threshold");
        }

        [Test]
        public void Grip_decays_out_of_range_so_prey_escapes()
        {
            float g = 1.0f;
            for (int t = 0; t < 100; t++)
                g = OceanColony.GripStep(g, dist: 10f, strikeRange: 2f, gripRate: 1f, releaseRate: 1.5f, gripThreshold: 1.5f, dt: 0.02f);
            Assert.AreEqual(0f, g, 1e-4f, "sustained out-of-range decays grip to 0 (escape)");
        }
    }
}
