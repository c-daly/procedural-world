# Consolidation & Optimization Audit (2026-06-23)

Source: multi-agent audit (5 dimension finders → per-finding adversarial verification → synthesis). 30 findings, all verified against the live source. Tags: **QW** = behavior-preserving quick win (safe / low-risk / S effort, do anytime); **CARE** = needs scoped implementation; **BC** = changes behavior. Each item notes which area-plan track it folds into.

This is a reference backlog; items fold into the area-based implementation plans (see [[incremental-commits-and-area-plans]]).

---

## CONSOLIDATION

**Quick wins (safe, S, behavior-preserving):**

1. **QW — Trophy argmax dedup.** Photo/chemo/detritus argmax hand-written 3×: `OceanColony.TrophyOf` L675-681, `Reproduce` L750-751, `Narrative.Name` L26-27. Add one shared `static int TrophyOf(float[] eff)`; the three sites delegate. Identical `>=` tie-rule, byte-equivalent. → **analytics/argmax-dedup**.
2. **QW — Invest-sum loop.** 14-term eff sum hand-enumerated 3×: `FarTick` L579, `Log` L796, `AvgInvest` L972. Add `static float InvestSum(float[] eff)`. Bit-identical; auto-includes future traits in upkeep. → standalone.
3. **QW — Palatability helper.** tough/crack × toxic/detox duplicated: `FarTick` L538-540 (plankton) & L550-551 (vent). Extract `static float Palatability(crack,detox,tough,toxic)`. → **economy/share-split**.
4. **QW — Per-cell wrap-grid math.** `Repeat/FloorToInt/Clamp` byte-duplicated: `PlanktonField.CellOfXZ` L104-109 & `MarineSnowField.Idx` L26-31. Extract `static GridMath.CellOf(...)`; protects the load-bearing index-alignment (`snow[i] += plankton.Loss[i]`). → **economy/share-split**.
5. **QW — Promote F_* + P_* index constants.** `Narrative` L10 keeps a private duplicate of F_* (renumber hazard); `AnalyticsScreen` L106 uses magic `eff[3]/eff[6]` + length-guard `13`. Make F_* public (or a shared `Eff`); redirect Narrative + AnalyticsScreen to named symbols; route `NamePlant` through `PlanktonField.P_*`. Pure rename. → **architecture/TraitSchema (minimal slice)**.

**Bigger (M, behavior-preserving when faithful):**

6. **CARE — One BodyGenome metrics walk.** 5 metric walks (mass/area/intake/bulk/density) traverse the tree separately, per birth: `BodyGraph` L171-259, called `Add` L161. Fuse into one `Measure()` (same cap/mirror/order → same result); reapply mass floor `Max(0.2)` + density fallback. **Keep PartCount SEPARATE** (its walk is uncapped + non-mirror-doubling → folding changes `Ent.parts`); make it alloc-free. → **evolution-of-form**.

## OPTIMIZATION

**Quick wins (safe, S):**

7. **QW — StatsScreen: drop per-frame `Debug.Log`.** 5s log, 4 string allocs, zero consumers: `StatsScreen` L26. Delete/gate. → standalone.
8. **QW — StatsScreen.Build() throttle + reuse SB.** Runs every frame even when hidden: L25, Build L29-56. Throttle ~0.25-0.5s + reuse one `StringBuilder.Clear()`. → standalone.
9. **QW — UnderwaterTint: sample once/frame.** `sampler.Sample` in OnGUI (2×/frame): L21. Move sample to `Update()`, cache; recompute depth-alpha per-frame from live camera Y. → standalone.
10. **QW — Minimap: Repaint-guard + cache Camera.main.** Vent loop + trig rerun on Layout pass: OnGUI L54-93. Repaint-guard; cache Camera.main; precompute vent `v/worldSize`. → standalone.

**Bigger / scoped:**

11. **QW-core — Dashboard.OnGUI dedup (the ~60KB/frame).** Builds GUIContent + CalcHeight on `stats.Readout` TWICE: OnGUI L37-78. Compute once, reuse. **DO** the dedup (safe); **DON'T** throttle (fps/days/temp/pos are legitimately per-frame → BC). → **analytics/IMGUI-GC**.
12. **CARE/BC — AnalyticsScreen: render only the active tab.** 12 `Graph.Render` + Census + PlantCensus every 0.5s while 1 tab visible: L82-121. Gate render + Census to active tab; **keep `Series.Push()` for ALL tabs** (drives vmax). Off-screen tabs ≤0.5s stale. → **analytics**.
13. **CARE — FarTick: cache cell/perception/acuity per creature.** Rebuilt 3×/creature/tick: L515/571/605 + Perception L714. Cache ONCE at top of Pass 2 **after `Move()` (L525)**. **CRITICAL: do NOT pre-store from Pass 1b** (pre-move vs post-move pos → BC). → standalone, O(N) hot path.
14. **CARE — Log(): single-pass partition, drop LINQ.** Every 8s: 3 Lists + ~20 LINQ closures + Census + PlantCensus on the sim thread: L787-838. Extend the existing partition loop; **accumulate in `double`** to match `Enumerable.Average`; reuse a scratch `float[P_Count]`. **DROP** the cross-component Census cache (different cadences → not behavior-preserving). → standalone.

