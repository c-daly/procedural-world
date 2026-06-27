using System.Text;

namespace ProceduralWorld.Life
{
    // Procedural Latin/Greek taxonomy name generator.
    //
    // Turns an emergent clade's genome-fingerprint centroid (float[34]) + a stable integer id
    // into plausible, pronounceable Linnaean names: genus (capitalized compound), species epithet
    // (lowercase adjective), and the cascading higher ranks (family/order/class/phylum) stemmed
    // from a type-child name.
    //
    // Determinism: every choice is derived from the centroid's relative axis dominance plus a pure
    // integer hash of the stableId. There are NO "-a"/"-b" or numeric disambiguation suffixes:
    // when two clades would land on the same morpheme, the id-hash indexes into LARGE morpheme
    // tables (dozens of prefixes/roots/adjectives) so it simply picks a different word.
    //
    // GenoVec axis layout (34-D), used for trait -> morpheme mapping:
    //   [0]  partCount(/8)        [1]  surfaceFraction     [2]  mouthFraction
    //   [3][4][5] mean part size x/y/z
    //   [6]  density              [7]  mean|orient|        [8]  mean|attach|
    //   [9]  mirrorFraction       [10] branchDepth(/6)     [11..13] joint freq/amp/phase
    //   [14] swimFreq(/2.5)       [15] swimWave            [16] sessility(0..1)   [17] tropism
    //   eff trait genes [18..32]: 18 Met 19 Feed 20 Loco 21 Crack 22 Detox 23 Press
    //     24 Sense 25 Photo 26 Chemo 27 Baro 28 Smell 29 Lateral 30 Electro 31 Detritus 32 Immune
    //   [33] carnivory
    //
    // example: deep vent armored hunter  -> "Bathythorax vorax"   (Bathy- deep + thorax armor; predatory)
    // example: fast pelagic photo grazer -> "Heliotachys velox"   (Helio- sunlit + -tachys fast; swift)
    // example: small snow detritivore    -> "Leptosapron pallida" (Lepto- small + -sapron rotter; pale)
    public static class TaxonomyNames
    {
        // ---- Axis index constants (mirror the GenoVec layout above) ----
        const int A_PartCount = 0, A_Surface = 1, A_Mouth = 2;
        const int A_SizeX = 3, A_SizeY = 4, A_SizeZ = 5;
        const int A_Density = 6, A_Orient = 7, A_Attach = 8, A_Mirror = 9, A_Branch = 10;
        const int A_JFreq = 11, A_JAmp = 12, A_JPhase = 13;
        const int A_SwimFreq = 14, A_SwimWave = 15, A_Sessile = 16, A_Tropism = 17;
        const int E_Met = 18, E_Feed = 19, E_Loco = 20, E_Crack = 21, E_Detox = 22, E_Press = 23;
        const int E_Sense = 24, E_Photo = 25, E_Chemo = 26, E_Baro = 27, E_Smell = 28;
        const int E_Lateral = 29, E_Electro = 30, E_Detritus = 31, E_Immune = 32;
        const int A_Carn = 33;

        // ---------------------------------------------------------------------------------------
        //  Morpheme tables. Kept large so id-hash collisions resolve to a different word, never a
        //  letter/number tag. Each table is grouped by the trait "theme" it serves; the generator
        //  selects a theme from the centroid, then id-hashes WITHIN that theme's table for variety.
        // ---------------------------------------------------------------------------------------

