using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Emergent Linnaean rank ladder for kingdom Animalia's internal tree.
    //
    // SINGLE RESPONSIBILITY: own the emergent rank ladder — a stack of Clade lists, one per rank
    // (index 0 = species, 1 = genus, … up to kingdom), the lineage chain between them (Clade.Parent),
    // membership/centroid bookkeeping, the one-way establishment latch (R1), and the procedural names.
    //
    // The same mechanism repeats at every rank: a clade at rank L-1 INHERITS its rank-L parent (no
    // floating) and only founds a NEW rank-L clade when its centroid has genuinely drifted past
    // thr[L] from that parent. Establishment gates bottom-up: only established lower clades drive
    // higher-rank splits. Kingdom is the fixed domain word ("Animalia"); the genome-fingerprint
    // ladder below it is emergent.
    //
    // OBSERVATIONAL ONLY: this class names and counts the population. It drives NO selection, energy,
    // movement, or reproduction. The genome-fingerprint vectors are computed by the caller (OceanColony
    // GenomeVec / e.genoVec) and passed in unchanged.
    //
    // Rank levels (matching TaxonomyNames.HigherTaxon level codes for L>=2):
    //   0 species · 1 genus · 2 family · 3 order · 4 class · 5 phylum · 6 kingdom
    public sealed class Taxonomy
    {
        public const int Species = 0;
        public const int Genus   = 1;
        public const int Kingdom = 6;   // top rank when constructed with the full 7-rank ladder

        readonly List<Clade>[] _ranks;   // _ranks[L] = the live + vacant clade slots at rank L
        readonly int[] _serial;          // monotone naming-id counter per rank (stable across slot reuse)
        readonly string _kingdomDomain;  // fixed top-rank word ("Animalia"); not generated
        readonly int _topRank;           // index of the highest rank (= rankCount - 1)

        /// <summary>Species clades pruned (went extinct) in the most recent EndCensus. For the [CHURN]/[SPECIES] log.</summary>
        public int SpeciesExtinctLastCensus { get; private set; }

        /// <summary>Build the full ladder. rankCount = 7 for species..kingdom. kingdomDomain = "Animalia".</summary>
        public Taxonomy(int rankCount, string kingdomDomain)
        {
            if (rankCount < 1) rankCount = 1;
            _topRank = rankCount - 1;
            _kingdomDomain = string.IsNullOrEmpty(kingdomDomain) ? "Animalia" : kingdomDomain;
            _ranks  = new List<Clade>[rankCount];
            _serial = new int[rankCount];
            for (int L = 0; L < rankCount; L++) _ranks[L] = new List<Clade>();
        }

        // ============================== Placement (newborn -> species) ==============================

        /// <summary>
        /// Place a newborn at the SPECIES rank, returning its species clade id (this becomes e.plan).
        /// Heritable membership (no floating):
        ///   • parentSpecies valid & Cosine(genoVec, parent.Centroid) >= speciesThreshold -> returns parentSpecies.
        ///   • parentSpecies valid but diverged                                            -> BUDS a daughter species
        ///       whose genus (Parent) is INHERITED from the parent species.
        ///   • no live parent species (founder)                                            -> bins to the nearest
        ///       live species (>= speciesThreshold) else mints a fresh species, finding/minting its genus by the
        ///       genus-rank nearest-or-mint logic.
        /// Names the new species via TaxonomyNames.SpeciesEpithet(genoVec, genusCentroidOrNull, serial).
        /// </summary>
        public int Place(float[] genoVec, int parentSpecies, float speciesThreshold, float genusThreshold)
        {
            var species = _ranks[Species];
            bool haveParent = parentSpecies >= 0 && parentSpecies < species.Count
                              && species[parentSpecies] != null && species[parentSpecies].Centroid != null;

            if (haveParent && Cosine(genoVec, species[parentSpecies].Centroid) >= speciesThreshold)
                return parentSpecies;   // heritable: offspring stays in the parent's species

            if (haveParent)
            {
                // Budded daughter: inherit the parent species' genus (no genus re-search).
                int parentGenus = species[parentSpecies].Parent;
                return MintSpecies(genoVec, parentGenus);
            }

            // Founder / no living parent species: bin to the nearest live species, else mint a fresh lineage.
            int nearest = Nearest(Species, genoVec, out float bestSim);
            if (nearest >= 0 && bestSim >= speciesThreshold) return nearest;
            return MintSpecies(genoVec, FindOrMintGenus(genoVec, genusThreshold));
        }

        // Mint a new species clade with a given genus parent (-1 -> caller already resolved or none yet).
        int MintSpecies(float[] genoVec, int genusParent)
        {
            float[] genusCentroid = (genusParent >= 0 && _topRank >= Genus
                                     && genusParent < _ranks[Genus].Count && _ranks[Genus][genusParent] != null)
                                    ? _ranks[Genus][genusParent].Centroid : null;
            int serial = _serial[Species]++;
            // SpeciesEpithet compares against the genus centroid (or itself when the genus is missing — degenerate guard).
            string name = TaxonomyNames.SpeciesEpithet(genoVec, genusCentroid ?? genoVec, serial);
            return Mint(Species, genoVec, name, genusParent, serial);
        }

        // Find the nearest live genus (>= genusThreshold) for a founder species, else mint a fresh genus.
        int FindOrMintGenus(float[] genoVec, float genusThreshold)
        {
            if (_topRank < Genus) return -1;   // ladder has no genus rank
            int best = Nearest(Genus, genoVec, out float bestSim);
            if (best >= 0 && bestSim >= genusThreshold) return best;
            int serial = _serial[Genus]++;
            string name = TaxonomyNames.Genus(genoVec, serial);
            return Mint(Genus, (float[])genoVec.Clone(), name, -1, serial);
        }

        // ============================== Streaming census ==============================
        //
        // Each ~8s window: BeginCensus(); Accumulate(speciesId, genoVec) per living creature; EndCensus(thr, minPop).
        // Alloc-light: per-rank centroid accumulators are kept and resized in place, not reallocated each window.

        float[][][] _accSum; // [rank][cladeId][axis] -> running sum of member vectors (or weighted child centroids)
        int[][]     _accCnt; // [rank][cladeId]       -> running member weight (creatures at species; child member-weight above)
        int       _vecLen;   // genome-fingerprint length, captured from the first Accumulate of a census

        /// <summary>Open a census window: zero the species-rank accumulators (higher ranks are derived in EndCensus).</summary>
        public void BeginCensus()
        {
            EnsureAccum();
            ClearAccum(Species);
        }

        /// <summary>Record one living creature into its species clade's centroid accumulator.</summary>
        public void Accumulate(int speciesId, float[] genoVec)
        {
            if (genoVec == null) return;
            var species = _ranks[Species];
            if (speciesId < 0 || speciesId >= species.Count || species[speciesId] == null) return;
            if (_vecLen == 0) _vecLen = genoVec.Length;
            EnsureAccumRow(Species, speciesId);
            var acc = _accSum[Species][speciesId];
            if (acc == null) { acc = new float[_vecLen]; _accSum[Species][speciesId] = acc; }
            int len = Mathf.Min(acc.Length, genoVec.Length);
            for (int i = 0; i < len; i++) acc[i] += genoVec[i];
            _accCnt[Species][speciesId]++;
        }

        /// <summary>
        /// Close the census window. thresholdPerRank[L] = the cosine cut a rank-(L-1) clade must fall BELOW
        /// (vs its rank-L parent) to found a new rank-L clade; index 0 (species) is the placement threshold
        /// retained for Place(). minPop = the establishment min-pop applied at the SPECIES rank.
        ///
        /// Bottom-up, for every rank L (species first):
        ///   1. recompute each live clade's Centroid (species = mean of member creatures; higher = mean of child
        ///      clade centroids weighted by their Members), and set Members;
        ///   2. set the one-way Established latch when Members >= minPop (species rank) — never unset here;
        ///   3. for each ESTABLISHED rank-L clade, if Cosine(clade.Centroid, parent.Centroid) < thr[L+1] it FOUNDS
        ///      a new rank-(L+1) clade (mint, reassign Parent, name it) — feeding the next rank up;
        ///   4. prune rank-L clades with zero members (Centroid=null, latch cleared, slot reusable).
        /// </summary>
        public void EndCensus(float[] thresholdPerRank, int minPop)
        {
            EnsureAccum();

            // Bottom-up. At each rank L we first finalise L's own centroids/latch/members, then — because
            // the split test for rank L compares a rank-(L-1) CHILD against its FRESH rank-L PARENT — we run
            // the rank-(L-1) -> L split here (so the parent centroid is current, matching the original which
            // recomputed genus centroids BEFORE the genus-bud test). Pruning a rank trails one step behind so
            // its clades are still available to seed the rank above.
            RecomputeCentroids(Species, minPop);

            for (int L = Genus; L <= _topRank; L++)
            {
                BuildParentAccum(L);                 // derive rank-L accumulators from the (fresh) rank-(L-1) centroids
                RecomputeCentroids(L, minPop);       // finalise rank-L centroids/members for THIS window

                float splitThr = (thresholdPerRank != null && thresholdPerRank.Length > L)
                                 ? thresholdPerRank[L] : 0f;
                SplitChildrenInto(L, splitThr);      // established rank-(L-1) clades that diverged found new rank-L clades

                int prunedChild = Prune(L - 1);      // now safe to free extinct rank-(L-1) slots
                if (L - 1 == Species) SpeciesExtinctLastCensus = prunedChild;
            }
            Prune(_topRank);                          // free extinct top-rank (kingdom) slots
        }

        // Recompute every live clade's Centroid at rank L from its accumulators, set Members, and (species
        // rank only) latch Established. Vacant accumulator rows leave the clade with Members=0 -> pruned later.
        void RecomputeCentroids(int L, int minPop)
        {
            var clades = _ranks[L];
            var sums = _accSum[L];
            var cnts = _accCnt[L];
            for (int k = 0; k < clades.Count; k++)
            {
                var clade = clades[k];
                if (clade == null) continue;
                int n = (cnts != null && k < cnts.Length) ? cnts[k] : 0;
                clade.Members = n;
                if (n > 0)
                {
                    var acc = sums[k];
                    int vl = acc.Length;
                    var cen = new float[vl];
                    float inv = 1f / n;
                    for (int i = 0; i < vl; i++) cen[i] = acc[i] * inv;
                    clade.Centroid = cen;   // living mean replaces the prior centroid
                    // R1 one-way latch at the species rank: set when membership reaches minPop; NEVER unset here.
                    if (L == Species && n >= minPop) clade.Established = true;
                }
                // n == 0 clades keep their (now stale) centroid until Prune nulls the slot.
            }
        }

        // Split rank-(L-1) CHILDREN into rank L. For each ESTABLISHED child whose centroid has drifted past thr
        // from its (freshly recomputed) rank-L parent — or which has no live parent yet — found a new rank-L
        // clade seeded from the child and rebind. thr = thresholdPerRank[L].
        void SplitChildrenInto(int parentRank, float thr)
        {
            int childRank = parentRank - 1;
            var children = _ranks[childRank];
            for (int k = 0; k < children.Count; k++)
            {
                var child = children[k];
                if (child == null || child.Centroid == null) continue;
                if (!IsEstablished(child, childRank)) continue;   // only established lower clades drive higher splits

                int parentId = child.Parent;
                bool parentLive = parentId >= 0 && parentId < _ranks[parentRank].Count
                                  && _ranks[parentRank][parentId] != null
                                  && _ranks[parentRank][parentId].Centroid != null;

                if (parentLive && Cosine(child.Centroid, _ranks[parentRank][parentId].Centroid) >= thr)
                    continue;   // still within its parent: no split

                // Found a NEW parent clade seeded from this child's centroid.
                int newParent = FoundParent(parentRank, child);
                child.Parent = newParent;

                // When a SPECIES founds its own genus, re-derive its epithet against the new genus centroid
                // (matches the original genus-bud rename so the binomial stays descriptive of the new genus).
                if (childRank == Species && parentRank == Genus)
                {
                    var genus = _ranks[Genus][newParent];
                    child.Name = TaxonomyNames.SpeciesEpithet(child.Centroid, genus.Centroid, child.Serial);
                }
            }
        }

        // Mint a parent clade at parentRank seeded from a child clade's centroid; name it for that rank.
        // Genus (parentRank 1)        -> TaxonomyNames.Genus(centroid, serial)
        // Family..phylum (2..topRank-1)-> TaxonomyNames.HigherTaxon(level, typeChildName, serial)
        // Kingdom (topRank)            -> the fixed domain word.
        int FoundParent(int parentRank, Clade child)
        {
            int serial = _serial[parentRank]++;
            float[] centroid = (float[])child.Centroid.Clone();
            string name;
            if (parentRank == Genus)
                name = TaxonomyNames.Genus(centroid, serial);
            else if (parentRank == _topRank)               // kingdom (or whatever the configured top rank is)
                name = TaxonomyNames.Kingdom(_kingdomDomain);
            else
                name = TaxonomyNames.HigherTaxon(parentRank, child.Name, serial);   // level == rank index (2=family…5=phylum)
            return Mint(parentRank, centroid, name, -1, serial);
        }

        // Build rank-L accumulators from the live rank-(L-1) clades: each child contributes its centroid
        // weighted by its Members to its Parent's accumulator. Mathematically the mean of member creatures.
        void BuildParentAccum(int L)
        {
            ClearAccum(L);
            int childRank = L - 1;
            var children = _ranks[childRank];
            for (int k = 0; k < children.Count; k++)
            {
                var child = children[k];
                if (child == null || child.Centroid == null || child.Members <= 0) continue;
                int parentId = child.Parent;
                if (parentId < 0 || parentId >= _ranks[L].Count || _ranks[L][parentId] == null) continue;
                EnsureAccumRow(L, parentId);
                var acc = _accSum[L][parentId];
                if (acc == null) { acc = new float[child.Centroid.Length]; _accSum[L][parentId] = acc; }
                int len = Mathf.Min(acc.Length, child.Centroid.Length);
                int w = child.Members;
                for (int i = 0; i < len; i++) acc[i] += child.Centroid[i] * w;
                _accCnt[L][parentId] += w;
            }
        }

        // Null any extinct rank-L clade (no members), clearing its latch so the slot is fully reusable.
        // Membership is counted from CURRENT child links (for ranks above species) so a parent just founded by
        // a split this window — whose Members count is stale 0 — is kept, and a parent emptied by reassignment
        // this window is freed. The species rank uses its creature-based Members directly.
        int Prune(int L)
        {
            var clades = _ranks[L];

            if (L > Species)
            {
                // Recount live children pointing at each rank-L clade (matches the original link-scan prune),
                // and refresh Members so it reflects post-split links for the next window's BuildParentAccum.
                int childRank = L - 1;
                var children = _ranks[childRank];
                for (int k = 0; k < clades.Count; k++)
                    if (clades[k] != null) clades[k].Members = 0;
                for (int c = 0; c < children.Count; c++)
                {
                    var child = children[c];
                    if (child == null || child.Centroid == null) continue;
                    int pid = child.Parent;
                    if (pid >= 0 && pid < clades.Count && clades[pid] != null)
                        clades[pid].Members += child.Members;   // Members = total descendant creatures, so every rank's centroid is the creature-mean and a clade is "live" iff it holds creatures
                }
            }

            int pruned = 0;
            for (int k = 0; k < clades.Count; k++)
            {
                var clade = clades[k];
                if (clade == null || clade.Centroid == null) continue;
                if (clade.Members <= 0)
                {
                    clade.Centroid = null;
                    clade.Established = false;
                    clade.Parent = -1;
                    clade.Name = null;
                    pruned++;
                }
            }
            return pruned;
        }

        // ============================== Readers ==============================

        /// <summary>"Genus species" for a species clade; falls back to the bare species epithet / "incertae".</summary>
        public string BinomialOf(int speciesId)
        {
            var sp = CladeAt(Species, speciesId);
            string epithet = (sp != null && sp.Name != null) ? sp.Name : "incertae";
            string genus = GenusOf(speciesId);
            return genus != null ? genus + " " + epithet : epithet;
        }

        /// <summary>Just the generated genus word for a species clade, or null if unassigned.</summary>
        public string GenusOf(int speciesId)
        {
            var sp = CladeAt(Species, speciesId);
            if (sp == null || _topRank < Genus) return null;
            var g = CladeAt(Genus, sp.Parent);
            return g?.Name;
        }

        /// <summary>Just the species epithet for a species clade, or "incertae".</summary>
        public string SpeciesEpithetOf(int speciesId)
        {
            var sp = CladeAt(Species, speciesId);
            return (sp != null && sp.Name != null) ? sp.Name : "incertae";
        }

        /// <summary>Full lineage path "Kingdom > Phylum > … > Family > Genus species", walking the Parent chain up.</summary>
        public string PathOf(int speciesId)
        {
            var sp = CladeAt(Species, speciesId);
            if (sp == null) return "incertae";

            // Collect the ranks ABOVE genus (family .. top), child-first; the genus is folded into the final
            // binomial rather than printed as its own ">" segment.
            var above = new List<string>();
            int rank = Genus + 1, id = (CladeAt(Genus, sp.Parent)?.Parent ?? -1);
            while (rank <= _topRank && id >= 0)
            {
                var node = CladeAt(rank, id);
                if (node == null) break;
                above.Add(node.Name ?? "incertae");
                id = node.Parent;
                rank++;
            }
            var sb = new System.Text.StringBuilder();
            for (int i = above.Count - 1; i >= 0; i--) { sb.Append(above[i]); sb.Append(" > "); }
            sb.Append(BinomialOf(speciesId));   // "Genus species"
            return sb.ToString();
        }

        /// <summary>R1 latch state for a species clade.</summary>
        public bool EstablishedOf(int speciesId)
        {
            var sp = CladeAt(Species, speciesId);
            return sp != null && sp.Established;
        }

        /// <summary>
        /// READ-ONLY representative seam (for SpeciesSwimCache). The species clade's centroid (the
        /// genome-fingerprint mean), or null for a vacant/extinct slot. The returned array is the clade's
        /// OWN buffer — callers MUST treat it as read-only (Cosine/SwimEval only read it). OBSERVATIONAL:
        /// reading the centroid drives no selection/energy/movement/reproduction.
        /// </summary>
        public float[] CentroidOf(int speciesId)
        {
            var sp = CladeAt(Species, speciesId);
            return sp?.Centroid;
        }

        /// <summary>
        /// READ-ONLY: the stable monotone Serial naming-id of a species clade (survives slot reuse, so it
        /// is a safe per-species cache key), or -1 for a vacant/extinct slot. OBSERVATIONAL.
        /// </summary>
        public int SerialOf(int speciesId)
        {
            var sp = CladeAt(Species, speciesId);
            return sp != null ? sp.Serial : -1;
        }

        /// <summary>Live (non-vacant) clade count at a rank.</summary>
        public int LiveCount(int rank)
        {
            if (rank < 0 || rank > _topRank) return 0;
            int n = 0;
            var clades = _ranks[rank];
            for (int k = 0; k < clades.Count; k++)
                if (clades[k] != null && clades[k].Centroid != null) n++;
            return n;
        }

        /// <summary>Established (latched) clade count at a rank. At the species rank this is the headline count.</summary>
        public int EstablishedCount(int rank)
        {
            if (rank < 0 || rank > _topRank) return 0;
            int n = 0;
            var clades = _ranks[rank];
            for (int k = 0; k < clades.Count; k++)
            {
                var c = clades[k];
                if (c != null && c.Centroid != null && IsEstablished(c, rank)) n++;
            }
            return n;
        }

        /// <summary>Live but not-yet-established species (buds: 1..minPop-1 members, latch still false).</summary>
        public int IncipientSpeciesCount()
        {
            int n = 0;
            var sp = _ranks[Species];
            for (int k = 0; k < sp.Count; k++)
                if (sp[k] != null && sp[k].Centroid != null && !sp[k].Established) n++;
            return n;
        }

        // ============================== Internals ==============================

        // A clade "counts as established" at the species rank via its latch; higher ranks are established
        // when they contain >= 1 living member clade (Members tracks child-clade weight, > 0 once populated).
        static bool IsEstablished(Clade c, int rank)
            => rank == Species ? c.Established : (c.Centroid != null && c.Members > 0);

        Clade CladeAt(int rank, int id)
        {
            if (rank < 0 || rank > _topRank || id < 0) return null;
            var clades = _ranks[rank];
            if (id >= clades.Count) return null;
            var c = clades[id];
            return (c != null && c.Centroid != null) ? c : null;
        }

        // Mint a clade at a rank: reuse a vacant slot (Centroid==null) if one exists, else append. Returns its id.
        int Mint(int rank, float[] centroid, string name, int parent, int serial)
        {
            var clades = _ranks[rank];
            for (int k = 0; k < clades.Count; k++)
            {
                if (clades[k] == null)
                {
                    clades[k] = new Clade { Centroid = centroid, Name = name, Parent = parent, Established = false, Serial = serial, Members = 0 };
                    return k;
                }
                if (clades[k].Centroid == null)
                {
                    var slot = clades[k];
                    slot.Centroid = centroid; slot.Name = name; slot.Parent = parent;
                    slot.Established = false; slot.Serial = serial; slot.Members = 0;
                    return k;
                }
            }
            clades.Add(new Clade { Centroid = centroid, Name = name, Parent = parent, Established = false, Serial = serial, Members = 0 });
            return clades.Count - 1;
        }

        // Nearest live clade at a rank by cosine to v. -1 if none live.
        int Nearest(int rank, float[] v, out float bestSim)
        {
            bestSim = -1f;
            int best = -1;
            var clades = _ranks[rank];
            for (int k = 0; k < clades.Count; k++)
            {
                var c = clades[k];
                if (c == null || c.Centroid == null) continue;
                float s = Cosine(v, c.Centroid);
                if (s > bestSim) { bestSim = s; best = k; }
            }
            return best;
        }

        // --- accumulator lifecycle (alloc-light: kept and grown in place across windows) ---

        void EnsureAccum()
        {
            if (_accSum == null)
            {
                _accSum = new float[_topRank + 1][][];
                _accCnt = new int[_topRank + 1][];
                for (int L = 0; L <= _topRank; L++) { _accSum[L] = new float[0][]; _accCnt[L] = new int[0]; }
            }
        }

        void EnsureAccumRow(int rank, int id)
        {
            int need = _ranks[rank].Count;
            if (_accSum[rank].Length < need)
            {
                var ns = new float[need][];
                System.Array.Copy(_accSum[rank], ns, _accSum[rank].Length);
                _accSum[rank] = ns;
                var nc = new int[need];
                System.Array.Copy(_accCnt[rank], nc, _accCnt[rank].Length);
                _accCnt[rank] = nc;
            }
        }

        // Zero a rank's accumulators (counts to 0; keep allocated sum rows but clear them) and grow to fit the rank.
        void ClearAccum(int rank)
        {
            int need = _ranks[rank].Count;
            if (_accSum[rank].Length < need) EnsureAccumRow(rank, need - 1 >= 0 ? need - 1 : 0);
            var sums = _accSum[rank];
            var cnts = _accCnt[rank];
            for (int k = 0; k < cnts.Length; k++) cnts[k] = 0;
            for (int k = 0; k < sums.Length; k++)
                if (sums[k] != null) System.Array.Clear(sums[k], 0, sums[k].Length);
        }

        // Cosine similarity of two vectors (1 = identical direction). Returns 1 for a zero-length pair so a
        // degenerate founder never speciates away from itself. (Copied from OceanColony.Cosine.)
        static float Cosine(float[] a, float[] b)
        {
            float dot = 0f, na = 0f, nb = 0f;
            int len = Mathf.Min(a.Length, b.Length);
            for (int i = 0; i < len; i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
            float denom = Mathf.Sqrt(na * nb);
            return denom < 1e-9f ? 1f : dot / denom;
        }
    }
}
