using NUnit.Framework;

namespace ProceduralWorld.Life.Tests
{
    // Task 2: couples the plankton-graze energy credit to the field depletion behind grazeStockCouple.
    // GrazeDepleteFrac is the pure carnivory-free blend curve: at 0 it reproduces today's small
    // concentration-fraction (grazeDeplete) exactly (byte-identical); at 1 it removes the FULL ingested
    // biomass, so the field loses exactly the biomass whose energy was credited (conservation).
    public class FeedingConservationTests
    {
        [Test]
        public void GrazeDepleteFrac_at_zero_is_byte_identical_to_todays_grazeDeplete()
        {
            const float grazeDeplete = 0.3f;
            Assert.AreEqual(grazeDeplete, OceanColony.GrazeDepleteFrac(grazeDeplete, 0f), 0f,
                "grazeStockCouple=0 must reproduce today's grazeDeplete fraction exactly (bit-identical default)");
        }

        [Test]
        public void GrazeDepleteFrac_at_one_removes_the_full_ingested_biomass()
        {
            const float grazeDeplete = 0.3f;
            Assert.AreEqual(1f, OceanColony.GrazeDepleteFrac(grazeDeplete, 1f), 0f,
                "grazeStockCouple=1 must couple depletion to the full ingest (energy banked == biomass removed)");
        }

        [Test]
        public void GrazeDepleteFrac_interpolates_monotonically_between_the_endpoints()
        {
            const float grazeDeplete = 0.3f;
            float half = OceanColony.GrazeDepleteFrac(grazeDeplete, 0.5f);
            Assert.Greater(half, grazeDeplete, "ramping the couple must never deplete LESS than today's baseline");
            Assert.Less(half, 1f, "a partial couple must not already remove the full ingest");
        }

        // Conservation invariant: the depleted fraction of the field must never exceed the full ingest
        // (the biomass whose energy was credited), for any blend in [0,1] and any grazeDeplete in [0,1].
        // depleted = GrazeDepleteFrac(...) * ingest <= 1 * ingest = ingest, with equality only at couple=1.
        [Test]
        public void Depleted_biomass_never_exceeds_the_ingested_biomass_whose_energy_was_banked()
        {
            const float ingest = 2.5f; // representative per-tick ingested biomass (arbitrary positive stand-in)
            foreach (float grazeDeplete in new[] { 0f, 0.1f, 0.3f, 0.9f, 1f })
            {
                foreach (float couple in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
                {
                    float depleted = OceanColony.GrazeDepleteFrac(grazeDeplete, couple) * ingest;
                    Assert.LessOrEqual(depleted, ingest + 1e-5f,
                        $"depleted biomass must not exceed the ingested biomass at grazeDeplete={grazeDeplete}, couple={couple}");
                }
            }
        }

        // Task 15: egestion = (1-AE) of the INGESTED BIOMASS routed to snow, replacing the lossy 0.12-of-ASSIMILATED-ENERGY
        // add. PhotoEgest at egestCouple=0 must reproduce today's photoIntake*fecalToSnow exactly (byte-identical default).
        [Test]
        public void PhotoEgest_at_zero_is_byte_identical_to_todays_energy_fraction_pump()
        {
            const float photoIntake = 1.4f, fecalToSnow = 0.12f, assimGraze = 0.35f, ingest = 2.5f;
            Assert.AreEqual(photoIntake * fecalToSnow, OceanColony.PhotoEgest(photoIntake, fecalToSnow, assimGraze, ingest, 0f), 0f,
                "egestCouple=0 must reproduce today's photoIntake*fecalToSnow egest exactly (bit-identical default)");
        }

        [Test]
        public void PhotoEgest_at_one_is_the_faithful_one_minus_AE_of_the_ingested_biomass()
        {
            const float photoIntake = 1.4f, fecalToSnow = 0.12f, assimGraze = 0.35f, ingest = 2.5f;
            Assert.AreEqual((1f - assimGraze) * ingest, OceanColony.PhotoEgest(photoIntake, fecalToSnow, assimGraze, ingest, 1f), 1e-6f,
                "egestCouple=1 must egest (1-assimGraze) of the INGESTED BIOMASS, not a fraction of assimilated energy");
        }

        // ChemoEgest mirrors PhotoEgest on the vent path (removed == the mat-Deplete quantity). Byte-identical at 0.
        [Test]
        public void ChemoEgest_at_zero_is_byte_identical_to_todays_energy_fraction_pump()
        {
            const float chemoIntake = 0.9f, fecalToSnow = 0.12f, assimChemo = 0.3f, removed = 0.4f;
            Assert.AreEqual(chemoIntake * fecalToSnow, OceanColony.ChemoEgest(chemoIntake, fecalToSnow, assimChemo, removed, 0f), 0f,
                "egestCouple=0 must reproduce today's chemoIntake*fecalToSnow egest exactly (bit-identical default)");
        }

        [Test]
        public void ChemoEgest_at_one_is_the_faithful_one_minus_AE_of_the_removed_biomass()
        {
            const float chemoIntake = 0.9f, fecalToSnow = 0.12f, assimChemo = 0.3f, removed = 0.4f;
            Assert.AreEqual((1f - assimChemo) * removed, OceanColony.ChemoEgest(chemoIntake, fecalToSnow, assimChemo, removed, 1f), 1e-6f,
                "egestCouple=1 must egest (1-assimChemo) of the mat biomass REMOVED (the Deplete quantity)");
        }
    }
}
