using NUnit.Framework;

namespace ProceduralWorld.Life.Tests
{
    // Task 6: muscle-efficiency (eta) divisor on the locomotion debit. OceanColony.LocoDebit converts SI mechanical
    // work dW to sim-energy via the frozen N = SimUnits.JoulesPerSimEnergy(mr), then divides by muscle efficiency
    // etaMuscle. At the byte-neutral default SimUnits.EtaMuscle=1.0 it reproduces the pre-Task-6 dW/N exactly (x/(1*N)
    // == x/N); a faithful eta<1 raises the metabolic loco cost by ~1/eta. The dW<=0 and NaN/Inf guards live at the
    // three call sites and are unchanged by this task, so they are not exercised here.
    public class LocoEnergyTests
    {
        const float Mr = 0.25f;   // the live/golden metabolicRate; N = 250/0.25*0.30 = 300 J per sim-energy

        [Test]
        public void JoulesPerSimEnergy_is_300_at_the_frozen_quarter_metabolic_rate()
        {
            // The frozen SI energy anchor: N = KgPerSimMass/mr*BasalWPerKg = 250/0.25*0.30 = 300.
            Assert.AreEqual(300f, SimUnits.JoulesPerSimEnergy(Mr), 1e-3f);
        }

        [Test]
        public void EtaMuscle_default_is_one_the_byte_neutral_selector()
        {
            // 1.0 is the byte-neutral value: LocoDebit(dW,1,mr) = dW/(1*N) = dW/N exactly (next test).
            Assert.AreEqual(1f, SimUnits.EtaMuscle);
        }

        [Test]
        public void LocoDebit_at_eta_one_reproduces_the_raw_divisor()
        {
            float n = SimUnits.JoulesPerSimEnergy(Mr);
            foreach (float dW in new[] { 0.5f, 12.3f, 250f })
                Assert.AreEqual(dW / n, OceanColony.LocoDebit(dW, 1f, Mr), 1e-6f,
                    "eta=1 must reproduce dW/N (exact byte-identity is guarded by the golden master)");
        }

        [Test]
        public void LocoDebit_at_eta_020_is_five_times_the_eta_one_cost()
        {
            foreach (float dW in new[] { 0.5f, 12.3f, 250f })
                Assert.AreEqual(5f * OceanColony.LocoDebit(dW, 1f, Mr), OceanColony.LocoDebit(dW, 0.20f, Mr), 1e-4f,
                    "a faithful striated-muscle efficiency of 0.20 raises the loco debit 5x");
        }

        [Test]
        public void LocoDebit_scales_inversely_with_muscle_efficiency()
        {
            const float dW = 10f;
            float efficient = OceanColony.LocoDebit(dW, 1f, Mr);
            float mid       = OceanColony.LocoDebit(dW, 0.5f, Mr);
            float costly    = OceanColony.LocoDebit(dW, 0.2f, Mr);   // least efficient -> most metabolically costly
            Assert.Less(efficient, mid);
            Assert.Less(mid, costly);
        }
    }
}
