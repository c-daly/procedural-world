# Area 4 — World / Coastal / Hunting (sequencing + perf backlog)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans. Each task below is **one small, individually-verifiable commit** (compile → play → read logs/panel → commit). NO mega-commits.

**What this plan is.** Area 4 is mostly a **sequencer**, not a rewrite. Two full, self-contained Phase-1 plans already exist and are good — this plan does **not** rewrite them; it (a) orders them, (b) records their hard dependencies on the Foundations (Area 0) and Data-tier (Area 1) work that lands first, (c) flags the one real overlap to merge (the `BuildHaze`/near-`center` build-and-drive seam in `OceanColony`, touched by *both* plans), and (d) adds the **terrain-streaming perf** backlog item (`docs/ideas.md`) as a concrete, separately-committable task sequence — it is the actual fix for the explore-fps decay and is independent of the ecology.

The three workstreams in Area 4:

- **W-A — Coastal / benthic niche (Phase 1).** Existing plan: `docs/superpowers/plans/2026-06-22-coastal-transition-phase1-benthic-niche.md` (3 tasks). Spec: `2026-06-22-zone-barrier-breaching-design.md` Part II.A/B.
- **W-B — Near-field embodied hunting (Phase 1).** Existing plan: `docs/superpowers/plans/2026-06-22-near-field-hunting-phase1.md` (3 tasks). Spec: `2026-06-22-near-field-hunting-design.md`.
- **W-C — Terrain-streaming perf.** Backlog: `docs/ideas.md` ("Terrain streaming perf — the real fps cost"). Off-thread collision-mesh bake. New here.

## Global Constraints (apply to every task)

- **NO git attribution trailers** on any commit (user CLAUDE.md). No `Co-Authored-By`, no "Generated with Claude Code".
- **No unit-test harness.** Verify each step at RUNTIME via Coplay MCP: `check_compile_errors` → `play_game` → read `[PLANT]`/`[LIFE]`/`[METRICS]` logs + F2/F3 panels + `get_worst_gc_frames`/`get_worst_cpu_frames` → commit.
- **Render Forward-only** (`PC_RPAsset`). Benthic material = `Universal Render Pipeline/Lit`; kill-FX material = `Sprites/Default` (both already specified in the source plans, both Forward-safe).
- **`OceanColony` public fields are serialized.** New `public` dials added by these plans use code defaults on first add (fine). Do NOT change a code default of an *existing* serialized field expecting it to take effect — set existing dials via inspector/`set_property` + save.
- **LOD invariant.** Data tier stays abstract; physics/embodiment is near-field (`avatars`) only. W-B's hunt FSM lives strictly in the near field; W-A's `BenthicScatter` is range-culled near-field visualization over pure field data.
- **Boom-bust sensitivity.** Every economy-touching term lands behind a dial defaulting to today's behavior, verified live before the next step. W-A's `structCapGain` is the one economy dial in this area; W-B pays kills through the *existing* `predGain` (no new economy term in Phase 1 — the calorie ledger is deferred to W-B Phase 2). W-C is pure perf, no economy.

---

## Cross-area dependencies (ASSUMED LANDED before Area 4 starts)

Area 4 is **late in the global sequence** (0 Foundations → 1 Data-tier → 2 Morphology → 3 Analytics → **4 World**). These must already be in `main`/the working branch:

