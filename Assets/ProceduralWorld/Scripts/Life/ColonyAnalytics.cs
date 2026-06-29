using System.Collections.Generic;
using UnityEngine;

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
    }
}
