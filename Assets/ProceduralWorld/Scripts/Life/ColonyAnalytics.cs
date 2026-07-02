using System.Collections.Generic;
using UnityEngine;
using ProceduralWorld;   // PlanktonField.BandStats (sibling namespace) for the plant-band reader

namespace ProceduralWorld.Life
{
    // The read-only window the analytics unit sees of the colony. Starts minimal (the birth-rate watch needs
    // population + the spike-watch dials); it grows as later phases move more observers in. This is also the
    // future agent-observation substrate (synthesis guard-rail §8.1): it exposes colony state for READING,
    // never for mutation.
    internal interface IColonyView
    {
        int PopCount { get; }
        float BirthRateInterval { get; }
        float BirthSpikeFactor { get; }
        float BirthSpikeFloor { get; }
        bool BirthRateLog { get; }
        float WorldDays { get; }
        bool AnalyticsWanted { get; }
        bool AlwaysScan { get; }   // SP1: force the 0.5s scan on even when F3 is closed (the alwaysScanAnalytics toggle)
        float LifeBucketSeconds { get; }

        // --- read-only Ent/census seam (SP2.4): zero-alloc cursor + taxonomy + plankton-census reads ---
        int EntCount { get; }
        EntView ViewAt(int i);
        string GenusOf(int plan);
        string SpeciesEpithetOf(int plan);
        bool   EstablishedOf(int plan);
        int     PlanktonBands { get; }
        int     PlanktonCells { get; }
        bool    PlanktonIsOcean(int ci);
        UnityEngine.Vector2 PlanktonCellCenter(int ci);
        float[] PlanktonStrainEffCopy(int ci, int band);
        float   PlanktonDensityAt(float x, float y, int band);

        // --- scan gateway seam (SP2.5): geometry + the 9 morph dials + the 7 sim death/birth totals
        // (kept sim-owned, read through here) + plan-keyed binomial + the plant-band reader ---
        float SeaY { get; }
        float MouthRef       { get; }
        float MouthCapMax    { get; }
        float EffBenefit     { get; }
        float SizeDefense    { get; }
        float NeutralDensity { get; }
        float BuoyancyForce  { get; }
        float MetabolicRate  { get; }
        float DriftSpeed     { get; }
        float SpeedCeil      { get; }
        int BornTotal      { get; }
        int DiedTotal      { get; }
        int StarvedTotal   { get; }
        int PredDiedTotal  { get; }
        int CrushDiedTotal { get; }
        int AgeDiedTotal   { get; }
        int LysisDiedTotal { get; }
        string BinomialOf(int plan);
        PlanktonField.BandStats[] PlanktonPerBand();
    }

    // The colony's observation / analytics unit: read-only computation over sim state, drawing NO simulation
    // rng and mutating no Ent -- so the [LIFE] census is unaffected. The sim emits signals into it
    // (RecordBirth) rather than the analytics reaching into the sim. First slice: the birth-rate watch. Moved
    // out of OceanColony 2026-06-27 (A0 -- the analytics decoupling; sibling of ColonyAvatars/Warper/ColonyInspector).
    internal class ColonyAnalytics
    {
        readonly IColonyView _view;
        public ColonyAnalytics(IColonyView view) { _view = view; }

        // --- Birth-rate watch (per-interval births by child trophy + sudden-spike alarm) ---
        int _bornPhotoI, _bornChemoI, _bornDetrI;
        float _birthRateTimer, _prevBirthRate;

        // births/sec by child guild, sampled each interval. -1f sentinel until the first sample.
        // OBSERVATION-ONLY: never read by selection.
        public float BirthRatePhotic { get; private set; } = -1f;
        public float BirthRateVent   { get; private set; } = -1f;
        public float BirthRateSnow   { get; private set; } = -1f;

        // Sim signal: called once per birth from Reproduce, keyed by the child's trophy (0 photo / 1 chemo / 2 detritus).
        public void RecordBirth(int childTrophy)
        {
            if (childTrophy == 1) _bornChemoI++; else if (childTrophy == 2) _bornDetrI++; else _bornPhotoI++;
        }

        // Each interval, report births/sec (overall + by child energy base) and WARN on a sudden spike
        // (>= birthSpikeFactor x the previous interval, above birthSpikeFloor). Cheap: plain counters, one log/s.
        public void SampleBirthRate(float dt)
        {
            _birthRateTimer += dt;
            if (_birthRateTimer < _view.BirthRateInterval) return;
            float secs = _birthRateTimer; _birthRateTimer = 0f;
            float rate = (_bornPhotoI + _bornChemoI + _bornDetrI) / secs;
            float ph = _bornPhotoI / secs, ve = _bornChemoI / secs, sn = _bornDetrI / secs;
            BirthRatePhotic = ph; BirthRateVent = ve; BirthRateSnow = sn;   // expose for the analytics chart (OBSERVATION-ONLY)
            if (_view.BirthRateLog) Debug.Log($"[BIRTHS] {rate:F0}/s  photic {ph:F0} vent {ve:F0} snow {sn:F0}  | pop {_view.PopCount}");
            if (_prevBirthRate >= 1f && rate >= _view.BirthSpikeFloor && rate >= _prevBirthRate * _view.BirthSpikeFactor)
            {
                string g = (_bornDetrI >= _bornPhotoI && _bornDetrI >= _bornChemoI) ? "snow-eaters" : (_bornChemoI >= _bornPhotoI ? "rifters" : "drifters");
                Debug.LogWarning($"[BIRTHSPIKE] {rate:F0}/s (x{rate / Mathf.Max(_prevBirthRate, 1f):F1} jump) driven by {g} | photic {ph:F0}/s vent {ve:F0}/s snow {sn:F0}/s | pop {_view.PopCount}");
            }
            _prevBirthRate = rate;
            _bornPhotoI = _bornChemoI = _bornDetrI = 0;
        }

