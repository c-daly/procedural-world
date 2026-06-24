using System.Text;
using ProceduralWorld;
using UnityEngine;
using static ProceduralWorld.Life.TraitSchema;

namespace ProceduralWorld.Life
{
    // The narrative layer: reads the abstract trait numbers and tells the human what they MEAN.
    // Pure interpretation -- it never feeds back into the simulation, it only describes it.
    // Indices match OceanColony's F_* function slots.
    public static class Narrative
    {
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
            int baseE = eff.Length >= F_Count ? TrophyOf(eff) : 0;   // energy base: 0 photo / 1 chemo / 2 detritus
            bool pred = carnivory > 0.4f;                                // committed hunter
            string genus = baseE == 1 ? (pred ? "Bathyvenator" : "Bathynectes")
                         : baseE == 2 ? (pred ? "Nivovenator" : "Nivophagus")   // snow-hunter / snow-eater of the deep
                         : (pred ? "Pelagovenator" : "Pelagodon");
            int d = Dominant(eff);
            string sp = (d < Epithet.Length && eff[d] >= 0.12f) ? Epithet[d] : "vulgaris";
            return $"{genus} {sp}";
        }

        // 3-axis bauplan: Frame {unitary,segmented,radial} x Build {gracile,intermediate,robust}
        // x Gait {sessile,cruiser,darter}. <=27 codes. Bins are data-relative quantiles (anti-collapse [C4]);
        // a child re-bins only if it crosses a cut by a margin (anti-flicker [C4]).
        // parts passed separately because Morpho has no .parts field; caller passes Ent.parts (g.PartCount())
        // so the Frame axis uses the SAME source as the bin quantiles (both read Ent.parts).
        public static int PlanCode(Morpho m, int parts, int prevPlan, OceanColony.BinQuantiles q)
        {
            if (!q.valid) return 13;                         // neutral mid code (frame1,build1,gait1) until bins populate
            int pf = prevPlan >= 0 ? prevPlan : -1;
            int pFrame = pf >= 0 ? pf / 9       : -1;
            int pBuild = pf >= 0 ? (pf / 3) % 3 : -1;
            int pGait  = pf >= 0 ? pf % 3       : -1;

            // Frame: a combined parts+symmetry axis. High asymmetry overrides toward "radial/asymmetric" (2).
            int frame;
            if (m.asymmetry > 0.5f) frame = 2;
            else frame = Bin(parts, q.partsLo, q.partsHi, pFrame, q.marginParts);
            int build = Bin(m.bulk / (m.area + 1e-3f), q.buildLo, q.buildHi, pBuild, q.marginBuild);
            int gait  = Bin(m.swimProxy,               q.gaitLo,  q.gaitHi,  pGait,  q.marginGait);
            return frame * 9 + build * 3 + gait;             // 0..26
        }

        // Quantile bin with ABSOLUTE margin: stay in prevBin unless the value crosses the cut by an absolute amount.
        // margin is per-axis (binMarginParts/Build/Gait from OceanColony), NOT relative to span.
        // Founder path (prevBin < 0): take the raw bin with no hysteresis.
        static int Bin(float v, float lo, float hi, int prevBin, float margin)
        {
            int raw = v < lo ? 0 : (v < hi ? 1 : 2);
            if (prevBin < 0) return raw;                     // founder: no parent bin, take the raw bin
            if (raw == prevBin) return prevBin;
            // moving up: require clearing the upper edge of prevBin by margin; moving down: clearing the lower edge by margin
            if (raw > prevBin) { float edge = (prevBin == 0) ? lo : hi; return (v >= edge + margin) ? raw : prevBin; }
            else               { float edge = (prevBin == 2) ? hi : lo; return (v <= edge - margin) ? raw : prevBin; }
        }

        // form words indexed by PlanCode (0..26): frame*9 + build*3 + gait.
        // frame {unitary,segmented,radial} x build {gracile,robust*} x gait {sessile,cruiser,darter}.
        // Coarse + memorable; collisions across rare codes are acceptable (design M3: scatter is primary).
        static readonly string[] FormWord = {
            // frame 0 (unitary)
            "sessilis","vagans","fusiform",  "robustus","crassus","torpedo",  "discoidalis","lenticularis","sagitta",
            // frame 1 (segmented)
            "annulatus","reptans","nectens", "loricatus","armatus","velifer",  "vermiformis","flexilis","anguilla",
            // frame 2 (radial/asymmetric)
            "radiatus","stellatus","gyrans", "nodosus","tuberosus","rotans",   "asymmetros","distortus","spiralis"
        };
        public static string FormEpithet(int plan) =>
            (plan >= 0 && plan < FormWord.Length) ? FormWord[plan] : "incertae";

        // 3-arg overload: same genus/species, plus a bauplan form word (Leg C). The 2-arg Name stays for the
        // avg-eff [NAME] summary log and any caller without a concrete body.
        public static string Name(float[] eff, float carnivory, int plan)
        {
            string baseName = Name(eff, carnivory);            // reuse the genus+species path verbatim
            return plan >= 0 ? $"{baseName} {FormEpithet(plan)}" : baseName;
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
            int d = 0; float bestv = e[0];
            for (int i = 1; i < e.Length && i < 5; i++) if (e[i] > bestv) { bestv = e[i]; d = i; }
            string genus = d == PlanktonField.P_Light ? "Heliophyton" : d == PlanktonField.P_Structure ? "Stylophyton" : d == PlanktonField.P_Tough ? "Thoracophyton" : d == PlanktonField.P_Toxic ? "Toxiphyton" : "Tachyphyton";
            string sp = bestv >= 0.5f ? "valida" : "vulgaris";
            return $"{genus} {sp}";
        }
    }
}
