# Drive-Based Motivation & Representation-Agnostic Perception — Design

> **Provenance:** brainstormed 2026-07-05 with the owner, starting from a locomotion-fidelity bench run and
> converging (through the "why does the field grid matter" thread) onto the animal's *steering* architecture.
> **Status:** Design — approved direction, pre-implementation. **Food-first**: the drive/perception seam is built in
> full; only the *food* drive is populated. Safety and space are drop-in later, not a rewrite.
> **Governing rules** (memory): `form-is-function-shape-is-it`, `faithful-animals-anchor-then-calibrate-world`,
> `core-motivation-grounded-shared-intelligence` (affect grounded in survival-selected values, not hand-tuned rewards),
> and the standing bar — *the enemy is the arbitrary/unfaithful term, not "a parameter."*
> **Citation discipline** (`cite-theories-laws-for-equations`): behavioural-ecology laws are cited inline at each term.

---

## 1. The problem

Today an embodied animal steers by a **single hardwired objective**: climb the food-density gradient
(`OceanColony.FoodHeadingFixed` → `_headings[i]` → `body.DesiredHeading` in `StepBodies`). Two faults, one animal-side
and one that only *looks* world-side:

1. **Unfaithful behaviour (animal-side).** A real animal is *not always food-motivated*, and does *not* forage by
   infinitesimal gradient ascent. It **arbitrates competing drives** — hunger, predator-avoidance, crowding — with a
   balance that shifts with internal state (Lima & Dill 1990, behavioural decisions under predation risk;
   McNamara & Houston 1986, state-dependent behaviour), and it forages by **detection / area-restricted search**, not
   gradient-following (Kareiva & Odell 1987; Benhamou 1992).

2. **Representation coupling (only *looks* world-side).** Gradient ascent forces the animal to read the field's grid at
   *sub-cell* resolution. But the 125 m field grid — a near/far-era artefact built so the *plankton field* (and abstract
   far-tier "creature = cell" statistics) were cheap — has no body-scale structure for a ~1 m embodied body, so the
   sampled gradient is degenerate (traced previously: `DensityAt` quantises → flat gradient → random walk). The animal is
   coupled to a world *implementation detail*.

The insight that collapses both: **fix the animal, and the grid stops mattering.**

---

## 2. The two decoupling moves

### 2.1 Perception is a *query*, not a grid read
The animal perceives through a **sense query** — *"what food / predator / crowding do I sense at my position, within my
range?"* — which the environment answers **however it is internally represented**. The animal is
**representation-agnostic**: it never reads a grid cell, so the field's storage (grid today, richer later) is invisible
to it. The grid reverts to its **one legitimate role** — the field's own numerics (logistic growth, graze depletion,
conservation) — and its resolution becomes a purely **world-side quality knob**, decoupled and deferrable
(`faithful-animals-anchor-then-calibrate-world`).

### 2.2 Steering is a *drive arbitration*, not one objective
The heading is the **resolution of a set of drives**, each grounded in state, not a single food term. This is the honest
"brain slot" the substrate design named as its gap-filler — made into a real, extensible seam.

Combined, these two are why the grid "won't matter": perception-as-query removes the *coupling*, and non-gradient,
drive-based steering removes the *need* for a sub-cell gradient at all.

---

## 3. Architecture

Three small, independently-testable units. All are `internal`, Unity-light where possible, deterministic, and consumed
from the existing `StepBodies` fixed-step path.

### 3.1 `Sense` — the perception interface (representation-agnostic)
A thin façade the environment implements; the animal only ever calls it. It answers *perceptual* questions, not storage
questions:

```
readonly struct Percept { Vector3 dir; float strength; }   // unit bearing to the sensed thing + a 0..1 salience; dir=0 => nothing sensed

Percept SenseFood(Ent c);        // best-sensed food within SenseRadiusOf(c), light/turbidity-gated as today
Percept SenseThreat(Ent c);      // nearest predator within sense range (from the spatial hash), scaled by own vulnerability
float   LocalCrowding(Ent c);    // conspecific density in the neighbourhood (spatial hash) -> 0..1
```

- **Backing (today):** `SenseFood` wraps the existing food read (`PreyAt`/plankton) but returns a *bearing + salience*,
  not a gradient; `SenseThreat`/`LocalCrowding` use the spatial hash (`SpatialHash.Query`, the `_predBuf` machinery) —
  **legible signals that never needed the field grid.** Swapping the food backing (analytic patches, particles, finer
  cells) later changes nothing above this line.
