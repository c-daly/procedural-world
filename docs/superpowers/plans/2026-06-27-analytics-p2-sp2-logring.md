# ColonyAnalytics phase-2 · SP2.2 — Move the event-log ring into ColonyAnalytics Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move the ring-buffer **event log** (`EmitLog`/`LogColor`/`LogAt`/`LogCount`/`logBuf` + the `Emit` legacy shim) out of `OceanColony` into the existing `ColonyAnalytics` unit, behind two new read-only `IColonyView` members (`WorldDays`, `AnalyticsWanted`). The 11 call-sites (still-resident in `ScanPopulation`/`CheckAndSnapNotables`/`Log`) route to `_analytics`; `OceanColony` forwards `LogAt`/`LogCount` so `AnalyticsScreen` is untouched. The log is **observation-only, `AnalyticsWanted`-gated, never read by selection** — so the `[LIFE]` census is byte-identical.

**Architecture:** `ColonyAnalytics` gains the 400-entry ring (`_logBuf`/`_logHead`/`_logCount`), `EmitLog(kind,sev,msg,linkId)` (reads `_view.WorldDays` + `Time.time`), the static `LogColor`, `LogAt`/`LogCount`, and the `Emit(msg,cat)` shim (feeds its own private `_events` legacy list + gates the ring write on `_view.AnalyticsWanted`). The `GEvent` struct moves to `ColonyAnalyticsTypes.cs` (alongside the SP2.1 types). `OceanColony`'s `EmitLog`/`Emit` call-sites become `_analytics.EmitLog(...)`/`_analytics.Emit(...)`; `LogAt`/`LogCount` become forwarders. The `Events` public field is **dead** (grep-confirmed: written only by `Emit`, read by nothing) so it is dropped (it becomes `ColonyAnalytics._events`, private).

