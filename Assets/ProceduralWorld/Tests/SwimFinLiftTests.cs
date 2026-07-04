using NUnit.Framework;
using UnityEngine;
using ProceduralWorld.Life;

namespace ProceduralWorld.Life.Tests
{
    // Pure-function tests for the circulatory (finite-wing foil) fin-lift channel added to SwimEval — the
    // "lift problem" fix (Garrick's circulatory half; the added-mass half stays with ReactiveThrust). These
    // pin the physics in isolation, exactly like the ReactiveThrust/WakePower tests, with no running episode.
    public class SwimFinLiftTests
    {
        // Energy MUST close: the muscle input power equals thrust power + shed-wake loss (lift itself does zero
        // net work; the muscle heaves against the lateral fluid reaction). This is the load-bearing invariant.
        [Test]
        public void Circulatory_energy_closes()
        {
            var cases = new (float aL, float AR, float S, float U, float Vt, float s)[]
            {
                (4f,    6f,  0.06f,  5f, 1f,  0f),
                (5f,    10f, 0.08f,  8f, 2f,  0.1f),
                (3.5f,  3f,  0.05f,  2f, 0.5f, -0.2f),
                (4.67f, 8f,  0.058f, 6f, 3f,  0f),
            };
            foreach (var c in cases)
            {
                float T = SwimEval.CirculatoryLiftThrust(c.aL, c.AR, c.S, c.U, c.Vt, c.s, out float pWake);
                float pIn = SwimEval.CirculatoryInputPower(c.aL, c.AR, c.S, c.U, c.Vt, c.s);
                float Ucl = Mathf.Max(0f, c.U);
                float tol = Mathf.Max(1e-3f, 1e-4f * Mathf.Abs(pIn));
                Assert.AreEqual(pIn, T * Ucl + pWake, tol, $"P_in = T*U + pWake must hold exactly for {c}");
                Assert.GreaterOrEqual(pWake, 0f, "wake loss is a dissipation, never negative");
            }
        }

        // Kutta-Joukowski freestream = U: a fin with no forward throughflow makes NO circulatory lift (only the
        // added-mass/reactive channel can thrust at rest, and that lives in ReactiveThrust, not here).
        [Test]
        public void No_lift_at_rest()
        {
            float T = SwimEval.CirculatoryLiftThrust(4f, 6f, 0.06f, 0f, 2f, 0f, out float pWake);
            Assert.AreEqual(0f, T, 1e-5f, "lift must vanish at U=0");
            Assert.AreEqual(0f, pWake, 1e-5f);
        }

        // Aspect ratio is the efficiency lever: at matched planform/gait, a high-AR fin makes MORE thrust AND
        // less wake loss per unit thrust than a low-AR paddle — the thunniform "fast AND cheap" signature.
        [Test]
        public void Aspect_ratio_is_the_efficiency_lever()
        {
            float alHigh = 2f * Mathf.PI * 12f / (12f + 2f);
            float alLow  = 2f * Mathf.PI * 1.5f / (1.5f + 2f);
            float tHigh = SwimEval.CirculatoryLiftThrust(alHigh, 12f, 0.06f, 5f, 1f, 0f, out float wHigh);
            float tLow  = SwimEval.CirculatoryLiftThrust(alLow, 1.5f, 0.06f, 5f, 1f, 0f, out float wLow);
            Assert.Greater(tHigh, tLow, "higher aspect ratio yields more thrust");
            Assert.Less(wHigh / tHigh, wLow / tLow, "higher aspect ratio is more efficient (less wake per thrust)");
        }

        // Feathering: pitching the fin to match the inflow (s = sin(flow angle)) drives the effective angle of
        // attack to ~0, so lift (hence lift-thrust) collapses — only profile drag remains.
        [Test]
        public void Feathering_to_inflow_collapses_thrust()
        {
            float U = 5f, Vt = 1f;
            float tOpen  = SwimEval.CirculatoryLiftThrust(4f, 6f, 0.06f, U, Vt, 0f, out _);
            float sFlush = Mathf.Sin(Mathf.Atan2(Vt, U));   // asin(s) == inflow angle -> feathered flush
            float tFlush = SwimEval.CirculatoryLiftThrust(4f, 6f, 0.06f, U, Vt, sFlush, out _);
            Assert.Greater(tOpen, 0f, "an unfeathered heaving fin thrusts");
            Assert.Less(tFlush, tOpen, "feathering toward the inflow reduces thrust");
            Assert.LessOrEqual(tFlush, 0.5f, "feathered flush -> lift ~0, only profile drag remains");
        }
    }
}
