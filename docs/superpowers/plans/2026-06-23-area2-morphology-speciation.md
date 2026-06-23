# Area 2 — Morphology & Speciation (implementation plan)

Branch: `trait-architecture`. Area sequence: 0 Foundations → 1 Data-tier → **2 Morphology & speciation** → 3 Analytics → 4 World.

This area is **Evolution-of-Form Leg C only**: morphology-aware *naming and speciation* — turning the
already-measured form (Area 0's `BodyGenome.Measure() → Morpho`) into a coarse, anti-fragmenting
**bauplan code** that folds into the Linnaean name and the Census key, so the radiation of distinct
body plans becomes *visible and persistent in the names* without flicker, fragmentation, or EVENTS
spam. It also lands the `WarpTo` 3-key fix (audit #L4) so warp-to-species keeps working once names
carry a plan word.

Design source: `docs/superpowers/specs/2026-06-23-evolution-of-form-design.md` §7 (Leg C), §3, §8,
§9 Phase 5, §12 (C4, L4, M3). Folded audit item: **#L4** (WarpTo 3-key + AnalyticsScreen call).

---

## Cross-area dependencies ASSUMED ALREADY LANDED (Area 0 Foundations + Area 1)

These are **preconditions**. If any is missing when this area starts, STOP and flag it — do not
re-implement here.

1. **`BodyGraph.cs` `public struct Morpho`** with at least the Leg-C-relevant fields populated by one
   walk: `parts`, `bulk`, `area`, `asymmetry`, `swimProxy` (and the rest: `mass, intake, avgDensity,
   length, girth, fineness, propArea, compactness`). (Design §4.1.) Leg C consumes only
   `parts`, `asymmetry`, `bulk`, `area`, `swimProxy`.
2. **`BodyGenome.Measure() → Morpho`** exists and `OceanColony.Add()` already calls it once and caches
   the morpho fields on `Ent` (design §5.1). In particular `Ent` already carries (from Area 0/1):
   `int parts`, `float bulk`, `float area`, `float asymmetry`, `float swimProxy`. **Leg C adds only
   `int plan` to `Ent`** (Task 2 below); if Area 0/1 already added `plan`, skip Task 2's field add.
3. **`TraitSchema`** (audit #24) centralizes F_*/index constants; `Narrative.cs`'s private F_*
   duplicate (current `Narrative.cs:10`) has been redirected to the shared schema (audit #5). Leg C
   does not touch indices, but the `Name` overload lives next to the existing `Name` either way.
4. **`speedSeed` removed** from `Add`/`Reproduce` (audit #17). Today `Reproduce` threads `c.speed` as
   `speedSeed` (lines 764/765/769); this area threads the **parent's `plan`** through the same call
   sites. If foundations already removed `speedSeed`, thread `prevPlan` into the slot it vacated;
   if not yet removed, add `prevPlan` as an **additional** trailing param and leave `speedSeed` alone.

If Morpho lacks `swimProxy` or `asymmetry` (e.g. Area 0 deferred the shape descriptors to its own
Phase 1), the **Build** and **Frame** axes still work (they need only `parts`, `bulk`, `area`); the
**Gait** axis must then fall back to `Ent.speed` until `swimProxy` exists. Flag this at Task 3 and use
`swimProxy` if present, else `speed`.

---

## What this area does NOT touch (owned by other areas)

- Leg A (form→speed, FarTick A1–A4, `swimGain`) and Leg B (`formFit`, `T_niche`) — Area 1 / data-tier.
- The economy (carrying capacity, snow, senescence) — untouched here (design §8: naming never feeds
  back into the sim).
- The 8-tab Analytics F3 overhaul — Area 3. This area makes the **minimum** AnalyticsScreen edit:
  update the existing `WarpTo` call to 3 args (#L4). The Morphology *view* (scatter, BodyCensus,
  top-N rows) is Area 3's; here we only ensure the Census exposes the `plan` and the per-plan morpho
  accumulators the view will read.

---

## Ordering rationale (foundations-first within the area)

The bin quantiles are the foundation Leg C stands on: `PlanCode` cannot run without `BinQuantiles`.
So we build the **quantile machinery first (logged-only, nothing consumes it)**, then the **pure
`PlanCode` + lexicon (logged-only)**, then **fold into Name**, then **fold into Census key**, then
**fix WarpTo + the AnalyticsScreen call** (which only becomes necessary once names carry a plan), then
the **Census morpho accumulators** for Area 3 to read. Each step is behavior-neutral until the fold,
and each fold is independently revertible. Naming never feeds the sim, so every task here is **low
risk** (design §9 Phase 5: "naming is interpretation, never feeds back").

The one coupled bundle is the **bins + PlanCode + hysteresis** trio (Tasks 1, 3, 4): they are tuned
together for occupancy and flicker. We commit them separately but do **one re-tune pass at the end**
(Task 9) reading the live distribution.

---

## TASK 1 — Quantile bin maintenance (`BinQuantiles`), recomputed on the slow Census timer, LOGGED ONLY

**Subject:** `Leg C: data-relative bauplan bin quantiles on the 8s census timer (logged only)`

**Files / anchors:**
- `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs`
  - F_* / fields region near line 60–89 — add the serialized dials + state.
  - `FixedUpdate` line 196–209: the 8s `logTimer` block (`if (logTimer >= 8f) { logTimer = 0f; Log(); }`)
    is the **slow Census timer** (design §4.3, §10: "~8 s, line 208"). Recompute quantiles here.
  - `Ent` already carries `parts/bulk/area/swimProxy` (Area 0/1 precondition).

**Change.** Add a small value-type holding the tertile cut-points of the three Leg C axes, plus the
recompute on the slow timer. **Nothing reads it yet** — pure infra, behavior-neutral.

```csharp
[Header("Form — naming (Leg C)")]
public float binHysteresis = 0.10f;     // deadband on a quantile crossing, RELATIVE to the cut spacing (anti-flicker, modeled on LOD 1.15x at line 238)
public int   binSampleCap  = 512;       // cap the per-recompute sample (cheap sort), like PlantCensus's cells/512
public bool  logBins       = true;      // [BINS] occupancy diagnostic each census tick (Phase-5 verify; gate off later)

// the live tertile cut-points of the three bauplan axes (recomputed on the slow census timer)
public struct BinQuantiles {
    public float partsLo, partsHi;     // Frame axis: PartCount tertiles
    public float buildLo, buildHi;     // Build axis: bulk/(area+eps) tertiles
    public float gaitLo,  gaitHi;      // Gait axis: swimProxy tertiles
    public bool  valid;                // false until first populated -> PlanCode returns a neutral mid code
}
BinQuantiles binQ;                      // current cuts; threaded into PlanCode
readonly List<float> _qParts = new(), _qBuild = new(), _qGait = new();   // scratch, reused (no per-tick alloc)

const float BuildEps = 1e-3f;

void RecomputeBinQuantiles()
{
    if (pop.Count < 6) { binQ.valid = false; return; }   // too small to bin meaningfully -> neutral codes
    _qParts.Clear(); _qBuild.Clear(); _qGait.Clear();
    int step = Mathf.Max(1, pop.Count / binSampleCap);
    for (int i = 0; i < pop.Count; i += step)
    {
        var c = pop[i];
        _qParts.Add(c.parts);
        _qBuild.Add(c.bulk / (c.area + BuildEps));
        _qGait.Add(c.swimProxy);   // PRECONDITION: Ent.swimProxy from Area 0/1; if absent, use c.speed (flag at Task 3)
    }
    _qParts.Sort(); _qBuild.Sort(); _qGait.Sort();
    Tertiles(_qParts, out binQ.partsLo, out binQ.partsHi);
    Tertiles(_qBuild, out binQ.buildLo, out binQ.buildHi);
    Tertiles(_qGait,  out binQ.gaitLo,  out binQ.gaitHi);
    binQ.valid = true;
}
static void Tertiles(List<float> s, out float lo, out float hi)
{
    int n = s.Count; lo = s[n / 3]; hi = s[(2 * n) / 3];
    if (hi <= lo) hi = lo + 1e-4f;   // degenerate (everyone equal) -> tiny positive span so bins don't NaN
}
```

Call it from the 8s block in `FixedUpdate` **before** `Log()` so any diagnostic Log can read fresh
cuts:

```csharp
if (logTimer >= 8f) { logTimer = 0f; RecomputeBinQuantiles(); Log(); }
```

Add a one-line diagnostic at the end of `Log()` (guarded by `logBins`) reporting the cut-points (full
occupancy verification arrives once `PlanCode` exists, Task 3):

```csharp
if (logBins && binQ.valid)
    Debug.Log($"[BINS] parts {binQ.partsLo:F1}/{binQ.partsHi:F1}  build {binQ.buildLo:F3}/{binQ.buildHi:F3}  gait {binQ.gaitLo:F2}/{binQ.gaitHi:F2}  | n {pop.Count}");
```

**Why this anchor (design §4.3, §7.1, §10).** Quantiles are "recomputed on the slow Census timer ...
from the live population [fix C4]"; OceanColony's own 8s timer is that cadence and is independent of
whether the F3 panel is open. One sort of a sampled subset is "off the per-frame path" (§10).

**CARE/safety note (audit #C4 / design §12 C4):** bins are **data-relative quantiles, not authored
constants** — authored constants "collapse to 1–2" or never populate. The `binSampleCap` + reused
scratch lists keep it alloc-light. Degenerate-span guard prevents division-by-zero in Task 3.

**VERIFY (runtime):**
1. Coplay `check_compile_errors` → clean.
2. `play_game`; read `[BINS]` in the logs after the first 8s tick. partsLo/Hi, build, gait cuts are
   finite, `partsLo <= partsHi` etc. `n` matches population.
3. Watch a few ticks: cuts move slowly with the population, never NaN/Inf, never both equal (the
   degenerate guard holds).
4. `[LIFE]` line unchanged (D-count, mass, parts identical to pre-change — nothing consumes bins yet).
5. FPS unchanged.

**Commit:** the one change above. No behavior change (nothing reads `binQ`).

---

## TASK 2 — Add `Ent.plan` field (only if Area 0/1 didn't), defaulted to -1, threaded but unread

**Subject:** `Leg C: add Ent.plan (bauplan code), default -1, not yet computed`

> SKIP this task if Area 0/1 already added `int plan` to `Ent` (precondition #2). Confirm by reading
> `Ent` at `OceanColony.cs:65-69`.

**Files / anchors:**
- `OceanColony.cs` `Ent` struct, line 68 (the `... float bulk; public float bornTime;` line).

**Change.** Add the field, default -1 (= "unbinned / founder, no parent plan"):

```csharp
// ... existing fields ... public float bulk; public float bornTime; public int plan = -1;
```

This is a class (`class Ent`, line 65), so the field initializer `= -1` runs on every `new Ent { ... }`
unless overwritten — founders/children that don't set `plan` are -1 by construction.

**VERIFY:** compile clean; `play_game`; `[LIFE]` identical. (Field added, written nowhere yet.) Commit.

---

## TASK 3 — `Narrative.PlanCode(Morpho, prevPlan, BinQuantiles)` + form-word lexicon (PURE, LOGGED ONLY)

**Subject:** `Leg C: PlanCode 3-axis bauplan (<=27 codes) with crossing hysteresis + form lexicon`

**Files / anchors:**
- `Assets/ProceduralWorld/Scripts/Life/Narrative.cs` — add alongside `Name` (line 24) and the
  existing `Epithet`/`TraitWord` lexicons (lines 11–12). The `BinQuantiles` type lives in
  `OceanColony` (Task 1); reference it as `OceanColony.BinQuantiles`.
- `OceanColony.cs` `Add()` line 156–164 — compute `e.plan` after the morpho is cached, before/at the
  `e.speed` line. (Logged only this task; folded into Name in Task 4.)

**Change — `Narrative.cs`.** Three axes, each quantized to ≤3 quantile bins, → a 0..26 code, with a
**hysteresis deadband on the quantile crossing relative to `prevPlan`** (design §7.1, modeled on the
LOD 1.15× hysteresis at `OceanColony.cs:238`).

```csharp
// 3-axis bauplan: Frame {unitary,segmented,radial} x Build {gracile,intermediate,robust}
// x Gait {sessile,cruiser,darter}. <=27 codes. Bins are data-relative quantiles (anti-collapse [C4]);
// a child re-bins only if it crosses a cut by a margin (anti-flicker [C4]).
public static int PlanCode(Morpho m, int prevPlan, OceanColony.BinQuantiles q)
{
    if (!q.valid) return 13;                         // neutral mid code (frame1,build1,gait1) until bins populate
    int pf = prevPlan >= 0 ? prevPlan : -1;
    int pFrame = pf >= 0 ? pf / 9       : -1;
    int pBuild = pf >= 0 ? (pf / 3) % 3 : -1;
    int pGait  = pf >= 0 ? pf % 3       : -1;

    // Frame: a combined parts+symmetry axis. High asymmetry overrides toward "radial/asymmetric" (2).
    int frame;
    if (m.asymmetry > 0.5f) frame = 2;
    else frame = Bin(m.parts, q.partsLo, q.partsHi, pFrame, q.partsHi - q.partsLo);
    int build = Bin(m.bulk / (m.area + 1e-3f), q.buildLo, q.buildHi, pBuild, q.buildHi - q.buildLo);
    int gait  = Bin(m.swimProxy,               q.gaitLo,  q.gaitHi,  pGait,  q.gaitHi  - q.gaitLo);
    return frame * 9 + build * 3 + gait;             // 0..26
}

// Quantile bin with hysteresis: stay in prevBin unless the value crosses the cut by hysteresis*span.
static int Bin(float v, float lo, float hi, int prevBin, float span)
{
    float h = OceanColony.binHysteresisStatic * Mathf.Max(span, 1e-4f);   // deadband relative to cut spacing
    int raw = v < lo ? 0 : (v < hi ? 1 : 2);
    if (prevBin < 0) return raw;                     // founder: no parent bin, take the raw bin
    if (raw == prevBin) return prevBin;
    // moving up: require clearing the upper edge of prevBin by h; moving down: clearing the lower edge by h
    if (raw > prevBin) { float edge = (prevBin == 0) ? lo : hi; return (v >= edge + h) ? raw : prevBin; }
    else               { float edge = (prevBin == 2) ? hi : lo; return (v <= edge - h) ? raw : prevBin; }
}
```

> `binHysteresisStatic` is a tiny static mirror of the serialized `binHysteresis` so the pure static
> `Narrative.PlanCode` can read it without an instance handle. Set it in `OceanColony.Awake`/`Start`:
> `OceanColony.binHysteresisStatic = binHysteresis;`. Add the field to `OceanColony`:
> `public static float binHysteresisStatic = 0.10f;`. (Keeps Narrative pure/static, no DI plumbing.)

**Change — form-word lexicon (`Narrative.cs`).** A fixed ≤27 lexicon, indexed by code, appended by the
`Name` overload in Task 4. Add now so Task 4 is a one-line fold:

```csharp
// form words indexed by PlanCode (0..26): frame*9 + build*3 + gait.
// frame {unitary,segmented,radial} x build {gracile,robust*} x gait {sessile,cruiser,darter}.
// Coarse + memorable; collisions across rare codes are acceptable (design M3: scatter is primary).
static readonly string[] FormWord = {
    // frame 0 (unitary)
    "sessilis","vagans","fusiform",  "robustus","crassus","torpedo",  "discoidalis","lenticularis","sagitta",
    // frame 1 (segmented)
    "annulatus","reptans","nectens", "loricatus","armatus","velifer",  "vermiformis","flexilis","anguilla",
    // frame 2 (radial/asymmetric)
    "radiatus","stellatus","gyrans", "nodosus","tuberosus","rotans",   "asymmetros","distortus","spiralis"
};
public static string FormEpithet(int plan) =>
    (plan >= 0 && plan < FormWord.Length) ? FormWord[plan] : "incertae";
```

**Change — `OceanColony.Add()` (logged only).** After the morpho cache, before the `pop.Add(e)`:

```csharp
e.plan = Narrative.PlanCode(m, prevPlan, binQ);   // prevPlan threaded from parent (Task 5); founders pass -1
```

…where `m` is the `Morpho` from the Area-0 `g.Measure()` call (precondition #2). For THIS task, since
`prevPlan` isn't threaded yet (Task 5), pass `-1` literally and add a temporary diagnostic at the end
of `Log()`:

```csharp
if (logBins && binQ.valid) {
    int occ = 0; var seen = new HashSet<int>(); for (int i=0;i<pop.Count;i++) seen.Add(pop[i].plan);
    occ = seen.Count;
    Debug.Log($"[BINS] occupied {occ}/27  parts {binQ.partsLo:F1}/{binQ.partsHi:F1} build {binQ.buildLo:F3}/{binQ.buildHi:F3} gait {binQ.gaitLo:F2}/{binQ.gaitHi:F2}");
}
```

> If precondition #1 left `Morpho.swimProxy`/`asymmetry` unpopulated, FLAG IT and degrade: Gait axis
> reads `Ent.speed` instead of `swimProxy`; Frame axis drops the `asymmetry>0.5` override (parts only).
> Note this in the commit message so Area 0 follow-up can restore the descriptors.

**CARE/safety note (audit #C4 / design §12 C4):** the **hysteresis is on the quantile crossing, not
an absolute value** — "genuine divergence still re-bins while edge flicker does not." `PlanCode` is
**pure interpretation**: it returns an int read only by the (future) name/census; it never feeds the
sim (§9 Phase 5).

**VERIFY (runtime):**
1. `check_compile_errors` clean.
2. `play_game`; read `[BINS] occupied N/27`. Healthy radiation occupies **several** codes (not 1–2,
   never >27). Early on (few generations) expect a handful; it should grow, not collapse.
3. Confirm code stays within 0..26 (no `incertae` floods in any later name — checked in Task 4).
4. `[LIFE]` identical to pre-change (still nothing in the name/census reads `plan`).

**Commit:** Narrative `PlanCode` + `FormWord`/`FormEpithet` + `binHysteresisStatic` + the `Add` plan
compute (logged only) + the `[BINS] occupied` diagnostic.

---

## TASK 4 — `Name(eff, carnivory, plan)` overload; fold the form word into the displayed name

**Subject:** `Leg C: 3-arg Name overload appends the bauplan word; 2-arg Name kept for [NAME] log`

**Files / anchors:**
- `Narrative.cs` `Name(float[] eff, float carnivory)` line 24–35. Add an overload; keep the 2-arg one.

**Change.** Add the overload that appends one form word; the 2-arg version is unchanged and still used
by the avg-eff `[NAME]` log (`OceanColony.cs:815`, which has no single body → no plan):

```csharp
// 3-arg overload: same genus/species, plus a bauplan form word (Leg C). The 2-arg Name stays for the
// avg-eff [NAME] summary log (line 815) and any caller without a concrete body.
public static string Name(float[] eff, float carnivory, int plan)
{
    string baseName = Name(eff, carnivory);            // reuse the genus+species path verbatim
    return plan >= 0 ? $"{baseName} {FormEpithet(plan)}" : baseName;
}
```

Note: the form word becomes a **third token**. The Census split (Task 6) keys on the full string and
splits genus off the first space; the species field then carries `"<epithet> <formword>"`. This matches
design §7.2 ("the plan word rides in the species field").

**VERIFY:** `check_compile_errors` clean. This task adds the overload but nothing calls it yet
(Census/WarpTo updated in Tasks 6/7). `play_game`; `[LIFE]`/`[NAME]` identical (2-arg path untouched).
Commit.

---

## TASK 5 — Thread `prevPlan` (parent's plan) through `Reproduce → Add`

**Subject:** `Leg C: thread parent plan into Add so child PlanCode has hysteresis reference`

**Files / anchors:**
- `OceanColony.cs` `Add` signature line 156; `Reproduce` call sites lines 764, 765, 769; founder
  calls lines 132/134/137 (pass `-1`).

**Change.** Replace the (foundations-removed) `speedSeed` param slot — or add a trailing param if
foundations hasn't removed it yet — with `int prevPlan = -1`:

```csharp
Ent Add(BodyGenome g, Vector3 at, float energy, bool vent, Vector3 home,
        float[] eff = null, int gen = 0, float carnivory = 0f, int prevPlan = -1)
```

Inside `Add`, the Task-3 line becomes the real version:

```csharp
e.plan = Narrative.PlanCode(m, prevPlan, binQ);
```

`Reproduce` passes the **parent's** plan at all three `Add` calls (lines 764/765/769), replacing the
`c.speed` (speedSeed) argument:

```csharp
if (chemo) Add(child, dest + ..., arriveE, true, dest, ce, c.gen + 1, cv, c.plan);
else { ... Add(child, ..., arriveE, false, Vector3.zero, ce, c.gen + 1, cv, c.plan); }
...
else Add(child, c.pos + ..., c.energy, chemo, c.home, ce, c.gen + 1, cv, c.plan);
```

Founder calls (`SeedColony`, lines 132/134/137) already omit the trailing arg → default `-1` → "no
parent plan, take raw bin" (Task 3's `prevBin < 0` branch). Confirm they still compile with the new
default.

**CARE note:** if foundations has NOT yet removed `speedSeed`, do NOT silently drop it — add `prevPlan`
as a second trailing param and leave `speedSeed` threading intact, to keep this commit purely additive.
Note which case applied in the commit message.

**VERIFY (runtime):**
1. `check_compile_errors` clean.
2. `play_game`; read `[BINS] occupied N/27` over several 8s ticks. With hysteresis now anchored to the
   real parent plan, **occupancy should be stable and the per-tick churn lower** than Task 3 (where
   every child re-binned from -1). No collapse to 1–2.
3. `[LIFE]` D-count/mass/parts identical (plan still only affects logging until Task 6 folds it into
   the name). Confirm no extinction.

**Commit:** the signature change + the three `Reproduce` call updates + the real `e.plan` line.

---

## TASK 6 — Fold `plan` into the Census key (`(genus, species, plan)`); divergent forms = distinct rows

**Subject:** `Leg C: Census keys on (genus,species,plan) so bauplans are distinct radiation rows`

**Files / anchors:**
- `OceanColony.cs` `Census()` lines 980–1006. Key build at line 986 (`full = Narrative.Name(...)`),
  genus/species split at line 989, `Species` class lines 975–979.

**Change.** Use the 3-arg name as the Census key. The genus is still the first token; the species field
carries `"<epithet> <formword>"` (design §7.2). Add a `plan` field to `Species` so Area 3 / WarpTo can
read it back:

```csharp
public class Species
{
    public string genus, species, desc; public int count; public bool vent; public int plan;   // NEW: plan
    public float[] avgEff; public float avgMass, avgEnergy, avgDensity, avgSpeed, avgGen, avgCarn;
}
```

In `Census()`:

```csharp
string full = Narrative.Name(c.eff, c.carnivory, c.plan);   // 3-arg: genus species formword
if (!map.TryGetValue(full, out var s))
{
    int sp = full.IndexOf(' ');
    s = new Species {
        genus   = sp > 0 ? full.Substring(0, sp) : full,
        species = sp > 0 ? full.Substring(sp + 1) : "",     // "<epithet> <formword>" rides here (design 7.2)
        vent = c.vent, desc = Narrative.Describe(c.eff, c.vent), avgEff = new float[F_Count],
        plan = c.plan                                        // first-seen plan for this key
    };
    map[full] = s;
}
```

**CARE/safety note — EVENTS stays genus-only (audit #C4 / design §7.2):** the event stream at
`OceanColony.cs:828` iterates `Census()` and groups by `sp.genus` only. Since we **did not change the
genus token**, EVENTS continues to emit only on genus emergence/extinction → **no "new form" spam**
[fix C4, verified line 828 vs 986]. Do not touch line 828.

**Row-count caution (design M3):** the 3-key can in theory reach genera×27 (~1,100) rows. Census
itself just builds the dictionary; the **display** caps to top-N — that capping is Area 3's Morphology
view. Here, confirm Census doesn't blow up memory (it groups the live pop; bounded by pop.Count).

**VERIFY (runtime):**
1. `check_compile_errors` clean.
2. `play_game`, open **F3** → the existing radiation/evolution tab (the one whose rows come from
   `Census()`). Rows now read e.g. `Pelagodon velox fusiform ×N`. Distinct bauplans of the same
   genus+species appear as **separate rows** = the radiation made visible.
3. Watch over many 8s ticks: **no name flicker** generation-to-generation (a row shouldn't oscillate
   its form word every tick — hysteresis from Task 5 holds it). Occupied named rows healthy, not a
   single lumped row, not hundreds of one-creature rows.
4. **EVENTS tab:** still only `"<Genus> has emerged/died out"` — NO form-word spam. (Critical C4 check.)
5. `[LIFE]` D/R counts unchanged (Census is read-only interpretation).

**Commit:** `Species.plan` field + the 3-arg key in `Census()`.

---

## TASK 7 — `WarpTo(genus, species, plan)` 3-key match (audit #L4) — keep 2-arg for back-compat

**Subject:** `Leg C / audit #L4: WarpTo matches (genus,species,plan) so form-bearing names warp`

**Files / anchors:**
- `OceanColony.cs` `WarpTo(string genus, string species)` lines 879–903; the match at line 885
  (`Narrative.Name(c.eff, c.carnivory) != full`).

**Change.** Add a 3-arg overload that reconstructs the **same 3-key the Census/panel display** and
matches per candidate. Keep the 2-arg method (delegating to the 3-arg with `plan = -1` would change its
match string, so instead keep 2-arg matching the 2-arg name for any legacy/plant-adjacent caller):

```csharp
// 3-key warp: matches the form-bearing name the Evolution panel now displays (audit #L4).
public bool WarpTo(string genus, string species, int plan)
{
    string full = genus + " " + species;                 // species already carries "<epithet> <formword>"
    for (int i = 0; i < pop.Count; i++)
    {
        var c = pop[i];
        if (Narrative.Name(c.eff, c.carnivory, c.plan) != full) continue;   // 3-key match (was 2-key, line 885)
        WarpToEnt(c);
        return true;
    }
    return false;
}
```

Refactor the existing warp body (lines 886–900: fpc lookup, position set, look-rotation, `[WARP]` log)
into a small `void WarpToEnt(Ent c)` and have **both** `WarpTo` overloads call it — avoids duplicating
the CharacterController dance. The 2-arg `WarpTo` keeps its existing 2-arg `Narrative.Name` match
(line 885) so nothing that still calls it breaks.

> **Why the 3-arg name in the match must equal the Census key:** the panel passes `s.genus`,
> `s.species`, `s.plan` from a `Species` row, where `species` is `"<epithet> <formword>"` and `s.plan`
> is the row's plan. `Narrative.Name(c.eff, c.carnivory, c.plan)` for a creature in that row yields
> `"<genus> <epithet> <formword>"` — exactly `genus + " " + species`. So the per-candidate match is
> consistent with how the row was keyed in Task 6. (design §7.3.)

**CARE/safety note (audit #L4 / design §12 L4):** today `WarpTo(genus, species)` matches the **2-arg**
name while the panel will display the **3-arg** name — that mismatch "would make warp-to-species
silently fail for every form-bearing name." The fix is exactly this 3-key overload + the
AnalyticsScreen call update (Task 8). **Plant warp (`WarpToPlant`) is unaffected** — do not touch it.

**VERIFY (runtime):** compile clean. Full verify is paired with Task 8 (the call site). After Task 8:
click a form-bearing species row in F3 → player warps next to a matching individual; `[WARP]` log
prints the full 3-token name. Before Task 8, just confirm compile + that the 2-arg path still works if
anything calls it.

**Commit:** the `WarpTo(genus, species, plan)` overload + `WarpToEnt` extraction (2-arg unchanged in
behavior).

---

## TASK 8 — Update `AnalyticsScreen.cs:208` to call `WarpTo(s.genus, s.species, s.plan)` (audit #L4)

**Subject:** `audit #L4: Evolution panel warp button passes the plan (3-key WarpTo)`

**Files / anchors:**
- `Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs:208` — the species-row button calls
  `colony.WarpTo(s.genus, s.species)`.

**Change.** One line:

```csharp
... && colony != null) { colony.WarpTo(s.genus, s.species, s.plan); ToggleShow(); break; }
```

`s` is the `OceanColony.Species` from `census` (`SampleRadiation`, line 121), which now carries `plan`
(Task 6). The button label (`{s.genus} {s.species}`) already shows the form word because `s.species`
carries it.

**CARE note:** this is the **minimal** AnalyticsScreen edit this area makes. The Morphology *view*
(scatter, BodyCensus, top-N) is Area 3. Do not add tabs/views here.

**VERIFY (runtime):**
1. `check_compile_errors` clean.
2. `play_game`, F3 → evolution/radiation tab. Rows show 3-token form-bearing names. **Click a row** →
   the view warps to a living individual of that exact bauplan; `[WARP] -> <Genus> <epithet> <formword>`
   logs with the position. Click several distinct-form rows → each lands on a matching body (not a
   silent no-op).
3. A row that just appeared (rare form) still warps (the candidate exists; match string equals key).
4. Plant warp button still works (regression check — untouched).

**Commit:** the one-line call update.

---

## TASK 9 — Per-plan morpho accumulators in Census (for Area 3's Morphology view) + RE-TUNE PASS

**Subject:** `Leg C: per-species morpho averages in Census + bin/hysteresis re-tune pass`

This is the **single coupled re-tune pass** for the bins+PlanCode+hysteresis bundle (Tasks 1/3/5),
plus the small additive accumulators Area 3 will read. Pieces committed separately within this task if
they're logically separable, but the re-tune is one focused session.

**Part A — morpho accumulators (additive, design §8).** In `Census()` (lines 994–1002), accumulate the
per-species morpho averages the Morphology view needs (all already cached on `Ent`):

```csharp
// Species class additions:
public float avgFineness, avgPropArea, avgAsymmetry, avgSwimProxy;
```
```csharp
// in the accumulation loop (after line 994's s.avgMass += ...):
s.avgFineness += c.fineness; s.avgPropArea += c.propArea; s.avgAsymmetry += c.asymmetry; s.avgSwimProxy += c.swimProxy;
// in the normalize loop (after line 1001's s.avgMass /= n; ...):
s.avgFineness /= n; s.avgPropArea /= n; s.avgAsymmetry /= n; s.avgSwimProxy /= n;
```

> Precondition: `Ent` carries `fineness/propArea/asymmetry/swimProxy` from Area 0/1. If any is absent,
> add only the ones present and flag the rest for Area 0 follow-up. These are pure read-outs (design §8:
> "extra `+=` in the existing census loop").

**Part B — RE-TUNE pass (the coupled bundle).** With the full chain live (bins → PlanCode → hysteresis
→ name → census → warp), tune for **healthy occupancy without flicker** (design §9 Phase 5 verify):

- Read `[BINS] occupied N/27` over a long run (several minutes / many generations). Target: a healthy
  spread — comfortably more than 1–2, never pinned at 27, tracking the radiation as it spreads.
- Watch F3 rows for **flicker**: if form words oscillate tick-to-tick on a stable lineage, raise
  `binHysteresis` (e.g. 0.10 → 0.15–0.20). If genuine divergence is too sticky (new forms never get
  their own row), lower it.
- If occupancy collapses to 1–2 despite quantiles, check the Frame `asymmetry>0.5` override isn't
  swallowing everything (lower threshold or confirm `asymmetry` is populated) and that `binSampleCap`
  is sampling enough of the pop.
- Set `logBins` to its shipping default (likely `false` once verified; keep `true` if the owner wants
  the diagnostic).

**CARE/safety note:** this re-tune touches **only naming/binning dials** — `binHysteresis`,
`binSampleCap`, `logBins`, and the Frame asymmetry threshold. **None feed the sim** (no economy, no
selection). So the boom-bust contract is not in play here; the only failure modes are name flicker
(too little hysteresis) or fragmentation/lumping (bins mis-tuned). All dials are serialized for
inspector tuning per the global constraint.

**VERIFY (runtime):**
1. `check_compile_errors` clean.
2. Long `play_game`. `[BINS] occupied N/27` healthy and stable; F3 rows show a **radiation of named
   bauplans** that does NOT flicker generation-to-generation; EVENTS still genus-only; warp lands on
   form-bearing names. Distinct niches show distinct dominant form words (sanity, not a hard gate —
   the selective pressure that separates them is Area 1's Legs A/B; here we only confirm the *naming*
   reflects whatever morphology exists).
3. `[LIFE]` colony stable (D ≈ baseline), no extinction across the run — confirms naming truly never
   fed back.
4. Final FPS unchanged from area start.

**Commit(s):** (a) the morpho accumulators; (b) the re-tune dial values (a small separate commit
adjusting serialized defaults / `logBins`), so the tuning is revertible independently of the feature.

---

## Area-2 done-criteria (design §9 Phase 5 + §12 C4/L4/M3)

- Occupied bauplan-code count is **healthy** (quantile bins never collapse to 1–2, never exceed 27 per
  genus) [C4].
- **No name flicker** generation-to-generation on stable lineages [C4].
- **EVENTS stays genus-only** — no form-word spam [C4, line 828 untouched].
- `WarpTo` lands on **form-bearing names** from the panel [L4]; the AnalyticsScreen:208 call is updated.
- Census exposes `plan` + per-plan morpho averages for Area 3's Morphology view (scatter + top-N rows
  built there) [M3].
- The colony is **stable across the whole run** — naming never fed back into the sim.

## Global constraints honored (design §13)

- **No git attribution trailers** in any commit (user CLAUDE.md / design §13).
- **Forward-only render** — no shader/material/scene changes in this area.
- **Serialized dials** — `binHysteresis`, `binSampleCap`, `logBins` are public serialized fields under
  `[Header("Form — naming (Leg C)")]`; new code-only constants use code defaults.
- **LOD invariant** untouched — naming is data-tier interpretation; no near/far behavior change.
- **Small, individually-verifiable commits** — 9 tasks, each one commit (Task 9 may split into 2), each
  with a runtime compile→play→read-logs/panel verify; the one coupled bundle (bins/PlanCode/hysteresis)
  gets a single re-tune pass at the end.
