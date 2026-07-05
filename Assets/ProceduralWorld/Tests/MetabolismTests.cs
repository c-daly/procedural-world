using NUnit.Framework;
using UnityEngine;

namespace ProceduralWorld.Life.Tests
{
    // Tasks 11-13: metabolism fidelity, each shipped behind a knob whose default reproduces today byte-for-byte.
    // The four helpers are pure OceanColony internal statics reached via InternalsVisibleTo. Task 11 = a Mathf.Max
    // FLOOR on the metabolic-efficiency basal fraction + an aerobic-scope CEILING on the final burn; Task 12 =
    // carnivory upkeep quadratic->linear; Task 13 = a Kleiber sub-linear basal MASS exponent with a magnitude-
    // preserving pivot. Exact (Is.EqualTo) asserts guard the byte-neutral defaults; deltas cover the ramped behaviour.
    public class MetabolismTests
    {
        const float Mr = 0.25f;   // the live/golden metabolicRate

        // ---- Task 11: metBase floor (MetBaseFloored) ----

        [Test]
        public void MetBaseFloored_at_zero_floor_reproduces_the_unfloored_fraction()
        {
            // metBaseFloor default 0 -> Mathf.Max(0, 1/(1+0.5*eff)) == the (0,1] fraction exactly (byte-identical).
            foreach (float eff in new[] { 0f, 1f, 4f, 10f })
                Assert.That(OceanColony.MetBaseFloored(eff, 0f), Is.EqualTo(1f / (1f + 0.5f * eff)),
                    "floor 0 must leave the unfloored basal fraction bit-identical");
        }

        [Test]
        public void MetBaseFloored_floor_binds_only_below_the_floor()
        {
            // High F_Met drives 1/(1+0.5*10)=0.1667 below a 0.3 floor -> clamped up to 0.3.
            Assert.AreEqual(0.3f, OceanColony.MetBaseFloored(10f, 0.3f), 1e-6f);
            // Low F_Met leaves the fraction (=1.0) above the floor -> the floor does not bind.
            Assert.AreEqual(1f, OceanColony.MetBaseFloored(0f, 0.3f), 1e-6f);
        }

        // ---- Task 11: aerobic-scope ceiling (AerobicCeil) ----

        [Test]
        public void AerobicCeil_disabled_at_zero_returns_burn_unchanged()
        {
            foreach (float burn in new[] { 0f, 0.5f, 1000f })
                Assert.That(OceanColony.AerobicCeil(burn, 0f, Mr, 2f, 0.5f), Is.EqualTo(burn),
                    "aerobicScopeMax 0 must return burn untouched (byte-identical)");
        }

        [Test]
        public void AerobicCeil_caps_total_burn_at_the_scope_multiple()
        {
            // cap = aerobicScopeMax*metabolicRate*mass*cDt = 5*0.25*2*0.5 = 1.25
            Assert.AreEqual(1.25f, OceanColony.AerobicCeil(10f, 5f, Mr, 2f, 0.5f), 1e-5f, "over-scope burn is capped");
            Assert.AreEqual(0.5f, OceanColony.AerobicCeil(0.5f, 5f, Mr, 2f, 0.5f), 1e-5f, "sub-cap burn is unchanged");
        }

        // ---- Task 12: carnivory upkeep (CarnCost) ----

        [Test]
        public void CarnCost_at_zero_blend_is_the_quadratic_upkeep()
        {
            const float u = 0.4f;   // the live carnUpkeep
            foreach (float carn in new[] { 0f, 0.05f, 0.5f, 1f })
                // exact: the Lerp sits BETWEEN the two carnivory factors, so the ((u*carn)*carn) grouping is preserved.
                Assert.That(OceanColony.CarnCost(carn, u, 0f), Is.EqualTo(1f + u * carn * carn),
                    "blend 0 must reproduce 1+carnUpkeep*carn^2 bit-for-bit");
        }