        // Genus PREFIXES, organized by body/habitat theme. Selecting the theme is centroid-driven;
        // picking among synonyms inside a theme is id-hash-driven. All end in a vowel or join cleanly.
        static readonly string[] PfxDeep    = { "Bathy", "Profundo", "Abysso", "Hado", "Benthi", "Chasmo", "Demerso" };          // F_Press deep
        static readonly string[] PfxVent    = { "Thermo", "Fumaro", "Pyro", "Sulfuro", "Hydato", "Calido", "Vulcano" };          // F_Chemo vent
        static readonly string[] PfxSun     = { "Helio", "Pelago", "Photo", "Phano", "Auro", "Lucio", "Epi" };                   // F_Photo sunlit open water
        static readonly string[] PfxSnow    = { "Nivo", "Sapro", "Detrito", "Niphato", "Coprio", "Sordi", "Limno" };             // F_Detritus marine snow
        static readonly string[] PfxArmor   = { "Thoraco", "Bary", "Hoplo", "Sclero", "Ostraco", "Loricato", "Aspido" };         // density / F_Crack robust armor
        static readonly string[] PfxSpiny   = { "Acantho", "Echino", "Spino", "Centro", "Belono", "Rhachi", "Oxy" };             // surface / jointAmp spiny
        static readonly string[] PfxBig     = { "Macro", "Mega", "Megalo", "Giganto", "Pachy", "Magno", "Adeno" };               // large mean size
        static readonly string[] PfxSmall   = { "Lepto", "Micro", "Nano", "Steno", "Parvo", "Mikro", "Tenu" };                   // small mean size
        static readonly string[] PfxSeg     = { "Poly", "Myrio", "Arthro", "Scoleco", "Vermi", "Taenio", "Articulo" };           // many parts segmented/vermiform
        static readonly string[] PfxToxic   = { "Toxi", "Veneno", "Pharmaco", "Iodo", "Noxio", "Dele", "Apo" };                  // F_Detox toxin
        static readonly string[] PfxElectro = { "Electro", "Galvano", "Astrapo", "Sparko", "Tetano", "Fulguro", "Ioni" };        // F_Electro
        static readonly string[] PfxSense   = { "Ophthalmo", "Aestho", "Sciapho", "Cryptopho", "Sensori", "Argo", "Telo" };      // F_Sense / smell / lateral
        static readonly string[] PfxBranch  = { "Dendro", "Clado", "Ramo", "Schizo", "Furco", "Rhizo", "Thysano" };              // branchDepth complexity
        static readonly string[] PfxNeutral = { "Eury", "Meso", "Plano", "Cosmo", "Holo", "Proto", "Ortho" };                    // fallback / generalist

        // Genus ROOTS, organized by form/feeding theme. Each begins with a consonant so the elision
        // logic can drop a connecting vowel where needed. All are valid Greek/Latin stem endings.
        static readonly string[] RootSwim   = { "nectes", "tachys", "nautes", "ploon", "kolymbos", "ploter", "drome" };          // swimFreq fast cruiser
        static readonly string[] RootPred   = { "selache", "therion", "venator", "raptor", "phonos", "harpax", "thyras" };       // carnivory predator
        static readonly string[] RootTooth  = { "don", "odon", "odous", "gnathos", "cheilos", "rhamphos", "smilos" };            // F_Crack jaws/teeth
        static readonly string[] RootEat    = { "phagus", "phagos", "trophus", "boros", "vorax", "phyton", "lestes" };           // feeding generalist/grazer
        static readonly string[] RootArmor  = { "thorax", "lorica", "testudo", "scutum", "ostracon", "carapax", "aspis" };       // armored body
        static readonly string[] RootSpine  = { "acanthus", "echinus", "belos", "centron", "rhachis", "ceras", "akis" };         // spiny body
        static readonly string[] RootBody   = { "soma", "pleura", "morphos", "physa", "physis", "derma", "stoma" };              // generic body forms
        static readonly string[] RootSnout  = { "rhynchus", "rostrum", "rhinos", "proboscis", "mycter", "myzon", "siphon" };     // mouth / suctorial
        static readonly string[] RootSnow   = { "sapron", "detritor", "saprobios", "humo", "copros", "phytaster", "ptilon" };    // detritus feeder
        static readonly string[] RootFoot   = { "pus", "podus", "podion", "pteron", "pterys", "celus", "merus" };                // limbs/parapodia
        static readonly string[] RootSessile= { "rhiza", "rhizon", "anthus", "stele", "calyx", "polyp", "thallos" };             // rooted/sessile

