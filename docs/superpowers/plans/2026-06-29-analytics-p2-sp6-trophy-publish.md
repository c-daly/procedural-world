# ColonyAnalytics phase-2 · SP2.6 — Move the trophic-mobility publish into ColonyAnalytics Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move the trophic-mobility **state + publish** (`trophTrans[3,3]` matrix, the `Trophy` snapshot field, `TrophyEpoch`, the `[TROPHY]` log + `Array.Clear`) out of `OceanColony` into `ColonyAnalytics`, fed by two signals: `RecordTrophTransition(parent, child)` from `Reproduce` and `PublishTrophy(...)` from the 8s `Log()`. This is the **last** slice — it completes the ColonyAnalytics phase-2 decoupling. Observation-only / byte-neutral.

**Architecture (Option B):** the trophy *computation* shares `Log()`'s O(N) population loop (interleaved with the `[LIFE]`/`[METRICS]` guild stats — phase-3, stays put), so `Log()` keeps the per-creature accumulation + the post-loop mix-fraction math, and only the **state** moves. `ColonyAnalytics` owns `trophTrans` (incremented via `RecordTrophTransition`), the `Trophy` field, and `TrophyEpoch`; `PublishTrophy` reads `trophTrans` → builds `Trophy.trans`/`switches`/`births`, sets the 14 passed values, emits the `[TROPHY]` log, bumps `TrophyEpoch`, clears `trophTrans`. `TrophyEpoch` bumps **unconditionally** (the deliberate `AnalyticsWanted` bypass, like `SampleBirthRate`).

