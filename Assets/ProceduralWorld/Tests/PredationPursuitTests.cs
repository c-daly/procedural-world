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

        // Task 1: SeizeScale is the pure carnivory->seize-rate curve (super-linear: carnivory^2). A near-herbivore
        // barely seizes; an apex carnivore seizes fast.
        [Test]
        public void SeizeScale_is_superlinear_in_carnivory()
        {
            Assert.Less(OceanColony.SeizeScale(0.05f), 0.01f, "near-herbivore barely seizes");
            Assert.Greater(OceanColony.SeizeScale(0.9f), 0.5f, "apex carnivore seizes fast");
        }

        // Task 1: with seizeCarnBlend fully ramped to 1 (rate = gripRate * SeizeScale(carnivory)) and the COMMITTED
        // scene gripThreshold (1.5, SampleScene.unity:926 -- not the 2.5 code default), a near-herbivore's grip never
        // reaches the capture threshold over a sustained in-range window while an apex carnivore's does. Verified
        // arithmetic: rateApex = 1*0.81 = 0.81/s -> reaches 1.5 at tick 93 (dt=0.02s); rateHerbivore = 1*0.0025 =
        // 0.0025/s -> only 0.015 after 300 ticks, nowhere near threshold -- so 300 ticks separates the two cleanly.
        [Test]
        public void Seize_rate_scaled_by_carnivory_gates_capture_at_scene_threshold()
        {
            const float gripThreshold = 1.5f;
            const float gripRate = 1f;
            const float releaseRate = 2.5f;
            const float dt = 0.02f;

            float rateHerbivore = gripRate * OceanColony.SeizeScale(0.05f);
            float rateApex = gripRate * OceanColony.SeizeScale(0.9f);

            float gHerbivore = 0f, gApex = 0f;
            for (int t = 0; t < 300; t++)
            {
                gHerbivore = OceanColony.GripStep(gHerbivore, dist: 1f, strikeRange: 2f, gripRate: rateHerbivore, releaseRate: releaseRate, gripThreshold: gripThreshold, dt: dt);
                gApex = OceanColony.GripStep(gApex, dist: 1f, strikeRange: 2f, gripRate: rateApex, releaseRate: releaseRate, gripThreshold: gripThreshold, dt: dt);
            }
            Assert.Less(gHerbivore, gripThreshold, "carnivory=0.05 never accrues enough grip to capture");
            Assert.GreaterOrEqual(gApex, gripThreshold, "carnivory=0.9 captures well within the sustained-contact window");
        }
    }
}
