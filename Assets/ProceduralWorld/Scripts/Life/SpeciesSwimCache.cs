using System.Collections.Generic;
using UnityEngine;   // ASSEMBLY-LIGHT: only Mathf is referenced from UnityEngine (Cosine sqrt/min).

namespace ProceduralWorld.Life
{
    // ============================================================================================
    // SpeciesSwimCache -- the eval -> data-tier "re-tether".
    //
    // Memoizes ONE SwimEval.Evaluate per SPECIES (O(species), not O(creatures)) by choosing a single
    // deterministic representative genome per species and storing its SwimPerf keyed by the species'
    // stable Clade.Serial. The later ramped phases (locomotion-cost, speed) and the predation
    // encounter-law all consume this same cache.
    //
    // INERT in Phase 0: Refresh() is driven at the existing census cadence, but the cached SwimPerf is
    // read by NOTHING that affects sim state, and SwimEval.Evaluate draws NO RNG and reads no Time.* /
    // wall-clock -> the seeded draw order is untouched and the [LIFE]/[CAP] census stays byte-identical.
    //
    // DETERMINISM (hard constraints, checkable by inspection):
    //   * No RNG, no Time.*, no wall-clock, no mutable STATIC state (the buffers are instance fields).
    //   * Representative = the live member whose genoVec is CLOSEST to its clade centroid by COSINE (the
    //     speciation metric, Taxonomy.cs:68), ties broken by SMALLEST e.id -> a unique choice that is
    //     INDEPENDENT of the pop scan order.
    //   * Rebuild-from-live-set: each Refresh builds a fresh back buffer from ONLY the live species, then
    //     swaps it to the front at ONE point, so an extinct species' Serial never persists (bounded; no
    //     count-signal eviction needed).
    //   * The eval loop iterates a Serial-SORTED list, never raw Dictionary order; no Dictionary iteration
    //     ever feeds arithmetic. (Each species' eval is independent, so order can't change a value -- the
    //     sort is belt-and-suspenders for the determinism rule.)
    //
    // Unity-LIGHT: lives behind the future data-assembly seam alongside SwimEval / SimUnits.
    // ============================================================================================
    internal sealed class SpeciesSwimCache
    {
        // One memoized species entry: the representative genome we LAST evaluated (reference identity -- a
        // creature's genome object is fixed for life) + its SwimPerf. Re-evaluate only when the
        // representative genome object actually changes for that Serial.
        struct Entry { public BodyGenome repGenome; public SwimPerf perf; }

        Dictionary<int, Entry> _front = new Dictionary<int, Entry>();   // Serial -> memoized entry (the readable cache)
        Dictionary<int, Entry> _back  = new Dictionary<int, Entry>();   // staging buffer, rebuilt fresh each Refresh

        // Per-refresh representative scan accumulator (reused across refreshes; cleared each call).
        struct RepPick { public float bestCos; public int bestId; public Ent rep; }
        readonly Dictionary<int, RepPick> _picks = new Dictionary<int, RepPick>();   // Serial -> winning pick this refresh
        readonly List<int> _order = new List<int>();                                  // Serials, sorted ascending for deterministic eval order

        /// Read the cached SwimPerf for a species by its Clade.Serial. False if not (yet) cached.
        public bool TryGetPerf(int serial, out SwimPerf perf)
        {
            if (_front.TryGetValue(serial, out var e)) { perf = e.perf; return true; }
            perf = default;
            return false;
        }

        /// Number of species currently cached (live species at the last Refresh).
        public int SpeciesCount => _front.Count;

        /// Rebuild the cache from the LIVE population. Pure (no RNG / no Time): deterministic representative
        /// per species (Cosine-nearest-centroid, smallest-id tie-break) + memoized SwimEval. Call at the
        /// census point AFTER EndCensus (so centroids are fresh). Phase 0: the result is INERT.
        public void Refresh(List<Ent> pop, Taxonomy tax)
        {
            _picks.Clear();
            _order.Clear();

            if (pop != null && tax != null)
            {
                // PASS 1 -- pick the deterministic representative of every live species (one scan over pop).
                for (int i = 0; i < pop.Count; i++)
                {
                    var e = pop[i];
                    if (e == null || e.genoVec == null) continue;
                    int plan = e.plan;
                    if (plan < 0) continue;
                    int serial = tax.SerialOf(plan);
                    if (serial < 0) continue;                       // plan points at a vacant/extinct slot -> skip
                    float[] centroid = tax.CentroidOf(plan);        // read-only; null only for a vacant slot
                    float cos = (centroid != null) ? Cosine(e.genoVec, centroid) : 0f;
                    if (!_picks.TryGetValue(serial, out var pick))
                    {
                        _picks[serial] = new RepPick { bestCos = cos, bestId = e.id, rep = e };
                        _order.Add(serial);
                    }
                    else if (cos > pick.bestCos || (cos == pick.bestCos && e.id < pick.bestId))
                    {
                        pick.bestCos = cos; pick.bestId = e.id; pick.rep = e;
                        _picks[serial] = pick;
                    }
                }

                _order.Sort();   // ascending Serial -> deterministic iteration (default int comparer; no closure alloc)

                // PASS 2 -- rebuild the back buffer from ONLY the live species; memoize the eval.
                _back.Clear();
                for (int k = 0; k < _order.Count; k++)
                {
                    int serial = _order[k];
                    var rep = _picks[serial].rep;
                    if (_front.TryGetValue(serial, out var prev) && ReferenceEquals(prev.repGenome, rep.genome))
                        _back[serial] = prev;   // same representative individual -> reuse the memoized SwimPerf (no re-eval)
                    else
                        _back[serial] = new Entry { repGenome = rep.genome, perf = SwimEval.Evaluate(rep.genome) };
                }
            }
            else
            {
                _back.Clear();
            }

            // ONE swap point: the fresh live-set buffer becomes the front; the old front is recycled as the
            // next back (cleared before reuse). Extinct Serials simply never entered _back -> no stale entries.
            var tmp = _front; _front = _back; _back = tmp;
        }

        // Cosine similarity (1 = identical direction). Matches Taxonomy.Cosine / OceanColony.Cosine EXACTLY,
        // including the zero-length guard (returns 1), so the representative metric is consistent with the
        // speciation metric that defined the centroids.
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
