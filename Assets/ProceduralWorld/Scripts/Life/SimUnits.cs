namespace ProceduralWorld.Life
{
    // ============================================================================================
    // SimUnits -- the physical unit anchor (design 2026-06-30, "Anchoring the Sim Energy Currency
    // to Physical Joules"). Length = m and time = s are ALREADY SI across the SwimEval seam; only
    // mass and energy carry conversion factors. This holder pins those two factors as DERIVED,
    // FROZEN, single-valued compile-time constants -- never to be tuned to a behavioural target.
    //
    // Unity-LIGHT by intent: no UnityEngine types, no MonoBehaviour. The unit basis is a data-tier /
    // core concern that belongs behind the future authoritative data-assembly/server seam.
    //
    //   * Mass:   kg = KgPerSimMass * sim_mass        (the abstract density gene vs ρ_water mismatch)
    //   * Energy: J  = JoulesPerSimEnergy(metabolicRate) * sim_energy = N * sim_energy
    //
    // DERIVATION of N (recorded once, with its arithmetic; see design §2). The burn law is the single
    // deterministic metabolic SINK every creature pays every tick, with clean W/kg-shaped dimensions
    // and an SI time unit (cDt = fixedDeltaTime = 0.02 real s), so it is the coherent anchor:
    //     KgPerSimMass  = ρ_water / ρ_neutral = 1000 / 4               = 250  kg per sim-mass
    //     specific burn σ = metabolicRate / KgPerSimMass = 0.25 / 250  = 1.0e-3  sim-energy·kg⁻¹·s⁻¹
    //     B_spec (basal) = 0.30 W/kg  (small marine ectotherm SMR; ~0.76 W/kg routine, basal ~2.5x
    //                                  lower; literature band 0.1–1.0 W/kg)
    //     N = B_spec / σ = 0.30 / 1.0e-3 = 300 J per sim-energy   (equivalently N = 1000 · B_spec)
    //
    // THE BRIGHT LINE: N is a MEASUREMENT, not a knob. If balance breaks you respond with the
    // explicitly-labelled gain/blend ramps (LocoCostGain, swimGain) or the avowedly-abstract reservoir
    // constants -- NEVER by silently retuning N or B_spec. The band 0.1–1.0 W/kg gives N ∈ [100, 1000];
    // we fix the single basal value below and never revisit it to hit a population/speed/balance target.
    // ============================================================================================
    public static class SimUnits
    {
        public const float RhoWater     = 1000f;   // kg/m^3 (matches SwimEval.RhoWater)
        public const float RhoNeutral   = 4f;      // neutral density gene = neutrally-buoyant body (BodyGraph.cs:28)
        public const float KgPerSimMass = RhoWater / RhoNeutral;          // = 250 kg per sim-mass unit
        public const float BasalWPerKg  = 0.30f;   // DERIVED ANCHOR: small marine ectotherm standard metabolic rate
                                                   // (~0.76 W/kg routine; basal ~2.5x lower; band 0.1-1.0). FROZEN; do NOT tune.
        public const float EtaMuscle    = 1.0f;    // Task 6: striated-muscle mechanical efficiency divisor on the loco debit. 1.0 = byte-identical (implicit eta=1 today: raw fluid work banked 1:1); faithful eta ~0.20-0.25 raises true metabolic loco cost ~4-5x. Frozen like N; activation (<1) rides the Task 8 LocoCostGain ramp + golden re-baseline, NOT a live knob.
        // N [J per sim-energy] = (kg/sim-mass) / (sim-energy·kg⁻¹·s⁻¹ basal) · (W/kg) — auto-syncs with metabolicRate;
        // = 300 at metabolicRate=0.25.  DERIVED, never tuned to a target.
        public static float JoulesPerSimEnergy(float metabolicRate) => KgPerSimMass / metabolicRate * BasalWPerKg;
    }
}