**Bigger (L):**

15. **CARE — Per-birth genome churn (the ~950KB/step GC).** Clone+Mutate deep-copies the PartGene tree + Lists + eff[] every birth: `Reproduce` L743-770, `BodyGraph` L35-159. The "pass nodes to EnsureMouth" idea is **UNSAFE** (EnsureMouth runs after grow/dup/prune → stale list / shifted RNG → divergence). Safe wins: pool eff[] + pool dead Ent records — but **fully zero/reset and still `id=nextId++`** or determinism breaks. → standalone; overlaps architecture.

## DEAD-CODE (all QW, safe, behavior-preserving)

16. **Delete `CreatureSwim.cs` + `SwimEval.cs`.** Entirely unreferenced headless swim-evaluators. → **evolution-of-form** (clears the orphaned F_Loco bridge).
17. **Remove vestigial `speedSeed` param.** Passed at every `Reproduce` call, never read: `Add` L156, calls L764/765/769. → standalone (pairs with F_Loco work).
18. **Delete 4 legacy dials** — `feedRate` L27, `shadeRadius`/`shadeK` L29, `feedAreaRef` L37 (never read). NB: `Plankton.cs` has its own unrelated `feedRate`. → standalone.
19. **Delete `Ent.shade` + `Ent.home`.** `shade` never used; `home` write-only: L68. Trims the hottest per-entity record. → standalone.
20. **Delete `Narrative.DescribePlant()`.** Unused, drift-prone copy of plant indices: L65-73. → folds into #5.
21. **Delete dead `TraitNames`.** 7 names for 14 slots, zero callers: L971. → architecture/TraitSchema.
22. **QW-code / M-scene — Retire legacy `Plankton` class.** Disabled-on-start but still compiled + attached + runs one-time Start() allocs: `Plankton.cs` (209 lines), `SampleScene.unity` L987, disable block `OceanColony` L105-106. Detach component (**keep the GO — it carries the live `OceanFood`**), delete the block + files. Verify GUID first. → standalone.

## ARCHITECTURE

23. **CARE/BC — Retire F_Loco.** Abstract loco scalar duplicates the genome's form-derived swimming; baked into `c.speed` at L163. Derive `c.speed` from a form metric instead. **Keep slot 2 inert (don't shrink 14→13)** — a true reindex corrupts AnalyticsScreen `eff[3]/eff[6]` + Narrative indices. Changes selection → needs a balance pass (cf. commit 93a4144 speed-floor). → **IS the evolution-of-form track**.
24. **M — Centralize TraitSchema (index+name+count).** One table: F_* public, `Names` length-14 with `assert Names.Length==F_Count`, delete dead `TraitNames`. Subsumes #5/#20/#21; compiler-checked. → architecture umbrella; lands before #25.
25. **L — One Genotype (BodyGenome + typed trait vector), one Reproduce.** Two parallel heritable systems cloned as 2 calls/birth (half-mutate risk). `Genotype.Reproduce(rng)` = one call. **CRITICAL: preserve the shared-rng instance + draw ORDER** (genome.Mutate → MutateEff → carnivory). Stage AFTER #24. The umbrella that makes #1/#2/#6/#23 fall out. → architecture umbrella.

---

## Recommended top 5 (do first)

1. **#11 Dashboard.OnGUI dedup** — kills the ~60KB/frame IMGUI GC; S, safe.
2. **#16 Delete CreatureSwim/SwimEval** — ~159 lines dead code + clears the orphaned F_Loco bridge; S.
3. **#1 + #2 Trophy-argmax + Invest-sum helpers** — two load-bearing copy-paste hazards; S, bit-identical.
4. **#24 TraitSchema centralization** — single source of truth for F_*/P_*; unblocks #5/#20/#21/#23/#25, removes the silent-renumber landmine; M, compiler-checked.
5. **#13 FarTick cache (post-Move only)** — the only safe per-tick CPU win on the O(N) hot path; M.

**Cheap cleanup sweep** (batch anytime, all QW): #17 speedSeed, #18 legacy dials, #19 Ent.shade/home, #7 StatsScreen log, #20 DescribePlant, #21 TraitNames.

**Track folding:** evolution-of-form ← #6, #16, #23 (+#17); economy/share-split ← #3, #4; analytics ← #1/#11/#12, #5; architecture umbrella ← #24 then #25 (subsuming #5/#20/#21/#23); standalone ← #2, #7-10, #13, #14, #15, #18, #19, #22.
