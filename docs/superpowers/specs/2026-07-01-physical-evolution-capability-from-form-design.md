# Physical Evolution: Movement Routed Through Form — Design

> **Governing rule (memory: `realism-is-the-rule`, `form-is-function-shape-is-it`):** every quantity that decides
> who eats and who is eaten should be modelled from the **first principles of whatever discipline fits** — physics
> first, but fluid dynamics, chemistry, optics, biomechanics, information theory as appropriate — **wherever we
> can**. Where we can't yet, we use an **appropriately rational generalization** (an evolved modifier gene is one
> such), never an arbitrary term, and we **name it as a frontier** to ground later when a discipline lets us.
>
> **Evolved genes are legitimate.** They are modifiers arrived at over generations, never hand-set. "Dial" is the
> wrong word for them. The only concern this design addresses is whether an evolved capability is **coupled to
> the evolved form** or **floats free of it**.

## 1. Problem

Form is kept out of the fitness loop (memory: `evolvable-movement-body-graph-genetics` — "movement isn't in the
fitness loop → poor movement"). Two issues:

1. **A capability can float free of form.** `agility`, `e.speed` evolve as *dedicated genes running parallel to
   the body* — a creature can carry an agility value its shape does not physically afford. This is not "a dial"
   (it is evolved, earned); the problem is that it is **decoupled from morphology**, so selection on the
   capability need not be selection on shape.
2. **Interactions are statistical, not physical.** Foraging is gradient-ascent (`FoodHeading`) with a sensory
   *intake multiplier*; predation avoidance is a kill-roll reduction (`risk *= 1 − (senseEvade·Perception +
   lateralEvade·F_Lateral)`) plus a speed differential and a dark refuge. **No body physically out-turns or
   out-accelerates another, and no prey steers away from a predator.** (Verified 2026-07-01 against
   `OceanColony.FoodHeading`/`Move`/the predation block; the predation-encounter-law doc §"Well-mixed vs spatial
   pursuit" already flags this as a scoped approximation.)

## 2. Goal (A + B, co-primary)

**Movement is routed through the evolved structure:** shape genes evolve, and the physics (fluid dynamics) turns
that shape into speed / acceleration / turn-rate / cost — so the movement capability **cannot exceed what the
morphology physically affords**. This is not "less evolved" — the shape is evolved; the capability is just routed
*through the form* instead of down a parallel gene. Everything we can model through its discipline, we model; the
rest stays an honest evolved modifier.

- **A — selection at scale (data tier):** form-derived movement feeds the data-tier encounter/escape law, so
  *form* is under selection across the whole population (LOD: physics can't run for thousands of far bodies).
- **B — physical realization (near field):** the EBT bodies actually sense, steer toward prey / away from
  threats, and capture by physically closing contact — the visible, faithful layer.
- **Calibration:** the far-tier statistics must reproduce the near-field physical outcomes, or selection-at-scale
  drifts from the physics. This consistency is the linchpin.

The proxy is the selection engine; the near-field physics is its faithful realization **and** its validator.

## 3. Movement, routed through form (what the physics gives us)

Derived from the evolved body via `SwimEval` / the EBT `Sim` — **movement only** (no claim to cover sensing,
defense, or anything else):

| Quantity | First-principles derivation (fluid dynamics) |
|---|---|
| cruise speed | steady state: Lighthill reactive thrust = axial form drag *(exists in `SwimEval.Evaluate`)* |
| cost of transport | mechanical work (shed-wake power + drag dissipation) / distance *(exists)* |
| acceleration / burst | `dv = M_eff⁻¹·(thrust − drag)·dt` from rest (added-mass tensor) |
| turn-rate | steady yaw: gait thrust-moment = `Cyaw·ω²`, over `I_yaw` |

`accel` and `turn-rate` are new *measurements* off the **same** integrator that already yields cruise/CoT — no new
physics. With these, `e.speed` and `agility` become **consequences of the evolved form**, not parallel genes.
**"Defense" is not a stored quantity** — it emerges from this movement in the actual chase geometry (can you
accelerate/turn away faster than the pursuer closes), plus at most a gape/handling limit derivable from mouth
morphology.

## 4. What stays an evolved modifier (appropriately rational generalizations)

Legitimate evolved genes we cannot yet ground in a discipline — kept, read by the ecology as-is, **named as
frontiers**, not apologized for:

- **Senses:** `Perception`, `F_Lateral`, `F_Electro` (detection / evasion). Grounding them (sensory-organ
  morphology → range, via optics / chemical diffusion / near-field hydrodynamics) requires **open-ended organ
  evolution**, which is unsolved (see §9). Until then they are evolved modifiers.
- **Strategy genes:** `carnivory`, etc. — behavioral strategy is legitimately genetic.

These are evolved, earned over generations — not dials — merely not-yet-physical.

## 5. Config coefficients (the actual hand-set terms — a separate category)

`metabolicRate`, `predLethality`, `senseEvade`, `lateralEvade`, `sizeDefense`, `huntBase`, `forageSense`, … are
**developer-set** values, distinct from any creature's evolved genes. Minimize or ground them where a discipline
permits; keep the ones that are honest environmental / physical constants.

## 6. Architecture

```
              evolved BodyGenome (shape) ──► SwimEval / EBT Sim (fluid dynamics)
                                          │
                       derives  MOVEMENT  (cruise, CoT, accel, turnRate)  — routed through form
                                          │
                 ┌────────────────────────┴───────────────────────────┐
        (A) DATA TIER (far, at scale)                     (B) NEAR FIELD (physics-near)
        form-derived movement → encounter/escape         EBT bodies steer to prey / from
        law → selection on FORM                           threats; capture on contact
                 └───────────────► CALIBRATION (SP-C) ◄──────────────────┘
                     (far statistics reproduce near-field physical outcomes)

        Senses / strategy = evolved modifiers, read by the law as-is (grounded later, §9).
        F3 OBSERVABILITY woven through: form→movement distributions, predator−prey movement
        gap, capture/escape events — the physical arms race, from the analytics screen.
```

## 7. Decomposition (each its own spec → plan → build)

- **SP0 — Land the near-field EBT body.** Finish Task 6 (FixedTick navRng-on-the-fixed-step wiring + gated
  factory swap + the render client). The physical mover *and* the validator for form-derived movement.
- **SP-core — Movement from form.** Derive `accel` + `turn-rate` from the EBT physics (extending cruise/CoT);
  cache per species; make `e.speed`/`agility` read from the form-derived values (gated). Validate: the near-field
  body's *measured* movement ≈ the derived values.
- **SP-A — Feed the far-tier law.** Route the encounter/escape/foraging speed & agility terms through form-derived
  movement → form under selection at scale.
- **SP-B — Near-field spatial pursuit & flight.** Hunters steer to sensed prey; prey steer down the local threat
  gradient; capture on physical contact — resolved by the EBT bodies.
- **SP-C — Calibration.** The well-mixed law reproduces the near-field physical outcomes.
- **SP-D — Sensing from form (frontier).** Organ-morphology → detection range, if/when organ evolution is worked
  out (§9). Until then senses stay evolved modifiers.
- **F3 observability** — added incrementally with each SP; the analytics screen is the owner's window.

**Discipline (every SP):** default-OFF gated seams (a gain per coupling), **golden byte-identical at
`maxAvatars=0` at the default**, deterministic (no RNG in derivation; behavioral RNG on `navRng`), no async
mutation (memory: `sim-determinism-restored`). Each ramp re-measures and records a fresh baseline.

## 8. First sub-project in detail — SP-core (movement from form), on top of SP0

**SP0 (prerequisite):** land the EBT body (Task 6 — wiring + factory swap + render client).

**SP-core produces:**
- `SwimEval.EvaluateMovement(BodyGenome) → { cruise, cot, accel, turnRate }` — pure, deterministic, Unity-light;
  `accel`/`turnRate` measured off the existing integrator (accel = peak Δspeed over the warm-up from rest;
  turnRate = steady |ω| under the max `turnCmd` the joint range allows). cruise/CoT forwarded from `Evaluate`.
- Per-species cache entry (extend `SpeciesSwimCache`), byte-neutral until read.
- **Validation (first calibration point):** for a fixed genome, the near-field EBT body driven for a fixed window
  produces measured cruise & steady turn within tolerance of the derived values — proving the form→movement
  derivation predicts the physical body.
- **Gated coupling:** `SpeedFromForm` / `AgilityFromForm` gains (default 0 = legacy gene, byte-identical). At
  gain 1, `e.speed` / `agility` are read from the form-derived movement instead of the parallel gene.

**Tests:** determinism (same genome → bit-identical movement); form-vs-physics agreement (derived vs EBT body);
golden byte-identical at `maxAvatars=0`, gains 0.

## 9. Named open frontiers (out of scope — not solved here)

- **Open-ended organ evolution** (sensing especially): grounding senses in evolvable morphology is unsolved.
  Senses stay evolved modifiers meanwhile (§4).
- **Within-lifetime learning / experience:** the sim has *none* — all adaptation is genetic (across generations).
  Learning is a distinct axis (an individual improving through its life), aligns with the cognition/embodiment
  thread (memory: `core-motivation-grounded-shared-intelligence`), and is named here, **not built**.

## 10. Open questions (resolved in the sub-projects)

- **`accel`/`turn-rate` protocol** — burst-from-rest vs sustained; which is the ecologically load-bearing number
  for capture/escape? (Resolve in SP-core with a probe.)
- **Gape/handling limit** — needed for "defense," or does form-derived movement in the chase geometry suffice?
  (Defer to SP-A/SP-B; measure first.)
- **Calibration metric (SP-C)** — far ≈ near on per-encounter capture probability, or population mortality rate?
