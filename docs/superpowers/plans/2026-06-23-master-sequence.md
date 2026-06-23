# Master Sequence — area-based implementation plan reconciliation (2026-06-23)

Reconciles the five area plans into ONE end-to-end, foundations-first commit sequence with the
shared-infra ownership, the dependency graph, and the gaps/fixes the area plans need before execution.

Branch: `trait-architecture`. Hard rules (all five plans + owner): SMALL individually-verifiable
commits (one task = one commit; no mega-commits); NO unit tests → verify every step at RUNTIME via
Coplay MCP (`check_compile_errors` → `play_game` → read `[LIFE]`/`[CAP]`/`[METRICS]`/`[BINS]`/`[PLANT]`
logs + F2/F3 panels → `stop_game` → commit); foundations land before behavior-changing work; every
boom-bust-risky term ships behind a ramp/blend defaulting to TODAY'S behavior and is verified live;
NO git attribution trailers; Render Forward-only; LOD invariant (data-tier abstract, physics
near-field only); the coupled economy is re-tuned exactly ONCE (Area 1 Task 14).

Source plans:
- Area 0 — `2026-06-23-area0-foundations.md`
- Area 1 — `2026-06-23-area1-data-tier-engine.md`
- Area 2 — `2026-06-23-area2-morphology-speciation.md`
- Area 3 — `2026-06-23-area3-analytics.md`
- Area 4 — `2026-06-23-area4-world-coastal.md` (sequences the two existing Phase-1 plans verbatim +
  new terrain-perf work)

---

## 1. Area list & order

