# SP1 Wave 3a — Physics/Render Split Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development. Steps use checkbox (`- [ ]`).
> This is the core substrate refactor — determinism- and economy-critical. The CONTROLLER verifies the SYSTEMIC
> properties (determinism across framerates, whole-frame perf, economy) live and MEASURED, not just the diffs
> (`controller-catches-systemic-mistakes`). Every perf/determinism claim is a measured acceptance gate, never extrapolated.

**Goal:** Give every motile creature its own EBT `Sim` advanced on the fixed step (physics-for-all, per-individual), and
make rendering a near-camera-only overlay — so "far = undrawn", the sim is deterministic across framerates, and the
GPU cost of drawing 600 bodies collapses to the near-camera set.

**Architecture:** The `Sim` moves from "owned by the near-camera avatar (spawned in `Sync`/`Update`)" to "owned by the
`Ent` (`e.body`), created at birth, advanced in a fixed-step loop for ALL creatures, destroyed at death." A separate
render registry binds near-camera GameObjects to `e.body` and pumps bones each frame, reading only. The far-`Move`
fork and the `Update`-coupled spawn are deleted for the embodied config.

**Tech Stack:** Unity C#, Unity Test Framework, `SwimEval.Sim` (sim-only ctor already exists), Coplay for live/measured gates.

## Global Constraints

- **Parent design:** `docs/superpowers/specs/2026-07-02-sp1-wave3-physics-render-split-design.md` (read it).
- **Per-individual physics — NO per-type aggregation** (`form-is-function-shape-is-it`). Each `Ent` runs its own `Sim`.
- **Determinism:** everything sim-affecting on the **fixed step**; dedicated `ebtNavRng`; `Time.fixedDeltaTime=0.02`
  pinned; `Reconstruct` RNG-free. The new advance-all loop must draw `ebtNavRng` in **`pop` index order** (serial), even
  once stepping is parallelized later (hoist the draw).
- **Behind `smallWorld`:** with the flag **off**, the legacy far-`Move` + `maxAvatars=0` path stays **byte-identical**
  (D=39 golden). The new embodied path is the `smallWorld=true` config.
- **Economy:** physics-for-all already ran in Wave 1 (via the `nearRadius` hack), so this should not re-shock the economy
  — it removes the newborn-`Move` transient + decouples render. VERIFY LIVE (per-guild `[CAP]`, chemo canary).
- **Perf + determinism are MEASURED gates** (per-tick cost before/after; two-run bit-identical), not claims.
- **Targeted `git add`** — never `-A`, never `Sky.mat`/`SampleScene.unity`.

---

## File Structure

- `Assets/ProceduralWorld/Scripts/Life/Ent.cs` — add `internal SwimEval.Sim body;` (the per-creature physics state).
- `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — create `e.body` at birth (`Add`); a `Reap(c)` helper that
  releases `e.body` at death (DRY the 5 death sites, byte-neutral); a fixed-step advance-all loop (replaces
  `_avatars.FixedTick` + the far-`Move` fork); delete the `if (!_avatars.Has(c.id)) Move(...)` fork for the embodied config.
- `Assets/ProceduralWorld/Scripts/Life/CreatureRender.cs` (NEW) — the near-camera render registry: spawn/cull GameObjects
  by `nearRadius`, bind to `e.body`, pump bones from the sim pose in `Update`. Read-only w.r.t. the sim.
- `Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs` — retire the bundled `SteerableEbtBody`-with-render spawn; keep
  the `SwimmerAvatar` (PhysX) path for `smallWorld=false` legacy.
- `Assets/ProceduralWorld/Tests/Sp1FoundationTests.cs` — extend (lifecycle + determinism-shape tests that are EditMode-safe).

---

### Task 1: Per-creature `Sim` — created at birth, released at death (not yet driving)

**Files:** `Ent.cs`; `OceanColony.cs` (`Add` ~`:544`, the 5 death sites ~`:1257/:1270/:1287/:1302/:1313`); `Sp1FoundationTests.cs`.

**Interfaces:**
- Produces: `Ent.body` (`SwimEval.Sim`), non-null for embodied creatures after `Add`, null when `!smallWorld`. A `Reap(Ent c)`
  helper that runs the common death cleanup (`SinkCorpse` stays at call site; `Reap` does `RecordDeath`-adjacent pool
  returns + `body` release). Consumed by Task 2 (advance) + Task 3 (render binding).

- [ ] **Step 1: Add the field**

`Ent.cs`, in the field block: `internal SwimEval.Sim body;   // SP1 W3: per-creature EBT physics (fixed-step); null when !smallWorld`.