- **Determinism:** pure reads on the fixed step, `pop`-index order, no RNG. Any "no signal → wander" randomness lives in
  the drive (§3.5), drawn from the dedicated `ebtNavRng` with a **membership-independent draw count**.

### 3.2 `Drive` — state → `(desiredHeading, urgency)`
A drive is a pure function of the animal's state + its percepts:

```
readonly struct Motive { Vector3 heading; float urgency; }   // unit desired bearing + 0..1 drive strength
Motive Evaluate(Ent c, in Senses s);
```

`urgency` is the load-bearing term and it is **grounded in state, never a dial** (§3.4). This is the whole faithfulness
of the scheme: a drive cannot be "turned up" by an author; it rises because the animal's *situation* demands it.

### 3.3 Arbitration — resolve the drive set into one heading
Default: **urgency-weighted vector resolution**

```
heading = normalize( Σ_d  urgency_d · headingUnit_d )        // a fleeing-and-hungry animal takes an urgency-weighted compromise
```

Rationale: smooth, needs **no arbitration weights beyond the urgencies themselves** (so no free knobs), and with one
drive it reduces exactly to that drive's heading. When safety lands, imminent-threat urgency **saturates hard** (a strike
response overrides — Lima & Dill 1990), which the weighted sum reproduces once `SenseThreat` urgency is near 1; a strict
winner-take-all is the documented alternative if compromise headings ever prove unfaithful. *This choice is inert while
only food exists* (one drive), so it is settled now cheaply and revisited empirically at drive #2.

### 3.4 Grounded urgency + **evolvable** sensitivity (the guardrail)
Every urgency = `f( state , sensitivity_gene )`:

- **hunger:** `urgency = saturating( hungerGain · max(0, 1 − energy/reproEnergy) )` — rises as the reserve falls toward
  the reproduction threshold (state), scaled by an evolved sensitivity. (Marginal-value / state-dependent foraging:
  Charnov 1976; McNamara & Houston 1986.)
- **safety (later):** `urgency = cautionGain · threat.strength` — threat salience already folds proximity × vulnerability.
- **space (later):** `urgency = crowdingGain · LocalCrowding(c)` — dispersal pressure from local density
  (ideal-free intuition, Fretwell & Lucas 1970).

The **sensitivities** (`hungerGain`, `cautionGain`, `crowdingGain`) are **new heritable genes on `BodyGenome`**, appended
via the established `_geneRng` append-after-existing-draws idiom (byte-neutral while inert; precedent:
`sessility`/`tropism`/`hingeAxis`). So the *balance of motivations is selected, not tuned* — the arbitrary-term trap is
closed by construction. This is the concrete on-ramp to grounded affect (`core-motivation-grounded-shared-intelligence`):
proto-drives whose values come from survival state and whose weighting evolves.

### 3.5 The **Food** drive (first drive; grid-robust navigation)
Acts on `SenseFood(c)`, **not** a field gradient:

- **heading** = the sensed food bearing (`percept.dir`); the correlated-random-walk fallback (the current
  `FoodHeadingFixed` wander) is **drawn from `ebtNavRng` every tick *unconditionally*** (stream-stable — today's
  `StepBodies` "ALWAYS draw `ebtNavRng`" rule) and only *used* when nothing is sensed, so the draw count never depends on
  who senses food. Net: **area-restricted search** emerges — high local salience ⇒ commit toward it; none ⇒ search.
- **urgency** = hunger (§3.4).

The **navigation kernel** — pure **area-restricted search** (turn/slow where salience is high) vs **detect-and-pursue**
(head straight to the highest-salience percept) — is the one decision left to **measurement** (§8): both are grid-robust
(neither needs a sub-cell gradient); the choice is a fidelity question about *this* forager, sized by the §8 probe.

### 3.6 Emergent state-dependence (free)
Nothing special-cases "if starving." A sated animal has low hunger urgency → wanders / low-effort search / (once wired)
yields to safety and space; a starving animal has hunger urgency → 1 → committed pursuit and (later) accepts predation
risk. The behavioural gradient *falls out of the grounding* — the faithful result.

---

## 4. Determinism & gating (byte-neutral)