| # | Area | What it lands | Coupled re-tune? |
|---|------|---------------|------------------|
| 0 | **Foundations & cleanup** | dead-code deletes → QW perf sweep → TraitSchema/helpers → the one Measure() fold | none (all behavior-preserving; #6 by hard diff) |
| 1 | **Data-tier / engine** | shared-flux carrying cap, snow-as-lagged-plankton, senescence, FarTick perf, genome pooling, form→locomotion (Leg A/B) | **YES — the single economy re-tune (Task 14)** |
| 2 | **Morphology & speciation** | Evolution-of-Form Leg C: bauplan PlanCode → name → Census 3-key → WarpTo 3-key | one naming-only re-tune (bins/hysteresis; no sim feedback) |
| 3 | **Analytics** | 8-tab F3 overhaul; read-only accessors; IMGUI-GC fixes | none (full-panel soak only) |
| 4 | **World / coastal / hunting** | terrain off-thread collider bake (W-C); benthic niche (W-A); near-field hunting (W-B) | none (W-A's `structCapGain` self-verifies; W-B adds no economy term) |

Global order is strict: each area assumes the earlier ones landed. Within Area 4, W-C may move to the
front (pure perf, no ecology dep); W-A before W-B.

---

## 2. Dependency graph (what each area CONSUMES from earlier areas)

```
Area 0 (Foundations) ─────────────────────────────────────────────────────┐
  provides: TraitSchema (public F_*/Names[14]/F_Count + assert)            │
            BodyGenome.Measure()→Morpho (BASE: mass/area/intake/bulk/      │
                                          avgDensity; six legacy wrappers)  │
            static TrophyOf(float[])  [#1]                                  │
            static InvestSum(float[]) [#2]                                  │
            speedSeed removed from Add/Reproduce [#17]                      │
            F_Loco slot kept inert (NOT reindexed) — ready for Area 1 demote│
   ▼                          ▼                         ▼                   ▼
Area 1 (Data-tier)        Area 2 (Morphology)      Area 3 (Analytics)   Area 4 (World)
 needs from A0:            needs from A0+A1:         needs from A0:        needs from A0/1/2:
  Measure()/Morpho          Morpho w/ parts,bulk,     TraitSchema,         GridMath.CellOf
  TraitSchema/F_*           area,asymmetry,swimProxy  Measure()/Morpho      (via public
  TrophyOf, InvestSum       (Leg-C reads these)       TrophyOf, InvestSum   PlanktonField.CellOf)
  ►Palatability [#3]◄       Ent.plan (A2 owns it;     reads from A1:        Palatability retune
  ►GridMath.CellOf [#4]◄    skip if A0/1 added)        senescence cause 3   (settled in A1)
                            from A1: Leg-A shape       [CAP]/CapRatios       Measure() mass/bulk
 provides to A2:            fields on Ent + Morpho    reads from A2:         F_Loco untouched
  shape fields on Ent       extension                  Ent form fields,      in W-B Phase 1
  + Morpho extension        speedSeed-vacated slot     Census (g,sp,plan),
  swimProxy (raw / via       for prevPlan thread       WarpTo 3-key
  calibrator)
 provides to A3:
  AgeDiedTotal (senescence),
  [CAP] series, morphospace
```

Key reads that DEGRADE GRACEFULLY if the upstream area is not yet merged (already written defensively
in the plans): Area 3's senescence slice (reads 0), `[CAP]`/CapRatios (−1 sentinel → "—"), and the
3-key WarpTo (calls 2-key until Area 2 lands). Area 2's Gait axis falls back to `Ent.speed` if
`swimProxy` is absent. **These graceful paths do NOT cover the two hard gaps in §6 (G1/G2) — those
must be fixed in source before execution.**

---

## 3. End-to-end commit sequence at a glance

Each line = one commit, in execution order. `[BC]` = behavior-changing (ships neutral-at-default,
ramp in Task A1.14 / live-verify); `[CARE]` = scoped/risky refactor; rest are QW/behavior-preserving.

### AREA 0 — Foundations & cleanup (16 commits)
```
0.1  Delete CreatureSwim.cs + SwimEval.cs                                   [#16]
0.2  Remove vestigial speedSeed param from Add()                           [#17]
0.3  Delete 4 unused legacy dials (feedRate/shadeRadius/shadeK/feedAreaRef)[#18]
0.4  Delete unused Ent.shade + write-only Ent.home (+Add home param) [CARE] [#19]
0.5  Delete Narrative.DescribePlant()                                      [#20]
0.6  Delete dead OceanColony.TraitNames property                          [#21]
0.7  StatsScreen: drop per-frame [STATS] Debug.Log                         [#7]
0.8  StatsScreen: throttle Build() + reuse one StringBuilder               [#8]
0.9  UnderwaterTint: sample world once/frame                               [#9]
0.10 Minimap: Repaint-guard OnGUI + cache Camera.main                     [#10]
0.11 Retire legacy Plankton class (detach component, keep OceanFood) [CARE][#22]
0.12 Add TraitSchema (public F_*/Names/F_Count + length assert)     [CARE] [#24]
0.13 Route Narrative + AnalyticsScreen through TraitSchema/P_*      [CARE][#5/#24]
0.14 Add static TrophyOf(float[]); delegate 3 argmax sites                 [#1]
0.15 Add static InvestSum(float[]); delegate 3 sum sites                   [#2]
0.16 Fuse 5 metric walks into one BodyGenome.Measure()→Morpho      [CARE]  [#6]
 ── FIX G1 (see §6): add 0.17 Narrative.Palatability [#3] + 0.18 GridMath.CellOf [#4]
```

### AREA 1 — Data-tier / engine (14 commits + 1 verify-only gate)
```
A1.0  Pre-flight anchor + Area-0 helper re-confirm (verify-only, no commit)
 ── FIX G2 (see §6): A1.0b extend Measure()/Morpho with shape descriptors
                     (fineness/girth/propArea/asymmetry/compactness/swimProxy)
                     + parts on the struct + dual 28/6 vs 16/5 cap regime    [CARE]
A1.1  Carrying-cap scaffold: GrowthAt + shared-flux dials + claim arrays [BC, kBlend=0]
A1.2  PASS 1c claim-fill loop (grazeClaim/snowClaim; unread)            [CARE]
A1.3  Share-split photo + detrital feeding behind kBlend                [BC, =0]
A1.4  Repro gate: lerp flat-cap brake → energetic brake via kBlend      [BC, =0]
A1.5  [CAP] diagnostic log (per-guild intake/metabolism)
A1.6  Snow = lagged plankton column (EMA), depletable, snowLagBlend     [BC, =0]
A1.7  Senescence: 4th death cause behind senesceRate=0 + AgeDiedTotal   [BC, =0]
A1.8  FarTick per-creature cache (cell/perception/acuity), post-Move    [CARE][#13]
A1.9  Log() single-pass partition + double accumulators (bit-identical) [CARE][#14]
A1.10 Genome-churn pooling: pool eff[] + dead Ent (safe path; ResetEnt) [CARE][#15]
A1.11 Leg A in Add(): cache Morpho shape + form-speed/F_Loco demotion   [BC, swimGain=0][#23]
A1.12 Leg A FarTick A2/A3/A4 + A1 probe-reach (each dial 0)             [BC]
A1.13 Leg B niche-optima: mean-norm formFit + T_niche + floor          [BC, strength=0]
A1.14 ★ THE single coupled re-tune: ramp kBlend→1, snow-lag, senesce, form dials ★
```

### AREA 2 — Morphology & speciation (9 commits, Task 9 may split to 2)
```
A2.1  BinQuantiles on the 8s census timer (logged only)
A2.2  Add Ent.plan (default -1) — SKIP if A0/1 added it
A2.3  Narrative.PlanCode(Morpho, prevPlan, BinQuantiles) + form lexicon (logged)
A2.4  Name(eff, carnivory, plan) overload; fold form word in (2-arg kept)
A2.5  Thread prevPlan (parent's plan) through Reproduce → Add
A2.6  Fold plan into Census key (genus, species, plan); EVENTS genus-only
A2.7  WarpTo(genus, species, plan) 3-key (audit #L4); WarpToEnt extracted
A2.8  AnalyticsScreen.cs:208 → WarpTo(s.genus, s.species, s.plan) (#L4)
A2.9  Per-plan morpho accumulators in Census + bins/PlanCode/hysteresis re-tune
```

### AREA 3 — Analytics overhaul (24 commits)
```
PHASE 0  (audit #11 only — #7/#8/#9/#10 REMOVED, see §6 FIX G3)
 3.0.1  Dashboard.OnGUI: measure stats.Readout once                       [#11]
PHASE 1
 3.1.1  Ent.births + c.births++ in Reproduce (the one allowed sim write)
 3.1.2  AnalyticsWanted gate + AnalyticsEpoch clock + gated death enqueue
 3.1.3  Ring-buffer log (LogKind/LogEntry/EmitLog) + Emit shim
 3.1.4  Factor WarpToPos; add WarpToId (false-return = liveness)
 3.1.5  Graph.ValueAt inverts x-map for hover (cnt<=1 guarded)
 3.1.6  CachedText infra + single-clock wiring + virtualized LOG tab
PHASE 2
 3.2.1  EntSnap value type + pooled SnapInto                       [CARE]
 3.2.2  ScanPopulation one-pass Snapshot + cached Census/PlantCensus
 3.2.3  Memoize Narrative.Name by quantized eff-signature          [CARE]
 3.2.4  MorphFunction[6] from live FarTick fields                  [CARE]
 3.2.5  MORPHOLOGY tab + POP/TRAITS/ECON read Snap                 [CARE]
 3.2.6  Render only active tab's textures; keep Series.Push for all [#12]
PHASE 3
 3.3.1  Species avgMouth/avgBulk/avgArea/avgParts/avgAge
 3.3.2  RADIATION rows CachedText + DetailTip hover keyed on name
 3.3.3  DrawGraphHover crosshair + value bubble
PHASE 4
 3.4.1  OutDim + pooled Outliers[7] in ScanPopulation
 3.4.2  Notable[9] persistent records + NotableEpoch + RECORD log
 3.4.3  DrainNotableDeaths flips alive on sample edge             [CARE]
 3.4.4  OUTLIERS & NOTABLE tab (lazy click-time liveness)
 3.4.5  Consolidate spike/crash/milestone/emerge/extinct into scan [CARE]
PHASE 5
 3.5.1  PlanktonField PerBand (sparse) + BandName + Avg* helpers
 3.5.2  PlantBands/VentBiomass in scan; WarpToPlant reads cache
 3.5.3  PLANTS tab (band breakdown + per-genus hover + depth profile)
 3.5.4  Slim ECONOMY to producers + supply/demand + [CAP] readout
FINAL
 3.F.1  Full-panel soak — invariants hold, GC below baseline, sim read-only
```

### AREA 4 — World / coastal / hunting (8 commits)
```
4.1  Terrain: budget MeshCollider apply separately from mesh upload (W-C prep)
4.2  Terrain: bake PhysX collision mesh OFF-THREAD (Physics.BakeMesh)  [CARE]
4.3  Benthic: shelf + seabed capture in PlanktonField (W-A T1)
4.4  Benthic: P_Structure cost→benefit on shelf + ignite niche (W-A T2)[CARE/BC, structCapGain]
4.5  Benthic: BenthicScatter standing plants (W-A T3) ── MERGE: builds `benthic` child GO
4.6  Hunting: positional DeathEvent stream + named kill feed (W-B T1)
4.7  Hunting: near-field hunt FSM + avatar field-roll exemption (W-B T2)[CARE/BC, LOD]
4.8  Hunting: death throe + kill burst FX (W-B T3) ── MERGE: builds `deathFX` GO below `benthic`
```

Total: 16 + 2(G1) + 1(G2) + 14 + 9 + 24 + 8 = **74 commits** (plus verify-only gates), every one
runtime-verified.

---

## 4. Coverage verdict — all 25 audit findings + the four designs

**VERDICT: COVERED with 3 reconciliation fixes required (2 dropped helpers, 1 deferred umbrella, 1
duplicate cleanup) — see §6. No requirement is silently lost; nothing executes twice once G3 is
applied.**

### 4a. Audit findings #1–#25

| # | Finding | Lands in | Status |
|---|---------|----------|--------|
| 1 | TrophyOf(float[]) | A0 0.14 | ✅ unique |
| 2 | InvestSum(float[]) | A0 0.15 | ✅ unique |
| 3 | Palatability helper | A1 (consumes) | ❌ **DROPPED — no creator** → FIX G1 (add A0 0.17) |
| 4 | GridMath.CellOf | A1 (consumes) | ❌ **DROPPED — no creator** → FIX G1 (add A0 0.18) |
| 5 | Promote F_*/P_* | A0 0.13 | ✅ unique (subsumed by #24) |
| 6 | One Measure() walk | A0 0.16 | ✅ unique |
| 7 | StatsScreen drop log | A0 0.7 **and** A3 0.0.2 | ⚠️ **DUPLICATE** → FIX G3 (drop from A3) |
| 8 | StatsScreen throttle | A0 0.8 **and** A3 0.0.2 | ⚠️ **DUPLICATE** → FIX G3 |
| 9 | UnderwaterTint once/frame | A0 0.9 **and** A3 0.0.3 | ⚠️ **DUPLICATE** → FIX G3 |
| 10 | Minimap repaint-guard | A0 0.10 **and** A3 0.0.4 | ⚠️ **DUPLICATE** → FIX G3 |
| 11 | Dashboard dedup | A3 0.0.1 | ✅ unique (A0 does NOT do this) |
| 12 | Render active tab | A3 3.2.6 | ✅ unique |
| 13 | FarTick cache | A1 8 | ✅ unique |
| 14 | Log single-pass | A1 9 | ✅ unique |
| 15 | Genome pooling | A1 10 | ✅ unique |
| 16 | Delete CreatureSwim/SwimEval | A0 0.1 | ✅ unique |
| 17 | speedSeed removal | A0 0.2 | ✅ unique (A2 T5 reuses the vacated slot for prevPlan) |
| 18 | 4 legacy dials | A0 0.3 | ✅ unique |
| 19 | Ent.shade/home | A0 0.4 | ✅ unique |
| 20 | DescribePlant | A0 0.5 | ✅ unique |
| 21 | TraitNames | A0 0.6 | ✅ unique |
| 22 | Retire Plankton | A0 0.11 | ✅ unique |
| 23 | F_Loco demotion | A1 11 | ✅ unique (A2 explicitly disclaims Leg A; task-prompt track-folding agrees: Data-tier) |
| 24 | TraitSchema | A0 0.12 | ✅ unique |
| 25 | One Genotype / one Reproduce | — | ❌ **DROPPED from all five plans** → FIX G4 (deliberate defer; record it) |

23/25 land cleanly in exactly one area. #3/#4 dropped (G1). #7–#10 duplicated (G3). #25 dropped (G4).
The audit's L4 (WarpTo 3-key, a design-doc finding referenced by the prompt's track-folding) lands in
A2.7+A2.8 — ✅ unique.

### 4b. Design-doc requirements

- **Ecosystem carrying-capacity design** (shared-flux K, snow-as-lagged-plankton, senescence): A1
  Tasks 1–7 + the re-tune (14). ✅ All three legs (§A/§B/§C) present, each ramped neutral-at-default.
- **Evolution-of-Form design**: Leg A (form→locomotion, FarTick A1–A4) → A1 Tasks 11–12; Leg B
  (niche-distinct optima) → A1 Task 13; Leg C (PlanCode form-bearing naming) → A2 entirely. ✅
  Caveat: the design's Phase-1 *shape descriptors* (the Morpho extension) are unowned → FIX G2.
- **Analytics-screen overhaul (8 tabs)**: A3 Phases 1–5 + final soak. ✅ All 8 tabs (POPULATION,
  MORPHOLOGY, TRAITS, PLANTS, RADIATION, OUTLIERS, ECONOMY, LOG).
- **docs/ideas.md backlog**: senescence → A1 Task 7 ✅; morphology-aware naming → A2 ✅; terrain
  streaming perf → A4 Tasks 4.1–4.2 ✅; **disease → not scheduled** (was not in any design's scope;
  acceptable backlog deferral, recorded in G5).
- **Existing Phase-1 plans** (coastal-benthic, near-field-hunting): A4 sequences them verbatim
  (W-A 4.3–4.5, W-B 4.6–4.8). ✅ Not rewritten, anchor-drift table provided.

---

## 5. Invariant checks

**SHARED INFRA (implemented once in Foundations, consumed elsewhere): ✅ HOLDS.**
TraitSchema, `Measure()→Morpho`, `TrophyOf(float[])`, `InvestSum(float[])` are defined ONLY in Area 0.
Areas 1/2/3 call them, never redefine. (Confirmed by grep: the only `public static class TraitSchema`,
`struct Morpho`, `Measure()`, `Add static TrophyOf/InvestSum` definitions are in the Area-0 plan.)
**Exceptions to fold in (§6):** Palatability + GridMath.CellOf are *declared* as Area-0-provided by
Area 1 but *not actually authored* in Area 0 (G1); the Morpho *shape-descriptor extension* is read by
Area 1 but authored nowhere (G2).

**SEQUENCE & DEPENDENCIES: ✅ HOLDS** (foundations first; data-tier before morphology/analytics where
they read its fields). The single economy re-tune is exactly once (A1.14). Area 2's naming re-tune
(A2.9) and Area 4's `structCapGain` self-verify are NOT economy-coupled re-tunes (naming never feeds
the sim; `structCapGain` is the lone shelf dial) — so the "re-tune exactly once" rule is satisfied for
the boom-bust economy.

**COMMIT GRANULARITY: ✅ mostly — two watch items (§6 G6).** Most tasks are genuinely one small commit.
Two are large-but-legitimate single-file refactors that should stay one commit but are flagged as the
biggest diffs (A1.9 Log single-pass; A1.10 genome pooling). Two delegate to multi-step source plans
(A4.7 = "10 steps", A4.4 = "9 steps") — these are NOT one commit each; they expand to the source
plan's own small-commit list (Area 4 is explicit that it does NOT collapse them). The at-a-glance
sequence shows them as one line for readability; the executor follows the source plan's step→commit
granularity.

---

## 6. Gaps / fixes (apply to the area plans BEFORE executing)

### G1 — [BLOCKER] Audit #3 (Palatability) and #4 (GridMath.CellOf) have no creator
Area 1's "Cross-area dependencies assumed (from Area 0)" lists
`Narrative.Palatability(crack,detox,tough,toxic)` and `GridMath.CellOf(...)` as MUST-exist-before-Task-1,
and Area 1 Tasks 2/3 call them. **But Area 0 never creates them** — its task list (0.1–0.16) has no
Palatability or GridMath task. Area 1 even instructs "STOP and confirm with Area 0 owner rather than
re-introducing a duplicate." → **Fix: add two foundations commits to Area 0** (both QW, behavior-
preserving, byte-identical extractions per the audit):
- **A0 0.17** — `static float Narrative.Palatability(crack, detox, tough, toxic)`; delegate
  `FarTick` plankton site (live ~L538-540) and vent site (~L550-551). Verify `[LIFE]` D/R/S unchanged.
