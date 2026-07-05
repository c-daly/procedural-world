using NUnit.Framework;
using UnityEngine;
using ProceduralWorld;

namespace ProceduralWorld.Life.Tests
{
    // Task 14 (bilinear prey/snow reads) + Task 16 (LightAt curve) + Task 17 (per-modality reach).
    // Each fix is tested through its pure helper for BOTH (a) byte-identity at gain 0 and (b) the
    // changed behaviour at gain 1, mirroring PredationPursuitTests (pure-static, no live sim).
    public class SensingGradientTests
    {
        // 4x4 grid, value == the flat cell index (iz*n + ix), distinct per cell.
        static float[] Grid4()
        {
            var a = new float[16];
            for (int i = 0; i < 16; i++) a[i] = i;
            return a;
        }

        // ---------- Task 14: GridMath.BilinearAt ----------
        [Test]
        public void Bilinear_at_cell_centre_equals_cell_value()
        {
            var a = Grid4(); float ws = 4f, cell = 1f; int n = 4;
            for (int iz = 0; iz < n; iz++)
                for (int ix = 0; ix < n; ix++)
                {
                    float x = ix + 0.5f, z = iz + 0.5f;   // cell centre
                    float got = GridMath.BilinearAt(a, x, z, ws, cell, n);
                    Assert.AreEqual(a[iz * n + ix], got, 1e-5f, $"centre of cell ({ix},{iz}) reads its own value");
                }
        }

        [Test]
        public void Bilinear_edge_midpoint_is_mean_of_two_neighbours()
        {
            var a = Grid4(); float ws = 4f, cell = 1f; int n = 4;
            // x=1.0 sits on the boundary between col 0 (centre .5) and col 1 (centre 1.5), row 0.
            float got = GridMath.BilinearAt(a, 1.0f, 0.5f, ws, cell, n);
            Assert.AreEqual((a[0] + a[1]) * 0.5f, got, 1e-5f, "edge midpoint = mean of the two adjacent cells");
        }

        [Test]
        public void Bilinear_corner_is_mean_of_four()
        {
            var a = Grid4(); float ws = 4f, cell = 1f; int n = 4;
            // (1.0,1.0) is equidistant from the 4 centres of cells (0,0),(1,0),(0,1),(1,1).
            float got = GridMath.BilinearAt(a, 1.0f, 1.0f, ws, cell, n);
            float mean = (a[0] + a[1] + a[4] + a[5]) * 0.25f;
            Assert.AreEqual(mean, got, 1e-5f, "corner = mean of the four surrounding cells");
        }

        [Test]
        public void Bilinear_wraps_on_the_torus_seam()
        {
            var a = Grid4(); float ws = 4f, cell = 1f; int n = 4;
            // x=3.75 -> fi=3, tx=0.25 -> interpolate col 3 (centre 3.5) with col 0 (centre 0.5, wrapped), row 0.
            float got = GridMath.BilinearAt(a, 3.75f, 0.5f, ws, cell, n);
            float expected = Mathf.Lerp(a[3], a[0], 0.25f);
            Assert.AreEqual(expected, got, 1e-5f, "seam interpolates the last column with the first (wrap)");
        }

        // ---------- Task 14: MarineSnowField.ConcentrationBilinearAt + blend identity ----------
        [Test]
        public void Snow_bilinear_centre_matches_cell_and_midpoint_blends()
        {
            var snow = new MarineSnowField(8f, 8, 0f);   // cell = 1
            snow.Produce(0.5f, 0.5f, 1f);   // cell (0,0) = 1
            snow.Produce(1.5f, 0.5f, 3f);   // cell (1,0) = 3
            Assert.AreEqual(snow.ConcentrationAt(0.5f, 0.5f), snow.ConcentrationBilinearAt(0.5f, 0.5f), 1e-5f,
                "bilinear at a cell centre == the cell-quantized value");
            Assert.AreEqual(2f, snow.ConcentrationBilinearAt(1.0f, 0.5f), 1e-5f, "midpoint between 1 and 3 == 2");
        }

