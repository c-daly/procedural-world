I have verified all the load-bearing anchors against live code. Here is the design doc.

---

# SP2.5 — Move the Analytics Scan Gateway into `ColonyAnalytics`

**Branch target:** `dev` (per memory: dev = bleeding edge; never commit to main).
**Files in play:**
- `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (source of the scan)
- `Assets/ProceduralWorld/Scripts/Life/ColonyAnalytics.cs` (destination + `IColonyView`)
- `Assets/ProceduralWorld/Scripts/Life/ColonyAnalyticsTypes.cs` (`EntView`, `EntSnap`, `Snapshot`, `MorphLink`, `NotableRec`, `Notable`/`OutDim` enums — already analytics-owned)
- `Assets/ProceduralWorld/Scripts/Life/AnalyticsScreen.cs` (unchanged — reads through `OceanColony` forwarders)

**What moves:** the entire analytics census pipeline still resident in the `OceanColony` God-class — `ScanPopulation()` (`OceanColony.cs:1725-2042`), its helpers (`SnapInto`, `CheckAndSnapNotables`, `BuildNotableWhy`, `FecundBeats`/`FecundBeatsSnap`, `EnsureOutliers`/`EnsureNotables`, `DrainNotableDeaths`), `BuildMorphFunction()` (`:2049-2136`), every event detector, and all the state they own — into `ColonyAnalytics`, reading the sim through a widened `IColonyView`/`EntView` seam. The SP2.4 `Census()`/`PlantCensus()` builders already live there; this finishes the analytics decomposition.

**What does NOT move:** `pop`/`Ent`, `FarTick`, the 7 sim death/birth total counters, the `_taxonomy` ladder + `FullNameOf`, `AnalyticsWanted` (set by the screen on `OceanColony`), the `notableDeaths` *enqueue* site in the death hot path (it becomes a signal call), `TrophyEpoch` and the 8 s `Log()` path (a separate clock, not this slice), and the `ReadSideView`/`ReadPreyMass`/spatial accessors (SPATIAL tab, not this slice).

---

## 1. `EntView` widening

`EntView` is an `internal readonly ref struct` at `ColonyAnalyticsTypes.cs:114-141`. Its field set is the SP2.4 Census subset; the comment at `:112` already flags *"SP2.5 widens it for the scan loop."* The scan loop, `SnapInto`, the outlier/notable argmax, and CapRatios read **8 Ent fields not yet exposed**. Verified Ent field types from `Ent.cs:10-18`:

| Ent field | type | exposed-as getter | scan call site (OceanColony.cs) |
|---|---|---|---|
| `id` | `int` | `public int Id => _e.id;` | SnapInto identity/name-rebuild `:1660-1663`; `EmitLog(... linkId: c.id)` `:1610,1957,2019`; notable-death id match |
| `births` | `int` | `public int Births => _e.births;` | MostFecund argmax `:1789-1791`; SnapInto `:1638` |
| `pos` | `Vector3` | `public Vector3 Pos => _e.pos;` | depth `seaY - c.pos.y` `:1792`; SnapInto `:1641` |
| `girth` | `float` | `public float Girth => _e.girth;` | SnapInto `:1650` |
| `compactness` | `float` | `public float Compactness => _e.compactness;` | SnapInto `:1653` |
| `agility` | `float` | `public float Agility => _e.agility;` | SnapInto `:1655` |
| `intakeThisTick` | `float` | `public float IntakeThisTick => _e.intakeThisTick;` | CapRatios `:1835-1837` |
| `burnThisTick` | `float` | `public float BurnThisTick => _e.burnThisTick;` | CapRatios `:1835-1837` |

Add them to the existing block (keep `int`-typed getters `int` so the `int→float` promotion in sums stays byte-identical, matching the existing `Gen`/`Parts` precedent at `:131,139`):

```csharp
public int     Id          => _e.id;
public int     Births      => _e.births;
public Vector3 Pos         => _e.pos;
public float   Girth       => _e.girth;
public float   Compactness => _e.compactness;
public float   Agility     => _e.agility;
public float   IntakeThisTick => _e.intakeThisTick;
public float   BurnThisTick   => _e.burnThisTick;
```

**No new getter for `InvestSum`/`TrophyOf`:** both are `static` on `TraitSchema` taking `float[]` (`TraitSchema.cs:33`, `:18`). The moved loop calls `TraitSchema.TrophyOf(v.EffArray)` and `TraitSchema.InvestSum(v.EffArray)` using the existing internal `EffArray` bridge (`:124`) — same array the live loop passes via `c.eff` (`:1769-1770`), so byte-identical and no seam addition. (`Speed`, `Mass`, `Carnivory`, `Bulk`, `Mouth`, `Area`, `Density`, `Fineness`, `PropArea`, `Asymmetry`, `SwimProxy`, `Energy`, `Gen`, `Parts`, `BornTime`, `Vent`, `Plan` are already present at `:118-140`.)

---

## 2. `IColonyView` additions

`IColonyView` is at `ColonyAnalytics.cs:10-33`. Add the read-only members the scan + `BuildMorphFunction` + the delta block need. All are pure getters over fields/props that **stay sim-owned**.

```csharp
// --- scan-loop geometry ---
float SeaY      { get; }     // depth = SeaY - Pos.y          (loop :1792, ReadSideView :1536)
float PressDepth { get; }    // morph/side-view depth span    (pressDepth, OceanColony.cs:67)