        // --- ring-buffer event log (relocated from OceanColony SP2.2; observation-only, AnalyticsWanted-gated;
        // read only by AnalyticsScreen via LogAt/LogCount -- never by the sim/selection) ---
        public const int LogCap = 400;
        readonly LogEntry[] _logBuf = new LogEntry[LogCap]; int _logHead, _logCount;
        public int LogCount => _logCount;
        // LogAt(0)=oldest .. LogAt(LogCount-1)=newest
        public LogEntry LogAt(int i) { int k = (_logHead - _logCount + i + LogCap * 2) % LogCap; return _logBuf[k]; }
        public void EmitLog(LogKind kind, int sev, string msg, int linkId = -1)
        {
            float day = _view.WorldDays;
            string col = LogColor(kind, sev);
            var le = new LogEntry { t = Time.time, day = day, kind = kind, sev = sev, linkId = linkId,
                disp = $"<color=#67727f>day {day:F1}</color>  <color=#{col}>{kind.ToString().ToUpper()}</color>  {msg}" };
            _logBuf[_logHead] = le; _logHead = (_logHead + 1) % LogCap; if (_logCount < LogCap) _logCount++;
        }
        static string LogColor(LogKind k, int sev) => k switch {
            LogKind.Crash or LogKind.Extinct => "ff8080", LogKind.Bloom or LogKind.Emerge => "8cffa6",
            LogKind.Record => "9fe0ff", LogKind.Milestone => "ffd966", LogKind.Death => "ff9e4d", _ => "cdd6e0" };

        // Emit: legacy event-stream writer + shim that routes into the ring buffer (M4 single-writer).
        readonly List<GEvent> _events = new List<GEvent>();
        public void Emit(string msg, int cat)
        {
            _events.Add(new GEvent { t = Time.time, msg = msg, cat = cat }); if (_events.Count > 120) _events.RemoveAt(0);
            if (!_view.AnalyticsWanted) return;
            LogKind k = cat == 1 ? LogKind.Bloom : cat == 2 ? LogKind.Death : cat == 3 ? LogKind.Crash : LogKind.Info;
            EmitLog(k, cat, msg);
        }

        // --- lifespan histogram (relocated from OceanColony SP2.3; observation-only, fed by RecordDeath
        // signal from the death hot path; never read by selection) ---
        double _lifeSum; int _lifeCount;
        readonly List<int[]> _lifeHist = new List<int[]>();   // _lifeHist[b] is int[5] by cause (0=starve/1=hunted/2=pressure/3=age/4=lysis); bucket b covers [b*W,(b+1)*W) s
        public void RecordDeath(int cause, float age)
        {
            _lifeSum += age; _lifeCount++;
            int b = age > 0f ? (int)(age / _view.LifeBucketSeconds) : 0;
            while (_lifeHist.Count <= b) _lifeHist.Add(new int[5]);
            _lifeHist[b][Mathf.Clamp(cause, 0, 4)]++;
        }
        public float AvgLifespan => _lifeCount > 0 ? (float)(_lifeSum / _lifeCount) : 0f;
        public IReadOnlyList<int[]> LifeHistogram => _lifeHist;

        // --- trophic-mobility (relocated SP2.6; observation-only, byte-neutral; TrophyEpoch bumps unconditionally) ---
        readonly int[,] trophTrans = new int[3, 3];   // [row=parent c.troph, col=child ct] this 8s window
        public TrophyStats Trophy;
        public int TrophyEpoch { get; private set; }
        public void RecordTrophTransition(int parent, int child) { trophTrans[parent, child]++; }
        public void PublishTrophy(int dietPhoto, int dietChemo, int dietSnow, int traitPhoto, int traitChemo, int traitSnow,
                                  int inTransit, float fPho, float fDeep, float fChm, float fSno, float fHnt, float fBac, float meanMix)
        {
            int t00 = trophTrans[0,0], t01 = trophTrans[0,1], t02 = trophTrans[0,2];
            int t10 = trophTrans[1,0], t11 = trophTrans[1,1], t12 = trophTrans[1,2];
            int t20 = trophTrans[2,0], t21 = trophTrans[2,1], t22 = trophTrans[2,2];
            int births = t00+t01+t02+t10+t11+t12+t20+t21+t22;
            int offDiag = t01+t02+t10+t12+t20+t21;
            float offPct = births > 0 ? offDiag * 100f / births : 0f;
            if (Trophy.trans == null) Trophy.trans = new int[9];
            Trophy.dietPhoto = dietPhoto; Trophy.dietChemo = dietChemo; Trophy.dietSnow = dietSnow;
            Trophy.traitPhoto = traitPhoto; Trophy.traitChemo = traitChemo; Trophy.traitSnow = traitSnow;
            Trophy.inTransit = inTransit;
            Trophy.mixPhoto = fPho; Trophy.mixDeep = fDeep; Trophy.mixChemo = fChm; Trophy.mixSnow = fSno; Trophy.mixHunt = fHnt; Trophy.mixBacteria = fBac;
            Trophy.purity = 1f - meanMix;
            Trophy.trans[0] = t00; Trophy.trans[1] = t01; Trophy.trans[2] = t02;
            Trophy.trans[3] = t10; Trophy.trans[4] = t11; Trophy.trans[5] = t12;
            Trophy.trans[6] = t20; Trophy.trans[7] = t21; Trophy.trans[8] = t22;
            Trophy.switches = offDiag; Trophy.births = births;
            TrophyEpoch++;
            UnityEngine.Debug.Log($"[TROPHY] diet D{dietPhoto} R{dietChemo} S{dietSnow} (trait D{traitPhoto} R{traitChemo} S{traitSnow}) inTransit {inTransit} | mix photo{fPho:F2} deep{fDeep:F2} bac{fBac:F2} vent{fChm:F2} snow{fSno:F2} hunt{fHnt:F2} | mixIdx {meanMix:F2} | trans P->[p{t00} c{t01} d{t02}] C->[p{t10} c{t11} d{t12}] D->[p{t20} c{t21} d{t22}] | switches {offDiag} ({offPct:F0}% of births)");
            System.Array.Clear(trophTrans, 0, trophTrans.Length);
        }

