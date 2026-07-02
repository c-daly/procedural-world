# SP1 Wave 1 — Embodiment Foundation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make the small-world config embody *every* motile creature (not just near-camera), behind a single default-OFF flag, with always-on analytics — the mechanical foundation the SP1 economy re-stabilization and new oracle build on.

**Architecture:** Add a `smallWorld` config flag on `OceanColony` that (a) sets the coupled tuple (field resolution, `carryingCap`, `maxAvatars`, `nearRadius`), (b) makes avatar `Sync` embody the whole population so the far-`Move` fork short-circuits for all, and (c) ungates the analytics scan so all F3 tabs accumulate from play start. Everything is gated behind the flag so the legacy `maxAvatars=0` D=39 golden stays byte-identical with the flag off.

**Tech Stack:** Unity 2022+ (C#), Unity Test Framework (EditMode), the existing `SwimEval.Sim`/`SteerableEbtBody`/`ColonyAvatars` embodiment seam, Coplay MCP for live verification.

## Global Constraints

- **Parent specs (verbatim governing rules):** `docs/superpowers/specs/2026-07-02-sp1-full-embodiment-design.md` and its parent `2026-07-01-physical-substrate-redesign-design.md`. Whole-sim coherence / no-greedy: no guild may tip; the **chemo/vent-rifter guild is the extinction canary**.
- **Determinism (hard):** dedicated EBT RNG stream, fixed-step navigation, `Time.fixedDeltaTime = 0.02` pinned in `Start` — all SP0a-landed; **do not regress them**. No `Math.random`/`Time.*` in `SwimEval`/`SteerableEbtBody`.
- **Golden safety:** with `smallWorld` flag **OFF** (default) and `maxAvatars = 0`, the legacy D=39 golden (`GoldenMasterDeterminismTests`, seed 20260621) MUST stay byte-identical. Every task in this wave is behind the flag.
- **No swim cost, no spatial predation in SP1** — those are SP2/SP3. This wave only wires embodiment + config + instrumentation.
- **Analytics are byte-neutral** — `ColonyAnalytics` draws no RNG and mutates no `Ent`; ungating its scan must not change that.
- **Targeted `git add` only** — never `git add -A`; never stage `Sky.mat` or `SampleScene.unity`.
- **Small tuple (owner decision ~600 pop):** `carryingCap ≈ 600`, `worldSize ≈ 14,300`, field resolution **128²**, `maxAvatars > carryingCap`, `nearRadius` spanning the world. Chemo floor (~72 individuals) is the accepted-risk watch item.

---

## File Structure

- `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — add the `smallWorld` flag + the tuple application in `Start`; make the plankton/snow field resolution a field instead of the hardcoded `256`; ungate the analytics scan under the flag.
- `Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs` — `Sync` already spawns within `nearRadius`; no signature change needed (embody-everyone is achieved by config, not code), but add an `EmbodiedCount`/coverage read used by the test.
- `Assets/ProceduralWorld/Scripts/Life/ColonyAnalytics.cs` — the `Tick` gate becomes `AnalyticsWanted || alwaysScan`.
- `Assets/ProceduralWorld/Tests/Sp1FoundationTests.cs` — new EditMode tests (flag-off golden safety, field-res knob, embody-everyone coverage, always-on scan byte-neutrality).

---

### Task 1: Field-resolution knob + `smallWorld` config flag (flag OFF ⇒ byte-identical)

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (config fields near `:309-315`; field construction `:350-352`; `Start` `:325-395`)
- Test: `Assets/ProceduralWorld/Tests/Sp1FoundationTests.cs`

**Interfaces:**
- Produces: `public bool smallWorld` (default `false`); `public int fieldRes = 256`; the tuple-application block in `Start`. Consumed by Tasks 2–3 and Wave 2.

- [ ] **Step 1: Write the failing test — the new fields exist and default to legacy values**

```csharp
// Assets/ProceduralWorld/Tests/Sp1FoundationTests.cs
using NUnit.Framework;
using UnityEngine;
using ProceduralWorld.Life;

namespace ProceduralWorld.Life.Tests
{
    public class Sp1FoundationTests
    {
        [Test]
        public void SmallWorld_DefaultsOff_FieldRes256()
        {
            var go = new GameObject("colony");
            var c = go.AddComponent<OceanColony>();
            Assert.IsFalse(c.smallWorld, "smallWorld must default OFF so the legacy golden stays valid");
            Assert.AreEqual(256, c.fieldRes, "fieldRes must default to the legacy 256 grid");
            Object.DestroyImmediate(go);
        }
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run the EditMode suite (Unity Test Runner, or Coplay). Expected: FAIL — `smallWorld`/`fieldRes` not defined.

- [ ] **Step 3: Add the fields**

In `OceanColony.cs` after the `[Header("Near-field (LOD)")]` block (`:309-315`), add:

```csharp
        [Header("SP1 — small-world embodiment (default OFF: legacy golden stays byte-identical)")]
        public bool smallWorld = false;   // ON: apply the ~600 coupled tuple + embody everyone + always-on analytics
        public int fieldRes = 256;        // plankton/snow grid resolution; small-world tuple sets 128. Was a hardcoded 256 literal.
```

Replace the two hardcoded `256` literals at field construction (`:350`, `:352`) with `fieldRes`:

```csharp
            plankton = new PlanktonField(sampler.Settings.worldSize, fieldRes, seed + 7, 1f,
                sampler.Settings.equatorZ, sampler.Settings.poleDistance, plantBands, seaY, sampler) { baseGrowth = planktonGrowth };
            marineSnow = new MarineSnowField(sampler.Settings.worldSize, fieldRes);
```

- [ ] **Step 4: Apply the tuple in `Start` when the flag is on**

At the TOP of `Start` (`:325`, before any field/plankton construction at `:349-352`), add the tuple application so `fieldRes`/`carryingCap`/`maxAvatars`/`nearRadius` are set before they are read:

```csharp
            if (smallWorld)
            {
                // SP1 coupled tuple (~600 pop). worldSize is a world-gen param (sampler.Settings) tuned separately;
                // this sets the colony-side knobs. Field res co-shrinks so cell size stays ~physical.
                fieldRes    = 128;
                carryingCap = 600f;
                maxAvatars  = 4000;    // > carryingCap so EVERY creature is embodied (Task 2)
                nearRadius  = 1_000_000f;  // spans the small world -> Sync embodies all, never culls by range
                useEbtBodies = true;
            }
```

- [ ] **Step 5: Run the test to verify it passes**

Expected: PASS (`smallWorld==false`, `fieldRes==256` by default).

- [ ] **Step 6: Golden-safety check (USER-RUN, flag OFF)**

With `smallWorld=false`, `maxAvatars=0`: run `GoldenMasterDeterminismTests` — MUST stay the D=39 byte-identical baseline (the flag-off path is unchanged; `fieldRes` still 256). Record the result.

- [ ] **Step 7: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/Life/OceanColony.cs Assets/ProceduralWorld/Tests/Sp1FoundationTests.cs
git commit -m "feat(SP1): smallWorld flag + fieldRes knob (default OFF -> byte-identical)"
```

---

### Task 2: Embody everyone (far-`Move` short-circuits for all)

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs` (`Sync` `:216`; add `EmbodiedCount` read)
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (expose an embodied-coverage read for the test)
- Test: `Assets/ProceduralWorld/Tests/Sp1FoundationTests.cs`

**Interfaces:**
- Consumes: `smallWorld`/`nearRadius`/`maxAvatars` from Task 1.
- Produces: `ColonyAvatars.Count` already exists; add `public int EmbodiedCount => _avatars.Count;` alias if clearer. The far-`Move` fork at `OceanColony.cs:1004` (`if (!_avatars.Has(c.id)) Move(c, cDt)`) is the short-circuit — unchanged; it short-circuits automatically once every creature has an avatar.

- [ ] **Step 1: Write the failing test — with a world-spanning nearRadius and maxAvatars > pop, every creature is embodied**

```csharp
        [Test]
        public void EmbodyEveryone_AllPopHasAvatar_WhenRadiusSpansWorld()
        {
            // Minimal seam test: a fake host + factory, a small pop, nearRadius huge, maxAvatars > pop.
            var host = new FakeAvatarHost();
            var avatars = new ColonyAvatars(null, host, new FakeAvatarFactory());
            var pop = new System.Collections.Generic.List<Ent>();
            for (int i = 0; i < 20; i++) pop.Add(new Ent { id = i, pos = new Vector3(i * 500f, -50f, i * 500f) });
            avatars.Sync(pop, Vector3.zero, nearRadius: 1_000_000f, maxAvatars: 4000, plankton: null);
            Assert.AreEqual(20, avatars.Count, "every creature within a world-spanning nearRadius must be embodied");
            foreach (var e in pop) Assert.IsTrue(avatars.Has(e.id), $"creature {e.id} not embodied");
        }
```

(Reuse or add `FakeAvatarHost`/`FakeAvatarFactory` mirroring the existing `ColonyAvatarsSyncTests` fakes — a `FakeAvatar` whose `Center` returns its spawn pos and `IsAlive=true`. If those fakes already exist in the test assembly, import them; do not duplicate.)

- [ ] **Step 2: Run it to verify it fails or passes-for-the-right-reason**

Expected: PASS if `Sync`'s add path (`d2 < addR2 && _avatars.Count < maxAvatars`) already covers all within radius — this test *locks* that behavior so a later refactor can't silently reintroduce a cull. If it FAILS, inspect whether `keepR2`/`addR2` math or `maxAvatars` blocks full coverage.

- [ ] **Step 3: If needed, ensure no hidden cap below maxAvatars**

`Sync` (`:229`) already spawns for every in-range entity under `maxAvatars`. No code change expected — the embody-everyone behavior is config-driven (Task 1's huge `nearRadius` + `maxAvatars`). If Step 2 revealed a gap, fix `Sync` minimally so all in-range entities embody; otherwise this step is a no-op.

- [ ] **Step 4: Live verification (USER-RUN / Coplay) — far-Move short-circuits**

`smallWorld=true`, play, let pop reach steady state. Via a reflection probe assert `ColonyAvatars.Count == pop.Count` (every creature embodied) and that the `[EBT] n=` count tracks the whole population (not ~22). Confirms the `if (!_avatars.Has(c.id)) Move(...)` fork (`:1004`) is skipped for all — the far path is dead for this config.

- [ ] **Step 5: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs Assets/ProceduralWorld/Tests/Sp1FoundationTests.cs
git commit -m "test(SP1): lock embody-everyone coverage (far Move short-circuits)"
```

---

### Task 3: Always-on analytics for the small-world config (byte-neutral)

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/ColonyAnalytics.cs` (`Tick` gate `:455-459`)
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (`IColonyView.AnalyticsWanted` forward `:1365`; feed the always-on flag)
- Test: `Assets/ProceduralWorld/Tests/Sp1FoundationTests.cs`

**Interfaces:**
- Produces: a standalone public toggle `public bool alwaysScanAnalytics` (default `false`), **independent of `smallWorld`** — the user flips it (inspector, `set_property`, or a later key-bind) to make the 0.5 s analytics scan run regardless of F3, so POPULATION/ECONOMY/`[CAP]` tabs accumulate from play start (resolves the owner's "fresh start until you open F3" observation). Default off keeps the O(N) scan gated at full scale.

**Root cause being fixed (verified 2026-07-02):** `ColonyAnalytics.Tick` early-returns on `!AnalyticsWanted`, so `AnalyticsEpoch` freezes and the show-gated series (`sCapD`, population, economy) stay at `cnt=0` until F3 is first opened. The ungated series (speciation/mobility) already accumulate. Probe evidence: after 25 s F3-closed, `TrophyEpoch=4, AnalyticsEpoch=0, cap.cnt=0, speciation.cnt=5`.

- [ ] **Step 1: Write the failing test — the toggle exists, defaults off, and is independent of smallWorld**

```csharp
        [Test]
        public void AlwaysScanAnalytics_IsIndependentToggle_DefaultOff()
        {
            var go = new GameObject("colony");
            var c = go.AddComponent<OceanColony>();
            Assert.IsFalse(c.alwaysScanAnalytics, "always-scan must default OFF (O(N) scan stays gated at full scale)");
            c.smallWorld = true;
            Assert.IsFalse(c.alwaysScanAnalytics, "always-scan is an INDEPENDENT toggle, not implied by smallWorld");
            c.alwaysScanAnalytics = true;   // user flips it (inspector / set_property / key-bind)
            Assert.IsTrue(c.alwaysScanAnalytics);
            Object.DestroyImmediate(go);
        }
```

- [ ] **Step 2: Run it to verify it fails**

Expected: FAIL — `alwaysScanAnalytics` not defined.

- [ ] **Step 3: Add the toggle and thread it into the analytics gate**

In `OceanColony.cs`, in the SP1 header block from Task 1, add the standalone toggle (runtime-flippable — it is a plain public field, so `set_property` during play and the inspector both work):

```csharp
        // SP1: independent TOGGLE — run the 0.5s analytics scan even when F3 is closed, so every F3 tab accumulates
        // from play start (not just after first open). Default OFF: the scan is O(N), so it stays gated at full scale.
        // Byte-neutral: ColonyAnalytics draws no RNG and mutates no Ent. Flip live via inspector / set_property.
        public bool alwaysScanAnalytics = false;
```

Extend the `IColonyView` seam so `ColonyAnalytics` can read it. In `ColonyAnalytics`'s `IColonyView` interface (`ColonyAnalytics.cs:~19`) add:

```csharp
        bool AlwaysScan { get; }
```

Forward it from `OceanColony` (near `:1365`):

```csharp
        bool IColonyView.AlwaysScan => alwaysScanAnalytics;
```

Change the `Tick` gate (`ColonyAnalytics.cs:457`) from:

```csharp
            if (!_view.AnalyticsWanted) return;
```
to:
```csharp
            if (!_view.AnalyticsWanted && !_view.AlwaysScan) return;
```

- [ ] **Step 4: Run the test to verify it passes**

Expected: PASS.

- [ ] **Step 5: Byte-neutrality regression (USER-RUN, flag OFF)**

`smallWorld=false`, `maxAvatars=0`: `GoldenMasterDeterminismTests` still D=39 byte-identical (the new gate term is `false` at full scale, so behavior is unchanged). Record the result.

- [ ] **Step 6: Live verification (Coplay) — the toggle makes tabs accumulate F3-closed**

Set `alwaysScanAnalytics=true` (toggle independent of `smallWorld`), play ~25 s **without** opening F3, run the analytics probe: `AnalyticsEpoch > 0` and `cap.cnt > 0` (was 0 before). Then set it back to `false` and confirm `AnalyticsEpoch` freezes again (the gate is honored both ways).

- [ ] **Step 7: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/Life/ColonyAnalytics.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs Assets/ProceduralWorld/Tests/Sp1FoundationTests.cs
git commit -m "feat(SP1): always-on analytics scan under smallWorld (byte-neutral)"
```

---

## Wave 2+ (separate plans, after Wave 1 verifies live)

These depend on the foundation running and on live economy behavior, so each gets its own plan when we reach it:

- **Wave 2 — Passive filter-intake path.** Add intake ∝ local field density × filter/`propArea`, independent of travel (foraging never tacitly requires swimming). Insertion at the FarTick intake site (`OceanColony.cs:~1009` `intakeThisTick` reset + the foraging accumulation below it). Future-proofs shape-emergent sessility.
- **Wave 3 — New embodied golden oracle + two-framerate determinism test.** Full-precision, order-independent checksum of load-bearing per-Ent quantities over the fixed small-world config + seed; a `maxAvatars>0` two-`Update`-framerate identical-census test (proves the SP0a clock-split fix). Captured on the *re-stabilized* economy, so it follows Wave 4.
- **Wave 4 — Economy re-stabilization (LIVE, not SDD).** With embodiment on at ~600, iterate reproduction/forage/metabolism knobs live via Coplay until per-guild `[CAP]` i/m (D/R/S) is healthy, the trophic matrix is sane, and the **chemo canary survives**. One variable per change, verified live against `[CAP]`/`[LIFE]`/`[CHURN]` + the guild probe. This is the substance of the SP1 gate and is inherently interactive — no subagent can verify boom-bust balance.

---

## Self-Review

- **Spec coverage:** SP1 spec §4.A items 1 (config tuple), 2 (embody-everyone), 6 (always-on analytics) are Wave 1 Tasks 1–3. §4.A items 3–5 (filter-intake, oracle, determinism test) and §4.B item 6 (economy) are staged as Waves 2–4. §5 gate is Wave 4. No §4 item is dropped.
- **Placeholder scan:** none — every step has concrete paths, line anchors, and code.
- **Type consistency:** `smallWorld`/`fieldRes`/`alwaysScanAnalytics` (OceanColony public fields), `AlwaysScan` (IColonyView), `ColonyAvatars.Count`/`Has` used consistently across tasks. The `Sync` signature is unchanged. `alwaysScanAnalytics` is an independent toggle — not implied by `smallWorld`.
- **Determinism:** all three tasks gate behind `smallWorld` (default off); flag-off golden safety is an explicit USER-RUN step in Tasks 1 and 3.