- [ ] **Step 2: Write the failing test — birth creates a body under smallWorld, death releases it**

Because `Add`/death run inside the colony, test via a thin seam: add `internal SwimEval.Sim MakeBody(Ent e)` that
reconstructs + `CreateLive` from `e.genome` (RNG-free), and assert it returns non-null for a valid genome and that
`Reap` nulls `e.body`. (Full birth/death is exercised live in Step 6.)

```csharp
        [Test]
        public void MakeBody_ReconstructsLiveSim_FromGenome()
        {
            var go = new GameObject("colony"); var c = go.AddComponent<OceanColony>();
            var genome = BodyGenome.Default();                 // a valid starter genome (see SwimEval seeding)
            var e = new Ent { id = 1, genome = genome, pos = new Vector3(0,-50,0) };
            var sim = c.MakeBody(e);
            Assert.IsNotNull(sim, "a valid genome must reconstruct a live Sim");
            Object.DestroyImmediate(go);
        }
```

*(If `BodyGenome.Default()` is not the right constructor, use the same genome the seeder builds — ground it during
implementation; the assertion is: a valid genome → non-null `Sim`, RNG-free.)*

- [ ] **Step 3: Implement `MakeBody` + wire into `Add`**

```csharp
        // SP1 W3: reconstruct a live per-creature EBT Sim from the genome (RNG-free -> birth stays deterministic).
        internal SwimEval.Sim MakeBody(Ent e)
        {
            var segs = SwimEval.Reconstruct(e.genome, out int tail);
            SwimEval.CenterOfMass(segs, out float mBody);
            return SwimEval.Sim.CreateLive(segs, tail, mBody, e.genome.swimFreq, Vector3.forward, e.pos);
        }
```

In `Add`, after `ResetEnt(...)` and before `pop.Add(e)`: `if (smallWorld) e.body = MakeBody(e);`

- [ ] **Step 4: Extract `Reap` + release `body` at all 5 death sites**

Add a helper that captures the common death cleanup (currently duplicated 5×), plus the new `body` release:

```csharp
        // SP1 W3: common death cleanup (was duplicated at 5 sites). Byte-neutral: same ops, same order. Adds body release.
        void Reap(Ent c, int cause)
        {
            RecordDeath(c, cause);
            if (c.eff != null && c.eff.Length == F_Count) effPool.Push(c.eff);
            c.body = null;                 // release the per-creature Sim (managed; GC reclaims). No GameObject here.
            entPool.Push(c);
        }
```

Replace each death site's `RecordDeath(c, X); if (c.eff...) effPool.Push(c.eff); entPool.Push(c);` with `Reap(c, X);`
(leave `SinkCorpse(...)` and the `pop[i]=pop[last]; pop.RemoveAt(last); continue;` in place — those stay at the call site).
Do all 5 (`:1257` cause 0, `:1270` cause 2, `:1287` cause 1, `:1302` cause 4, `:1313` cause 3).

- [ ] **Step 5: Run the test**  → PASS (`MakeBody` returns non-null).

- [ ] **Step 6: Golden safety (USER-RUN)** — `smallWorld=false`, `maxAvatars=0`: D=39 golden byte-identical (`e.body`
  stays null; `Reap` is byte-neutral — same ops/order as the old inline cleanup).

- [ ] **Step 7: Commit** — `git add Ent.cs OceanColony.cs Sp1FoundationTests.cs` →
  `git commit -m "feat(SP1 W3): per-creature Sim (e.body) created at birth, released at death via Reap"`