        // A live census grouped by Linnaean name -- the radiation as it stands, sorted by abundance. Moved out
        // of OceanColony 2026-06-29 (SP2.4); reads Ents + taxonomy through the read-only seam (_view). Pure
        // read: no RNG, no Ent mutation, accumulation order/field order/sort preserved -> byte-identical [LIFE]
        // census. Species identity = the emergent species clade (plan); genus + epithet + establishment latch
        // come from the taxonomy ladder (via the seam).
        public List<Species> Census()
        {
            var map = new Dictionary<string, Species>();
            for (int i = 0; i < _view.EntCount; i++)
            {
                var v = _view.ViewAt(i);
                // Resolve emergent genus name from the taxonomy; fall back to the Narrative.Name genus token for
                // creatures whose genus is not yet assigned (very early / -1 plan).
                string genus = _view.GenusOf(v.Plan);
                if (genus == null)
                {
                    string twoArg = Narrative.Name(v.EffArray, v.Carnivory);
                    int sp2 = twoArg.IndexOf(' ');
                    genus = sp2 > 0 ? twoArg.Substring(0, sp2) : twoArg;
                }
                // Species key = genus × species clade id (plan code).
                string key = genus + "\x00" + v.Plan;
                if (!map.TryGetValue(key, out var s))
                {
                    s = new Species {
                        genus       = genus,
                        species     = _view.SpeciesEpithetOf(v.Plan),
                        established = _view.EstablishedOf(v.Plan),   // R1 one-way latch
                        vent = v.Vent, desc = Narrative.Describe(v.EffArray, v.Vent), avgEff = new float[TraitSchema.F_Count],
                        plan = v.Plan   // species clade id — unbounded index
                    };
                    map[key] = s;
                }
                s.count++;
                s.avgMass += v.Mass; s.avgEnergy += v.Energy; s.avgDensity += v.Density; s.avgSpeed += v.Speed; s.avgGen += v.Gen; s.avgCarn += v.Carnivory;
                s.avgFineness += v.Fineness; s.avgPropArea += v.PropArea; s.avgAsymmetry += v.Asymmetry; s.avgSwimProxy += v.SwimProxy;
                s.avgMouth += v.Mouth; s.avgBulk += v.Bulk; s.avgArea += v.Area; s.avgParts += v.Parts; s.avgAge += Time.time - v.BornTime;
                for (int k = 0; k < TraitSchema.F_Count; k++) s.avgEff[k] += v.Eff[k];
            }
            var list = new List<Species>(map.Values);
            foreach (var s in list)
            {
                float n = Mathf.Max(1, s.count);
                s.avgMass /= n; s.avgEnergy /= n; s.avgDensity /= n; s.avgSpeed /= n; s.avgGen /= n; s.avgCarn /= n;
                s.avgFineness /= n; s.avgPropArea /= n; s.avgAsymmetry /= n; s.avgSwimProxy /= n;
                s.avgMouth /= n; s.avgBulk /= n; s.avgArea /= n; s.avgParts /= n; s.avgAge /= n;
                for (int k = 0; k < TraitSchema.F_Count; k++) s.avgEff[k] /= n;
            }
            list.Sort((a, b) => b.count - a.count);
            return list;
        }

        // The plant radiation: sparse-sample the strain grid and group by Linnaean name (cheap; HUD-timer
        // called). Moved out of OceanColony 2026-06-29 (SP2.4); reads the plankton field through the read-only
        // seam (_view.PlanktonX). Pure read, same loop/accumulation order/sort -> byte-identical [PLANT] census.
        public List<PlantSpecies> PlantCensus()
        {
            var map = new Dictionary<string, PlantSpecies>();
            if (_view.PlanktonCells == 0) return new List<PlantSpecies>();   // mirrors the old plankton == null guard
            int bands = _view.PlanktonBands;
            // Per-genus dominant-band tracking: biomass summed per band, and the richest cell seen in each band.
            var bandBio  = new Dictionary<string, float[]>();   // name -> biomass per band
            var bandCell = new Dictionary<string, int[]>();      // name -> richest cell index per band
            var bandBest = new Dictionary<string, float[]>();    // name -> richest cell biomass per band
            int cells = _view.PlanktonCells, step = Mathf.Max(1, cells / 512), total = 0;
            for (int ci = 0; ci < cells; ci += step)
            {
                if (!_view.PlanktonIsOcean(ci)) continue;   // only count sea cells -> census %s are meaningful + warp lands in water
                Vector2 cc = _view.PlanktonCellCenter(ci);   // round-trips to ci; lets us read biomass per (ci, band) via the public API
                for (int band = 0; band < bands; band++)
                {
                    var e = _view.PlanktonStrainEffCopy(ci, band);
                    string nm = Narrative.NamePlant(e);
                    if (!map.TryGetValue(nm, out var ps))
                    {
                        ps = new PlantSpecies { name = nm, avgEff = new float[e.Length], cell = ci, band = band };
                        map[nm] = ps;
                        bandBio[nm]  = new float[bands];
                        bandCell[nm] = new int[bands];
                        bandBest[nm] = new float[bands];
                    }
                    ps.count++;
                    for (int k = 0; k < e.Length; k++) ps.avgEff[k] += e[k];
                    float bm = _view.PlanktonDensityAt(cc.x, cc.y, band);   // standing biomass of this strain at (ci, band)
                    var bb = bandBio[nm]; bb[band] += bm;
                    var bcBest = bandBest[nm];
                    if (bm > bcBest[band]) { bcBest[band] = bm; bandCell[nm][band] = ci; }
                    total++;
                }
            }
            var list = new List<PlantSpecies>(map.Values);
            foreach (var ps in list)
            {
                float c = Mathf.Max(1, ps.count); for (int k = 0; k < ps.avgEff.Length; k++) ps.avgEff[k] /= c;
                ps.frac = total > 0 ? (float)ps.count / total : 0f;
                // Dominant depth: the ARGMAX-biomass band for this genus (not the first band encountered).
                var bb = bandBio[ps.name]; int dom = 0; float domV = bb[0];
                for (int band = 1; band < bands; band++) if (bb[band] > domV) { domV = bb[band]; dom = band; }
                ps.band = dom;
                ps.cell = bandCell[ps.name][dom];   // warp to the richest cell at the dominant band (stays in-water + on-theme)
            }
            list.Sort((a, b2) => b2.frac.CompareTo(a.frac));
            return list;
        }

        // ============================ SP2.5: the analytics scan gateway ============================
        // The 0.5s census pipeline + records + morph map + event detectors, moved out of OceanColony
        // 2026-06-29. Reads the sim through the read-only _view/EntView seam; draws NO sim RNG and mutates
        // no Ent, so the [LIFE] census stays byte-identical. The single O(N) Ent pass is preserved WHOLE
        // (one traversal, one accumulation order) -- the byte-identity contract (M6).

        // scan-owned delta baselines: -1 sentinels so the FIRST scan fires no false bloom/crash/extinct
        // (the prevPop>=0 / prevD>0 / prevR>0 gates). DO NOT zero-init.
        int prevD = -1, prevR = -1, prevPop = -1;
        HashSet<string> knownGenera;   // genus emergence/extinction tracking (M4 single-writer)
        readonly HashSet<int> _genMilestonesHit = new HashSet<int>();  // which gen-N milestones have been announced

        // Analytics epoch clock (M5). Bumped once per 0.5s scan edge in Tick (statement AFTER Scan).
        public int AnalyticsEpoch { get; private set; }
        float _analyticsTimer;

