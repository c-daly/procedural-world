# AnalyticsScreen Overhaul — Final Design

Status: spec-ready (supersedes the 2026-06-22 brainstorming draft `2026-06-22-analytics-screen-design.md`)
Branch: `trait-architecture`
Scope: analytics/readout only — must not change sim behavior (the sole new write is `Ent.births++`).

This is the final, code-verified design. Every constant, line anchor, and signature below was checked
against the live source (`OceanColony.cs` 1009 lines, `Graph.cs`, `PlanktonField.cs`, `AnalyticsScreen.cs`,
`Dashboard.cs`). All blockers and majors from the adversarial review are resolved inline and called out
in section 11 (Resolved defects).

---

## 1. Goal

Turn the F3 analytics screen from a 5-tab time-series viewer into the sim's full readout surface, covering
the owner's nine requirements, while *reducing* per-frame GC below today's baseline.

The thesis the screen must make legible: **morphology earns its keep** — body traits (mass, mouth, bulk,
density, surface area, gait genes) map to functional capacities (feeding, defense, buoyancy, crush survival,
metabolic cost, speed) under measurable selection pressure. The MORPHOLOGY tab makes that causal wiring
visible with the sim's *live* coefficients, so the readout can never drift from behavior.

Requirements (owner): (1) scrollable log/history; (2) hover animal → full detail; (3) hover plant genus →
6 traits + band + share + warp; (4) more plant views (trends + band breakdown); (5) hover graph → value
under cursor; (6) outliers (extreme individuals + species, warp-to-able); (7) notable individuals,
persistent + warp-to; (8) speed and hidden fields surfaced; (9) morphology trends + morphology→function map.

---

## 2. The single load-bearing rule

> Strings, `GUIContent`s, and O(N) scans are produced on the **0.5s sample edge** (or on a hover-target
> change, keyed on a *stable identity*), **never on a bare repaint**. `OnGUI` only consumes cached content.

Two corollaries enforced throughout:
- **No `$"..."` interpolation in any draw loop.** Today's RADIATION/TRAITS code interpolates per row per
  frame (`AnalyticsScreen.cs:208,215`); that pattern must not survive into the new tabs or the overhaul makes
  GC *worse* (more rows). Every visible row is a pre-built `CachedText`; `OnGUI` does `GUI.Button(rect,
  cached.content, style)` only.
- **Hover/graph tips are keyed on integer/string identity, not pixels or row index.** A tip rebuilds only
  when the *sample column index* (graphs) or *species name* (rows) under the cursor changes — never every
  frame the mouse moves, never on a list re-sort.

---

## 3. Architecture

```
                    OceanColony (DATA + RECORD-KEEPING)
   ┌──────────────────────────────────────────────────────────────────┐
   │ FixedUpdate → FarTick(dt)                                          │
   │   RecordDeath(c,cause)  (hot loop, lines 587/600/614→732)          │
   │      • cause counters + lifespan  (UNCHANGED, always runs)         │
   │      • if AnalyticsWanted: notableDeaths.Add(c.id)  [O(1) enqueue] │  ← C4 fix: hot loop only enqueues
   │                                                                    │
   │ FixedUpdate → SampleAnalytics(dt)  [NEW, gated]                    │
   │   if !AnalyticsWanted: return         (zero subsystem cost closed) │
   │   if timer < 0.5s: return                                          │
   │   ScanPopulation():  ONE manual O(N) pass over pop, zero LINQ      │
   │      • Snapshot   (4-guild morph + trait means)                    │
   │      • Outliers[7] (current extremes, into a POOLED EntSnap[7])    │  ← C5 fix: pooled, no per-sample Clone
   │      • Notables[9] (persistent records, EntSnap by value)         │
   │   DrainNotableDeaths()  (flip alive=false for queued dead ids)     │  ← C4 fix: flip happens here, gated
   │   BuildMorphFunction()  (O(1), from LIVE FarTick fields)          │  ← M2 fix: reads fields, no literals
   │   CensusCached = Census(); PlantCensusCached = PlantCensus()       │  (cached; screen never re-runs them)
   │   PlantBands = plankton.PerBand()  (SPARSE-sampled)                │  ← H6 fix: step = cells/512
   │   detect spike/crash/milestone → EmitLog(...)                      │
   │   AnalyticsEpoch++;  (NotableEpoch++ iff a record changed)         │
   │                                                                    │
   │ Reproduce(c): c.births++   (one int, not read by selection)        │  ← C3
   │ EmitLog(kind,sev,msg,linkId) → ring buffer LogEntry[400]  (O(1))   │
   │ Emit(msg,cat) → shim → EmitLog (legacy call sites keep working)    │
   │ WarpToId(id) / WarpToPos(v3)  (factored from WarpTo)               │
   │ WarpToPlant(name): reads PlantCensusCached  (no re-census)         │  ← C2 fix
   └──────────────────────────────────────────────────────────────────┘
                              │ screen reads cached structs/arrays only
                              ▼
                    AnalyticsScreen (VIEWS — IMGUI)
   ┌──────────────────────────────────────────────────────────────────┐
   │ Update(): F3 toggle → colony.AnalyticsWanted = show; Tab/Shift+Tab │
   │           NO independent sample timer.                             │  ← M5 fix: single source of truth
   │ LateUpdate(): if AnalyticsEpoch changed → PushSeries()+RebuildText │  ← M5: graphs pushed on epoch edge
   │ OnGUI(): one mouse capture; draw cached textures + cached strings; │
   │          Rect.Contains hit-tests; ≤1 tooltip CalcSize; 1px crosshair│
   └──────────────────────────────────────────────────────────────────┘
```