// --- the 9 morph dials BuildMorphFunction interpolates (OceanColony.cs:25,48,55,62,65,67,68,91) ---
float MouthRef       { get; }
float MouthCapMax    { get; }
float EffBenefit     { get; }
float SizeDefense    { get; }
float NeutralDensity { get; }
float BuoyancyForce  { get; }
float MetabolicRate  { get; }
float DriftSpeed     { get; }
float SpeedCeil      { get; }

// --- the 7 sim death/birth totals, for the per-0.5s deltas (loop :1864-1877) ---
int BornTotal      { get; }
int DiedTotal      { get; }
int StarvedTotal   { get; }
int PredDiedTotal  { get; }
int CrushDiedTotal { get; }
int AgeDiedTotal   { get; }
int LysisDiedTotal { get; }

// --- naming + plant-band reads ---
string FullNameOf(in EntView v);          // BinomialOf when genus assigned else Narrative.Name
PlanktonField.BandStats[] PlanktonPerBand();   // PlantBands = plankton.PerBand()  (:1884)
```

**OceanColony explicit-interface impls** (mirror the existing block at `OceanColony.cs:1258-1273`):

```csharp
float IColonyView.SeaY       => seaY;          // private field set in Start (:263)
float IColonyView.PressDepth => pressDepth;    // :67
float IColonyView.MouthRef       => mouthRef;
float IColonyView.MouthCapMax    => mouthCapMax;
float IColonyView.EffBenefit     => effBenefit;
float IColonyView.SizeDefense    => sizeDefense;
float IColonyView.NeutralDensity => neutralDensity;
float IColonyView.BuoyancyForce  => buoyancyForce;
float IColonyView.MetabolicRate  => metabolicRate;
float IColonyView.DriftSpeed     => driftSpeed;
float IColonyView.SpeedCeil      => speedCeil;
int IColonyView.BornTotal      => bornTotal;
int IColonyView.DiedTotal      => diedTotal;
int IColonyView.StarvedTotal   => starvedTotal;
int IColonyView.PredDiedTotal  => predDiedTotal;
int IColonyView.CrushDiedTotal => crushDiedTotal;
int IColonyView.AgeDiedTotal   => ageDiedTotal;
int IColonyView.LysisDiedTotal => lysisDiedTotal;
string IColonyView.FullNameOf(in EntView v) => FullNameOf(v._eOrPop...);  // see note
PlanktonField.BandStats[] IColonyView.PlanktonPerBand() => plankton != null ? plankton.PerBand() : null;
```

**Naming-seam subtlety.** `FullNameOf(Ent)` (`OceanColony.cs:712-717`) resolves `_taxonomy.GenusOf(plan)` → `_taxonomy.BinomialOf(plan)` else `Narrative.Name(eff, carnivory)`. `EntView` can't hand an `Ent` back across the seam. Two byte-identical options:

- **(A, preferred) plan-keyed:** add `string BinomialOf(int plan)` to the seam (`GenusOf`/`EstablishedOf` already there at `:1265,1267`), and let analytics own a tiny `FullNameOf(in EntView v)` helper: `_view.GenusOf(v.Plan) != null ? _view.BinomialOf(v.Plan) : Narrative.Name(v.EffArray, v.Carnivory)`. This keeps the exact `:714-716` branch and the `Narrative.Name(float[], float)` call signature (via `EffArray`), and `Narrative` is same-assembly so analytics can call it directly.
- (B) a seam method `string FullNameOf(in EntView)` that re-wraps internally. Slightly more coupling; (A) keeps the taxonomy ladder fully sim-side and is the cleaner seam.

Pick **(A)**. The genus-emerge rep-search (`:1945,1986`) uses the same `FullNameOf` helper, so it stays consistent with the screen's names.

---

## 3. The atomic gateway move (single O(N) pass kept intact)

`ScanPopulation` and its helpers move **as one commit** into `ColonyAnalytics` as `public void Scan()` (driven by the analytics tick, §6). The body is ported almost verbatim, with three mechanical substitutions:

1. `pop[i]` / `c.field` → `var v = _view.ViewAt(i); v.Field` (the loop reads only fields now on the widened `EntView`).
2. `seaY` → `_view.SeaY`; the 9 dials → `_view.MouthRef` … `_view.SpeedCeil`; the 7 totals → `_view.BornTotal` … `_view.LysisTotal`; `plankton.PerBand()` → `_view.PlanktonPerBand()`; `_analytics.Census()`/`PlantCensus()` → `Census()`/`PlantCensus()` (now in-class calls); `FullNameOf(...)` → the in-class helper from §2(A).
3. `_analytics.EmitLog(...)` → `EmitLog(...)` (already in-class; `ColonyAnalytics.cs` owns the ring).

**The pass stays ONE loop** (`:1766-1838`) — do not split outliers/notables/guild-aggs/CapRatios into separate passes; the single traversal + accumulation order is the byte-identity contract (M6, §7).

### The ref-struct no-escape wrinkle (central change)

The live loop stores winners as **`Ent[] bestOutlier`/`bestNotable`** and `SnapInto`s them *after* the loop (`:1755-1763,1847-1851`). `EntView` is a `readonly ref struct` — it **cannot** be stored in an array/field. The moved loop must track winners **by index**:

```csharp
int[]   bestOutIdx = new int[7]; float[] bestOutVal = new float[7];
int[]   bestNotIdx = new int[9]; float[] bestNotVal = new float[9];
// init idx = -1, val = float.MinValue
...
// inside loop, instead of bestOutlier[0] = c:
if (cSpeed > bestOutVal[0]) { bestOutVal[0] = cSpeed; bestOutIdx[0] = i; }
...
// after the loop, re-view by index (pop[] is NOT mutated mid-scan, so indices are stable):
for (int k = 0; k < 7; k++)
    if (bestOutIdx[k] >= 0) SnapInto(ref _outliers[k], _view.ViewAt(bestOutIdx[k]));