        // Species EPITHETS (lowercase Latin adjectives), grouped by the trait the species exceeds its
        // genus on. Feminine-leaning forms throughout for binomial consistency.
        static readonly string[] AdjBulk    = { "robusta", "valida", "crassa", "obesa", "ponderosa", "magna", "ampla" };         // bulk / size up
        static readonly string[] AdjSlender = { "gracilis", "tenuis", "exilis", "subtilis", "filiformis", "minor", "angusta" };  // fineness / small
        static readonly string[] AdjFast    = { "velox", "celer", "rapida", "agilis", "fugax", "volans", "cursoria" };           // swimFreq fast
        static readonly string[] AdjSpiny   = { "spinosa", "echinata", "armata", "aculeata", "horrida", "cristata", "muricata" };// surface / spine
        static readonly string[] AdjDeep    = { "profunda", "abyssalis", "demersa", "submersa", "umbrosa", "occulta", "nocturna" };// F_Press deep
        static readonly string[] AdjArmor   = { "loricata", "thoracica", "scutata", "ferrea", "ossea", "blindata", "clypeata" };  // F_Crack / armor
        static readonly string[] AdjPred    = { "vorax", "rapax", "ferox", "predatoria", "saeva", "atrox", "carnivora" };         // carnivory
        static readonly string[] AdjToxic   = { "toxica", "venenosa", "noxia", "virulenta", "acris", "amara", "caustica" };       // F_Detox
        static readonly string[] AdjImmune  = { "immunis", "resistens", "tolerans", "robur", "tenax", "invicta", "firma" };       // F_Immune
        static readonly string[] AdjPale    = { "pallida", "candida", "alba", "lucida", "diaphana", "vitrea", "nivea" };          // F_Photo / surface light
        static readonly string[] AdjHot     = { "thermophila", "fervens", "calida", "vulcania", "fumosa", "ignita", "sulfurea" };  // F_Chemo vent
        static readonly string[] AdjSnow    = { "saprophaga", "detritivora", "humicola", "sordida", "fimicola", "putrida", "cinerea" };// F_Detritus
        static readonly string[] AdjElectro = { "electrica", "fulgens", "galvanica", "scintillans", "micans", "ardens", "radians" };  // F_Electro
        static readonly string[] AdjSeg     = { "segmentata", "vermicularis", "annulata", "articulata", "multiplex", "polymera", "catenata" };// partCount
        static readonly string[] AdjSense   = { "oculata", "perspicax", "sagax", "vigilans", "argus", "lucifuga", "sensitiva" };  // F_Sense
        static readonly string[] AdjBranch  = { "ramosa", "dendritica", "furcata", "fissa", "complexa", "intricata", "frondosa" };// branchDepth
        static readonly string[] AdjGeneric = { "vulgaris", "communis", "media", "typica", "modesta", "simplex", "incerta" };     // fallback

        // ============================== Public API ==============================

        /// <summary>Domain passthrough. Kingdom names are fixed life-form domains, not generated.</summary>
        /// <returns>The domain word as given (Animalia / Plantae / Microbia / Virus); "Incertae" if blank.</returns>
        public static string Kingdom(string domain)
        {
            return string.IsNullOrEmpty(domain) ? "Incertae" : domain;
        }

        /// <summary>
        /// Capitalized COMPOUND genus: habitat/body PREFIX (dominant body/eff axis) +
        /// form/feeding ROOT (gait/trophy/carnivory), euphonically joined. e.g. Bathythorax,
        /// Leptonectes, Pelagoselache, Acanthodon. Uniqueness comes from id-hash over the tables.
        /// </summary>
        public static string Genus(float[] centroid, int stableId)
        {
            float[] c = Safe(centroid);
            uint h = Hash((uint)stableId);

            string prefix = PickPrefix(c, h);
            string root = PickRoot(c, h >> 3);          // shift so prefix and root sample different bits
            return Capitalize(Join(prefix, root));
        }

