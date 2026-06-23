# Area 0 — Foundations & Cleanup (implementation plan)

Status: ready to implement. Branch: `trait-architecture`.
Scope: the safe, behavior-preserving shared infra + dead-code/QW cleanup that **every later area
builds on**, landed FIRST. From the audit (`2026-06-23-consolidation-optimization-audit.md`): the
TraitSchema centralization (#24, subsuming #5/#20/#21), the single `BodyGenome.Measure()→Morpho`
walk (#6), the trophy-argmax + invest-sum static helpers (#1/#2), and the dead-code / quick-win
sweep (#7, #16–#22). Ordered so the **silent-renumber landmine** (F_*/Names) is gone before any
trait work begins.

**Hard rules honored here**
- SMALL, individually-verifiable commits. **One task = one commit.** No mega-commits.
- No unit tests in the project → **verify each step at RUNTIME** via Coplay MCP:
  `check_compile_errors` → `play_game` → read `[LIFE]` / `[METRICS]` / `[PLANT]` / `[NAME]` logs +
  F2 (Dashboard) / F3 (Analytics) panels → `commit`.
- Every task in this area is **behavior-preserving** (the one exception, #6 Measure(), is verified
  by a HARD DIFF of the `[LIFE]` mass/parts/mouth/bulk/density numbers against pre-change — a
  byte-equivalent refactor, not a behavior change).
- No git attribution trailers (user CLAUDE.md). Render Forward-only. New code constants use code
  defaults; no inspector wiring is required by any Area 0 task (none add serialized dials).

**Why this order (foundations-first within Area 0)**
1. Pure dead-code deletions first (zero coupling, shrink the surface area everything else reads).
2. The QW perf/cleanup sweep (each isolated to one file).
3. TraitSchema centralization (#24) — the single source of truth for F_*/P_*; **removes the
   silent-renumber hazard** before any later area touches the trait vector. Subsumes #5/#20/#21.
4. The two static helpers (#1 trophy-argmax, #2 invest-sum) — load-bearing copy-paste hazards,
   bit-identical, used by later areas.
5. The `Measure()→Morpho` fusion (#6) LAST in Area 0 — it is the one M-effort refactor and the
   only one needing a hard diff; everything before it is trivially safe.

**Cross-area dependency assumed by LATER areas (this area provides, does not consume):**
- Area 1 (data-tier), Area 2 (morphology), Area 3 (analytics) all assume **TraitSchema** (public
  `F_*` + `Names` + `F_Count` with `Names.Length==F_Count` assert; `PlanktonField.P_*` already
  public) and **`BodyGenome.Measure()→Morpho`** (+ the six legacy walks kept as thin wrappers) and
  the **`TrophyOf(float[])` / `InvestSum(float[])`** static helpers exist after Area 0.
- Note on `F_Loco`: Area 0 **does NOT touch F_Loco** (that is evolution-of-form Leg A / audit #23,
  Area 2). Area 0 only deletes the *orphaned* headless swim-evaluators (#16) that were the dead
  bridge around it, and centralizes the index constants so the later demotion can keep slot 2 inert
  without a reindex. The `speedSeed` removal (#17) is independent dead-param cleanup, not F_Loco work.

---

## Task list (each = one commit)

0.1  Delete `CreatureSwim.cs` + `SwimEval.cs` (orphaned headless swim-evaluators) — #16
0.2  Remove the vestigial `speedSeed` parameter from `Add()` + its call sites — #17
0.3  Delete the 4 unused legacy dials in `OceanColony` (`feedRate`, `shadeRadius`, `shadeK`, `feedAreaRef`) — #18
0.4  Delete unused `Ent.shade` + write-only `Ent.home` — #19  ⚠ CARE
0.5  Delete `Narrative.DescribePlant()` (unused, drift-prone) — #20
0.6  Delete dead `OceanColony.TraitNames` property — #21
0.7  StatsScreen: drop the per-frame `[STATS]` Debug.Log — #7
0.8  StatsScreen: throttle `Build()` + reuse one StringBuilder — #8
0.9  UnderwaterTint: sample the world once/frame (move `Sample` out of OnGUI) — #9
0.10 Minimap: Repaint-guard the vent/heading OnGUI work + cache `Camera.main` — #10
0.11 Retire the legacy `Plankton` class (detach component, keep the GO, delete files) — #22  ⚠ CARE
0.12 Add `TraitSchema` (public `F_*` + `Names` + `F_Count`, length assert) — #24  ⚠ CARE
0.13 Redirect `Narrative` + `AnalyticsScreen` to TraitSchema named symbols (subsumes #5) — #5/#24  ⚠ CARE
0.14 Add `static int TrophyOf(float[] eff)` helper; delegate the 3 argmax sites — #1
0.15 Add `static float InvestSum(float[] eff)` helper; delegate the 3 sum sites — #2
0.16 Fuse the 5 metric walks into one `BodyGenome.Measure()→Morpho`; six methods become wrappers — #6  ⚠ CARE

---

## 0.1 — Delete `CreatureSwim.cs` + `SwimEval.cs` (orphaned headless swim-evaluators)  [#16, QW]

**Files / anchors**
- Delete `Assets/ProceduralWorld/Scripts/Life/CreatureSwim.cs` (+ `.cs.meta`).
- Delete `Assets/ProceduralWorld/Scripts/Life/SwimEval.cs` (+ `.cs.meta`).

**Pre-confirm (already done against live source):**
- `CreatureSwim` (static `Run`/`Evaluate`) has **no callers** in the live tree. The
  evolution-of-form design proposes adding `CreatureSwim.EvaluateGenomes(...)` for its calibrator —
  but that is **Area 2 work**, not Area 0. Per the audit (#16) the file is dead *today*; Area 2 will
  re-introduce only the slice it needs. Deleting now is correct (no current consumer); Area 2 owns
  re-adding any calibration helper.
- `SwimEval` (MonoBehaviour) is referenced nowhere in code; verify it is **not attached** in
  `SampleScene.unity` before deleting (grep the scene for its `.cs.meta` guid; if a stale component
  block exists, remove that block in the same commit).
- `OceanColony.Add` comment at L165 already states swim-eval was removed; no live `Enqueue` call.

**Change:** delete the two `.cs` files and their `.meta`. If a SwimEval component block survives in
the scene, delete that MonoBehaviour block too (it would be a missing-script otherwise).

**VERIFY:** `check_compile_errors` (no unresolved `CreatureSwim`/`SwimEval` refs) → `play_game` →
`[LIFE]` line appears within ~8 s with a non-zero D/R count → no `MissingReferenceException` /
"missing script" warning in `get_unity_logs`. **Commit:** `Delete orphaned headless swim-evaluators (CreatureSwim, SwimEval).`

---

## 0.2 — Remove the vestigial `speedSeed` parameter  [#17, QW]

**Files / anchors** — `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs`
- `Add(...)` signature, **L156**: trailing param `float speedSeed = -1f` — never read in the body.
- Call sites in `Reproduce`: **L764**, **L765**, **L769** each pass `c.speed` as the last arg.

**Change:** drop the `speedSeed` param from the `Add` signature (L156) and remove the trailing
`c.speed` argument from the three `Reproduce` calls (L764/765/769). Nothing reads it; `c.speed` is
already set inside `Add` at L163 from `eff[F_Loco]`. Pure dead-param removal.

```csharp
// L156 before:  Ent Add(..., float carnivory = 0f, float speedSeed = -1f)
// L156 after:   Ent Add(..., float carnivory = 0f)
// L764 before:  Add(child, dest + ..., arriveE, true, dest, ce, c.gen + 1, cv, c.speed);
// L764 after:   Add(child, dest + ..., arriveE, true, dest, ce, c.gen + 1, cv);
```

**VERIFY:** `check_compile_errors` → `play_game` → `[LIFE]` D/R counts stable vs 0.1 baseline; `[METRICS]`
`born`/`died` advancing. **Commit:** `Remove vestigial speedSeed param from Add().`

---

## 0.3 — Delete 4 unused legacy dials in `OceanColony`  [#18, QW]

**Files / anchors** — `OceanColony.cs`
- **L27** `public float feedRate = 5f;` (comment: "legacy; grazing uses grazeBite/grazeEnergy now")
- **L29** `public float shadeRadius = 16f, shadeK = 0.7f;` (comment: "legacy; depletion replaced shading")
- **L37** `public float feedAreaRef = 1.5f;` (comment: "legacy ... superseded by mouth gape")

**Pre-confirm:** grep `OceanColony.cs` for each identifier → only the declaration line matches (no
reads). **NB (audit):** `Plankton.cs` has its OWN unrelated `feedRate` (L22) — do **not** touch it;
this task removes only the `OceanColony` field.

**Change:** delete those four serialized fields. They are public serialized fields; deleting them
drops them from the OceanColony inspector but no code or scene-saved value depends on them (the
scene may carry stale serialized values which Unity will simply discard — harmless).

**VERIFY:** `check_compile_errors` → confirm the OceanColony inspector no longer shows the 4 fields
(`get_game_object_info` on the colony GO, or eyeball the inspector) → `play_game` → `[LIFE]` /
`[METRICS]` unchanged. **Commit:** `Delete unused legacy dials (feedRate, shadeRadius, shadeK, feedAreaRef).`

---

## 0.4 — Delete unused `Ent.shade` + write-only `Ent.home`  ⚠ CARE  [#19, QW]

**Files / anchors** — `OceanColony.cs`, `Ent` class **L65–68**
- `Ent` field list (L68): `... public int ventIdx; public float prox; public int shade; public int parts; ...`
  and `... public bool vent; public Vector3 home; ...` (L67/68).

**Audit safety note (CARE):** `shade` is **never used** (safe). `home` is **write-only** — it is
*assigned* at construction in `Add` (L160: `home = home`) and passed at several call sites
(`SeedColony` L134, `Reproduce` L764/769 pass a `home` arg into `Add`). Before deleting `home`:
1. Confirm `home` is **never read** anywhere (grep `.home` reads vs writes — verified: only assigned,
   never consumed in any expression).
2. Removing `home` means removing the `Vector3 home` **parameter** of `Add` too, and dropping the
   `home` argument from every `Add` call (`SeedColony` L132/134/137, `Reproduce` L764/769, and the
   non-dispersing `Add` at L769's else branch which passes `c.home`). This is the "obvious fix is
   unsafe if rushed" part: it touches the `Add` signature AND every caller. Do it carefully and
   compile after each.

**Change:**
- Delete `public int shade;` from `Ent` (L68).
- Delete `public Vector3 home;` from `Ent` (L67/68), remove `home = home` from the `Add` initializer
  (L160), remove the `Vector3 home` parameter from `Add` (L156), and drop the `home`/`v`/`Vector3.zero`
  argument from every `Add` call site (SeedColony + Reproduce). The vent-seeking flag is the `vent`
  bool, which stays.

**VERIFY:** `check_compile_errors` (all `Add` calls re-matched) → `play_game` → `[LIFE]` rifters
(R count) still seed at vents and persist (proves vent assignment path is intact even without the
unused `home` cache) → D/R/S counts match the 0.3 baseline. **Commit:** `Delete unused Ent.shade and write-only Ent.home (+ Add home param).`

---

## 0.5 — Delete `Narrative.DescribePlant()`  [#20, QW]

**Files / anchors** — `Assets/ProceduralWorld/Scripts/Life/Narrative.cs`, **L65–73**
- `public static string DescribePlant(float[] e)` — unused, and a drift-prone hand-copy of plant
  indices (`Light=0, Tough=2, Toxic=3, Growth=4`). The live plant-naming path is `NamePlant` (L55).

**Pre-confirm:** grep the tree for `DescribePlant(` → zero callers (the plant census/HUD uses
`NamePlant` + `DescribePlankton`, not `DescribePlant`).

**Change:** delete the method (L65–73). (This folds into #5/#24 conceptually but is committed alone
as a clean dead-method deletion; the index dedup itself lands in 0.13.)

**VERIFY:** `check_compile_errors` → `play_game` → `[PLANT]` line still lists strain names
(`Heliophyton`/etc.) and the F3 Radiation tab PLANTS column still populates. **Commit:**
`Delete unused Narrative.DescribePlant().`

---

## 0.6 — Delete dead `OceanColony.TraitNames` property  [#21, QW]

**Files / anchors** — `OceanColony.cs`, **L971**
- `public string[] TraitNames => new[] { "metabolism", "feeding", "locomotion", "jaws", "detox",
  "pressure", "senses" };` — 7 names for 14 slots, **zero callers**, allocates a new array each get.

**Pre-confirm:** grep `TraitNames` → only the declaration (no reader). The authoritative name table
is introduced in 0.12 (`TraitSchema.Names`, length-14); this dead 7-element stub is removed first so
0.12 has no near-duplicate to collide with.

**Change:** delete the `TraitNames` property (L971).

**VERIFY:** `check_compile_errors` → `play_game` → no behavior change (nothing read it). **Commit:**
`Delete dead OceanColony.TraitNames property.`

---

## 0.7 — StatsScreen: drop the per-frame `[STATS]` Debug.Log  [#7, QW]

**Files / anchors** — `Assets/ProceduralWorld/Scripts/StatsScreen.cs`, **L26** (inside `Update`)
- `if (Time.time - lastLog > 5f) { lastLog = Time.time; Debug.Log("[STATS] " + text.Replace(...)...); }`
  — a 5 s log doing 3 string `Replace` allocations, **zero consumers** (the HUD reads `Readout`,
  not the log).

**Change:** delete the `[STATS]` log block (L26) and the now-unused `float lastLog;` field (L11).
Leave `Build()` + `Readout` intact (they feed Dashboard's World tab).

**VERIFY:** `check_compile_errors` → `play_game` → confirm `[STATS]` no longer appears in
`get_unity_logs` while the F2 Dashboard World readout (pos/depth/temp) still updates live. **Commit:**
`StatsScreen: drop the unused per-frame [STATS] debug log.`

---

## 0.8 — StatsScreen: throttle `Build()` + reuse one StringBuilder  [#8, QW]

**Files / anchors** — `StatsScreen.cs`
- `Update()` **L25** calls `text = Build();` **every frame** even when the panel is hidden.
- `Build()` **L29–56** allocates a fresh `StringBuilder` each call.

**Change (behavior-preserving):**
- In `Update`, throttle the `Build()` call to ~0.3 s (a `buildTimer += Time.deltaTime; if
  (buildTimer >= 0.3f) { buildTimer = 0f; text = Build(); }`), and skip building entirely when the
  panel is not contributing (it's per-frame-glanceable text; 0.3 s staleness is invisible).
  Keep the F1 toggle responsive (it only flips `show`, doesn't need a rebuild).
- Hoist a single `readonly StringBuilder _sb = new StringBuilder();` field and `_sb.Clear()` at the
  top of `Build()` instead of `new StringBuilder()`; return `_sb.ToString().TrimEnd()`.

**Caution:** Dashboard reads `stats.Readout` and calls `CalcHeight` on it (Dashboard L51/67) — make
sure `text` is non-null before the first build (initialize `text = ""` as today, L11). The 0.3 s
cadence must still beat Dashboard's per-frame read so the panel is never blank.

**VERIFY:** `check_compile_errors` → `play_game` → F2 World tab pos/depth/temp still update
(within ~0.3 s of moving) → `get_worst_gc_frames` shows the per-frame StringBuilder alloc gone from
StatsScreen. **Commit:** `StatsScreen: throttle Build() to 0.3s and reuse one StringBuilder.`

---

## 0.9 — UnderwaterTint: sample the world once/frame  [#9, QW]

**Files / anchors** — `Assets/ProceduralWorld/Scripts/UnderwaterTint.cs`
- `OnGUI()` **L16–30** calls `sampler.Sample(p.x, p.z)` (**L21**) — and OnGUI runs **twice per
  frame** (Layout + Repaint), so the world is sampled 2×/frame.

**Change (behavior-preserving):** move the `sampler.Sample` + the under-ocean test into `Update()`,
caching `bool underOcean` and the camera XZ once per frame. In `OnGUI` recompute only the
depth-alpha from the **live** camera Y (it's cheap and keeps the tint smooth as you sink) and early-
out on the cached `underOcean`. The depth term `(seaY - p.y)/40f` reads `Camera.main.transform.position.y`
live in OnGUI exactly as today, so the visual is identical; only the expensive `Sample` is hoisted.

**VERIFY:** `check_compile_errors` → `play_game` → dive below the sea surface over ocean: the blue
tint still appears and deepens with depth; surface over land shows no tint (the cached `underOcean`
gate still works). **Commit:** `UnderwaterTint: sample the world once per frame, not per OnGUI pass.`

---

## 0.10 — Minimap: Repaint-guard OnGUI + cache `Camera.main`  [#10, QW]

**Files / anchors** — `Assets/ProceduralWorld/Scripts/Minimap.cs`, `OnGUI()` **L54–93**
- The vent-marker loop (L69–82) + heading trig (L85–89) rerun on **both** the Layout and Repaint
  passes. `Camera.main` is fetched in OnGUI (L86) — a scene search twice/frame.

**Change (behavior-preserving):**
- Wrap the draw work in `if (Event.current.type == EventType.Repaint)` (the map texture, vent dots,
  and arrow are pure draw — no layout). Keep the early-out (`map==null || player==null`) before the
  guard.
- Cache `Camera.main` in a field, refreshed in `Update()` (Minimap already does lazy lookups in
  Update for `player`/`food`); use the cached cam for the heading in OnGUI.
- Precompute the constant `v / worldSize` per vent is optional micro-opt; the Repaint guard is the
  load-bearing win. (Vents are static after seeding, so caching the normalized list is safe, but
  keep it simple: the guard alone halves the cost.)

**VERIFY:** `check_compile_errors` → `play_game` → minimap renders, vent dots appear in correct
wrapped positions, the centre heading arrow rotates as you look around (proves the cached-cam
heading still updates). **Commit:** `Minimap: Repaint-guard the OnGUI draw work and cache Camera.main.`

---

## 0.11 — Retire the legacy `Plankton` class  ⚠ CARE  [#22, QW-code / M-scene]

**Files / anchors**
- `Assets/ProceduralWorld/Scripts/Plankton.cs` (209 lines) + `.cs.meta`
  — guid **`2a99acc3b0b82f24399866d2925dc637`** (confirmed from `Plankton.cs.meta`).
- `Assets/Scenes/SampleScene.unity`: the `Plankton` MonoBehaviour block is **&1327573238**,
  **lines 976–994**, on GameObject **&1327573235** — the SAME GameObject that carries
  **`OceanFood`** (&1327573236, lines 943–960). (Audit said "L987"; the live block is 976–994.)
- `OceanColony.cs` **L105–106**: `var oldPlankton = FindFirstObjectByType<Plankton>(); if
  (oldPlankton != null) oldPlankton.enabled = false;` — the disable block.

**Audit safety note (CARE) — verified:** the legacy `Plankton` is disabled-on-start but still
compiled, still attached, and still runs its one-time `Start()` allocations (`count: 1200` agents).
**The GameObject must be KEPT** — it carries the live `OceanFood` (the vent source the whole sim
needs). So this retires the *component*, not the GO.

**Change (do as one commit, but compile after each sub-step):**
1. In `SampleScene.unity`, delete only the `Plankton` MonoBehaviour block (lines 976–994,
   `--- !u!114 &1327573238` through its last serialized field `reproEnergy: 1.7`). Leave the
   GameObject `&1327573235`, its Transform `&1327573237`, and the `OceanFood` component `&1327573236`
   untouched.
2. In `OceanColony.cs`, delete the L105–106 disable block (the `FindFirstObjectByType<Plankton>()`
   lookup) — once the component is gone the lookup is dead.
3. Delete `Plankton.cs` + `Plankton.cs.meta`.

**Order within the commit:** edit the scene (remove the component) FIRST, then remove the
OceanColony lookup, then delete the file — so there is never a window where the scene references a
deleted script (which would log a missing-script error). The scene no longer references the guid, so
deleting the file is clean.

**VERIFY:** `check_compile_errors` → `play_game` → **vents still exist** (Dashboard F2 shows
`vents N` with N>0 and `colonies` populating; rifters/R count seeds and persists — proves OceanFood
survived) → `get_unity_logs` shows **no missing-script / NullReferenceException** and no `[LIFE]`
regression → confirm the GO still lists OceanFood (`get_game_object_info`). **Commit:**
`Retire legacy Plankton class (detach component, keep OceanFood GO, delete files).`

---

## 0.12 — Add `TraitSchema` (public F_* + Names + F_Count, length assert)  ⚠ CARE  [#24]

**Goal:** one compiler-checked source of truth for the creature trait indices + names, killing the
**silent-renumber landmine** (today F_* is a `const` block in `OceanColony` L60, Narrative keeps a
*private duplicate* at L10, and AnalyticsScreen uses magic `eff[3]/eff[6]` at L106 with a magic
length guard `13`). After this, adding/reordering a trait is a one-line edit checked by the assert.

**Files / anchors**
- New file `Assets/ProceduralWorld/Scripts/Life/TraitSchema.cs` (+ `.cs.meta` auto-generated).
- `OceanColony.cs` **L60**: the existing `const int F_Met=0 ... F_Count=14;` line.

**Change:**
1. Create `TraitSchema` as a `public static class` in namespace `ProceduralWorld.Life`, mirroring the
   live indices EXACTLY (re-confirmed against OceanColony L60):

```csharp
namespace ProceduralWorld.Life
{
    // Single source of truth for the creature trait-vector indices + names. F_Count must equal the
    // eff[] length used everywhere; the static assert below makes a silent renumber a compile/boot error.
    public static class TraitSchema
    {
        public const int F_Met=0, F_Feed=1, F_Loco=2, F_Crack=3, F_Detox=4, F_Press=5, F_Sense=6,
                         F_Photo=7, F_Chemo=8, F_Baro=9, F_Smell=10, F_Lateral=11, F_Electro=12,
                         F_Detritus=13, F_Count=14;

        // Length MUST equal F_Count (one name per slot). Order matches the F_* indices above.
        public static readonly string[] Names = {
            "metabolism","feeding","locomotion","jaws","detox","pressure","senses",
            "photosynthesis","chemosynthesis","baroreception","smell","lateral line","electroreception","detritus"
        };

        static TraitSchema()
        {
            if (Names.Length != F_Count)
                throw new System.Exception($"[TraitSchema] Names.Length {Names.Length} != F_Count {F_Count}");
        }
    }
}
```

2. In `OceanColony.cs`, replace the L60 `const` block with `using static
   ProceduralWorld.Life.TraitSchema;` at the top of the file (so the bare `F_Met`/`F_Photo`/… names
   keep working unchanged throughout OceanColony — every `eff[F_Photo]` etc. still compiles), and
   delete the local `const int F_Met...F_Count` declaration.

   **CARE:** `using static` brings the names into scope without renaming anything — OceanColony has
   dozens of `F_*` references; keeping them as bare identifiers (not `TraitSchema.F_Photo`) means a
   zero-diff body. Confirm no name clash (OceanColony has no other `F_*` symbol).

**Why the assert is a *static constructor* not a `Debug.Assert`:** it fires on first access in any
build (editor or player), turning a future renumber into an immediate, unmissable boot exception
rather than silent index drift — exactly the landmine this task removes.

**VERIFY:** `check_compile_errors` (OceanColony compiles with `using static`, no leftover `F_*`
unresolved) → `play_game` → no `[TraitSchema]` exception in `get_unity_logs` → `[LIFE]` /
`[METRICS]` identical to the 0.11 baseline (pure rename, zero behavior change). **Commit:**
`Add TraitSchema: public F_*/Names/F_Count with a length==F_Count assert.`

---

## 0.13 — Redirect Narrative + AnalyticsScreen to TraitSchema symbols  ⚠ CARE  [#5, #24]

**Goal:** kill the duplicated/magic indices that the silent-renumber would corrupt. (#5 folded into
#24.)

**Files / anchors**
- `Narrative.cs` **L10**: private `const int Met=0, ... Detritus=13;` (a hand-duplicate of F_*),
  used by `Name` (L26-27, `eff[Photo]/eff[Chemo]/eff[Detritus]`), `Dominant` (L17), `Describe`
  (L41-42 via `TraitWord`). **NB:** `Narrative.NamePlant` (L57) uses **plant** indices — those map
  to `PlanktonField.P_*` (already public), NOT F_*; route `NamePlant`'s locals to `P_*`.
- `AnalyticsScreen.cs` **L106**: `if (eff != null && eff.Length >= 13) { sJaws.Push(eff[3]);
  sSenses.Push(eff[6]); }` — magic `3`/`6` + magic length `13`.

**Change:**
- In `Narrative`, replace the L10 private `const` block. For the F_* references in `Name`/`Dominant`/
  `Describe`, add `using static ProceduralWorld.Life.TraitSchema;` and use `F_Photo`/`F_Chemo`/
  `F_Detritus`/`F_Count` (and drop the now-unused private aliases). **Keep** the `Epithet`/`TraitWord`
  string arrays as-is (those are Narrative's own presentation lexicon, not trait indices) — `Dominant`
  loops `i < eff.Length && i < Epithet.Length` which is unchanged.
- In `NamePlant` (L57), replace the local `const int Light=0,Structure=1,Tough=2,Toxic=3,Growth=4`
  with `PlanktonField.P_Light` etc. (P_* is already `public const`), so plant naming routes through
  the plant schema. (This is the #5 "route NamePlant through PlanktonField.P_*" item.)
- In `AnalyticsScreen.cs`, add `using static ProceduralWorld.Life.TraitSchema;` and rewrite L106 to
  `if (eff != null && eff.Length >= F_Count) { sJaws.Push(eff[F_Crack]); sSenses.Push(eff[F_Sense]); }`
  (the magic `3`→`F_Crack` (jaws), `6`→`F_Sense`, `13`→`F_Count`). The comment at L106 already
  documents F_Crack=3/F_Sense=6 — this makes it compiler-enforced.

**CARE:** This is a pure rename to the SAME numeric values — verify each redirected index equals the
old literal (Photo 7, Chemo 8, Detritus 13, Crack 3, Sense 6). The `[NAME]` log line and the F3
Traits/Radiation tabs must read identically afterward.

**VERIFY:** `check_compile_errors` → `play_game` → `[NAME]` line shows the same genus/epithet pattern
as before (e.g. `Pelagodon …` / `Bathynectes …`) → F3 **Traits** tab "jaws/senses" graph still
tracks → F3 **Radiation** tab animal + plant rows still name correctly (`Heliophyton`/etc.).
**Commit:** `Route Narrative + AnalyticsScreen through TraitSchema/P_* (kill duplicate+magic indices).`

---

## 0.14 — Add `static int TrophyOf(float[] eff)`; delegate the 3 argmax sites  [#1]

**Goal:** one shared photo/chemo/detritus argmax; today hand-written 3× with the identical `>=`
tie-rule (audit: byte-equivalent).

**Files / anchors** — `OceanColony.cs`
- The instance `int TrophyOf(Ent c)` **L675–681** (reads `c.eff[F_Photo]/F_Chemo/F_Detritus`).
- `Reproduce` **L750–751**: `int ct = (ce[F_Chemo] >= ce[F_Photo] && ...) ? 1 : (...) ? 2 : 0;`
- `Narrative.Name` **L26–27**: `int baseE = 0; if (ce >= pe && ce >= de) baseE = 1; else if (...) baseE = 2;`

**Change:** add a static helper (in `OceanColony`, or as a `TraitSchema`/static util — keep it in
`OceanColony` next to the existing `TrophyOf(Ent)` to minimize cross-file churn, and have
`Narrative.Name` call it):

```csharp
// 0 photo (plankton) / 1 chemo (vent) / 2 detritus (snow). Identical >= tie-rule everywhere.
public static int TrophyOf(float[] eff)
{
    float p = eff[F_Photo], ch = eff[F_Chemo], d = eff[F_Detritus];
    if (ch >= p && ch >= d) return 1;
    if (d  >= p && d  >= ch) return 2;
    return 0;
}
```

- Rewrite the instance `TrophyOf(Ent c)` (L675–681) to `=> TrophyOf(c.eff);`.
- Rewrite `Reproduce`'s `ct` (L750–751) to `int ct = TrophyOf(ce);`.
- In `Narrative.Name` (L26–27), call `OceanColony.TrophyOf(eff)` (or move the helper to `TraitSchema`
  so Narrative needn't depend on OceanColony — preferred: put `TrophyOf(float[])` in `TraitSchema`
  alongside the indices, and have both OceanColony's `TrophyOf(Ent)` and Narrative delegate to it).
  Either way the result is the **same int** for the same vector.

**CRITICAL (tie-rule parity):** the three current sites all use `>=` (not `>`), so when two bases
tie, the precedence is chemo > detritus > photo. The helper must reproduce that EXACTLY (the code
above does). Diff a few mixed vectors mentally / via the live `[LIFE]` D/R/S split to confirm no
reclassification.

**VERIFY:** `check_compile_errors` → `play_game` → the `[LIFE]` D / R / S guild counts and the
`[BIRTHS]` photic/vent/snow split match the 0.13 baseline exactly (any tie-rule slip would shift the
guild partition). **Commit:** `Add TrophyOf(float[]) helper; delegate the three argmax sites.`

---

## 0.15 — Add `static float InvestSum(float[] eff)`; delegate the 3 sum sites  [#2]

**Goal:** one 14-term eff sum; today hand-enumerated 3× (audit: bit-identical; auto-includes any
future trait in upkeep).

**Files / anchors** — `OceanColony.cs`
- `FarTick` metabolism **L579**: `float invest = c.eff[F_Met] + ... + c.eff[F_Detritus];`
- `Log` **L796**: `pop.Average(c => c.eff[F_Met] + ... + c.eff[F_Detritus])` (same 14 terms).
- `AvgInvest` **L972**: `for (...) for (int i=0;i<F_Count;i++) s += c.eff[i];`

**Change:** add a static helper and delegate:

```csharp
// Total trait investment = sum of all F_Count eff slots (drives upkeep). One definition so a new
// trait is automatically taxed.
public static float InvestSum(float[] eff)
{
    float s = 0f;
    for (int i = 0; i < F_Count; i++) s += eff[i];
    return s;
}
```

- L579: `float invest = InvestSum(c.eff);`
- L796: `pop.Average(c => InvestSum(c.eff))`.
- L972 (`AvgInvest`): inner sum → `s += InvestSum(c);`'s eff: `foreach (var c in pop) s += InvestSum(c.eff);`.

**Parity note:** the hand-written L579/L796 enumerations list exactly F_Met..F_Detritus (13 named
terms = indices 0..13 = all F_Count). The loop form sums the same 14 slots in index order — float
addition is order-sensitive, but all three sites already cover the identical set; the L972 loop
already iterates `0..F_Count`, so swapping L579/L796 to the loop form changes summation order
**within those two sites** only. The audit calls this "bit-identical" because the values are summed
once into a float either way; if a hair-width FP difference is ever observed in `[LIFE] inv`, it is
within display precision (`F2`). VERIFY confirms it.

**VERIFY:** `check_compile_errors` → `play_game` → `[LIFE]` `inv X.XX` and F3 Traits "investment"
series match the 0.14 baseline to displayed precision; metabolism burn (energy/death balance) shows
no regime change in `[METRICS]`. **Commit:** `Add InvestSum(float[]) helper; delegate the three sum sites.`

---

## 0.16 — Fuse the 5 metric walks into one `BodyGenome.Measure()→Morpho`  ⚠ CARE  [#6]

**Goal:** replace the five separate tree traversals (mass / area / intake / bulk / density), each run
per birth, with ONE `Measure()` walk returning a `Morpho` struct; the five existing public methods
become thin wrappers. **`PartCount()` stays SEPARATE** (its walk is uncapped + non-mirror-doubling —
folding it would change `Ent.parts`). Behavior-preserving; verified by a HARD DIFF.

This is the Area-0 stake-in-the-ground for evolution-of-form **Phase 0** (the design's "merge the
walks, zero behavior change"). Area 0 ships ONLY the merge + wrappers + the existing six aggregates
(mass/area/intake/bulk/avgDensity/parts). **The NEW shape descriptors** (fineness/girth/propArea/
asymmetry/compactness/swimProxy) and the dual 28/6-vs-16/5 cap regime are **Area 2** (evolution-of-
form Phase 1) — Area 0 does NOT add them. Keeping the scope to the existing five aggregates is what
makes the hard diff trivial.

**Files / anchors** — `Assets/ProceduralWorld/Scripts/Life/BodyGraph.cs`
- The five walks to fuse (all share the `parts >= 28 || depth > 6` cap + the `c.mirror` double-visit):
  - `EstimateMass`/`MassWalk` **L171–189** (note the `Mathf.Max(0.2f, …)` mass floor at L174).
  - `SurfaceArea`/`AreaWalk` **L193–210**.
  - `IntakeCapacity`/`IntakeWalk` **L213–225**.
  - `Bulk`/`BulkWalk` **L229–241**.
  - `AvgDensity`/`DensityWalk` **L244–259** (note the `v > 1e-4f ? vd/v : 4f` density fallback L248).
- `PartCount`/`Collect` **L162–167** — **DO NOT fold** (uncapped, no mirror-double; it must keep
  returning today's value for `Ent.parts`). Leave as-is.
- Caller: `OceanColony.Add` **L161** calls all six (`EstimateMass`, `PartCount`, `SurfaceArea`,
  `AvgDensity`, `IntakeCapacity`, `Bulk`).

**Change:**
1. Add a `public struct Morpho { public float mass, area, intake, bulk, avgDensity; }` in
   `ProceduralWorld.Life` (Area 0 fields only; Area 2 will extend this struct).
2. Add `public Morpho Measure()` that runs ONE recursive walk accumulating all five aggregates in a
   single `ref` accumulator, reproducing the EXACT per-walk arithmetic:
   - Same cap: `if (parts >= 28 || depth > 6) return;` and `parts++` (one shared part counter for the
     capped aggregates — same order the five walks each used, so the cap trips on the identical part).
   - Same mirror discipline: `foreach child { Walk(child); if (child.mirror) Walk(child); }`.
   - mass term per part = `Max(0.08,x) * ey * Max(0.2,z) * 4` with `ey = Surface?0.04:Max(0.08,y)`
     (BodyGraph L181–182).
   - area term = `Surface ? Max(0.2,x)*Max(0.2,z) : 0` (L203).
   - intake term = `port==Intake ? Max(0.1,x)*Max(0.1,z) : 0` (L222).
   - bulk term = `Segment ? Max(0.08,x)*Max(0.08,y)*Max(0.2,z)*density : 0` (L238).
   - density accumulators `vd += vol*density; v += vol` with `vol = Max(0.08,x)*ey*Max(0.2,z)`
     (same `ey`) (L255–257).
   - After the walk: `mass = Max(0.2f, massAccum)` (the L174 floor); `avgDensity = v>1e-4f ? vd/v : 4f`
     (the L248 fallback).
   - **Single shared cap is the subtle part:** each of the five walks today carries its OWN `parts`
     counter (independent caps), but they all walk the **same tree in the same DFS+mirror order**, so
     each hits the 28-cap at the identical part. Folding them under ONE shared counter therefore trips
     at the SAME part for all five → identical aggregates. (This is the audit's "same cap/mirror/order
     → same result".)
3. Convert the five public methods to wrappers:
   `public float EstimateMass() => Measure().mass;` (and area/intake/bulk/avgDensity likewise).
   Keep `PartCount()` and `Collect` untouched.
4. (Optional, same commit) `OceanColony.Add` may call `Measure()` once and read the fields instead of
   six method calls — but the simplest behavior-identical step is to leave `Add` calling the wrappers
   (each wrapper now calls `Measure()`); that is six `Measure()` calls per birth = still cheaper-or-
   equal isn't true. **Prefer:** change `Add` (L161) to one `var m = g.Measure();` then
   `mass=Mathf.Max(0.2f,m.mass)`→ already floored inside, so `mass=m.mass; area=m.area;
   mouth=m.intake; bulk=m.bulk; density=m.avgDensity;` plus `parts=g.PartCount();` (PartCount stays
   separate). This makes it ONE walk per birth (the net perf win) — but it is still byte-identical to
   the six-wrapper result. Do this in THIS commit since it's the same change set.

**CARE / safety (audit #6 + design fix H4/C2):**
- **HARD DIFF is the acceptance test.** The `[LIFE]` line prints `m{avg mass} p{avg parts}` for
  D and R, and `[METRICS]` prints `mouth {AvgMouth} bulk {AvgBulk}`. Capture these for ~40 s BEFORE
  this commit (from the 0.15 build) and AFTER; they must match to displayed precision. Parts must be
  IDENTICAL (PartCount untouched).
- **Do NOT add the dual cap regime or any shape descriptor here** — that is Area 2. Adding them now
  would break the "zero behavior change" guarantee and the hard diff.
- The mass floor (`Max(0.2)`) and density fallback (`4f`) MUST be reapplied exactly (a missed floor
  would change the smallest bodies' mass and thus metabolism).

**VERIFY:** `check_compile_errors` → `play_game` for ~40 s → compare `[LIFE]` `m`/`p` (D and R) and
`[METRICS]` `mouth`/`bulk` against the recorded 0.15 baseline — **must match** → `get_worst_cpu_frames`
/ FPS same-or-better (one walk replacing five at birth). If any number drifts, the fold has an
arithmetic/order mismatch — revert and re-diff term by term. **Commit:**
`Fuse the five BodyGenome metric walks into one Measure()->Morpho (wrappers preserved; PartCount separate).`

---

## End-of-area note

There is **no economy re-tune pass in Area 0** — every task here is behavior-preserving (#6 verified
by hard diff). The single coupled re-tune pass belongs to Area 1 (data-tier economy), per the
ecosystem-carrying-capacity design's sequencing. Area 0 simply lands the infra (TraitSchema, Measure/
Morpho, TrophyOf/InvestSum helpers) and the cleanup the later areas assume, each as its own small,
runtime-verified commit, with the silent-renumber landmine removed (0.12) before any later trait work.
