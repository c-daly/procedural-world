# SP2 + SP3 — Coupled Embodied Energetics (Energy-from-Work + Persistent-Pursuit Predation)

**Date:** 2026-07-02
**Status:** design (approved to plan). **Branch target:** `embodied-substrate`.
**Supersedes, for the embodied substrate:** the delivery mechanisms of `2026-06-30-energy-physical-anchor-design.md`
(SP2) and `2026-06-30-predation-encounter-law-design.md` v2 (SP3). Their **physics survives** (the `N` derivation, the
unit basis, the single-removal-channel conservation, the no-authored-reward bright line); their **abstractions do not**
(the birth/species SwimPerf cache and the well-mixed `n·σ·v_rel` mean-field were written for a two-tier data/near world
that the SP1 embodiment collapsed to **one embodied tier**).

**Parent:** `2026-07-01-physical-substrate-redesign-design.md` (§scope: movement's three couplings = foraging /
predation-as-real-spatial-encounter / energy-as-real-mechanical-work); `2026-07-02-sp1-full-embodiment-design.md`
(the embodied substrate this builds on).
**Governing memories:** `form-is-function-shape-is-it`, `realism-is-the-rule`, `instability-is-infidelity-not-a-law-to-change`,
`unexpected-results-are-leads-not-noise`, `controller-catches-systemic-mistakes`, `co-option-north-star-sea-robin`,
`trophic-mobility-and-balance`, `sim-determinism-restored`, `project-is-research-not-a-game`.

---

## 0. The one-body principle — why these two land together

In the old two-tier design SP2 and SP3 each carried their own calibration (`swimGain` for the speed law, `vScale` for the
encounter law), and the v2 predation design's sharpest warning was: *"do not tune `vScale` and `swimGain` independently — or
the encounter law and the speed law disagree about how fast a body moves."*

The SP1 embodiment **dissolves that hazard**. There is now exactly one physical `SteerableEbtBody` per creature
(`e.body`, stepped each `FixedUpdate` by `StepBodies`, `OceanColony.cs:981`), and **both** sides read it directly:

- **Energy (SP2)** debits its real accumulated mechanical work: `SteerableEbtBody.WorkDone => _sim.LiveWork`
  (`SteerableEbtBody.cs:51`).
- **Predation (SP3)** reads its real world position and speed: `Center => _sim.ComNow()` (`:74`), `Speed`/`NetCruise`
  (`:53`, `:68`).

They cannot disagree about how fast a body moves, because they interrogate the **same body**. Coupling them is therefore the
*correct* decomposition, not merely the thorough one.

**The goal, stated once:** make a body's *speed* selectively meaningful — speed wins predatory pursuits and escapes (SP3),
and speed costs real mechanical energy (SP2) — with **no authored "fast is good" term anywhere**. Fitness-for-speed must
emerge from {more food via catching prey} vs {more survival via escaping} vs {more burn via real work}. Both the benefit and
the cost are physical reads off the same EBT body.

---

## 1. SP2 — Energy from real mechanical work

### 1.1 The source is the live ledger, not a species cache

`SwimEval.Sim` accumulates a genuine SI-Joule mechanical-work ledger every live substep:

```
LiveWork += (pWake + wDrag) * Dt        (SwimEval.cs:911)
```

- `pWake` = irrecoverable shed-wake kinetic-energy power `0.5·m_t·U·W_t²` (`WakePower`, SwimEval.cs:316), SI Watts (uses
  `RhoWater = 1000`, `:60`).
- `wDrag` = axial-drag dissipation power (SI Watts).
- `Dt = 1/120 s` (`:59`), SI seconds.

→ `LiveWork` is **SI Joules**, exposed as `SteerableEbtBody.WorkDone` (`:51`), and today *"consumed by nothing"* — SP0a
built this seam expressly for SP2.

**Why the live ledger over the pre-built species cache.** The energy-anchor design's Phase 0/1 was *already implemented*
(pre-embodiment) as a species-keyed `_swimCache` blend: `dELoco = perf.costOfTransport · c.mBodyEval · |Δpos| / N`
(`OceanColony.cs:1301-1317`), gated by `LocoCostGain` (default 0 → byte-identical, `:1328`). That term uses a **cached,
straight-line** cost-of-transport times displacement; it **structurally cannot see** the work a turning/maneuvering body
actually did (yaw drag, gait transients). The live `WorkDone` ledger *is* that real integrated work. Same SI Joules → same
`/N` → **the `N` derivation is unchanged; only the source swaps.** A strict fidelity upgrade, not a recalibration.

