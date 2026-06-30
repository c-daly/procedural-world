# Redesign vs Continue-Optimize — Architecture Decision Memo

**Date:** 2026-06-30
**Author:** Lead architect (synthesis of four lens-analyses)
**Status:** Decision recorded; execution gated on the running perf audit
**Subject:** Should the ocean-ecology sim keep its data-far / physics-near LOD split and wire the
arms race on top (CONTINUE-OPTIMIZE), or dissolve the LOD/proxy onto a single live deterministic
EBT substrate (REDESIGN)?

---

## TL;DR — The Call

**RECOMMENDATION: REDESIGN — promote the existing deterministic EBT integrator (`SwimEval.Sim`)
from a per-species measurement cache to the live, per-creature world substrate, executed as an
incremental migration behind the existing `IAvatar` seam (never big-bang), with the FarTick
aggregate retained behind a flag as an ablation/validation baseline.**

**Confidence: HIGH on direction; the *timing/scope* is gated on the perf audit (see Decision Criteria).**

This is not a fence-sit. Three lenses labeled themselves "hybrid" and one "redesign," but read
closely **all four converge on the same destination, the same execution, and the same gate.** The
"hybrid" residue is exactly two things, both of which this recommendation absorbs: (1) *gate the
cutover on the perf audit* and (2) *keep the aggregate runnable as a measured ablation, not dead
code*. Neither of those is a reason to decline embodiment — they are how a disciplined redesign is
run. The honest synthesis is: **commit to the redesigned destination, migrate to it incrementally
through the seam that already exists, and measure at full population before deleting anything.**

---

## The Pivotal Insight (restated, and why it is the crux)

The data tier exists **only** as a performance compromise: the LOD split assumes we cannot afford
to embody every creature. That single assumption is the root of every recurring incoherence this
session — the untethered proxy, the eval-vs-realized speed mismatch, the cost/speed incoherence,
"no embodiment in the data tier." **If the 2 fps is wasteful *code* (IMGUI HUD repaint / terrain
streaming / GC storm / an un-amortized grid tick) rather than the genuine cost of physics, the
founding assumption is false, and the entire compromise — with all its downstream pain — is
unnecessary.**

Crucially, "embody everyone" does **not** mean Unity PhysX (which would destroy determinism). The
EBT integrator is *already* deterministic and a single live `Step()` is cheap — same order as the
per-creature work the data tier already does. So the candidate is not "add an expensive physics
engine," it is "run the force law we already built, live, in space, and delete the scaffolding that
existed only to avoid doing so."

---

## Grounding — the code claims are real

Verified against source this session:

- **The proxy is a stack of free knobs.** `OceanColony.cs:486-491`: a steady-state *capability*
  (`cruiseSpeed` / `swimProxy`) is laundered into a scalar `e.speed` through
  `swimGain01`/`locoCoef`/`formSpeed` Lerps and a `speedFloor..speedCeil` clamp — the arbitrary,
  unfaithful terms that Principle 1 names as the enemy.
- **The migration seam already exists.** `OceanColony.cs:979`:
  `if (!_avatars.Has(c.id)) Move(c, cDt)` — avatars already move by their own physics while far
  bodies move by the gradient. Migration is *sliding the population across this existing fork.*
- **The cost glue is a dual-branch bolt-on.** `OceanColony.cs:1108-1175`: `LocoCostGain` Lerps an
  eval-derived `dELoco` (COT×mass×water-relative-distance) against the proxy `dragTax` burn — an
  entire branch whose only job is to bolt physics-numbers onto a non-physical mover. A live body
  deletes it: burn becomes the single actual-mechanical-work charge the `Step()` already ledgers.
- **The crown jewel is real and pure.** `SwimEval.cs:422` `Sim.Step(bool measuring)`: one fixed-Dt
  semi-implicit step — trailing-edge Lighthill reactive thrust, axial form drag, added-mass `M_eff`
  solve, COM integrate. No RNG, no wall-clock, no PhysX. **This is the redesign's substrate,
  already built Unity-light precisely so it could become the world.**
