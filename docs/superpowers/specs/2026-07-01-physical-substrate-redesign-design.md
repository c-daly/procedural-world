# Physical Substrate Redesign — One Embodied Law for the Whole Ecology

**Date:** 2026-07-01
**Status:** Design (committed direction; brainstormed + adversarially reviewed). Supersedes the *gated* recommendation
in `2026-06-30-redesign-vs-continue-analysis.md` and the *two-tier + calibrate* framing in
`2026-07-01-physical-evolution-capability-from-form-design.md` (SP-C calibration is removed by the single-tier decision).
**Branch:** `embodied-substrate`.

> **Governing rules.**
> - `form-is-function-shape-is-it` / `realism-is-the-rule`: what a creature can do must EMERGE from its evolved shape run
>   through physics; the substrate must be self-consistent, lawful, learnable — the enemy is the *arbitrary/unfaithful*
>   term, not "having a parameter." Do not over-rotate into purity-zealotry.
> - **Whole-sim coherence (the "no-greedy" rule — owner, 2026-07-01):** *"Can't be greedy yet, nor can we lump all the
>   effort into one facet of one sort of creature at the expense of the whole sim."* This is a first-class constraint,
>   not a footnote. See §3.
> - `sim-determinism-restored`: deterministic, golden-gated; no async mutation; reset all RNG/static state in Start.
> - `data-server-simulator-split`: keep the deterministic core Unity-light behind provider-shaped seams so a later
>   server/asmdef split is a relocation, not a rewrite.

Line citations are to the live tree as verified 2026-07-01 by a grounding pass; **line numbers drift — trust the
symbol, re-locate the line.**

---

## 1. The decision

Promote the deterministic EBT integrator (`SwimEval.Sim`) from a per-species *measurement cache* to the **live,
per-creature world substrate**: every motile creature carries a persistent `Sim`, reconstructed once at birth, stepped
2–3 deterministic substeps per `FixedUpdate` over 3D body geometry with **horizontal-plane locomotion** (no vertical
DOF; vertical/buoyancy is STEP 2b, §4). Realized velocity, heading, acceleration, turn-rate, and pursuit all *emerge*
from the trailing-edge Lighthill force law already built. Determinism is preserved because the
substrate is pure EBT — **never PhysX**; PhysX demotes to a render skin.

This is an **inversion, not a teardown**, executed incrementally behind the existing `IAvatar` seam. The prior
"data-far / physics-near" LOD split — which existed *only* to avoid embodying everyone — collapses to a **render-only** LOD (off-camera creatures still run the identical EBT step; "far" means *undrawn*, never
a different law). The far `Move` path and its proxy scaffolding are **deleted** at SP4 — recoverable from git if a
comparison is ever wanted, but not carried forward.

**Two decisions from the 2026-07-01 brainstorm shape everything below:**

1. **One tier, and "small" is the honest scale (§2).** Perf does not gate direction; population and world size are
   config. The single-tier decision *removes* the far≈near calibration problem entirely.
2. **Whole-sim coherence over movement fidelity (§3).** The redesign serves the *entire ecology's* health and balance;
   it is not license to perfect one creature type's locomotion.

---

## 2. Why one tier — and why SMALL is the *scientifically honest* scale

The adversarial faithfulness lens produced the key reframe: **a run large enough to need the far tier is evolving under
a mongrel of two laws (embodied physics near the camera, mean-field proxy far from it) and cannot support the
form-is-function claim.** The all-embodied *small* run is therefore not a compromise — it is the *only* configuration in
which "form is function" is even true for the whole population. A run large enough to need a far tier is simply not a
valid configuration for the claim — so the hero result comes only from the all-embodied small run; no aggregate
"baseline" is kept alongside it.

This validates the owner's instinct exactly: *"I'd rather see a small version genuinely work than a big version stuck in
aggregate abstraction."* That is now load-bearing, not a convenience.

**Consequence — the single tier removes an entire risk class.** With one law there is nothing to keep in agreement, so
the old SP-C ("far statistics must reproduce near-field outcomes," previously called the linchpin) is deleted. The
scaffolding that existed only to bridge the two tiers is demoted (§7.SP4): the scalar `e.speed` proxy pipeline,
`SpeciesSwimCache` as production re-tether, the `LocoCostGain` dual-branch burn, and the grid-cell statistical predation
law.

