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

        // Task 9: PredTake blends the capture yield from the prey's momentary reserve toward its BODY tissue energy.
        // At bodyEnergyBlend=0 it is exactly transferFrac*prey.energy (byte-identical to today).
        [Test]
        public void PredTake_is_reserve_based_at_gain_0()
        {
            Assert.AreEqual(0.6f * 5f, OceanColony.PredTake(0.6f, 5f, OceanColony.bodyEnergyPerMass, 0.001f, 0f), 1e-4f,
                "bodyEnergyBlend=0 -> yield == transferFrac*prey.energy (byte-identical, density Lerp'd out)");
        }

        // Task 9: at gain 1 a big-bodied prey with a nearly-empty reserve is worth its BODY, not its reserve.
        [Test]
        public void PredTake_tracks_body_energy_at_gain_1()
        {
            const float tf = 0.6f, starvedReserve = 0.01f, preyMass = 0.3f;
            float reserveYield = OceanColony.PredTake(tf, starvedReserve, OceanColony.bodyEnergyPerMass, preyMass, 0f);
            float bodyYield    = OceanColony.PredTake(tf, starvedReserve, OceanColony.bodyEnergyPerMass, preyMass, 1f);
            Assert.AreEqual(tf * OceanColony.bodyEnergyPerMass * preyMass, bodyYield, 1e-4f,
                "gain 1 -> transferFrac*bodyEnergyPerMass*mBodyEval");
            Assert.Greater(bodyYield, reserveYield,
                "a starved big-bodied prey yields far more body-energy than its momentary reserve");
        }

        // Task 1: SeizeScale is the pure carnivory->seize-rate curve (super-linear: carnivory^2). A near-herbivore
        // barely seizes; an apex carnivore seizes fast.
        [Test]
        public void SeizeScale_is_superlinear_in_carnivory()
        {
            Assert.Less(OceanColony.SeizeScale(0.05f), 0.01f, "near-herbivore barely seizes");
            Assert.Greater(OceanColony.SeizeScale(0.9f), 0.5f, "apex carnivore seizes fast");
        }

        // Task 10 (Fix P2): OverGape rejects prey whose body radius exceeds the predator's gape LENGTH
        // (GapeRatio * gape-area / predator-radius = L^2/L = L). Guarded by gapeLimitGain>0 -> at 0 never rejects.
        [Test]
        public void OverGape_is_disabled_at_gain_0()
        {
            Assert.IsFalse(OceanColony.OverGape(predMouth: 1f, predMBodyEval: 0.001f, preyMBodyEval: 1f, gapeLimitGain: 0f),
                "gapeLimitGain=0 -> no prey rejected on size (byte-identical)");
        }

        // Task 10: at gain 1 a big prey overwhelms a small predator's gape while a small prey fits. Inputs are
        // PHYSICALLY CONSISTENT (mouth is a gape AREA ~ L^2, so a small body carries a small mouth).
        [Test]
        public void OverGape_rejects_oversize_and_admits_fitting_prey_at_gain_1()
        {
            Assert.IsTrue(OceanColony.OverGape(predMouth: 0.1f, predMBodyEval: 0.1f, preyMBodyEval: 1f, gapeLimitGain: 1f),
                "a big prey exceeds a small predator's gape -> rejected");
            Assert.IsFalse(OceanColony.OverGape(predMouth: 0.1f, predMBodyEval: 0.1f, preyMBodyEval: 0.01f, gapeLimitGain: 1f),
                "a small prey fits the same predator's gape -> admitted");
            Assert.IsFalse(OceanColony.OverGape(predMouth: 1f, predMBodyEval: 1f, preyMBodyEval: 0.01f, gapeLimitGain: 1f),
                "a small prey fits a big wide-mouthed predator -> admitted");
        }

        // LAW (Fix P2): gape is a LENGTH that scales LINEARLY with predator size (Werner 1974; Mittelbach 1981).
        // Isometrically doubling the predator (all linear dims x2 -> gape AREA x4, body volume/mBodyEval x8) must
        // scale the gape cap x2 (a length), NOT x8 (its mass). Distinguishes the L^2/L=L fix from the prior L^2*L=L^3.
        [Test]
        public void GapeCap_scales_linearly_with_predator_size()
        {
            float baseCap    = OceanColony.GapeCap(predMouth: 0.2f,      predMBodyEval: 0.1f);
            float doubledCap = OceanColony.GapeCap(predMouth: 0.2f * 4f, predMBodyEval: 0.1f * 8f);
            Assert.AreEqual(2f, doubledCap / baseCap, 1e-4f,
                "gape scales with predator LENGTH (x2), not its mass (x8) -> dimension-correct L^2/L");
        }

        // LAW (Fix P1): capture yield tracks prey BODY MASS (the size refuge) at a scale the reserve can represent.
        // Bigger prey yields strictly more, and a typical prey lands BELOW energyCap (16) so the size gradient survives
        // the clamp -- the physical 5e6 density saturated every capture flat, erasing the very signal Task 9 exists for.
        [Test]
        public void PredTake_yield_is_size_graded_below_the_reserve_cap()
        {
            const float tf = 0.6f, blend = 1f, energyCap = 16f;
            float small = OceanColony.PredTake(tf, 0f, OceanColony.bodyEnergyPerMass, 0.1f, blend);
            float large = OceanColony.PredTake(tf, 0f, OceanColony.bodyEnergyPerMass, 0.5f, blend);
            Assert.Greater(large, small, "yield increases with prey body mass -> size refuge");
            Assert.Less(large, energyCap, "a typical prey's yield stays below energyCap so the clamp preserves the size gradient");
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

        // Task 4: the legacy mean-field HUNT (free-mint crowd bite) is INACTIVE under the committed contact-encounter
        // config (smallWorld=true, EncounterGain>0), so huntTake stays 0 and ResolveCaptures is the sole transfer.
        [Test]
        public void MeanFieldHunt_is_inactive_under_committed_encounter_config()
        {
            Assert.IsFalse(OceanColony.MeanFieldHuntActive(smallWorld: true, encounterGain: 1f),
                "committed config (smallWorld + EncounterGain>0) gates the mean-field bite OFF");
            Assert.IsTrue(OceanColony.MeanFieldHuntActive(smallWorld: true, encounterGain: 0f),
                "legacy EncounterGain=0 -> mean-field bite active");
            Assert.IsTrue(OceanColony.MeanFieldHuntActive(smallWorld: false, encounterGain: 1f),
                "non-smallWorld -> mean-field bite active");
        }
    }
}