---

### Task 2: Advance every `e.body` on the fixed step; delete the far-`Move` fork

**Files:** `OceanColony.cs` (`FixedUpdate` ~`:853`; the `FarTick` `Move` fork `:1004`); `Sp1FoundationTests.cs`.

**Interfaces:** Consumes `e.body` (Task 1). Produces: movement for ALL embodied creatures from their own `Sim`, on the
fixed step, before `FarTick` reads `e.pos`. The `!_avatars.Has(c.id)` fork is gone for `smallWorld`.

- [ ] **Step 1: Write the advance-all loop** — a new `OceanColony` method called from `FixedUpdate` BEFORE `FarTick`
  (replacing `_avatars.FixedTick(pop, dt)` for the embodied config):

```csharp
        // SP1 W3: advance every creature's own EBT Sim on the fixed step (physics-for-all). ebtNavRng is drawn in pop
        // index order (serial) so it stays deterministic even when the STEP is parallelized later (hoist-the-draw).
        void StepBodies(float fixedDt)
        {
            float seaY = SeaYCached;   // ground the exact accessor during impl
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                if (c.body == null) continue;
                c.body.SetDesiredHeading(FoodHeadingFixed(c));   // draws ebtNavRng, serial order
                c.body.SetWaterVel(CurrentVel(c.pos));
                c.body.LatchTurnCmd();
                // advance floor(accum/Dt) substeps for this fixedDt (the SteerableEbtBody accumulator logic, inlined onto Sim)
                c.body.AdvanceFixed(fixedDt);
                c.pos = c.body.ComNow();
                ClampBelowSurfaceIfNeeded(c, seaY);
            }
        }
```

*(`AdvanceFixed` = the per-body fixed-step accumulator currently in `SteerableEbtBody.Tick`; move it onto `Sim` or a
small struct so the `Ent` doesn't need the wrapper. Ground the exact substep/accumulator code from `SteerableEbtBody.Tick`
during implementation — it must reproduce the same 2,2,3 substep pattern.)*

- [ ] **Step 2: Wire into `FixedUpdate`** — `if (smallWorld) StepBodies(Time.fixedDeltaTime); else _avatars.FixedTick(pop, Time.fixedDeltaTime);`
  (keep the legacy avatar drive for `smallWorld=false`), BEFORE `FarTick(dt)`.

- [ ] **Step 3: Delete the far-`Move` fork for embodied** — at `:1004`, `if (!smallWorld && !_avatars.Has(c.id)) Move(c, cDt);`
  (embodied creatures never call `Move`; their motion came from `StepBodies`). Legacy path unchanged.

- [ ] **Step 4: Determinism test (USER-RUN + Coplay)** — the load-bearing gate:
  - **Two-run bit-identical:** `smallWorld=true`, same seed, run to a fixed `[LIFE]` epoch twice; census identical.
  - **Move never fires embodied:** a probe/counter confirms `Move` is not called under `smallWorld`.
  - **Economy unchanged:** per-guild `[CAP]` i/m + chemo survival match the Wave-1 embodied run (physics-for-all already ran).

- [ ] **Step 5: Perf measure (Coplay)** — `StepBodies` cost vs the old `FixedTick`; confirm the newborn-`Move` transient
  is gone. Record the number (measured gate).

- [ ] **Step 6: Commit** — `feat(SP1 W3): advance all bodies on the fixed step; delete far-Move fork (embodied)`

---

### Task 3: Render overlay — near-camera GameObjects bound to `e.body`

**Files:** `CreatureRender.cs` (NEW); `OceanColony.cs` (`Update` ~`:870`); `ColonyAvatars.cs` (retire bundled spawn).

**Interfaces:** Consumes `e.body` (the sim pose). Produces render GameObjects for creatures within `nearRadius` of the
camera, pumping bones from `e.body.FillSegmentPoses(...)` each frame; culls out-of-range; reads only (never writes `e.body`
or `e.pos`). "Far" = no render body.

