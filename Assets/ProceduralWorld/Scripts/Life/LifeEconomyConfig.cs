namespace ProceduralWorld.Life
{
    // AUTHORITATIVE feeding-economy tuning -- the committable single source of truth. Applied in OceanColony.Awake()
    // (BEFORE Start() builds the plankton field from planktonGrowth) so it OVERRIDES any value serialized in
    // SampleScene. The scene must NOT be the config store: it carries unrelated editor cruft (terrain tweaks, debug
    // toggles, env flags), can't be committed cleanly, and its serialized OceanColony fields silently override the
    // code defaults -- which is exactly the trap this file removes. Edit THIS file to change the economy; the scene's
    // stale serialized values are ignored. Runtime tuning (set_property / the TUNE tab) still works: Awake sets the
    // startup values, later writes override them for that session.
    //
    // Concentration / functional-response feeding (2026-07-03): a grazer filters the local CONCENTRATION (Holling
    // type-II intake, gut-limited) and clears only a small VOLUME fraction of the cell (deplete), so density
    // regulation emerges and cells are never stripped. See the feed code in OceanColony and the design spec at
    // docs/superpowers/specs/2026-07-03-functional-response-feeding-design.md.
    public static class LifeEconomyConfig
    {
        // --- Plankton grazing ---
        public const float planktonGrowth = 3.0f;    // logistic regrowth rate (real primary productivity). Raised from 0.3: with the mint gone the ocean must actually PRODUCE the grazers' energy -- 0.3 only survived on the old 150:1 mint.
        public const float grazeRate      = 15f;     // CALORIC DENSITY: energy per unit plankton biomass filtered (captured solar energy). NOT a stock coefficient.
        public const float grazeMaxIngest = 0.25f;   // Holling gut throughput: max biomass ingested per unit feeding-capacity per time.
        public const float grazeHalfSat   = 0.1f;    // Holling half-saturation concentration.
        public const float grazeDeplete   = 0.3f;    // fraction of the local concentration one grazer removes (filtered-volume / cell-volume). Small -> one grazer can't strip a cell; N grazers regulate.
        public const float assimGraze     = 0.35f;   // assimilation efficiency (<1); the rest egests as snow.
        public const float grazeStockCouple = 0f;    // Task 2 (byte-neutral default): 0 = today's grazeDeplete fraction (byte-identical). 1 = the field loses the FULL ingested biomass, coupling energy banked <-> biomass removed.

        // --- Detritivory (marine snow) ---
        public const float snowGrazeRate  = 3.0f;    // detritus caloric density (< plankton's 15 -> a lean deep subsidy, not richer than sunlight).
        public const float snowMaxIngest  = 1.0f;    // Holling gut throughput (higher than plankton's because snow is low-caloric, so detritivores must process more to clear metabolism).
        public const float snowHalfSat    = 0.1f;
        public const float snowDeplete    = 0.3f;    // small concentration-fraction removed per detritivore.
        public const float assimSnow      = 0.3f;    // assimilation efficiency (<1).
        public const float snowCap        = 1.5f;    // max standing marine snow per column (scarce -> detritivores food-limited to a lean guild, not an abundant food).
        public const float snowStart      = 0.5f;    // background standing snow at t=0 so the detritivore guild can bootstrap (a real ocean already holds accumulated detritus; a pristine empty t=0 starved the founders).
        public const float fecalToSnow    = 0.12f;   // biological-pump export: fraction of a grazer's assimilated intake egested as fecal snow.
        public const float egestCouple    = 0f;      // Task 15 (byte-neutral default): 0 = today's lossy fecal pump. 1 = faithful (1-AE) of INGESTED/REMOVED BIOMASS routed to snow (fixes quantity + energy-vs-biomass unit bug).
        public const float snowFromDeath  = 0.05f;   // fraction of a corpse's mass that sinks as snow (kept LOW so the corpse->snow->detritivore loop is strongly lossy).

        // Copy the authoritative values onto a live colony. Called from OceanColony.Awake().
        public static void Apply(OceanColony c)
        {
            c.planktonGrowth = planktonGrowth;
            c.grazeRate      = grazeRate;
            c.grazeMaxIngest = grazeMaxIngest;
            c.grazeHalfSat   = grazeHalfSat;
            c.grazeDeplete   = grazeDeplete;
            c.assimGraze     = assimGraze;
            c.grazeStockCouple = grazeStockCouple;
            c.snowGrazeRate  = snowGrazeRate;
            c.snowMaxIngest  = snowMaxIngest;
            c.snowHalfSat    = snowHalfSat;
            c.snowDeplete    = snowDeplete;
            c.assimSnow      = assimSnow;
            c.snowCap        = snowCap;
            c.snowStart      = snowStart;
            c.fecalToSnow    = fecalToSnow;
            c.egestCouple    = egestCouple;
            c.snowFromDeath  = snowFromDeath;
        }
    }
}
