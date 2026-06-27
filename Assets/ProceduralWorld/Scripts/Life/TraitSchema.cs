namespace ProceduralWorld.Life
{
    // Single source of truth for the creature trait-vector indices + names. F_Count must equal the
    // eff[] length used everywhere; the static assert below makes a silent renumber a compile/boot error.
    public static class TraitSchema
    {
        public const int F_Met=0, F_Feed=1, F_Loco=2, F_Crack=3, F_Detox=4, F_Press=5, F_Sense=6,
                         F_Photo=7, F_Chemo=8, F_Baro=9, F_Smell=10, F_Lateral=11, F_Electro=12,
                         F_Detritus=13, F_Immune=14, F_Count=15;

        // Length MUST equal F_Count (one name per slot). Order matches the F_* indices above.
        public static readonly string[] Names = {
            "metabolism","feeding","locomotion","jaws","detox","pressure","senses",
            "photosynthesis","chemosynthesis","baroreception","smell","lateral line","electroreception","detritus","immunity"
        };

        // 0 photo (plankton) / 1 chemo (vent) / 2 detritus (marine snow). Identical >= tie-rule everywhere.
        public static int TrophyOf(float[] eff)
        {
            float p = eff[F_Photo], ch = eff[F_Chemo], d = eff[F_Detritus];
            if (ch >= p && ch >= d) return 1;
            if (d  >= p && d  >= ch) return 2;
            return 0;
        }

        // Trait investment that drives UPKEEP -- only DISCRETIONARY investment, not the mandatory base.
        // Two slots are excluded so specialization can actually pay (else the flat upkeep tax on the
        // forced base makes a minimal generalist the only viable strategy -- senses/jaws never clear the bar):
        //   * F_Met -- already REWARDED via metBase in the burn; taxing it too is double-counting.
        //   * the DOMINANT trophic trait (max of photo/chemo/detritus) -- the energy base every creature
        //     must carry to eat at all. Only the MAX is freed, so SECONDARY trophies still cost upkeep
        //     (breadth is discretionary) -> no free-omnivory loophole that would blur the guilds.
        public static float InvestSum(float[] eff)
        {
            float s = 0f;
            for (int i = 0; i < F_Count; i++) s += eff[i];
            float baseTrophy = eff[F_Photo];
            if (eff[F_Chemo]    > baseTrophy) baseTrophy = eff[F_Chemo];
            if (eff[F_Detritus] > baseTrophy) baseTrophy = eff[F_Detritus];
            s -= eff[F_Met] + baseTrophy;   // free the mandatory base; tax only discretionary specialization
            return s;
        }

        static TraitSchema()
        {
            if (Names.Length != F_Count)
                throw new System.Exception($"[TraitSchema] Names.Length {Names.Length} != F_Count {F_Count}");
        }
    }
}
