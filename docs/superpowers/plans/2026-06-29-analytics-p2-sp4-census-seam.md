# ColonyAnalytics phase-2 · SP2.4 — Read-only Ent/census seam + move Census/PlantCensus Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Introduce a **zero-allocation, no-escape read-only `Ent`/census seam** on `IColonyView` (the adversarially-chosen "Option C" cursor: `int EntCount` + `EntView ViewAt(int)` where `EntView` is a `readonly ref struct`), plus the taxonomy + plankton-census reads the builders need; then move the two **pure** builders `Census()` and `PlantCensus()` out of `OceanColony` into `ColonyAnalytics`, reading through that seam. Byte-identical `[LIFE]` census throughout.

**Architecture:** `EntView` wraps a single `Ent` and exposes value-copied scalar getters + `ReadOnlySpan<float> Eff` over the live `eff[]`. Because a `readonly ref struct` can't be boxed, stored in a field/array, or captured in a closure, neither the view nor the `Ent` reference can escape the call frame — the builders can *read* `Ent` but cannot mutate or retain it. `ViewAt`/`EntCount` allocate nothing per call. `CensusCached`/`PlantCensusCached` ownership and the genus/event detectors **stay in `OceanColony.ScanPopulation`** (they move atomically in SP2.5, per the decomposition's adversarial fix); this slice moves only the side-effect-free builders + the seam.