- [ ] **Step 1: Build `CreatureRender`** — a registry keyed by `id`: `Sync(pop, camPos, nearRadius, maxRender)` in `Update`
  spawns a GameObject (bones + optional skinned mesh, reusing `EbtAvatarFactory`'s mesh-build code) for in-range creatures
  with a non-null `e.body`, binds it, and each frame calls `e.body.FillSegmentPoses(bonePos, boneRot)` → set bones + root
  at `e.body.ComNow()`; culls out-of-range/dead. `maxRender` caps drawn bodies (e.g. ~40) — the perf win.
- [ ] **Step 2: Wire into `Update`** — `if (smallWorld) _render.Sync(pop, camPos, nearRadius, maxRender);`
- [ ] **Step 3: Render-only determinism gate (Coplay)** — with render on, the two-run census is STILL bit-identical
  (render reads, never writes). And **measured**: drawn-mesh count = near-camera set (not 600); GPU/CPU render cost drops.
- [ ] **Step 4: Commit** — `feat(SP1 W3): near-camera render overlay bound to e.body (far = undrawn)`

---

### Task 4: Retire the bundled avatar path + measure per-birth reconstruct (memoize CONDITIONAL)

- [ ] **Step 1:** Remove the `EbtAvatarFactory`/`SteerableEbtBody`-with-render spawn from `ColonyAvatars.Sync` for the
  embodied config (the `SwimmerAvatar` PhysX path stays for `smallWorld=false`). The EBT physics now lives on `e.body`;
  the render lives in `CreatureRender`. Keep `SteerableEbtBody`'s sim-only path only if still used by tests.
- [ ] **Step 2 (MEASURE, per the mistake-catching mandate):** measure the per-birth `MakeBody` (`Reconstruct`+`LambK`)
  cost at the embodied birth rate, and at a reproduction boom. **Memoization by genome is likely low-hit-rate** (offspring
  are mutated → unique genomes), so do NOT assume the W3.2 memoize helps. Decide from the number: if per-birth cost is
  negligible/amortized → drop memoize; if boom-spikes hurt → amortize births or reduce `LambK` Simpson N (a named
  approximation), NOT a genome cache that won't hit.
- [ ] **Step 3: Commit** the cleanup; record the per-birth measurement + the memoize decision in the ledger.

---

## Gates (whole-sim + systemic, all MEASURED)

- Flag-off (`smallWorld=false`) D=39 golden **byte-identical** (Tasks 1–4).
- `smallWorld=true`: **two-run bit-identical** census (determinism); **Move never fires**; per-guild `[CAP]` + chemo survival
  match Wave-1 embodied (economy); drawn-mesh count = near-camera set (render); **measured** fixed-step + frame cost recorded.
- Determinism across framerates is proven by the Wave-3b two-framerate test (next plan), on this foundation.

## Self-Review

- **Coverage:** design §2 (split), §4 (determinism foundation), §3.1–2 (render savings + memoize-conditional) → Tasks 1–4.
  §3.3 parallelize + §5 oracle + §4 two-framerate test are **Wave 3b** (separate plan, on this deterministic base).
- **Honest gaps flagged, not faked:** `AdvanceFixed` accumulator, `SeaYCached`/`ClampBelowSurfaceIfNeeded`,
  `BodyGenome.Default()`, and the render mesh-build are marked "ground during implementation" where the exact
  symbol must be lifted from `SteerableEbtBody`/`EbtAvatarFactory` — the implementer grounds them, they are not
  placeholders for undecided behavior (the behavior is specified; the exact call is to be located).
- **Determinism:** `ebtNavRng` drawn serial in `pop` order (Task 2 Step 1) — the hoist that keeps later parallelization
  deterministic. `Reap` is byte-neutral (same ops/order). Flag-off path untouched.
- **Type consistency:** `Ent.body` (`SwimEval.Sim`), `MakeBody`, `StepBodies`, `Reap`, `CreatureRender.Sync` used
  consistently across tasks.