**Tech Stack:** Unity (C#), namespace `ProceduralWorld.Life`. Verification via Coplay `check_compile_errors` + the golden-master determinism test (user-run).

## Global Constraints
- **Augment, don't rewrite.** The ring's bodies move **verbatim** (same format strings, same `LogColor` ramp, same ring arithmetic). The `[LIFE]` census stays **byte-identical** — the ring is read only by `AnalyticsScreen`, never by the sim/selection.
- **Seeded determinism.** `ColonyAnalytics`'s ring draws no sim RNG and mutates no `Ent`. Golden-master is the gate (USER-RUN).
- **Zero-cost-when-closed preserved:** the ring write stays gated on `AnalyticsWanted` (the `Emit` shim's gate moves verbatim; the `EmitLog` call-sites already fire only inside the `AnalyticsWanted`-gated `ScanPopulation`).
- **Verification:** `check_compile_errors` → golden green → commit. Targeted `git add` (never `-A`); no attribution trailers; Forward-only render.

## Scope
- **In scope:** move the ring + `EmitLog`/`LogColor`/`LogAt`/`LogCount`/`Emit` into `ColonyAnalytics`; move `GEvent` into `ColonyAnalyticsTypes.cs`; add `IColonyView.WorldDays`/`AnalyticsWanted`; reroute the 11 call-sites; forward `LogAt`/`LogCount`; drop the dead `Events` field.
- **Stays in `OceanColony`:** `ScanPopulation`/`CheckAndSnapNotables`/`Log` (the call-sites' *bodies* — they move in SP2.4/SP2.5); `AnalyticsWanted` the property (the view exposes it); everything else.
- **Out of scope:** `ScanPopulation`/Census/Snapshot (SP2.4/SP2.5).

---

## Task 0 — Pre-flight (no commit)
- [ ] **Step 1:** Grep all scripts for external readers of `colony.Events` (`\.Events\b`), `colony.LogCap`, `colony.EmitLog`, `colony.Emit`. Expected: **zero** external readers of `Events`/`LogCap`/`EmitLog`/`Emit` (they're OceanColony-internal); `colony.LogAt`/`LogCount` ARE read by `AnalyticsScreen.cs` (~`:1459-1482`) → those become forwarders. If any unexpected external reader exists, STOP and report.
- [ ] **Step 2:** `check_compile_errors` clean; note golden last green @ `846ab3e`+SP2.1 (user-run).

---

## Task 1 — Add the ring to `ColonyAnalytics` + `GEvent` to types + extend `IColonyView` (not yet wired)

**Subject:** `ColonyAnalytics gains the event-log ring (EmitLog/Emit/LogColor/LogAt) + IColonyView WorldDays/AnalyticsWanted; OceanColony's ring still resident.`

**Files:** Modify `ColonyAnalytics.cs`, `ColonyAnalyticsTypes.cs`.

- [ ] **Step 1: Move `GEvent` into `ColonyAnalyticsTypes.cs`.** Cut the `GEvent` struct from `OceanColony.cs` (`public struct GEvent { public float t; public string msg; public int cat; }   // cat: 0 info, 1 good, 2 predation, 3 bad`) and paste it verbatim as a top-level type in `ColonyAnalyticsTypes.cs`.

- [ ] **Step 2: Add the ring to `ColonyAnalytics`.** Ensure `using System.Collections.Generic;` is present, then append to the `ColonyAnalytics` class:
```csharp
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
```

- [ ] **Step 3: Extend `IColonyView`** (in `ColonyAnalyticsTypes.cs` or wherever the interface lives — `ColonyAnalytics.cs`): add
```csharp
        float WorldDays { get; }
        bool AnalyticsWanted { get; }
```

- [ ] **Step 4: Compile.** `check_compile_errors`. Expected: clean. `ColonyAnalytics` now has its own ring; `OceanColony` still has its (separate class, no clash). `OceanColony` does not yet implement the 2 new `IColonyView` members → **expect a "does not implement IColonyView.WorldDays/AnalyticsWanted" error here; that is fixed in Task 2.** (If the harness blocks committing on that error, fold Tasks 1+2 into one commit.)

- [ ] **Step 5: Commit** (`git add ColonyAnalytics.cs ColonyAnalyticsTypes.cs`; message `refactor: add event-log ring + GEvent to ColonyAnalytics, extend IColonyView (WorldDays/AnalyticsWanted)`). *If Step 4 left an interface-impl error, skip this commit and do Tasks 1+2 as one commit at Task 2 Step 7.*

---

## Task 2 — Wire `OceanColony` to the moved ring (reroute + forward + delete)

**Subject:** `Route the event log through ColonyAnalytics: implement IColonyView WorldDays/AnalyticsWanted, reroute 11 EmitLog/Emit call-sites, forward LogAt/LogCount, delete the resident ring.`

**Files:** Modify `OceanColony.cs`.

- [ ] **Step 1: Implement the 2 new `IColonyView` members** (beside the existing `IColonyView` block):
```csharp
        float IColonyView.WorldDays => atmo != null ? atmo.WorldDays : 0f;
        bool IColonyView.AnalyticsWanted => AnalyticsWanted;
```

- [ ] **Step 2: Reroute the 10 `EmitLog` call-sites** (in `CheckAndSnapNotables` ~`:1602` and `ScanPopulation` ~`:1917`/`:1919`/`:1923`/`:1924`/`:1937`/`:1974`/`:1978`/`:2014`/`:2036`/`:2050`): replace `EmitLog(...)` → `_analytics.EmitLog(...)` (same args). Grep `OceanColony.cs` for `EmitLog(` to find all; the only *definition* removed is in Task 2 Step 5.

- [ ] **Step 3: Reroute the `Emit` call-site** (~`:2443`, in `Log()`): `Emit(m, predDiedSince > 0 ? 2 : 0)` → `_analytics.Emit(m, predDiedSince > 0 ? 2 : 0)`.

- [ ] **Step 4: Forward `LogAt`/`LogCount`** (replace the resident accessor lines): 
```csharp
        public int LogCount => _analytics.LogCount;
        public LogEntry LogAt(int i) => _analytics.LogAt(i);
```

- [ ] **Step 5: Delete the moved members** from `OceanColony.cs`: `public const int LogCap = 400;`, the `logBuf`/`logHead`/`logCount` field line, `EmitLog` (the method body, was `:1670-1677`), `LogColor` (`:1678-1680`), the `Emit` method (`:1684-1692`), and the dead `Events` field (`public readonly List<GEvent> Events = …`). `GEvent` was already moved in Task 1 Step 1. (Keep the `LogAt`/`LogCount` forwarders from Step 4.)

- [ ] **Step 6: Compile.** `check_compile_errors` → clean. If `"'EmitLog'/'Emit'/'logBuf'/'LogCap'/'Events'/'GEvent' does not exist"` → a reference/def was missed (grep each token). If `"does not implement IColonyView"` → Step 1 member mismatch.

- [ ] **Step 7: Verify byte-identical (golden, USER-RUN).** `GoldenMasterDeterminismTests` → **green**. The ring is observation-only and `AnalyticsWanted`-gated; the `[LIFE]` census (Debug.Log, separate from the ring) is unaffected. *(Autonomous note: I can't run this; it is batched for the owner. The compile gate + adversarial review stand in until then.)*

- [ ] **Step 8: Commit** (`git add OceanColony.cs`; message `refactor: route the event-log ring through ColonyAnalytics; drop the resident ring + dead Events`). *Or, if Task 1 was folded in, stage all 3 files with a combined message.*

---

## Self-review
- **Spec coverage:** SP2.2 of the verified phase-2 decomposition — the log ring (low-risk, observation-only). `EmitLog`→`_analytics.EmitLog`, `Emit`→`_analytics.Emit`; `WorldDays`/`AnalyticsWanted` added to the view; `GEvent`→types; dead `Events` dropped (grep-confirmed no reader). ✓
- **Determinism:** the ring never feeds selection; bodies move verbatim (format strings + `LogColor` exact); `AnalyticsWanted` gating preserved; golden-gated. ✓
- **Type consistency:** `IColonyView.WorldDays`/`AnalyticsWanted` defined in Task 1 ↔ implemented in Task 2 Step 1; `EmitLog`/`Emit`/`LogAt`/`LogCount` signatures preserved across the move + forwarders. ✓
- **Dead-code safety:** `Events` is dropped only after Task 0 confirms zero external readers; if any reader exists, keep it as a `_analytics.Events` forwarder instead. ✓