`AnalyticsEpoch` is the **single clock**. The colony samples on its FixedUpdate-driven 0.5s timer and bumps
the epoch; the screen pushes `Graph.Series` and rebuilds cached strings only when the epoch advances. There is
no second timer, so graphs and the snapshot can never disagree (M5).

---

## 4. Files touched

| File | Changes |
|---|---|
| `Assets\ProceduralWorld\Scripts\Life\OceanColony.cs` | `Ent.births` (+`c.births++` in `Reproduce`); `EntSnap` + pooled `SnapInto`; `Snapshot`/`MorphAgg[4]`; `MorphLink[6]` from live fields; `OutDim`/`Outliers[7]` (pooled); `Notable`/`NotableRec[9]` + persistence + queued death-flip; `SampleAnalytics`/`ScanPopulation`/`DrainNotableDeaths`; `AnalyticsWanted`/`AnalyticsEpoch`/`NotableEpoch`; `CensusCached`/`PlantCensusCached`/`PlantBands`/`VentBiomass`; ring-buffer log (`LogKind`,`LogEntry`,`LogCap=400`,`EmitLog`,`LogCount`,`LogAt`) with `Emit` rewired as shim; spike/crash/milestone detectors consolidated into `ScanPopulation`; `WarpToId`/`WarpToPos` (factor `WarpTo`); `WarpToPlant` reads cache; `Species` extended (`avgMouth/avgBulk/avgArea/avgParts/avgAge`); `Census` memoizes `Narrative.Name` by quantized eff-signature. |
| `Assets\ProceduralWorld\Scripts\PlanktonField.cs` | `BandStats` + `PerBand()` (sparse, step=cells/512); `BandName(int)` (depth-derived); `AverageStructure/Growth/Disperse()` (mirror `AverageTough`). |
| `Assets\ProceduralWorld\Scripts\Graph.cs` | `ValueAt(Rect, Series, Vector2, out float, out int sampleAgo)` — inverts the x-map; guards `cnt==0/1`. |
| `Assets\ProceduralWorld\Scripts\AnalyticsScreen.cs` | 8 tabs; `CachedText` infra; `DrawTip`/`DrawGraphHover`/`SampleUnderCursor`; `DetailTip`; hover/scroll state; log + radiation/notable scroll virtualization. |
| `Assets\ProceduralWorld\Scripts\Dashboard.cs` | Unchanged (its `CalcHeight`/`GUIContent` inspect panel, lines 48–70, is the `DrawTip` template). |
| `Assets\ProceduralWorld\Scripts\Life\Narrative.cs` | Unchanged (`Name`/`Describe`/`NamePlant` reused). |

---

## 5. Data API (the colony / field contract)

### OceanColony additions