        [Test]
        public void CarnCost_at_full_blend_is_linear_upkeep()
        {
            const float u = 0.4f;
            foreach (float carn in new[] { 0.05f, 0.5f, 1f })
                Assert.AreEqual(1f + u * carn, OceanColony.CarnCost(carn, u, 1f), 1e-5f,
                    "blend 1 -> linear carnivory upkeep");
        }

        [Test]
        public void CarnCost_linear_blend_makes_the_dabbler_pay_more()
        {
            const float u = 0.4f;
            float quad = OceanColony.CarnCost(0.1f, u, 0f) - 1f;   // 0.4*0.01 = 0.004
            float lin  = OceanColony.CarnCost(0.1f, u, 1f) - 1f;   // 0.4*0.1  = 0.04
            Assert.Greater(lin, quad, "linearizing upkeep raises the low-carnivory dabbler's tax");
        }

        // ---- Task 13: Kleiber basal mass exponent (BasalMass) ----

        [Test]
        public void BasalMass_is_identity_at_unit_ref_and_exponent_one()
        {
            // kleiberRefMass=1, kleiberExp=1 -> 1*Pow(mass/1,1)==mass exactly (Math.Pow special-cases y==1).
            foreach (float m in new[] { 0.2f, 1f, 3.5f, 10f })
                Assert.That(OceanColony.BasalMass(m, 1f, 1f), Is.EqualTo(m),
                    "the byte-neutral default must reproduce linear mass bit-for-bit");
        }

        [Test]
        public void BasalMass_preserves_magnitude_at_exponent_one_for_any_pivot()
        {
            foreach (float refM in new[] { 0.5f, 2f, 4f })
                Assert.AreEqual(3.5f, OceanColony.BasalMass(3.5f, refM, 1f), 1e-3f,
                    "at exponent 1 the pivot cancels -> magnitude preserved");
        }

        [Test]
        public void BasalMass_is_sub_linear_at_a_kleiber_exponent()
        {
            // 16^0.75 = 8 with a unit pivot.
            Assert.AreEqual(8f, OceanColony.BasalMass(16f, 1f, 0.75f), 1e-3f);
            // sub-linear => basal-per-mass falls as mass rises (the giant's relative SMR discount).
            float smallPerMass = OceanColony.BasalMass(8f, 1f, 0.75f) / 8f;
            float largePerMass = OceanColony.BasalMass(64f, 1f, 0.75f) / 64f;
            Assert.Greater(smallPerMass, largePerMass, "exponent<1 gives large bodies a lower basal-per-mass");
        }

        // LAW (Kleiber 1932): basal metabolic rate ∝ M^exponent. The scaling RATIO is a pure invariant, independent
        // of the pivot: BasalMass(k*M)/BasalMass(M) == k^exponent. This enshrines the exponent itself.
        [Test]
        public void BasalMass_obeys_the_Kleiber_scaling_ratio()
        {
            foreach (float refM in new[] { 1f, 4f })
            {
                float lo = OceanColony.BasalMass(2f, refM, 0.75f);
                float hi = OceanColony.BasalMass(8f, refM, 0.75f);   // 4x the mass
                Assert.AreEqual(Mathf.Pow(4f, 0.75f), hi / lo, 1e-4f,
                    "M^0.75: quadrupling mass multiplies basal by 4^0.75 (pivot-independent Kleiber invariant)");
            }
        }

        // LAW (Fix M1): the magnitude-preserving pivot. BasalMass(refMass, refMass, exp) == refMass for ANY exponent,
        // so anchoring refMass at the population's characteristic mass keeps the N=300 basal magnitude where it was
        // calibrated (the old refMass=1 preserved it only at mass==1, mis-scaling every real body when exp<1).
        [Test]
        public void BasalMass_preserves_the_anchor_at_the_characteristic_pivot()
        {
            foreach (float exp in new[] { 0.7f, 0.75f, 0.9f, 1f })
                Assert.AreEqual(4f, OceanColony.BasalMass(4f, 4f, exp), 1e-4f,
                    "at mass==refMass the pivot preserves magnitude for any exponent -> anchor held at the characteristic mass");
        }
    }
}