**"Small" is a coupled tuple, never population alone (§9).** Shrinking N at full world size makes creatures physically
never meet (spatial predation would fire ~never); the fixed 256² field arrays cost ~400k writes/tick regardless of N and
dominate at small scale. So `worldSize`, field resolution, and per-guild caps co-shrink with population.

---

## 3. Governing constraint: whole-sim coherence (the "no-greedy" rule)

A movement-physics redesign's characteristic failure is to make the **pelagic undulator's swimming** exquisite while the
rest of the sim — the chemo/vent guild, sessile filter-feeders, benthic organisms, mean-field plants, the 3-tribe
trophic balance, the field/economy — is neglected or detonated. This is explicitly disallowed. Concretely:

- **The substrate is for MOTILE animals; the environment stays as it is.** Plants remain **mean-field**
  (`evolvable-movement-body-graph-genetics`); the field sim (plankton / marine-snow / chemistry / currents / vents) is
  **untouched** and is what bodies forage against. "Embody everyone" means every *motile creature*, not every organism —
  we do not grow a body for every blade of algae.
- **Non-swimmers are handled *faithfully* — but this is EARNED, not assumed.** The real guilds are photo/drifters,
  chemo/rifters, and detritus/snow (`nicheCapFrac`, `OceanColony.cs:52`); sessility is a *continuous within-guild* gate
  by carnivory, not a separate benthic guild (bottom-association isn't representable until the vertical-DOF frontier,
  §11.5). **Today sessility is a niche/trophy lookup** — `SessileGate` sets `troph==1` (vent rifter) → ~0.95 and photo →
  `Lerp` by carnivory, while `genome.sessility` is gated OFF (`sessileFromGene=0`, `BodyGraph.cs:62`). Under embodiment
  that niche gate disappears: low locomotion must instead **emerge from shape** (low `swimFreq`/`propArea` → no tail
  crossflow → thrust→0 → ~0 swim cost AND ~0 swim benefit; the eval's own L1/rigid litmus). That is faithful **only if
  the vent-rifter and photo-filterer genome populations actually carry low-thrust morphology** — if they still have
  `swimFreq>0`, naive embodiment strips the gate and charges them the real swim cost `SessileGate` zeros today
  (`dragTax`/`burnLoco·SessileGate`, `~:1116/:1155`), **starving the 12%-share chemo canary**. So this is MEASURED and
  gated (SP1 viability + SP2 cost), never asserted (§12 open question). Non-swimmers also retain a **passive
  filter-intake path** (intake ∝ local field density × filter/`propArea`, *independent of travel*) so "movement →
  foraging" never secretly requires swimming — a stationary filterer must still eat.
- **Per-guild balance is a GATE on every sub-project, not a swimmer-movement check.** The 3-guild bistable structure
  (`nicheCapFrac ≈ {0.60, 0.12, 0.30}`) is the research object (`trophic-mobility-and-balance`). Every SP validates the
  whole `[CAP]` intake/metabolism ratio *per guild* (D/R/S), the trophic transition matrix, and niche diversity — with
  the **chemo/vent guild as the extinction canary** (it holds only ~12% of carrying capacity and is spatially isolated).
  A change that makes swimmers move well but tips a guild is a **regression**, full stop.
- **Effort tracks the three couplings, not one locomotion.** The spine is scoped (§4) as the *three couplings by which
  movement enters the whole ecology* — foraging rate, encounter rate, metabolic cost — precisely so the effort lands on
  what ties movement into the whole sim's boom-bust equilibrium, not on polishing one gait.
- **Incremental, small, reversible, gated.** No mega-commits; each SP keeps the whole sim runnable and balanced (default-
  OFF gated seams; each step revertible via git). "Can't be greedy yet" = do not chase movement
  perfection or a single facet ahead of whole-sim stability.

---

## 4. Scope: the interaction spine = movement's three couplings to the ecology

**In scope now (the spine).** The three couplings by which movement is selected *through the whole ecology*:

1. **Movement → foraging.** An embodied body forages by sampling the field at its own position (heading from the same
   gradient the far `Move` used); reaching food is a physical consequence of where the body actually goes. **Low-motility
   / sessile bodies retain a passive filter-intake path** (intake ∝ local field density × filter/`propArea`, independent
   of travel distance), so this coupling never tacitly requires swimming (§3).
2. **Movement → predation (encounter).** Real spatial encounters replace the grid-cell statistical law: bodies that
   physically close contact capture; conserved energy transfer at the kill (§7.SP3).
3. **Movement → energy (cost).** Burn charges the *real mechanical work* the live step performs (a per-substep work
   ledger added to `StepLive`, §7.SP0a), replacing the `LocoCostGain` dual-branch proxy.

These three are exactly the terms the boom-bust equilibrium balances — which is why making *them* physical serves the
whole sim, and why they are the spine rather than "swimming."

**Environment (unchanged, not embodied).** Plants (mean-field), the field sim (plankton/snow/chemistry/currents/vents),
the census/speciation/taxonomy machinery, the genetics (`BodyGenome`/`BodyGraph`/mutation/speciation — which finally
express at the *individual* level once bodies are live).

**Named frontiers (queued, NOT built here — §11).** In owner-confirmed order:
1. **Sense-gene-driven sensing *quality*** (the immediate follow-on): make `Perception`/`F_Lateral`/`F_Electro` modulate
   detection *quality* (threshold, gradient noise/uncertainty), not just today's probe *radius*. This is legitimate
   evolved-modifier work, not the deeper organ frontier. **This project ships with today's radius-scaled, near-omniscient
   sensing as an explicitly-documented approximation** (owner decision 2026-07-01); SP3 hunters are near-omniscient until
   this lands.
2. **Sensing grounded in evolved organ morphology** (eye optics → range, lateral-line geometry → near-field flow) —
   needs open-ended organ evolution (unsolved).
3. **Protective coloration from optics** — crypsis (signal-vs-background under the local light field) grounds the
   predation *detection* term. Depends on 1–2.
4. **Within-lifetime learning** — the sim has none; all adaptation is genetic. A distinct axis (`core-motivation-…`).

**Out of scope entirely for now:** vertical DOF / buoyancy (STEP 2b — the substrate is horizontal-plane-only today),
feeding/jaw/filter mechanics beyond a capture geometry, defense as a stored quantity (it emerges from chase geometry).

---

## 5. Current state (grounded 2026-07-01)

**The engine exists and is faithful.** `SwimEval.cs` is a single Unity-light, deterministic file with two paths sharing
one `Sim` class (`SwimEval.cs:353`):

- **Measurement path** (`Evaluate → RunEpisode`, pure, bit-identical): reconstructs geometry (`Reconstruct`,
  `SwimEval.cs:110`), runs warmup+measure via `Sim.Step(measuring)` (`:527`), reports `SwimPerf{cruiseSpeed,
  costOfTransport, reactiveRatio}`. **Mechanical work is accumulated ONLY on this path** (`:591`, gated on `measuring`;
  `:403` "accumulated only while measuring").
- **Live path** (persistent, self-steering): `CreateLive` (`:429`) → `StepLive()` (`:702`) adds a net yaw torque and
  angular-**momentum** integration about the moving COM, with a real quadratic yaw form-drag torque `-_Cyaw·ω|ω|`
  (`_Cyaw`/`ComputeCyaw`, `:452` — already derived physics). Turning EMERGES: `_turnCmd` biases gait shape in `Pose`
  (`:471`/`:491`, guarded `_turnCmd!=0` so the measurement pose stays bit-identical). Motor policy `LatchTurnCmd` (`:632`)
  is a P-controller on the COM-travel heading error. `StepLive` forces `_vCom.y=0` (`:776`) — **no vertical DOF (2a)**.

**The body is built and unit-tested but UNWIRED.** `SteerableEbtBody : IAvatar` (`SteerableEbtBody.cs:9`) wraps a `Sim`;
`Tick(fixedDt)` (`:40`) latches the P-controller once then runs `floor(accum/Dt)` whole-Dt substeps (deterministic
2,2,3 accumulator, since eval `Dt=1/120` does not divide `fixedDeltaTime=0.02`). `EbtAvatarFactory.Make` (`:64`) builds
**no GameObject** — it reconstructs pure `Segment` data and a live `Sim`. Tasks 1–5 of the step-2a plan are in code;
**Task 6 (wiring) and Task 7 (calibration) are NOT done.**

**The seam is clean (the migration vehicle).** `IAvatarHost`/`IAvatar`/`IAvatarFactory` (`ColonyAvatars.cs:8/:16/:26`).
`ColonyAvatars.FixedTick` (`:233`, called from `OceanColony.FixedUpdate:842` **before** FarTick) is **inert** — its
non-Swimmer branch (`:240`) is an empty placeholder. `Sync` (`:187`, called from `Update:857`, variable framerate) does
the write-back `e.pos = a.Center` (`:199`) and latches `DesiredHeading = FoodHeading(e)` / `WaterVel`. The factory is
constructed at `OceanColony.cs:385` (`new SwimmerAvatarFactory(transform)` — **the swap line**). The fork
`if (!_avatars.Has(c.id)) Move(c, cDt)` (`:985`) separates "moves by own physics" from "moves by gradient." At
`maxAvatars=0` the dict is empty, `FixedTick` early-returns, and the golden is byte-identical.

**Render today is PhysX-driven (SP0b's problem).** `CreatureSkin.Build` (`CreatureSkin.cs:29`) lofts one continuous
`SkinnedMeshRenderer` whose **bones are the per-part rigidbody transforms** (`:39`) — it reads per-segment position AND
rotation, not just a root. `MaxSkins=18`. The EBT body exposes only `Center` (COM); its per-segment pose lives in
private `_pos[j]/_rot[j]`. Highlight/skin-return hard-cast to `SwimmerAvatar` (`ColonyAvatars.cs:275`).

**The scaffolding to demote (all in `OceanColony.cs`).** The `e.speed` proxy lerp stack (`~:491`), `dragTax`/`swimCostK`
(`~:1116`), the `LocoCostGain` dual-branch burn, the predation cell law (`preyMass`/`predPressure`, `bite` intake,
mortality `risk` roll), `SpeciesSwimCache` (per-species centroid re-tether). **`preyMass` is double-duty** — it is also
the prey-**sensing** field (`PreyAt`/`Sense3` → `FoodHeading`).

---

## 6. Architecture

```
        evolved BodyGenome (shape) ──► SwimEval.Sim (Lighthill EBT, pure/deterministic)
                                     │  reconstructed ONCE at birth; stepped live each FixedUpdate
                                     ▼
                 realized MOVEMENT emerges: position, heading, accel, turn-rate, WORK
                                     │
        ┌───── movement → foraging ──┼── movement → predation ──── movement → energy ─────┐
   sample field at own pos     real spatial encounter + conserved         burn = real work
   (heading = gradient)        capture-on-contact (§7.SP3)                 ledger (§7.SP2)
        └────────────────────────────┴───────────────────────────────────────────────────┘
                                     │
   Environment UNTOUCHED: plants mean-field · plankton/snow/chemistry/currents/vents · census/taxonomy/genetics
   Whole-sim GATE every SP: per-guild [CAP] i/m (D/R/S), trophic matrix, niche diversity — chemo guild = canary (§3)
   PhysX → render skin only.  NO far tier — one embodied law for all; "far" = undrawn (same physics).
```

**Migration vehicle:** flip `OceanColony.cs:385` to `EbtAvatarFactory` (behind a flag) and fill `FixedTick`'s
non-Swimmer branch (`ColonyAvatars.cs:240`). Nothing else references the concrete factory.

**Determinism discipline (hard requirements, from the adversarial pass):**

- **Dedicated EBT RNG stream.** `navRng` is a *shared* stream the whole population draws every tick (`FoodHeading` →
  `navRng.NextDouble() < c.carnivory`, `~:1402`). Embodied bodies drawing it makes the draw count *membership-dependent*
  → breaks the seed. Give EBT bodies their **own** RNG stream, reset in `Start` (the `_geneRng` precedent), and split
  `FoodHeading` so the *far*-body `navRng` roll is unchanged whether or not any body is embodied.
- **Navigation on the FIXED step.** The write-back (`e.pos = a.Center`) and the heading/water latch currently run in
  `Sync` from `Update()` (variable framerate) while the body integrates on the fixed step — a determinism hole (COM
  sampled at a framerate-dependent time; FarTick reads `e.pos` on the fixed step). Move the write-back + `FoodHeading`/
  `WaterVel` latch into `FixedTick` (before FarTick reads positions); `Sync`/`Update` keep only pure render reads.
- **Run-constants.** Pin/assert `Time.fixedDeltaTime = 0.02` in `Start` (the 2,2,3 substep pattern — and thus every
  trajectory — depends on it). Assert `Reconstruct`/`CenterOfMass` draw zero RNG (birth stays RNG-free).
- **Deterministic spatial resolution (SP3).** Resolve encounters in `pop[]` index order, never bucket-iteration order.
- **No async mutation.** Any cache/rebuild rides the fixed step with a single atomic swap.

---

## 7. Sub-project sequence (restructured by the adversarial pass)

Each SP **that changes sim behavior** carries a **whole-sim per-guild balance gate** (§3) — `[CAP]` i/m per D/R/S guild,
trophic matrix, niche diversity, chemo canary; **SP0a/SP0b carry inertness/render-only proofs** (the balance gate first
bites at SP1). Default-OFF gated seams; golden-gated against the *then-current* recorded baseline; small commits; each step is revertible via git. The order was corrected because SP2/SP3 are only coherent at *full*
embodiment and cost-before-benefit starves movement.

### SP0a — Headless embodied body (no render). *De-risk first.*
- **Add a per-substep mechanical-work ledger to `StepLive`** (fold thrust-power + drag-dissipation the loop already
  computes, as `Step` does at `:591`) and expose it on `SteerableEbtBody`. *This is a real addition, not a freebie —
  `StepLive` ledgers no work today, so SP2 cannot "just delete the dual-branch."*
- **Task 6** wiring: fill `FixedTick`'s non-Swimmer branch (latch heading/water on the fixed step, call `Tick`); flip
  the factory at `:385` behind a flag. **Task 7** calibration: derive `_maxTurnCmd` (AmpMax-bounded); keep
  `MaxOmega`/`MinSpeedSq` as numerical backstops that must never bind; **`_gainK` is honestly labeled a control-policy
  parameter (a brain-slot/frontier gap-filler), not derived physics** — the turn *rate* is real (`_Cyaw`), the *decision
  how hard to steer* is control.
- Dedicated EBT RNG stream + fixed-step navigation + `fixedDeltaTime` pin (§6).
- **Profile** at N bodies: separate steady `StepLive` cost from the **per-birth** `Reconstruct`+`LambK` (N=2048 Simpson
  per segment) cost — reproduction booms trigger simultaneous births (a spike a "steps/sec at fixed N" number hides).
  This answers "how small must small be."
- **Gate:** `maxAvatars=0` still byte-identical (flag off); whole-sim census unchanged.

### SP0b — Render skin (make it visible).
- Expose the `Sim`'s per-segment pose (`_pos[j]/_rot[j]`); pump them into `CreatureSkin` bone transforms each frame
  (the skin already reads per-bone pose). Generalize highlight + skin-return (`MaxSkins=18` pool) **behind `IAvatar`**
  so the factory swap doesn't leak the mesh pool or lose highlight on EBT bodies.
- **Gate:** render-only change; determinism untouched.

### SP1 — Full embodiment at target small scale + NEW oracle + re-stabilize.
- Establish the **"run small" coupled tuple** (§9) and raise `maxAvatars` above the live population ceiling
  (`carryingCap`) so *everyone* is embodied; short-circuit the far `Move` + mean-field paths **for this config** (part of
  the LOD collapse moves up to here).
- **Capture a NEW golden oracle** over the embodied small-world config — the reproducibility gate for SP2+. Keep
  `maxAvatars=0` golden stays valid only while embodiment is flag-off (through SP0). Add a **determinism test at `maxAvatars>0` across two `Update`
  framerates** asserting identical census (proves the clock-split fix; the old golden cannot catch this).
- **Viability calibration (whole-guild):** confirm founders (not optimized swimmers) can forage without the `speedFloor`
  (the proxy pipeline silently provided it; embodiment removes it; Task 7 turning must be calibrated first or "homing" is
  meaningless). **AND measure COT / the work-ledger for the real vent-rifter (`troph==1`) and photo-filterer
  (low-carnivory) genome populations — assert their embodied swim cost is ~0 and they eat while nearly stationary
  (passive filter-intake).** If those niches still carry `swimFreq>0` morphology, choose transitional-gate vs
  shape-emergent sessility BEFORE charging cost (§12).
- **Re-stabilize the embodied birth/death/forage economy to a known-good baseline BEFORE cost/predation** — so SP2/SP3
  each perturb ONE variable against a stable, whole-sim-balanced reference.
- **Gate:** whole-sim per-guild `[CAP]` i/m healthy at the small scale; chemo guild survives; new oracle green.

### SP2 + SP3 — The arms race, co-landed (energy cost + spatial predation).
Cost-before-benefit is a trap (movement all-cost/no-benefit → forage-starve), and both need full embodiment, so these
land together (predation-benefit ready as cost ramps).
- **SP3 (benefit, atomic):** a **separate finer spatial grid** (~10–30 u cells, reusing `GridMath.CellOf`; the 125 u
  plankton grid is far too coarse for a ~1–10 u capture radius) with an O(N) counting-sort bucket index; capture over a
  3×3 stencil; **conserved transfer in the SAME step** (predator gains exactly the prey's finite energy, once — no
  free-mint). **Capture is PURELY geometric** (reach/size/relative-speed from real kinematics); evasion stat-knobs
  (`senseEvade`/`lateralEvade`/`escapeAgility`) become frontier coefficients gated to 0, not live knobs. **Preserve a
  prey-sensing field:** keep `preyMass` on the coarse grid for `PreyAt`/`Sense3` → `FoodHeading` (hunters must still
  steer; sensing-quality-from-form is the queued frontier, so hunters are near-omniscient here — documented).
- **SP2 (cost):** burn from SP0a's real work ledger; ramp `LocoCostGain` slowly with predation-benefit live. Document the
  **turn-energy under-costing** (reactive thrust applied along nominal heading, not the bent-tail axis, `SwimEval.cs:696`)
  as a named §11 approximation — revisit only if turn-rate becomes strongly selected.
- **Gate:** whole-sim balance — no guild tip (carnivory boom watch), conservation audit (intake ≤ energy removed), dark-
  refuge/chemo survival, **sessile/rifter niches pay ~0 swim cost (not starved by a locomotion charge they can't
  avoid)**; all against the SP1 oracle.

### SP4 — Collapse LOD to render-only + finalize.
- Delete the far `Move` path and the demoted scaffolding outright: the `e.speed` proxy pipeline, `SpeciesSwimCache`, and
  the `LocoCostGain` dual-branch (the grid-cell predation law was already replaced at SP3). "Far" now survives only as a
  render distinction — an undrawn creature still runs the identical EBT step. The old aggregate law lives on in git
  history if a comparison is ever wanted; it is not carried forward.
- **Honesty:** deleting the scaffolding changes the byte-stream by design (the gain=0 `e.speed` collapses to an exact
  float expression; removing the lerp/clamp stack changes op-order). This is a deliberate **re-baseline of the embodied
  oracle**, not a regression.
- **Gate:** embodied oracle re-baselined; whole-sim **per-guild `[CAP]` i/m + trophic matrix + chemo survival** hold
  (same specificity as SP1/SP2).

---

## 8. Determinism + golden strategy

- **Two golden phases, not two tiers:** (a) through SP0 (embodiment flag OFF) the legacy `maxAvatars=0` D=39 golden holds
  — the embodied path is inert, so the migration steps are byte-checked against today's world; (b) from SP1 (everyone
  embodied) a **new full-precision embodied oracle** — fixed seed + fixed small-world config — is captured and becomes
  THE reproducibility gate for SP1–SP4. Every ramp re-baselines; a post-ramp divergence is by design, not a regression.
- **Why this suffices with no far tier:** the whole embodied run is pure/deterministic EBT — there is no PhysX to
  isolate, which is *why* `maxAvatars=0` was the isolation mechanism before and isn't needed now. Determinism is simply
  *same seed + same config → same checksum*. After SP4 there is a single embodied law; "far" is only whether a creature
  is drawn. The old aggregate law is recoverable from git if a comparison is ever wanted.
- **The gate is reproducibility hygiene, not a reward dial** (`form-is-function-shape-is-it`): default-OFF gates decide
  *whether* a coupling is active, never *how much movement is worth*.
- **Validation is full-precision** (IEEE-bit, order-independent checksum of the load-bearing per-Ent quantities), not the
  F2-rounded `[BINS]` diagnostic.

---

## 9. "Run it small" — the coupled config tuple + whole-sim guardrails

"Small" is a **tuple**, tuned together, never population alone:

| Knob | Rule / band | Why |
|---|---|---|
| population / `carryingCap` | viable band ≈ **[600, 1200]** in-editor; StepLive ceiling ≈ **1,000–1,300** bodies (Mono) | StepLive is un-amortizable per-fixed-step O(N) (~30–100× a far `Move`); below ~600 the chemo guild (12% share) risks stochastic extinction |
| `worldSize` | co-shrink: **`worldSize ≈ 32000·√(N/3000)`** (3000 = stock `carryingCap`; actual live population may be lower — observed ~191–428/species ⇒ low hundreds total; SP0a profiling fixes the real N) | holds encounter density ~constant so spatial predation actually fires; else creatures never meet |
| field resolution | add to the tuple (e.g. **128²/64²**), co-shrink with `worldSize` so cell size stays physical | fixed 256² arrays are ~400k writes/tick that DON'T shrink with N — dominant at small scale |
| substep count | **NOT a perf knob** | it is a determinism/trajectory parameter |
| headroom (`carryingCap ≥ 2000`) | move exploratory runs to **IL2CPP builds** | the editor cannot host "everyone embodied" + a diversity-rich population at real-time |

Re-check that shrinking the torus keeps the **vent/chemo niche reachable** (`sites=6` over a smaller world; needs
`larvalScatter`). Whole-sim guardrails stay armed at every scale: per-guild `nicheCapFrac`/`densityBrake`, `carnUpkeep`,
the type-II availability envelope — the law changes *who eats whom*, not the reproduction ceilings.

If per-body sensing is too costly at the target N, cache `FoodHeading` on a slower **deterministic sub-clock** (still on
the fixed clock) rather than every fixed step.

---

## 10. Faithfulness ledger (physical vs. named approximation/frontier)

**Genuinely physical (form → function):** cruise speed, cost-of-transport, acceleration, turn-*rate* (all from the
Lighthill trailing-edge thrust + axial form drag + derived `_Cyaw` yaw form-drag + momentum-integrated yaw inertia);
predation encounter + capture (geometric, from real kinematics); energy cost (from the real work ledger once SP0a lands);
non-swimmer near-zero locomotion (emergent from low-thrust shape — `swimFreq`/`propArea`→0 → thrust→0 — **provided the
sessile-niche genomes actually carry that morphology**; if not, a transitional niche sessility gate is retained until it
evolves, §12).

**Named approximations (in this project, documented):** turn-energy under-costed (thrust along nominal heading, not
bent-tail axis); SP3 hunters near-omniscient (today's radius-scaled sensing); horizontal-plane only (no buoyancy/depth —
STEP 2b).

**Named frontier gap-fillers (honestly labeled, not dressed as physics):** the *where-to-steer decision* (`FoodHeading`
gradient + the `_gainK` steering gain) is the **brain slot** — sensing-from-form is unsolved, so navigation is not yet
form-derived; senses (`Perception`/`F_Lateral`/`F_Electro`) and strategy (`carnivory`) remain evolved modifiers.

---

## 11. Named frontiers (ordered queue — NOT built here)

1. **Sense-gene-driven sensing quality** (immediate follow-on): detection threshold + gradient noise/uncertainty scaled
   by the sense genes — makes crypsis/refuge/acuity bite and de-omnisciences SP3 predation.
2. **Sensing grounded in evolved organ morphology** (optics/chemistry/hydrodynamics → range) — needs organ evolution.
3. **Protective coloration from optics** — grounds the predation detection term.
4. **Within-lifetime learning** — a distinct adaptation axis; the sim has none today.
5. **Vertical DOF / buoyancy** (STEP 2b) — pitch/heave, depth control.

Each frontier is real evolved capability arrived at over generations, merely not-yet-physical — sequenced, not
hand-waved.

---

## 12. Open questions (resolved in the sub-project specs)

- **`accel` vs `turn-rate` protocol** — burst-from-rest vs sustained; which is the load-bearing number for
  capture/escape? (Probe in SP0a/SP1.)
- **Capture geometry** — body-overlap vs strike-cone; the exact deterministic 3×3-stencil resolution. (SP3.)
- **How small, exactly** — the SP0a profile fixes the (population, worldSize, field-res) tuple for the reference run.
- **Economy re-stabilization budget** — expected multi-step; interleaved (SP1 baseline, then one variable per SP), not
  deferred to the end.
- **Shape-emergent sessility vs transitional gate** — do the current vent-rifter (`troph==1`) and photo-filterer
  (low-carnivory) genome populations actually carry low-thrust morphology (`swimFreq`/`propArea`→0 → thrust→0), so
  sessility emerges from shape? Or must the niche `SessileGate` be retained transitionally until it evolves? Resolved by
  SP0a/SP1 measurement; it decides whether embodiment can drop the niche gate without starving the chemo/filter guilds.

---

## 13. Verified file anchors (symbols; line numbers drift)

- **Engine:** `SwimEval.cs` — `Sim` :353, `Step(measuring)` :527, work accum :591/:403, `StepLive` :702, `CreateLive`
  :429, `ComNow` :509, `LatchTurnCmd` :632, `Pose` :471/:491, `_Cyaw`/`ComputeCyaw` :452, provisional consts :389,
  `Reconstruct` :110, thrust-along-heading approx :696.
- **Body/wrapper:** `SteerableEbtBody.cs` — class :9, `Tick` :40, `ClampBelowSurface` :55, `EbtAvatarFactory.Make` :64,
  coupling comment :59.
- **Seam:** `ColonyAvatars.cs` — `IAvatarHost` :8, `IAvatar` :16, `IAvatarFactory` :26, `SwimmerAvatar.Tick` :74, `Sync`
  :187, `e.pos=a.Center` :199, Make gate :200, `FixedTick` :233, non-Swimmer placeholder :240, `Has` :181, highlight
  hard-cast :275.
- **Colony:** `OceanColony.cs` — factory ctor :385, `FixedTick` call :842, `Sync` call :857, FarTick fork :985,
  `IAvatarHost` impl :1303, `FoodHeading` :1389 (navRng draw :1402), `CurrentVel` :1290, `Move` :1464/:1481, `nearRadius`
  :308 / `maxAvatars` :309, `e.speed` proxy ~:491, `dragTax` ~:1116, predation `preyMass`/`predPressure` law,
  `PreyAt`/`Sense3` :1490/:1489, `predConserve` :50.
- **Render:** `CreatureSkin.cs` — `Build` :29, bones :39, `MaxSkins=18`. `SwimmerBuilder.cs` — `Develop` :83, `BuildPart`
  :93, `builds` :118. `CreatureMeshes.cs` — `MakeSphereGO` :27.
- **Determinism harness:** `GoldenMasterDeterminismTests.cs` — `maxAvatars=0` :48, `fixedDeltaTime=0.02` pin :32. Start
  resets in `OceanColony` (`rng`/`navRng`/`ResetGeneRng`). Field grid 256²=65,536 cells, 125 u cell, `worldSize=32000`.
- **Balance/sessility:** `nicheCapFrac` (photo/chemo/detritus) `OceanColony.cs:52`; `SessileGate` +
  `dragTax`/`burnLoco·SessileGate` `~:1116/:1155`; `genome.sessility` gated off (`sessileFromGene=0`) `BodyGraph.cs:62`.
  Caps `carryingCap=3000`, `maxCount=5000`; observed live ~191–428/species (low-hundreds total).

---

**Closure.** One embodied law for the whole ecology: every motile body's motion integrated from its own morphology by the
same deterministic Lighthill force law, foraging/encounter/cost all physical, the environment and every guild kept
coherent and balanced, and the honest small-scale run as the scientifically load-bearing configuration. Frontiers
(sensing, coloration, learning, vertical DOF) are named and queued, not smuggled. The whole-sim-coherence rule (§3) gates
every step. There is no far tier — one embodied law for every motile creature, "far" meaning only *undrawn*. Moving
forward, simulating everything we can, and not looking back.
