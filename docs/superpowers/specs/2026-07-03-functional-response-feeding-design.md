# Functional-Response Feeding — Design

**Date:** 2026-07-03
**Status:** design → implementing
**Scope:** the plankton- and snow-grazing energy economy in `OceanColony.cs` (the base of the food web).

## The infidelity being fixed

Feeding in the sim was three separate unphysical choices, and the population **boom** and the
conservation-rewrite **extinctions** were the same defect seen from different sides:

1. **Eating was two independent knobs.** Energy gained (`grazeRate·grazeable`) and biomass removed
   (`grazeImpact·grazeable`) used *different* coefficients. In reality feeding is **one act**: remove
   Δ biomass ⇒ gain `assim · caloric_density · Δ` energy (assim < 1). Decoupling them let the modeller
   set depletion and energy independently — the boom is depletion set arbitrarily tiny (0.04) while
   energy flows freely, so a patch "supports" ~8000 nibblers.
2. **The consumption rate was not derived from the body.** `grazeImpact` was a flat 4%/tick regardless
   of mouth, filtration surface, or size. A real grazer's intake rate is set by its **form** (gape /
   filter area × encounter), saturating at gut throughput. The 8000-nibbler equilibrium is the
   fingerprint of an arbitrary appetite constant, not ecology.
3. **A later "fix" fed grazers only the production flux.** Real grazers crop the **standing stock**;
   a field at carrying capacity has ~zero net growth but is full of food. Flux-only intake is zero on
   a capped field → every founder starved (the extinctions).

**What is already faithful (untouched):** logistic production driven by **sunlight** (external energy),
net growth → 0 at cap, and grazers gaining biomass-stored solar energy (not a conservation violation;
the only real constraint is `gain ≤ caloric_content × biomass_eaten`).

## The faithful model — one coupled, form-derived, saturating act

For each grazer, per tick, on the **standing** edible density `D` at its depth-band:

```
capacity      = micro · feedArea · herb                     // form-derived feeding capacity (gape × herbivory × grazing weight)
intakeBiomass = maxIngest · capacity · D/(D + halfSat) · cDt // Holling type II: encounter-limited low D, gut-limited high D
intakeBiomass = min(intakeBiomass, D)                        // never remove more than is present
deplete field by intakeBiomass                               // the SAME biomass leaves the field
energyGained  = assim · caloricDensity · palat · intakeBiomass // one act also yields energy; assim<1 ⇒ conserved
```

Why each failure mode dissolves:
- **Coupled:** one `intakeBiomass` both depletes and feeds — energy and depletion can no longer diverge.
- **Form-derived rate:** `capacity` comes from the body; `maxIngest` is a real gut-throughput constant.
  The number of grazers a patch supports = production ÷ *real* per-capita intake → a sane, bounded number.
- **Saturating (Holling II):** per-capita intake is bounded above (gut) and → 0 smoothly as `D` → 0, so
  the field self-limits — **no arbitrary refuge needed**.
- **On the standing stock:** grazers crop the accumulated biomass, so founders bootstrap on a capped field.
- **Self-regulating:** crowding depletes the shared cell within a tick (sequential `Deplete` is immediate),
  so later grazers see lower `D` → lower intake → density regulation with no `grazeClaim`/`pshare` machinery.

## Parameters

| symbol | field | meaning | start |
|---|---|---|---|
| caloricDensity | `grazeRate` (reused, =15) | energy per unit plankton biomass (solar energy stored) | 15 |
| assim | `assimGraze` | assimilation efficiency (<1; rest egests as snow) | 0.35 |
| maxIngest | `grazeMaxIngest` (**new**) | max biomass ingested per unit capacity per unit time (gut throughput) | 1.0 |
| halfSat | `grazeHalfSat` (**new**) | density at half-max intake (foraging affinity) | 0.1 |

Snow/detritivory mirrors this with `snowGrazeRate` (caloric density, =2), `assimSnow` (0.3),
`snowMaxIngest`, `snowHalfSat`, `capacity = detr·feedArea·herb`, and the dark `gate` retained.

## Removed / superseded

- Flux-based intake (`GrowthAt`-share) — grazers eat the stock, not the increment.
- `planktonRefuge` subtraction — superseded by the Holling half-saturation (feeding uses `dens` directly).
- The decoupled `grazeImpact` / `snowImpact` depletion coefficients (already removed).
- `pshare`/`grazeClaim` in the plankton path — sequential depletion handles sharing.

## Determinism & tests

- No new RNG; pure arithmetic → deterministic. The embodied oracle + `Life_census` golden **will** move
  (the economy trajectory changes by design) → re-baseline (user-run) once the equilibrium is accepted.
- `EbtBody`/`SwimEval` goldens are unaffected (feeding is OceanColony, not the swimmer).

## Tuning plan (measure-first)

1. **Bootstrap:** confirm founders are fed at a full field (`energyGained > metabolism ≈ 0.25/tick`).
2. **Bound:** confirm the drifter population plateaus (production ÷ per-capita intake), not 8000, not 0.
3. **Healthy equilibrium:** tune `maxIngest` / `planktonGrowth` (real productivity) for a living,
   bounded, multi-guild sim; accept whatever number the physics yields (no target pop).