- **The genuinely-new work is also real.** `SwimEval.cs:476-479` (`_vCom.y = 0f`, "net vertical
  zeroed") and the comment at `:328` ("HORIZONTAL-cruise capability eval"): the integrator today
  measures *straight-line horizontal cruise only.* Turning/yaw, depth/buoyancy, gait-for-steering,
  and a where-to-go policy are real additions — but they are faithful-direction work that makes
  form-is-function *more* true, not scaffolding.

---

## The Four Lenses

### Lens 1 — Faithfulness & Vision (position: hybrid, confidence: high)
The recurring incoherence is a **symptom, not a detail**: the LOD/proxy structurally fights
form-is-function. The proxy collapses individual morphology to one representative genome per species
(`SpeciesSwimCache` picks a centroid-nearest rep), so two same-species bodies of different shape
swim identically — form stops being function at the individual level. `cruiseSpeed` is a *capability*,
not a realized velocity; predation is a grid-cell probability, not bodies meeting in space (the
points-system decay Principle 4 warns about). Wiring the arms race on top adds *three more knobs*
bridging the proxy gap. **But the fix is not a from-scratch rewrite** — `SwimEval` is genuine,
deterministic, energy-closing Lighthill EBT, and its `Sim.Step` is already a live per-body force
law. The redesign is to *promote that subroutine to the substrate*: more faithful AND arguably
simpler, and it delivers "loop first, no server" (Principle 6/11) more truly than the proxy — the
body IS the loop.

### Lens 2 — Feasibility & Performance (position: hybrid, confidence: medium)
On the numbers, live-EBT-per-creature is cheap: one `Step()` is ~16 segment-ops + a `SolveSym3` + a
Pose (a few thousand flops); with 2-3 substeps to honor the tuned `Dt=1/120` that is the **same
order** as the 5-8 O(N) grid passes `FarTick` already runs per creature per tick. For hundreds of
creatures: sub-millisecond. For thousands: low-single-digit ms, inside a 50 Hz FixedUpdate.
Critically, **predation is already cell-statistical O(N), not pairwise** — embodying *movement* does
not force an O(N²) blowup. So the LOD split's founding premise is almost certainly false at this
population. Two facts hold this lens to "hybrid not full-send": the bottleneck and the true
simultaneous-creature count are **both unmeasured**, and the economy is tuned live against
scalar-`e.speed` dynamics with no tests. Honest sequence: **profile first (a no-regret move and the
experiment that decides redesign), then dissolve the data tier onto the EBT substrate.**

### Lens 3 — Research & Paper (position: hybrid, confidence: medium)
The architecture's central paper-liability is precisely the untethered compromise: the running sim
contains **no live physics** — near-field avatars are kinematic puppets following the data record;
the only physics is the offline per-species cached scalar. So selection acts on a tuned aggregate
plus a precomputed re-tether — a soft target for a reviewer asking "is the emergence real or
imposed?" The redesign answers cleanly: every individual's motion integrated from its own
morphology by the same law, arms race acting on realized trajectories. The pleasant surprise: this
**strengthens reproducibility** (EBT is pure/deterministic; PhysX never could). The
**LOD-vs-embodied gap is itself a reportable finding** (proxy-vs-physics agreement) — argues for
keeping the aggregate as a measured ablation baseline, not deleting it. Real cost = re-baselining
the untested boom-bust economy.

### Lens 4 — Migration & Risk (position: redesign, confidence: medium)
The crown jewel already exists; the data tier exists *only* to avoid embodying everyone, and that
compromise spawned a whole class of glue (`SpeciesSwimCache`, the `e.speed` pipeline, the
dual-branch burn) — all deletable by a live body. **This is not big-bang:** the seam at
`OceanColony.cs:979` already separates "moves by own physics" from "moves by gradient"; migration is
sliding the population across it. Decisive caveat: the perf premise is under audit — a single live
`Step()` is cheap, but `SwimEval.Evaluate` is a 960-step episode (expensive, hence cached), so the
redesign is cheap **only if** 2 fps is grid/HUD/GC waste and population is hundreds. **Commit to the
destination, execute incrementally, measure at full population before deleting anything.**

### Where they actually agree
- **Destination:** one unified deterministic live-EBT substrate; no scalar `e.speed`, no per-species
  re-tether as the production spine.
- **Engine:** `SwimEval.Sim` is salvaged and *promoted*, not rewritten — high salvage fraction.
- **Execution:** incremental through the `IAvatar` seam; never a teardown.
- **Determinism:** preserved by routing through pure EBT, never PhysX.
- **Gate:** the perf audit must confirm the bottleneck is wasteful code, not genuine per-creature cost.
- **The one real disagreement is nominal** — whether to *call* it redesign or hybrid. Since all four
  want the embodied substrate as the spine and the aggregate retained only as an ablation, the
  honest label for the *spine* is **redesign**.

---

## Recommendation in Full

**Redesign the spine to a unified live deterministic EBT substrate; migrate to it incrementally
behind the `IAvatar` seam; retain FarTick behind a flag as an ablation baseline; gate the cutover
(and any deletion) on the perf audit confirming the pivotal insight.**

Why redesign and not continue-optimize: continue-optimize fixes the frame rate but *keeps paying the
untethered-compromise tax forever* — the proxy, the re-tether, the dual-branch burn, and three new
arms-race knobs bridging a gap that should not exist. It treats the symptom (2 fps) and preserves
the disease (form is not function at the individual level; selection acts on an aggregate). The
redesign removes both, is *more faithful and simpler*, and is affordable at this population.

Why not big-bang: the economy is boom-bust, untested, tuned live, and guarded only by a golden
master that a movement-substrate swap *invalidates by definition.* A reckless teardown would discard
a working, tuned, deterministic economy + field sim + speciation census chasing elegance. The
incremental seam-migration is the only path that escapes the sunk-cost trap in *both* directions.

---

## Redesign Sketch (concrete shape)

A single substrate; an **inversion**, not a teardown:

- **Per-creature live body.** Each creature carries a persistent EBT `Sim` state (~16 ellipsoid
  segments: `_pos/_prevPos/_rot[16]` + `_vCom` + wave phase, a few hundred bytes; single-digit MB
  for thousands), **reconstructed ONCE at birth** from `BodyGenome` (the per-tick `Reconstruct` was
  the ~10⁴ waste already fixed).
- **Live stepping.** Each FixedUpdate, 2-3 deterministic `Step()` substeps advance real position +
  velocity in continuous 3D, **replacing** the scalar `e.speed` and the `SpeciesSwimCache`
  re-tether. Realized velocity/heading/accel/pursuit *emerge* from the trailing-edge force law.
- **Energy from work.** Mechanical work the `Step()` already ledgers debits the energy budget
  directly via `SimUnits` — deleting the `LocoCostGain` dual-branch; burn = one real-work charge
  (more faithful than COT×distance).
- **Foraging stays grid.** Body samples `PlanktonField`/`OceanField`/marine-snow at its position
  (simpler than the `grazeClaim`/`snowClaim` cell-share math). The field sim is untouched.
- **Predation becomes real.** Replace the `preyMass`/`predPressure` cell-statistical encounter law
  with actual spatial encounters via a **spatial-hash neighbor query** (the plankton grid already
  gives a spatial index). The arms race is then real pursuit selecting for movement, not a grid
  probability.
- **The genuinely-new component (load-bearing).** A *steerable, persistent, foraging* EBT body.
  `SwimEval` today is horizontal straight-line cruise only (`_vCom.y=0`, vertical force zeroed), so
  this adds: yaw/gait steering toward a food/flee heading, depth/buoyancy control, and a where-to-go
  policy (driven by the same field gradients foraging samples). This is faithful-direction work.
- **PhysX demotes to render.** `ColonyAvatars`/`Swimmer`/`CreatureSkin` become pure RENDER skins
  over the EBT-driven pose — the GameObject/skin/tint pipeline is reused, no longer authoritative.
  PhysX never touches the sim; determinism preserved.
- **LOD collapses to render-only.** The data-far/physics-near *sim* split becomes a pure *render*
  LOD (cheap far creatures still run the O(parts) step; they just are not drawn). The FarTick
  aggregate is **retained behind a feature flag as the LOD-vs-embodied ablation/validation
  baseline** — a reported paper result (proxy-vs-physics agreement), not dead code.

End state: no proxy, no re-tether, no eval-vs-realized mismatch, determinism preserved, arms race
emerging from real spatial encounters. The data-server/simulator split (Principle 11) becomes
unnecessary — the body *is* the loop.

---

## Salvage List (high fraction — the hard assets survive)

- **`SwimEval` / `SwimmerSim` integrator (the crown jewel)** — body `Reconstruct`, Lighthill
  reactive-thrust / wake-power / added-mass `M_eff` solve, Lamb k-factors, and the `Sim.Step`
  integrator. **Promoted** from cached per-species evaluator to live per-creature stepper; nothing
  to rewrite, only to call live.
- **Field sim** — plankton / marine-snow / chemistry / currents / vents (`CurrentVel`). Orthogonal;
  untouched; foraging against it gets *simpler*.
- **`SimUnits` energy anchor** (sim-energy↔Joules) — the live step emits the same Joules ledger the
  cache used.
- **Genetics** — `BodyGenome`, `BodyGraph`, `Evolver`, `CreatureEvolver`, `CreatureQD`, mutation,
  speciation. Untouched; they finally express at the *individual* level once bodies are live.
- **Taxonomy / census / clade analytics** — `Taxonomy`, `TaxonomyNames`, `Clade`,
  `ColonyAnalytics`, the `[LOCO]` readouts. Still valid, now measuring realized rather than
  capability quantities.
- **`IAvatarHost` / `IAvatar` / `IAvatarFactory` seam** — the *migration vehicle* (it already forks
  at `:979`) and the render layer. Survives.
- **Determinism discipline + golden-master harness** — RNG reset, fixed-step forcing, no mutable
  static state. Transfers directly; the harness becomes a **re-baselined regression tool** (property
  survives; numbers re-capture).
- **`FarTick` aggregate** — repurposed as the LOD-vs-embodied **ablation baseline** (a finding, not
  dead code).
- **Substrate-agnostic economy knobs** — `metabolicRate`, `predGain`/`predLethality`/`carnUpkeep`,
  `carryingCap`, reproduction. Conceptually survive.

## Throwaway List (the scaffolding that existed only to avoid embodiment)

- **The scalar `e.speed` proxy pipeline** (`OceanColony.cs:486-491`): `rawSpeed` →
  `swimGain01`/`locoCoef`/`formSpeed` Lerps → `speedFloor..speedCeil` clamp. The arbitrary terms.
- **`SpeciesSwimCache` as the production re-tether** — the per-species centroid representative.
  (Lives on only as the offline measurement it began as, if used at all for validation.)
- **The `LocoCostGain` dual-branch burn** (`OceanColony.cs:1108-1175`) → a single
  actual-mechanical-work charge.
- **PhysX `Swimmer` as the authoritative SIM mover** → demoted to render-only.
- **The data-far/physics-near *sim* split as the spine** → collapses to a render LOD.
- **The grid-cell statistical encounter law** (`preyMass`/`predPressure`) as the *predation
  mechanism* → replaced by spatial proximity.
- **Proxy-coupled knobs** — `driftSpeed`/`riftSpeed`, `swimGain`/`swimBias`/`swimGainMax`,
  `speedFloor`/`speedCeil`, `reachFromSpeed`, and `Move`'s hand-integrated buoyancy/wobble.

---

## Real Risks

1. **The perf premise is UNVERIFIED — and it gates timing/scope, not direction.** The redesign is
   right on faithfulness regardless, but its *affordability* (embody the whole population live)
   depends on the audit confirming 2 fps is wasteful code, not genuine per-creature cost. A live EBT
   body is heavier per-creature than the scalar `Move`; if the cost IS per-creature O(N) work, full
   embodiment makes it WORSE. **Build the body behind the seam and measure at full population BEFORE
   deleting the data tier.**
2. **Economy re-tune is the central cost.** Movement is upstream of foraging rate, predation
   encounter rate, AND locomotion cost — the three terms the boom-bust equilibrium balances — with
   **no unit tests**, tuned live. Swapping the substrate perturbs all three at once. The determinism
   *property* survives but the golden *numbers* reset. **Budget weeks to re-stabilize.**
3. **The golden master cannot protect the destination.** A movement-substrate swap changes every
   trajectory by definition. The master de-risks the mechanical seam-refactor *steps* (extract
   seams, swap the avatar impl while the gate is narrow and population is data-tier-dominated); it
   guards the journey, not the destination, which must be re-baselined.
4. **New-component risk.** A steerable, persistent, foraging EBT body is genuinely new code
   (`SwimEval` only does straight-line measurement, vertical zeroed). Steering control + depth/
   buoyancy + continuous-space predation are load-bearing additions and must land *deterministically*
   before the LOD gate can widen.
5. **Spatial-encounter cost becomes the new O(N) center.** Pairwise pursuit would be O(N²); needs a
   spatial hash to stay affordable. Trivial at hundreds; matters at 10⁴+.
6. **Substep stability trap.** The integrator is tuned to `Dt=1/120`; naive one-step-per-FixedUpdate
   at the coarser sim dt is unstable. Substepping (2-3×) is required, not optional.
7. **Scope-creep / purity-zealotry.** "Redesign the core" can slide into a from-scratch rewrite that
   discards the determinism harness and census value. Stay a *focused surgery on FarTick
   locomotion*. And the eval IS a faithful approximation — if the numbers force a partial retreat to
   LOD as graceful degradation, take it; do not let "dissolve the proxy" become "reject all
   aggregation."

---

## Migration Path (incremental behind the seam — strongly preferred over big-bang)

1. **PROFILE FIRST.** `get_worst_cpu_frames` / `get_worst_gc_frames` at `maxAvatars=0`. A no-regret
   move under any architecture, and the experiment that decides this memo. Resolve the scale ("32k"
   = grid cells vs population) and name the dominant bottleneck.
2. **Build the deterministic STEERABLE persistent EBT body.** Wrap `SwimmerSim`; add yaw/gait toward
   a `FoodHeading` + depth/buoyancy control. Swap it in **behind `IAvatar`** in place of the PhysX
   `Swimmer`. The golden master still guards here because the gate is narrow and the population is
   data-tier-dominated. Verify determinism.
3. **Widen the gate, measuring at each step.** Progressively raise `maxAvatars` / drop `nearRadius`,
   recording fps at full population. **STOP and reassess** if per-creature cost dominates the frame.
4. **Collapse the LOD to render-only and delete the scaffolding.** Once everyone steps EBT: remove
   the `FarTick` `Move` path, `SpeciesSwimCache` (production), the `LocoCostGain` dual-branch, and
   the proxy speed pipeline. Burn = single mechanical-work charge. Replace the cell encounter law
   with the spatial-hash proximity query.
5. **Re-baseline + re-stabilize.** Re-capture the golden master on the new substrate; re-tune the
   boom-bust economy under embodied foraging/predation (the multi-week cost).
6. **Keep the safety valves.** Retain `FarTick` behind a feature flag as the **ablation baseline**;
   keep the LOD gate as a perf **graceful-degradation dial**, not deleted on day one.

---

## Decision Criteria — exactly what the perf audit must show

**CONFIRM the redesign (proceed to embody-everyone; delete the proxy after migration) iff ALL of:**

- **Scale:** the simultaneously-simulated *creature* population is **hundreds to low thousands** —
  i.e., "32k" is the field **GRID** cells, not creatures (corroborated by the live per-species
  counts of ~191-428 ⇒ total population in the low hundreds).
- **Dominant bottleneck is wasteful code:** `get_worst_cpu_frames` shows top self-time in the
  **IMGUI HUD repaint / terrain streaming / GC** (and/or an un-amortized grid tick), and `FarTick`
  at `maxAvatars=0` is a **small slice** of the frame — NOT the 500 ms.
- **Per-creature headroom:** a single live `Step()` × 2-3 substeps × ~16 segments benchmarks
  **sub-millisecond** at the real population, comfortably inside a 50 Hz FixedUpdate.

**FLIP to CONTINUE-OPTIMIZE (keep LOD/proxy, fix perf, wire the arms race on top) iff ALL of:**

- the true simultaneously-stepped population is **≥ ~10⁴**, AND
- the dominant cost is genuinely **per-creature FarTick O(N) work** (not HUD/GC/terrain) — so a
  heavier EBT body per creature makes the frame **worse**, AND
- interactions are forced **pairwise (O(N²))** such that a spatial hash cannot keep encounters
  affordable.

**PARTIAL / graceful-degradation (the migration path already supports this) if:** population is a
few thousand and embodiment is affordable for the active/visible subset but not all — keep the LOD
gate as a sim+render budget dial (embody a budget, aggregate the tail). Because the gate is never
deleted on day one, this fallback costs nothing extra to retain.

> Note: regardless of CONFIRM/FLIP, **Steps 1-2 of the migration path are no-regret** — profiling is
> mandatory under any architecture, and building the deterministic EBT body behind the seam is the
> measurement that resolves the premise. Nothing is deleted until the numbers are in.
