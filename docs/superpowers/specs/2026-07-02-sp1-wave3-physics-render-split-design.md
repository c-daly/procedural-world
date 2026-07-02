# SP1 Wave 3 — Physics/Render Split (LOD-collapse pulled forward) + Deterministic Oracle

**Date:** 2026-07-02
**Status:** Design (owner-directed reframe of Wave 3; supersedes the "capture-a-hash" framing).
**Parent:** `2026-07-02-sp1-full-embodiment-design.md` §4.A.4–5; umbrella `2026-07-01-physical-substrate-redesign-design.md` §7.SP4 (LOD collapse, pulled forward), §6 (determinism), §9 (perf).
**Branch:** `embodied-substrate`.

> Governing rules unchanged: `form-is-function-shape-is-it` (every individual's motion emerges from ITS shape — no per-type
> aggregation); `sim-determinism-restored`; `instability-is-infidelity-not-a-law-to-change`; `controller-catches-systemic-mistakes`
> (perf is MEASURED here, never extrapolated — see §3).

---

## 1. Why this exists (the gap the owner caught)

Wave 1 achieved "embody everyone" with a **hack**: `nearRadius=1e6` so `Sync` hands *every* creature a full `SteerableEbtBody`,
which **bundles the physics `Sim` with a render GameObject**. Two consequences the owner flagged, both real:

1. **It is not "far = undrawn."** Every one of ~600 bodies is *drawn* (bones + mesh + draw call), the opposite of the SP4 end-state
   the design promises ("far means only undrawn; same physics").
2. **Embodiment is coupled to `Update`.** Avatars spawn in `Sync` (called from `Update`, variable framerate), but the sim runs on
   `FixedUpdate`. A newborn is created in `FarTick` (FixedUpdate) and does **not** get its avatar until the next `Sync`; in that gap
   it falls through the leftover far-`Move` fork (`OceanColony.cs` `if (!_avatars.Has(c.id)) Move(...)`). How many `FixedUpdate`s
   elapse in that gap is **framerate-dependent** → the embodied run is **not deterministic across framerates**. This is exactly the
   hole the two-framerate test (§4.A.5 of the SP1 spec) was meant to expose.

**Measured cost (grounded 2026-07-02, ~371 embodied bodies, Coplay Stopwatch — NOT extrapolated):**

| Cost | Time | Share of fixed-step | Parallelizable? |
|---|---|---|---|
| Physics `FixedTick` | **7.37 ms** | **73 %** | Yes — bodies independent |
| Foraging `FarTick` | 2.74 ms | 27 % | No — mutates shared plankton/prey |
| Render `Sync` pump | 3.91 ms CPU + GPU draw of N meshes | per *frame* | Removed by the split |