```csharp
// --- snapshot value type (survives Ent swap-remove recycling at 587/600/614) ---
public struct EntSnap {
    public int   id, parts, gen, births;
    public bool  alive, vent;
    public Vector3 pos;
    public float energy, mass, area, carnivory, integrity, density, mouth, bulk, speed, age;
    public float[] eff;     // length F_Count; POOLED per slot — copied into, never Clone()'d (C5)
    public string name;     // Narrative.Name, built once when this slot's identity changes
}
// Pooled: Outliers[i].eff and Notables[i].snap.eff are allocated ONCE at init; SnapInto(ref dst, c)
// copies fields + 14 floats into dst.eff and only re-runs Narrative.Name when dst.id != c.id.

// --- per-sample snapshot (replaces the LINQ getters in the hot path) ---
public struct MorphAgg {     // ratio-of-averages: accumulate sums, divide once at the end (M6)
    public int count;
    public float sumMass, sumParts, sumArea, sumDensity, sumBulk, sumMouth,
                 sumCarn, sumGen, sumSpeed, sumEnergy, sumIntegrity, sumAge;
    public float Mass, Parts, Area, Density, Bulk, Mouth, Carn, Gen, Speed,
                 Energy, Integrity, Age, SegSurf;   // SegSurf = sumParts/sumArea (ratio-of-avgs)
}
public struct Snapshot {
    public int pop, drifters, rifters, detritivores, births, deaths, starved, predDied, crushDied;
    public float avgEnergy, avgCarn, maxCarn, avgInvest, driftMass, riftMass;
    public float[]   avgEff;     // length F_Count, reused buffer
    public MorphAgg[] guild;     // [0]=overall [1]=drift [2]=rift [3]=detritivore
}
public Snapshot Snap { get; }    // valid after each sample; screen reads, never mutates

// --- morphology → function map (O(1); funcVals computed from LIVE FarTick fields, never literals) ---
public struct MorphLink {
    public string morph;     // pre-built label incl. live coefficients (M2), e.g. "bulk 0.38 → 1+2.5·bulk"
    public string function;  // "predation defense"
    public float  morphVal, funcVal, lo, hi;   // funcVal in display units; lo/hi for a bar
    public string pressure;  // opposing trend, e.g. "pred −12%/min" (read from sPred delta)
}
public MorphLink[] MorphFunction { get; }   // length 6

// --- outliers: current-population extremes, one pooled EntSnap per dimension ---
public enum OutDim { Speed, Mass, Bulk, Mouth, Lifespan, Generation, Carnivory }   // 7
public EntSnap[] Outliers { get; }   // length 7; refreshed every sample into pooled slots

// --- notables: persistent records (survive death via the alive flag) ---
public enum Notable { Oldest, Fastest, Biggest, MostArmored, MostFecund,
                      Deepest, ApexHunter, FirstOfGenus, FirstPredator }            // 9
public struct NotableRec {
    public bool set; public EntSnap snap; public float score; public string why; public float recordedAt;
}
public NotableRec[] Notables { get; }
public int NotableEpoch { get; }   // bumps only when a record changes (screen's rebuild trigger)

// --- log ring buffer (a few hundred; O(1) push, no RemoveAt(0)) ---
public enum LogKind { Info, Birth, Death, Bloom, Crash, Emerge, Extinct, Record, Milestone }
public struct LogEntry { public float t, day; public LogKind kind; public int sev, linkId; public string disp; }
public const int LogCap = 400;
public int  LogCount { get; }      // entries currently kept (<= LogCap)
public LogEntry LogAt(int i);      // i=0 oldest kept .. LogCount-1 newest; screen iterates the visible slice
public void EmitLog(LogKind kind, int sev, string msg, int linkId = -1);  // pre-formats disp once

// --- plant band breakdown (filled in ScanPopulation; forward-compat label count) ---
public PlanktonField.BandStats[] PlantBands { get; }
public int   PlantBandCount { get; }   // = plankton.Bands
public float VentBiomass   { get; }    // ventMat?.AvgBiomass() ?? 0

// --- cached census (refreshed per sample; screen reads, never triggers a rebuild) ---
public List<Species>       CensusCached      { get; }
public List<PlantSpecies>  PlantCensusCached { get; }

// --- control + warp ---
public bool AnalyticsWanted { get; set; }   // screen sets in ToggleShow; gates SampleAnalytics + death enqueue
public int  AnalyticsEpoch  { get; }        // bumps each completed scan (single clock)
public bool WarpToId(int id);               // O(N) find-by-id; returns false if dead → screen marks row dead (M1)
// WarpToPos(Vector3) is private; factored from WarpTo and reused by WarpTo/WarpToId/WarpToPlant.
```

Plus:
- `Ent`: add `public int births;` and increment `c.births++` in `Reproduce` (`OceanColony.cs:743`), before
  the energy split (order is irrelevant for an int; does not touch selection math).
