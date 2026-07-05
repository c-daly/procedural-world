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
    }
}
