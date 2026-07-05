using UnityEngine;

namespace ProceduralWorld.Life
{
    // One entity = one data record. No GameObject, no Rigidbody (the near-field LOD adds a transient
    // Swimmer body via ColonyAvatars). Moved out of OceanColony 2026-06-26 as the first decomposition
    // step (seed of the future ColonyState); internal so same-assembly subsystems can read it.
    internal class Ent
    {
        public int id; public Vector3 pos; public float speed; public float energy; public float mass;
        public BodyGenome genome; public bool vent; public int ventIdx; public float prox; public int parts; public float[] eff; public int gen; public float area; public float carnivory; public float integrity; public float density; public float mouth; public float bulk; public float bornTime;
        public float intakeThisTick, burnThisTick;   // per-tick scratch for [CAP] log (overwritten each tick; no reset needed on reuse)
        // Realized-displacement reference for the physical loco-cost (energy-anchor Phase 0). Holds the creature's
        // pos as of the END of the previous tick's PASS-2, so the FarTick debit can charge |Δpos| of ACTUAL movement:
        // for far bodies this is post-Move; for AVATAR bodies (Move skipped, physics writes pos in ColonyAvatars.Sync
        // AFTER FixedUpdate) it's the latest Sync write -- which the old posPreMove capture missed, giving dist≈0.
        // Seeded to the spawn pos in ResetEnt (first-tick dist ~0); written EVERY tick; READ only on LocoCostGain>0.
        // Plain per-Ent scratch: no RNG, not serialized, not in any census/checksum -> deterministic + byte-neutral at gain 0.
        public Vector3 posLoco;
        // SP2 (energy-from-work): last tick's cumulative body.WorkDone (SI Joules). The per-tick increment
        // (WorkDone - workPrev) is the real mechanical work this body did (shed-wake KE + axial-drag dissipation,
        // drift-free by construction), debited to c.energy /N. Reset in ResetEnt; init 0 (a fresh body's LiveWork=0).
        // Plain per-Ent scratch: no RNG, not serialized, not in any census/checksum -> byte-neutral at gain 0.
        public float workPrev;
        // SP3 (persistent-pursuit predation): sticky lock + grip accumulator. preyTargetId = id of the pursued prey
        // (-1 = none); grip integrates held contact toward capture. Reset in ResetEnt. Byte-neutral at EncounterGain=0.
        public int preyTargetId;
        public float grip;
        // SwimEval's OWN reconstructed body mass for this creature's genome -- the mass that PAIRS with the cached
        // species costOfTransport so the abstract density gene CANCELS in the COT·mBodyEval product (= real SI
        // MechWork Joules). NEVER c.mass: Morpho.mass uses a FIXED density (4), not the gene, so multiplying it by
        // the gene-inflated COT would NOT cancel. BodyMass is a PURE function of the (life-fixed) genome, so this is
        // computed ONCE in ResetEnt at birth instead of reconstructing the whole body per-creature per-tick in the
        // gated loco paths. Plain per-Ent scratch: no RNG, not serialized, not in any census/checksum -> byte-neutral.
        public float mBodyEval;
        // OBSERVATION-ONLY (byte-neutral): per-source intake this tick, indexed by Src. Allocated lazily in
        // ResetEnt and zeroed each tick alongside intakeThisTick. ~SrcCount*4B/Ent; never read by selection.
        public float[] inSrc;
        public int births;   // analytics counter: how many offspring this individual has produced (never read by selection)
        // Leg A form cache (Task 11): cached from Morpho at birth, consumed by FarTick form-fitness terms (Tasks 12+)
        public float fineness, girth, length, propArea, asymmetry, compactness, swimProxy, agility;   // length added (Task 18d): cached axial length for the geometry-based BodyRadius
        public int plan = -1;   // Leg C cosine cluster index (unbounded); -1 = not yet assigned
        public float[] genoVec; // cached whole-genome fingerprint (body-plan + eff + carnivory genes, fixed for life) for species clustering / centroid
        internal SteerableEbtBody body;   // SP1 W3: per-creature EBT physics (sim-only wrapper: accumulator+drift+control), created at birth (fixed-step drive), released at death; null when !smallWorld
        // Perf cache: pre-move plankton cell shared by PASS 1b/1c (hoisted; same value, computed once).
        public int cellPre;
        // Perf cache: eff[]-immutable invariants. eff never mutates during a creature's life (reproduction
        // allocates a NEW child array via MutateEff; the parent's eff is never written), so InvestSum/TrophyOf
        // are constant per creature. Set once in ResetEnt (the single live-creature chokepoint). == the
        // function-of-c.eff values everywhere they replace.
        public float invSum;
        public int troph;
    }
}
