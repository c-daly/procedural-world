# Area 3 — Analytics Overhaul (implementation plan)

Area-based plan, foundations-first, **one small individually-verifiable commit per task**. Every
behavior-changing risk is dial-guarded and defaults to today's behavior; the project has **no unit
tests**, so every task ends with a **runtime VERIFY** (Coplay MCP: `check_compile_errors` →
`play_game` → read `[LIFE]`/`[CAP]`/`[METRICS]` logs + F2/F3 panels → `stop_game` → commit).

Design source: `docs/superpowers/specs/2026-06-23-analytics-screen-overhaul-final.md` (the
code-verified final design). Folded audit items: **#11** Dashboard IMGUI-GC dedup, **#12**
render-active-tab, **#8–#10** IMGUI repaint guards (StatsScreen/UnderwaterTint/Minimap), **#1** trophy
argmax (consumed from Foundations).

## Hard rules honored here
- **Read-only sim impact.** The ONLY new write to the sim is `Ent.births++` in `Reproduce`
  (design §3 / §11 C3). Everything else is read-only accessors + the IMGUI screen.
- **Single sample-clock (M5).** The colony owns the 0.5s timer and bumps `AnalyticsEpoch`; the screen
  drops its own timer and pushes `Graph.Series` + rebuilds cached text only on the epoch edge.
- **Zero per-frame `$"..."` / LINQ / O(N) (§2, §8).** Every visible row/tip/log line is a pre-built
  `CachedText` / pre-formatted `disp` string; `OnGUI` only consumes cached content.
- **Gated subsystem (§14.6).** When `AnalyticsWanted == false` the sampling, scans, and death-enqueue
  cost nothing.

---

## CROSS-AREA DEPENDENCIES (assumed landed before the dependent tasks here)

This area **consumes** the data-tier (Area 1) and morphology/speciation (Area 2) outputs. The
read-only accessors are built alongside, but two tabs read fields those areas create. To keep this
plan independently shippable, accessors that touch not-yet-landed fields are written **defensively**
(fall back to existing fields / a documented placeholder) and the dependency is flagged at the task.

