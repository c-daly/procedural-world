# Animal Sea-to-Land Crossing — Implementation Plan (phases A1–A8)

> **Scope.** This plan builds **Part B (the animal crossing)** of `docs/superpowers/specs/2026-06-25-sea-to-land-transition-design-and-plan.md` at task granularity. **Part A of that spec (the strain-grid plant foundation) is SUPERSEDED** — plants are organisms now (`docs/superpowers/plans/2026-06-26-plant-organism-model.md`). Ignore Part A's `P_Structure`/`P_Emerge`-on-strains phases entirely. What this plan consumes from the plant world is (1) the reduced **field seam** and (2) **land food = plant ORGANISMS**, both named in Prerequisites below.
>
> **Source design:** Part B ("The animal crossing"), "The mobility-driven jump", "Calibration", the A1–A8 phase table, and Open questions D0–D7 of the sea-to-land spec. **Reconciled 2026-07-04** against current code (all `file:line` below were grepped/read on 2026-07-04 — trust these, not the spec's stale line numbers).

**Goal.** The full animal sea→land crossing driven by the mobility engine we already built (Baldwin diet-directed assimilation + larval scatter), retargeted from the vent niche to the shore margin: three heritable crossing traits (`F_Air`/`F_Desicc`/`F_Limb`) paired to a per-cell exposure field, a desiccation/asphyxiation barrier cloned byte-for-byte from the pressure barrier, land grazing on plant organisms, substrate-aware land Ents (both LOD tiers), and a `marginScatter` jump trigger. Emergent, not scripted; hard, not free; **byte-neutral-first** (every new dial defaults to identity; the sim is behaviorally identical until a dial is ramped).

**Tech stack.** Unity C#, URP **Forward-only**. Built on the live systems: `OceanColony.cs` (economy, `Reproduce`, the pressure barrier, `Move`, `RecordDeath`, the Baldwin assimilation), `TraitSchema.cs` (the `eff[]` trait vector), `PlanktonField.cs` (the field + the P7.5 exposure/shelf seam), `BodyGraph.cs`/`SwimmerBuilder.cs` (the near-field embodiment), `ColonyAnalytics.cs` (death histogram + census). No new ECS, no new render path.

---

## Prerequisites (cross-plan dependencies — build/verify these FIRST)

The animal crossing does **not** invent its own field or food. It consumes exactly two outputs owned by the plant-organism plan (`docs/superpowers/plans/2026-06-26-plant-organism-model.md`). **Neither exists in code today** (grep-confirmed 2026-07-04); the animal dials must not be ramped until they are live.

1. **The exposure / shelf field seam — plant-plan phase P7.5** (`plans/2026-06-26-plant-organism-model.md:1339`, "Sea-to-land FIELD SEAM"). Produces, on `PlanktonField`:
   - `float ExposureAt(int cell)` and `float ExposureAt(float x, float z)` → aerial exposure ∈ [0,1] (0 = submerged/deep, 1 = fully aerial). **MUST return 0 for every cell at default** (deep cells stay 0 forever) so every animal term below is byte-identical until its own gain ramps.
   - `bool IsShelf(int cell)`, `float SeabedY(int cell)`, `float WaterDepthAt(int cell)` — shelf/bathymetry reads used by A2/A3/A4/A7 for landing-site sampling and substrate height.
   - Consumed by: **A2** (`F_Desicc`/`F_Air` read `ExposureAt`), **A3** (land-graze gated on `ExposureAt`), **A4** (substrate clamp reads `SeabedY`/`IsShelf`), **A7** (scatter samples `IsShelf`/intertidal cells).
2. **Land food = plant ORGANISMS — plant-plan phases P3 + P8.** A3's land-graze reads standing land-plant biomass through the plant-organism **P3 grazer adapter** — `PlantDensityAt(x,z,band)` / `PlantDeplete(x,z,band,amount)` (`plans/2026-06-26-plant-organism-model.md:604`, `:650`, `:670`) — **NOT** the old plankton strain `DensityAt(cell,0)`. Land plants exist on emerged cells via the plant plan's **P8** (sea→land morphological arc, `:1365`), which itself depends on P7.5. So a grazer eats land vegetation through the plant-species adapter shim, not the plankton field.
   - Consumed by: **A3** (intake source), **A6** (`shoreFrac` = intake earned at `exp>0`), **A8** (far land Ents climb the `PlantDensityAt` gradient).

**Build/verify order.** P7.5 (field seam) must land and verify byte-neutral before A2. Plant P2→P3 (grazer adapter over live plant presence) + P8 (plants on land) must be live before A3's land-graze reward can show anything (until then land food is 0 and A3 stays inert — which is the correct byte-neutral state, but you cannot *verify the reward* without it). A1 (trait scaffold) has **no** cross-plan prerequisite and may land first. A compile-safe fallback: if P7.5 is not yet built, a stub `ExposureAt`→0 / `IsShelf`→false lets A1–A5 compile and stay byte-neutral, but do **not** ramp any animal dial against stubs.

---

## Global Constraints

- **Render Forward-only.** All embodiment/geometry draws under the existing Forward pipeline asset (ProceduralWorld custom shaders render only under `PC_RPAsset`). Introduce nothing that assumes Forward+ or deferred.
- **NO git attribution trailers** on any commit or PR body. No `Co-Authored-By`, no "Generated with Claude Code", no tool credit of any kind (overrides any default).
- **Byte-neutral-first, then ONE ramped dial at a time.** Every phase lands with all new dials/terms at an identity default so the sim is behaviorally identical to the prior phase. Only after the inert state is committed + verified do you ramp a SINGLE dial, verify live, revert it before the next downstream change. Never ramp two dials in one verification step. **Ramp order (spec Calibration): `airPenalty`/`dryRate` (hardness) → `marginScatter` (attempt rate, from ~0.01) → `crossAssim` (commit, from 0.05).**
- **Determinism is the top risk.** The sim is determinism-strict: one seeded `System.Random rng` (`OceanColony.cs:245`, seeded `:298`) with a **fixed draw order**. **Every new `rng` draw MUST sit at a fixed point in the tick and be gated behind its `>0` dial guard so that at the identity default NO draw is consumed** (short-circuit `&&` before `rng.NextDouble()`, exactly like `larvalScatter` at `OceanColony.cs:1949`). Each phase's determinism note below is mandatory, not advisory. **One structural exception, called out in A1:** growing the `eff[]` length changes how many draws `MutateEff` consumes per birth — this re-baselines the RNG stream and is handled explicitly there.
- **Make all `.cs` edits while the game is STOPPED, then recompile** (`check_compile_errors`) before pressing Play. Editor domain reload nulls non-serialized fields; editing while running invites NRE spam.
- **Measure via `get_worst_cpu_frames` / `get_worst_gc_frames`, NEVER the fps HUD** (the on-screen fps is a domain-reload NRE trap per the perf-gotchas memo). Perf gates below use the worst-frame tools.
- **`[LIFE]` byte-diff must EXCLUDE the trailing ` | fps ...` token** (it varies every frame). Capture each `[LIFE]` line, cut from ` | fps ` onward, then diff. Same for any line ending in a live fps/frame value.
- **Live-verify only — NO unit tests / pytest.** The economy is boom-bust-sensitive and has no test suite. Every gate is: `check_compile_errors` (clean) → `play_game` → read the relevant `[...]` console log → screenshot → `get_worst_cpu_frames`/`get_worst_gc_frames`. "Ignition" checks require a niche to HOLD over a multi-minute run, not merely appear.
- **Enumeration discipline.** `F_Count` (trait vector) and `SrcCount` (diet-source vector) are the single sources of truth; grow them at the TAIL and keep the `Names.Length == F_Count` boot assert (`TraitSchema.cs:46`) passing.

---

## Current-code grounding (the exemplar map — grepped 2026-07-04)

The crossing **clones the in-code pressure barrier**. The spec cited `~L1279-1303`; **it has moved** — current locations:

| Concept | Current location |
|---|---|
| Barrier field defaults `crushMargin=0.15, crushRate=2, crushHeal=0.4` | `OceanColony.cs:71` |
| `pressTax = 1 + pressPenalty*Max(0, pressure − clamp01(eff[F_Press]))` | `OceanColony.cs:1476` |
| `pressure = clamp01((seaY − c.pos.y)/pressDepth)` | `OceanColony.cs:1475` |
| `pressTax` folded into the burn (both branches) | `OceanColony.cs:1490`, `:1536` |
| crush/decomp → `integrity` drain → heal-in-safe-water | `OceanColony.cs:1571-1577` |
| integrity death → `RecordDeath(c, 2)` (pressure) | `OceanColony.cs:1578` |
| `RecordDeath(Ent c, int cause)` (causes 0–4; per-cause counters) | `OceanColony.cs:1897-1909` (counters declared `:1979`,`:1982`) |
| analytics-side death histogram (`int[5]`, `Clamp(cause,0,4)`) | `ColonyAnalytics.cs:137-143` |
| `Move(Ent c, float dt)` far-field path | `OceanColony.cs:1849` |
| far y-clamp `Mathf.Clamp(pos.y, seaY−320f, seaY−1f)` | `OceanColony.cs:1871` |
| near-avatar surface clamps (`seaY − 1.5f`) | `OceanColony.cs:763`; `ColonyAvatars.cs:228,276` |
| `Reproduce(Ent c)` | `OceanColony.cs:1911-1975` |
| `larvalScatter` field default (0) | `OceanColony.cs:30` (dial list also `AnalyticsScreen.cs:184`) |
| `larvalScatter` vent-scatter branch (the clone target for A7) | `OceanColony.cs:1949-1962` |
| Baldwin assimilation block (`AssimSlot` ×3, `_dietPull`) | `OceanColony.cs:1920-1939` |
| `AssimSlot(ce,j,qj,baseMag,assimRate)` | `OceanColony.cs:925` |
| `MutateEff` (one `Rand(effMut)` **per slot** — determinism-critical) | `OceanColony.cs:915-921` |
| `Src` enum `{Photo,Chemo,Snow,DeepMicrobe,Hunt,Bacteria}` + `SrcCount=6` | `OceanColony.cs:270-271` |
| `SrcToTrophyTrait` (6 entries) | `OceanColony.cs:277` |
| `inSrc` per-source intake credit sites | `OceanColony.cs:1363,1389,1408,1420,1441` |
| `TraitSchema`: `F_Count=15`, `F_Immune=14`, `Names[15]`, assert | `TraitSchema.cs:9,12-15,44-48` |
| `InvestSum` (loops `i<F_Count` → auto-covers appended traits) | `TraitSchema.cs:33-42` |
| `nicheCapFrac = {0.60,0.12,0.30}` (per-guild caps); `densityBrake` | `OceanColony.cs:67-68` |
| near-body `Swimmer` (`waterVel`, drag list, anisotropic thrust) | `SwimmerBuilder.cs:10-60` |
| `SwimmerBuilder.Develop` / `BuildPart` (`useGravity=false`, `detectCollisions=false`) | `SwimmerBuilder.cs:83,93,111,113` |
| near avatar wrapper `SwimmerAvatar` (`WaterVel` setter) | `ColonyAvatars.cs:37,73` |

**Auto-covered by the `F_Count` symbolic loops** (no edit needed when F_Count grows): `InvestSum` (`TraitSchema.cs:36`), `MutateEff` (loops `src.Length`, `:919`), the genome-vector length `GenoVecLen = 18 + F_Count + 1` (`OceanColony.cs:182`) and its build loop (`:905`), `StarterEff`/`VentFounderEff`/`DetrFounderEff` (`new float[F_Count]`, `:536-538`), the `effPool` length guard (`:829`), and the analytics `avgEff` buffers (`ColonyAnalytics.cs:204,213,305,317,477`). **Hand-written sites that must be touched** are named per phase.

---

## Phase A1 — Animal land-traits scaffold (`F_Count` 15→18)

**Goal.** Tail-append three heritable crossing traits — `F_Air=15`, `F_Desicc=16`, `F_Limb=17` — to the trait vector, growing `F_Count` 15→18 and `Names[]` to 18, keeping the boot assert. All three are discretionary (taxed by `InvestSum`, none is a trophy base). Read by nothing yet → behaviorally inert.

**Files:**
- `Assets/ProceduralWorld/Scripts/Life/TraitSchema.cs` — the const line (`:7-9`), `Names[]` (`:12-15`).

**Interfaces:**
- **Consumes:** `TraitSchema.F_Count` (`:9`), `Names[]` (`:12`), the static assert (`:44-48`), `InvestSum`'s `i<F_Count` loop (`:36`).
- **Produces:** `F_Air=15`, `F_Desicc=16`, `F_Limb=17`, `F_Count=18` — new trait slots present in every `eff[]`, evolvable (drift via `MutateEff`), taxed by `InvestSum` automatically, read by nothing until A2+.

**Steps:**
1. **Baseline capture.** Stopped→Play ~30 s; capture 2–3 `[LIFE]` (fps token stripped), `[TROPHY]`, `[SPECIES]` lines and the current boot `D`-count to a scratch file. Record `get_worst_cpu_frames`/`get_worst_gc_frames`. This is the pre-A1 reference. Note it will be **superseded** at step 5 (see determinism note).
2. **Grow the const.** In `TraitSchema.cs:7-9` append `F_Air=15, F_Desicc=16, F_Limb=17, F_Count=18`:
   ```csharp
   public const int F_Met=0, F_Feed=1, F_Loco=2, F_Crack=3, F_Detox=4, F_Press=5, F_Sense=6,
                    F_Photo=7, F_Chemo=8, F_Baro=9, F_Smell=10, F_Lateral=11, F_Electro=12,
                    F_Detritus=13, F_Immune=14, F_Air=15, F_Desicc=16, F_Limb=17, F_Count=18;
   ```
3. **Append three names.** In `Names[]` (`:12-15`) add `"air-breathing","desiccation","limbs"` (order matches the indices; keeps `Names.Length == F_Count`).
4. **Compile.** `check_compile_errors` clean. The static ctor assert (`:46`) now checks 18==18. (Sanity: temporarily make `Names` 17 or 19 entries → confirm it throws at boot → revert. This is the miscount guardrail the plan relies on.)
5. **Run + re-baseline.** Play ~60 s. Confirm: no NRE, `D`-count in the same band as the pre-A1 reference, `[TROPHY]` mix unchanged in character, `get_worst_*` unchanged (three extra floats per `eff[]`; no new per-tick work). **This run is the NEW determinism reference for A2–A8.**

**Determinism note (mandatory — A1 re-baselines the RNG stream).** `MutateEff` draws one `Rand(effMut)` **per eff slot** (`OceanColony.cs:919`, loop over `src.Length`). Growing `eff[]` 15→18 therefore consumes **3 additional `rng` draws per birth**, which shifts the global draw order from the first birth onward. This is **not** bit-identical to pre-A1 and cannot be — it is the same unavoidable re-baseline every prior trait addition incurred (e.g. when `F_Immune=14` was added). A1 is **behaviorally** byte-neutral (new slots default-drift from 0, read by nothing, no economic effect) but **not** stream-identical. Because the traits are tail-appended, `MutateEff`'s draws for slots 0–14 are unchanged and only 3 draws are appended (a clean suffix inside each `MutateEff` call). **Action:** treat step 5's run as the new exact-diff reference; A2–A8's dials are all gain-guarded and add **zero** draws at default, so they ARE stream-identical against the A1 reference.

**Verify (live).** `check_compile_errors` clean → boot assert passes (18==18) and throws on a deliberate miscount → Play ~60 s → `[LIFE]`(fps-stripped)/`[TROPHY]`/`[SPECIES]` show `D`/`R`/census in the same regime as the A1 reference → screenshot the running sim → `get_worst_cpu_frames`/`get_worst_gc_frames` show no regression. Commit: `A1: append F_Air/F_Desicc/F_Limb crossing traits (F_Count 15→18), read by nothing (behaviorally inert; RNG stream re-baselined)`.

---

## Phase A2 — Desiccation + asphyxiation barrier (cloned from the pressure barrier)

**Goal.** Add the animal twin of the pressure barrier against the exposure field: an `asphyxTax` folded into the burn beside `pressTax` (gill-only bodies burn out in air), and a `dryDamage` that drains `integrity` (heals in water) exactly like `crush`, killing via **new `RecordDeath` cause 5 = desiccation**. Both gains default 0 → exact byte-neutral.

**Files:**
- `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — new dials `airPenalty=0`, `dryRate=0`, `desiccMargin` beside `crushMargin` (`:71`); the `asphyxTax` compute beside `pressTax` (`:1476`) + fold into the burn (`:1490`,`:1536`); the `dryDamage` block beside crush (`:1571-1578`); `RecordDeath` cause-5 branch (`:1897`) + `desiccDiedSince`/`desiccDiedTotal` counters (`:1979`,`:1982`).
- `Assets/ProceduralWorld/Scripts/Life/ColonyAnalytics.cs` — grow the death histogram `int[5]→int[6]` and `Clamp(cause,0,4)→Clamp(cause,0,5)` (`:136,141-142`).

**Interfaces:**
- **Consumes:** `PlanktonField.ExposureAt(float x,float z)` (P7.5); `c.eff[F_Air]`, `c.eff[F_Desicc]` (A1); `c.integrity`, the burn expression (`:1536`), `RecordDeath` (`:1897`), `crushMargin`/`crushRate`/`crushHeal` as the shape to mirror.
- **Produces:** `float asphyxTax` (multiplicative burn factor, =1 at `airPenalty=0`); `dryDamage`→`integrity` drain with heal-in-water; `RecordDeath` cause **5 = desiccation** (counters + analytics bucket); dials `airPenalty`, `dryRate`, `desiccMargin`.

**Steps:**
1. **Baseline.** Play ~60 s; capture `[LIFE]`(fps-stripped) + the death-cause counts. Confirm `ExposureAt` returns 0 everywhere (P7.5 default) so every exposed term is 0.
2. **Add dials (stopped).** Beside `crushMargin` (`OceanColony.cs:71`): `public float airPenalty = 0f, dryRate = 0f, desiccMargin = 0.15f;` (mirror `crushMargin`'s default; `desiccMargin` is inert while `dryRate=0`).
3. **Asphyx tax beside pressTax** (`:1476`). Compute `float exp = plankton.ExposureAt(c.pos.x, c.pos.z);` once, then `float asphyxTax = 1f + airPenalty * exp * (1f - Mathf.Clamp01(c.eff[F_Air]));`. Fold it into **both** burn branches multiplicatively (`:1490` and `:1536`), exactly where `pressTax` appears: `... * pressTax * asphyxTax * carnCost ...`. At `airPenalty=0` → `asphyxTax=1` → byte-identical.
4. **Desiccation damage beside crush** (`:1571-1577`). After the crush/decomp block, add: `float dryDamage = dryRate > 0f ? Mathf.Max(0f, exp * (1f - Mathf.Clamp01(c.eff[F_Desicc])) - desiccMargin) : 0f;` and drain integrity when `dryDamage>0` (`c.integrity -= crushRate * dryDamage * cDt;` — reuse `crushRate` as the shared drain rate, or add `dryDrainRate` if you want an independent knob; reuse keeps the clone faithful). Integrity already heals in the `else if (c.integrity < 1f)` arm (`:1577`) — a body back in water (`exp→0`) heals automatically, no new code. **Order:** compute `dryDamage` so it ADDS to the existing `damage` OR drains in the same guarded branch; either way the `integrity<=0 → RecordDeath` check at `:1578` must attribute an exposure death to cause 5, not 2. Cleanest: keep crush's cause-2 death, and add a **separate** guarded check `if (dryDamage>0f && c.integrity<=0f) { ...; RecordDeath(c,5); ... continue; }` immediately after the crush death check, so a body dying purely of dryness is cause 5. (Document the tie: if both crush and dry are lethal same tick, cause 2 wins by evaluation order — acceptable.)
5. **RecordDeath cause 5** (`:1897`). Add the branch `else if (cause == 5) { desiccDiedSince++; desiccDiedTotal++; }` (declare the two counters at `:1979`/`:1982` beside `crushDiedSince`/`crushDiedTotal`); leave the `else starvedTotal++` fallthrough for cause 0.
6. **Analytics histogram** (`ColonyAnalytics.cs:136,141-142`). Grow the per-bucket cause array `new int[5]→new int[6]` and the clamp `Mathf.Clamp(cause, 0, 4)→Mathf.Clamp(cause, 0, 5)`. (Without this, cause 5 silently folds into bucket 4/lysis.)
7. **Compile + inert check.** `check_compile_errors` clean → Play ~60 s → `[LIFE]`(fps-stripped) + death counts **byte-identical** to step 1 (all exposed terms multiply by `exp=0` or gate on `dryRate=0`). `get_worst_*` unchanged.
8. **Ramp check (hardness dial).** With P7.5 producing a real non-zero `exp` on the shelf, ramp `airPenalty` (then separately `dryRate`) to a small value; confirm a high-`F_Air`/`F_Desicc` body survives an exposed cell while a gill-only/soft body strands and dies with a rising **cause-5** count in the death histogram. Revert both to 0 before committing downstream.

**Determinism note.** No new `rng` draw. `asphyxTax`/`dryDamage`/heal are pure arithmetic; `RecordDeath` and the histogram are observational. Draw order is preserved exactly at default AND when ramped. Byte-neutral is exact (not merely behavioral) here.

**Verify (live).** Compile clean → Play → at defaults `[LIFE]`/death-counts byte-identical + screenshot → ramp `airPenalty`/`dryRate` on the shelf and read the `[LIFE]` death-cause line: high-trait survives an exposed cell, low-trait strands + dies **cause 5** → `get_worst_*` no regression. Commit inert first, then note the ramp result separately.

---

## Phase A3 — Land-graze intake (the reward, `F_Limb`-gated, on plant ORGANISMS)

**Goal.** Let a grounded animal eat land vegetation, gated behind the hardest trait. `landMobility = clamp01(F_Limb)` scales land-graze intake (and, in A5, land crawl speed) so the reward is locked behind `F_Limb`. **Land food is plant organisms** read through the plant-plan **P3 adapter** (`PlantDensityAt`/`PlantDeplete`) at emerged cells — NOT plankton `DensityAt`. Realized diet stays photo-base (D1) → maps to `F_Photo`, so `TrophyOf`'s 3-way argmax and the guild census are untouched.

**Files:**
- `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — a land-graze branch in the feed pass (beside the existing microbivory graze, `:1333-1367`), reading `PlantDensityAt` gated on `ExposureAt(...)>0` and scaled by `landMobility`; dial `landGrazeGain=0`.

**Interfaces:**
- **Consumes:** `PlantDensityAt(x,z,band)` / `PlantDeplete(x,z,band,amount)` (plant P3, `plans/2026-06-26-plant-organism-model.md:604,650`); `PlanktonField.ExposureAt` (P7.5); `c.eff[F_Limb]` (A1); the existing graze/Holling intake shape (`:1333-1367`) and its `inSrc[Src.Photo]` credit (`:1363`).
- **Produces:** `landMobility = clamp01(F_Limb)`; land-graze intake credited to the photo base (`inSrc[Src.Photo]` for now; A6 splits out `Src.Shore`); `PlantDeplete` debit so land plants self-limit; dial `landGrazeGain`.

**Steps:**
1. **Baseline.** Play ~60 s; capture `[LIFE]`(fps-stripped)/`[TROPHY]`. With `landGrazeGain=0` and/or no emerged plants, land food is 0.
2. **Add dial (stopped).** `public float landGrazeGain = 0f;` beside the graze knobs (`:32-38`).
3. **Land-graze branch** in the feed pass (near `:1333`). Guard hard: `if (landGrazeGain > 0f) { float exp = plankton.ExposureAt(c.pos.x,c.pos.z); if (exp > 0f) { float landMob = Mathf.Clamp01(c.eff[F_Limb]); float pDens = PlantDensityAt(c.pos.x,c.pos.z,0); float intake = landGrazeGain * landMob * (Holling on pDens) * cDt; c.energy += assimGraze*grazeRate*intake; c.inSrc[(int)Src.Photo] += ...; PlantDeplete(c.pos.x,c.pos.z,0, intake); } }`. Reuse the existing `grazeMaxIngest`/`grazeHalfSat`/`grazeDeplete` functional-response shape so land grazing shares the same 1/N-safe depletion (no lone-grazer runaway). `landMob=0` (finless) → intake 0 → dead weight on land.
4. **Compile + inert.** `check_compile_errors` clean → Play ~60 s → byte-identical `[LIFE]`/`[TROPHY]` at `landGrazeGain=0` (branch guarded off; no `ExposureAt`/`PlantDensityAt` call).
5. **Ramp check (needs plant P2→P3→P8 live).** With emerged plants present, ramp `landGrazeGain`: a grounded high-`F_Limb` body gains energy on an emerged cell; a finless body cannot; the diet-mix fractions still sum ~1 (`SrcCount` census); `PlantDeplete` visibly draws land biomass down. Revert to 0 before committing downstream.

**Determinism note.** No new `rng` draw (intake/depletion are arithmetic; the graze branch adds no roll). Byte-neutral exact at default. `PlantDensityAt`/`PlantDeplete` are deterministic reads on the plant registry.

**Verify (live).** Compile clean → Play → at default byte-identical `[LIFE]`/`[TROPHY]` + screenshot → (with plants live) ramp `landGrazeGain`, read `[TROPHY]`/`[LIFE]`: grounded high-`F_Limb` eats, finless can't, mix sums ~1 → `get_worst_*` no regression. Commit inert first.

---

## Phase A4 — Lift the surface clamps (substrate-aware land Ents)

**Goal.** Let a far-tier Ent sit ON the substrate above the waterline instead of being pinned below `seaY−1`. On an emerged/shelf cell a land Ent's y clamps to the terrain (`SeabedY`/`HeightAt`) rather than `seaY−1f`; a no-limb drifter strands at the waterline; no terrain tunneling. Data-tier only (no GameObject).

**Files:**
- `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — the `Move` far-clamp (`:1871`); optionally the near-avatar clamps (`:763`; `ColonyAvatars.cs:228,276`) so a grounded near body isn't yanked under the surface (A5 owns the near physics; A4 just stops the clamp from fighting it).

**Interfaces:**
- **Consumes:** `PlanktonField.ExposureAt`/`IsShelf`/`SeabedY` (P7.5); `c.eff[F_Limb]`, `c.pos`; the far clamp `Mathf.Clamp(pos.y, seaY−320f, seaY−1f)` (`:1871`).
- **Produces:** a substrate-aware upper clamp — on an emerged cell (`ExposureAt>0 && F_Limb>limbFloor`) the ceiling becomes `SeabedY(cell)` (terrain top) instead of `seaY−1f`; elsewhere unchanged. Dial `landClampGain`/`limbFloor` gate.

**Steps:**
1. **Baseline.** Play ~60 s; capture `[LIFE]`; confirm all Ents stay below `seaY−1` (no emerged cells at `ExposureAt=0`).
2. **Substrate-aware clamp (stopped).** Replace the hard upper bound at `:1871`. Guard so default is identical: `float upper = seaY - 1f; if (landClampGain > 0f) { int cell = plankton.CellOf(c.pos.x,c.pos.z); if (plankton.ExposureAt(cell) > landThreshold && Mathf.Clamp01(c.eff[F_Limb]) > limbFloor) upper = plankton.SeabedY(cell); } c.pos.y = Mathf.Clamp(c.pos.y, seaY - 320f, upper);`. Add dials `landClampGain=0`, `landThreshold=0.8f`, `limbFloor=0.3f`. At `landClampGain=0` → `upper = seaY−1f` → byte-identical.
3. **Compile + inert.** Clean → Play ~60 s → byte-identical `[LIFE]` at default (the guarded branch never runs; no `ExposureAt`/`SeabedY` call, no `CellOf`).
4. **Ramp check (needs P7.5 exposure live).** Ramp `landClampGain`: an Ent with high `F_Limb` on an emerged cell rises to and holds at `SeabedY` (sits on land); a low-`F_Limb` drifter stays clamped at `seaY−1f` (strands at the waterline); no Ent penetrates below `SeabedY` (no tunneling — add a lower guard `Mathf.Max(seaY−320f, SeabedY(cell))` for emerged cells if needed). Revert to 0 before downstream.

**Determinism note.** No new `rng` draw (clamp is arithmetic). Byte-neutral exact at default; near-field clamp edits (A4 optional) are render/embodiment-tier and outside the deterministic data-tick stream.

**Verify (live).** Compile clean → Play → at default byte-identical `[LIFE]` + screenshot → ramp `landClampGain`: high-`F_Limb` sits on the shelf top, no-limb strands at the waterline, no tunneling (inspect side-view / `SeabedY` vs `pos.y`) → `get_worst_*` no regression. Commit inert first.

---

## Phase A5 — Near-field land-crawling embodiment (EXTEND, don't fork)

**Goal.** When a near-field body is grounded (from exposure + terrain height), turn gravity + collision on, kill `waterVel`, swap hydro drag for ground friction so the **same undulatory hinge wave crawls** (serpentine/salamander = the same anisotropic-reaction physics on a solid). `gait amp *= landMobility`. Extend `Swimmer`/`SwimmerBuilder` — do not create a parallel land body. Perf gate: no collider-churn GC spike.

**Files:**
- `Assets/ProceduralWorld/Scripts/Life/SwimmerBuilder.cs` — a `grounded` flag on `Swimmer` (`:10-21`); in `Step` (`:25-45`) branch drag to a ground-friction model when grounded; `rb.useGravity`/`detectCollisions` toggled (`:111,113`) via lazy-added pooled colliders.
- `Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs` — set/clear `grounded` on the `SwimmerAvatar` from the host's exposure/terrain read (`:73,228,273`).
- `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — pass the grounded signal to `c.body` beside the existing `WaterVel` sync (`:760`).

**Interfaces:**
- **Consumes:** `Swimmer` (drag list `:15`, `waterVel` `:20`, `Step` `:25`, anisotropic drag `:36-44`); `SwimmerBuilder.Develop`/`BuildPart` (`:83,93`, `useGravity=false`/`detectCollisions=false` `:111,113`); `PlanktonField.ExposureAt`/`SeabedY`; `landMobility` (A3).
- **Produces:** a `grounded` mode: `rb.useGravity=true` + pooled ground colliders on, `waterVel=0`, ground-friction drag, gait amplitude scaled by `landMobility`; a walking near-body that crawls (doesn't launch), while far Ents stay pure records.

**Steps:**
0. **Reconnaissance (the ONE fork risk).** The design says "extend `Swimmer`/`SwimmerBuilder`", but the live near-body may route through `SteerableEbtBody` (the EBT substrate — `c.body.WorkDone` at `OceanColony.cs:1497`, `c.body.WaterVel` at `:760`) rather than the older articulated `Swimmer`. **Before editing, confirm which class the active `IAvatarFactory` builds** (`ColonyAvatars.cs:37,91`) and extend whichever is live. Do NOT fork a second body type; add the grounded branch to the active near-body path. Record the finding in the commit message.
1. **Baseline perf.** Play ~60 s in the near/smallWorld regime; `get_worst_gc_frames`/`get_worst_cpu_frames` — this is the collider-churn reference.
2. **`grounded` flag (stopped).** Add `public bool grounded;` to `Swimmer` (`:20` area). In `Step` (`:36-44`), when `grounded`: set the drag relative to still ground (`waterVel` already 0), and replace the anisotropic hydro drag with a ground-friction term (high along-normal damping + Coulomb-style tangential friction) so the hinge wave still produces net forward crawl (the anisotropy that made thrust in water makes traction on land). Scale `a.amp` by `landMobility` in the act loop (`:33`).
3. **Gravity + colliders.** Add a method that, on transition to grounded, sets `rb.useGravity=true` and `rb.detectCollisions=true` and lazily attaches **pooled** colliders (reuse a shared pool; do NOT `AddComponent`/`Destroy` per frame — that is the GC-spike trap the perf gate guards). On transition back to water, restore `useGravity=false`/`detectCollisions=false` and return colliders to the pool.
4. **Wire the signal.** In `ColonyAvatars` (`:228,273`) and the host sync (`OceanColony.cs:760`), compute grounded = `ExposureAt(pos) > landThreshold && pos.y ≈ SeabedY` and push it to `a`/`c.body`.
5. **Compile + inert.** Clean → Play ~60 s. With no emerged cells (`ExposureAt=0`) grounded is never set → the water path is unchanged → `get_worst_*` matches the baseline (no new colliders instantiated).
6. **Ramp check.** With a grounded avatar on the shelf: it crawls along the substrate, does NOT launch off the map (the `maxLinearVelocity=8` cap at `:112` still bounds it), and far Ents stay records (no GameObjects for the data tier). `get_worst_gc_frames`: no collider-churn spike (pooled).

**Determinism note.** The near-field embodiment is **rate-decoupled from the deterministic data tick** (per the physical-substrate design) — it draws no `rng` from the colony stream. A5 adds no data-tier draw; determinism is untouched. Perf, not determinism, is A5's risk.

**Verify (live).** Confirm active near-body class (step 0) → compile clean → Play at default: water behavior unchanged + `get_worst_gc_frames` matches baseline (no churn) + screenshot → grounded avatar on the shelf crawls, doesn't launch → far Ents remain pure records. Commit, naming the extended class.

---

## Phase A6 — Baldwin commitment: `Src.Shore` + crossing-trait assimilation

**Goal.** A lineage that lived feeding in the intertidal genetically commits toward air-breathing + limbs. Add `Src.Shore` (**SrcCount 6→7** — see surprise below), one intake-accumulate line at the A3 land-graze site, map `Shore→F_Photo` (trophy stays photo, D1), track per-creature `shoreFrac` (intake fraction earned at `exp>0`), and in `Reproduce` — after the three existing trophy `AssimSlot`s — add `AssimSlot(ce, F_Air, shoreFrac, baseMag, assimRate*crossAssim)` and the same for `F_Limb`. `crossAssim=0` default → exact byte-neutral; hard-ceilinged like `assimRate` (survivors commit; the colony doesn't mass-migrate).

**Files:**
- `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — `Src` enum + `SrcCount` (`:270-271`); `SrcToTrophyTrait` append (`:277`); the A3 land-graze `inSrc[(int)Src.Shore]` credit; `shoreFrac` accumulation on `Ent`; the two new `AssimSlot` calls in the Baldwin block (`:1935-1937`); dial `crossAssim=0`.

**Interfaces:**
- **Consumes:** the Baldwin block (`:1920-1939`), `AssimSlot` (`:925`), `_dietPull` (`:1922`), `c.inSrc`/`SrcCount` census (`:1925,2112,2132`); `c.eff[F_Air]`/`c.eff[F_Limb]` (A1); the A3 land-graze intake site; `PlanktonField.ExposureAt`.
- **Produces:** `Src.Shore=6`, `SrcCount=7`, `SrcToTrophyTrait[6]=F_Photo`; `shoreFrac` per Ent; crossing-trait assimilation `ce[F_Air]/ce[F_Limb] ← shoreFrac·baseMag` scaled by `assimRate*crossAssim`; dial `crossAssim`.

**Steps:**
1. **Baseline.** Play ~60 s; capture `[LIFE]`(fps-stripped)/`[TROPHY]` + the diet-mix line (fractions sum ~1 over `SrcCount`).
2. **Grow the diet-source vector (stopped).** `Src` enum (`:270`): append `Shore = 6`. `SrcCount` (`:271`): `6→7`. `SrcToTrophyTrait` (`:277`): append a 7th entry `F_Photo` (land plants are photo-base). `inSrc` auto-resizes (length check at `:594`); census loops auto-cover (`for k<SrcCount`).
3. **Credit Shore intake.** At the A3 land-graze site, split the credit: when eating at `exp>0`, add `c.inSrc[(int)Src.Shore] += gain;` (instead of, or in addition to, `Src.Photo` — pick one so the mix still sums to intake; simplest: land-graze credits `Src.Shore`, and `Shore→F_Photo` keeps the trophy census identical). Track `shoreFrac`: accumulate shore intake vs total intake per Ent (reuse `inSrc[Shore]/ΣinSrc` at reproduction — no extra per-tick field needed).
4. **Crossing-trait assimilation.** In the Baldwin block, immediately AFTER the three existing `AssimSlot` calls (`:1935-1937`), at the SAME fixed point (inside `if (tot > 1e-4f)`), add:
   ```csharp
   float shoreFrac = _dietPull_or_inSrc_shore_share;   // intake fraction earned at exp>0
   AssimSlot(ce, F_Air,  shoreFrac, baseMag, assimRate * crossAssim);
   AssimSlot(ce, F_Limb, shoreFrac, baseMag, assimRate * crossAssim);
   ```
   Add dial `public float crossAssim = 0f;` (ceiling ~0.25 like `assimRate`). At `crossAssim=0` → `assimRate*0=0` → `AssimSlot` is a no-op (`ce[j] += 0·(target−ce[j])`) → byte-identical.
5. **Compile + inert.** Clean → Play ~60 s → `[LIFE]`/`[TROPHY]`/diet-mix **byte-identical** to step 1 (Shore intake is 0 with no emerged plants; `crossAssim=0` no-ops the new AssimSlots). Mix still sums ~1 with the 7th slot at 0.
6. **Ramp check.** With land plants + `landGrazeGain` live so shore intake > 0, ramp `crossAssim` (0.05): shore-feeding lineages' CHILDREN gain `F_Air`/`F_Limb` over generations; the colony does NOT mass-commit (bounded by `shoreFrac` and the ceiling). Revert to 0 before downstream.

**Determinism note (mandatory).** A6 adds **no new `rng` draw**. `AssimSlot` is deterministic arithmetic; the two new calls sit at a FIXED point (right after the existing three, before the `if (tot>1e-4f)` block closes), so `MutateEff`'s and `carnivoryMut`'s draws — already consumed earlier in `Reproduce` (`:1917,1940`) — keep their exact positions. Growing `SrcCount` 6→7 only resizes the observational `inSrc`/census arrays (no draw). Draw order is preserved exactly at default AND when `crossAssim` ramps. Byte-neutral is exact.

**Verify (live).** Compile clean → Play → at default byte-identical `[LIFE]`/`[TROPHY]`/diet-mix (mix sums ~1) + screenshot → ramp `crossAssim` with shore intake live: read `[TROPHY]`/species eff means — shore lineages' children gain `F_Air`/`F_Limb`, no mass-commit → `get_worst_*` no regression. Commit inert first.

---

## Phase A7 — Margin scatter (the jump trigger)

**Goal.** Retarget the vent `larvalScatter` engine, byte-for-byte, from a random vent column to the **shore margin**: a `marginScatter` branch in `Reproduce` scatters a fraction of offspring to a nearby `IsShelf`/intertidal cell (dest `y = SeabedY`/seabed) through the SAME distance-cost gate (`scatterE > 0.5`). Most pioneers die on the margin (no land food, or exposure kills them) — the scatter cost is what keeps it hard. `marginScatter=0` default → exact byte-neutral (no draw consumed).

**Files:**
- `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — `marginScatter` field (`:30`, beside `larvalScatter`); a scatter branch in `Reproduce` (`:1949-1962` is the clone template); optionally list it in `AnalyticsScreen.cs:184`.

**Interfaces:**
- **Consumes:** the `larvalScatter` branch (`:1949-1962`) as the exact template; `rng` (`:245`), `disperseCostPerM` (`:25`), `scatterE>0.5` gate; `PlanktonField.IsShelf`/`SeabedY` (P7.5) to sample a shelf/intertidal landing cell; `Add(child, ...)` (the reproduction sink); `food.Vents` pattern → replaced by a shelf-cell pick.
- **Produces:** `marginScatter` dial; a shore-margin scatter branch that places larvae on `IsShelf` cells at `SeabedY`; the emergent "jump" attempt rate.

**Steps:**
1. **Baseline.** Play ~120 s; capture `[LIFE]`(fps-stripped)/`[BIRTHS]`/`D`-count. Confirm no land population (no emerged plants and/or `marginScatter=0`).
2. **Add dial (stopped).** `public float marginScatter = 0f;` beside `larvalScatter` (`:30`).
3. **Scatter branch — FIRST in the if/else chain, guarded to preserve draw order.** In `Reproduce`, place the margin branch BEFORE the existing `larvalScatter` branch (`:1949`), guarded so at default it short-circuits WITHOUT drawing `rng`:
   ```csharp
   if (marginScatter > 0f && rng.NextDouble() < marginScatter && plankton.HasShelfCell())
   {
       int cell = plankton.RandomShelfCell(rng);          // uniform pick over IsShelf cells (one rng draw)
       Vector2 cc = plankton.CellCenter(cell);
       float sy = plankton.SeabedY(cell);                 // land/intertidal substrate top
       float scatterE = c.energy - Vector3.Distance(c.pos, new Vector3(cc.x, sy, cc.y)) * disperseCostPerM;
       if (scatterE > 0.5f) Add(child, new Vector3(cc.x + Rand(12f), sy, cc.y + Rand(12f)), scatterE, false, ce, c.gen + 1, cv, c.plan);
       // else: the pioneer starved crossing to the margin (the scatter cost)
   }
   else if (nvCount > 0 && larvalScatter > 0f && rng.NextDouble() < larvalScatter) { /* existing vent scatter, unchanged */ }
   else if (...) { /* existing disperse, unchanged */ }
   else Add(...);   // existing local birth
   ```
   The `marginScatter > 0f &&` short-circuit means at default=0 the `rng.NextDouble()` is **never evaluated**, so the existing `larvalScatter`/disperse/local chain runs with byte-identical draws. (`HasShelfCell`/`RandomShelfCell` are thin P7.5 helpers over `IsShelf`; if absent, iterate the shelf list built in P7.5.)
4. **Compile + inert.** Clean → Play ~120 s → `[LIFE]`/`[BIRTHS]`/`D`-count **byte-identical** to step 1 (the margin branch draws no `rng` and adds no birth at `marginScatter=0`).
5. **Ramp check (the headline).** With plants live on the shelf (P8) and `airPenalty`/`dryRate` set to the intended hardness and `crossAssim` live: ramp `marginScatter` from ~0.01. Expected over a multi-minute run: a self-sustaining land population **emerges unscripted** — most scattered larvae die (scatter cost + exposure), a jitter-lucky pre-adapted seed-carrier passes the conjunction (limbs to sit + air/desicc sub-lethal + land food + `landMobility` to harvest), eats, breeds, and its high-`shoreFrac` children assimilate onto land (A6). No `[BIRTHS]` runaway. Revert to 0 (or hold at the calibrated ~0.01) per the ramp plan.

**Determinism note (mandatory — A7 is the top determinism risk).** The single new `rng` draw (`rng.NextDouble() < marginScatter`) is **gated behind `marginScatter > 0f &&`** so at the identity default it is never consumed → the existing draw order is byte-identical. The landing-cell pick (`RandomShelfCell(rng)`) and `Rand(12f)` jitter draws occur ONLY when the branch is taken (dial > 0 and roll hits), so they are absent at default. When `marginScatter` ramps, the margin roll is drawn at a FIXED insertion point — first in the chain, immediately before the `larvalScatter` roll — which shifts the stream from that birth onward (expected: this IS the ramp; document it, and re-baseline after committing the ramp). Do NOT place an ungated `rng.NextDouble()` anywhere in this branch.

**Verify (live).** Compile clean → Play → at default `[LIFE]`/`[BIRTHS]`/`D`-count byte-identical + screenshot → ramp `marginScatter`~0.01 (with plants + hardness + crossAssim live): a land population appears AND HOLDS over multi-minute run, `[BIRTHS]` bounded (no spike) → `get_worst_*` no regression. Commit inert first, then the ramp as a separate small commit.

---

## Phase A8 — Land carrying cap + far land-sensing + telemetry

**Goal.** Bound the land population by its own carrying-cap share, make far land Ents climb the land-plant gradient, and expose a `[LAND]` telemetry line — all byte-neutral. Land gets a 4th `nicheCapFrac` share, but the density brake stays ON; the cap keys on the **realized role** (feeding at `exp>0`), not the trait (per the guild-overloads rule).

**Files:**
- `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — `nicheCapFrac` 3→4 entries (`:67`); the density-brake dispatch (keyed on realized land role); `Move`'s far-tier target so a land Ent climbs `PlantDensityAt` instead of the plankton gradient (`:1857-1864`); a `[LAND]` log line on the 8 s census.

**Interfaces:**
- **Consumes:** `nicheCapFrac` (`:67`), `densityBrake` (`:68`), the per-guild brake path; `Move` far-target (`:1857-1864`); `PlantDensityAt` (plant P3); `PlanktonField.ExposureAt`; the 8 s census/`Log()` timer.
- **Produces:** `nicheCapFrac[3]` = land share; a land-role density brake (realized: `exp>0` feeders counted against the land cap); far land Ents that climb the land-plant gradient; a `[LAND]` census line (pop, mean `F_Air`/`F_Desicc`/`F_Limb`, cause-5 deaths). Dial `landCapGain`/`landSenseGain` gates.

**Steps:**
1. **Baseline.** Play ~120 s; capture `[LIFE]`/`[TROPHY]`/`[SPECIES]`.
2. **4th cap share (stopped).** Grow `nicheCapFrac` to 4 entries (e.g. `{0.60,0.12,0.30,0f}` — the land share defaults 0 so the brake budget is unchanged → byte-neutral). Route land-role feeders (`exp>0`, realized) to index 3 in the brake, gated by `landCapGain=0` (at 0, land Ents fall back to their photo-guild cap exactly as today).
3. **Far land-sensing.** In `Move` (`:1857-1864`), when an Ent is on/over an emerged cell (`ExposureAt>landThreshold`) and `landSenseGain>0`, set its target from the land-plant gradient (`PlantDensityAt` climb) with `ty = SeabedY` instead of `seaY − photicTarget`. Guarded so `landSenseGain=0` → the existing plankton-gradient path runs unchanged.
4. **`[LAND]` telemetry.** On the 8 s census, emit `[LAND] pop {n} | air {mean} desicc {mean} limb {mean} | cause5 {desiccDiedSince}` (observation-only). No selection reads it.
5. **Compile + inert.** Clean → Play ~120 s → `[LIFE]`/`[TROPHY]`/`[SPECIES]` byte-identical at all gains 0 (4th cap share=0, `landSenseGain=0`); `[LAND]` prints pop 0. `get_worst_*` unchanged.
6. **Ramp check.** With a land population live (A7 ramped): give the land share a nonzero fraction and confirm the land pop is **bounded by its cap** (doesn't run to `maxCount`); ramp `landSenseGain` and confirm far land Ents climb the land-plant gradient (aggregate toward productive emerged cells); `[LAND]` tracks the crossing. Revert gains per the ramp plan.

**Determinism note.** No new `rng` draw (cap arithmetic, gradient target, and `[LAND]` logging are deterministic/observational). Byte-neutral exact at default; the far-target change is a deterministic vector computation inside `Move`, drawing no `rng`.

**Verify (live).** Compile clean → Play → at default byte-identical `[LIFE]`/`[TROPHY]`/`[SPECIES]`, `[LAND]` pop 0 + screenshot → ramp the land cap + `landSenseGain` with a land pop live: pop bounded by its cap, far land Ents climb the land gradient, `[LAND]` sensible → `get_worst_*` no regression. Commit inert first.

---

## Open questions (owner decisions — forwarded from the spec, D0–D7)

- **D1 — Land trophy (RESOLVED as recommended).** Reuse the existing `F_Photo` trophy for land grazers (they eat photo-base plant organisms) — **no new trophy axis**, so `TrophyOf`'s 3-way argmax and the guild census/caps are untouched (no boom-bust risk). The land commitment rides on `F_Air`+`F_Limb`, not a new trophy trait. This plan is built on D1=reuse.
- **D2 — Crossing-trait count (RESOLVED = three).** `F_Air` + `F_Desicc` + `F_Limb` (F_Count 18) — most faithful + hardest (three independently lethal/gating axes must rise together). This plan implements three (A1). If the owner later prefers the simpler collapse (desiccation into `F_Air`, F_Count 17), A2's `dryDamage` folds into the asphyx term and A6 drops the `F_Desicc` AssimSlot.
- **D3 — Ignition safety (OPEN).** Strictly scatter-only arrival (hardest, most faithful — this plan's default) vs. a **removable seeded-founder testability scaffold** (a few pre-adapted coastal founders to confirm the survival filter + reward loop independent of the scatter lottery, deleted once the emergent path is confirmed). Recommend building the scaffold as a `#if`-gated / dial-gated helper so A2–A6 can be verified before A7's scatter is ramped, then removed. **Owner decision needed before A7 ramp.**
- **D4 — Ground collider (OPEN, rec = shared plane first).** A5 uses a single shared ground-plane collider first (cheap) rather than streamed per-chunk terrain colliders (accurate slopes, more CPU). Revisit only if crawl behavior demands real slope contact.
- **D5 — Crossing sites (OPEN).** Tide **cradles** only (cheap, legible "watch-this-spot" — A7 samples a small set of intertidal cells) vs. the whole continuous shelf crossable (more organic — A7 samples any `IsShelf` cell). This plan's A7 samples any `IsShelf` cell (D5=whole-shelf); narrowing to cradles is a one-line change in `RandomShelfCell`. **Owner decision affects A7's landing-cell picker.**

(D0 scope and D6 naming / D7 plant-side assert are plant-plan concerns, not animal-crossing; D0 is settled by the Prerequisites section — the minimal triad + P8 is the dependency.)

---

## Execution handoff

- **Subagent-driven-development** (`superpowers:subagent-driven-development`) fits A1, A2, A6, A7 — each is a self-contained, byte-neutral, independently-verifiable change with a clear live-verify gate; dispatch one subagent per phase with the exact `file:line` anchors above, and have the controller verify the live gate + determinism note before accepting.
- **Inline** is safer for A5 (embodiment — the fork-risk reconnaissance in step 0 needs a human-in-the-loop confirm of the active near-body class) and for any step whose ramp check depends on **plant P2→P3→P8 being live** (A3 reward, A7 headline, A8 cap) — those cannot be verified until the cross-plan prerequisites land, so gate them behind a prerequisite check rather than dispatching blind.
- **Ordering.** A1 first (no prereq). Then P7.5 (plant plan) must land before A2/A4. A3/A6/A7/A8 ramp-verification additionally needs plant P2→P3→P8. Land each phase **inert + committed** first; ramp as a separate small commit with its own live gate. Never mega-commit (the economy is boom-bust-sensitive).
- **Determinism gate on every merge.** After any phase that could touch the `rng` stream (A1 re-baseline; A7 when ramped), re-establish the `D`-count reference and confirm A2–A6/A8 remain exact-diff against it. The controller — not a diff-scoped reviewer — owns catching a systemic determinism or whole-frame-perf regression.
