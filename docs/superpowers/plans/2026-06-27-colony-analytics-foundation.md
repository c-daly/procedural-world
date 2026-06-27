# ColonyAnalytics — Foundation (unit + IColonyView + birth-rate sampler) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Stand up the `ColonyAnalytics` observation unit + the read-only `IColonyView` seam, and move the first self-contained observer — the **birth-rate watch** — out of the `OceanColony` God-class, establishing the pattern (unit + read-only view + sim→analytics *signal*) that the rest of the analytics decoupling reuses. Behavior-preserving: the `[LIFE]` census stays byte-identical.

**Architecture:** `ColonyAnalytics` is an `internal` plain class (like `ColonyAvatars`/`Warper`/`ColonyInspector`). It owns the birth-rate counters + `SampleBirthRate` + the `BirthRate*` outputs, and reads colony state through a tiny read-only `IColonyView` (`PopCount` + the four birth-spike dials). The sim **emits a signal** into it — `OceanColony.Reproduce` calls `_analytics.RecordBirth(childTrophy)` instead of analytics touching the sim — and `OceanColony.FixedUpdate` drives `_analytics.SampleBirthRate(dt)`. The serialized tuning dials stay on the `OceanColony` MonoBehaviour (inspector-editable) and are exposed via the view. `OceanColony` forwards the `BirthRate*` properties so `AnalyticsScreen` is untouched. This is the first slice of the multi-phase `ColonyAnalytics`/`Census` decoupling (the single biggest A0 extraction).