CheckAndSnapNotables(bestNotIdx, bestNotVal);
```

Same fix in three other places:
- `CheckAndSnapNotables(Ent[],float[])` → `CheckAndSnapNotables(int[],float[])`, re-viewing via `_view.ViewAt(idx)`.
- `FecundBeats(Ent a, Ent b)` → `FecundBeats(in EntView a, in EntView b)`; the mid-loop tiebreak (`:1789-1791`) compares the current `v` against `_view.ViewAt(bestNotIdx[4])` (re-view the incumbent). `FecundBeatsSnap(in EntView, EntSnap)` likewise.
- The detector rep-searches (`:1934-1947,1981-1988,2008-2010`) store the representative **index** (`rep` becomes an `int repIdx`), then `SnapInto(ref _notables[...], _view.ViewAt(repIdx))`.

`SnapInto(ref EntSnap dst, in EntView c)` copies the same ~20 scalars + `Array.Copy(c.EffArray, dst.eff, F_Count)` and rebuilds `dst.name` only on `dst.id != c.Id` via the §2(A) helper — byte-identical to `:1634-1665`.

`Time.time` is used at `:1778,1580,1953` etc. — `UnityEngine.Time.time` is a static the analytics class can read directly (no seam needed); it is the same value within the synchronous scan call.

### What moves (functions)
`Scan` (ex-`ScanPopulation`), `SnapInto`, `CheckAndSnapNotables`, `BuildNotableWhy`, `FecundBeats`, `FecundBeatsSnap`, `EnsureOutliers`, `EnsureNotables`, `DrainNotableDeaths`, `BuildMorphFunction`, and all detectors (pop bloom/crash `:1897-1903`, guild-extinct `:1906-1907`, genus emerge/extinct + FirstOfGenus ongoing+founder `:1909-2002`, FirstPredator `:2004-2021`, gen-N milestones `:2023-2036`). They are **atomic** — `notableDeaths` reads `_notables`; `_notables` is written by `CheckAndSnapNotables` + FirstOfGenus + FirstPredator + `DrainNotableDeaths`; `_outliers` is read by FirstPredator (`:2006`) and gen-N (`:2024`). One commit, no second emitter left behind (M4 single-writer).

---

## 4. Cache + state ownership migration

All scan-owned state moves into `ColonyAnalytics`; `OceanColony` keeps **thin pass-through props** so `AnalyticsScreen` and `IWarpHost.TryPlantStandPoint` (`:1229`) keep reading the same instances (the `LogCount => _analytics.LogCount` precedent at `:1674`).

| State (OceanColony today) | new owner | OceanColony pass-through |
|---|---|---|
| `_snap` / `Snap` (`:1677-1678`) | `_analytics` | `public Snapshot Snap => _analytics.Snap;` |
| `_outliers` / `Outliers` (`:1548-1549`) | `_analytics` | `=> _analytics.Outliers;` |
| `_notables` / `Notables` + `NotableEpoch` (`:1563-1565`) | `_analytics` | `=> _analytics.Notables;` / `=> _analytics.NotableEpoch;` |
| `_morphFunction` / `MorphFunction` (`:2044-2045`) | `_analytics` | `=> _analytics.MorphFunction;` |
| `CapRatios` (`:1692`) | `_analytics` | `=> _analytics.CapRatios;` |
| `PlantBands` (`:1685`) | `_analytics` | `=> _analytics.PlantBands;` |
| `CensusCached` / `PlantCensusCached` (`:1679-1680`) | `_analytics` | `=> _analytics.CensusCached;` (warp read at `:1229` keeps working) |
| `AnalyticsEpoch` (`:1499`) + `analyticsTimer` (`:1500`) | `_analytics` | `=> _analytics.AnalyticsEpoch;` (setter gone; bumped in `Scan`) |
| `_lastBornSnap`..`_lastLysisSnap` (`:1702`) | `_analytics` | none (internal) |
| `prevPop`/`prevD`/`prevR` (`:1485`), `knownGenera` (`:1492`), `_genMilestonesHit` (`:1493`) | `_analytics` | none (internal) |

`PlantBandCount`/`VentBiomass` (`:1686-1687`) are O(1) reads off `plankton`/`ventMat` and **stay** on `OceanColony` (not part of the scan). `BirthRate*` (`:1697-1699`) already forward.

Because `_analytics` is re-`new`-ed in `Start` (`OceanColony.cs:378`, `new ColonyAnalytics(this)`), all moved state **resets per run** — required by the determinism story (memory: reset RNG/static state in `Start`; verify under disabled domain reload).

`AnalyticsScreen.cs` is untouched: it reads `colony.Snap/Outliers/Notables/NotableEpoch/AnalyticsEpoch/MorphFunction/CapRatios/PlantBands/CensusCached/PlantCensusCached` — every one now a forwarder returning the analytics-owned instance.

---

## 5. `notableDeaths` queue + `RecordDeath` signal rewire

Today the death hot path enqueues inline (`OceanColony.cs:1410-1411`):

```csharp
if (AnalyticsWanted && notableDeaths.Count < DeathQCap) notableDeaths.Add(c.id);
```

The queue (`List<int> notableDeaths`, `:1669`), `DeathQCap=4096` (`:1670`), and `DrainNotableDeaths` (`:1707-1720`) move into `ColonyAnalytics` (they read `_notables`, so they cannot move without it). The enqueue site becomes a **gated signal**, mirroring the existing `_analytics.RecordBirth`/`RecordDeath` pattern:

```csharp
// OceanColony.RecordDeath, replacing :1411
_analytics.RecordNotableDeath(c.id);
```

```csharp
// ColonyAnalytics
readonly List<int> _notableDeaths = new List<int>();
const int DeathQCap = 4096;
public void RecordNotableDeath(int id) {
    if (_view.AnalyticsWanted && _notableDeaths.Count < DeathQCap) _notableDeaths.Add(id);
}
```

The gate stays `_view.AnalyticsWanted` (already on the seam, `ColonyAnalytics.cs:18` / `OceanColony.cs:1259`) so the hot path costs nothing when F3 is closed — same as today. `DrainNotableDeaths` still runs at the **top** of `Scan` (`:1727-1728`), before re-evaluating records, so a death queued this interval can't be re-snapped alive in the same pass. `DeathQCap` overflow is still tolerated and caught by `WarpToId`'s false return (M1) — `WarpToId` stays on `OceanColony` (`:2513`, forwards to `_warper`), so a click on a stale-`alive` notable still fails the warp gracefully.

(Folding the notable-death id into the existing `_analytics.RecordDeath(cause, age)` call as a third arg is a cleaner single-chokepoint alternative; a separate `RecordNotableDeath(id)` is lower-risk for SP2.5 and keeps the lifespan signal untouched. Use the separate signal.)

---

## 6. `Tick(dt)` wiring at the exact FixedUpdate point

`FixedUpdate` order is load-bearing (`OceanColony.cs:815-829`): `FarTick(dt)` `:825` → `_analytics.SampleBirthRate(dt)` `:826` → `SampleAnalytics(dt)` `:827` → 8 s `Log()` `:828-829`. The scan reads `c.intakeThisTick`/`c.burnThisTick` and the death totals **written by `FarTick` this same tick**, so the analytics step must stay strictly **after `FarTick` and before `Log()`**.

`SampleAnalytics` (`:2140-2148`) — body verified:

```csharp
if (!AnalyticsWanted) return;
analyticsTimer += dt;
if (analyticsTimer < 0.5f) return;
analyticsTimer = 0f;
ScanPopulation();
AnalyticsEpoch++;
```

This becomes `ColonyAnalytics.Tick(dt)` (the 0.5 s cadence, the `AnalyticsWanted` early-return, and the once-per-edge `AnalyticsEpoch++` all preserved exactly):

```csharp
// ColonyAnalytics
float _analyticsTimer;
public int AnalyticsEpoch { get; private set; }
public void Tick(float dt) {
    if (!_view.AnalyticsWanted) return;
    _analyticsTimer += dt;
    if (_analyticsTimer < 0.5f) return;
    _analyticsTimer = 0f;
    Scan();
    AnalyticsEpoch++;
}
```

`OceanColony.FixedUpdate:827` changes from `SampleAnalytics(dt);` to:

```csharp
_analytics.Tick(dt);   // 0.5s analytics scan (M5); gated by AnalyticsWanted, after FarTick, before Log
```

`SampleBirthRate` already lives in `ColonyAnalytics`; leave the two as separate calls at `:826`/`:827` (do **not** fold into one `Tick`, to preserve the exact per-call ordering and keep the birth-rate watch independent). `AnalyticsEpoch` is now bumped **only** here — confirm no other writer remains.

---

## 7. Determinism plan

The scan draws **zero sim-RNG** and **mutates no `Ent`** today (verified: `:1766-1838` only reads `EntView` fields and writes `_snap`/local arrays; detectors mutate only analytics-owned `prevPop`/`knownGenera`/`_genMilestonesHit`/`_notables`/`_outliers`). The move must preserve all of that:

- **Same traversal, same float order.** One forward `for (i=0..n)` pass; the `_snap.guild[0]` then `_snap.guild[gi]` accumulation order (`:1797-1832`), the `avgEff[fi] += c.eff[fi]` order (`:1814`), and the ratio-of-averages divides (`:1844,1855`) are unchanged — only `c.field` becomes `v.Field` over the **same** Ent via `ViewAt`. The `InvestSum`/`TrophyOf` recompute from `v.EffArray` (the live `eff[]`), byte-identical to `c.eff`.
- **Same iteration order in detectors.** `knownGenera` `HashSet<string>` and the founder `genusCount` `Dictionary` are rebuilt in the same `foreach (sp in CensusCached)` order; `FullNameOf` resolves identically (BinomialOf-when-assigned else Narrative.Name). Rep-searches iterate `pop[]` front-to-back via `ViewAt` and break on first match — same winner.
- **Same tick timing.** `Tick(dt)` fires at the identical FixedUpdate slot, after `FarTick`, on the same 0.5 s accumulator; `AnalyticsEpoch`/`NotableEpoch` bump exactly once per edge / per record-change as before.
- **No new RNG, no Ent writes.** Forbidden in the moved code. `navRng`/`_geneRng` are untouched (the memory's determinism fix stays intact).
- **Per-run reset.** All moved state lives in `_analytics`, re-`new`-ed in `Start` (`:378`) → clean each run even under disabled domain reload.

**Golden-master gate (two runs):**
1. **`maxAvatars=0`, F3 closed** — the data tier. The scan is gated off (`AnalyticsWanted=false`), so the move must be a **strict no-op** on sim numbers; the existing determinism baseline (memory: `D=39`) must be **unchanged**, byte-for-byte, pre vs post.
2. **F3 open (`AnalyticsWanted=true`)** — drive the scan. Capture a golden snapshot of `Snap` (pop/guild aggs/avgEff/7 deltas), `CapRatios`, the 7 `Outliers`, the 9 `Notables` (+ `name`/`why`/`score`), `MorphFunction[0..5]` (incl. the formatted `morph` strings), and the `[LIFE]`/event-log lines (Bloom/Crash/Emerge/Extinct/Record/Milestone) over a fixed seeded run. Pre vs post must match exactly. No unit tests cover these numbers (memory: economy is boom-bust-sensitive) — verify live against the golden, not just compile-clean.

---

## 8. Task decomposition (ordered, each as byte-identical as possible)

**Task 0 — Widen `EntView` + add seam members.** *Files:* `ColonyAnalyticsTypes.cs`, `ColonyAnalytics.cs` (interface), `OceanColony.cs` (impls). *Deliverable:* the 8 `EntView` getters (§1) + the `IColonyView` additions and explicit impls (§2, incl. `BinomialOf` if not present and `PlanktonPerBand`). *Byte-identity:* **purely additive** — new getters/props read existing fields; nothing calls them yet. Sim output and the existing Census seam are untouched. Compile-clean is sufficient proof; golden unchanged by construction.

**Task 1 — Atomic gateway move + cache ownership + `Tick` wiring.** *Files:* `OceanColony.cs` (delete the moved bodies, add forwarder props, swap `:827` to `_analytics.Tick`), `ColonyAnalytics.cs` (add `Scan` + all helpers + detectors + the owned state + `Tick`). *Deliverable:* `ScanPopulation`→`Scan`, `SnapInto`, `CheckAndSnapNotables`, `BuildNotableWhy`, `FecundBeats(Snap)`, `EnsureOutliers`/`EnsureNotables`, `BuildMorphFunction`, all detectors, and the state in §4 relocated; `OceanColony` props become pass-throughs; argmax rewritten **by index** (§3). *Byte-identity:* the single O(N) pass, accumulation order, divides, detector iteration order, `FullNameOf` resolution, and the 0.5 s/Epoch cadence are all preserved → golden run #2 must match. The `Ent[]`→`int[]` argmax is the only structural change; the re-`ViewAt(idx)` winner is provably the same element (pop not mutated mid-scan). **This is the one big commit** — the cluster is atomic (`_notables`/`_outliers`/detectors/`DrainNotableDeaths` are mutually entangled).

**Task 2 — Move `notableDeaths` queue + rewire `RecordDeath`.** *Files:* `OceanColony.cs` (replace `:1411` enqueue with `_analytics.RecordNotableDeath(c.id)`; delete the `notableDeaths`/`DeathQCap` fields — `DrainNotableDeaths` already left in Task 1), `ColonyAnalytics.cs` (own the queue + `RecordNotableDeath` + the gate). *Deliverable:* the gated O(1) signal in the death hot path; the queue + cap + drain analytics-side. *Byte-identity:* the enqueue is gated by the same `AnalyticsWanted`, capped at the same `DeathQCap=4096`, drained at the same top-of-scan point; behavior (including overflow→`WarpToId` false) is identical. Could be folded into Task 1, but split keeps the hot-path change reviewable in isolation. *(Order note: Task 1 must already host `DrainNotableDeaths`+`_notables`, so this lands after.)*

**Task 3 — Forwarder-prop sweep + screen verification.** *Files:* `OceanColony.cs` (confirm every member `AnalyticsScreen` reads is a live forwarder), no `AnalyticsScreen.cs` edits. *Deliverable:* compile-clean + the F3 screen renders identically (NOTABLE/OUTLIER/MORPH/CAP/PLANTS tabs); `IWarpHost.TryPlantStandPoint` (`:1229`) still reads `PlantCensusCached`. *Byte-identity:* presentation-layer only; the golden snapshot from Task 1 is the proof. (Optional follow-up, not SP2.5: repoint `AnalyticsScreen` at `_analytics` directly and drop the forwarders.)

Run the **maxAvatars=0 golden (run #1)** after Task 1 and again after Task 2 to confirm the gated-off path is a strict no-op on sim determinism; run the **F3-open golden (run #2)** after Task 1 and Task 3.

---

## 9. Open concerns

- **`FullNameOf` seam shape.** §2(A) keeps the taxonomy ladder sim-side and re-implements the 3-line branch in analytics using `Narrative.Name(EffArray, Carnivory)`. Confirm `Narrative` is same-assembly/`internal`-reachable from `ColonyAnalytics` (it is called from `OceanColony` in the same namespace). If `BinomialOf(int)` isn't already on the seam, adding it is the one extra taxonomy getter; verify it matches `_taxonomy.BinomialOf` exactly (`:715`).
- **`EntView.EffArray` exposure breadth.** The widened view now hands analytics the live `eff[]` (already true for Census). Read-only by contract; ensure the moved scan never writes through it (it doesn't today) so the no-mutation invariant holds.
- **Per-scan GC (not a regression, a noted opportunity).** The detector path still `new`s a `HashSet<string>`/`Dictionary` and the loop `new`s the argmax arrays every 0.5 s (`:1755-1763,1912,1929,1969`). The move is a chance to pool these, but **only after** the byte-identical golden passes — pooling must not change emitted values/order. Defer to a follow-up to keep SP2.5 a pure relocation.
- **`Time.time` reads inside analytics.** The scan uses `UnityEngine.Time.time` (`:1778,1580,1953,2014`). Reading the Unity static from `ColonyAnalytics` is fine (same value within the synchronous tick) but couples the analytics unit to `UnityEngine`; acceptable here (it already uses `UnityEngine` for `Mathf`/`Debug`), flag if a future headless/agent-observation use wants it seam-injected.
- **`NotableEpoch` single-source.** Four bump sites move together (`:1609,1956,1996,2018`); confirm none stays behind in `OceanColony` and the forwarder returns the live analytics value, or the NOTABLE tab freezes (`AnalyticsScreen.cs:680`).
- **No automated coverage.** Per memory, the analytics/economy numbers have no unit tests and are boom-bust sensitive — the golden master at both `maxAvatars=0` and F3-open is the only real gate; budget a live verification pass, ideally against a committed golden snapshot.
---

## Verification fixes — FOLD THESE IN (SP2.5 design adversarial pass: 0 blocking · 2 should-fix · 6 minor)

1. **[should-fix] Carry the `-1` sentinels** for the scan delta-baselines into ColonyAnalytics: `int prevPop = -1, prevD = -1, prevR = -1;` — NOT zero-init. The first-scan bloom/crash/extinct detectors gate on `prevPop >= 0` (`OceanColony.cs:1897`); default 0 would fire on the first F3-open scan. Byte-identity contract.
2. **[minor] Preserve field initializers verbatim:** `public float[] CapRatios { get; private set; } = { -1f, -1f, -1f };` and `MorphLink[] _morphFunction = new MorphLink[6];`.
3. **[minor] Drop `PressDepth`** from the `IColonyView` additions + its OceanColony impl — no moved code reads it (scan depth uses `SeaY - Pos.y`). Keep only `SeaY`.
4. **[minor] `AnalyticsEpoch++` is a statement immediately AFTER `Scan()` in `Tick`** (matching live `SampleAnalytics`: `ScanPopulation(); AnalyticsEpoch++;`), NOT inside `Scan`.
5. **[should-fix] PlantBands — assign-only-when-present.** Live: `if (plankton != null) PlantBands = plankton.PerBand();` — when null it RETAINS the prior value. Keep the `if`-guard in the moved scan (or skip the assignment when `_view.PlanktonPerBand()` is null); do NOT null the cached field.
6. **[minor] FullNameOf/BinomialOf (reconcile to option A):** add `string BinomialOf(int plan);` to `IColonyView` (mirroring `GenusOf`), drop the seam-level `FullNameOf`, keep `FullNameOf(in EntView v)` as a PRIVATE analytics helper: `_view.GenusOf(v.Plan) != null ? _view.BinomialOf(v.Plan) : Narrative.Name(v.EffArray, v.Carnivory)` — matching `OceanColony.cs:714-716` exactly.
7. **[minor] notableDeaths gate — keep at the call site:** `if (AnalyticsWanted) _analytics.RecordNotableDeath(c.id);` in `OceanColony.RecordDeath` (retains zero-cost-when-closed), not inside the unit method.

## Execution notes
- Verify every anchor against live code (line numbers drift). Follow the design's task decomposition; commit per task; each task byte-identical where possible.
- The single O(N) `Ent` loop moves **WHOLE** — never split it or add a 2nd pass.
- `check_compile_errors` after each task. Do NOT run the golden (user-run). Targeted `git add` (never `-A`, no `Sky.mat`). No attribution trailers.
