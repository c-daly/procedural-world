# ColonyAnalytics phase-2 · SP2.3 — Move the lifespan death-signal into ColonyAnalytics Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move the **lifespan accumulators** (`lifeSum`/`lifeCount`/`lifeHist` + `AvgLifespan`/`LifeHistogram`) out of `OceanColony` into `ColonyAnalytics`, fed by a `_analytics.RecordDeath(cause, age)` **signal** from the single `RecordDeath` chokepoint. The sim/`[METRICS]` death totals and the `notableDeaths` enqueue **stay** in `OceanColony`. This mirrors the already-golden-verified phase-1 `RecordBirth` pattern.

**Architecture:** `OceanColony.RecordDeath(Ent c, int cause)` keeps its cumulative + per-cause counters (`diedTotal`/`predDiedTotal`/…) and its `notableDeaths.Add` (which is coupled to `_notables`/`DrainNotableDeaths`, both resident until SP2.5). Its lifespan block (`age`, `lifeSum`, `lifeHist` bucket) becomes one call: `_analytics.RecordDeath(cause, age)`. `ColonyAnalytics` owns `_lifeSum`/`_lifeCount`/`_lifeHist` and exposes `AvgLifespan`/`LifeHistogram`; `OceanColony` forwards those two accessors so `AnalyticsScreen` (and the `[METRICS]` log) are untouched. The bucket width `LifeBucketSeconds` is exposed read-only via `IColonyView`.