        /// <summary>
        /// Lowercase Latin adjective for the species' STANDOUT trait relative to its genus. Compares
        /// the species centroid against the genus centroid (or against itself if genusCentroid is null)
        /// and names the axis that deviates most; id-hash varies among synonyms. e.g. robusta, gracilis,
        /// velox, spinosa, profunda, armata, vorax, toxica, immunis, magna, minor.
        /// </summary>
        public static string SpeciesEpithet(float[] centroid, float[] genusCentroid, int stableId)
        {
            float[] c = Safe(centroid);
            float[] g = genusCentroid != null ? Safe(genusCentroid) : c;
            uint h = Hash((uint)stableId * 2654435761u);

            int theme = DominantDeviationTheme(c, g);
            string[] table = AdjTable(theme);
            return table[h % (uint)table.Length];
        }

        /// <summary>
        /// Derives a higher-rank name from the TYPE child clade's name by Latin stemming + a rank suffix,
        /// as in real taxonomy (family = type-genus stem + suffix). level: 2=family(-idae),
        /// 3=order(-iformes), 4=class(-ea/-acea), 5=phylum(-morpha/-ata). stableId picks among suffix
        /// variants where a rank offers more than one, keeping cascades pronounceable. e.g.
        /// Bathythorax -> Bathythoracidae -> Bathythoraciformes -> Bathythoracea -> Bathythoracomorpha.
        /// </summary>
        public static string HigherTaxon(int level, string typeChildName, int stableId)
        {
            if (string.IsNullOrEmpty(typeChildName)) return "Incertae";

            // Use only the genus word if a binomial slipped through, and strip any prior rank suffix
            // so ranks cascade from a clean stem rather than stacking endings.
            string baseName = typeChildName.Trim();
            int space = baseName.IndexOf(' ');
            if (space > 0) baseName = baseName.Substring(0, space);
            baseName = StripRankSuffix(baseName);

            string stem = LatinStem(baseName);
            uint h = Hash((uint)stableId ^ 0x9E3779B9u);

            switch (level)
            {
                case 2: return Capitalize(AttachSuffix(stem, "idae"));                              // family
                case 3: return Capitalize(AttachSuffix(stem, "iformes"));                           // order
                case 4: return Capitalize(AttachSuffix(stem, (h & 1u) == 0 ? "ea" : "acea"));       // class
                case 5: return Capitalize(AttachSuffix(stem, (h & 1u) == 0 ? "morpha" : "ata"));    // phylum
                default: return Capitalize(baseName);
            }
        }

        // Attach a rank suffix to a Latin stem euphonically:
        //  - vowel-final stem + vowel-initial suffix -> elide the stem vowel (Centro + acea -> Centracea);
        //  - consonant-final stem + consonant-initial suffix -> insert connecting "o" so clusters like
        //    "bm"/"sm"/"tt" don't form (kolymb + morpha -> kolymbomorpha; nautes-stem keeps its vowel);
        //  - all other seams join as-is. Greek "-morpha" canonically takes an "o" linker.
        static string AttachSuffix(string stem, string suffix)
        {
            if (string.IsNullOrEmpty(stem)) return suffix;
            if (string.IsNullOrEmpty(suffix)) return stem;

            char sLast = stem[stem.Length - 1];
            char fFirst = suffix[0];
            bool sVowel = IsVowel(sLast);
            bool fVowel = IsVowel(fFirst);

            if (sVowel && fVowel)
                return stem.Substring(0, stem.Length - 1) + suffix;     // elide stem vowel before vowel suffix
            if (!sVowel && !fVowel)
                return stem + "o" + suffix;                             // consonant cluster -> "o" linker
            return stem + suffix;                                       // C+V or V+C: clean join
        }

