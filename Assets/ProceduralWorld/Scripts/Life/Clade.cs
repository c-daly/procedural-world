namespace ProceduralWorld.Life
{
    // One node in the emergent taxonomic tree, at any rank (species .. kingdom). A slot is VACANT/extinct
    // when Centroid == null, and such a slot is reusable (minted into again before the lists are appended to),
    // so live ids stay stable for the rest of the world (e.g. a creature's e.plan = its species clade id).
    //
    // OBSERVATIONAL ONLY: clades describe the population; they drive no selection/energy/movement/reproduction.
    public sealed class Clade
    {
        public float[] Centroid;    // genome-fingerprint mean of this clade's members; null = vacant/extinct slot
        public string  Name;        // generated rank-appropriate name (binomial epithet at species; compound at genus; cascaded above)
        public int     Parent = -1; // id of the parent Clade one rank up (-1 = none / top rank / not yet assigned)
        public bool    Established; // R1 one-way latch: set when Members first reaches minPop; cleared only on extinction (slot reuse)
        public int     Serial;      // stable deterministic-naming id (monotone; survives slot reuse so names don't churn)
        public int     Members;     // child clades (lower rank) — or creatures, at the species rank — counted this census window
    }
}