fixed-step (phys+forage) = **10.11 ms of the 20 ms budget (51 %) at 371** → ~16 ms at 600, plus render → at/over budget →
sub-real-time. (The earlier SP0a "comfortable to ~1000" was **physics-only, extrapolated** — a controller miss; the spec §9 already
said the editor can't host everyone-embodied at real-time. This design measures.)

---

## 2. The architecture: separate physics from render

The substrate already supports it — `SteerableEbtBody` has a **sim-only constructor** (no GameObject; the unit-test path), and
`EbtAvatarFactory.Make` builds the `Sim` first, then *optionally* the GameObject. Today's code just always builds both.

**Target:**
- **Physics for ALL, on the fixed step.** Every motile creature owns a bare `SwimEval.Sim`, created at birth (`Reconstruct` is
  RNG-free) and advanced in a fixed-step loop (`FoodHeadingFixed` latch → `Tick` → write back `e.pos`). This *replaces* both today's
  "FixedTick drives avatars" and the far-`Move` path. Deterministic — nothing about the sim touches `Update`.
- **Render as a near-camera overlay.** A separate render registry spawns/culls GameObjects by `nearRadius` in `Update`, binds each to
  its creature's `Sim`, and pumps bones from the sim pose. It only ever *reads*. "Far" = no render body = undrawn.
- **The far-`Move` fork and the `!_avatars.Has()` split are deleted** for the embodied config (SP4's deletion, pulled forward).
  Movement is physics for everyone.

**Where the `Sim` lives:** on the `Ent` (`e.sim`), created at birth, destroyed at death — "the creature IS embodied" is the model
(owner-approved). Reconstruction is memoized by genome (§3) so identical bodies don't re-integrate `LambK`.

**What does NOT change:** the physics is **per-individual** — each creature runs its own `Sim` with its own shape and state. Per-type
/ per-species aggregation (the old `SpeciesSwimCache`) is explicitly **rejected** (owner + §2 umbrella): a "species" is a coarse
diet-weighted cluster whose members have different bodies, so one shared body would misrepresent them and break form-is-function.

---

## 3. Performance: lossless first, measured, approximate only if needed (owner-directed)

The costed strategy, in order, each **measured** against the previous before proceeding:

1. **Physics/render split (§2)** — removes the render pump (3.91 ms CPU) + the GPU draw of ~600 meshes for far bodies (→ a
   near-camera handful). Orthogonal to physics; pure win.
2. **Memoize reconstruction per genome** — `Reconstruct` + `LambK` (N=2048 Simpson) is a pure function of the genome; cache it keyed
   by genome identity so births of an existing body-plan reuse it. **Lossless.** Kills the per-birth spike.
3. **Parallelize the physics stepping** — `FixedTick` is 73 % of the fixed-step and the bodies are **independent** (each writes its
   own `Sim`/`e.pos`), so it parallelizes. **Do it as plain-C# multithreading first** (Parallel.For / a managed job over the body
   loop), NOT Burst: Burst needs a blittable rewrite of `Sim` and carries Burst-vs-Mono float-determinism risk. Plain-C# keeps
   **bit-exact Mono float ops** and is order-independent (independent writes) → deterministic. **The one wrinkle:** the `FoodHeadingFixed`
   latch draws the shared `ebtNavRng`; hoist those draws OUT of the parallel region (compute all headings serially in `pop` order,
   then parallelize the pure stepping) so RNG order is invariant. Prove determinism (two runs bit-identical), don't assume it.
4. **Measure.** Projection: parallel physics ~1–2 ms + foraging ~2.7 ms → fixed-step ~4 ms at 371, ~7 ms at 600 → comfortable. If
   600 is real-time after 1–3, **stop** — no approximation needed.

**Deferred, only if 1–3 are insufficient:** **adaptive temporal LOD (stream-and-coast).** Stream `pop/n` bodies per tick; a cruising
body coasts at its current velocity between its updates (near-exact — cruise *is* a straight line); full-rate physics is kept for
**dynamic** bodies (turn command active / recently in an encounter). This is a **named approximation** (§6): it must be gated on a
full-rate reference proving it does not change *who reaches food and breeds* (movement is in the fitness loop). Foraging is already
bucketed this way (`creatureTickEvery`); this would align physics to it. Not built unless measurement demands it.

**Not taken:** coarsening the integration `Dt` (fewer substeps) — the EBT was tuned at `Dt=1/120` for stability; a bigger `Dt` risks
the numerical-instability class (`instability-is-infidelity`). Off the table as a perf knob.

---

## 4. Determinism + the two-framerate test

After §2, the sim advances **only** on the fixed step (physics for all in `FixedTick`; foraging in `FarTick`; render reads in
`Update`). So same seed + same config → same trajectory, **independent of framerate**. The two-framerate test then passes *by
construction* rather than exposing a hole.

- **Two-framerate determinism test** (`[UnityTest]`): run the embodied `smallWorld` config from the fixed seed at two `Update`
  cadences (via `Time.captureDeltaTime`), capture the census at matched fixed-tick epochs, assert **identical**. This is the test the
  old `maxAvatars=0` golden structurally cannot do.
- **Determinism discipline (unchanged):** dedicated `ebtNavRng`, `Time.fixedDeltaTime=0.02` pinned, `Reconstruct` RNG-free — all
  SP0a-landed. The parallel stepping must not regress them (hoist RNG per §3.3).

---

## 5. The new embodied oracle

On the deterministic foundation, capture a **full-precision, order-independent checksum** of the load-bearing per-Ent quantities
(IEEE-bit `SingleToInt32Bits` of pos/energy/plan/…, XOR-combined so it's order-independent) over the fixed `smallWorld` config + seed,
at matched fixed-tick epochs — **not** the F2-rounded `[LIFE]` line (§8 umbrella). Commit it as the SP2+ reproducibility gate. The
legacy `maxAvatars=0` D=39 golden is retired as the primary gate here (it only covered the flag-off path); it stays green for
`smallWorld=false` regression.

---

## 6. Work sequence (each gated before the next)

- **W3.1 — Physics/render split.** `e.sim` created at birth (memoized reconstruct), fixed-step advance-all, render overlay bound to
  `e.sim`, delete the far-`Move` fork for the embodied config. Gate: embodied run behaves as Wave 1 did (economy unchanged — the
  physics-for-all already ran; this only removes the newborn-`Move` transient + decouples render) + far bodies undrawn + **measured**
  render cost drops to the near-camera set.
- **W3.2 — Memoize reconstruction** (folded into W3.1's birth path). Gate: per-birth cost drops; trajectories unchanged (lossless).
- **W3.3 — Parallelize physics** (plain-C#, hoist RNG). Gate: two runs **bit-identical** (determinism preserved) + **measured**
  fixed-step drop; new oracle unchanged by parallelization (lossless).
- **W3.4 — Two-framerate determinism test + new full-precision oracle.** Gate: two-framerate identical; oracle captured + committed.
- **(W3.5 — adaptive temporal LOD)** — ONLY if W3.1–3 leave 600 sub-real-time; gated on the full-rate-reference selection match.

Behind `smallWorld` throughout; `smallWorld=false` stays byte-identical legacy.

---

## 7. Gates, risks, named approximations

- **Whole-sim gate (unchanged, §3 umbrella):** per-guild `[CAP]` i/m healthy, chemo canary survives, guild shares toward the
  {0.60,0.12,0.30} band. The split changes render/determinism/perf, NOT the physics-for-all the economy already runs on, so no new
  economy shock is expected — but verify live (`incremental-commits-and-area-plans`).
- **Perf is a MEASURED acceptance criterion**, not a claim: report the fixed-step and frame cost before/after each of W3.1–3 (the
  controller-mistake this whole reframe corrects).
- **Risk — parallel determinism:** plain-C# managed parallel *should* be bit-exact (independent writes, same JIT float ops), but this
  is asserted by the two-run test, not assumed. If it diverges, fall back to serial + rely on the split+memoize for perf, and reopen
  temporal LOD.
- **Named approximation (only if used):** adaptive temporal LOD (stream-and-coast) — dead-reckoning between updates for cruising
  bodies; gated on selection-neutrality vs a full-rate reference.
- **Risk — per-birth reconstruct at booms:** even memoized, a novel-genome birth reconstructs; reproduction booms spike it. Measure;
  amortize if needed.

---

## 8. Open questions

- **Is plain-C# parallel bit-exact here?** Decide by the two-run test in W3.3; Burst deferred regardless (determinism + rewrite cost).
- **Oracle field set** — exactly which per-Ent quantities enter the checksum (pos, energy, plan, genoVec? — load-bearing only).
- **Does the split's removal of the newborn-`Move` transient shift the economy measurably?** Expected negligible; measure at W3.1.
- **Do W3.1–3 suffice for 600 real-time, or is W3.5 needed?** Decided by measurement at W3.4, not assumed.

---

**Closure.** Pull the SP4 LOD-collapse forward: physics for every creature on the fixed step (per-individual, form-is-function
intact), rendering a near-camera-only overlay ("far = undrawn"). That makes the embodied run deterministic (killing the
`Update`-coupled spawn hole) and recovers performance the honest way — render-split + memoize + parallelize, all **lossless** and
**measured**, with temporal LOD held in reserve behind a selection-neutrality gate. The full-precision oracle and the two-framerate
test then land on a foundation that is deterministic by construction.
