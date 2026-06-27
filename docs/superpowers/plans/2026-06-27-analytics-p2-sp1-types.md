# ColonyAnalytics phase-2 · SP2.1 — Relocate the analytics data types Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Relocate the 11 pure analytics **data types** (structs/enums/classes) out of `OceanColony` to a top-level home in the `ProceduralWorld.Life` namespace (`ColonyAnalyticsTypes.cs`), so the later phase-2 slices can move *methods* into `ColonyAnalytics` referencing these types unqualified. **No executable logic moves** — only type homes change, so it is byte-identical by construction. This is the first, lowest-risk slice of phase 2 of the `ColonyAnalytics`/`Census` decoupling.

**Architecture:** The types are `public` nested types of `OceanColony` today; AnalyticsScreen reads them via `Life.OceanColony.<Type>`, OceanColony uses them unqualified (or as `OceanColony.<Type>`). Moving them to top-level `public` types in the same `ProceduralWorld.Life` namespace is runtime-identical (value/data types, same assembly). The backing state arrays (`_snap`/`_outliers`/`_notables`/`_morphFunction`), the allocators (`EnsureOutliers`/`EnsureNotables`/`SnapInto`), and the accessor properties (`Snap`/`Outliers`/`Notables`/`MorphFunction`/etc.) **stay in `OceanColony`** — only the type *definitions* move. The writer-facing fields (`MorphAgg.sumMass…`, `EntSnap.eff`, etc.) stay `public` because OceanColony's still-resident `ScanPopulation`/`SnapInto` write them across the file boundary.