        // --- Outliers: current-population extremes, one per OutDim. eff buffers pooled once at init. ---
        EntSnap[] _outliers;
        public EntSnap[] Outliers => _outliers;
        void EnsureOutliers()
        {
            if (_outliers != null) return;
            _outliers = new EntSnap[7];
            for (int k = 0; k < 7; k++)
                _outliers[k].eff = new float[TraitSchema.F_Count];   // pool once; SnapInto copies in place
        }

        // --- Notables: persistent all-time records. NotableEpoch bumps only when a record changes. ---
        NotableRec[] _notables;
        public NotableRec[] Notables => _notables;
        public int NotableEpoch { get; private set; }
        void EnsureNotables()
        {
            if (_notables != null) return;
            _notables = new NotableRec[9];
            for (int k = 0; k < 9; k++)
                _notables[k].snap.eff = new float[TraitSchema.F_Count];   // pool once; SnapInto copies in place
        }

        // FIX 7: MostFecund tiebreak -- equal births resolved by higher generation, then older age.
        bool FecundBeats(in EntView a, in EntView b)
        {
            if (a.Gen != b.Gen) return a.Gen > b.Gen;
            return (Time.time - a.BornTime) > (Time.time - b.BornTime);   // older (earlier bornTime) wins
        }
        // Same tiebreak against a stored EntSnap record (gen then age; older bornTime wins).
        bool FecundBeatsSnap(in EntView a, EntSnap rec)
        {
            if (a.Gen != rec.gen) return a.Gen > rec.gen;
            return a.BornTime < rec.bornTime;   // earlier birth -> older -> wins
        }

        // Check living candidates (tracked by index) against stored Notable records; snap + EmitLog on a beat.
        // Indices 0..6 map to Oldest..ApexHunter; 7=FirstOfGenus, 8=FirstPredator are event-driven (skipped here).
        void CheckAndSnapNotables(int[] best, float[] bestVal)
        {
            for (int k = 0; k <= 6; k++)
            {
                if (best[k] < 0) continue;
                var c = _view.ViewAt(best[k]);
                if (bestVal[k] > _notables[k].score) { /* strict improvement: snap */ }
                else if (k == (int)Notable.MostFecund && bestVal[k] == _notables[k].score &&
                         c.Id != _notables[k].snap.id && FecundBeatsSnap(c, _notables[k].snap))
                { /* FIX 7: equal births but candidate wins on gen-then-age tiebreak: snap */ }
                else continue;   // no improvement (or same record holder)

                _notables[k].score      = bestVal[k];
                _notables[k].recordedAt = Time.time;
                SnapInto(ref _notables[k].snap, c);
                string why = BuildNotableWhy((Notable)k, c, bestVal[k]);
                _notables[k].why = why;
                NotableEpoch++;
                EmitLog(LogKind.Record, 2, why, linkId: c.Id);
            }
        }

        // Build the human-readable RECORD line for a Notable dimension.
        string BuildNotableWhy(Notable dim, in EntView c, float score)
        {
            string nm = _notables[(int)dim].snap.name;   // name already written by SnapInto above
            return dim switch {
                Notable.Oldest      => $"new oldest: {nm}  age {score:F1}s  gen {c.Gen}",
                Notable.Fastest     => $"new fastest: {nm}  swimProxy {score:F2}  mass {c.Mass:F2}",
                Notable.Biggest     => $"new biggest: {nm}  mass {score:F2}  bulk {c.Bulk:F2}",
                Notable.MostArmored => $"new most armored: {nm}  bulk {score:F2}  mass {c.Mass:F2}",
                Notable.MostFecund  => $"new most fecund: {nm}  births {(int)score} (coarse count)  gen {c.Gen}",
                Notable.Deepest     => $"new deepest: {nm}  depth {score:F0}m  vent {c.Vent}",
                Notable.ApexHunter  => $"new apex hunter: {nm}  carnivory {score:F2}  mass {c.Mass:F2}",
                Notable.FirstOfGenus   => $"first of genus: {nm}",
                Notable.FirstPredator  => $"first predator: {nm}  carnivory {score:F2}",
                _ => $"record: {nm}  score {score:F2}"
            };
        }

        // Copy creature scalars + eff into an existing EntSnap slot (no allocation on steady state).
        // Rebuilds name only when the creature's identity changes (id differs).
        void SnapInto(ref EntSnap dst, in EntView c)
        {
            dst.parts      = c.Parts;
            dst.gen        = c.Gen;
            dst.births     = c.Births;
            dst.alive      = true;
            dst.vent       = c.Vent;
            dst.pos        = c.Pos;
            dst.energy     = c.Energy;
            dst.mass       = c.Mass;
            dst.area       = c.Area;
            dst.carnivory  = c.Carnivory;
            dst.density    = c.Density;
            dst.mouth      = c.Mouth;
            dst.bulk       = c.Bulk;
            dst.fineness   = c.Fineness;
            dst.girth      = c.Girth;
            dst.propArea   = c.PropArea;
            dst.asymmetry  = c.Asymmetry;
            dst.compactness = c.Compactness;
            dst.swimProxy  = c.SwimProxy;
            dst.agility    = c.Agility;
            dst.bornTime   = c.BornTime;   // FIX 2: capture birth time so age can be computed at display time
            if (dst.eff != null && c.EffArray != null)
                System.Array.Copy(c.EffArray, dst.eff, TraitSchema.F_Count);
            // rebuild name only on identity change (avoid per-sample name allocation)
            if (dst.id != c.Id)
            {
                dst.name = FullNameOf(c);
                dst.id   = c.Id;
            }
        }

        // Binomial naming for a viewed creature (FIX 6, option A): the emergent "Genus species" when the
        // genus is assigned, else the Narrative.Name fallback -- matching OceanColony.FullNameOf(Ent) exactly.
        string FullNameOf(in EntView v) =>
            _view.GenusOf(v.Plan) != null ? _view.BinomialOf(v.Plan) : Narrative.Name(v.EffArray, v.Carnivory);

