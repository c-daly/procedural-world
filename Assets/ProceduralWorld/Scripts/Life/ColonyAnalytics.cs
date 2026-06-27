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
    }
}