**Tech Stack:** Unity (C#), namespace `ProceduralWorld.Life`. Verification via Coplay `check_compile_errors` + the golden-master determinism test (golden @ `846ab3e`).

## Global Constraints

- **Augment, don't rewrite.** Pure type-home relocation: every field, computed property, XML-doc/design-citation comment moves **verbatim**. The `[LIFE]` census stays **byte-identical** (no IL/method bodies change). The only failure mode is a missed compile reference — caught immediately by the compiler.
- **Seeded determinism.** No simulation RNG/`Ent` state is touched (these are data types). Golden-master is the gate.
- **Verification:** `check_compile_errors` (stopped) → golden test green (data-tier hash == the `D=39 R=105` baseline @ seed 20260621, `maxAvatars=0`) → commit. Targeted `git add` (never `-A`).
- **Forward-only render; no git attribution trailers.**

## Scope

- **In scope:** move 11 type definitions — `OutDim`, `Notable`, `NotableRec`, `EntSnap`, `LogKind`, `LogEntry`, `MorphAgg`, `Snapshot`, `MorphLink`, `PlantSpecies`, `Species` — to `ColonyAnalyticsTypes.cs`; rewrite the qualified references in `OceanColony.cs` and `AnalyticsScreen.cs`.
- **Stays in `OceanColony` (do NOT move):** the backing state (`_snap`/`_outliers`/`_notables`/`_morphFunction`/`CensusCached`/`PlantCensusCached`), the allocators (`EnsureOutliers`/`EnsureNotables`/`SnapInto`), the accessor properties, and `OceanColony`'s non-type members (`LifeBucketSeconds`, `DeathCauseNames`, etc.). The *logic* that uses these types (`EmitLog`/`ScanPopulation`/`Census`) moves in **later** sub-phases (SP2.2–SP2.6).
- **Out of scope:** any method/logic relocation; `IColonyView` additions (none this slice).

---

## Task 0 — Pre-flight gate (no commit)

- [ ] **Step 1: Inventory the types + every reference (the authoritative move-list + rewrite-list).**
  - Confirm the current line span of each of the 11 types in `OceanColony.cs` (live anchors ≈ `OutDim :1540`, `Notable :1556`, `NotableRec :1557`, `EntSnap :1637`, `LogKind :1692`, `LogEntry :1693`, `MorphAgg :1725`, `Snapshot :1754`, `MorphLink :2132`, `PlantSpecies :2643`, `Species :2699` — verify, the file is ~2,773 L). Capture each type's **full body including leading XML-doc / design-citation comments**.
  - Confirm **no type's definition body references an `OceanColony`-private const/field** (the only `F_Count` touch is in `EnsureOutliers`/`SnapInto` allocators, which STAY behind). If any type body does reference a private member, STOP and flag it.
  - Grep `OceanColony.cs` for `OceanColony.<Type>` (qualified self-refs) for each of the 11 types → rewrite targets.
  - Grep `AnalyticsScreen.cs` for `Life.OceanColony.<Type>` for each of the 11 types → rewrite targets. **Note:** `AnalyticsScreen.cs` is `namespace ProceduralWorld` (NOT `ProceduralWorld.Life`) and has no `using ProceduralWorld.Life;` — so its references are the nested form `Life.OceanColony.<Type>`.
- [ ] **Step 2:** `check_compile_errors` → clean baseline; golden last green @ `846ab3e` (user-run; the inert stack is unverified-but-expected-green).
- No commit.

---

## Task 1 — Move the type definitions + rewrite references (atomic relocation)

**Subject:** `refactor: relocate analytics data types (Snapshot/EntSnap/Species/… ×11) to ColonyAnalyticsTypes.cs`

**Files:**
- Create: `Assets/ProceduralWorld/Scripts/Life/ColonyAnalyticsTypes.cs`
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (remove the 11 nested type defs; rewrite self-qualified refs)
- Modify: `Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs` (rewrite `Life.OceanColony.<Type>` → `Life.<Type>`)

The cut + the reference rewrites are **one atomic task** — `OceanColony.cs`/`AnalyticsScreen.cs` will not compile between the cut and the rewrite, so they land in a single commit.

- [ ] **Step 1: Create `ColonyAnalyticsTypes.cs` and cut the 11 type definitions in verbatim.**

Create the file with this skeleton, then **cut each type from `OceanColony.cs` and paste it VERBATIM** (every field, computed property — e.g. `MorphAgg.AvgMass => count>0 ? sumMass/count : 0f` — XML-doc, and design-citation comment preserved exactly) as a top-level type inside the namespace:
```csharp
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Analytics/observation DATA TYPES, relocated out of OceanColony 2026-06-27 (ColonyAnalytics phase-2
    // SP2.1) so the analytics unit can reference them unqualified. Pure data — no sim state, no logic.
    // Order: enums first, then their record/struct, then the snapshot aggregates, then census classes.

    // <<< CUT VERBATIM from OceanColony.cs, in this order:
    //   enum OutDim
    //   enum Notable ; struct NotableRec
    //   struct EntSnap
    //   enum LogKind ; struct LogEntry
    //   struct MorphAgg
    //   struct Snapshot
    //   struct MorphLink
    //   class PlantSpecies
    //   class Species
    // Keep every writer-facing field PUBLIC (MorphAgg.sumMass…, EntSnap.eff) — OceanColony's still-resident
    // ScanPopulation/SnapInto write them across this file boundary. >>>
}
```
**Leave behind in `OceanColony.cs`:** the backing state (`_snap`, `_outliers`, `_notables`, `_morphFunction`, the `CensusCached`/`PlantCensusCached` fields), the `EnsureOutliers`/`EnsureNotables`/`SnapInto` allocators, and the public accessor properties (`Snap`/`Outliers`/`Notables`/`MorphFunction`). After cutting, confirm each removed region leaves **no dangling braces**.

- [ ] **Step 2: Rewrite the qualified references (THE correctness-critical step — the naive rewrite is wrong).**

- In **`OceanColony.cs`**: replace each `OceanColony.<Type>` → `<Type>` (this file IS `namespace ProceduralWorld.Life`, so the bare type resolves). Unqualified in-class uses (`Snapshot`, `EntSnap`, …) already resolve — leave them.
- In **`AnalyticsScreen.cs`**: replace each `Life.OceanColony.<Type>` → **`Life.<Type>`** (NOT bare `<Type>` — `AnalyticsScreen` is `namespace ProceduralWorld` with no `using …Life`, so a bare name would not resolve). For example `Life.OceanColony.Species` → `Life.Species`, `Life.OceanColony.PlantSpecies` → `Life.PlantSpecies`, `Life.OceanColony.OutDim`/`Notable` → `Life.OutDim`/`Life.Notable`.
- **Do NOT touch** `Life.OceanColony.LifeBucketSeconds`, `Life.OceanColony.DeathCauseNames`, or `typeof(Life.OceanColony)` — those reference `OceanColony` *members*, not the moved types, and must keep their `OceanColony.` qualifier.

- [ ] **Step 3: Compile.**

Run: `check_compile_errors`.
Expected: **no errors**. If `"OceanColony does not contain a definition for 'Species'/'Snapshot'/…"` appears, a qualified reference was missed — grep both files for `OceanColony.<that type>` / `Life.OceanColony.<that type>` and apply the Step-2 rule. If `"the type or namespace '<Type>' could not be found"` appears in `AnalyticsScreen.cs`, a reference was rewritten to bare `<Type>` instead of `Life.<Type>` — fix it.

- [ ] **Step 4: Verify byte-identical (determinism gate).**

Run `GoldenMasterDeterminismTests` (Test Runner → PlayMode) → **green** (data-tier hash == the `D=39 R=105` baseline, seed 20260621, `maxAvatars=0`).
Expected: **identical** — only type homes changed; no method body or field moved. If red, a type body was altered during the cut (it must be byte-for-byte verbatim) — re-diff the moved type against the original.

- [ ] **Step 5: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/ColonyAnalyticsTypes.cs Assets/ProceduralWorld/Scripts/Life/ColonyAnalyticsTypes.cs.meta Assets/ProceduralWorld/Scripts/Life/OceanColony.cs Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs
git commit -m "refactor: relocate analytics data types (Snapshot/EntSnap/Species + 8 more) to ColonyAnalyticsTypes.cs"
```

---

## Self-review

- **Spec coverage:** SP2.1 of the verified phase-2 decomposition — types first, the structural prerequisite so SP2.2–SP2.6 move methods referencing these types unqualified. Only type *homes* move; all state/allocators/accessors + the logic stay for later slices. ✓
- **Determinism:** byte-identical by construction (no logic moves); gated on the golden master. ✓
- **The adversarial fix is folded in:** the reference rewrite is corrected — `AnalyticsScreen` is `namespace ProceduralWorld` and uses `Life.OceanColony.<Type>`, so it rewrites to `Life.<Type>` (not bare `<Type>`), and `LifeBucketSeconds`/`DeathCauseNames`/`typeof(OceanColony)` are explicitly excluded. ✓
- **No placeholders:** the moved code is reproduced by *verbatim cut* (the legitimate relocation case — the bodies already exist); the file skeleton + the exact rewrite rule are complete. ✓
- **Scope discipline:** exactly 3 files; writer-facing fields kept public; backing state/allocators/accessors explicitly left behind. ✓