        // ============================== Centroid -> theme selection ==============================

        // Choose a prefix table from the centroid's dominant body/habitat/eff axis, then id-hash within it.
        static string PickPrefix(float[] c, uint h)
        {
            // Candidate themes with a centroid-derived "salience" score; the strongest wins.
            // Scores are comparable because the centroid axes are pre-scaled to similar ranges.
            float bestScore = 0.18f;          // floor: below this, fall through to a neutral/size prefix
            string[] best = null;

            void Consider(float score, string[] table) { if (score > bestScore) { bestScore = score; best = table; } }

            float meanSize = (c[A_SizeX] + c[A_SizeY] + c[A_SizeZ]) / 3f;

            Consider(c[E_Press],                       PfxDeep);
            Consider(c[E_Chemo],                       PfxVent);
            Consider(c[E_Photo],                       PfxSun);
            Consider(c[E_Detritus],                    PfxSnow);
            Consider(c[E_Crack] * 0.7f + c[A_Density], PfxArmor);
            Consider(c[A_Surface] * 0.8f + c[A_JAmp] * 0.5f, PfxSpiny);
            Consider(c[E_Detox],                       PfxToxic);
            Consider(c[E_Electro],                     PfxElectro);
            Consider(c[E_Sense] * 0.6f + c[E_Smell] * 0.4f + c[E_Lateral] * 0.4f, PfxSense);
            Consider(c[A_Branch] * 0.9f,               PfxBranch);
            Consider(c[A_PartCount] * 0.9f,            PfxSeg);

            if (best == null)
            {
                // No strong eco/body signal: name by gross size, else stay neutral.
                if (meanSize > 0.66f) best = PfxBig;
                else if (meanSize < 0.34f) best = PfxSmall;
                else best = PfxNeutral;
            }
            return best[h % (uint)best.Length];
        }

        // Choose a root table from gait / trophy / carnivory / body form, then id-hash within it.
        static string PickRoot(float[] c, uint h)
        {
            float bestScore = 0.18f;
            string[] best = null;
            void Consider(float score, string[] table) { if (score > bestScore) { bestScore = score; best = table; } }

            Consider(c[A_Carn] * 1.1f,                              RootPred);     // committed predator
            Consider(c[E_Crack] * 0.9f,                             RootTooth);    // jaws / shell-cracker
            Consider(c[A_SwimFreq] * 1.0f,                          RootSwim);     // fast cruiser
            Consider(c[E_Detritus] * 0.9f,                          RootSnow);     // detritus feeder
            Consider(c[A_Surface] * 0.6f + c[A_JAmp] * 0.5f,        RootSpine);    // spiny
            Consider(c[E_Crack] * 0.5f + c[A_Density] * 0.7f,       RootArmor);    // armored
            Consider(c[A_Mouth] * 0.9f,                             RootSnout);    // prominent mouth / suctorial
            Consider(c[A_Sessile] * 1.0f,                           RootSessile);  // rooted / sessile
            Consider(c[A_PartCount] * 0.5f + c[A_Surface] * 0.4f,   RootFoot);     // many limbs / parapodia
            Consider(c[E_Feed] * 0.7f + c[E_Photo] * 0.5f,         RootEat);      // grazer / generalist eater

            if (best == null) best = RootBody;                                     // featureless: generic body form
            return best[h % (uint)best.Length];
        }