- **Hard gate `motiveGain` (default 0).** At 0, `StepBodies` sets `_headings[i] = FoodHeadingFixed(pop[i])` **exactly as
  today** — the drive system is not consulted, byte-identical, census + embodied goldens stay green. At >0 the heading
  comes from the arbitrator. A hard branch (not a heading-lerp — directions don't lerp meaningfully); activation is a
  deliberate golden re-baseline, per the tier345 pattern.
- **RNG discipline.** The food drive's "no signal → wander" draws `ebtNavRng` with a **draw count independent of how many
  drives/animals are active**, so the seed is stable (the `FoodHeading`/`navRng` split precedent). New sensitivity genes
  route through `_geneRng`, `&&`-short-circuited to consume **zero** draws while `motiveGain=0`.
- **Fixed-step only.** All sense queries + arbitration run in the `StepBodies` fixed pre-pass (already the serial,
  RNG-drawing pre-pass), never in `Update`.

---

## 5. Testing — enshrine the invariants as law-tests (`cite-theories-laws-for-equations`)

Pure EditMode tests on the drive/urgency helpers (the arbitration and urgency functions are pure statics):

- **Grounding monotonicity:** hunger urgency is non-decreasing as `energy` falls (Charnov/McNamara–Houston); threat
  urgency non-decreasing in threat salience; crowding urgency non-decreasing in local density.
- **State-dependence (the faithful outcome):** at high energy, food urgency < safety urgency for a given threat; at low
  energy the order flips — *without* any special-case branch.
- **Arbitration reduces correctly:** with one active drive the arbitrated heading == that drive's heading (byte-exact);
  with two, the result is the urgency-weighted bearing.
- **Gate byte-neutrality:** `motiveGain=0` ⇒ resolved heading == `FoodHeadingFixed` (guards the golden).
- **Determinism:** serial vs parallel `StepBodies` bit-identical headings on a fixed synthetic pop (guards the RNG
  pre-pass invariant).

---

## 6. Integration (code seams)

- **Steering swap:** in `StepBodies`, replace `_headings[i] = FoodHeadingFixed(pop[i])` with
  `_headings[i] = motiveGain > 0f ? Motivation.Resolve(pop[i], senses) : FoodHeadingFixed(pop[i])`.
- **Sense façade:** `Sense.*` wraps existing reads — food from the current `PreyAt`/plankton path (returned as
  bearing+salience), threat/crowding from `SpatialHash`. No new world infrastructure.
- **Genes:** `hungerGain` (+ later `cautionGain`, `crowdingGain`) appended to `BodyGenome` via `_geneRng`; defaults chosen
  so the first live food drive matches today's forage commitment at the calibration point.
- **Predation reuse:** `SenseThreat` and the eventual **safety** drive share the spatial-hash + `SenseRadiusOf` machinery
  the SP3 predation path already built (`PredationSense`/`AcquireNearestPrey`) — the flee side is the mirror of the hunt side.

---

## 7. Sequencing

1. **Now (this design):** the `Sense`/`Drive`/`Arbitration` seam + the **food** drive, behind `motiveGain=0`. Only
   `SenseFood` + the food `Drive` are *populated*; `SenseThreat`/`LocalCrowding` are the declared seam, filled in with
   their drives at step 2. Grid-agnostic, grounded, evolvable, tested. Nothing else changes; goldens hold at the default.
2. **Next drives (+1 each):** **safety** (flee; reuses the predation sensing), then **space** (dispersal). Each is one
   `Drive` + one gene + a golden re-baseline; no steering refactor.
3. **World-side, deferred:** field richness (analytic sub-cell patches tied to the currents, local-frame evaluation,
   particles) is a **world-calibration** concern behind the `Sense` façade — done *after* the animal is faithful, *if* the
   §8 measurement shows the current environment starves the query. The animal never changes for it.

---

## 8. Open questions (measurement-gated, not authored away)

1. **Food navigation kernel: area-restricted search vs detect-and-pursue.** Decide from the world-quality probe:
   *does the environment, queried through `SenseFood`, hand a body a usable food signal across its sense range?* If salience
   is patch-like and detectable → detect-and-pursue; if it is a diffuse haze → ARS on local salience. (This is the
   reframed measurement — "usable signal?", not "how flat is the gradient?", which only mattered under gradient ascent.)
2. **Arbitration form when safety lands:** urgency-weighted compromise vs winner-take-all for imminent threats. Inert
   while food-only; resolved empirically at drive #2 against a flee-fidelity check.
3. **Calibration of the default `hungerGain`** so the first activated food drive reproduces today's forage commitment at
   the anchor point before the sensitivity is allowed to evolve — a measured value, never a balance target.

---

**Closure.** The animal perceives through a query, steers by an arbitration of state-grounded, evolvable drives, and
forages by detection rather than gradient ascent — so it is faithful *and* representation-agnostic. Food is the only drive
populated; safety and space are `+1 drive` each. The field grid drops back to being the world's private numerics, and its
resolution becomes a world-calibration knob we may never need to turn. Done properly, and small.
