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
    }
}