- **Area 0 (Foundations) — assumed present:** `TraitSchema` (public `F_*` + `Names[14]`); the single
  `Measure()`/`Morpho` walk; `static int TrophyOf(float[] eff)` (audit #1) and `static float
  InvestSum(float[] eff)` (audit #2). This plan calls these instead of the local copies.
- **Area 1 (Data-tier economy) — assumed for ECONOMY + POPULATION death-cause:**
  - **Death cause `3` = senescence** (`RecordDeath(c, 3)`, design B/C of the carrying-cap spec).
    The POPULATION deaths-by-cause graph and `Snap.starved/predDied/crushDied` gain a 4th `senesced`
    counter. **If Area 1 has not landed, the senescence series reads 0 (no 4th cause yet) — harmless.**
  - **`[CAP]` per-guild `intake/metabolism`** and `productivityScale`/`kBlend`. ECONOMY's
    supply-vs-demand readout surfaces these so the screen can *validate the economy*. Accessor
    `CapRatios` (below) reads them; **if Area 1 has not landed, it returns NaN/`-1` sentinels and
    ECONOMY shows "—" — harmless.**
- **Area 2 (Evolution of form) — assumed for MORPHOLOGY map + OUTLIERS form dims + 3-key warp:**
  - `Ent` form fields `fineness, girth, propArea, asymmetry, compactness, swimProxy, agility, plan`
    and `Species`/Census keyed `(genus, species, plan)` with `avgFineness/avgSwimProxy/...`.
  - `WarpTo(genus, species, plan)` (Area 2 §7.3 fix L4) — the 3-key warp. **This area's RADIATION
    click-warp and OUTLIERS species-extreme warp call the 3-key overload; until Area 2 lands they call
    the existing 2-key `WarpTo(genus, species)`** (a one-line swap when Area 2 merges, noted at the task).
  - The MORPHOLOGY "cruise speed (modeled)" row reads `e.swimProxy`/`e.speed`; until Area 2's
    `swimProxy` exists it reads `e.speed` only and labels it accordingly (design M3 already says
    "modeled", so this is consistent either way).

**Net:** Phases 1–4 of this plan (data spine, snapshot, hover, outliers/notable, log) depend only on
Area 0. The MORPHOLOGY form-map detail, the OUTLIERS form dimensions, and the ECONOMY `[CAP]` readout
are the only points that read Area 1/2 fields, and each is written to degrade gracefully if the
upstream area is not yet merged.

---

## Phase ordering (design §10)

`Phase 1 data-spine + LOG + the gate` → `Phase 2 Snapshot + MORPHOLOGY` → `Phase 3 hover everywhere`
→ `Phase 4 OUTLIERS & NOTABLE` → `Phase 5 PLANTS + trim ECONOMY`. Plus a **Phase 0** of the safe,
behavior-preserving audit cleanups (#11, #8–#10) that everything else can ride on, and a final
**re-tune/verify pass** (no economy coupling here, so this is a single full-panel soak, not a numeric
re-tune).

Each task lists: subject · files + anchors (re-confirmed against live source) · the change · the
runtime VERIFY · the commit. `[CARE]`/`[BC]` tasks carry their specific safety note.

---

# PHASE 0 — Foundations cleanup the screen rides on (audit #11, #8–#10)

These are behavior-preserving IMGUI-GC quick wins. They touch the panels (not the sim) and land first
so the analytics overhaul builds on a clean draw path.

## Task 0.1 — Dashboard.OnGUI: compute the `stats.Readout` GUIContent + CalcHeight ONCE (audit #11, QW-core)
- **Files/anchors:** `Assets/ProceduralWorld/Scripts/Dashboard.cs` — `OnGUI` builds
  `new GUIContent(stats.Readout)` + `body.CalcHeight(...)` **twice**: once at line 51 (`float sh = ...`
  for the panel-height pre-measure) and again at lines 67–69 (`var content = new GUIContent(...)` +
  `float h = body.CalcHeight(content, w)` for the actual draw).
- **Change:** hoist a single `GUIContent statsContent` + its `CalcHeight` to the top of the
  `if (stats != null)` region, reuse the same `content`/`h` for both the panel-height math (line 52
  `... + sh + ...`) and the draw at line 69. Build the `GUIContent` once per frame (reuse a field
  `GUIContent _statsContent` and set `.text`).
- **SAFETY (audit #11, BC warning):** **DO** the dedup; **DO NOT** throttle the panel — `fps/days/temp/
  pos` at lines 60–62 are legitimately per-frame; throttling them would be a behavior change. Only the
  duplicate `stats.Readout` measure is removed; the per-frame global bar stays per-frame.
- **VERIFY:** `check_compile_errors` → `play_game` → F2 shows the Dashboard; the "where you are"
  readout block renders at the same height/position as before (no clipping/overlap with the
  guild-count line). Optionally `get_worst_gc_frames` to confirm the ~60KB/frame duplicate alloc is
  gone. → `stop_game`.
- **Commit:** `analytics: Dashboard.OnGUI — measure stats.Readout once (kill the duplicate IMGUI alloc)`

## Task 0.2 — StatsScreen: drop the per-frame Debug.Log + throttle Build() + reuse one StringBuilder (audit #7/#8, QW)
- **Files/anchors:** `Assets/ProceduralWorld/Scripts/StatsScreen.cs` — the 5s `Debug.Log` at ~L26
  (4 string allocs, zero consumers), `Build()` ~L25/L29–56 runs every frame even when hidden.
- **Change:** delete (or `#if UNITY_EDITOR`-gate) the per-frame `Debug.Log`; throttle `Build()` to
  ~0.25–0.5s with a timer; reuse one `StringBuilder.Clear()` instead of re-allocating. `Readout` stays
  the same string contract Dashboard reads.
- **SAFETY:** behavior-preserving — `Readout`'s text is identical, only its rebuild cadence + the dead
  log change. Confirm `standalone=false` path (Dashboard folds it in) still reads a fresh `Readout`.
- **VERIFY:** `check_compile_errors` → `play_game` → F2 readout still updates as you move; no `[STATS]`
  spam in `get_unity_logs`. → `stop_game`.
- **Commit:** `analytics: StatsScreen — drop dead per-frame log, throttle Build, reuse SB`

## Task 0.3 — UnderwaterTint: sample once per Update, recompute alpha per-frame (audit #9, QW)
- **Files/anchors:** `Assets/ProceduralWorld/Scripts/UnderwaterTint.cs` — `sampler.Sample` called in
  `OnGUI` (twice/frame) ~L21.
- **Change:** move the `sampler.Sample` to `Update()`, cache the result; in `OnGUI` recompute only the
  depth-alpha from the live camera Y (cheap arithmetic, no sample).
- **SAFETY:** read-only; the tint value per frame is unchanged (same sample, same alpha formula), only
  the sample count drops.
- **VERIFY:** `check_compile_errors` → `play_game` → dive below sea level; the blue tint deepens with
  depth exactly as before. → `stop_game`.
- **Commit:** `analytics: UnderwaterTint — sample once/frame, recompute alpha from live camera Y`

## Task 0.4 — Minimap: Repaint-guard the OnGUI loop + cache Camera.main (audit #10, QW)
- **Files/anchors:** `Assets/ProceduralWorld/Scripts/Minimap.cs` — vent loop + trig rerun on the
  Layout pass in `OnGUI` ~L54–93.
- **Change:** guard the draw body with `if (Event.current.type != EventType.Repaint) return;` (after
  any layout-affecting work); cache `Camera.main`; precompute vent `v/worldSize` once.
- **SAFETY:** IMGUI Repaint-guard is the standard idiom; the minimap still draws every repaint, it just
  skips the duplicate Layout-pass work. No visual change.
- **VERIFY:** `check_compile_errors` → `play_game` → minimap renders with vent markers in the right
  places; markers track as you move. → `stop_game`.
- **Commit:** `analytics: Minimap — Repaint-guard the draw loop, cache Camera.main`

---

# PHASE 1 — Data spine + LOG + the gate (design §10.1)

Builds the read-only colony contract and the LOG tab. The C4 hot-loop gate is decided **here** (design
L5: don't retrofit it after Phase 4).

## Task 1.1 — `Ent.births` + `c.births++` in Reproduce (design §3 C3) [BC-adjacent: the one allowed sim write]
- **Files/anchors:** `OceanColony.cs` — `class Ent` field block (line 68, the `... public float
  bornTime;` record); `Reproduce(Ent c)` (line 743).
- **Change:** add `public int births;` to `Ent` (line 68). In `Reproduce`, after `c.energy *= 0.5f;`
  (line 745) add `c.births++;`. Child is constructed by `Add` (line 156) — `births` defaults to 0,
  fine.
- **SAFETY (design §11 C3):** `births` is one int, **never read by selection math** — it backs only the
  `MostFecund` notable (documented coarse). Order vs the energy split is irrelevant for an int. This is
  the ONLY new sim write the whole area introduces (invariant §14.5).
- **VERIFY:** `check_compile_errors` → `play_game` → run ~30s; no change in `[LIFE]`/`[METRICS]` D/R/S
  counts or lifespan vs baseline (`births` is unread so the sim is identical). → `stop_game`.
- **Commit:** `analytics: Ent.births counter (incremented in Reproduce; off the selection path)`

## Task 1.2 — `AnalyticsWanted` gate + `AnalyticsEpoch` clock + the death-enqueue (design §3, §14.6, C4)
- **Files/anchors:** `OceanColony.cs` — add fields near the other analytics state (after the event
  block ~line 785); `RecordDeath(Ent c, int cause)` (line 732) is the **one death funnel** (invariant
  §14.2).
- **Change:**
  - Add `public bool AnalyticsWanted { get; set; }` and `public int AnalyticsEpoch { get; private set; }`.
  - Add the death queue: `readonly List<int> notableDeaths = new List<int>(); const int DeathQCap = 4096;`.
  - In `RecordDeath`, **after** the existing counter/lifespan work (after line 740), append the gated
    O(1) enqueue:
    ```csharp
    if (AnalyticsWanted && notableDeaths.Count < DeathQCap) notableDeaths.Add(c.id);
    ```
- **SAFETY (design §11 C4, §13 caution):** the hot loop only **enqueues** an id, only when
  `AnalyticsWanted` — the expensive O(9) record-flip happens later in `DrainNotableDeaths` (Phase 4).
  Closed panel = zero new hot-loop cost. Cap the queue at `DeathQCap` and drop overflow (a missed flip
  is caught by the click-time liveness check, M1). **Don't** flip records in the hot loop.
- **VERIFY:** `check_compile_errors` → `play_game` → run; no behavior change (nothing consumes the
  queue/epoch yet). → `stop_game`.
- **Commit:** `analytics: AnalyticsWanted gate + AnalyticsEpoch clock + gated death-id enqueue (C4)`

## Task 1.3 — Ring-buffer log: `LogKind`/`LogEntry`/`EmitLog`/`LogCount`/`LogAt` + `Emit` rewired as a shim (design §3, §6 tab7, M4)
- **Files/anchors:** `OceanColony.cs` — existing `GEvent`/`Events`/`Emit` (lines 773–774, 785). The
  legacy `Emit` call sites are in `Log()` (lines 824, 831, 832, 835, 836).
- **Change:**
  - Add the ring buffer:
    ```csharp
    public enum LogKind { Info, Birth, Death, Bloom, Crash, Emerge, Extinct, Record, Milestone }
    public struct LogEntry { public float t, day; public LogKind kind; public int sev, linkId; public string disp; }
    public const int LogCap = 400;
    readonly LogEntry[] logBuf = new LogEntry[LogCap]; int logHead, logCount;
    public int LogCount => logCount;
    public LogEntry LogAt(int i) { int k = (logHead - logCount + i + LogCap * 2) % LogCap; return logBuf[k]; } // i=0 oldest..LogCount-1 newest
    public void EmitLog(LogKind kind, int sev, string msg, int linkId = -1) {
        float day = atmo != null ? atmo.WorldDays : 0f;
        // pre-format disp ONCE (colour by kind/sev): "day 12.4  RECORD  new fastest: ..."
        string col = LogColor(kind, sev);
        var le = new LogEntry { t = Time.time, day = day, kind = kind, sev = sev, linkId = linkId,
                                disp = $"<color=#67727f>day {day:F1}</color>  <color=#{col}>{kind.ToString().ToUpper()}</color>  {msg}" };
        logBuf[logHead] = le; logHead = (logHead + 1) % LogCap; if (logCount < LogCap) logCount++;
    }
    static string LogColor(LogKind k, int sev) => k switch {
        LogKind.Crash or LogKind.Extinct => "ff8080", LogKind.Bloom or LogKind.Emerge => "8cffa6",
        LogKind.Record => "9fe0ff", LogKind.Milestone => "ffd966", LogKind.Death => "ff9e4d", _ => "cdd6e0" };
    ```
  - Rewire the legacy `Emit(msg, cat)` (line 785) to a shim that maps `cat`→`LogKind`/`sev` and calls
    `EmitLog` (keep `Events`/`GEvent` for now so nothing else breaks; they can be retired later):
    ```csharp
    void Emit(string msg, int cat) {
        Events.Add(new GEvent { t = Time.time, msg = msg, cat = cat }); if (Events.Count > 120) Events.RemoveAt(0);
        LogKind k = cat == 1 ? LogKind.Bloom : cat == 2 ? LogKind.Death : cat == 3 ? LogKind.Crash : LogKind.Info;
        EmitLog(k, cat, msg);
    }
    ```
- **SAFETY (design §11 M4):** the legacy `Emit` call sites in `Log()` keep working and now also feed the
  ring **once** via the shim — they are NOT duplicated by any new detector yet (detectors land in Task
  2.x consolidated into the scan; until then `Emit` is the only writer). `disp` is formatted once
  (no per-frame `$"..."`).
- **VERIFY:** screen can't show it yet; verify the buffer fills: temporarily `Debug.Log(LogCount)` is
  unnecessary — instead VERIFY after Task 1.6 (LOG tab). Here just `check_compile_errors` → `play_game`
  → no exceptions, `[LIFE]`/EVENTS still emit. → `stop_game`.
- **Commit:** `analytics: ring-buffer log (LogKind/LogEntry/EmitLog) + Emit shim routes legacy events`

## Task 1.4 — Factor `WarpToPos` out of `WarpTo`; add `WarpToId` (design §3, M1)
- **Files/anchors:** `OceanColony.cs` — `WarpTo(string genus, string species)` (lines 879–903); the
  FPC-teleport block (lines 886–896).
- **Change:**
  - Extract the teleport body (lines 886–896) into `void WarpToPos(Vector3 targetPos)` (private) that
    takes the creature world-pos, computes `dst = targetPos + (0,1,-12)`, disables/re-enables the
    `CharacterController`, sets position + look. `WarpTo` calls `WarpToPos(c.pos)` on a name match.
  - Add `public bool WarpToId(int id)`: linear scan `pop` for `pop[i].id == id`; on hit
    `WarpToPos(pop[i].pos)` + `Debug.Log("[WARP] -> #id ...")` + return true; **return false if not
    found** (the authoritative click-time liveness check, M1).
- **SAFETY (design §11 M1, §9):** `Ent.id` is `nextId++` (line 160), never reused → no ABA. A false
  return is how a dead notable/outlier row is greyed at click time. Don't inflate `nearRadius` here
  (mirror `WarpTo`'s comment at lines 897–898 — landing ~12m in is enough).
- **VERIFY:** `check_compile_errors` → `play_game` → existing RADIATION click-warp still works (calls
  `WarpTo`). `WarpToId` is exercised in Phase 4. → `stop_game`.
- **Commit:** `analytics: factor WarpToPos; add WarpToId (false-return = click-time liveness, M1)`

## Task 1.5 — Graph: single-clock helpers — `Series.PushKeep`-friendly + `Graph.ValueAt` (design §5 Graph, H4)
- **Files/anchors:** `Graph.cs` — `Render`'s x-map (lines 32–34: `idx = (head - cnt + k + N*2) % N`,
  `x = cnt<=1 ? GW-1 : round(k/(cnt-1)*(GW-1))`).
- **Change:** add the inverse-map used by graph-hover (Phase 3 consumes it; land the pure function now):
  ```csharp
  // Inverts Render's x-map. cnt==0 -> false; cnt==1 -> the single sample for any x (H4 guards NaN at first open).
  public static bool ValueAt(Rect drawnTexRect, Series s, Vector2 mouse, out float v, out int sampleAgo) {
      v = 0f; sampleAgo = 0;
      if (s == null || s.cnt == 0) return false;
      if (s.cnt == 1) { v = s.buf[(s.head - 1 + N) % N]; sampleAgo = 0; return true; }
      float fx = Mathf.Clamp01((mouse.x - drawnTexRect.x) / Mathf.Max(drawnTexRect.width, 1e-3f));
      int k = Mathf.Clamp(Mathf.RoundToInt(fx * (s.cnt - 1)), 0, s.cnt - 1);
      int idx = (s.head - s.cnt + k + N * 2) % N;
      v = s.buf[idx]; sampleAgo = s.cnt - 1 - k; return true;
  }
  ```
- **SAFETY (design §11 H4):** the `cnt==0/1` guards prevent the first-open NaN/garbage. Pure function,
  no state change to `Series`.
- **VERIFY:** `check_compile_errors` (no runtime consumer yet) → quick `play_game` to confirm no
  compile regressions in the graphing path (graphs still draw on F3). → `stop_game`.
- **Commit:** `analytics: Graph.ValueAt inverts the x-map for hover (cnt<=1 guarded, H4)`

## Task 1.6 — Screen: `CachedText` infra + single-clock wiring + LOG tab (virtualized) (design §3, §7, §10.1)
- **Files/anchors:** `AnalyticsScreen.cs` — the screen-side timer (`Update` lines 61–72: `timer +=
  Time.unscaledDeltaTime; if (timer < sampleInterval) return; ... Sample();`), `ToggleShow` (74–80),
  the tab list (line 13), `OnGUI` tab dispatch (139–143).
- **Change:**
  - Add the `CachedText` primitive (design §7) as a nested `sealed class` (SB + `GUIContent` + `int
    stamp` + `Dirty/Begin/End`).
  - **Single clock (M5):** in `ToggleShow`, set `colony.AnalyticsWanted = show;`. **Remove the screen's
    own `timer`/`sampleInterval` sampling** from `Update` (delete lines 68–71). Add `LateUpdate()`:
    `if (colony != null && colony.AnalyticsEpoch != lastEpoch) { lastEpoch = colony.AnalyticsEpoch;
    PushSeries(); RebuildCachedText(); }`. **NOTE:** `PushSeries()` is the body of today's `Sample()`
    minus the LINQ getters it still reads — for Phase 1, keep `Sample()`'s existing
    `colony.Population/Drifters/...` pushes (those are O(1) or cheap getters) and route them through
    `LateUpdate`; the LINQ-heavy reads are replaced by `Snap` in Phase 2.
  - **Tab list:** expand `tabNames` to the 8-tab final order
    `{ "POPULATION","MORPHOLOGY","TRAITS","PLANTS","RADIATION","OUTLIERS","ECONOMY","LOG" }` (design §6).
    Add **Shift+Tab** back-cycle in `Update` (L2): `tab = (tab + (shift ? -1 : 1) + n) % n`.
  - **LOG tab (tab 7):** `DrawLog(x,y,w)` — `GUI.BeginScrollView` over `colony.LogCount`, newest-first,
    visible-row culling: `first = floor(scroll.y/rowH)`, `last = first + ceil(viewH/rowH)+1`; only those
    rows `GUI.Label(rect, colony.LogAt(LogCount-1-i).disp, lbl)`. Record lines (`linkId>=0`) are
    `GUI.Button`s → `colony.WarpToId(linkId)` (greys/no-ops on false). Wire `OnGUI` dispatch so tab 7 →
    `DrawLog`; route the not-yet-built tabs (1 MORPH, 3 PLANTS, 5 OUTLIERS) to a temporary "coming
    soon" stub so the tab bar is navigable. Keep existing POPULATION/TRAITS/RADIATION/ECONOMY draws on
    their new indices (0/2/4/6).
- **SAFETY (design §11 M5, §2):** **single source of truth** — the screen no longer has a 0.5s timer;
  it reacts to `AnalyticsEpoch`. Until Phase 2's `ScanPopulation` bumps the epoch, **temporarily** bump
  `AnalyticsEpoch` from a minimal colony sample tick so Phase 1 graphs/log update (add a tiny
  `SampleAnalytics(dt)` in `FixedUpdate` gated by `AnalyticsWanted` + a 0.5s timer that, for now, only
  `AnalyticsEpoch++` — Phase 2 fills it with the real scan). The LOG `disp` is pre-formatted (no
  per-frame `$"..."`); only culled visible rows are drawn (§7 scroll views).
- **VERIFY:** `check_compile_errors` → `play_game` → press **F3**: the 8 tabs are listed; **Tab** cycles
  forward, **Shift+Tab** back; open **LOG** → watch lines fill (births/deaths/genus-emerge events) and
  scroll; existing POPULATION/TRAITS/RADIATION/ECONOMY tabs still draw. Press F3 to close → confirm via
  `get_unity_logs` that no per-frame spam appears and (optionally `get_worst_gc_frames`) the per-frame
  alloc is bounded. → `stop_game`.
- **Commit:** `analytics: CachedText infra + single-clock (AnalyticsEpoch) wiring + virtualized LOG tab`

---

# PHASE 2 — Snapshot + MORPHOLOGY (design §10.2)

Moves the per-sample work into one manual O(N) pass and removes the LINQ hot path; adds the centerpiece
MORPHOLOGY tab.

## Task 2.1 — `EntSnap` + pooled `SnapInto` (design §5, §11 C5) [CARE]
- **Files/anchors:** `OceanColony.cs` — near the `Ent` class / analytics state. Uses Area-0
  `TrophyOf`/`Narrative.Name`.
- **Change:** add the `EntSnap` value type (design §5: `id,parts,gen,births,alive,vent,pos`, 14 floats,
  `float[] eff` length `F_Count`, `string name`). Add `void SnapInto(ref EntSnap dst, Ent c)` that
  copies the scalar fields + 14 floats **into the existing `dst.eff` buffer** (no `Clone()`), and
  rebuilds `dst.name = Narrative.Name(c.eff, c.carnivory)` **only when `dst.id != c.id`** before
  assigning `dst.id = c.id`.
- **SAFETY (design §11 C5, §14.1):** snapshots are **by value** — never hold an `Ent` (recycled via
  swap-remove at 587/600/614). `eff` is **pooled** (allocated once per slot at init by the Phase-4
  Outliers/Notables arrays); `SnapInto` copies in place and re-runs `Narrative.Name` only on identity
  change. **Don't** `eff.Clone()` per sample.
- **VERIFY:** no consumer yet; `check_compile_errors` → brief `play_game` (no behavior change). →
  `stop_game`.
- **Commit:** `analytics: EntSnap value type + pooled SnapInto (no per-sample Clone, C5)`

## Task 2.2 — `MorphAgg`/`Snapshot` + `ScanPopulation` one-pass + `Snap` accessor; cache Census/PlantCensus (design §3, §5, §8, M6)
- **Files/anchors:** `OceanColony.cs` — `Census()` (980), `PlantCensus()` (924), the LINQ HUD getters
  (`AvgCarnivory` 906, `AvgInvest` 972, `AvgMouth`/`AvgBulk` 919–920, `AvgEffAll` 970). The temporary
  `SampleAnalytics` stub from Task 1.6.
- **Change:**
  - Add `MorphAgg` (sums + computed properties, ratio-of-averages per design §5) and `Snapshot`
    (counts + `avgEff` reused buffer + `MorphAgg[4] guild` overall/drift/rift/detritivore). Add
    `public Snapshot Snap { get; private set; }` (or a readonly struct field with a getter).
  - Fill `SampleAnalytics(dt)` (gated `if (!AnalyticsWanted) return;` + 0.5s timer) to call
    `ScanPopulation()`: **one manual O(N) loop, zero LINQ/closures** over `pop` accumulating the 4
    guild `MorphAgg`s + `avgEff` sums + counts (pop/drifters/rifters/detritivores via `TrophyOf`,
    energy/carn/invest via Area-0 `InvestSum`). Divide once at the end (M6 ratio-of-averages:
    `SegSurf = sumParts/sumArea`). Then:
    `CensusCached = Census(); PlantCensusCached = PlantCensus();` (cached; screen reads, never
    re-runs). Bump `AnalyticsEpoch++` at the end (replacing the Task-1.6 stub increment).
  - Add `public List<Species> CensusCached { get; private set; }` and
    `public List<PlantSpecies> PlantCensusCached { get; private set; }`.
  - Add the per-sample delta counters needed by POPULATION (births/deaths-per-0.5s computed in the scan
    from `bornTotal/diedTotal/...` minus last-sample values — move the screen's `lastBorn/...` deltas
    (AnalyticsScreen lines 22, 86–88) into the colony scan so the rate is on the single clock).
- **SAFETY (design §8, §11 M6):** ratio-of-averages (sums ÷ once) — cheaper + more stable than
  per-entity division. `Census` still allocates ~S Species objects/sample (budgeted §8; the
  `Narrative.Name` memoization is Task 2.3). `PerBand` is sparse — that lands in Phase 5; for now
  `PlantCensus` is the existing sparse `step=cells/512` (line 928). **No per-frame** work added — all in
  the 0.5s scan.
- **VERIFY:** `check_compile_errors` → `play_game` → F3 POPULATION/TRAITS still show the same numbers as
  before (now sourced from `Snap`); `[METRICS]` line in `get_unity_logs` unchanged (the colony's own
  Log() is independent). Confirm graphs still advance on the 0.5s epoch. → `stop_game`.
- **Commit:** `analytics: ScanPopulation one-pass Snapshot + cached Census/PlantCensus (drops LINQ hot path)`

## Task 2.3 — Census: memoize `Narrative.Name` by quantized eff-signature (design §3, §11 C1, §13 risk) [CARE]
- **Files/anchors:** `OceanColony.cs` — `Census()` loop (lines 983–996), `Narrative.Name` call (986).
- **Change:** add a per-`Census` `Dictionary<long,string> nameMemo` keyed on a **quantized signature of
  exactly the fields `Narrative.Name` reads** (`eff[F_Photo]`, `eff[F_Chemo]`, `eff[F_Detritus]`,
  `carnivory`, and once Area 2 lands, `plan`), binned at the resolution `Name` discriminates. Look up /
  populate the memo instead of calling `Narrative.Name` per entity.
- **SAFETY (design §11 C1, §13 risk — the one correctness landmine):** the quantization must **not
  collide distinct Linnaean names** (false sharing → wrong genus). Quantize on the exact fields `Name`
  reads, at the bin resolution it uses (the dominant-trophy comparison + `carnivory > 0.4f` threshold +
  Dominant-epithet). **Verify in a debug pass:** assert the cached name equals a direct
  `Narrative.Name(...)` call for a sample of entities (`#if UNITY_EDITOR`), then remove the assert.
  Residual `~S` string allocs/sample is budgeted (§8), not claimed free.
- **VERIFY:** `check_compile_errors` → `play_game` → F3 RADIATION genus/species names match
  pre-memoization exactly (no wrong-genus rows); run several minutes across a radiation, confirm no
  name corruption; `get_worst_gc_frames` shows reduced per-sample string allocs. → `stop_game`.
- **Commit:** `analytics: memoize Narrative.Name in Census by quantized eff-signature (C1; collision-checked)`

## Task 2.4 — `MorphLink[6]` + `MorphFunction` accessor from LIVE FarTick fields (design §5, §6 tab1, §11 M2/M3) [CARE]
- **Files/anchors:** `OceanColony.cs` — the live public dials this reads: `mouthRef`/`mouthCapMax`
  (38), `sizeDefense` (41), `neutralDensity`/`buoyancyForce` (45), `metabolicRate` (24), `driftSpeed`
  (50), `effBenefit` (48). Fill in `ScanPopulation` (O(1), reads fields + `Snap` means).
- **Change:** add `MorphLink` struct (design §5) + `public MorphLink[] MorphFunction { get; }` (length
  6: mouth→feeding, bulk→defense, area→lift/drag, density→buoyancy, mass→metabolic burn, loco→cruise
  speed). `BuildMorphFunction()` (called in the scan) builds each `morph`/`function`/`funcVal`/`lo`/`hi`
  label by **interpolating the live fields** (e.g. defense `= 1 + sizeDefense*bulk`, buoyancy
  `= (neutralDensity - density)*buoyancyForce`, burn `= metabolicRate*mass`). The `pressure` field
  reads the opposing trend from `Snap` deltas (e.g. `pred −12%/min` from the predation-death rate).
- **SAFETY (design §11 M2):** **no hardcoded `2.5`/`0.7`** — every coefficient interpolates the live
  public field, so the map can't desync from behavior (invariant §14.3). **M3:** label the loco→speed
  row **"cruise speed (modeled)"** — `Ent.speed`/`swimProxy` is the far-field kinematic speed baked at
  birth (lines 163/764), not the near-field physical gait. **Area-2 dependency:** if `swimProxy` exists
  use it; else read `e.speed`/`Snap.guild[*].Speed` — the "modeled" label is correct either way.
- **VERIFY:** consumed by the MORPHOLOGY tab (Task 2.5) — verify there. Here `check_compile_errors` →
  brief `play_game` (no behavior change). → `stop_game`.
- **Commit:** `analytics: MorphFunction[6] map built from live FarTick fields (M2; cruise speed labeled modeled, M3)`

## Task 2.5 — MORPHOLOGY tab + switch POP/TRAITS/ECON to read `Snap` (design §6 tab1, §10.2) [CARE: M3 row cap]
- **Files/anchors:** `AnalyticsScreen.cs` — `SampleTraits`/`DrawTraits` (101–111, 171–179),
  `SampleEconomy`/`DrawEconomy`, `DrawPopulation` (162–169); the per-frame `$"..."` in `DrawTraits`
  (line 178) is the pattern to kill.
- **Change:**
  - Add `DrawMorphology(x,y,w)` (tab 1): Row0 body trends (`mass/bulk/mouth` from `Snap.guild[0]`) +
    form trends (`parts/area/segSurf`); Row1col0 density trend with a neutral-buoyancy reference line at
    `colony.neutralDensity`; **Row1col1 the morphology→function MAP** — one `CachedText` block rebuilt
    on `AnalyticsEpoch` from `colony.MorphFunction[6]` (each row: trait → function → opposing pressure).
    Per-guild toggle reads `Snap.guild[1..3]`.
  - Repoint `DrawPopulation`/`DrawTraits`/`DrawEconomy` to read `colony.Snap` (counts, `avgEff`, means)
    and pre-built `CachedText` for the "now:" block (replacing the line-178 per-frame interpolation,
    H3). New POPULATION graphs/series stay; the deltas now come from `Snap` (Task 2.2).
- **SAFETY (design §11 M3, §2):** the map labels use live coefficients (Task 2.4). The "now:" /
  morph-map text is `CachedText` rebuilt on the epoch edge — **zero per-frame `$"..."`** (H3). Cap any
  per-row enumeration; the map is a fixed 6 rows.
- **VERIFY:** `check_compile_errors` → `play_game` → F3 **MORPHOLOGY**: body/form trend graphs draw, the
  density reference line sits at `neutralDensity`, and the **function map shows live coefficients**
  (change `sizeDefense` in the inspector mid-run → the bulk→defense `×` value moves). POPULATION/TRAITS
  numbers match Phase-1. → `stop_game`.
- **Commit:** `analytics: MORPHOLOGY tab (live morph→function map) + POP/TRAITS/ECON read Snap (no per-frame $"")`

## Task 2.6 — Render only the ACTIVE tab; keep `Series.Push()` for ALL tabs (audit #12) [CARE/BC]
- **Files/anchors:** `AnalyticsScreen.cs` — `Sample()`/`PushSeries()` (the 12 `Graph.Render` +
  Census/PlantCensus, lines 82–121); the per-tab `Draw*` calls in `OnGUI`.
- **Change:** split push vs render. **`Series.Push()` runs for ALL tabs every epoch** (it drives
  `vmax` — design/audit #12 explicit). **Gate the `Graph.Render(tex,...)` texture rebuilds + any
  per-tab heavy read to the active tab only** (e.g. `if (tab==0) { Render txPop/txNiche/... }`). Census
  is already cached colony-side (Task 2.2), so the screen just reads `CensusCached` when RADIATION is
  active.
- **SAFETY (audit #12, CARE/BC):** **keep `Push()` for every series** so vmax/auto-scale is correct
  when you switch tabs; only the texture `Render` is gated. Off-screen tabs are ≤0.5s stale on open —
  acceptable and documented. Do NOT gate `Push`.
- **VERIFY:** `check_compile_errors` → `play_game` → F3, cycle all 8 tabs: each graph's vertical scale
  looks right immediately on switch (vmax preserved); `get_worst_cpu_frames` / `get_worst_gc_frames`
  show the 0.5s sample spike reduced (only one tab's textures rebuilt). → `stop_game`.
- **Commit:** `analytics: render only the active tab's textures; keep Series.Push for all (audit #12)`

---

# PHASE 3 — Hover everywhere (design §10.3)

## Task 3.1 — Extend `Species` with `avgMouth/avgBulk/avgArea/avgParts/avgAge` (design §3, §5, §11 H5)
- **Files/anchors:** `OceanColony.cs` — `class Species` (975–979), the `Census` accumulate loop (994)
  + divide loop (1001).
- **Change:** add `avgMouth, avgBulk, avgArea, avgParts, avgAge` to `Species`; accumulate in the loop
  (`s.avgMouth += c.mouth; s.avgBulk += c.bulk; s.avgArea += c.area; s.avgParts += c.parts; s.avgAge +=
  Time.time - c.bornTime;`) and divide by `n`.
- **SAFETY (design §11 H5):** `avgAge = Σ(Time.time - c.bornTime)/n` is the ONLY place per-species age
  exists — it backs the Lifespan OutDim species-extreme (Phase 4). **Area-2 note:** if Area 2 already
  added `avgFineness/avgSwimProxy/...` here, append alongside (don't duplicate).
- **VERIFY:** `check_compile_errors` → `play_game` → no behavior change; values appear in Phase-4
  OUTLIERS. → `stop_game`.
- **Commit:** `analytics: Species avgMouth/avgBulk/avgArea/avgParts/avgAge (backs Lifespan extreme, H5)`

## Task 3.2 — `DrawTip`/`DetailTip` (Dashboard idiom) — RADIATION animal hover keyed on species name (design §6 tab4, §7, §11 H2)
- **Files/anchors:** `AnalyticsScreen.cs` — `DrawRadiation` (197–218; today's per-frame `$"..."` rows
  at 208/215 are exactly what §2 forbids); `Dashboard.cs:48–70` is the `CalcSize`→`GUI.Box` template.
- **Change:**
  - One mouse capture per frame: `Vector2 mouse = Event.current.mousePosition;` (GUI space, no flip).
  - Pre-build each visible RADIATION row as a `CachedText` from `CensusCached`/`PlantCensusCached`,
    rebuilt on `AnalyticsEpoch`; `OnGUI` does `GUI.Button(rect, cached.content, small)` only (H3).
  - `DetailTip`: on hover over an animal row, build the detail `CachedText` (speed modeled, full
    `eff[14]` with senses broken out eye/nose/lateral/spark/baro via Area-0 `TraitSchema.Names`,
    density, gen, mass/bulk/mouth/parts/area from `Species` averages). **Stamp on the species'
    `genus+species` (plants: `name`)** via a `hoverNameBuilt` key, NOT the row index. `DrawTip` =
    `CalcSize` → clamp to screen → `GUI.Box`, ≤1 per frame.
- **SAFETY (design §11 H2, H3, §2):** the census re-sorts by count/frac every sample (lines 1004/944),
  so a **row-index** key would show stale detail or rebuild every sample — key on **name**. Click-warp
  also targets by name. **≤1 `CalcSize`/frame.** **Zero per-frame `$"..."`** — rows are `CachedText`.
- **VERIFY:** `check_compile_errors` → `play_game` → F3 **RADIATION**: hover an animal row → a detail
  box appears with full traits + senses; the box does NOT flicker when the list re-sorts (hold the
  mouse on one genus across a sample edge); `get_worst_gc_frames` shows no per-frame row alloc. →
  `stop_game`.
- **Commit:** `analytics: RADIATION rows as CachedText + DetailTip hover keyed on species name (H2/H3)`

## Task 3.3 — `DrawGraphHover` — crosshair + bubble keyed on sample column (design §6, §7, §11 H1) [uses Graph.ValueAt]
- **Files/anchors:** `AnalyticsScreen.cs` — every `Graph.Draw(...)` call (165–168, 174–176, 183,
  222–223) becomes `DrawGraphHover(...)`; `Graph.ValueAt` from Task 1.5.
- **Change:** add `DrawGraphHover(rect, tex, title, graphId, params (Series s, string name)[] lines)`:
  draw the graph (existing `Graph.Draw`); if `mouse` is in the texture sub-rect, draw a **1px
  white-texture crosshair** (zero alloc) and a hover bubble. The bubble `CachedText` is stamped with
  `(graphId<<16) | sampleAgo` (from `Graph.ValueAt`) — **rebuilds only when the integer sample column
  changes** (H1), showing e.g. `"7.5s ago · pop 1843 · drift 1100"`. Replace the bare `Graph.Draw`
  calls across POPULATION/MORPHOLOGY/TRAITS/PLANTS/ECONOMY graphs.
- **SAFETY (design §11 H1, H4, §13 latency caution):** the bubble key is the integer column, NOT pixels
  — no per-mouse-move alloc, no rebuild when the mouse holds still. `Graph.ValueAt` guards `cnt==0/1`
  (first-open shows no garbage). The single-clock means the first frame after open may show empty graphs
  until the first scan (≤0.5s) — acceptable, guarded.
- **VERIFY:** `check_compile_errors` → `play_game` → F3 **POPULATION**: hover the total-pop graph → a
  1px crosshair + a bubble showing "N s ago · pop …"; move along the x-axis → the value tracks the
  sample under the cursor; hold still → no flicker; first-open (cnt 0→1) shows no NaN. →
  `stop_game`.
- **Commit:** `analytics: DrawGraphHover crosshair + value bubble keyed on sample column (H1, via ValueAt)`

---

# PHASE 4 — OUTLIERS & NOTABLE (design §10.4)

## Task 4.1 — `OutDim`/`Outliers[7]` (pooled) refreshed in the scan (design §5, §6 tab5, §11 C5)
- **Files/anchors:** `OceanColony.cs` — `ScanPopulation` (Task 2.2). Uses pooled `EntSnap` (Task 2.1).
- **Change:** add `public enum OutDim { Speed, Mass, Bulk, Mouth, Lifespan, Generation, Carnivory }`
  and `public EntSnap[] Outliers { get; }` (length 7, **`eff` buffers allocated once at init**). In the
  scan's O(N) pass, track the current-population max per dimension; after the pass `SnapInto(ref
  Outliers[k], bestEnt[k])` into the **pooled** slot.
- **SAFETY (design §11 C5):** pooled `eff` — `SnapInto` copies in place, re-runs `Narrative.Name` only
  on id change. No per-sample `Clone()`. **Area-2 note:** Speed dim reads `e.swimProxy` if present else
  `e.speed`.
- **VERIFY:** consumed by Task 4.4 tab; here `check_compile_errors` → brief `play_game`. → `stop_game`.
- **Commit:** `analytics: OutDim + pooled Outliers[7] refreshed in ScanPopulation (C5)`

## Task 4.2 — `Notable`/`NotableRec[9]` + persistence + `NotableEpoch` + records→log (design §5, §9, §11 C3)
- **Files/anchors:** `OceanColony.cs` — `ScanPopulation`; `EmitLog` (Task 1.3); pooled `EntSnap`.
- **Change:** add `public enum Notable { Oldest, Fastest, Biggest, MostArmored, MostFecund, Deepest,
  ApexHunter, FirstOfGenus, FirstPredator }` (9), `NotableRec` struct (`set, snap, score, why,
  recordedAt`), `public NotableRec[] Notables { get; }` (pooled `snap.eff`), `public int NotableEpoch {
  get; private set; }`. In the scan, for each dimension compare the best living candidate to stored
  `score`; on a beat: `SnapInto(ref Notables[k].snap, c)`, set `score/why/recordedAt`, bump
  `NotableEpoch`, and `EmitLog(LogKind.Record, sev, why, linkId: c.id)`.
- **SAFETY (design §11 C3, §9):** records snapshot **by value** (never hold an `Ent`); warp by `id`.
  **`MostFecund` is coarse** — scores on `births` with `gen`/`age` tiebreaks (documented in-tab;
  low-resolution early when most die at births 0–2). `NotableEpoch` bumps **only** when a record
  changes (the screen's rebuild trigger).
- **VERIFY:** consumed by Task 4.4; `check_compile_errors` → `play_game` → LOG tab shows `RECORD`
  lines appearing (clickable) as records break. → `stop_game`.
- **Commit:** `analytics: Notable[9] persistent records + NotableEpoch + RECORD log lines (C3 coarse fecund)`

## Task 4.3 — `DrainNotableDeaths` flips `alive` on the sample edge (design §3, §9, §11 C4) [CARE]
- **Files/anchors:** `OceanColony.cs` — `ScanPopulation` (call it there, once/sample); the
  `notableDeaths` queue (Task 1.2); `Notables` (Task 4.2).
- **Change:** add `void DrainNotableDeaths()`: for each queued dead `id`, for each of the 9 `Notables`,
  if `Notables[k].snap.id == id` set `Notables[k].snap.alive = false`. Clear the queue. Call it at the
  top of `ScanPopulation` (before the records are re-evaluated). O(deaths × 9), once/sample.
- **SAFETY (design §11 C4, M1, §13 churn caution):** the **flip happens here, gated** — the hot loop
  only enqueued (Task 1.2). At 200+ deaths/s the queue can grow within a 0.5s window; the drain clears
  it each sample; overflow past `DeathQCap` is dropped and caught by the **click-time liveness check**
  (`WarpToId` false return, M1) so correctness holds. Closed-panel deaths (enqueue skipped) leave
  `alive` stale → also caught at click time.
- **VERIFY:** `check_compile_errors` → `play_game` → in the (next-task) OUTLIERS/NOTABLE tab, let a
  recorded notable die → its row greys; clicking a stale/dead row no-ops (no warp to nothing). →
  `stop_game`.
- **Commit:** `analytics: DrainNotableDeaths flips alive on the sample edge (C4; click-time liveness backstop)`

## Task 4.4 — OUTLIERS & NOTABLE tab (lazy click-time liveness) (design §6 tab5, §11 M1)
- **Files/anchors:** `AnalyticsScreen.cs` — add `DrawOutliers(x,y,w)` (tab 5). Reads `colony.Outliers`,
  `colony.Notables`, `colony.CensusCached` (species extremes).
- **Change:** two columns. **Left OUTLIERS** — 7 rows from `Outliers[]` (`FASTEST · <name> · 2.8 m/s
  [gen 9, mass 1.9] → fly`, `WarpToId`); alongside in dim text the **species extreme** = max of the
  matching `Species.avg*` over `CensusCached` (warp via the species name — `WarpTo(genus, species)` now,
  `WarpTo(genus, species, plan)` once Area 2 lands; `avgAge` backs Lifespan, H5). **Right NOTABLE** — 9
  rows from `Notables[]`, strings rebuilt only on `NotableEpoch`; living rows → `WarpToId`; **if
  `WarpToId` returns false, grey the row lazily at click time** (M1); dead rows greyed with `lived to
  gen N, <why>`. Note the coarse `MostFecund` (C3) in dim text.
- **SAFETY (design §11 M1):** liveness is decided by `WarpToId`'s return **at click time** — a creature
  that died while the panel was closed can't warp to nothing. Row strings rebuild only on
  `NotableEpoch` (no per-frame `$"..."`). **Area-2 warp swap:** the species-extreme warp uses the 2-key
  `WarpTo` until Area 2's 3-key overload + `s.plan` land, then swap (one line, §7.3 fix L4).
- **VERIFY:** `check_compile_errors` → `play_game` → F3 **OUTLIERS**: left shows live extremes (fastest/
  biggest/…) with working `→ fly`; right shows the persistent hall-of-fame; let a notable die → its row
  greys; click a dead row → no warp. → `stop_game`.
- **Commit:** `analytics: OUTLIERS & NOTABLE tab — pooled extremes + persistent records + lazy liveness (M1)`

## Task 4.5 — Event detectors consolidated into the scan (spike/crash/milestone/emerge/extinct) (design §3, §11 M4) [CARE]
- **Files/anchors:** `OceanColony.cs` — today's detectors live in `Log()` (8s timer): genus
  emerge/extinct (831–832), drifter/rifter extinct (835–836), birth-spike (`SampleBirthRate`
  221–224), and `prevD/prevR` (775)/`knownGenera` (784).
- **Change:** move the population spike/crash/milestone/emerge/extinct detection into `ScanPopulation`
  (0.5s edge), emitting via `EmitLog` with the §6-tab7 taxonomy (`pop ≥ 1.5×prev & >200` spike;
  `pop ≤ 0.6×prev & prev>100` crash; first predator / gen-N / first deep colonist milestones; genera
  emerge/extinct from `CensusCached`). `prevPop`/`prevD`/`prevR`/`knownGenera` are read+written by
  **exactly one path** (the scan).
- **SAFETY (design §11 M4 — dual-cadence hazard):** the existing `Log()`/`Emit` calls must NOT
  double-emit with the new detectors. Resolution: route legacy `Emit` (Task 1.3 shim) and the new scan
  detectors so each event has **one writer** — move the genus/extinct detection OUT of `Log()` into the
  scan (delete the `Log()` copies at 831–832/835–836), keep `Log()`'s `[LIFE]`/`[PLANT]`/`[METRICS]`
  console lines (those are console diagnostics, not the ring buffer). `knownGenera`/`prevD`/`prevR`
  become scan-owned. Verify no event appears twice in the LOG tab.
- **VERIFY:** `check_compile_errors` → `play_game` → F3 LOG: a bloom/crash shows once (not twice); kill
  a guild (DebugSeed* helpers) → exactly one `EXTINCT` line; a new genus → one `EMERGE`. Console
  `[LIFE]`/`[METRICS]` still print on the 8s timer. → `stop_game`.
- **Commit:** `analytics: consolidate spike/crash/milestone/emerge/extinct detectors into the scan (M4 single-writer)`

---

# PHASE 5 — PLANTS + trim ECONOMY (design §10.5)

## Task 5.1 — PlanktonField: `BandStats`/`PerBand()` (sparse) + `BandName` + `AverageStructure/Growth/Disperse` (design §5 PlanktonField, §11 H6)
- **Files/anchors:** `PlanktonField.cs` — `AverageTough/Toxic/Light` (194–196) are the mirror template;
  `BandDepth` (41), `IsOcean` (43), `StrainEffCopy` (185), `Cells`/`Bands` (39–40); `PlantCensus`'s
  `step = cells/512` (OceanColony line 928) is the sparse-sample precedent.
- **Change:** add `public struct BandStats { int band; float depth,biomass,frac,light,structure,tough,
  toxic,growth; string dominant; float[] domEff; }`; `public BandStats[] PerBand()` — ocean-masked,
  biomass-weighted, **sparse `step = cells/512`** per band; `public string BandName(int band)` —
  depth-derived (`<40 surface`, `<90 mid`, else `deep`; a land branch for negative depth is L4
  forward-compat); `public float AverageStructure()/AverageGrowth()/AverageDisperse()` mirroring
  `AverageTough` (weighted by biomass over the P_Structure/P_Growth/P_Disperse columns).
- **SAFETY (design §11 H6):** `PerBand` is **sparse** (`step = cells/512`, was a 196k-cell full scan) —
  matching `PlantCensus`. The sparse bias jitters when a band is near-empty (acceptable HUD aggregate,
  not a sim value, §13). `BandName` derives from depth, never hardcodes 3 (forward-compat, §12).
- **VERIFY:** consumed by Task 5.3; `check_compile_errors` → brief `play_game`; optionally `Debug.Log`
  one `PerBand()` to confirm sane biomass shares per band, then remove. → `stop_game`.
- **Commit:** `analytics: PlanktonField PerBand (sparse) + BandName + AverageStructure/Growth/Disperse (H6)`

## Task 5.2 — Colony: `PlantBands[]`/`PlantBandCount`/`VentBiomass` filled in the scan; `WarpToPlant` reads the cache (design §3, §5, §11 C2)
- **Files/anchors:** `OceanColony.cs` — `ScanPopulation` (Task 2.2); `WarpToPlant(string name)`
  (949–969) currently calls `PlantCensus()` (line 951); `ventMat.AvgBiomass()` (line 803 precedent).
- **Change:** add `public PlanktonField.BandStats[] PlantBands { get; }`, `public int PlantBandCount =>
  plankton.Bands`, `public float VentBiomass => ventMat != null ? ventMat.AvgBiomass() : 0f`. In the
  scan: `PlantBands = plankton.PerBand();`. **Rewire `WarpToPlant` to read `PlantCensusCached`** instead
  of calling `PlantCensus()` (line 951 → iterate `PlantCensusCached`).
- **SAFETY (design §11 C2):** `WarpToPlant` no longer re-runs the O(512×bands) census — reads the cache
  (Task 2.2). Keep the existing `nearRadius` bump (line 964) + warp-to-cell behavior.
- **VERIFY:** `check_compile_errors` → `play_game` → F3 RADIATION → click a plant → still warps to that
  genus's water (now via the cache, no re-census). `get_worst_cpu_frames` shows the click no longer
  spikes a census. → `stop_game`.
- **Commit:** `analytics: PlantBands/VentBiomass in scan; WarpToPlant reads PlantCensusCached (C2)`

## Task 5.3 — PLANTS tab (band breakdown + per-genus hover + depth profile) (design §6 tab3, §12) [CARE: M3 row cap]
- **Files/anchors:** `AnalyticsScreen.cs` — add `DrawPlants(x,y,w)` (tab 3). Reads
  `colony.PlantBands`, `colony.PlantCensusCached`, `colony.AverageLight/Tough/Toxic/Structure/Growth`.
- **Change:** Row0 — plant-trait trends (`light/tough/toxic/structure/growth`) | **band-breakdown
  bars** from `PlantBands[]` (per-band biomass share + light/tough/toxic swatches). Row1 — per-genus
  table from `PlantCensusCached` (top-N by frac, M3): hover → 6 traits + `BandName(band)` + `frac` +
  click `WarpToPlant` (cache, C2); a depth-profile column diagram (`PlantBands[].biomass` by `depth`).
  Rows are `CachedText` rebuilt on `AnalyticsEpoch`; hover keyed on plant `name` (H2). Use
  `DrawGraphHover` for the trend graphs.
- **SAFETY (design §11 M3, H2, §12):** cap the genus table to **top-N by abundance** (mirroring the
  `i < 5` plant slice). Hover keyed on **name** not row index (H2). The depth-profile is band-indexed
  so benthic/land bands appear without a renderer change (§12 forward-compat).
- **VERIFY:** `check_compile_errors` → `play_game` → F3 **PLANTS**: trend graphs + band-breakdown bars
  draw; the per-genus table lists top genera; hover a genus → 6 traits + band + share; click → warps to
  that plant's water. → `stop_game`.
- **Commit:** `analytics: PLANTS tab — band breakdown + per-genus hover + depth profile (top-N, H2)`

## Task 5.4 — ECONOMY tab slimmed: producers + read-only supply-vs-demand `[CAP]` readout (design §6 tab6) [Area-1 dependency]
- **Files/anchors:** `AnalyticsScreen.cs` — `DrawEconomy`/`SampleEconomy` (113–120, 219–224); plant
  defense graphs currently here move to PLANTS (Task 5.3).
- **Change:** slim ECONOMY (tab 6) to **producers** (plankton / snow / `colony.VentBiomass`) + a
  **read-only supply-vs-demand readout**: `Snap.pop` consumers vs total producer biomass — the
  carrying-capacity *story*, not the cap. Surface the Area-1 `[CAP]` per-guild `intake/metabolism` via a
  new read-only accessor `public float[] CapRatios` (drift/rift/snow; from the data-tier scan) so the
  screen can **validate the economy** (should cluster ≈1.0 at equilibrium). Remove the plant-defense
  graphs (moved to PLANTS).
- **SAFETY / Area-1 dependency:** the `[CAP]` ratios + `productivityScale`/`kBlend` are **Area-1
  (carrying-cap design §A)** outputs. Write `CapRatios` to read the Area-1 per-guild accumulators if
  present, else **return a `-1` sentinel and render "—"** so this task ships before/after Area 1
  without breaking. (The economy effort owns the actual cap; analytics only displays it.)
- **VERIFY:** `check_compile_errors` → `play_game` → F3 **ECONOMY**: producer graphs + supply/demand
  readout draw; if Area 1 landed, the per-guild intake/metabolism ratios show near 1.0 and track
  `productivityScale`; if not, they show "—" (no error). → `stop_game`.
- **Commit:** `analytics: slim ECONOMY to producers + supply/demand + [CAP] ratio readout (Area-1 validation)`

---

# FINAL — full-panel soak (no economy coupling here)

## Task F.1 — End-to-end verification pass + invariant audit (design §14)
- **Files/anchors:** all of the above.
- **Change:** none (verification only). Confirm the design's hard invariants (§14): (1) snapshots by
  `EntSnap` only; (2) `RecordDeath` the one funnel, only new hot-loop work the gated id enqueue;
  (3) all morph→function labels read live fields; (4) per-frame zero `$"..."`/LINQ/O(N), ≤1 `CalcSize`;
  (5) only new sim write is `Ent.births++`; (6) `AnalyticsWanted==false` ⇒ zero subsystem cost.
- **VERIFY:** `check_compile_errors` → `play_game` → cycle all 8 tabs (POPULATION · MORPHOLOGY · TRAITS
  · PLANTS · RADIATION · OUTLIERS · ECONOMY · LOG); hover graphs + rows; warp from RADIATION/OUTLIERS/
  LOG record lines; close F3 and run 60s → `get_worst_gc_frames` confirms **closed-panel = no analytics
  cost** and **open-panel per-frame GC is below today's baseline** (the thesis, §1/§8). `[LIFE]`/
  `[METRICS]`/`[CAP]` D-R-S counts + lifespan match the pre-overhaul baseline (read-only invariant). →
  `stop_game`.
- **Commit:** `analytics: full-panel soak — invariants hold, per-frame GC below baseline, sim read-only`

---

## Notes for the implementer
- Re-confirm every line anchor against the **live** source at execution time — the data-tier and
  evolution-of-form areas land first and will have shifted line numbers in `OceanColony.cs`.
- Where this plan and Area 2 both touch `Species`/`Census`/`WarpTo`, **append, don't duplicate** — Area
  2's `(genus, species, plan)` key and `avgFineness/avgSwimProxy/...` accumulators are additive to the
  ones here (Task 3.1).
- All new screen dials use **code defaults**; the only serialized colony field touched is none new (the
  gate/epoch are properties, not inspector dials). `Ent.births` is internal state.
</content>
</invoke>