| Dep | From area | What W-A / W-B / W-C rely on | If it didn't land |
| --- | --- | --- | --- |
| **Banded `PlanktonField`** (N×N×B, `eff[]` flat, `IsOcean`, `BandDepth`, `Loss[]`) | already in source (commit landed) | **W-A**: the entire benthic niche is added *on top of* the banded field (shelf capture in the init loop, per-band cap-overshoot in `Tick`, per-band scatter). | W-A cannot be written; it is. ✔ present in live source. |
| **Audit #4 — shared `GridMath.CellOf(x,z,worldSize,cell,n)`** (extracted from `PlanktonField.CellOfXZ` L104-109 + `MarineSnowField.Idx`) | **Area 1 (data-tier/share-split)** | **W-A**: `BenthicScatter` calls `field.CellOf(center.x,center.z)` to find the player's cell. If `CellOfXZ` is mid-refactor when W-A lands, re-point `BenthicScatter` at whatever the public accessor is (`PlanktonField.CellOf` is the stable public method either way — it delegates to `GridMath` after #4). | **Use `PlanktonField.CellOf` (the public method), never the private `CellOfXZ`.** It survives the #4 refactor unchanged. |
| **Audit #3 — `Palatability(crack,detox,tough,toxic)` helper** | **Area 1** | **W-A** does not change grazing, but it adds shelf strains the grazers now meet; the share-split/palatability retune should have settled the offshore↔shelf grazing balance before W-A's founders ignite, or the shelf bloom can be over-/under-grazed on arrival. | W-A still works; just expect to revisit `structCapGain` if grazing pressure on the shelf is off. |
| **Audit #13 — `FarTick` post-Move cell/perception cache** | **Area 1 (standalone, O(N) hot path)** | **W-B**: `HuntPass` calls `Perception(h)` per hunter per frame; the near-field set is ≤150 so it is not the hot path, but `Advantage()` reuses the same acuity terms `FarTick` caches. No correctness dependency — purely "don't re-add a walk #13 just removed." | No blocker; just don't reintroduce per-creature recompute that #13 hoisted. |
| **Audit #23 / Evolution-of-Form Leg A — `F_Loco` demotion** | **Area 2 (morphology)** | **W-B Phase 1 explicitly does NOT touch `c.speed` or `F_Loco`** (deferred to W-B Phase 3). So W-B Phase 1 is *insulated* from the #23 change. But Phase 1's `Advantage()` uses `h.mass`/`p.mass` + `bulk` (form metrics from `Measure()`), so it benefits from the single-`Measure()` walk (audit #6) being in place. | W-B Phase 1 is safe regardless; if #6/#23 are mid-flight, just confirm `Ent.mass`/`Ent.bulk` are still populated. |
| **TraitSchema / public `F_*` (audit #24/#5)** | **Area 0/Foundations** | **W-B**: `Advantage()` reads `eff[F_Electro]`, `eff[F_Lateral]`; `EmitDeath` calls `Narrative.Name`. These are stable symbols. After #24 they're public on a shared schema; before, they're the existing `OceanColony` consts. Either resolves. | Use the schema symbols if present, else the existing consts. No reindex (slot 2 stays inert per #23). |

**W-C (terrain perf) has NO ecology dependency** — it only touches `InfiniteWorld.cs` + `TerrainChunk.cs` and can be done at any point in Area 4 (sequenced last here only because the ecology work is the headline; it could equally go first as a pure-perf warm-up).

---

## Ordering rationale

1. **W-C first OR last — independent.** Pure perf, isolated files, no boom-bust risk. Recommended **first** as a low-risk warm-up that also makes the later runtime-verification of W-A/W-B smoother (no 50 ms terrain stalls confounding the GC/CPU reads). Sequenced last in this doc only to keep the two ecology plans contiguous; **executor may freely move it to the front.**
2. **W-A before W-B.** W-A only adds plant-side state + a visualizer (no creature-economy change); W-B changes how near-field creatures die/eat. Landing the quieter (plant) change first keeps the diff small per commit and means the hunting verification isn't reading logs through a simultaneously-shifting plant baseline. They are **largely orthogonal** (W-A touches `PlanktonField` + adds `BenthicScatter`; W-B touches the `Ent`/hunt path + adds `DeathFX`/`Swimmer.Die`), so the only real coupling is the shared `OceanColony.Start`/`Update` build-and-drive seam — see the **MERGE NOTE** below.
3. **Within each plan, follow that plan's own task order** (it is already small-commit-structured). Do NOT collapse a source plan's 3 tasks into 1.

### MERGE NOTE — the one real overlap (do this once, in W-A)

Both source plans add, in `OceanColony.Start()` *after `BuildHaze();`*, a "create a child GameObject + drive it from the per-frame `center` in `Update`" block:
- W-A Task 3 Step 4: `benthic = new GameObject("BenthicScatter")…; benthic.Init(plankton, seaY);` + `benthic.Refresh(center)` in the haze block of `Update`.
- W-B Task 3 Step 4: `deathFX = new GameObject("DeathFX")…;` (no per-frame drive — `Burst` is called from the kill path).

These do **not** conflict (different fields, different child GOs) but they touch the **same two anchor regions** (the post-`BuildHaze` lines in `Start`, and the per-frame `center` block in `Update`). To honor "open each source file's hot region once per concern":
- When you execute **W-A Task 3 Step 4**, add the `benthic` field + build + `Refresh(center)` drive.
- When you execute **W-B Task 3 Step 4**, add the `deathFX` field + build **right below the `benthic` build** (same post-`BuildHaze` block). `DeathFX` needs no per-frame drive, so it does not touch the `Update` `center` block.
- Re-confirm the live anchors first: `BuildHaze()` is called at **`OceanColony.cs:113`** (was ~111 in the plan); the per-frame near-field/haze region is the `Update` block around **~230–260** (was ~239–250). Line numbers HAVE drifted since both plans were written — see "Anchor drift" below.

### Anchor drift (re-confirm before every edit)

Both source plans were written against an earlier `OceanColony.cs`. Verified against the **live** source today, the logical anchors are all present but the line numbers shifted. Re-confirm each before editing; key deltas:

| Plan reference | Plan's stated line | **Live line (today)** |
| --- | --- | --- |
| `class Ent` | ~67 | **65** |
| `nearRadius` field | ~84 | **84** ✔ |
| `avatars` / `nearIds` | ~85/86 | **86 / 87** |
| `BuildHaze()` call in `Start` | ~111 | **113** |
| `Update` near-avatar loop / `center` block | ~211–252 | **~230–260** |
| `FarTick` | ~469 | **484** |
| `FarTick` HUNT block | ~469 | **~569** |
| predation-death block (`if (predPressure != null)`) | ~503 | **~603** |
| `SinkCorpse` | ~567 | **667** |
| `Perception` | ~614 | **714** |
| `RecordDeath` | ~631 | **732** |
| `GEvent`/`Emit` region | ~671/678 | re-confirm near **Emit** (search `void Emit(`) |

`PlanktonField` anchors are accurate as written in the benthic plan (live: dials L32–35, init loop `ocean[ci]` L72, `InitStrain` structure L92, `Tick` cap/grow block L139–146, pass-2 eff-copy L169–171, accessors region L177–196).

---

# TASK LIST

The numbering is the **Area-4 execution order**. W-A/W-B tasks reference their source plan's task — **execute that source task's full step list there**; this doc adds the cross-area note + the merge/anchor reconciliation. W-C is fully specified here (new work).

---

## Task 4.1 — Terrain perf: budget collider apply separately from mesh upload (W-C, prep)

**Why first / safety:** Pure perf, isolated, behavior-preserving (it changes *when* a collider attaches, not the world). It is the low-risk seam that Task 4.2 (off-thread bake) plugs into. CARE only in that the player must not fall through ground on frame 0 — the immediate 3×3 build path (`InfiniteWorld.Start` L125–130) is left synchronous, so spawn ground is unaffected.

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/InfiniteWorld.cs` (the apply loop, `Update` L168–175; new dial near `chunksBuiltPerFrame` L41).
- Modify: `Assets/ProceduralWorld/Scripts/TerrainChunk.cs` (`Apply` L163–177 — split mesh-upload from collider-assign so the latter can be deferred/budgeted).

**Change:**
1. In `TerrainChunk.cs`, split the collider assignment out of `Apply`. Today `Apply` does both `meshFilter.sharedMesh = mesh;` (L177) and `if (meshCollider != null) meshCollider.sharedMesh = mesh;` (L178). Keep the visual mesh upload in `Apply`; add `public void ApplyCollider()` that does only `if (meshCollider != null && meshFilter.sharedMesh != null) meshCollider.sharedMesh = meshFilter.sharedMesh;` and a `bool ColliderPending => meshCollider != null && meshCollider.sharedMesh == null && meshFilter.sharedMesh != null;`. In `Apply`, when called from the **synchronous** spawn path (`Build`, L216 → `withTrees==true` immediate), still assign the collider inline (spawn ground must be solid frame 0); when called from the **streamed** apply path, skip the collider and let `InfiniteWorld` budget it. Simplest: add a `bool deferCollider` param to `Apply` (default `false` → today's behavior); `Build` passes `false`, the streamed call passes `true`.
2. In `InfiniteWorld.cs`, add a dial near L41: `[Range(1,8)] public int collidersBakedPerFrame = 1;`. After the existing mesh-apply loop (L170–175), add a second budgeted loop that walks built-but-collider-pending chunks (track them in a small `Queue<TerrainChunk> colliderQueue`, enqueued when a streamed `Apply(..., deferCollider:true)` finishes) and calls `ApplyCollider()` up to `collidersBakedPerFrame` per frame.

**VERIFY:** `check_compile_errors` (clean). `play_game`; move the viewer continuously toward fresh terrain for ~30 s. `get_worst_cpu_frames` — `InfiniteWorld.Update` worst-frame ms should DROP vs baseline (the 45–69 ms `BakePhysXCollisionMeshData` spike is now spread ≤`collidersBakedPerFrame`/frame). Walk onto newly streamed ground: the player must still land on it (a 1-frame "soft" delay before collider attaches is acceptable for streamed chunks; the height-function floor in `FirstPersonController` is the safety net — confirm no fall-through). Spawn (frame 0) ground still solid.

**COMMIT:** `git commit -m "Terrain: budget MeshCollider assignment per frame (split from mesh upload); spawn ground stays synchronous"`

---

## Task 4.2 — Terrain perf: bake the PhysX collision mesh OFF-THREAD (W-C, the real fix)

**Why / safety — CARE/BC-adjacent (perf-only, but threading):** This is the actual fix for the explore-fps decay (`docs/ideas.md`: the dominant spike is `Physics.BakePhysXCollisionMeshData`). `Physics.BakeMesh(meshInstanceID, convex:false)` is thread-safe and can run inside the existing `Task.Run` compute path; once a mesh is pre-baked, the main-thread `meshCollider.sharedMesh = mesh` is **cheap** (it reuses the cached cook). **Safety note:** `Physics.BakeMesh` needs the mesh's *instance ID*, and a `Mesh` must be created on the main thread before you can bake it off-thread by ID. So the order is: main thread creates the `Mesh` from `ChunkData` and gets its `instanceID`; the off-thread step bakes that ID; then the budgeted collider-assign (Task 4.1) attaches it with no cook cost. Do NOT call `new Mesh()` or touch `meshFilter` from the worker thread (Unity API not thread-safe off-main).

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/TerrainChunk.cs` (`Apply` — capture mesh `instanceID` after building it; add an off-thread `BakeColliderAsync` using `Physics.BakeMesh`).
- Modify: `Assets/ProceduralWorld/Scripts/InfiniteWorld.cs` (`Update` apply loop — kick the bake `Task` when a streamed chunk's mesh is uploaded; move it to the collider-apply queue only once its bake `Task` completes).

**Change:**
1. In `Apply` (streamed path), after `meshFilter.sharedMesh = mesh;`, capture `int meshId = mesh.GetInstanceID();` and store it on the chunk. Add `public Task BakeColliderAsync() => Task.Run(() => Physics.BakeMesh(meshId, false));` (false = concave/triangle mesh, matching the terrain).
2. In `InfiniteWorld.Update`, replace the simple `colliderQueue` enqueue from Task 4.1 with a `Dictionary<TerrainChunk, Task> colliderBaking`: when a streamed `Apply(..., deferCollider:true)` finishes, start `colliderBaking[c] = c.BakeColliderAsync();`. Each frame, move completed bakes into the (still budgeted) collider-assign queue; `ApplyCollider()` then assigns the pre-baked mesh with no main-thread cook.

**VERIFY:** `check_compile_errors` (clean). `play_game`; traverse fresh terrain ~30–60 s. `get_worst_cpu_frames` — `Physics.BakePhysXCollisionMeshData` should no longer appear on the main-thread worst frames (it now runs on workers); `InfiniteWorld.Update` worst-frame ms should be near the rendering floor (~few ms), NOT 45–69 ms. Confirm colliders still attach (player walks on streamed ground, raycasts/rigidbodies hit it) — just a frame or two later. `get_worst_gc_frames`: no new per-frame GC from the bake plumbing.

**COMMIT:** `git commit -m "Terrain: bake PhysX collision meshes off the main thread (Physics.BakeMesh in a job); explore-fps decay fixed"`

---

## Task 4.3 — Benthic: shelf + seabed capture in `PlanktonField` (W-A Task 1)

**Source:** `docs/superpowers/plans/2026-06-22-coastal-transition-phase1-benthic-niche.md` **Task 1** — execute its 7 steps verbatim.

**Cross-area note:** Built directly on the banded `PlanktonField` (✔ present). The `WorldSample` units gotcha (Step 1: shelf depth from `sm.height` in metres, NEVER `sm.waterDepth` which is 0..1) is the #1 correctness point — confirmed against `WorldSampler` in the source plan; do not skip it. No interaction with the audit #4 grid-math extraction (this task only adds storage arrays + queries; it does not touch `CellOfXZ`).

**Live anchors (re-confirmed):** per-cell arrays L25; dials L32–35; init-loop `ocean[ci]` line **L72**; accessors region **L177**; end-of-constructor (for the temporary shelf-count log) after **L84**.

**VERIFY (from the source plan):** compile clean → `play_game` → `get_unity_logs` for `[PLANT] shelf cells: N / M ocean (X% …)`. Expect a **non-zero minority** (~5–25% of sea). If 0, raise `shelfDepth` 25→40; if ~100%, lower it. (Temporary log; removed in Task 4.4.)

**COMMIT (from source plan):** `git commit -m "Plankton: capture per-cell shelf depth + seabed Y (benthic niche foundation)"`

---

## Task 4.4 — Benthic: `P_Structure` cost→benefit on the shelf + ignite the niche (W-A Task 2)

**Source:** benthic plan **Task 2** — execute its 9 steps verbatim.

**Why / safety — CARE/BC (economy-touching, boom-bust):** This is the one carrying-capacity-adjacent change in Area 4. It introduces `structCapGain` (default 0.6) — a **shelf-only cap overshoot** that lets a structured shelf strain reach `sat > 1` and win the pass-2 saturation spread, giving structure real positive selection on the shelf while leaving offshore unchanged (structure stays a pure growth-rate cost there). **Safety notes from the source plan, do NOT deviate:**
- The fix is a **cap overshoot measured against the BASE cap** (`sat[i] = biomass[i] / capB` even though growth uses `capGrow`), NOT a growth-*rate* boost and NOT scaling `capB` (which is the `sat` denominator — scaling it leaves `sat≈1` and selects nothing). This is the corrected form of the "structure isn't selected" finding.
- The growth-cost line (~L138) stays **unchanged** (structure keeps its small cost everywhere).
- The pass-2 eff-copy gate stops `P_Structure` bleeding across the shelf↔open-water boundary (crisp niches) — leave all other traits diffusing normally.

**Coordinate with Area 1:** if the share-split/palatability retune (audit #3) shifted shelf grazing pressure, the shelf bloom may arrive over-/under-grazed — re-tune `structCapGain` (0.6→1.0) or `disperseSpread` per the source plan's Step 7 guidance, but keep this as the SAME commit's live-verify loop (this is W-A's single economy dial; tune it here, once).

**Live anchors:** `structureCost` dial L33; `InitStrain` structure line **L92**; `Tick` cap/grow/clamp/sat block **L139–146**; pass-2 eff-copy **L169–171**; averages region after **L196**; `OceanColony.Log()` `[PLANT]` line — re-confirm (search `[PLANT]` in `OceanColony.cs`).

**VERIFY (from source plan):** compile clean → `play_game` ~2–4 min (fast-forward helps; let spread settle) → `get_unity_logs` for `[PLANT] … struct shelf X vs open Y`. Expect **shelf structure rises/holds ≈0.4+ while open stays ≈0, and shelf does NOT decay over the run** (confirm it's stable positive selection, not a seeding-decay artifact). Then remove the Task 4.3 temporary shelf-count log (Step 8).

**COMMIT (from source plan):** `git commit -m "Benthic niche: P_Structure pays on the shelf (cost->benefit) + shelf founders; phytoplankton stay offshore"`

---

## Task 4.5 — Benthic: `BenthicScatter` standing plants on the shelf seabed (W-A Task 3)

**Source:** benthic plan **Task 3** — execute its 7 steps verbatim.

**Cross-area note (the dependency to honor):** `BenthicScatter.Refresh` calls **`field.CellOf(center.x, center.z)`** (the stable public method) — NOT the private `CellOfXZ`. After audit #4, `CellOf` delegates to the shared `GridMath.CellOf`; the public signature is unchanged, so `BenthicScatter` is insulated from the #4 refactor. It also adds `PlanktonField.WorldSize`/`GridN` accessors and `BiomassCell`/`StructureCell`/`ToughCell`/`ToxicCell` index reads (alloc-free; `StrainEffCopy` allocates and is unsuitable per-frame). **GC safety:** the reused `_mpb` MaterialPropertyBlock + the `refreshInterval` throttle are the exact guards against the per-frame-MPB-alloc trap noted in project memory — keep them.

**This is the MERGE-NOTE task for W-A:** Step 4 adds the `benthic` field + builds it after `BuildHaze()` (**L113**) and drives `benthic.Refresh(center)` in the per-frame `center` block (**~230–260**). When W-B Task 4.8 lands `DeathFX`, build it right below this `benthic` build (same region). Re-confirm both anchors live before editing.

**Live anchors:** `PlanktonField` accessors region **L177**; `Cells`/grid scalars near **L40**; `OceanColony` `haze`/`BuildHaze` field + call **L113**; `Update` `center` block **~230–260**.

**VERIFY (from source plan):** compile clean → `play_game` → warp to a shallow coast (`execute_script` → `FindFirstObjectByType<ProceduralWorld.Life.OceanColony>().WarpToPlant(name)` for a benthic genus, or fly where `[PLANT] struct shelf` is high). Expect green kelp fronds standing from the shelf seabed, taller where biomass high, **absent in deep open water**, greying/purpling where tough/toxic. **Check cost with `get_worst_gc_frames` + `get_worst_cpu_frames`, NOT the fps HUD** (HUD unreliable per project memory; the reused `_mpb` + throttle should keep GC flat). Tune `showThreshold`/`maxHeight`/`radius`/`maxClumps`/`refreshInterval`.

**COMMIT (from source plan):** `git commit -m "BenthicScatter: standing plants on the shelf seabed, keyed to biomass x structure (benthic niche made visible)"`

---

## Task 4.6 — Hunting: positional DeathEvent stream + named near-field kill feed (W-B Task 1)

**Source:** `docs/superpowers/plans/2026-06-22-near-field-hunting-phase1.md` **Task 1** — execute its 6 steps verbatim.

**Cross-area note:** Pure addition; works with the *current* field predation, so verifiable on its own before the FSM lands. `EmitDeath` records only deaths within `nearRadius` of `viewer` (kill-visibility = what you can see) and posts a named line via `Narrative.Name(c.eff, c.carnivory)` — uses the stable Narrative naming (Area-2 morphology-aware naming is deferred; Phase 1 reads the existing function-only name, fine). `RecordDeath` gains an optional `killerId = -1` param — **back-compatible** with the three existing 2-arg calls (live: `RecordDeath(c, 0)` ~L587, `RecordDeath(c, 2)` ~L600, `RecordDeath(c, 1)` ~L614).

**Live anchors (DRIFTED — re-confirm):** `RecordDeath` is at **L732** (plan said ~631); the `GEvent`/`Emit` region — search `void Emit(`; `Ent` class **L65** (`bornTime` present); `viewer`/`nearRadius` present (**L84**). The `DeathEvent` struct + `Deaths` buffer go just below the `GEvent`/`Events` declarations.

**VERIFY (from source plan):** compile clean → `play_game` → seed hunters via `execute_script` (`col.DebugSeedCarnivory(0.15f, 0.9f, 0.6f)`) → `get_unity_logs` `[LIFE]` (`carn` avg jumps) → warp camera into a cluster → F2 → EVENTS: expect named lines like **"a Pelagovenator vorax was killed"** only when near the action; far kills don't spam. (No FX yet.)

**COMMIT (from source plan):** `git commit -m "Near-field kills: positional DeathEvent stream + named kill feed (visible deaths only)"`

---

## Task 4.7 — Hunting: near-field embodied hunt FSM + avatar exemption from the field roll (W-B Task 2)

**Source:** hunting plan **Task 2** — execute its 10 steps verbatim.

**Why / safety — CARE/BC (selection-touching, LOD invariant):** Near-field carnivore avatars switch from the abstract `predPressure` roll to an embodied lock→pursue→strike→kill loop; they stop dying to the field roll and draw only a `scavengeFrac` (0.25) trickle of the cell HUNT (so they don't starve between kills). **Safety notes:**
- **LOD invariant:** the FSM + strike live STRICTLY in the near field — every hunt method early-outs on `avatars.TryGetValue(id, …)`/`nearIds`. The far field keeps the unchanged abstract model. Do not let hunt state leak into `FarTick` except the two guarded exemptions (Step 6: `&& !avatars.ContainsKey(c.id)` on the predation-death block; Step 7: `scavengeFrac` on the HUNT bite).
- **Economy:** kills pay through the **existing** `predGain` × `mealFactorK × preyMass` (capped at `energyCap`) — NO new energy term in Phase 1 (calorie ledger = Phase 2). Boom-bust risk is bounded because total predation energy can't exceed today's path by much; still verify near-field carnivores **persist** (don't starve, don't explode).
- `Advantage()` reuses the same acuity/bulk-defense/lateral-evasion terms the abstract roll uses, applied to a specific pair — so it benefits from the single-`Measure()` walk (audit #6) populating `mass`/`bulk`, but has no hard dependency.
- `c.speed`/`F_Loco` are **untouched** in Phase 1 (deferred to W-B Phase 3) — Phase 1 is insulated from the audit #23 / evolution-of-form Leg A change.

**Live anchors (DRIFTED — re-confirm):** `Ent` class **L65**; predation dials region (`electroKill`/`lateralEvade`/`sizeDefense`/`predGain`) — re-confirm; `Perception` **L714**; `SinkCorpse` **L667**; `FarTick` HUNT block **~L569** (plan ~469); predation-death block `if (predPressure != null)` **~L603** (plan ~503); the `Update` near-avatar loop that sets `desiredHeading`/`waterVel` is in the **~230–260** region — insert `HuntPass()` + the kill-application block right after it, before the cull block.

**VERIFY (from source plan):** compile clean → `play_game` → seed hunters + warp camera into a cluster → watch a hunter avatar turn toward a specific prey, prey flees, on closing within `strikeRange` the prey vanishes with a "a … was killed" line + hunter energy ticking up → `get_unity_logs` `[LIFE]`/`[METRICS]`: `pred` deaths accrue, near-field carnivores **persist**. Tune: catch nothing → raise `strikeRange`/`strikeK` or lower `worthThreshold`; kills too often → lower `strikeK`/raise `worthThreshold`; carnivores starve → raise `scavengeFrac`/`mealFactorK`.

**COMMIT (from source plan):** `git commit -m "Near-field embodied hunting: lock->pursue->strike->kill; avatars exempt from the field roll (scavenge trickle)"`

---

## Task 4.8 — Hunting: death throe + kill burst FX (W-B Task 3)

**Source:** hunting plan **Task 3** — execute its 8 steps verbatim.

**Cross-area note (MERGE with W-A):** Step 4 builds a `DeathFX` child GO in `OceanColony.Start` after `BuildHaze()` — place it **right below the `benthic` build from Task 4.5** (same post-`BuildHaze` region, **L113**). `DeathFX` needs no per-frame drive (`Burst` is fired from the kill path), so it does NOT touch the `Update` `center` block — no conflict with `benthic.Refresh`. Step 1 adds `Swimmer.Die()` (stop gait, enable gravity, sink, self-destruct after ~1.4 s) in `SwimmerBuilder.cs`; Step 5 upgrades the Task 4.7 kill despawn from `Destroy(ksw.gameObject)` to `ksw.Die()` + `deathFX.Burst(pop[i].pos, 1)`. FX material is `Sprites/Default` (Forward-safe, like the haze).

**Live anchors:** `SwimmerBuilder.cs` `Swimmer.FixedUpdate` (search `void FixedUpdate`) + `drags`/`waterVel`/`perpDrag`/`alongDrag` (re-confirm present); `OceanColony` `haze` field region + post-`BuildHaze` **L113**; the kill-application block authored in Task 4.7.

**VERIFY (from source plan):** compile (after Step 1, Swimmer in isolation: clean, no behavior change) → after Step 6 compile clean → `play_game` + seed hunters + camera into a cluster → on a kill expect a **red burst** at the strike point and the prey body **tumbling + sinking** for ~1.4 s before disappearing (not an instant pop). Confirm fps holds at the avatar cap (`get_worst_cpu_frames`/`get_worst_gc_frames`). Screenshot a kill (render `Camera.main` to a RenderTexture — OnGUI overlays won't appear, but the 3D burst + throe will). Tune burst count/size + throe duration.

**COMMIT (from source plan):** `git commit -m "Kill FX: death throe (sink + fade) + red strike burst at the kill point"`

---

## Re-tune pass (coupled bundle) — NONE required for Area 4

Per the small-commit rule, a *coupled* bundle gets ONE re-tune pass at the end. **Area 4 has no such bundle:**
- **W-A** has exactly **one** economy dial (`structCapGain`) and it is tuned live inside Task 4.4's own verify loop — there is nothing else coupled to it in this area (the offshore↔shelf grazing balance is settled by the Area-1 share-split, a prior area).
- **W-B Phase 1** adds **no new economy term** (kills pay via the existing `predGain`); its dials (`strikeK`, `worthThreshold`, `scavengeFrac`, `mealFactorK`, ranges) are independent knobs tuned live in Task 4.7's verify loop, not a coupled economy.
- **W-C** is pure perf, no economy.

So each task self-verifies and commits independently; **do NOT defer a combined retune to the end** — there is no shared boom-bust surface in Area 4. (The genuine coupled retune lives in Area 1, the data-tier economy.)

If, after all of Area 4 lands, a regression appears (e.g. shelf blooms feed too many near-field herbivores → over-hunting → crash), that is a **cross-area** symptom: confirm Area-1's carrying-capacity ramp (`kBlend`) still defaults to today's behavior, and only then revisit `structCapGain`/`scavengeFrac`. Each fix is its own small commit.

---

## Self-Review

- **Sequencing, not rewriting:** ✔ W-A/W-B tasks delegate to the existing plans' verbatim step lists; only cross-area notes, the merge note, and anchor drift are added here. The two source plans are NOT rewritten.
- **Small commits:** ✔ 8 tasks = 8 commits, each compile→play→read→commit. No mega-commit. The two source plans' internal 3-task structure is preserved (not collapsed).
- **Foundations-first respected:** ✔ Area 4 is last in the global sequence; the dependency table records exactly what from Areas 0/1/2 must have landed and what to do if a refactor is mid-flight (use stable public methods: `PlanktonField.CellOf`; keep `F_Loco`/`c.speed` untouched in Phase 1).
- **Overlap merged once:** ✔ the `OceanColony.Start` post-`BuildHaze` build region + `Update` `center` drive are touched once for `benthic` (Task 4.5) and once for `deathFX` (Task 4.8), explicitly co-located.
- **CARE/BC flags:** ✔ Task 4.2 (off-thread bake — threading safety: create Mesh on main, bake by ID off-thread), Task 4.4 (economy `structCapGain` — cap-overshoot-vs-base-cap, not rate boost), Task 4.7 (selection/LOD — strict near-field, no new economy term, `F_Loco` untouched). Each carries its specific safety note.
- **Perf-read discipline:** ✔ every perf/visual verify uses `get_worst_cpu_frames`/`get_worst_gc_frames`, never the fps HUD (project memory).
- **No git trailers, Forward-only, serialized-field discipline:** ✔ in Global Constraints; new dials use code defaults.

## Deferred (NOT Area 4 Phase 1 — own later plans)

- Benthic Phases 2–4: current-seed dispersal, tides + `P_Emerge` (`P_Count` 6→7), land colonisation + strip TreeScatter.
- Hunting Phases 2–3: calorie ledger (assimilation/Kleiber/effort cost/mass reserves — the big boom-bust retune), `perf` estimate + drift + `F_Loco` repurpose (couples to evolution-of-form Leg A).
- Terrain perf follow-on: cap chunks *activated* per frame (visual-mesh budget) if uploads ever spike — Task 4.1/4.2 already cover the collider cook, the dominant cost.
