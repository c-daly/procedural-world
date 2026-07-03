# Gait-Amplitude Floor Removal — Design (emergent, form-is-function)

**Date:** 2026-07-02
**Status:** design (approved to implement inline). **Branch:** `embodied-substrate`.
**Prerequisite for:** SP2 (energy-from-work) — the loco cost cannot be a *reducible* selective gradient until gait
efficiency is evolvable. **Parent finding:** `[[gait-amplitude-floor-blocks-efficiency-evolution]]` (memory).
**Governing:** `[[form-is-function-shape-is-it]]`, `[[instability-is-infidelity-not-a-law-to-change]]`, `[[realism-is-the-rule]]`.

---

## 1. Problem

`SwimEval.cs:173` (mirrored from `SwimmerBuilder.cs:133`) floors every joint's gait amplitude:

```
ampDeg = hasJoint ? Mathf.Clamp(jAmp + AmpBias(20), AmpMin(32), AmpMax(58)) : 0f
```

So the entire `jAmp` gene range collapses into **32–58° per joint** — even a genome asking `jAmp=0` is forced to 32°.
Across 4–5 joints that is a composite tail-beat ~0.5 body-length (4–6× biological ~0.2 L), and since wake power ∝
amplitude², it drives the live loco cost to ~40–60× basal (adversarial audit, 2026-07-02, high-conf). **Critically,
`jAmp→0` is still floored, so gait efficiency is genetically inaccessible — selection can never evolve a gentle
efficient cruise.** The `WorkDone` ledger is SI-correct; it faithfully charges an unfaithful, non-evolvable thrash.

## 2. Fix (emergent — remove the floor, impose nothing)

`SwimEval.cs:173`:

```
new: ampDeg = hasJoint ? Mathf.Clamp(jAmp, AmpFloor(0f), AmpMax(58f)) : 0f
```

Drop the `+20` bias and the 32° floor; keep 58° as the physical joint cap; `AmpFloor = 0` (a body **may** choose not
to undulate — a valid drifter; the EBT handles 0 amplitude). Now `jAmp∈[0,55]` maps **directly** to `ampDeg∈[0,58°]`.

**Why nothing else is imposed:** per-joint amplitude is already an evolvable gene (`PartGene.jAmp`), and
`phase = -depth·swimWave` already makes a head→tail traveling wave. So the head→tail **amplitude taper emerges** from
per-joint `jAmp` under selection (anterior joints → low, posterior → high), and **size-allometric frequency emerges**
from the body-level `swimFreq` gene under the same loco-cost pressure (`Vt∝L·ω`, so big/fast bodies pay more). The floor
was the *only* thing blocking all of it. This is the purest test of form-is-function: efficiency evolves once (and only
once) movement costs energy — not because an envelope was hand-authored.

## 3. Decisions (owner-approved 2026-07-02)

- `AmpFloor = 0` (allow pure drift / no undulation).
- Keep `AmpMax = 58°` (physical joint cap).
- **Founder `jAmp` range: UNCHANGED for now** (`8 + 32·F(r)` → `[8,40]`). Rationale: after the clamp fix these already
  map to `ampDeg∈[8,40°]`, spanning gentle→moderate, so selection has low-amplitude variation immediately. Widening to
  `[~2,40]` is an **optional clean follow-up** — deferred because it changes `jAmp` *values*, which feed the genome
  fingerprint/speciation and could additionally re-baseline the D=39 golden; the clamp change alone re-baselines only
  the embodied oracle. Keep the two changes separate + attributable.
- `SwimmerBuilder.cs:133` mirror: update **only if** an active path still uses `SwimmerBuilder` (the embodied substrate's
  physics is `SwimEval.Sim`; `SwimmerBuilder` is the legacy PhysX-avatar builder). Verify during implementation.

## 4. Determinism / re-baseline scope

Pure `SwimEval` change — no RNG, no `Time.*`, no mutable static state. It shifts `ampDeg` → `cruiseSpeed`/`COT` and the
live `StepLive` trajectory:
- **Embodied oracle (`0x53727248`, smallWorld):** re-baselines (StepLive uses `ampDeg`). Re-seed `EmbodiedOracleTests.EXPECTED`.
- **D=39 golden (`maxAvatars=0`):** expected UNCHANGED — it uses `swimProxy` for movement, which explicitly excludes
  `jAmp/jFreq/jPhase` (`BodyGraph.cs:251`), and the clamp change does not alter any `jAmp` gene value (so
  genome-fingerprint/speciation is untouched). **Verify** (run it) rather than assume; if the species-cache one-shot
  `Evaluate` feeds the gain-0 census somehow, re-baseline it too.
- Two-framerate embodied test stays green (framerate-independence is invariant).

## 5. Validation (the form-is-function check)

Beyond determinism, confirm the FIX did its job: **`COT` now varies across the `jAmp` range.** Before, the floor
collapsed all bodies into 32–58° → ~uniform COT; after, a low-`jAmp` body should show low COT (efficient) and a
high-`jAmp` body high COT (thrash). That gradient IS "efficiency is now evolvable." Live probe: sample per-body
`NetCruise`/COT vs the body's mean `jAmp` (or an EditMode probe evaluating two genomes: low-jAmp vs high-jAmp → distinct COT).
Also confirm the population still swims adequately (gentler default gait → lower cruiseSpeed, but food-limited so fine).

## 6. Scope boundary

This design is ONLY the amplitude-floor removal. The **M_eff sim-vs-SI mass-mix** fix is the next step (owner sequence:
gait → M_eff → re-measure `[LOCO]` → build the SP2 cost structure). Do NOT retune `N`/`B_spec`/`KgPerSimMass` (the
SI→sim-energy conversion is verified correct).

## 7. Relevant files

- `Assets/ProceduralWorld/Scripts/Life/SwimEval.cs:69` (Amp consts), `:173` (the clamp), `:545` (`Pose`: `theta = ampDeg·sin(w·t+phase)`).
- `Assets/ProceduralWorld/Scripts/Life/SwimmerBuilder.cs:133` (mirror — verify if live).
- `Assets/ProceduralWorld/Scripts/Life/BodyGraph.cs:111` (founder `jAmp = 8+32F`), `:149` (mutation `clamp(jAmp+J,0,55)`), `:251` (swimProxy excludes jAmp).
- `Assets/ProceduralWorld/Tests/EmbodiedOracleTests.cs` (re-seed `EXPECTED`).