        // Identify which trait axis deviates MOST from the genus mean, return a theme code 0..16.
        // Positive deviations (this species exceeds its genus on a trait) are what get named.
        static int DominantDeviationTheme(float[] c, float[] g)
        {
            int theme = 16;                  // default: generic
            float best = 0.04f;              // deviation floor; below this the species is unremarkable
            void Consider(float dev, int t) { if (dev > best) { best = dev; theme = t; } }

            float meanC = (c[A_SizeX] + c[A_SizeY] + c[A_SizeZ]) / 3f;
            float meanG = (g[A_SizeX] + g[A_SizeY] + g[A_SizeZ]) / 3f;

            Consider((meanC - meanG) + (c[A_Density] - g[A_Density]) * 0.5f, 0);   // bulkier
            Consider((meanG - meanC) + (g[A_Density] - c[A_Density]) * 0.5f, 1);   // more slender
            Consider(c[A_SwimFreq] - g[A_SwimFreq], 2);                            // faster
            Consider(c[A_Surface] - g[A_Surface], 3);                             // spinier
            Consider(c[E_Press] - g[E_Press], 4);                                // deeper
            Consider(c[E_Crack] - g[E_Crack], 5);                                // more armored / jaws
            Consider(c[A_Carn] - g[A_Carn], 6);                                  // more predatory
            Consider(c[E_Detox] - g[E_Detox], 7);                                // more toxic
            Consider(c[E_Immune] - g[E_Immune], 8);                              // more immune
            Consider(c[E_Photo] - g[E_Photo], 9);                                // paler / sunlit
            Consider(c[E_Chemo] - g[E_Chemo], 10);                               // hotter / vent
            Consider(c[E_Detritus] - g[E_Detritus], 11);                         // snow detritivore
            Consider(c[E_Electro] - g[E_Electro], 12);                           // electric
            Consider(c[A_PartCount] - g[A_PartCount], 13);                       // more segmented
            Consider((c[E_Sense] - g[E_Sense]) + (c[E_Smell] - g[E_Smell]) * 0.5f, 14); // keener-sensed
            Consider(c[A_Branch] - g[A_Branch], 15);                             // more branched

            return theme;
        }

        static string[] AdjTable(int theme)
        {
            switch (theme)
            {
                case 0:  return AdjBulk;
                case 1:  return AdjSlender;
                case 2:  return AdjFast;
                case 3:  return AdjSpiny;
                case 4:  return AdjDeep;
                case 5:  return AdjArmor;
                case 6:  return AdjPred;
                case 7:  return AdjToxic;
                case 8:  return AdjImmune;
                case 9:  return AdjPale;
                case 10: return AdjHot;
                case 11: return AdjSnow;
                case 12: return AdjElectro;
                case 13: return AdjSeg;
                case 14: return AdjSense;
                case 15: return AdjBranch;
                default: return AdjGeneric;
            }
        }

        // ============================== String / morphology helpers ==============================

        // Euphonic compounding: drop a hanging connecting vowel on the prefix when the root begins
        // with a vowel (Bathy + aspis -> Bathyaspis stays; but Acantho + odon -> Acanthodon), and
        // avoid doubling a vowel across the seam. Roots always start with a consonant in our tables,
        // so the main case is trimming a prefix-final vowel before a vowel-initial root (defensive).
        static string Join(string prefix, string root)
        {
            if (string.IsNullOrEmpty(prefix)) return root;
            if (string.IsNullOrEmpty(root)) return prefix;

            char pLast = prefix[prefix.Length - 1];
            char rFirst = root[0];

            // Vowel + vowel at the seam -> elide the prefix's final vowel (Macro + odon -> Macrodon).
            if (IsVowel(pLast) && IsVowel(rFirst))
                return prefix.Substring(0, prefix.Length - 1) + root;

            // Consonant + consonant where the prefix ends in a non-"o/y" hard stop can read awkwardly;
            // most prefixes already end in -o/-y/-i which join cleanly to a consonant root, so accept.
            return prefix + root;
        }