**Tech Stack:** Unity (C#), namespace `ProceduralWorld.Life`. No new packages. Verification via the Coplay Unity MCP (`check_compile_errors`) + the committed golden-master determinism test (golden @ `846ab3e`).

## Global Constraints

From the roadmap synthesis (`docs/superpowers/specs/2026-06-26-simulation-roadmap-synthesis-design.md` §4–§5):

- **Augment, don't rewrite.** Pure relocation: the birth-rate operations do not change, only their home. The `[LIFE]` census must stay **byte-identical**.
- **Seeded determinism is a hard contract.** `ColonyAnalytics` draws **zero** simulation RNG (`rng`/`navRng`) and mutates **no** `Ent` simulation state. It only counts births (via the `RecordBirth` signal) and reads `PopCount`/dials. The regression oracle is the golden-master PlayMode test.
- **The read-only view is the decoupling.** `IColonyView` exposes colony state for *reading* only — it is also the future agent-observation substrate (guard-rail §8.1). Analytics never writes sim state.
- **Single source of truth.** `ColonyAnalytics` is an `internal` plain class, visible to the test assembly via the existing `InternalsVisibleTo`. `AnalyticsScreen` keeps reading `colony.BirthRate*` (forwarders) — it is not edited.
- **Verification:** `check_compile_errors` (stopped) → golden test green → `play_game` to confirm `[BIRTHS]` still logs → `stop_game` → commit. Small commits; targeted `git add` only (never `-A` — an unrelated `Sky.mat` shows incidental churn).
- **Forward-only render; no git attribution trailers** (owner CLAUDE.md).

## Scope

- **In scope:** create `ColonyAnalytics` + `IColonyView`; move the birth-rate watch (the per-trophy birth counters, `SampleBirthRate`, the `BirthRate*` outputs) into it; wire the `RecordBirth` signal + the `SampleBirthRate` drive; forward `BirthRate*`.
- **Stays in `OceanColony`:** the serialized dials `birthRateInterval`/`birthSpikeFactor`/`birthSpikeFloor`/`birthRateLog` (inspector-editable — exposed via the view); the *other* birth/death counters `bornSince`/`bornTotal`/etc. (they belong to the snapshot/`[METRICS]` machinery that moves in **phase 2**, not the birth-rate watch).
- **Out of scope (later phases):** the event-log ring (`EmitLog`/`LogEntry`/`LogAt`) — 11 of its 12 call-sites are in `ScanPopulation`, so it moves with **phase 2**; the `ScanPopulation` core (Snapshot/Census/Outliers/Notables) — **phase 2**; the 8s `Log()` aggregator + `TrophyStats`/`VirusStats`/speciation — **phase 3**; the HUD read accessors — **phase 4**. `AnalyticsScreen` is not edited.

---

## Task 0 — Pre-flight gate (no commit)

**Re-confirm anchors against live source** (line numbers as of 2026-06-27, post-`ColonyInspector`; the implementer matches exact strings):
- `OceanColony.cs`: class decl `public class OceanColony : MonoBehaviour, IAvatarHost, IWarpHost, IInspectorHost` (~`:288`); the subsystem field block (`_avatars`/`_warper`/`_inspector`, ~`:304`); the `Start` construction block (`_inspector = new ColonyInspector(this);`, ~`:374`); the `FixedUpdate` call `SampleBirthRate(dt);` (`:824`); `SampleBirthRate` method (`:832`–`:848`); the `Reproduce` per-trophy increment `if (ct == 1) bornChemoI++; else if (ct == 2) bornDetrI++; else bornPhotoI++;` (`:1447`); the birth-rate fields `int bornPhotoI, bornChemoI, bornDetrI; float birthRateTimer, prevBirthRate;` (`:1490`); the dials `birthRateInterval`/`birthSpikeFactor`/`birthSpikeFloor`/`birthRateLog` (`:1491`–`:1494`); the `BirthRate*` properties (`:1795`–`:1797`).
- `AnalyticsScreen.cs`: reads `colony.BirthRatePhotic`/`BirthRateVent`/`BirthRateSnow` (`:494`–`:496`) — must keep compiling unchanged.

**VERIFY:**
- [ ] **Step 1:** `check_compile_errors` → clean.
- [ ] **Step 2:** Golden green @ current HEAD (last green @ `846ab3e`; the prior Warper + Inspector extractions are also inert and batched into this run). User-run.
- No commit.

---

## Task 1 — Create `ColonyAnalytics` + `IColonyView` (the unit, not yet wired)

**Subject:** `ColonyAnalytics: analytics unit + IColonyView seam + birth-rate watch; not yet wired.`

**Files:**
- Create: `Assets/ProceduralWorld/Scripts/Life/ColonyAnalytics.cs`

**Interfaces:**
- Consumes (from Task 2's `OceanColony : IColonyView`): `int PopCount { get; }`, `float BirthRateInterval { get; }`, `float BirthSpikeFactor { get; }`, `float BirthSpikeFloor { get; }`, `bool BirthRateLog { get; }`.
- Produces (Task 2 calls these): `ColonyAnalytics(IColonyView view)`; `void RecordBirth(int childTrophy)`; `void SampleBirthRate(float dt)`; `float BirthRatePhotic { get; }`, `float BirthRateVent { get; }`, `float BirthRateSnow { get; }`.

- [ ] **Step 1: Create `ColonyAnalytics.cs`.**

```csharp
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
```

- [ ] **Step 2: Compile.**

Run: `check_compile_errors`.
Expected: **no errors**. `ColonyAnalytics` is currently unreferenced (dead code) — fine. Only `Debug`/`Mathf` (UnityEngine) are external. If anything fails to resolve, add the `using`.

- [ ] **Step 3: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/ColonyAnalytics.cs Assets/ProceduralWorld/Scripts/Life/ColonyAnalytics.cs.meta
git commit -m "refactor: add ColonyAnalytics unit + IColonyView seam + birth-rate watch, not yet wired"
```

---

## Task 2 — Wire `OceanColony` to `ColonyAnalytics` (signal + drive + delete) — the load-bearing verify

**Subject:** `Route the birth-rate watch through ColonyAnalytics: OceanColony : IColonyView, RecordBirth signal, drive SampleBirthRate, forward BirthRate*.`

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (class decl `~:288`; field block `~:304`; `Start` `~:374`; `FixedUpdate` `:824`; `Reproduce` `:1447`; the birth-rate cluster `:832`/`:1490`/`:1795`)

**Interfaces:**
- Consumes (from Task 1): `ColonyAnalytics(IColonyView)`, `_analytics.RecordBirth(int)`, `_analytics.SampleBirthRate(float)`, `_analytics.BirthRate{Photic,Vent,Snow}`.
- Produces: `OceanColony : …, IColonyView`; `public float BirthRatePhotic/Vent/Snow` forwarders (signatures unchanged — `AnalyticsScreen` keeps compiling).

- [ ] **Step 1: Add the interface to the class declaration.**

```csharp
    public class OceanColony : MonoBehaviour, IAvatarHost, IWarpHost, IInspectorHost
```
→
```csharp
    public class OceanColony : MonoBehaviour, IAvatarHost, IWarpHost, IInspectorHost, IColonyView
```

- [ ] **Step 2: Add the `_analytics` field and construct it in `Start`.**

Add the field next to `_inspector` (in the subsystem field block, ~`:304`):
```csharp
        ColonyAnalytics _analytics;
```
In `Start()`, immediately after `_inspector = new ColonyInspector(this);`, add:
```csharp
            _analytics = new ColonyAnalytics(this);   // observation unit (reads colony state via IColonyView)
```

- [ ] **Step 3: Drive `SampleBirthRate` through the unit.**

In `FixedUpdate` (`:824`), replace:
```csharp
            SampleBirthRate(dt);   // watch for sudden extreme birth-rate spikes
```
with:
```csharp
            _analytics.SampleBirthRate(dt);   // watch for sudden extreme birth-rate spikes
```

- [ ] **Step 4: Replace the `Reproduce` per-trophy increment with the signal.**

In `Reproduce` (`:1447`), replace:
```csharp
            if (ct == 1) bornChemoI++; else if (ct == 2) bornDetrI++; else bornPhotoI++;   // birth-rate watch, by child trophy
```
with:
```csharp
            _analytics.RecordBirth(ct);   // birth-rate watch, by child trophy
```
(Leave the `bornSince++; bornTotal++;` at `:1419` untouched — those are the snapshot/`[METRICS]` counters, moved in a later phase.)

- [ ] **Step 5: Implement `IColonyView` (place beside the existing host blocks).**

Add below the existing `IInspectorHost` block:
```csharp
        // --- IColonyView: the read-only window ColonyAnalytics reads colony state through ---
        int IColonyView.PopCount => pop.Count;
        float IColonyView.BirthRateInterval => birthRateInterval;
        float IColonyView.BirthSpikeFactor => birthSpikeFactor;
        float IColonyView.BirthSpikeFloor => birthSpikeFloor;
        bool IColonyView.BirthRateLog => birthRateLog;
```
(`birthRateInterval`/`birthSpikeFactor`/`birthSpikeFloor`/`birthRateLog` are the existing serialized dials — they **stay** for inspector editing.)

- [ ] **Step 6: Delete the moved `SampleBirthRate` method.**

Delete the entire `void SampleBirthRate(float dt) { … }` method (was `:832`–`:848`) — its logic now lives in `ColonyAnalytics`.

- [ ] **Step 7: Delete the moved birth-rate fields.**

Delete the field declaration (`:1490`):
```csharp
        int bornPhotoI, bornChemoI, bornDetrI; float birthRateTimer, prevBirthRate;
```
(These now live in `ColonyAnalytics`. Keep the dial fields on the following lines.)

- [ ] **Step 8: Replace the `BirthRate*` properties with forwarders.**

Replace (`:1795`–`:1797`):
```csharp
        public float BirthRatePhotic { get; private set; } = -1f;
        public float BirthRateVent   { get; private set; } = -1f;
        public float BirthRateSnow   { get; private set; } = -1f;
```
with:
```csharp
        public float BirthRatePhotic => _analytics.BirthRatePhotic;
        public float BirthRateVent   => _analytics.BirthRateVent;
        public float BirthRateSnow   => _analytics.BirthRateSnow;
```
(`AnalyticsScreen` reads `colony.BirthRate*` — these forwarders keep it unchanged.)

- [ ] **Step 9: Compile.**

Run: `check_compile_errors`.
Expected: **no errors**. If `"'bornPhotoI'/'bornChemoI'/'bornDetrI'/'birthRateTimer'/'prevBirthRate'/'SampleBirthRate' does not exist"` appears, a leftover reference was missed — grep `OceanColony.cs` for each token; all should now resolve to zero references (they moved to `ColonyAnalytics`). If `"does not implement IColonyView.X"` appears, match the explicit member signatures from Task 1 exactly.

- [ ] **Step 10: Verify byte-identical (determinism gate).**

Run `GoldenMasterDeterminismTests` (Test Runner → PlayMode) → **green**.
Expected: **identical** to the baseline. The birth-rate watch draws no sim RNG and mutates no `Ent`; the `[LIFE]` census is unaffected (and `[BIRTHS]`/`[BIRTHSPIKE]` are separate `Debug.Log` lines, not captured by the golden). If red, the relocation touched simulation state — re-check that only the birth-rate members moved and that `RecordBirth(ct)` reproduces the exact `if (ct == 1) … else if (ct == 2) … else …` mapping.

- [ ] **Step 11: Verify birth-rate behavior (manual).**

`play_game` ~30 s → `get_unity_logs` filter `[BIRTHS]` → confirm a steady `[BIRTHS] N/s  photic … vent … snow …  | pop …` line each ~1 s, with the same shape as before the refactor (and a `[BIRTHSPIKE]` warning if a spike occurs). `stop_game`.

- [ ] **Step 12: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "refactor: route the birth-rate watch through ColonyAnalytics (RecordBirth signal + IColonyView)"
```

---

## Self-review (run after drafting; fixes folded in)

- **Spec coverage:** the synthesis's A0 "extract `ColonyAnalytics`/`Census` behind a read-only view" begins here — the unit + `IColonyView` + the sim→analytics signal pattern, proven on the smallest self-contained observer. The event-log ring was deliberately deferred (its callers live in `ScanPopulation`, phase 2). ✓
- **Determinism:** `ColonyAnalytics` is observation-only; both tasks gate on the golden master green + a manual `[BIRTHS]` check. `RecordBirth(ct)` reproduces the exact original increment mapping. ✓
- **Type consistency:** the 5 `IColonyView` members defined in Task 1 match their explicit implementations in Task 2 Step 5; `RecordBirth`/`SampleBirthRate`/`BirthRate{Photic,Vent,Snow}` are the same in Task 1 and the Task 2 wiring/forwarders. ✓
- **No placeholders:** every code step has complete code; `SampleBirthRate` is reproduced verbatim (dials/`PopCount` via `_view`, counters as own state). ✓
- **Counter-split safety:** only the birth-*rate* counters (`bornPhotoI`/`bornChemoI`/`bornDetrI`) move; `bornSince`/`bornTotal` (`:1419`) stay (snapshot/`[METRICS]`, later phase) — Task 4 touches only `:1447`, not `:1419`. ✓