- **A0 0.18** — `static GridMath.CellOf(x, z, worldSize, cell, n)` extracted from
  `PlanktonField.CellOfXZ` (L104-109) + `MarineSnowField.Idx` (L26-31); keep `PlanktonField.CellOf`
  as the stable public delegator (Area 4 depends on that name). CRITICAL: preserve the load-bearing
  index alignment `snow[i] += plankton.Loss[i]` (same index from both call paths). Verify the
  snow↔plankton coupling is bit-identical.
  Both fit Area 0's "QW perf/cleanup sweep" tier; place them after 0.13 (post-TraitSchema) and before
  0.16, or simply append as 0.17/0.18. (Area 1's fallback — "use `plankton.CellOf` if the helper isn't
  there" — works for #4, but #3 has NO fallback path; G1 is required, not optional.)

### G2 — [BLOCKER] The Measure()/Morpho SHAPE-DESCRIPTOR extension is unowned
Area 0 ships `Morpho { mass, area, intake, bulk, avgDensity }` ONLY and explicitly punts the shape
descriptors (`fineness/girth/propArea/asymmetry/compactness/swimProxy`) + `parts`-on-struct + the dual
28/6-vs-16/5 cap regime to "Area 2 (evolution-of-form Phase 1)". But:
- **Area 1 Task 11 reads `m.fineness/girth/propArea/asymmetry/compactness/swimProxy` and `m.parts`** to
  cache them on `Ent` and compute form-speed — and Area 1 runs BEFORE Area 2.
- **Area 2's own preconditions** assume those Morpho fields "are populated by one walk (from Area 0/1)"
  and only degrade the Gait axis if `swimProxy` is missing.
So the extension is read by Area 1, assumed-done by Area 2, and authored by neither. Area 1's graceful
note covers only the *calibrator* (`swimProxy` scaling), NOT the struct fields existing.
→ **Fix: Area 1 owns the Morpho extension as its first commit (A1.0b), since it is the first
consumer.** Extend `BodyGenome.Measure()` + the `Morpho` struct with the shape descriptors + `parts`
+ the dual cap regime (honoring SwimmerBuilder's 16/5 physics caps confirmed at SwimmerBuilder.cs:72).
This is a [CARE] one-walk extension verified by hard-diff of the existing five aggregates (must stay
byte-identical) plus sanity on the new fields. Then Area 2 Task 1's precondition #1/#2 is genuinely
satisfied (it can drop its "if swimProxy absent" degrade path, or keep it as defense). Alternatively
(less clean) make it Area 0 0.16b — but Area 0's whole thesis is "ship ONLY the existing five
aggregates so the hard diff is trivial," so attaching the new fields there breaks that guarantee.
**Recommendation: A1.0b.** Update Area 0's end-note and Area 2's precondition #1 to point at A1.0b as
the owner.

### G3 — [DUPLICATE] Audit #7/#8/#9/#10 are in BOTH Area 0 (0.7–0.10) and Area 3 (Phase 0 0.0.2–0.0.4)
Area 3's Phase 0 re-specifies StatsScreen log+throttle (#7/#8 = A3 0.0.2), UnderwaterTint (#9 = A3
0.0.3), Minimap (#10 = A3 0.0.4) — the EXACT edits Area 0 already lands (0.7/0.8/0.9/0.10). Area 3
does not acknowledge Area 0 does them. If both run, Area 3's Phase 0.2–0.4 are no-ops or re-edits on
already-changed files (merge churn / accidental revert risk). → **Fix: delete Area 3 Tasks 0.0.2,
0.0.3, 0.0.4** (the #7/#8/#9/#10 commits) — they belong to Area 0, which runs first. **KEEP Area 3
Task 0.0.1 (Dashboard #11)** — that is Area-3-only (Area 0 never touches Dashboard). Area 3's "Phase 0"
then collapses to the single Dashboard-dedup commit. (Net: −3 commits from Area 3; the IMGUI clean
draw path Area 3 "rides on" is already delivered by Area 0.)

### G4 — [DEFERRED, record it] Audit #25 (One Genotype, one Reproduce) is in no plan
#25 (L-effort architecture umbrella: collapse the two parallel heritable systems — `BodyGenome` +
the eff vector — into one `Genotype.Reproduce(rng)` call, preserving the shared-rng draw ORDER
genome.Mutate → MutateEff → carnivory) appears in none of the five plans. The audit stages it AFTER
#24 and notes it "makes #1/#2/#6/#23 fall out" — i.e. it is the *grand* refactor those four are the
incremental down-payment on. Doing #1/#2/#6/#23 individually (as the plans do) is the safe path; #25
is the optional capstone. → **This is an acceptable deliberate deferral, not an accidental drop, BUT
it must be recorded** as a follow-on plan ("Area 5 — Genotype unification" or a backlog item). Do NOT
attempt it inside any current area; its draw-order-preservation risk wants its own determinism-locked
session. **Action: add a one-line backlog note** (docs/ideas.md or a stub plan) so it isn't lost.

### G5 — [BACKLOG, no action needed now] docs/ideas.md "disease" not scheduled
The ideas backlog lists disease alongside senescence/naming/terrain-perf. Senescence (A1.7), naming
(A2), terrain-perf (A4.1–4.2) are all scheduled; **disease is not** in any design or plan. It was
never in a 2026-06-23 design's scope, so this is a correct deferral — just noting it for completeness
so a future reader doesn't think it was lost.

### G6 — [GRANULARITY watch, not a defect] two big single-commit refactors + two delegated multi-step tasks
- **A1.9 (Log single-pass)** is "the largest single-task diff in the area" (its own words) and **A1.10
  (genome pooling)** touches Add/MutateEff/3 death sites/Reproduce. Both are legitimately ONE commit
  (single coherent refactor, verified by seed-locked hard diff) — keep them atomic but expect the
  largest diffs; do NOT split mechanically (splitting the partition loop mid-way leaves a non-compiling
  or behavior-shifted intermediate).
- **A4.4 (W-A T2, "9 steps") and A4.7 (W-B T2, "10 steps")** are shown as one line in §3 but are NOT
  one commit — they expand to the source plan's own small-commit steps. Area 4 is explicit it does not
  collapse them. The executor must open the source plan and follow its step→commit cadence. (This is
  by design; flagged so the §3 at-a-glance line count isn't mistaken for the true commit count in
  Area 4 — Area 4's true count is 8 *tasks* but more *commits* inside W-A/W-B's multi-step tasks.)

### G7 — [MAINTENANCE hazard, cross-area] the `ResetEnt` helper must track every later Ent field
Area 1 Task 10 introduces `ResetEnt(e)` (pool-reuse must zero EVERY `Ent` field or determinism breaks).
After it lands, **every later area that adds an `Ent` field must update `ResetEnt`**: Area 2's
`Ent.plan`, Area 3's `Ent.births`, Area 4 (W-B)'s hunt-state fields. Area 1 Task 10 already lists the
known fields incl. Task-11 morpho + Task-5 scratch, but it cannot know about A2/A3/A4 additions. →
**Fix: add a one-line note to Area 2 Task 2, Area 3 Task 1.1, and Area 4 W-B** ("also add this field to
`ResetEnt` if Area 1 pooling has landed"). Not a blocker (a missed reset is a determinism bug caught by
the seed-locked diff in those areas' own VERIFY), but cheap insurance. The `Ent` struct is the one
anchor (live L65–69) touched additively by all four later areas — coordinate the field block + the
reset helper together.

---

## 7. Net change set for the area plans

| Fix | Area plan to edit | Edit |
|-----|-------------------|------|
| G1 | Area 0 | ADD tasks 0.17 (Palatability #3) + 0.18 (GridMath.CellOf #4) |
| G2 | Area 1 (+ note in Area 0 end-note & Area 2 precond #1) | ADD task A1.0b (Measure/Morpho shape-descriptor extension) as Area 1's first behavior-bearing commit |
| G3 | Area 3 | DELETE Phase-0 tasks 0.0.2/0.0.3/0.0.4 (dup of Area 0 0.7–0.10); KEEP 0.0.1 (Dashboard #11) |
| G4 | docs/ideas.md (or new stub) | RECORD #25 (Genotype unification) as a deferred follow-on |
| G5 | — | none (disease correctly out of scope) |
| G6 | Area 1 / Area 4 | none structural; note A1.9/A1.10 stay atomic; A4.4/A4.7 expand per source plan |
| G7 | Area 2 / Area 3 / Area 4 | ADD a one-line "update ResetEnt" reminder where each adds an Ent field |

After G1+G2+G3 the coverage is exact: all 25 audit findings + the four designs land in exactly ONE
area, the four shared-infra symbols (now SIX with Palatability + GridMath, plus the Morpho extension)
are authored once and consumed everywhere, foundations precede their dependents, and the boom-bust
economy is re-tuned exactly once (A1.14).
