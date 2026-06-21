using System.Text;

namespace ProceduralWorld.Life
{
    // The narrative layer: reads the abstract trait numbers and tells the human what they MEAN.
    // Pure interpretation -- it never feeds back into the simulation, it only describes it.
    // Indices match OceanColony's F_* function slots.
    public static class Narrative
    {
        const int Met = 0, Feed = 1, Loco = 2, Crack = 3, Detox = 4, Press = 5, Sense = 6;
        static readonly string[] Epithet = { "frugalis", "vorax", "velox", "durus", "immunis", "profunda", "sagax" };
        static readonly string[] TraitWord = { "frugal", "voracious", "swift", "strong-jawed", "toxin-proof", "deep-adapted", "keen-sensed" };

        public static int Dominant(float[] eff)
        {
            int best = 0;
            for (int i = 1; i < eff.Length && i < Epithet.Length; i++) if (eff[i] > eff[best]) best = i;
            return best;
        }

        // A Linnaean-ish binomial: genus from the clade (tribe), species epithet from the standout trait.
        public static string Name(float[] eff, bool vent)
        {
            string genus = vent ? "Bathynectes" : "Pelagodon";
            int d = Dominant(eff);
            string sp = (d < Epithet.Length && eff[d] >= 0.12f) ? Epithet[d] : "vulgaris";
            return $"{genus} {sp}";
        }

        // A plain-language description: list the traits it has actually invested in.
        public static string Describe(float[] eff, bool vent)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < eff.Length && i < TraitWord.Length; i++)
                if (eff[i] > 0.12f) { if (sb.Length > 0) sb.Append(", "); sb.Append(TraitWord[i]); }
            return sb.Length == 0 ? "unspecialized" : sb.ToString();
        }

        public static string DescribePlankton(float tough, float toxic)
        {
            if (tough < 0.15f && toxic < 0.15f) return "soft and palatable";
            if (toxic > tough * 1.5f) return "venomous";
            if (tough > toxic * 1.5f) return "armored";
            return "armored and venomous";
        }
    }
}