        // --- Death id queue: the death hot path signals an int (O(1), gated); DrainNotableDeaths flips
        // alive flags on the sample edge. Cap at DeathQCap; overflow is caught by WarpToId's false return (M1). ---
        readonly List<int> _notableDeaths = new List<int>();
        const int DeathQCap = 4096;
        public void RecordNotableDeath(int id)
        {
            if (_view.AnalyticsWanted && _notableDeaths.Count < DeathQCap) _notableDeaths.Add(id);
        }
        // Called at the TOP of Scan (before re-evaluating records). O(deaths×9) once/sample.
        void DrainNotableDeaths()
        {
            if (_notables == null) { _notableDeaths.Clear(); return; }
            for (int di = 0; di < _notableDeaths.Count; di++)
            {
                int deadId = _notableDeaths[di];
                for (int k = 0; k < 9; k++)
                {
                    if (_notables[k].snap.id == deadId)
                        _notables[k].snap.alive = false;
                }
            }
            _notableDeaths.Clear();
        }

        // --- the 0.5s census snapshot + caches (read by AnalyticsScreen via OceanColony pass-throughs) ---
        Snapshot _snap;
        public Snapshot Snap => _snap;
        public List<Species> CensusCached { get; private set; }
        public List<PlantSpecies> PlantCensusCached { get; private set; }
        public PlanktonField.BandStats[] PlantBands { get; private set; }
        public float[] CapRatios { get; private set; } = { -1f, -1f, -1f };

        // Last-sample totals for computing per-0.5s deltas (single clock, M5).
        int _lastBornSnap, _lastDiedSnap, _lastStarvedSnap, _lastPredSnap, _lastCrushSnap, _lastAgeSnap, _lastLysisSnap;

        MorphLink[] _morphFunction = new MorphLink[6];
        public MorphLink[] MorphFunction => _morphFunction;

        // Single sample clock (M5): 0.5s timer, gated by AnalyticsWanted. Calls Scan (one O(N) pass) then
        // bumps AnalyticsEpoch so the screen reacts. Called from OceanColony.FixedUpdate AFTER FarTick (the
        // scan reads intake/burn + death totals written by FarTick this same tick) and BEFORE the 8s Log().
        public void Tick(float dt)
        {
            if (!_view.AnalyticsWanted && !_view.AlwaysScan) return;   // SP1: alwaysScanAnalytics forces the scan on (F3 closed)
            _analyticsTimer += dt;
            if (_analyticsTimer < 0.5f) return;
            _analyticsTimer = 0f;
            Scan();
            AnalyticsEpoch++;
        }