**Tech Stack:** Unity (C#), namespace `ProceduralWorld.Life`. Verification via Coplay `check_compile_errors` + the golden-master determinism test (user-run).

## Global Constraints
- **Augment, don't rewrite.** The lifespan math moves **verbatim** (`lifeSum += age`, bucket `b = age>0 ? (int)(age/LifeBucketSeconds) : 0`, `lifeHist[b][Clamp(cause,0,4)]++`). The `[LIFE]` census stays **byte-identical** — the lifespan accumulators are observation-only, never read by selection.
- **Hot-path safety.** `RecordDeath` is on the death hot path (5 `Die` call-sites funnel through it). The new `_analytics.RecordDeath(cause, age)` call draws **no sim RNG** and mutates **no `Ent`** — it only updates analytics-owned accumulators. **Unconditional** accumulation (per the decompose adversarial fix: `lifeSum`/`lifeHist` accumulate regardless of `AnalyticsWanted` today — preserve that; only the `notableDeaths` enqueue is gated, and it stays in `OceanColony`).
- **Determinism / FP parity:** keep `lifeSum` as `double` (matches the current field). Golden-master is the gate (USER-RUN).
- **Verification:** `check_compile_errors` → golden green → commit. Targeted `git add` (never `-A`); no attribution trailers; Forward-only render.

## Scope
- **In scope:** move `lifeSum`/`lifeCount`/`lifeHist` + the lifespan computation into `ColonyAnalytics.RecordDeath(cause, age)`; add `IColonyView.LifeBucketSeconds`; forward `AvgLifespan`/`LifeHistogram`.
- **Stays in `OceanColony`:** all death totals (`diedSince`/`diedTotal`/`predDiedTotal`/`crushDiedTotal`/`ageDiedTotal`/`lysisDiedTotal`/`starvedTotal`); the `notableDeaths` queue + its gated `.Add`; `DrainNotableDeaths` (all coupled to `_notables` → SP2.5); `LifeBucketSeconds` the public const (`AnalyticsScreen` reads `Life.OceanColony.LifeBucketSeconds`).
- **Out of scope:** `notableDeaths`/`DrainNotableDeaths` (SP2.5); the gateway/Census (SP2.4/SP2.5).

---

## Task 0 — Pre-flight (no commit)
- [ ] **Step 1:** Confirm only `AvgLifespan`/`RecordDeath` read `lifeSum`/`lifeCount`, and only `LifeHistogram`/`RecordDeath` read `lifeHist` (grep `lifeSum`/`lifeCount`/`lifeHist`). Expected: writes in `RecordDeath` only; reads in the `AvgLifespan`/`LifeHistogram` accessors only. If any other reader exists (e.g. the `[METRICS]` log reading the fields directly rather than via the accessors), note it — it must read via the forwarders.
- [ ] **Step 2:** Confirm `LifeBucketSeconds`'s declared type (likely `const float`); the `IColonyView` member must match. `check_compile_errors` clean; golden last green @ `846ab3e`+SP2.1+SP2.2 (user-run).

---

## Task 1 — Move the lifespan accumulators + RecordDeath signal (atomic)

**Subject:** `refactor: route the lifespan histogram through ColonyAnalytics.RecordDeath(cause, age); IColonyView LifeBucketSeconds`

**Files:** Modify `ColonyAnalytics.cs`, `OceanColony.cs` (and the `IColonyView` decl wherever it lives).

- [ ] **Step 1: Add the lifespan state + signal to `ColonyAnalytics`** (append to the class; `using System.Collections.Generic;` + `using UnityEngine;` already present from earlier phases):
```csharp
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
```

- [ ] **Step 2: Extend `IColonyView`** with (match `LifeBucketSeconds`'s actual type):
```csharp
        float LifeBucketSeconds { get; }
```

- [ ] **Step 3: Implement the view member on `OceanColony`** (beside the other `IColonyView` members):
```csharp
        float IColonyView.LifeBucketSeconds => LifeBucketSeconds;
```

- [ ] **Step 4: Replace the lifespan block in `OceanColony.RecordDeath`.** Lines `1389-1394` (totals) and `1403` (`notableDeaths` enqueue) STAY. Replace lines `1395-1401` (the `float age = …; lifeSum += age; … lifeHist[b][…]++;` block) with:
```csharp
            _analytics.RecordDeath(cause, Time.time - c.bornTime);
```
So `RecordDeath` becomes: the 6 total lines (1389-1394) → the `_analytics.RecordDeath(...)` call → the gated `notableDeaths.Add` (1403).

- [ ] **Step 5: Delete the moved fields + forward the accessors** in `OceanColony`:
  - Delete `double lifeSum; int lifeCount; readonly List<int[]> lifeHist = new List<int[]>();` (the `:1484` decl).
  - Replace `public float AvgLifespan => lifeCount > 0 ? (float)(lifeSum / lifeCount) : 0f;` with `public float AvgLifespan => _analytics.AvgLifespan;`.
  - Replace `public System.Collections.Generic.IReadOnlyList<int[]> LifeHistogram => lifeHist;` with `public System.Collections.Generic.IReadOnlyList<int[]> LifeHistogram => _analytics.LifeHistogram;`.

- [ ] **Step 6: Compile.** `check_compile_errors` → clean. If `"'lifeSum'/'lifeHist' does not exist"` → a residual reader was missed (grep). If `"does not implement IColonyView.LifeBucketSeconds"` → Step 3 type/name mismatch.

- [ ] **Step 7: Verify byte-identical (golden, USER-RUN).** `GoldenMasterDeterminismTests` → **green**. `RecordDeath` is called identically from the 5 `Die` sites; the lifespan accumulators never feed selection; the totals + `notableDeaths` enqueue are unchanged. *(Autonomous note: batched for the owner; compile + adversarial review stand in until then.)*

- [ ] **Step 8: Commit** (`git add ColonyAnalytics.cs OceanColony.cs`; message as the subject above).

---

## Self-review
- **Spec coverage:** SP2.3 — the lifespan death-signal, scoped to the self-contained accumulator (the `notableDeaths`/`DrainNotableDeaths` half is deferred to SP2.5 because it reads still-resident `_notables`). Mirrors phase-1 `RecordBirth`. ✓
- **Determinism:** lifespan math verbatim; `lifeSum` stays `double`; accumulation unconditional (only the still-resident `notableDeaths.Add` is gated); no RNG/`Ent` touched; golden-gated. ✓
- **Hot-path correctness:** the 5 `Die` sites call `RecordDeath(c, cause)` unchanged; inside, the only behavioral change is the lifespan block becoming one `_analytics.RecordDeath(cause, age)` call. ✓
- **Type consistency:** `IColonyView.LifeBucketSeconds` (Task 1 Step 2) ↔ `OceanColony` impl (Step 3) ↔ used in `ColonyAnalytics.RecordDeath` (Step 1); `AvgLifespan`/`LifeHistogram` forwarders preserve the signatures `AnalyticsScreen` reads. ✓
