using NUnit.Framework;
using UnityEngine;

namespace ProceduralWorld.Life.Tests
{
    // Task 4b: cuts two spurious BOTTOM sources leaking into the surface-column marine-snow field --
    // the rifter fecal pump (VentFecalSnow) and the un-depth-gated corpse sink (CorpseSnowDepthWeight).
    // Both are pure blend curves, byte-neutral at their live defaults (ventFecalSnowGain=1,
    // corpseSnowDepthGain=0) so today's census is unaffected until the gains are ramped.
    public class MarineSnowSourcingTests
    {
        // Representative per-tick inputs (arbitrary positive stand-ins, mirroring live magnitudes).
        // static readonly, NOT const: const folds `expected` at COMPILE time (higher precision), but the
        // helpers compute from non-const float PARAMS at runtime -- the two would differ in the last ULP
        // and a 0f-tolerance byte-identity assert would fail. Runtime float on both sides keeps them bit-equal.
        static readonly float chemoIntake = 0.42f;
        static readonly float fecalToSnow = 0.12f;
        static readonly float seaY = 0f;
        static readonly float lightDepth = 80f;

        [Test]
        public void VentFecalSnow_at_gain_one_reproduces_todays_fecal_pump_expression()
        {
            // Byte-neutrality MECHANISM (exact): x*1==x for any finite x, so at ventFecalSnowGain=1
            // VentFecalSnow returns exactly today's chemoIntake*fecalToSnow expression.
            float today = chemoIntake * fecalToSnow;
            float actual = OceanColony.VentFecalSnow(chemoIntake, fecalToSnow, 1f);
            Assert.AreEqual(today, actual, "x*1==x is exact -- VentFecalSnow at gain=1 must be byte-identical to today's chemoIntake*fecalToSnow pump");
        }

        [Test]
        public void VentFecalSnow_at_gain_zero_is_zero()
        {
            Assert.AreEqual(0f, OceanColony.VentFecalSnow(chemoIntake, fecalToSnow, 0f),
                "gain=0 must cut the rifter fecal pump entirely -- no bottom-source snow at all");
        }

        [Test]
        public void VentFecalSnow_scales_linearly_with_gain()
        {
            float half = OceanColony.VentFecalSnow(chemoIntake, fecalToSnow, 0.5f);
            float full = OceanColony.VentFecalSnow(chemoIntake, fecalToSnow, 1f);
            Assert.AreEqual(full * 0.5f, half, 1e-6f, "VentFecalSnow is a plain multiply -- linear in the gain");
        }

        [Test]
        public void CorpseSnowDepthWeight_at_gain_zero_is_always_one()
        {
            // Byte-neutrality MECHANISM (exact): Mathf.Lerp(1f, b, 0f) == 1f for any finite b, so at
            // corpseSnowDepthGain=0 the weight is always 1 -- today's ungated SinkCorpse, byte-identical.
            Assert.AreEqual(1f, Mathf.Lerp(1f, 0.37f, 0f), "Lerp(1,b,0) must return 1 exactly -- the byte-neutral branch selector");

            Assert.AreEqual(1f, OceanColony.CorpseSnowDepthWeight(seaY, seaY, lightDepth, 0f), "gain=0 at the surface must be 1 (ungated)");
            Assert.AreEqual(1f, OceanColony.CorpseSnowDepthWeight(seaY - 40f, seaY, lightDepth, 0f), "gain=0 mid-column must still be 1 (ungated)");
            Assert.AreEqual(1f, OceanColony.CorpseSnowDepthWeight(seaY - lightDepth, seaY, lightDepth, 0f), "gain=0 at lightDepth must still be 1 (ungated)");
            Assert.AreEqual(1f, OceanColony.CorpseSnowDepthWeight(seaY - 500f, seaY, lightDepth, 0f), "gain=0 far below lightDepth must still be 1 (ungated)");
        }

        [Test]
        public void CorpseSnowDepthWeight_at_gain_one_is_one_at_surface_and_zero_at_lightDepth()
        {
            Assert.AreEqual(1f, OceanColony.CorpseSnowDepthWeight(seaY, seaY, lightDepth, 1f), 1e-6f,
                "gain=1 at the surface (cy==seaY) must be fully photic weight 1");
            Assert.AreEqual(0f, OceanColony.CorpseSnowDepthWeight(seaY - lightDepth, seaY, lightDepth, 1f), 1e-6f,
                "gain=1 exactly at lightDepth must be fully dark weight 0");
            Assert.AreEqual(0f, OceanColony.CorpseSnowDepthWeight(seaY - 500f, seaY, lightDepth, 1f), 1e-6f,
                "gain=1 far below lightDepth must clamp to 0, not go negative");
        }

        [Test]
        public void CorpseSnowDepthWeight_is_monotonically_decreasing_with_depth()
        {
            float wSurface = OceanColony.CorpseSnowDepthWeight(seaY, seaY, lightDepth, 1f);
            float wShallow = OceanColony.CorpseSnowDepthWeight(seaY - 20f, seaY, lightDepth, 1f);
            float wMid     = OceanColony.CorpseSnowDepthWeight(seaY - 40f, seaY, lightDepth, 1f);
            float wDeep    = OceanColony.CorpseSnowDepthWeight(seaY - 60f, seaY, lightDepth, 1f);
            float wFloor   = OceanColony.CorpseSnowDepthWeight(seaY - lightDepth, seaY, lightDepth, 1f);

            Assert.Greater(wSurface, wShallow, "weight must strictly fall from the surface downward");
            Assert.Greater(wShallow, wMid, "weight must strictly fall with increasing depth");
            Assert.Greater(wMid, wDeep, "weight must strictly fall with increasing depth");
            Assert.Greater(wDeep, wFloor, "weight must strictly fall all the way to the lightDepth floor");
        }
    }
}
