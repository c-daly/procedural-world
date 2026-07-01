# Physical Evolution: Capability-from-Form — Design

> **Governing rule (memory: `realism-is-the-rule`, `form-is-function-shape-is-it`):** every quantity that
> decides who eats and who is eaten must be **derived from first principles** — a physical consequence of the
> evolved body run through the substrate's physics — **as much as possible**. Free "capability genes" plugged
> into statistical formulas are the anti-pattern this design removes. Where pure first-principles derivation is
> genuinely out of reach (sensing, spatial homogeneity), we use an explicit **principled approximation**, never
> an arbitrary dial, and we label it.

## 1. Problem

The sim keeps **form out of the fitness loop** (memory: `evolvable-movement-body-graph-genetics` — "movement isn't
in the fitness loop → poor movement"). Two layers of unfaithfulness:

1. **Capabilities are free genes, not consequences of the body.** `Perception`, `F_Lateral`, `F_Electro`,
   `agility`, `bulk`(→`sizeDefense`), and `e.speed` are each evolved as an independent dial and read by
   statistical formulas. A creature evades because its `F_Lateral` gene is high — not because its body is
   physically maneuverable. Selection acts on the dials; the dials float free of shape.
2. **Interactions are statistical, not physical.** Foraging is gradient-ascent (`FoodHeading`) with a sense
   *intake multiplier*; predation avoidance is a kill-roll reduction (`risk *= 1 − (senseEvade·Perception +
   lateralEvade·F_Lateral)`) plus a speed differential and a dark refuge. **No body ever physically out-turns or
   out-accelerates another, and no prey ever steers away from a predator.** (Verified 2026-07-01 against
   `OceanColony.FoodHeading`/`Move`/the predation block; the predation-encounter-law design doc §"Well-mixed vs
   spatial pursuit" already flags this as a scoped approximation.)

## 2. Goal (A + B, co-primary)

Creatures **evolve physically**: the physical capabilities that decide ecological outcomes are derived from the
evolved morphology, and pursuit/flight is physically real where bodies are simulated.

- **A — selection at scale (data tier):** a **physics-derived capability vector** per body feeds the data-tier
  encounter/escape law, so *form* is under selection across the whole population. Free capability dials retire.
- **B — physical realization (near field):** the EBT bodies actually sense, steer toward prey / away from
  threats, and capture by physically closing contact — the visible, faithful layer.
- **Calibration:** the far-tier statistical resolution must reproduce what the near-field physical chases
  produce, or selection-at-scale drifts from the physics. This consistency is the linchpin.

Neither is optional: spatial physics can't run for thousands of far creatures (LOD: `data-far / physics-near`),
so the **proxy is the selection engine** and the **near-field physics is its faithful realization + validator**.

## 3. The shared foundation — the capability vector

A single **source of truth** both tiers express, derived from the body via `SwimEval`/the EBT `Sim`:

| Capability | First-principles derivation | Retires |
|---|---|---|
| `cruiseSpeed` | steady state: Lighthill reactive thrust = axial form drag | `e.speed` (free dial) |
| `costOfTransport` | mechanical work (P_wake + drag dissipation) / distance | — (energy price) |
| `accel` / `burst` | `dv = M_eff⁻¹·(thrust − drag)·dt` from rest (added-mass tensor) | — |
| `turnRate` / agility | steady yaw where gait thrust-moment = `Cyaw·ω²`, over `I_yaw` | `agility` (free dial) |
| `defense` | **emergent**, not stored: the above vector in the chase geometry (+ optional gape limit from mouth morphology) | `sizeDefense·bulk`, `escapeAgility·agility` |

`cruiseSpeed` and `costOfTransport` already exist in `SwimEval.Evaluate` (`SwimPerf`). `accel` and `turnRate`
are natural extensions of the **same integrator** (peak `dv` from rest; steady `ω` under the max gait-bias) — no
new physics, just new measurements off the existing `StepLive`/`Step` path, cached per species alongside the
existing `SpeciesSwimCache`.

**Two labeled first-principles boundaries ("as much as possible"):**
- **Sensing (SP-D):** detection range from *organ-size → range* scaling (a principled morphological proxy), not
  full optics/diffusion, and not a free `Perception` gene. Deferred; the least first-principles-clean piece.
- **Well-mixed far law:** mass-action kinetics is first-principles; spatial homogeneity is the approximation,
  reconciled by calibration (SP-C). The paper claim stays "kinetic encounter approximation."

## 4. Architecture

```
              evolved BodyGenome ──► SwimEval / EBT Sim (physics)
                                          │
                          derives  CAPABILITY VECTOR  (cruise, CoT, accel, turnRate)
                                          │
                 ┌────────────────────────┴───────────────────────────┐
        (A) DATA TIER (far, at scale)                     (B) NEAR FIELD (physics-near)
        proxy vector → encounter/escape law               EBT bodies steer to prey / from
        → selection on FORM; free dials retire            threats; capture on contact
                 └───────────────► CALIBRATION (SP-C) ◄──────────────────┘
                     (far statistics reproduce near-field physical outcomes)

        F3 OBSERVABILITY woven through: capability distributions, predator−prey capability
        gap, capture/escape events — the physical arms race, read from the analytics screen.
```

## 5. Sub-project decomposition (each its own spec → plan → build)

- **SP0 — Land the near-field EBT body.** Finish Task 6 of the SteerableEbtBody plan (FixedTick navRng-on-the-
  fixed-step wiring + the gated factory swap + the render client). The physical mover *and* the validator for the
  capability vector. Golden byte-identical at `maxAvatars=0`.
- **SP-core — Capability vector from form.** Derive `accel` + `turnRate` from the EBT physics (extending
  `cruise`/`CoT`); cache per species; assert the near-field EBT body's *measured* cruise/turn ≈ the eval's
  derived values (the first calibration point). Begin retiring `agility`/`e.speed`.
- **SP-A — Feed the far-tier law.** Route the encounter/escape/foraging terms through the capability vector;
  retire the remaining free capability dials → form under selection at scale.
- **SP-B — Near-field spatial pursuit & flight.** Hunters steer to sensed prey; prey steer down the local threat
  gradient; capture on physical contact — all resolved by the EBT bodies.
- **SP-C — Calibration.** The well-mixed law reproduces the near-field physical outcomes.
- **SP-D — Sensing from form.** Organ-size → detection range; retire `Perception`/`F_Lateral`/`F_Electro`.
- **F3 observability** — added incrementally with each SP, since the analytics screen is the owner's window.

**Discipline (every SP):** default-OFF gated seams (a gain per coupling), **golden byte-identical at
`maxAvatars=0` at the default**, deterministic (no RNG in the derivation; behavioral RNG on `navRng`), no async
mutation (memory: `sim-determinism-restored`). Each ramp re-measures and records a fresh baseline.

## 6. First sub-project in detail — SP-core (capability vector), on top of SP0

**SP0 (prerequisite):** land the EBT body — the already-scoped Task 6 (wiring + factory swap + render client).

**SP-core produces:**
- `SwimEval.EvaluateCaps(BodyGenome) → CapVector { cruise, cot, accel, turnRate }` — pure, deterministic,
  Unity-light; `accel`/`turnRate` measured off the existing integrator (accel = peak Δspeed over the warm-up
  from rest; turnRate = steady |ω| under the max `turnCmd` the joint range allows). `cruise`/`cot` forwarded from
  the existing `Evaluate`.
- Per-species cache entry (extend `SpeciesSwimCache`), byte-neutral until read.
- **Validation test (the first calibration point):** for a fixed genome, the near-field EBT body driven for a
  fixed window produces a *measured* cruise speed and steady turn rate within tolerance of `EvaluateCaps`'s
  derived values — proving the proxy predicts the physical body.
- **Dial retirement (gated):** `AgilityFromPhysics` / `SpeedFromPhysics` gains (default 0 = legacy dial,
  byte-identical). At gain 1, `agility`/`e.speed` read from `CapVector` instead of the gene.

**Interfaces:** consumes `SwimEval` + the EBT `Sim` (`SegRender`/pose read-outs already added). Produces
`CapVector` + cache accessor. No changes to the far law yet (that's SP-A).

**Tests:** determinism (same genome → bit-identical `CapVector`); proxy-vs-physics agreement (eval vs EBT body);
golden byte-identical at `maxAvatars=0`, gains 0.

## 7. Open questions

- **`accel`/`turnRate` measurement protocol** — burst-from-rest vs sustained; which is the ecologically load-
  bearing number for capture/escape? (Resolve in SP-core with a probe.)
- **Gape/handling limit** — is a mouth-morphology size limit needed for "defense," or does the capability vector
  alone suffice? (Defer to SP-A/SP-B; measure first.)
- **Calibration metric (SP-C)** — what statistic must far ≈ near match on: per-encounter capture probability,
  or population-level mortality rate? (Resolve in SP-C.)
