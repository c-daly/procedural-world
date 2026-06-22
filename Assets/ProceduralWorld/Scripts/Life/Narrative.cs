using System.Text;

namespace ProceduralWorld.Life
{
    // The narrative layer: reads the abstract trait numbers and tells the human what they MEAN.
    // Pure interpretation -- it never feeds back into the simulation, it only describes it.
    // Indices match OceanColony's F_* function slots.
    public static class Narrative
    {
        const int Met = 0, Feed = 1, Loco = 2, Crack = 3, Detox = 4, Press = 5, Sense = 6, Photo = 7, Chemo = 8, Detritus = 13;
        static readonly string[] Epithet = { "frugalis", "vorax", "velox", "durus", "immunis", "profunda", "sagax" };
        static readonly string[] TraitWord = { "frugal", "voracious", "swift", "strong-jawed", "toxin-proof", "deep-adapted", "keen-sensed" };

        public static int Dominant(float[] eff)
        {
            int best = 0;
            for (int i = 1; i < eff.Length && i < Epithet.Length; i++) if (eff[i] > eff[best]) best = i;
            return best;
        }

        // A Linnaean-ish binomial: genus from the clade (tribe), species epithet from the standout trait.
        // Genus from the emergent GUILD -- energy base (photo vs chemo) x trophic role (grazer vs hunter) --
        // so a predator reads as its own genus, not its ancestors' tribe. Species = the standout specialization.
        public static string Name(float[] eff, float carnivory)
        {
            float pe = eff.Length > Photo ? eff[Photo] : 0f, ce = eff.Length > Chemo ? eff[Chemo] : 0f, de = eff.Length > Detritus ? eff[Detritus] : 0f;
            int baseE = 0; if (ce >= pe && ce >= de) baseE = 1; else if (de >= pe && de >= ce) baseE = 2;   // energy base: 0 photo / 1 chemo / 2 detritus
            bool pred = carnivory > 0.4f;                                // committed hunter
            string genus = baseE == 1 ? (pred ? "Bathyvenator" : "Bathynectes")
                         : baseE == 2 ? (pred ? "Nivovenator" : "Nivophagus")   // snow-hunter / snow-eater of the deep
                         : (pred ? "Pelagovenator" : "Pelagodon");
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

        // Plant strains named by dominant strategy (indices match PlanktonField.P_*).
        public static string NamePlant(float[] e)
        {
            const int Light = 0, Structure = 1, Tough = 2, Toxic = 3, Growth = 4;
            int d = 0; float bestv = e[0];
            for (int i = 1; i < e.Length && i < 5; i++) if (e[i] > bestv) { bestv = e[i]; d = i; }
            string genus = d == Light ? "Heliophyton" : d == Structure ? "Stylophyton" : d == Tough ? "Thoracophyton" : d == Toxic ? "Toxiphyton" : "Tachyphyton";
            string sp = bestv >= 0.5f ? "valida" : "vulgaris";
            return $"{genus} {sp}";
        }

        public static string DescribePlant(float[] e)
        {
            const int Light = 0, Tough = 2, Toxic = 3, Growth = 4;
            if (e[Toxic] > 0.4f) return "toxic bloom";
            if (e[Tough] > 0.4f) return "armored alga";
            if (e[Growth] > 0.6f) return "fast bloomer";
            if (e[Light] > 0.6f) return "light-greedy";
            return "plain plankton";
        }
    }
}