**Tech Stack:** Unity (C#), namespace `ProceduralWorld.Life`. Verification via Coplay `check_compile_errors` + golden-master (user-run).

## Global Constraints
- **Augment, don't rewrite.** `trophTrans[parent,child]++`, the `Trophy` build (`:1781-1796`), and the `[TROPHY]` `Debug.Log` (`:1795`) move **verbatim**; the only change is the field home + the signal indirection. The `[LIFE]` census is **byte-identical** (the golden captures `[LIFE]`, not `[TROPHY]`; trophy state is observation-only, never feeds selection).
- **No RNG, no `Ent` mutation.** `RecordTrophTransition` is one array increment on the hot path (identical to today's `trophTrans[c.troph, ct]++`).
- **Verification:** `check_compile_errors` → golden green → commit. Targeted `git add` (never `-A`); no attribution; Forward-only render.

## Scope
- **In scope:** move `TrophyStats` struct → `ColonyAnalyticsTypes.cs`; add `trophTrans`/`Trophy`/`TrophyEpoch`/`RecordTrophTransition`/`PublishTrophy` to `ColonyAnalytics`; reroute `Reproduce` + `Log()`; pass-through `Trophy`/`TrophyEpoch` on `OceanColony`.
- **Stays in `OceanColony` (phase-3):** all of `Log()`'s O(N) loop + the diet/trait/mix accumulators (`dietPhoto`/`srcSum`/`mixSum`/etc.) + the post-loop mix-fraction computation (`fPho`.../`meanMix`, `:1766-1774`); the `[LIFE]`/`[METRICS]`/`[CAP]`/`[VIRUS]`/`[SPECIES]` logging + speciation counters.

---

## Task 0 — Pre-flight (no commit)
- [ ] **Step 1:** Confirm `TrophyStats` (`OceanColony.cs:215`) is a plain struct (fields: `trans int[]`, `dietPhoto/dietChemo/dietSnow`, `traitPhoto/traitChemo/traitSnow`, `inTransit`, `mixPhoto/mixDeep/mixChemo/mixSnow/mixHunt/mixBacteria`, `purity`, `switches`, `births`) with no `OceanColony`-private dependency → moves cleanly to `ColonyAnalyticsTypes.cs`. Confirm `Trophy` is read by `AnalyticsScreen` (MOBILITY tab) + nothing writes `colony.Trophy`/`colony.TrophyEpoch`/`colony.trophTrans` externally. Grep `trophTrans` for all uses (decl `:187`, accumulate `Reproduce:1468`, the `:1775-1796` read/build/clear).
- [ ] **Step 2:** `check_compile_errors` clean; golden last green @ `375a842` (user-run).

---

## Task 1 — Move the trophy state + publish (atomic)

**Subject:** `refactor: move the trophic-mobility publish (trophTrans/Trophy/TrophyEpoch) into ColonyAnalytics`

**Files:** Modify `ColonyAnalyticsTypes.cs`, `ColonyAnalytics.cs`, `OceanColony.cs`.

- [ ] **Step 1: Move `TrophyStats`** from `OceanColony.cs:215` → `ColonyAnalyticsTypes.cs` (verbatim, top-level `public struct` in `namespace ProceduralWorld.Life`).

- [ ] **Step 2: Add to `ColonyAnalytics`** (the matrix + signals + publish; transcribe the build + `[TROPHY]` log **verbatim** from `OceanColony.cs:1775-1796`):
```csharp
        // --- trophic-mobility (relocated SP2.6; observation-only, byte-neutral; TrophyEpoch bumps unconditionally) ---
        readonly int[,] trophTrans = new int[3, 3];   // [row=parent c.troph, col=child ct] this 8s window
        public TrophyStats Trophy;
        public int TrophyEpoch { get; private set; }
        public void RecordTrophTransition(int parent, int child) { trophTrans[parent, child]++; }
        public void PublishTrophy(int dietPhoto, int dietChemo, int dietSnow, int traitPhoto, int traitChemo, int traitSnow,
                                  int inTransit, float fPho, float fDeep, float fChm, float fSno, float fHnt, float fBac, float meanMix)
        {
            int t00 = trophTrans[0,0], t01 = trophTrans[0,1], t02 = trophTrans[0,2];
            int t10 = trophTrans[1,0], t11 = trophTrans[1,1], t12 = trophTrans[1,2];
            int t20 = trophTrans[2,0], t21 = trophTrans[2,1], t22 = trophTrans[2,2];
            int births = t00+t01+t02+t10+t11+t12+t20+t21+t22;
            int offDiag = t01+t02+t10+t12+t20+t21;
            float offPct = births > 0 ? offDiag * 100f / births : 0f;
            if (Trophy.trans == null) Trophy.trans = new int[9];
            Trophy.dietPhoto = dietPhoto; Trophy.dietChemo = dietChemo; Trophy.dietSnow = dietSnow;
            Trophy.traitPhoto = traitPhoto; Trophy.traitChemo = traitChemo; Trophy.traitSnow = traitSnow;
            Trophy.inTransit = inTransit;
            Trophy.mixPhoto = fPho; Trophy.mixDeep = fDeep; Trophy.mixChemo = fChm; Trophy.mixSnow = fSno; Trophy.mixHunt = fHnt; Trophy.mixBacteria = fBac;
            Trophy.purity = 1f - meanMix;
            Trophy.trans[0] = t00; Trophy.trans[1] = t01; Trophy.trans[2] = t02;
            Trophy.trans[3] = t10; Trophy.trans[4] = t11; Trophy.trans[5] = t12;
            Trophy.trans[6] = t20; Trophy.trans[7] = t21; Trophy.trans[8] = t22;
            Trophy.switches = offDiag; Trophy.births = births;
            TrophyEpoch++;
            UnityEngine.Debug.Log($"[TROPHY] diet D{dietPhoto} R{dietChemo} S{dietSnow} (trait D{traitPhoto} R{traitChemo} S{traitSnow}) inTransit {inTransit} | mix photo{fPho:F2} deep{fDeep:F2} bac{fBac:F2} vent{fChm:F2} snow{fSno:F2} hunt{fHnt:F2} | mixIdx {meanMix:F2} | trans P->[p{t00} c{t01} d{t02}] C->[p{t10} c{t11} d{t12}] D->[p{t20} c{t21} d{t22}] | switches {offDiag} ({offPct:F0}% of births)");
            System.Array.Clear(trophTrans, 0, trophTrans.Length);
        }
```
**Match the `[TROPHY]` format string byte-for-byte against the live `OceanColony.cs:1795`** (copy it from source; the above is transcribed but verify).

- [ ] **Step 3: Rewire `OceanColony`:**
  - Delete the `trophTrans` field (`:187`), the `Trophy` field (`:229`), and the `TrophyEpoch` property (`:1561-1563`).
  - `Reproduce` (`:1468`): `trophTrans[c.troph, ct]++;` → `_analytics.RecordTrophTransition(c.troph, ct);`.
  - `Log()` (`:1775-1796`): delete the `t00..t22`/`births`/`offDiag`/`offPct` reads + the `Trophy` build + the `[TROPHY]` `Debug.Log` + the `Array.Clear`; replace with `_analytics.PublishTrophy(dietPhoto, dietChemo, dietSnow, traitPhoto, traitChemo, traitSnow, dietGap, fPho, fDeep, fChm, fSno, fHnt, fBac, meanMix);`. KEEP `:1766-1774` (the `srcTot`/`sd`/`fPho`…`fBac`/`meanMix` computation) — it feeds the call. The enclosing `if (logTrophy)` stays.
  - Add pass-throughs: `public TrophyStats Trophy => _analytics.Trophy;` and `public int TrophyEpoch => _analytics.TrophyEpoch;` (so `AnalyticsScreen` is untouched).

- [ ] **Step 4: Compile.** `check_compile_errors` → clean. (`'trophTrans'/'Trophy'/'TrophyEpoch' does not exist` → a missed reroute; grep.)

- [ ] **Step 5: Verify byte-identical (golden, USER-RUN).** Golden green — trophy state is observation-only; `[LIFE]` unaffected; `RecordTrophTransition` is the same increment; the `[TROPHY]` log content/timing unchanged (just emitted from the unit). *(Autonomous note: batched for the owner.)*

- [ ] **Step 6: Commit** (`git add ColonyAnalyticsTypes.cs ColonyAnalytics.cs OceanColony.cs`; message as the subject).

---

## Self-review
- **Spec coverage:** SP2.6 — the trophic-mobility publish (the owner's mobility observer), the last slice; Option B keeps the shared `Log()` loop (phase-3) and moves only the state + publish via two signals. ✓
- **Determinism:** `trophTrans`/`Trophy`/the `[TROPHY]` log move verbatim; `RecordTrophTransition` is the identical increment; `TrophyEpoch` bumps unconditionally; `[LIFE]` byte-identical; golden-gated. ✓
- **Type consistency:** `TrophyStats` (types) ↔ `Trophy` field (unit) ↔ pass-through (OceanColony); `RecordTrophTransition`/`PublishTrophy` signatures ↔ the `Reproduce`/`Log()` call sites. ✓
- **Completes the decoupling:** after SP2.6, `ColonyAnalytics` owns the types, log ring, lifespan, census, the scan gateway, and the trophy publish — `OceanColony`'s analytics surface is fully behind the unit + `IColonyView`. ✓