        // ONE manual O(N) pass over the Ent registry (via _view) -- zero LINQ, zero closures (design §8, M6).
        // Accumulates 4 guild MorphAggs + avgEff sums; divides once at the end. Also refreshes Outliers[7]
        // and Notables[9]. Ref-struct winners can't be stored, so the argmax tracks the best INDEX (pop is
        // not mutated mid-scan, so re-viewing by index yields the same element -> byte-identical).
        void Scan()
        {
            // Phase 4.3: drain the notable-death queue FIRST (before re-evaluating records)
            DrainNotableDeaths();

            int n = _view.EntCount;
            // ensure avgEff buffer is allocated
            if (_snap.avgEff == null || _snap.avgEff.Length != TraitSchema.F_Count)
                _snap.avgEff = new float[TraitSchema.F_Count];
            // ensure guild array is allocated
            if (_snap.guild == null || _snap.guild.Length != 4)
                _snap.guild = new MorphAgg[4];

            // ensure Outliers slots are pooled
            EnsureOutliers();
            // ensure Notables slots are pooled
            EnsureNotables();

            // zero the aggregators
            System.Array.Clear(_snap.avgEff, 0, TraitSchema.F_Count);
            for (int g = 0; g < 4; g++) _snap.guild[g] = default;

            // counts
            int popCount = 0, driftCount = 0, riftCount = 0, detrCount = 0;

            // [CAP] intake/burn accumulators (CapRatios, same math as the Log() [CAP] line)
            float dIntake = 0f, dBurn = 0f, rIntake = 0f, rBurn = 0f, snIntake = 0f, snBurn = 0f;

            // Outlier tracking: best Ent INDEX per OutDim (index matches OutDim enum)
            // 0=Speed, 1=Mass, 2=Bulk, 3=Mouth, 4=Lifespan, 5=Generation, 6=Carnivory
            int[]   bestOutIdx = new int[7];
            float[] bestOutVal = new float[7];
            for (int k = 0; k < 7; k++) { bestOutIdx[k] = -1; bestOutVal[k] = float.MinValue; }

            // Notable tracking: best living candidate INDEX per Notable dim (0..6 only; 7/8 event-driven)
            // 0=Oldest, 1=Fastest, 2=Biggest, 3=MostArmored, 4=MostFecund, 5=Deepest, 6=ApexHunter
            int[]   bestNotIdx = new int[9];
            float[] bestNotVal = new float[9];
            for (int k = 0; k < 9; k++) { bestNotIdx[k] = -1; bestNotVal[k] = float.MinValue; }

            float seaY = _view.SeaY;

            // ONE loop, manual, no LINQ/closures
            for (int i = 0; i < n; i++)
            {
                var c = _view.ViewAt(i);
                int troph = TraitSchema.TrophyOf(c.EffArray);   // 0=photo, 1=chemo, 2=detritus
                float invest = TraitSchema.InvestSum(c.EffArray);

                // --- Outlier argmax per dimension ---
                float cSpeed = c.SwimProxy;
                if (cSpeed       > bestOutVal[0]) { bestOutVal[0] = cSpeed;      bestOutIdx[0] = i; }
                if (c.Mass       > bestOutVal[1]) { bestOutVal[1] = c.Mass;      bestOutIdx[1] = i; }
                if (c.Bulk       > bestOutVal[2]) { bestOutVal[2] = c.Bulk;      bestOutIdx[2] = i; }
                if (c.Mouth      > bestOutVal[3]) { bestOutVal[3] = c.Mouth;     bestOutIdx[3] = i; }
                float cAge = Time.time - c.BornTime;
                if (cAge         > bestOutVal[4]) { bestOutVal[4] = cAge;        bestOutIdx[4] = i; }
                if (c.Gen        > bestOutVal[5]) { bestOutVal[5] = c.Gen;       bestOutIdx[5] = i; }
                if (c.Carnivory  > bestOutVal[6]) { bestOutVal[6] = c.Carnivory; bestOutIdx[6] = i; }

                // --- Notable argmax per dimension (living candidates 0..6) ---
                if (cAge         > bestNotVal[0]) { bestNotVal[0] = cAge;        bestNotIdx[0] = i; }  // Oldest
                if (cSpeed       > bestNotVal[1]) { bestNotVal[1] = cSpeed;      bestNotIdx[1] = i; }  // Fastest
                if (c.Mass       > bestNotVal[2]) { bestNotVal[2] = c.Mass;      bestNotIdx[2] = i; }  // Biggest
                if (c.Bulk       > bestNotVal[3]) { bestNotVal[3] = c.Bulk;      bestNotIdx[3] = i; }  // MostArmored
                // MostFecund (coarse births count, C3) with tiebreak: births, then higher gen, then older age
                if (c.Births > bestNotVal[4] ||
                    (c.Births == bestNotVal[4] && bestNotIdx[4] >= 0 && FecundBeats(c, _view.ViewAt(bestNotIdx[4]))))
                { bestNotVal[4] = c.Births; bestNotIdx[4] = i; }
                float cDepth = seaY - c.Pos.y;
                if (cDepth       > bestNotVal[5]) { bestNotVal[5] = cDepth;      bestNotIdx[5] = i; }  // Deepest
                if (c.Carnivory  > bestNotVal[6]) { bestNotVal[6] = c.Carnivory; bestNotIdx[6] = i; }  // ApexHunter

                // overall guild [0]
                ref var all = ref _snap.guild[0];
                all.count++;
                all.sumMass      += c.Mass;
                all.sumBulk      += c.Bulk;
                all.sumMouth     += c.Mouth;
                all.sumArea      += c.Area;
                all.sumParts     += c.Parts;
                all.sumEnergy    += c.Energy;
                all.sumCarnivory += c.Carnivory;
                all.sumFineness  += c.Fineness;
                all.sumPropArea  += c.PropArea;
                all.sumAsymmetry += c.Asymmetry;
                all.sumSwimProxy += c.SwimProxy;
                all.sumDensity   += c.Density;
                all.sumInvest    += invest;

                // avgEff sum (all guilds)
                for (int fi = 0; fi < TraitSchema.F_Count; fi++) _snap.avgEff[fi] += c.Eff[fi];

                // per-guild accumulators [1]=drift [2]=rift [3]=detritivore
                int gi = troph == 0 ? 1 : troph == 1 ? 2 : 3;
                ref var guild = ref _snap.guild[gi];
                guild.count++;
                guild.sumMass      += c.Mass;
                guild.sumBulk      += c.Bulk;
                guild.sumMouth     += c.Mouth;
                guild.sumArea      += c.Area;
                guild.sumParts     += c.Parts;
                guild.sumEnergy    += c.Energy;
                guild.sumCarnivory += c.Carnivory;
                guild.sumFineness  += c.Fineness;
                guild.sumPropArea  += c.PropArea;
                guild.sumAsymmetry += c.Asymmetry;
                guild.sumSwimProxy += c.SwimProxy;
                guild.sumDensity   += c.Density;
                guild.sumInvest    += invest;

                popCount++;
                if (troph == 0) { driftCount++; dIntake += c.IntakeThisTick; dBurn += c.BurnThisTick; }
                else if (troph == 1) { riftCount++; rIntake += c.IntakeThisTick; rBurn += c.BurnThisTick; }
                else { detrCount++; snIntake += c.IntakeThisTick; snBurn += c.BurnThisTick; }
            }

            // CapRatios: per-guild intake/metabolism ratios (area-1 validation, ~1.0 at equilibrium)
            if (CapRatios == null || CapRatios.Length != 3) CapRatios = new float[3];
            CapRatios[0] = driftCount > 0 ? dIntake / Mathf.Max(dBurn, 1e-4f) : -1f;
            CapRatios[1] = riftCount  > 0 ? rIntake / Mathf.Max(rBurn,  1e-4f) : -1f;
            CapRatios[2] = detrCount  > 0 ? snIntake / Mathf.Max(snBurn, 1e-4f) : -1f;

            // --- Snap Outliers into pooled slots (SnapInto copies in place, no Clone) ---
            for (int k = 0; k < 7; k++)
                if (bestOutIdx[k] >= 0) SnapInto(ref _outliers[k], _view.ViewAt(bestOutIdx[k]));

            // --- Compare Notable candidates to stored records; snap + EmitLog on a beat ---
            CheckAndSnapNotables(bestNotIdx, bestNotVal);

            // divide avgEff once (ratio-of-averages, M6)
            if (popCount > 0)
                for (int fi = 0; fi < TraitSchema.F_Count; fi++) _snap.avgEff[fi] /= popCount;

            // counts
            _snap.pop         = popCount;
            _snap.drifters    = driftCount;
            _snap.rifters     = riftCount;
            _snap.detritivores = detrCount;

            // per-0.5s deltas on the single colony clock (M5) -- the 7 totals stay sim-owned, read via _view
            _snap.bornDelta      = Mathf.Max(0, _view.BornTotal      - _lastBornSnap);
            _snap.diedDelta      = Mathf.Max(0, _view.DiedTotal      - _lastDiedSnap);
            _snap.starvedDelta   = Mathf.Max(0, _view.StarvedTotal   - _lastStarvedSnap);
            _snap.predDiedDelta  = Mathf.Max(0, _view.PredDiedTotal  - _lastPredSnap);
            _snap.crushDiedDelta = Mathf.Max(0, _view.CrushDiedTotal - _lastCrushSnap);
            _snap.ageDiedDelta   = Mathf.Max(0, _view.AgeDiedTotal   - _lastAgeSnap);
            _snap.lysisDiedDelta = Mathf.Max(0, _view.LysisDiedTotal - _lastLysisSnap);
            _lastBornSnap      = _view.BornTotal;
            _lastDiedSnap      = _view.DiedTotal;
            _lastStarvedSnap   = _view.StarvedTotal;
            _lastPredSnap      = _view.PredDiedTotal;
            _lastCrushSnap     = _view.CrushDiedTotal;
            _lastAgeSnap       = _view.AgeDiedTotal;
            _lastLysisSnap     = _view.LysisDiedTotal;

            // cache Census and PlantCensus (screen reads, never re-runs during the frame)
            CensusCached      = Census();
            PlantCensusCached = PlantCensus();

            // PLANTS analytics: sparse per-band aggregates (PlanktonField.PerBand is O(cells/512))
            // FIX 5: assign-only-when-present -- a null (plankton not ready) RETAINS the prior bands.
            var bands = _view.PlanktonPerBand();
            if (bands != null) PlantBands = bands;

            // build the morph->function map from live FarTick dials (M2; no hardcoded coefficients)
            BuildMorphFunction();

            // --- Event detectors (M4 single-writer): spike/crash/milestone/emerge/extinct ---
            // All writers live HERE (the 0.5s scan edge), not in Log() (8s timer).
            // prevPop/prevD/prevR/knownGenera are read+written exclusively here.
            int curPop = _snap.pop;
            int curD   = _snap.drifters;
            int curR   = _snap.rifters;

            // Population spike and crash
            if (prevPop >= 0)
            {
                if (curPop >= prevPop * 1.5f && curPop > 200)
                    EmitLog(LogKind.Bloom,  1, $"population bloom: {prevPop} → {curPop}");
                else if (prevPop > 100 && curPop <= prevPop * 0.6f)
                    EmitLog(LogKind.Crash,  3, $"population crash: {prevPop} → {curPop}");
            }

            // Guild extinction (drifters / rifters) -- once only per extinction event
            if (prevD > 0 && curD == 0) EmitLog(LogKind.Extinct, 3, "the surface drifters are extinct");
            if (prevR > 0 && curR == 0) EmitLog(LogKind.Extinct, 3, "the vent rifters are extinct");

            // Genus emerge / extinct from the fresh CensusCached (single-writer, M4)
            if (CensusCached != null)
            {
                var genera = new HashSet<string>();
                foreach (var sp in CensusCached) genera.Add(sp.genus);
                if (knownGenera != null)
                {
                    foreach (var g2 in genera)
                    {
                        if (!knownGenera.Contains(g2))
                        {
                            EmitLog(LogKind.Emerge, 1, $"{g2} has emerged");
                            // FIX 3: snap a representative of the newly-emerged genus into FirstOfGenus.
                            // We compare against CensusCached species whose genus matches g2.
                            EnsureNotables();
                            int repIdx = -1;
                            if (CensusCached != null)
                            {
                                // Collect the plan codes for species of this genus so we can match quickly.
                                var genusPlans = new HashSet<int>();
                                foreach (var sp in CensusCached)
                                    if (sp.genus == g2) genusPlans.Add(sp.plan);
                                if (genusPlans.Count > 0)
                                {
                                    for (int pi = 0; pi < _view.EntCount; pi++)
                                    {
                                        if (genusPlans.Contains(_view.ViewAt(pi).Plan)) { repIdx = pi; break; }
                                    }
                                }
                            }
                            // Fallback: match by name prefix if plan lookup found nothing.
                            if (repIdx < 0)
                            {
                                for (int pi = 0; pi < _view.EntCount; pi++)
                                {
                                    string nm = FullNameOf(_view.ViewAt(pi));
                                    if (nm != null && nm.StartsWith(g2)) { repIdx = pi; break; }
                                }
                            }
                            if (repIdx >= 0)
                            {
                                var rep = _view.ViewAt(repIdx);
                                int fogIdx = (int)Notable.FirstOfGenus;
                                _notables[fogIdx].score      = 1f;
                                _notables[fogIdx].recordedAt = Time.time;
                                SnapInto(ref _notables[fogIdx].snap, rep);
                                _notables[fogIdx].why = BuildNotableWhy(Notable.FirstOfGenus, rep, 1f);
                                NotableEpoch++;
                                EmitLog(LogKind.Record, 2, _notables[fogIdx].why, linkId: rep.Id);
                            }
                        }
                    }
                    foreach (var g2 in knownGenera) if (!genera.Contains(g2))      EmitLog(LogKind.Extinct, 3, $"{g2} has died out");
                }
                else
                {
                    // FIX 6: FIRST scan -- before silently seeding knownGenera, snap a representative of the
                    // MOST-POPULOUS founder genus into FirstOfGenus so the slot isn't permanently "—".
                    EnsureNotables();
                    string topGenus = null; int topCount = -1;
                    var genusCount = new Dictionary<string, int>();
                    foreach (var sp in CensusCached)
                    {
                        genusCount.TryGetValue(sp.genus, out int cnt);
                        cnt += sp.count; genusCount[sp.genus] = cnt;
                        if (cnt > topCount) { topCount = cnt; topGenus = sp.genus; }
                    }
                    if (topGenus != null)
                    {
                        var genusPlans = new HashSet<int>();
                        foreach (var sp in CensusCached) if (sp.genus == topGenus) genusPlans.Add(sp.plan);
                        int repIdx = -1;
                        for (int pi = 0; pi < _view.EntCount; pi++)
                            if (genusPlans.Contains(_view.ViewAt(pi).Plan)) { repIdx = pi; break; }
                        if (repIdx < 0)   // fallback: name-prefix match
                            for (int pi = 0; pi < _view.EntCount; pi++)
                            {
                                string nm = FullNameOf(_view.ViewAt(pi));
                                if (nm != null && nm.StartsWith(topGenus)) { repIdx = pi; break; }
                            }
                        if (repIdx >= 0)
                        {
                            var rep = _view.ViewAt(repIdx);
                            int fogIdx = (int)Notable.FirstOfGenus;
                            _notables[fogIdx].score      = 1f;
                            _notables[fogIdx].recordedAt = Time.time;
                            SnapInto(ref _notables[fogIdx].snap, rep);
                            _notables[fogIdx].why = BuildNotableWhy(Notable.FirstOfGenus, rep, 1f);
                            NotableEpoch++;
                            EmitLog(LogKind.Record, 2, _notables[fogIdx].why, linkId: rep.Id);
                        }
                    }
                }
                knownGenera = genera;
            }

            // First-predator milestone (once; fired when the apex-hunter Notable is first set)
            if (_notables != null && _notables[(int)Notable.FirstPredator].score <= 0f &&
                _outliers != null && _outliers[(int)OutDim.Carnivory].carnivory > 0.3f)
            {
                int fpIdx = -1; float fpMax = 0f;
                for (int i = 0; i < _view.EntCount; i++)
                {
                    var ci = _view.ViewAt(i);
                    if (ci.Carnivory > fpMax) { fpMax = ci.Carnivory; fpIdx = i; }
                }
                if (fpIdx >= 0 && fpMax > 0.3f)
                {
                    var fpBest = _view.ViewAt(fpIdx);
                    _notables[(int)Notable.FirstPredator].score      = fpMax;
                    _notables[(int)Notable.FirstPredator].recordedAt = Time.time;
                    SnapInto(ref _notables[(int)Notable.FirstPredator].snap, fpBest);
                    string fpWhy = BuildNotableWhy(Notable.FirstPredator, fpBest, fpMax);
                    _notables[(int)Notable.FirstPredator].why = fpWhy;
                    NotableEpoch++;
                    EmitLog(LogKind.Milestone, 2, fpWhy, linkId: fpBest.Id);
                }
            }

            // Gen-N milestones (10 / 25 / 50 / 100 / 250 / 500 / 1000) fired once each
            if (_outliers != null && _outliers[(int)OutDim.Generation].gen > 0)
            {
                int topGen = _outliers[(int)OutDim.Generation].gen;
                int[] milestones = { 10, 25, 50, 100, 250, 500, 1000 };
                foreach (int ms in milestones)
                {
                    if (topGen >= ms && !_genMilestonesHit.Contains(ms))
                    {
                        _genMilestonesHit.Add(ms);
                        EmitLog(LogKind.Milestone, 2, $"generation {ms} reached (top gen {topGen})");
                    }
                }
            }

            // Update scan-owned prev counters
            prevPop = curPop;
            prevD   = curD;
            prevR   = curR;
        }