**Tech Stack:** Unity (C#), namespace `ProceduralWorld.Life`. Verification via Coplay `check_compile_errors` + the golden-master determinism test (user-run).

## Global Constraints
- **Augment, don't rewrite.** The builder bodies move with only mechanical seam substitutions (`pop[i]`→`_view.ViewAt(i)`, `c.X`→`v.X`, `c.eff[k]`→`v.Eff[k]`, `_taxonomy.X`→`_view.X`, `plankton.X`→`_view.PlanktonX`, `Time.time`/`F_Count`/`Narrative` stay direct). **Float accumulation order is preserved exactly** (same loops, same field order) → byte-identical census.
- **Read-only / no sim mutation / no RNG.** Both builders are pure reads; the seam hands out only scalars/copies + a `ReadOnlySpan` — no `Ent` handle escapes, nothing is mutated.
- **Zero per-tick alloc on the seam.** `EntView` is a stack-only `ref struct`; `Eff` is a span over the live array (no copy). (The builders themselves still allocate their dictionaries/lists exactly as today — unchanged.)
- **Verification:** `check_compile_errors` → golden green → commit. Targeted `git add` (never `-A`); no attribution trailers; Forward-only render.

## Scope
- **In scope:** add `EntView` + the cursor/taxonomy/plankton seam members to `IColonyView` + `OceanColony`; move `Census()` and `PlantCensus()` into `ColonyAnalytics`; reroute their callers.
- **Stays in `OceanColony` (SP2.5):** `CensusCached`/`PlantCensusCached` fields + their `ScanPopulation` assignments (`:1867-1868`); the genus-emerge/extinct + FirstOfGenus/FirstPredator detectors (`:1896-1966`); `ScanPopulation` itself.
- **EntView field set:** the **Census subset** (below). SP2.5 will *widen* `EntView` with the scan-loop-only fields (`pos`, `intakeThisTick`, `burnThisTick`, `births`, `girth`, `compactness`, `agility`, `id`) — a trivial non-breaking addition (more getters), explicitly deferred to keep SP2.4's surface bounded + testable.

---

## Task 0 — Pre-flight (no commit)
- [ ] **Step 1:** Confirm `Ent`'s fields read by `Census` are accessible from `ColonyAnalyticsTypes.cs` (same assembly/namespace `ProceduralWorld.Life`): `plan, eff, carnivory, vent, mass, energy, density, speed, gen, fineness, propArea, asymmetry, swimProxy, mouth, bulk, area, parts, bornTime` (public or internal). If any are `private`, widen to `internal`. Confirm `Narrative` (static) + `TraitSchema.F_Count` are accessible from `ColonyAnalytics`.
- [ ] **Step 2:** Grep callers: `Census()` is called at `ScanPopulation` (`:1867`) and `Log()` (`~:2511`, `AnalyticsWanted`-gated); `PlantCensus()` at `ScanPopulation` (`:1868`). Confirm no other callers. `check_compile_errors` clean; golden last green @ `d280293`+SP2.x (user-run).

---

## Task 1 — Add `EntView` + the read-only census seam (unused; byte-identical)

**Subject:** `feat: add EntView ref-struct + IColonyView read-only Ent/census seam (cursor + taxonomy + plankton)`

**Files:** Modify `ColonyAnalyticsTypes.cs` (add `EntView`), `OceanColony.cs` (implement seam) + the `IColonyView` decl.

- [ ] **Step 1: Add `EntView` to `ColonyAnalyticsTypes.cs`** (ensure `using System;` for `ReadOnlySpan`):
```csharp
        // Read-only, non-escaping view over one Ent (ColonyAnalytics phase-2 SP2.4). A readonly ref struct
        // cannot be boxed, stored in a field/array, or captured — so neither the view nor the Ent ref can
        // escape the call frame: callers may READ but never mutate or retain. Eff is a span over the live
        // eff[] (no copy). Field set = the Census-builder subset; SP2.5 widens it for the scan loop.
        public readonly ref struct EntView
        {
            readonly Ent _e;
            public EntView(Ent e) { _e = e; }
            public int    Plan       => _e.plan;
            public ReadOnlySpan<float> Eff => _e.eff;
            public float  Carnivory  => _e.carnivory;
            public bool   Vent       => _e.vent;
            public float  Mass       => _e.mass;
            public float  Energy     => _e.energy;
            public float  Density    => _e.density;
            public float  Speed      => _e.speed;
            public float  Gen        => _e.gen;
            public float  Fineness   => _e.fineness;
            public float  PropArea   => _e.propArea;
            public float  Asymmetry  => _e.asymmetry;
            public float  SwimProxy  => _e.swimProxy;
            public float  Mouth      => _e.mouth;
            public float  Bulk       => _e.bulk;
            public float  Area       => _e.area;
            public float  Parts      => _e.parts;
            public float  BornTime   => _e.bornTime;
        }
```
*(Match each getter's return type to the actual `Ent` field type — e.g. if `gen`/`parts` are `int`, type the getter `int`.)*

- [ ] **Step 2: Extend `IColonyView`** with the seam:
```csharp
        // --- read-only Ent/census seam (SP2.4) ---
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
```

- [ ] **Step 3: Implement the seam on `OceanColony`** (explicit-interface or public; match the existing `IColonyView` impl style):
```csharp
        int IColonyView.EntCount => pop.Count;
        EntView IColonyView.ViewAt(int i) => new EntView(pop[i]);
        string IColonyView.GenusOf(int plan) => _taxonomy.GenusOf(plan);
        string IColonyView.SpeciesEpithetOf(int plan) => _taxonomy.SpeciesEpithetOf(plan);
        bool   IColonyView.EstablishedOf(int plan) => _taxonomy.EstablishedOf(plan);
        int    IColonyView.PlanktonBands => plankton != null ? plankton.Bands : 0;
        int    IColonyView.PlanktonCells => plankton != null ? plankton.Cells : 0;
        bool   IColonyView.PlanktonIsOcean(int ci) => plankton.IsOcean(ci);
        Vector2 IColonyView.PlanktonCellCenter(int ci) => plankton.CellCenter(ci);
        float[] IColonyView.PlanktonStrainEffCopy(int ci, int band) => plankton.StrainEffCopy(ci, band);
        float   IColonyView.PlanktonDensityAt(float x, float y, int band) => plankton.DensityAt(x, y, band);
```

- [ ] **Step 4: Compile + golden.** `check_compile_errors` clean (the seam is added but unused → behavior unchanged). Golden green (byte-identical: no logic path changed). Commit.

---

## Task 2 — Move `Census()` into `ColonyAnalytics` (via the seam)

**Subject:** `refactor: move Census() into ColonyAnalytics behind the read-only Ent seam`

**Files:** Modify `ColonyAnalytics.cs`, `OceanColony.cs`.

- [ ] **Step 1: Add `Census()` to `ColonyAnalytics`** — the body moved verbatim with seam substitutions (`for i < _view.EntCount`, `var v = _view.ViewAt(i)`, `v.Plan`/`v.Carnivory`/…/`v.Eff[k]`, `_view.GenusOf/SpeciesEpithetOf/EstablishedOf`, `Time.time`, `TraitSchema.F_Count`, `Narrative.Name/Describe` direct). `Species` already lives in `ColonyAnalyticsTypes.cs` (SP2.1). Preserve the exact accumulation order:
```csharp
        public List<Species> Census()
        {
            var map = new Dictionary<string, Species>();
            for (int i = 0; i < _view.EntCount; i++)
            {
                var v = _view.ViewAt(i);
                string genus = _view.GenusOf(v.Plan);
                if (genus == null)
                {
                    string twoArg = Narrative.Name(v.Eff, v.Carnivory);   // see note: Narrative.Name signature
                    int sp2 = twoArg.IndexOf(' ');
                    genus = sp2 > 0 ? twoArg.Substring(0, sp2) : twoArg;
                }
                string key = genus + "\x00" + v.Plan;
                if (!map.TryGetValue(key, out var s))
                {
                    s = new Species {
                        genus = genus, species = _view.SpeciesEpithetOf(v.Plan),
                        established = _view.EstablishedOf(v.Plan),
                        vent = v.Vent, desc = Narrative.Describe(v.Eff, v.Vent),
                        avgEff = new float[TraitSchema.F_Count], plan = v.Plan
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
```
**Note on `Narrative.Name`:** its current signature takes `(float[] eff, float carnivory)`. `v.Eff` is a `ReadOnlySpan<float>`. If `Narrative.Name`/`Describe` require `float[]`, add a `ReadOnlySpan<float>` overload to `Narrative` (or have `EntView` also expose the eff array via an `internal` accessor used only by the moved builder) — pick the minimal change and keep it byte-identical. Confirm in Task 0.

- [ ] **Step 2: Reroute callers in `OceanColony`** — `ScanPopulation` `:1867` `CensusCached = Census();` → `CensusCached = _analytics.Census();`; the `Log()` call (`~:2511`) → `_analytics.Census()`. Delete `OceanColony.Census()` (no external caller — `AnalyticsScreen` reads `CensusCached`, not `Census()`; confirm via Task 0 grep). `GenusNameOf(Ent)` (`:2643`) stays (it's used by the warper, not the census).

- [ ] **Step 3: Compile + golden.** `check_compile_errors` clean. Golden green — the census computation is identical (same fields, same order, same sort). Commit.

---

## Task 3 — Move `PlantCensus()` into `ColonyAnalytics` (via the plankton seam)

**Subject:** `refactor: move PlantCensus() into ColonyAnalytics behind the plankton-census seam`

**Files:** Modify `ColonyAnalytics.cs`, `OceanColony.cs`.

- [ ] **Step 1: Add `PlantCensus()` to `ColonyAnalytics`** — body moved verbatim, `plankton.X` → `_view.PlanktonX`, `Narrative.NamePlant` direct. `PlantSpecies` is in `ColonyAnalyticsTypes.cs` (SP2.1). Guard: `if (_view.PlanktonCells == 0) return new List<PlantSpecies>();` (mirrors the old `plankton == null` guard). Keep `int bands = _view.PlanktonBands; int cells = _view.PlanktonCells;`, the `step`, the sea-cell filter (`_view.PlanktonIsOcean(ci)`), `_view.PlanktonCellCenter(ci)`, `_view.PlanktonStrainEffCopy(ci, band)`, `_view.PlanktonDensityAt(cc.x, cc.y, band)` — all in the same loop order. (Full body in the source at `OceanColony.cs:2531-2579`; transcribe with only those substitutions.)

- [ ] **Step 2: Reroute caller** — `ScanPopulation` `:1868` `PlantCensusCached = PlantCensus();` → `PlantCensusCached = _analytics.PlantCensus();`. Delete `OceanColony.PlantCensus()` (no external caller — `AnalyticsScreen`/`Warper` read `PlantCensusCached`; the `:1229` read is of the *cache*, not the builder; confirm via Task 0 grep).

- [ ] **Step 3: Compile + golden.** Clean + green (identical plankton sampling, same order, same sort). Commit.

---

## Self-review
- **Spec coverage:** SP2.4 of the verified phase-2 decomposition — the Option C zero-alloc, no-escape cursor seam + the two side-effect-free builders only; `CensusCached` ownership + detectors explicitly left for SP2.5. ✓
- **Determinism:** builders move with mechanical seam substitutions; float accumulation order preserved exactly; no RNG / no `Ent` mutation; `EntView` reads only. Golden-gated. ✓
- **No-escape / zero-alloc:** `EntView` is a `readonly ref struct`; `Eff` is a `ReadOnlySpan` over live `eff[]`; `ViewAt` allocates nothing. ✓
- **Adversarial fixes folded in:** restricted to the pure builders (cache + detectors deferred to SP2.5); `EntView` scoped to the Census subset with the SP2.5 widening called out; the `Narrative.Name(span)` signature wrinkle flagged for Task 0/Task 2. ✓
- **Type consistency:** `EntView` getters ↔ `Ent` field types (Task 0); `IColonyView` seam members ↔ `OceanColony` impl (Task 1) ↔ used in `Census`/`PlantCensus` (Tasks 2-3). ✓