        // Latin/Greek stemming for higher-rank derivation: drop a recognizable nominative ending so a
        // rank suffix attaches to the oblique stem, mirroring real practice.
        //   -x   -> -c-   (thorax  -> thorac-,  selache stays via vowel rule below)
        //   -us  -> -     (nectes/selache handled by trailing-vowel drop; -us -> stem)
        //   -on  -> -     (centron -> centr-)
        //   -a   -> -     (rhiza   -> rhiz-)
        //   trailing vowel otherwise dropped (selache -> selach-, don stays)
        static string LatinStem(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            string s = name;

            if (s.EndsWith("x") && s.Length > 1)
                return s.Substring(0, s.Length - 1) + "c";          // -x -> -c- (thorax -> thorac)
            if (s.EndsWith("us") && s.Length > 2)
                return s.Substring(0, s.Length - 2);                // -us -> stem
            if (s.EndsWith("os") && s.Length > 2)
                return s.Substring(0, s.Length - 2);                // -os -> stem (phagos -> phag)
            if (s.EndsWith("es") && s.Length > 2)
                return s.Substring(0, s.Length - 2) + "i";          // -es -> -i- (nautes -> nauti, nectes -> necti)
            if (s.EndsWith("on") && s.Length > 2)
                return s.Substring(0, s.Length - 2);                // -on -> stem (centron -> centr)
            if (s.EndsWith("um") && s.Length > 2)
                return s.Substring(0, s.Length - 2);                // -um -> stem (rostrum -> rostr)

            // Otherwise drop a single trailing vowel if present (selache -> selach, rhiza -> rhiz).
            char last = s[s.Length - 1];
            if (IsVowel(last) && s.Length > 2)
                return s.Substring(0, s.Length - 1);

            return s;                                               // consonant-final (don, soma->som handled above): keep
        }

        // Remove a previously applied rank suffix (and any "o" linker) so cascades re-stem from a clean
        // base rather than stacking endings (Bathythoracidae -> Bathythorac; Kolymbomorpha -> Kolymb).
        // Longest/most-specific suffixes are tried first so "-iformes" isn't mistaken for "-es", etc.
        static string StripRankSuffix(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            string[] suffixes = { "iformes", "morpha", "acea", "idae", "ata", "ea" };
            foreach (var suf in suffixes)
            {
                if (s.Length > suf.Length + 2 && s.EndsWith(suf))
                {
                    string baseName = s.Substring(0, s.Length - suf.Length);
                    // Drop a connecting "o" linker that AttachSuffix may have inserted before a
                    // consonant-initial suffix (Kolymbomorpha -> Kolymbo -> Kolymb).
                    if (!IsVowel(suf[0]) && baseName.Length > 2 &&
                        char.ToLowerInvariant(baseName[baseName.Length - 1]) == 'o')
                        baseName = baseName.Substring(0, baseName.Length - 1);
                    return baseName;
                }
            }
            return s;
        }

        static bool IsVowel(char ch)
        {
            switch (char.ToLowerInvariant(ch))
            {
                case 'a': case 'e': case 'i': case 'o': case 'u': case 'y': return true;
                default: return false;
            }
        }

        static string Capitalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            if (char.IsUpper(s[0])) return s;
            var sb = new StringBuilder(s.Length);
            sb.Append(char.ToUpperInvariant(s[0]));
            if (s.Length > 1) sb.Append(s, 1, s.Length - 1);
            return sb.ToString();
        }

        // Defensive copy that guarantees at least 34 readable slots so axis indexing never throws,
        // regardless of the caller's array length. Missing axes read as 0.
        static float[] Safe(float[] v)
        {
            if (v != null && v.Length >= 34) return v;
            var c = new float[34];
            if (v != null)
                for (int i = 0; i < v.Length && i < 34; i++) c[i] = v[i];
            return c;
        }

        // Pure integer avalanche hash (variant of MurmurHash3 finalizer). Deterministic, no RNG/clock,
        // good bit-mixing so adjacent stableIds map to unrelated table indices -> rare collisions.
        static uint Hash(uint x)
        {
            x ^= x >> 16;
            x *= 0x7FEB352Du;
            x ^= x >> 15;
            x *= 0x846CA68Bu;
            x ^= x >> 16;
            return x;
        }
    }
}