- `Species`: add `avgMouth, avgBulk, avgArea, avgParts, avgAge`, accumulated in the existing `Census` loop
  (lines 994/1001). `avgAge` accumulates `Time.time - c.bornTime` (the only place per-species age exists — H5).
- `Census`: memoize `Narrative.Name` keyed on a quantized eff signature so repeated genera don't re-allocate a
  string per entity (C1). Budget the residual honestly (section 8).

### PlanktonField additions

```csharp
public struct BandStats {
    public int band; public float depth, biomass, frac, light, structure, tough, toxic, growth;
    public string dominant; public float[] domEff;
}
public BandStats[] PerBand();      // length Bands; ocean-masked, biomass-weighted; SPARSE step=cells/512 (H6)
public string BandName(int band);  // depth-derived: <40 surface, <90 mid, else deep (land plants add a branch — L4)
public float AverageStructure();   // weighted-avg, mirrors AverageTough
public float AverageGrowth();
public float AverageDisperse();
```

### Graph addition

```csharp
// Inverts Render's x-map (Graph.cs:32-34). Guards: cnt==0 → false; cnt==1 → the single sample for any x (H4).
public static bool ValueAt(Rect drawnTexRect, Series s, Vector2 mouse, out float v, out int sampleAgo);
//   k = clamp(round((mouse.x - rect.x)/rect.width * (cnt-1)), 0, cnt-1)
//   idx = (head - cnt + k + N*2) % N;  v = buf[idx];  sampleAgo = cnt-1-k
```

---

## 6. Tab-by-tab content

Final order (8 tabs; LIFE merged into POPULATION, NOTABLE merged into OUTLIERS):
`0 POPULATION · 1 MORPHOLOGY · 2 TRAITS · 3 PLANTS · 4 RADIATION · 5 OUTLIERS · 6 ECONOMY · 7 LOG`.
Tab cycles forward; **Shift+Tab cycles back** (L2: reaching LOG should not need 7 presses).

**0 · POPULATION** (absorbs old LIFE). Row0: total pop graph | niche graph (drift/rift/snow). Row1:
births/deaths-per-0.5s | deaths-by-cause (starve/pred/pressure). Row2 (if height allows): avg-lifespan graph |
lifespan histogram (existing `LifeHistogram` bar-draw — read only, never sort/mutate, L3). All counts from
`Snap`. Every graph wrapped in `DrawGraphHover`.

