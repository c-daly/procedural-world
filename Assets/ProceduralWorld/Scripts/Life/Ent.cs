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
        // OBSERVATION-ONLY (byte-neutral): per-source intake this tick, indexed by Src. Allocated lazily in
        // ResetEnt and zeroed each tick alongside intakeThisTick. ~SrcCount*4B/Ent; never read by selection.
        public float[] inSrc;
        public int births;   // analytics counter: how many offspring this individual has produced (never read by selection)
        // Leg A form cache (Task 11): cached from Morpho at birth, consumed by FarTick form-fitness terms (Tasks 12+)
        public float fineness, girth, propArea, asymmetry, compactness, swimProxy, agility;
        public int plan = -1;   // Leg C cosine cluster index (unbounded); -1 = not yet assigned
        public float[] genoVec; // cached whole-genome fingerprint (body-plan + eff + carnivory genes, fixed for life) for species clustering / centroid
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