        // Build each MorphLink by interpolating live public dials against Snap means (M2: no hardcoded magic
        // numbers). Called at the end of Scan (O(1) -- reads dials + Snap aggregates only). The 9 live dials
        // are aliased to locals up top so the formatted morph strings stay byte-identical to the originals.
        void BuildMorphFunction()
        {
            float mouthRef = _view.MouthRef, mouthCapMax = _view.MouthCapMax, effBenefit = _view.EffBenefit;
            float sizeDefense = _view.SizeDefense, neutralDensity = _view.NeutralDensity, buoyancyForce = _view.BuoyancyForce;
            float metabolicRate = _view.MetabolicRate, driftSpeed = _view.DriftSpeed, speedCeil = _view.SpeedCeil;

            var g = _snap.guild[0];   // overall guild aggregates
            float avgMouth   = g.AvgMouth;
            float avgBulk    = g.AvgBulk;
            float avgArea    = g.AvgArea;
            float avgDensity = g.count > 0 ? g.Density : neutralDensity;   // REAL aggregated Ent.density (matches FarTick buoyancy physics; was a mass/area proxy)
            float avgMass    = g.AvgMass;
            float avgSwimP   = g.AvgSwimProxy;

            // pressure labels: derive from per-0.5s delta ratios in Snap
            float predRate   = _snap.pop > 0 ? (float)_snap.predDiedDelta  / Mathf.Max(_snap.pop, 1) : 0f;
            float starvRate  = _snap.pop > 0 ? (float)_snap.starvedDelta   / Mathf.Max(_snap.pop, 1) : 0f;
            float crushRate2 = _snap.pop > 0 ? (float)_snap.crushDiedDelta / Mathf.Max(_snap.pop, 1) : 0f;
            float bornRate   = _snap.pop > 0 ? (float)_snap.bornDelta      / Mathf.Max(_snap.pop, 1) : 0f;

            // 0: mouth -> feeding efficiency
            float feedVal = Mathf.Clamp(avgMouth / Mathf.Max(mouthRef, 1e-3f), 0f, mouthCapMax) * (1f + effBenefit * _snap.avgEff[TraitSchema.F_Feed]);
            _morphFunction[0] = new MorphLink {
                trait    = "mouth",
                function = "feeding efficiency",
                funcVal  = feedVal,
                morph    = $"mouth {avgMouth:F2} -> clamp(mouth/{mouthRef:F2},0,{mouthCapMax:F1})*(1+{effBenefit:F2}*feedEff)",
                morphVal = avgMouth,
                pressure = starvRate > 0.02f ? $"starvation pressure {starvRate * 100f:F1}%/step" : "stable",
                lo = 0f, hi = mouthCapMax
            };

            // 1: bulk -> predation defense (defense = 1 + sizeDefense*bulk)
            float defVal = 1f + sizeDefense * avgBulk;
            _morphFunction[1] = new MorphLink {
                trait    = "bulk",
                function = "predation defense",
                funcVal  = defVal,
                morph    = $"bulk {avgBulk:F2} -> 1+{sizeDefense:F1}*bulk",
                morphVal = avgBulk,
                pressure = predRate > 0.01f ? $"predation pressure {predRate * 100f:F1}%/step" : "low predation",
                lo = 1f, hi = 1f + sizeDefense * 5f
            };

            // 2: area -> lift/drag (propulsive area: propArea fraction of body area)
            float liftVal = avgArea * g.AvgPropArea;
            _morphFunction[2] = new MorphLink {
                trait    = "area",
                function = "lift / drag",
                funcVal  = liftVal,
                morph    = $"area {avgArea:F2} -> area*propArea({g.AvgPropArea:F2})",
                morphVal = avgArea,
                pressure = bornRate > 0.05f ? $"reproductive pressure {bornRate * 100f:F1}%/step" : "neutral",
                lo = 0f, hi = Mathf.Max(liftVal * 2f, 0.5f)
            };

            // 3: density -> buoyancy ((neutralDensity - density) * buoyancyForce)
            float buoyVal = (neutralDensity - avgDensity) * buoyancyForce;
            _morphFunction[3] = new MorphLink {
                trait    = "density",
                function = "buoyancy",
                funcVal  = buoyVal,
                morph    = $"density {avgDensity:F2} -> ({neutralDensity:F1}-density)*{buoyancyForce:F1}",
                morphVal = avgDensity,
                pressure = crushRate2 > 0.005f ? $"crush pressure {crushRate2 * 100f:F1}%/step" : "stable",
                lo = -buoyancyForce * 3f, hi = buoyancyForce * 3f
            };

            // 4: mass -> metabolic burn (metabolicRate * mass)
            float burnVal = metabolicRate * avgMass;
            _morphFunction[4] = new MorphLink {
                trait    = "mass",
                function = "metabolic burn",
                funcVal  = burnVal,
                morph    = $"mass {avgMass:F2} -> {metabolicRate:F2}*mass",
                morphVal = avgMass,
                pressure = starvRate > 0.02f ? $"starvation pressure {starvRate * 100f:F1}%/step" : "stable",
                lo = 0f, hi = metabolicRate * 10f
            };

            // 5: loco -> cruise speed (modeled) (driftSpeed * (1 + effBenefit * swimProxy), M3)
            float cruiseVal = driftSpeed * (1f + effBenefit * avgSwimP);
            _morphFunction[5] = new MorphLink {
                trait    = "loco",
                function = "cruise speed (modeled)",
                funcVal  = cruiseVal,
                morph    = $"swimProxy {avgSwimP:F2} -> {driftSpeed:F1}*(1+{effBenefit:F2}*swimProxy)",
                morphVal = avgSwimP,
                pressure = starvRate > 0.02f ? $"foraging range pressure {starvRate * 100f:F1}%/step" : "stable",
                lo = 0f, hi = speedCeil
            };
        }
    }
}