### 1.2 The debit

```
per fixed tick, for each embodied creature c with a body:
    w_now   = c.body.WorkDone                      // cumulative SI Joules
    dW      = max(0, w_now - c.workPrev)           // this tick's mechanical work (SI J)
    c.workPrev = w_now
    ΔE_loco = dW / SimUnits.JoulesPerSimEnergy(metabolicRate)      // -> sim-energy (the SAME N as today)
    burnLoco = burnBase + ΔE_loco * SessileGate(c)                 // sessile-gated exactly like the proxy
    burn     = Lerp(burnDrag, burnLoco, LocoCostGain)              // hard-branch at gain 0 (OceanColony.cs:1328)
```

- `burnBase` = the metabolic burn without the drag factor (`OceanColony.cs:1298`), unchanged.
- `SessileGate(c)` still niche-gates the locomotion tax (~1 pelagic, ~0 vent/filter) so non-pelagic guilds are not forced
  to optimize cruise (`OceanColony.cs:1327`, `SessileGate` at `~:1621`).
- **`ΔE_loco` is sanitized finite before use** (NaN/Inf → 0), mirroring the existing guard (`:1318`).
- `c.workPrev` is new per-`Ent` state; reset on pooled reuse and on body (re)creation (see §3.1).

### 1.3 The bright line (retained verbatim in spirit)

> `N` is **DERIVED** from the basal specific metabolic rate and the mass conversion, recorded as a fixed constant with its
> arithmetic (`SimUnits`), and is **NEVER adjusted to make speed, population, or any guild balance hit a target.** If balance
> breaks, respond with the labelled **ramp** (`LocoCostGain`), never by retuning `N`.

### 1.4 Simplification: retire the species cache

Once SP2 reads the live ledger and SP3 (below) reads real per-body speeds, the `_swimCache` / `Taxonomy.SerialOf` /
`Taxonomy.CentroidOf` species-SwimPerf machinery is **unused by both sides**. It is retired at P4 (its own commit), a net
reduction in moving parts and per-birth cost.

---

## 2. SP3 — Persistent-pursuit capture-on-contact

Predation becomes a **real spatial event** between real bodies (chosen over mean-field and hybrid). It replaces, **under
`smallWorld` only**, the cell mean-field currently running there (`bite`/`preyMass[cell]`/`predPressure[cell]`,
`OceanColony.cs:1256-1389`). The legacy (non-`smallWorld`) path is untouched.

### 2.1 Detection (simple radius + dark-refuge, sense-quality deferred)

Each carnivore (`carnivory > 0.01`) senses non-carnivore biomass within `senseRadius`, **light-gated** so the deep stays a
prey refuge: `detect = lightGate(depth) · base + smell·F_smell + electro·F_Electro`, reusing the existing light gate shape
from `cAcuity`/`predPressure` (`:1092`, `:1143`). This is deliberately the **radius-scaled near-omniscient approximation**;
**sense-driven sensing QUALITY (organ morphology → acuity) is the explicitly-queued NEXT frontier**, not this step
(`physical-substrate-redesign-direction`, `co-option-north-star-sea-robin`).

### 2.2 Target lock (sticky) + pursuit + escape

- **Sticky lock.** A carnivore locks the **nearest sensed prey** (`e.preyTargetId`), and **holds the lock** until the target
  dies or leaves `senseRadius`, then re-acquires. Stickiness prevents per-tick target flip-flop and makes a coherent chase.
- **Pursuit** (reuses the P-controller): a locked carnivore's `DesiredHeading` (`SteerableEbtBody.cs:76`) points at the
  target's `Center`. The body turns toward prey via the same asymmetric-gait steering that already aims at food; **pursuit
  quality emerges from the body's real turn/accel dynamics** — form is function.