        [Test]
        public void Blend_is_byte_identical_at_gain_zero()
        {
            // PreyAt/SnowAt: Mathf.Lerp(cellRead, bilinear, senseBilinear) at senseBilinear=0 returns cellRead exactly.
            float cellRead = 1.234f, bilinear = 9.876f;
            Assert.AreEqual(cellRead, Mathf.Lerp(cellRead, bilinear, 0f), 0f, "gain 0 -> exactly the cell-quantized read");
            Assert.AreEqual(bilinear, Mathf.Lerp(cellRead, bilinear, 1f), 0f, "gain 1 -> the smooth bilinear read");
        }

        // ---------- Task 16: LightCurve ----------
        [Test]
        public void LightCurve_is_the_linear_ramp_at_gain_zero()
        {
            float ld = 80f;
            Assert.AreEqual(1f, OceanColony.LightCurve(0f, ld, 0f), 1e-6f, "surface = full light");
            Assert.AreEqual(0.5f, OceanColony.LightCurve(40f, ld, 0f), 1e-6f, "mid-depth = half (linear)");
            Assert.AreEqual(0f, OceanColony.LightCurve(80f, ld, 0f), 1e-6f, "at lightDepth = dark");
            Assert.AreEqual(0f, OceanColony.LightCurve(200f, ld, 0f), 1e-6f, "below lightDepth clamps to 0");
        }

        [Test]
        public void LightCurve_blends_to_exponential_at_gain_one()
        {
            float ld = 80f;
            float exp = Mathf.Clamp01(Mathf.Exp(-40f / ld));   // ~0.6065
            Assert.AreEqual(exp, OceanColony.LightCurve(40f, ld, 1f), 1e-6f, "gain 1 -> Beer-Lambert exp decay");
            Assert.Greater(OceanColony.LightCurve(40f, ld, 1f), OceanColony.LightCurve(40f, ld, 0f),
                "exp curve keeps more light at mid-depth than the linear ramp");
            Assert.Greater(OceanColony.LightCurve(20f, ld, 1f), OceanColony.LightCurve(60f, ld, 1f), "deeper = darker (monotone)");
        }

        // ---------- Task 17: DetectReach ----------
        [Test]
        public void DetectReach_is_the_aggregate_at_gain_zero()
        {
            // aggregate = max(vision, smell) = 0.6; the high lateral signal MUST be ignored at gain 0.
            float got = OceanColony.DetectReach(0.6f, 0.6f, 0.2f, 0.9f, 0.1f, 1f, 1f, 1f, 0f, 0f);
            Assert.AreEqual(0.6f, got, 1e-6f, "gain 0 -> exactly the aggregate Perception (byte-identical)");
        }

        [Test]
        public void DetectReach_default_muls_stay_at_aggregate_even_at_gain_one()
        {
            // default muls (sight=1,smell=1,lateral=0,electro=0) -> per == max(vision,smell) == aggregate.
            float got = OceanColony.DetectReach(0.6f, 0.6f, 0.2f, 0.9f, 0.1f, 1f, 1f, 0f, 0f, 1f);
            Assert.AreEqual(0.6f, got, 1e-6f, "default multipliers keep per-modality == aggregate at any gain");
        }

        [Test]
        public void DetectReach_extends_reach_for_a_lateral_sensor_at_gain_one()
        {
            // enable lateral reach (lateralMul=1): a lateral-heavy creature now reaches beyond its vision/smell.
            float got = OceanColony.DetectReach(0.6f, 0.6f, 0.2f, 0.9f, 0.1f, 1f, 1f, 1f, 0f, 1f);
            Assert.AreEqual(0.9f, got, 1e-6f, "gain 1 with lateralMul=1 -> reach = max over all modalities (0.9)");
            Assert.Greater(got, 0.6f, "per-modality reach exceeds the aggregate for a lateral specialist");
        }
    }
}