**1 · MORPHOLOGY** (the centerpiece — req #9). Row0: body trends `mass/bulk/mouth` | form trends
`parts/area/segSurf`. Row1col0: density trend with a neutral-buoyancy reference line at `neutralDensity`.
**Row1col1: the morphology→function MAP** — one cached label block rebuilt per sample from `MorphFunction[6]`,
each row showing the body trait, its function, and the **opposing pressure trend** so "bulk climbing as
predation falls" is literally on screen:

```
mouth  0.41 → /mouthRef            feeding capacity   ×1.03  (clamp 0..3)
bulk   0.38 → 1+2.5·bulk           predation defense  ×1.95  | pred −12%/min
area   2.1  → SurfaceArea          swim lift / drag         ↑
density 4.2 → (neutral−ρ)·buoF     buoyancy          −0.50  (sinks) | crush band ↓
mass   1.9  → rate·mass            metabolic burn     0.47/s
loco   0.22 → base·(1+effBenefit·loco)  cruise speed (modeled) 1.9 m/s (floor 1.5)
```

All coefficients in the labels are interpolated from the **live public fields** (`mouthRef`, `mouthCapMax`,
`sizeDefense`, `neutralDensity`, `buoyancyForce`, `metabolicRate`, `driftSpeed`, `effBenefit`) at sample time —
no hardcoded `2.5`/`0.7` (M2). The loco→speed row is labeled **"cruise speed (modeled)"** because `Ent.speed`
is the far-field kinematic speed baked at birth and propagated across generations (`OceanColony.cs:163,764`),
not the near-field physical gait (M3). Per-guild toggle reads `Snap.guild[1..3]`.

**2 · TRAITS** (kept). Reads `Snap.avgEff`. Row0: carnivory/investment | jaws/detox/press. Row1: vision senses
(eye/photo/chemo) | **dark senses (smell/lateral/electro/baro)** — currently invisible, surfaced (#8). "now:"
text from `Snap`, pre-built.

**3 · PLANTS** (req #4). Row0: plant-trait trends (`light/tough/toxic/structure/growth` via the existing
averages + new `AverageStructure/Growth`) | **band breakdown bars** from `PlantBands[]` (per-band biomass share
+ light/tough/toxic swatches). Row1: per-genus table from `PlantCensusCached` (hover → 6 traits + `BandName(band)`
+ `frac` + click-to-fly `WarpToPlant`, which reads the cache, no re-census, C2) | a depth-profile column diagram
(`PlantBands[].biomass` by `depth`) — where benthic/land bands will appear without a renderer change.

**4 · RADIATION** (kept + hover — req #2). Two scroll columns (animals | plants), each virtualized
(visible-row culling). Pre-built `CachedText` row labels from `CensusCached`/`PlantCensusCached`, rebuilt on
`AnalyticsEpoch`. Click warps (`WarpTo`/`WarpToPlant`). **Hover an animal row** → `DrawTip` (`DetailTip`):
speed (modeled), full `eff[14]` with senses broken out (eye/nose/lateral/spark/baro), density, generation,
mass/bulk/mouth/parts/area — all from `Species` averages. Hover a plant row → 6 plant traits + band + share.
**Hover tip is keyed on the species' `genus+species` (plants: `name`), not the row index** — the census
re-sorts by count/frac every sample (lines 1004/944), so an index key would show stale detail or rebuild
every sample (H2). Click-warp also targets by name, so a re-sort can't mis-fire.

**5 · OUTLIERS & NOTABLE** (req #6 + #7). Two columns:
- **Left = OUTLIERS** (live extremes). 7 rows from `Outliers[]`: `FASTEST · <name> · 2.8 m/s [gen 9, mass 1.9]
  → fly` (`WarpToId`). Alongside in dim text, the **species extreme** = max of the chosen `Species.avg*` field
  over `CensusCached` (`WarpTo`). All 7 OutDims now have a backing `Species` field after the `avgMouth/avgBulk/
  avgArea/avgParts/avgAge` extension — `avgAge` backs the Lifespan species-extreme (H5).
- **Right = NOTABLE** (persistent hall-of-fame). 9 rows from `Notables[]`. Living rows → `WarpToId`; if
  `WarpToId` returns false the row is marked dead lazily at click time (the authoritative liveness check, M1),
  so a creature that died while the panel was closed can't warp to nothing. Dead rows greyed with
  `lived to gen N, <why>`. Row strings rebuilt only when `NotableEpoch` changes.

`MostFecund` scores on `births` with `gen` then `age` as tiebreaks; because lifespans are seconds and most
creatures die at births 0–2, this is documented as a **coarse** record (C3) — correct, just low-resolution
early in a run.

**6 · ECONOMY** (slimmed). Producers (plankton / snow / `VentBiomass`) + a read-only supply-vs-demand
readout (`Snap.pop` consumers vs total producer biomass) — the carrying-capacity *story*, not the cap (the
separate economy effort owns the actual cap). Plant defense graphs moved to PLANTS.

**7 · LOG** (req #1). Virtualized `GUI.BeginScrollView` over the colony ring buffer, newest-first. Each
`LogEntry.disp` is pre-colored by kind/sev and pre-formatted in `EmitLog` (`day 12.4  RECORD  new fastest: …`).
Only visible rows (`first = floor(scroll.y/rowH)`, `last = first + ceil(viewH/rowH)+1`) are `GUI.Label`'d, so
400 entries cost ~30 labels/frame. **Record lines are clickable** when `linkId>=0` (→ `WarpToId`, same lazy
liveness as notables). Event taxonomy: pop spike (`pop ≥ 1.5×prev & >200`), crash (`pop ≤ 0.6×prev & prev>100`),
milestones (first predator, gen-N reached, first deep colonist), genera emerge/extinct, records-broken (emitted
from the notable scan with `linkId`).

---

## 7. Interaction model

**One mouse capture per frame:** `mouse = Event.current.mousePosition;` (GUI space, y-down — no flip). All
hit-tests use `Rect.Contains(mouse)`.

**`CachedText` primitive (the enforcement mechanism):**

```csharp
sealed class CachedText {
    readonly System.Text.StringBuilder sb = new(256);
    public readonly GUIContent content = new();
    int stamp = -1;
    public bool Dirty(int v) => v != stamp;          // v = AnalyticsEpoch / NotableEpoch / column index
    public System.Text.StringBuilder Begin(int v) { stamp = v; sb.Clear(); return sb; }
    public void End() { content.text = sb.ToString(); }   // exactly one string alloc per rebuild
}
```

Row labels, tooltips, the morph map, and log lines are all `CachedText` (or colony-pre-built `disp` strings);
`OnGUI` reads `.content` with zero alloc.

**`DrawTip(CachedText)`** — the `Dashboard` inspect idiom (`CalcHeight`/`GUIContent`, Dashboard.cs:48–70):
`CalcSize` on the cached content → clamp to screen → `GUI.Box`. ≤1 per frame while hovering. The tip string
rebuilds only when the hovered **identity** (species name / plant name) changes (`hoverNameBuilt` stamp), not
the row index (H2).

**`DrawGraphHover(rect, tex, title, graphId, (series,name)...)`** — replaces every bare `Graph.Draw`. Draws
the graph; if the mouse is in the texture sub-rect, draws a 1px white-texture crosshair (zero alloc) and a
hover bubble (`"7.5s ago · pop 1843 · drift 1100"`). The bubble `CachedText` is stamped with
`(graphId<<16) | sampleAgo` from `Graph.ValueAt` — it rebuilds **only when the integer sample column changes**,
not per mouse-move pixel and not when the mouse holds still (H1). `ValueAt` guards `cnt==0/1` so first-open
(cnt 0→1) shows no garbage/NaN (H4).

**Scroll views** (Log, Radiation columns, Notable/Outlier): `GUI.BeginScrollView` with visible-row culling so
on-screen draw count is bounded regardless of buffer depth.

---

## 8. Performance budget (honest accounting)

Per-sample work (every 0.5s, **only while `AnalyticsWanted`**; when closed the whole subsystem is zero):

| Work | Where | Cost | Allocs |
|---|---|---|---|
| Snapshot (4 guilds, eff means, morph) | `ScanPopulation` | 1× O(N), no LINQ/closures | 0 (reused buffers) |
| Outliers (7) + Notables (9) | same pass | O(N) compare; pooled `SnapInto` | ~0 — eff copied into pooled slots, `Narrative.Name` only when a slot's id changes (C5) |
| `BuildMorphFunction` | O(1) | reads live fields | small label strings, once/sample |
| `Census()` | `ScanPopulation` | O(N) + S Species objects | **~S string allocs/sample** after `Narrative.Name` memoization (was ~N — C1); budgeted, not claimed free |
| `PlantCensus()` | `ScanPopulation` | O(512 cells × bands) | dict + list (existing) |
| `PerBand()` | `PlanktonField` | O(512 × bands) **sparse** (H6, was 196k) | small `BandStats[]` |
| Notable death drain | `DrainNotableDeaths` | O(deaths × 9) once/sample | 0 |
| Log format | `EmitLog` | O(1)/event | 1 string/event (≤ a few/sample) |

Per-frame work (`OnGUI`, every repaint): read cached structs/strings; `Rect.Contains` hit-tests; **≤1**
tooltip `CalcSize`; 1px crosshair; ~30 culled `GUI.Label`/`GUI.Button` over cached content. **Zero
`$"..."` interpolation, zero LINQ, zero O(N).**

Hot-loop work (`FarTick`, always): `RecordDeath` does its existing counters/lifespan unchanged, plus — **only
when `AnalyticsWanted`** — an O(1) enqueue of `c.id` to a death queue. The expensive O(9) record-flip moved to
`DrainNotableDeaths` on the 0.5s edge (C4). When the panel is closed the hot loop pays nothing new.

Net: a **reduction** vs today. The current screen calls ~8 LINQ getters + `Census()` + `PlantCensus()` every
sample and interpolates `$"..."` per row per frame in RADIATION/TRAITS. The overhaul replaces the LINQ with one
manual pass, moves all row/tip strings off the per-frame path, sparse-samples `PerBand`, memoizes
`Narrative.Name`, and pools the 7+9 `EntSnap.eff` buffers. No per-frame O(N); no O(N²) (warp/liveness by id;
records by single linear scan).

---

## 9. Persistence model for notable individuals

- **Identity:** `Ent.id` is `nextId++` (`OceanColony.cs:160`), never reused → no ABA. Records snapshot **by
  value** (`EntSnap`), never hold an `Ent` (Ent recycles via swap-remove at 587/600/614). Warp is by `id`.
- **Record update:** in `ScanPopulation`, each notable dimension's best living candidate is compared to the
  stored `score`; on a beat, `SnapInto(ref Notables[k].snap, c)` (pooled), set `score/why/recordedAt`, bump
  `NotableEpoch`, and `EmitLog(Record, …, linkId=c.id)`.
- **Death:** `RecordDeath` (the one death funnel, line 732) enqueues `c.id` when `AnalyticsWanted`.
  `DrainNotableDeaths` flips `Notables[k].snap.alive=false` for any matching record (O(deaths×9), once/sample).
- **Closed-panel deaths:** if a notable dies while the panel is closed (enqueue skipped), `alive` may be stale.
  The authoritative liveness check is **`WarpToId`'s return at click time** (M1): a false return greys the row.
  So the record is never lost and never warps to nothing.
- **`MostFecund`** is coarse (see §6) — `births` with `gen`/`age` tiebreaks.

---

## 10. Phasing

Each phase compiles and is independently testable; later phases only add tabs and reads.

1. **Phase 1 — data spine + Log + the C4 gate.** `Ent.births`; `EntSnap` + pooled `SnapInto`; ring-buffer log +
   `EmitLog` + `Emit` shim + spike/crash/milestone detectors; `WarpToId`/`WarpToPos` factor;
   `AnalyticsWanted`/`AnalyticsEpoch`; **the death-queue + `AnalyticsWanted` gate decided here** (L5 — don't
   retrofit the hot-loop gate after Phase 4). Screen: `CachedText` infra, single-clock wiring (drop the screen
   timer, push on epoch), LOG tab (virtualized). *Verify: F3, watch the log fill and scroll.*
2. **Phase 2 — Snapshot + MORPHOLOGY.** `Snapshot`/`MorphAgg[4]`; `MorphFunction[6]` from live fields;
   `ScanPopulation` pass; MORPHOLOGY tab. Switch POP/TRAITS/ECON to read `Snap` (removes the LINQ hot path).
3. **Phase 3 — hover everywhere.** `DrawTip`, `DrawGraphHover`, `Graph.ValueAt` (with guards), `DetailTip`;
   RADIATION hover keyed on species name (#2); graph crosshair keyed on sample column (#5). Extend `Species`
   with `avgMouth/avgBulk/avgArea/avgParts/avgAge`.
4. **Phase 4 — OUTLIERS & NOTABLE.** `Outliers[7]` (pooled) + `Notables[9]` + `DrainNotableDeaths` +
   `NotableEpoch` + records→log; the combined tab with lazy click-time liveness.
5. **Phase 5 — PLANTS.** `PerBand` (sparse) / `BandStats` / `BandName` + `AverageStructure/Growth/Disperse`;
   PLANTS tab; trim ECONOMY. `WarpToPlant` switched to read `PlantCensusCached`.

---

## 11. Resolved defects (from the adversarial review)

- **C1 — `Census` per-entity `Narrative.Name`:** memoized by quantized eff signature; residual `~S` string
  allocs/sample budgeted honestly (§8), not claimed GC-free.
- **C2 — `WarpToPlant` re-runs `PlantCensus()`:** now reads `PlantCensusCached`.
- **C3 — `births` / MostFecund:** `c.births++` in `Reproduce` (parent), one int, off selection; MostFecund
  documented coarse with `gen`/`age` tiebreaks.
- **C4 — "zero cost when closed" vs hot-loop death-flip:** hot loop only enqueues `c.id` when `AnalyticsWanted`;
  the O(9) flip runs in `DrainNotableDeaths` on the sample edge. Closed = zero new hot-loop cost.
- **C5 — outlier `eff.Clone()` every sample:** `Outliers`/`Notables` slots use **pooled** `eff` buffers;
  `SnapInto` copies in place and re-runs `Narrative.Name` only when a slot's id changes.
- **H1 — graph-hover per-frame alloc:** bubble keyed on `(graphId<<16)|sampleAgo`, rebuilt on integer column
  change only.
- **H2 — hover tip keyed on row index after re-sort:** keyed on species/plant **name**; click-warp by name too.
- **H3 — RADIATION per-frame `$"..."`:** invariant in §2 — every visible row is pre-built `CachedText`;
  `OnGUI` only `GUI.Button(rect, cached.content)`.
- **H4 — `ValueAt` NaN at cnt≤1:** guarded (cnt==0 → false; cnt==1 → single sample).
- **H5 — Lifespan species-extreme unbacked:** `Species.avgAge = Σ(Time.time-bornTime)/n` added to the Census
  loop; backs the Lifespan OutDim species-extreme.
- **H6 — `PerBand` full 196k-cell scan:** sparse, `step = cells/512`, matching `PlantCensus`.
- **M1 — dead notable warps to nothing:** `WarpToId` false-return is the click-time liveness check; greys the row.
- **M2 — hardcoded tunable constants in the map:** all `MorphLink` labels interpolate live public fields.
- **M3 — `Ent.speed` mislabeled as realized:** labeled "cruise speed (modeled)" in MORPHOLOGY and OUTLIERS.
- **M4 — dual-cadence event sourcing:** all detectors (spike/crash/milestone/emerge/extinct) consolidated into
  `ScanPopulation`; `prevPop`/`prevD`/`prevR`/`knownGenera` read+written by exactly one path; `Log()`'s legacy
  `Emit` calls route to the ring via the shim and are not duplicated by the new detectors.
- **M5 — two 0.5s timers can phase-drift:** single clock — colony samples and bumps `AnalyticsEpoch`; the screen
  pushes `Graph.Series` and rebuilds strings only on the epoch edge; no screen-side timer.
- **M6 — ratio averaging:** `segSurf` (and all ratios) are ratio-of-averages (`Σparts/Σarea`), accumulated as
  sums and divided once — cheaper and more stable than per-entity division.

---

## 12. Forward-compat (benthic / land plants)

- **Band-indexed, depth-derived labels:** `BandStats` carries its own `band`/`depth`; `BandName(band)` derives
  the label from depth, never hardcodes 3. A benthic shelf is a new deepest band; land plants are a parallel
  field exposing the same `BandStats[]` — the PLANTS table loop and depth-profile diagram are unchanged. The one
  branch land plants will need is `BandName`'s sign handling for negative (above-sea) depth (L4).
- **Producer-agnostic plant tooltip/trends:** iterate `P_Count` traits by index; a new plant trait (e.g.
  P_Structure shelf-height) only needs a label.
- **`MorphLink` extends to plants:** the same struct serves a future `PlantField.MorphFunction` (e.g.
  P_Structure → standing height) — the map renderer doesn't change.
- **Log taxonomy already covers plant genera:** `Bloom`/`Crash`/`Emerge`/`Extinct` apply to the plant census;
  any future subsystem just calls `EmitLog`.
- **`EntSnap`/`OutDim`/`Notable` are dimension-keyed:** a future `PlantSnap` + plant-dimension tables reuse the
  same scan/record/log/warp machinery without a rewrite.

---

## 13. Risks

- **Census memoization correctness (C1):** the eff-signature quantization must not collide distinct Linnaean
  names (false sharing → wrong genus). Mitigation: quantize on the exact fields `Narrative.Name` reads, at the
  resolution it bins; verify the cached name matches a direct call in a debug pass.
- **Single-clock latency (M5):** pushing `Graph.Series` on the colony's FixedUpdate-driven epoch means the
  screen's first frame after open may show empty graphs until the first scan completes (≤0.5s). Acceptable;
  `ValueAt` guards the cnt≤1 case.
- **Notable death enqueue under churn:** at 200+ deaths/s the queue can grow within a 0.5s window; drain clears
  it each sample. Cap the queue at a sane bound (e.g. 4096) and drop overflow — a missed flip is caught by the
  click-time liveness check (M1), so correctness is preserved.
- **`PerBand` sparse bias:** a 512-cell sample of biomass-weighted band shares converges for a HUD aggregate but
  can jitter when a band is near-empty. Acceptable for a readout; not a simulation value.
- **Coarse MostFecund early (C3):** expected; documented in-tab.

---

## 14. Hard invariants (must hold at merge)

1. Snapshot **by `EntSnap`** only — never hold an `Ent` (recycled at 587/600/614).
2. `RecordDeath` (line 732) is the one death funnel; the only new hot-loop work is a gated O(1) id enqueue.
3. All morph→function `funcVal`s and labels use the **live public `FarTick` fields** so the map can't desync.
4. Per-frame: zero `$"..."`, zero LINQ, zero O(N), ≤1 `CalcSize`. Every visible row is cached.
5. Read-only sim impact: the **only** new write is `Ent.births++`.
6. When `AnalyticsWanted == false`, the analytics subsystem (sampling, scans, death enqueue) costs nothing.