- **Escape (judgment call #1, approved).** A prey that senses a predator within `alarmRadius` adds a **predator-avoidance
  vector** (away from the nearest predator's `Center`) to its `DesiredHeading`. Escape is then a real behaviour, so "break
  contact to escape" is meaningful. Both sides steer; both move by their real bodies; the faster/more-maneuverable body wins.

### 2.3 Grip dynamics — deterministic, no RNG

```
strikeRange = reach_pred + radius_pred + radius_prey        // from reconstructed body geometry (mBody / segment extents)
each fixed tick, per locked (predator, target):
    d = |predator.Center - target.Center|
    if d <= strikeRange:  grip += gripRate   * dt
    else:                 grip -= releaseRate * dt          // DECAY, not reset (judgment call #2, approved): "wearing down"
    grip = clamp(grip, 0, gripThreshold)
    if grip >= gripThreshold:  CAPTURE(predator, target)    // hold ~1-2 s of contact converts
```

The outcome is **who holds contact, integrated over the chase** — a purely deterministic function of the two bodies'
deterministic trajectories. **No capture RNG stream** (the oracle is preserved with no new draw). A faster predator closes and
stays in range → `grip` climbs → capture; a faster prey breaks contact → `grip` decays → escape. Speed matters through the
*integral*, not a knife-edge.

### 2.4 Kill-transfer — the single removal channel (retained from v2, the sound part)

On capture:

```
predator.energy += transferFrac * victim.energy     // trophic-transfer efficiency; (1-transferFrac) is respired/lost
victim -> existing death path (RecordDeath / SinkCorpse / swap-remove / Reap)
```

Energy leaves the prey **exactly once**, at the kill. Therefore, **under `smallWorld`**:

- **Retire the free-mint `bite`** intake (`OceanColony.cs:1260`) — no more minting from `preyMass[cell]`.
- **Retire the `predConserve` per-share drain** (`:1090`) — the one-tick-stale conserved-pool machinery
  (`preyEnergy0`/`prevHuntTake`, `:283`).
- **Retire the `predPressure` mortality roll** (`:1389`) — predation deaths now happen only via capture.

Conservation statement: `Σ predator gains = transferFrac · Σ victim energies ≤ Σ energy removed from prey`, with **no path
that mints energy not removed from a specific victim**. `carnUpkeep` (`:1078`) remains the separate trophic-maintenance cost.

### 2.5 Prey pool + self-exclusion

Only **non-carnivore biomass** is prey (a committed carnivore is poor prey and cannot be pursued as food); a partial
carnivore (`carnivory ∈ (0,1)`) never locks itself. This mirrors the existing `carnivory²` predator weighting /
`(1-carnivory)` prey weighting intent (`:1092`) and the self-exclusion at `:1380`.

---

## 3. Determinism, data flow, perf

### 3.1 New per-`Ent` state (reset on pooled reuse)

- `float workPrev` — last tick's `WorkDone` (SP2 debit; §1.2).
- `int   preyTargetId` — current lock (−1 = none). Referenced by **id + alive-validation** (swap-remove safe: a dead/reused
  target id fails validation → lock drops).
- `float grip` — pursuit accumulator (§2.3).

All three are cleared where `e.body` is cleared on pooled reuse (`OceanColony.cs:545`) and initialized at birth alongside
`MakeBody` (`:644`). (Follow the `e.body` lifecycle exactly — that discipline is already correct.)

### 3.2 Spatial hash + id-order resolution

- A **uniform spatial hash** over embodied `Center`s, rebuilt each fixed tick in **Ent-id order**. Bucket size ≈ the max
  `senseRadius` so a carnivore queries its own + 8 neighbour buckets.
- Detection, lock, grip, and capture are resolved in **Ent-id order** → order-independent, replay-stable.
- **Captures are collected into a kill-list** during the id-order pass and **applied after** it (never mutate `pop` mid-
  iteration; matches the existing death discipline — `Reap` at the five death sites).

### 3.3 No new RNG; oracle re-baselined per ramp

- **No new RNG stream.** Persistent pursuit is deterministic; prey death routes through the existing death path/position. Any
  future *stochastic* behaviour (not in this design) would use `navRng`/`ebtNavRng`, never `rng`.
- **New embodied oracle baseline at each behaviour-changing ramp** (exactly like Wave 4's re-baseline discipline): re-seed
  `EmbodiedOracleTests.EXPECTED` when `LocoCostGain>0` lands (P1) and again when capture lands (P3). The **two-framerate
  test stays green throughout** (framerate-independence is invariant regardless of tuning).
- All new state advances on the **fixed step**; **no async** (respects `sim-determinism-restored`).

### 3.4 Perf

Spatial-hash build is O(n); per-carnivore neighbour query is O(local). Trivial at the ~600 embodied tuple with a carnivore
minority. `StepBodies` physics is already parallelized (`Parallel.For`, lossless); **predation resolution stays serial in
id-order** for determinism (or parallel-collect candidate contacts + serial-resolve if it ever measures hot — MEASURE first,
per `controller-catches-systemic-mistakes`).

---

## 4. The closed loop — emergent, no authored reward

- **Predator:** ↑speed/maneuver → holds contact → captures more; opposed by ↑`WorkDone` burn.
- **Prey:** ↑speed/maneuver → breaks contact → escapes; opposed by its own ↑`WorkDone` burn (and, per §2.2, by being found
  — a fast prey that flees toward open water may still be seen).
- **Cost is super-linear:** drag power ≈ `v³`, so `WorkDone`-per-time rises ≈`v³` while the predatory *benefit* is bounded
  (`grip` saturates at `gripThreshold`, capture is 0/1). A bounded, falling benefit slope crossing an unbounded, rising cost
  slope ⇒ **finite interior speed optimum**; speed cannot run away.
- **Prey two-regime → niche diversity:** bright/shallow (high detect) favours fast-escape; deep/dark (low detect) favours
  slow-cryptic. Both emerge per niche — reinforcing the dark refuge.
- **No `speedReward` / `fitnessBonus(speed)` anywhere.** Fitness-for-speed is the equilibrium of two physical pressures
  (`project-is-research-not-a-game`).

---

## 5. Phasing (one variable at a time, live-validated, small commits)

Each phase: default-OFF / identity-gated, golden-/oracle-checkable at the gate-0 state, balance-checkable live at gain>0. No
mega-commits.

- **P0 — SP2 retarget, inert.** Swap the `LocoCostGain` source from the species cache to `c.body.WorkDone` (§1.2); add
  `workPrev`. `LocoCostGain=0` → **byte-identical** (hard branch reads nothing new). Oracle/golden unchanged.
- **P1 — Ramp `LocoCostGain` 0→1.** Energy-from-work goes live. Validate per-guild `[CAP]` i/m; watch the chemo canary;
  **re-baseline the embodied oracle**; tune *the ramp*, never `N`. Measure `WorkDone`/tick vs basal (design expectation:
  comparable-to-2–3× metabolism — a *predicted consequence*, not a target).
- **P2 — SP3 detect + pursue + flee (steering only, NO capture).** Behind an `EncounterGain`/flag: carnivores lock and chase,
  prey flee. This changes trajectories → economy; validate stability + `[CAP]`. Gate-0 byte-identical.
- **P3 — SP3 grip + capture + kill-transfer.** Add the grip integral + `CAPTURE`; **retire the free-mint `bite`,
  `predConserve` drain, and `predPressure` mortality under `smallWorld`.** Conservation audit (`Σ gains ≤ Σ removed`).
  Re-baseline oracle; `[CAP]`/`[METRICS]`/`[TROPHY]` balance; verify the deep prey refuge survives.
- **P4 — Retire scaffolding + telemetry.** Retire the `_swimCache`/`SerialOf`/`CentroidOf` species-cache and the now-dead
  predation knobs; add telemetry (per-guild mean speed, **pred−prey speed gap**, capture rate, mean `grip`, regime-vs-depth).

---

## 6. The gate (Wave-4 bar, extended)

Done when, across a **seed sweep** at the ~600 embodied tuple:
- **Stable + sustained diversity** (no crash/runaway; established-species count holds) — the owner's Wave-4 bar;
- **Speed is now measurably selective** — a real **pred−prey speed gap** emerges and/or mean speed responds to predation
  pressure (the whole point: speed stopped being inert);
- **Chemo canary alive** across a sustained run;
- **Conservation audit passes** (predator gains ≤ energy removed from prey);
- **Embodied oracle green at each phase's baseline** + **two-framerate test green** throughout;
- Any *surprise* in the sweep chased to its mechanism and classified faithful/artifact (`unexpected-results-are-leads-not-noise`).

---

## 7. Task decomposition (for the plan)

1. **P0** — `Ent.workPrev`; retarget `LocoCostGain` debit to `c.body.WorkDone` increment (`OceanColony.cs:1292-1328`);
   reset `workPrev` on pooled reuse (`:545`) + birth (`:644`); gate-0 byte-identical. Oracle unchanged.
2. **P1** — ramp `LocoCostGain`; `[LOCO]`/`[CAP]` validation; re-seed `EmbodiedOracleTests.EXPECTED`.
3. **P2** — per-`Ent` `preyTargetId`/`grip`; uniform spatial hash (id-order build); detection (light-gated radius); sticky
   lock; pursuit `DesiredHeading`; prey-avoidance heading term; `EncounterGain` flag; gate-0 byte-identical.
4. **P3** — grip integral + `strikeRange` geometry + `CAPTURE` kill-list; `transferFrac` kill-transfer; retire `bite`/
   `predConserve` drain/`predPressure` mortality under `smallWorld`; conservation audit; re-seed oracle.
5. **P4** — retire `_swimCache`/`SerialOf`/`CentroidOf` + dead predation knobs; telemetry (speed gap, capture rate, grip).

---

## 8. Open concerns / honest limits

- **`WorkDone` calibration.** N was derived for `MechWork` from the one-shot `Evaluate`; the live `LiveWork` uses the *same*
  physics (`pWake+wDrag`, SI) but over the *actual* trajectory. Confirm at P1 that per-tick magnitudes land sane (measure,
  don't assume); if the live path systematically differs from the one-shot expectation, that difference is a **finding about
  the trajectory**, not a reason to retune `N`.
- **Sensing is still an approximation.** Radius + light-gate, near-omniscient within range. Sense-quality-from-organ is the
  next frontier; flag the limitation in any paper claim.
- **Well-mixed → contact is more faithful but not photoreal.** No line-of-sight occlusion, no schooling/stalking tactics, no
  sub-body hit geometry; `strikeRange` is a scalar. A principled step up from mean-field, not the end of the road.
- **Balance risk (bistable tip).** Predation + a real swim cost can tip the 3-guild balance (`trophic-mobility-and-balance`).
  Mitigate with slow ramps, per-guild `[CAP]` assertions, the chemo canary, and default-off gates — never a `speedFloor` or
  an authored reward.
- **`transferFrac` is an economy knob**, tuned live for balance (like `grazeRate` et al.), *not* the anchor — the anchor is
  `N` (metabolic sink). Keep them distinct.
- **Prey-flee doubles the sensing cost** (prey now also query neighbours). Fold prey-avoidance into the *same* spatial-hash
  pass (one build, both roles read it) to keep it O(n).

---

## 9. Relevant files (verified cites)

- `Assets/ProceduralWorld/Scripts/Life/SwimEval.cs` — `LiveWork` field `:438`, ledger `LiveWork += (pWake+wDrag)*Dt` `:911`,
  `WakePower` `:316`, `RhoWater=1000` `:60`, `Dt=1/120` `:59`.
- `Assets/ProceduralWorld/Scripts/Life/SteerableEbtBody.cs` — `WorkDone` `:51`, `Speed` `:53`, `NetCruise` `:68`,
  `Center` `:74`, `DesiredHeading` `:76`, `Tick`/`StepLive` loop `:83-95`.
- `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — `LocoCostGain` header `:106-110`, loco-cost branch `:1292-1328`,
  `dELoco = work / SimUnits.JoulesPerSimEnergy(metabolicRate)` `:1317`, gate-0 else branch `:1330-1333`, proxy `dragTax`
  `:1288`; predation: `preyMass`/`predPressure` `:282`/cleared `:1062-1063`, `preyMass[cell]+=c.mass` `:1084`, `predPressure`
  `:1092`, free-mint `bite` `:1260`, `predConserve` gain `:1265`/drain `:1090`, mortality `risk` `:1389`, `predConserve`
  `:55`, `predKillBoost` `:56`; `StepBodies` fork `:981`, Move gating `:1139`, `SessileGate` `~:1621`; `e.body=MakeBody`
  `:644`, pooled reset `:545`, `smallWorld` `:324`.
- `Assets/ProceduralWorld/Scripts/Life/Ent.cs` — `internal SteerableEbtBody body;` (+ new `workPrev`/`preyTargetId`/`grip`).
- `Assets/ProceduralWorld/Scripts/Life/SimUnits.cs` — `JoulesPerSimEnergy(metabolicRate)` (the derived `N`).
- `Assets/ProceduralWorld/Tests/EmbodiedOracleTests.cs` — re-baseline `EXPECTED` at P1 and P3; two-framerate test stays green.
