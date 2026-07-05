using NUnit.Framework;
using UnityEngine;

namespace ProceduralWorld.Life.Tests
{
    // Task 3: flux-bounds the chemo (vent-mat) grazing energy behind ventFluxCouple. Today's chemo intake
    // (ventGrazeRate * B) is decoupled from the biomass actually removed from the mat (ventGrazeImpact * B) --
    // a caloric-mismatch mint (~600x at the live defaults). ChemoIntake is the pure blend curve: at 0 it
    // reproduces today's mint exactly (byte-identical); at 1 it credits assimChemo * ventCaloric * removed,
    // where removed is the SAME quantity depleted from the mat (conservation -- bounded by the caloric
    // content of what's actually taken).
    public class VentMatTests
    {
        // Representative per-tick inputs (arbitrary positive stand-ins, mirroring live magnitudes).
        // static readonly, NOT const: const folds the `expected` arithmetic at COMPILE time (higher precision),
        // but ChemoIntake computes from non-const float PARAMS at runtime -> the two would differ in the last
        // ULP and the 0f-tolerance byte-identity assert would fail. Runtime float on both sides makes them bit-equal.
        static readonly float ventGrazeRate = 60f;
        static readonly float B = 1.2f;
        static readonly float share = 0.4f;
        static readonly float palat = 0.8f;
        static readonly float fe = 0.9f;
        static readonly float herb = 0.7f;
        static readonly float cDt = 0.02f;
        static readonly float assimChemo = 0.3f;
        static readonly float ventCaloric = 60f;
        static readonly float ventGrazeImpact = 0.1f;

        [Test]
        public void ChemoIntake_at_zero_couple_reproduces_todays_expression()
        {
            // Byte-neutrality MECHANISM (exact): Mathf.Lerp(a, b, 0f) == a for any finite a,b, so at
            // ventFluxCouple=0 ChemoIntake returns its first branch -- today's ventGrazeRate*B*... expression.
            Assert.AreEqual(0.3f, Mathf.Lerp(0.3f, 1f, 0f), "Lerp(a,b,0) must return a exactly -- the byte-neutral branch selector");
            // Sanity that ChemoIntake at 0 IS that today expression, to within a ULP. The EXACT sim-level byte-identity
            // is guarded by GoldenMasterDeterminismTests (green). A cross-context recompute of this float multiply-chain
            // and a 0-tolerance compare is NOT reliable in C#: intermediate float precision differs ~1 ULP between the
            // test method and the helper's JIT context (measured 0.29030400106 here vs 0.29030400515 in the helper).
            float today = ventGrazeRate * B * share * palat * fe * herb * cDt;
            float actual = OceanColony.ChemoIntake(ventGrazeRate, B, share, palat, fe, herb, cDt,
                                                     assimChemo, ventCaloric, ventGrazeImpact, 0f);
            Assert.AreEqual(today, actual, 1e-6f,
                "ChemoIntake at ventFluxCouple=0 must reproduce today's expression (exact byte-identity is guarded by the golden-master)");
        }

        [Test]
        public void ChemoIntake_at_full_couple_is_assim_times_caloric_times_removed_biomass()
        {
            float removed = ventGrazeImpact * B * share * palat * cDt;   // the SAME quantity ventMat.Deplete() removes
            float expected = assimChemo * ventCaloric * removed;
            float actual = OceanColony.ChemoIntake(ventGrazeRate, B, share, palat, fe, herb, cDt,
                                                     assimChemo, ventCaloric, ventGrazeImpact, 1f);
            Assert.AreEqual(expected, actual, 1e-6f,
                "ventFluxCouple=1 must couple energy credited to assimChemo * ventCaloric * (biomass removed)");
        }

        // Conservation invariant: at gain 1, energy credited per tick is bounded by the caloric content of the
        // biomass actually removed (assimChemo < 1 keeps it strictly under, unlike gain 0's decoupled ~600x mint).
        [Test]
        public void ChemoIntake_at_full_couple_is_bounded_by_the_caloric_content_of_the_removed_biomass()
        {
            float removed = ventGrazeImpact * B * share * palat * cDt;
            float boundedIntake = OceanColony.ChemoIntake(ventGrazeRate, B, share, palat, fe, herb, cDt,
                                                            assimChemo, ventCaloric, ventGrazeImpact, 1f);
            Assert.LessOrEqual(boundedIntake, ventCaloric * removed,
                "gain=1 energy must not exceed the full caloric content of the removed biomass (assimChemo<1)");

            float mintedIntake = OceanColony.ChemoIntake(ventGrazeRate, B, share, palat, fe, herb, cDt,
                                                           assimChemo, ventCaloric, ventGrazeImpact, 0f);
            Assert.Greater(mintedIntake, ventCaloric * removed,
                "sanity: today's decoupled gain=0 path mints far more energy than the biomass removed could supply");
        }

        [Test]
        public void ChemoIntake_interpolates_monotonically_between_the_endpoints()
        {
            float gain0 = OceanColony.ChemoIntake(ventGrazeRate, B, share, palat, fe, herb, cDt,
                                                    assimChemo, ventCaloric, ventGrazeImpact, 0f);
            float half = OceanColony.ChemoIntake(ventGrazeRate, B, share, palat, fe, herb, cDt,
                                                   assimChemo, ventCaloric, ventGrazeImpact, 0.5f);
            float gain1 = OceanColony.ChemoIntake(ventGrazeRate, B, share, palat, fe, herb, cDt,
                                                    assimChemo, ventCaloric, ventGrazeImpact, 1f);
            Assert.Less(half, gain0, "ramping the couple must fall away from today's larger mint toward the bounded value");
            Assert.Greater(half, gain1, "a partial couple must sit strictly between the two endpoints (gain1 < gain0 at these defaults)");
        }
    }
}
