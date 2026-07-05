# Grounded Energy-Budget Fidelity Spec — Ocean-Ecology Evolution Sim

> **Provenance:** produced 2026-07-04 by the `energy-budget-fidelity-audit` workflow (69 agents:
> 3 mapped the budget from `OceanColony.cs`/`SwimEval.cs`, 32 terms grounded against real
> bioenergetics + adversarially verified, 1 synthesized). One term (SP3 contact-capture transfer)
> errored on its schema and is covered by the SP3 grip-seize grounding instead.
>
> **Controller caveats (read before hardcoding anything):**
> - Every adversarial verify returned **CONFIRMED** (0 DISPUTED). That is *itself* a yellow flag —
>   treat the biology numbers as **directional**, re-check the specific figure before baking it into code.
> - Several magnitudes are **not calibratable** until `1 sim-second → real seconds` and
>   `grazeRate → real caloric density` are pinned. Those stay `cannot-tell`; do not fake precision.
> - `metabolicRate` (0.30 W/kg ≈ Atlantic cod SMR) and `N = 300 J/sim-energy` are **frozen
>   measurements**, never balance knobs. The bright line: never retune `N` to close a magnitude gap.

---

## Governing rule

Faithfulness to real bioenergetics is the requirement. Balance must **emerge** from faithful
energetics; it is never targeted at a tribe ratio.

## (a) The per-creature energy budget

State: `E` = labile reserve (sim-energy), `mass` = structure (sim-mass, ~250 kg each), currency
`1 sim-energy = 300 J`.

```
dE  =  Σ Intake  −  Σ Expenditure           (per tick × cDt)
       └ clamp: E ← min(E, energyCap);  death (cause 0) if E ≤ 0

INTAKE  (all Holling type-II saturating; herb = 1 − carnivory² gates plant channels)
  I_graze   = assimGraze · grazeRate · palat · [ grazeMaxIngest · (micro·feedArea·herb) · dens/(dens+grazeHalfSat) ]
  I_filter  = min( filterGain · max(0, dens − planktonRefuge) · propArea , dens − planktonRefuge )   [OFF: filterGain=0]
  I_chemoMat= ventGrazeRate · B · share · palat · fe · herb          B = flux-fed mat standing crop
  I_chemoSym= ventDirectShare · ventEnergy · share                   [proximity-share of a finite vent flux]
  I_snow    = assimSnow · snowGrazeRate · [ snowMaxIngest · (detr·feedArea·herb) · gate · snow/(snow+snowHalfSat) ]
  I_pred    = LIVE contact path: take = transferFrac · prey.energy   (on grip ≥ gripThreshold)
              legacy mean-field: huntStr · predGain · avail/(avail+4), drawn from finite pool iff predConserve>0

EXPENDITURE
  burn = metabolicRate·mass·(metBase + effUpkeep·invSum)·pressTax·carnCost·dragTax·cDt
         + Lerp(0, ΔE_loco·SessileGate, LocoCostGain)
     metBase  = 1/(1 + 0.5·eff[F_Met])
     pressTax = 1 + pressPenalty·max(0, pressure − clamp01(eff[F_Press]))
     carnCost = 1 + carnUpkeep·carnivory²
     dragTax  = 1 + swimCostK·SessileGate·propArea·swimFreq/max(mass,0.2)     [proxy — to be retired]
     ΔE_loco  = ΔWorkDone[SI J] / N                                          [SwimEval MechWork = pWake+pFin+wDrag]
  Reproduction (E ≥ reproEnergy):  E ← 0.5·E ; child seeded with 0.5·E   (symmetric fission, conserved)
  Dispersal:  childE = 0.5·E − dist·disperseCostPerM ; survives iff > 0.5

MORTALITY (non-energy hazards): predation (1), pressure-crush (2), senescence (3), lysis (4)
```

Producer base (`PlanktonField` logistic growth, sun × Beer–Lambert `exp(−depth/lightK)`, `lightK=28 m`
⇒ Kd 0.036 m⁻¹) is faithful in form; it sets the resource every intake channel draws down.

## (b) Term-by-term: sim vs real vs gap

| # | Term | Side | Sim value | Real anchor | Gap | Conf |
|---|------|------|-----------|-------------|-----|------|
| 1 | Plankton grazing (assimGraze, Holling-II) | intake | AE 0.35 | herbivore AE 0.34–0.80, canon 0.70 | faithful (low edge; → ~0.6) | med |
| 2 | Plankton primary production (logistic) | stock | growth 3.0, lightK 28 | μ ~1 dbl/day; Kd 0.03–0.05 | faithful form; magnitude cannot-tell | med |
| 3 | Passive filter-intake (filterGain) | intake | 0 (inert) | clearance ∝ gill area ∝ M^0.67 | faithful; calibrate if ramped | med |
| 4 | Chemo mat-grazing (ventGrazeRate) | intake | rate 60 | AE 0.2–0.4 × chemo GE ~0.10 | **UNFAITHFUL — mints 5–30× flux** | high |
| 5 | Direct symbiotic chemo (ventDirectShare) | intake | 0.4, flux 8 | ~10% flux→biomass | faithful (document η=1) | med |
| 6 | Marine-snow detritivory (assimSnow) | intake | AE 0.30 | detritivore AE 0.10–0.30 | faithful | med |
| 7 | Predation A — mean-field bite | intake | predGain 3, predConserve 0 | type-II, AE 0.8, conserved | **UNFAITHFUL — 1st-law mint** | high |
| 8 | Founder stock + cap | stock | 6 / 13 / 16 | reserve ∝ M; endurance days | **UNFAITHFUL — flat, inverted endurance** | med |
| 9 | Basal metabolism | expend | 0.25 (0.30 W/kg) | ectotherm SMR 0.1–1.0 W/kg | faithful coefficient | high |
| 10 | Metabolic-eff discount (metBase) | expend | 1/(1+0.5·F_Met) | proton-leak ≤ 20–30% SMR | **UNFAITHFUL — uncosted+uncapped** | med |
| 11 | Trait-investment upkeep (effUpkeep) | expend | 0.12/pt | per-organ ~6–20% BMR | faithful (unbounded tail) | med |
| 12 | Pressure/depth tax (pressTax) | expend | pen 1.5 | acute +tens%–2× | faithful form; +150% high | med |
| 13 | Carnivory upkeep (carnCost) | expend | 1+0.6·carn² | carnivore BMR +20–50% | **UNFAITHFUL — quadratic, double-imposes** | med |
| 14 | Locomotion drag-tax proxy (dragTax) | expend | swimCostK 0.3 | COT ∝ distance, not fin-area | **UNFAITHFUL FORM — standing tax** | high |
| 15 | Physical loco debit (ΔE_loco) | expend | LocoCostGain 0.05 | metabolic = mech / η(0.2) | **UNFAITHFUL — η omitted + ramped** | high |
| 16 | SP3 capture seize (grip) | intake | gripRate flat | capture ∝ specialization | **UNFAITHFUL — carnivory-independent kill** | high |
| 17 | Predation drain to prey (predConserve) | expend | 0 (off) | strict conserved transfer | **UNFAITHFUL — conservation disabled** | high |
| 18 | Reproduction fission halving | expend | 0.5 | binary fission ≈0.50 | faithful | med |
| 19 | Dispersal / larval-scatter cost | expend | 0.002/m flat | mortality exp(−M·t) | **UNFAITHFUL form** (mostly inert) | med |
| 20 | Energy cap (energyCap) | stock | 16 flat | reserve ∝ mass | **UNFAITHFUL scaling — anti-giant** | med |
| 21 | reproEnergy threshold | stock | 13 flat | output ∝ M^1.18 | **UNFAITHFUL scaling** | high |
| 22 | startEnergy (founder seed) | stock | 6 | adult reserve | avowedly-abstract (keep) | high |
| 23 | Starvation death (E≤0) | stock | implicit 0 | DEB reserve-exhaustion | faithful | med |
| 24 | Basal mass exponent | expend | mass^1.0 | Kleiber b ≈ 0.75–0.89 | **UNFAITHFUL exponent — over-charges giants** | high |
| 25 | Growth / size energetics | stock | **ABSENT** | K1 12–46% of intake; vBGF | **UNFAITHFUL — missing box** | high |
| 26 | Senescence mortality (senesceRate) | stock | 0.005 | senescers 5–20× maturity | cannot-tell (time unanchored); too aggressive | med |
| 27 | Predation transfer basis (transferFrac) | intake | 0.6 × prey.energy | AE × prey BODY calories | **UNFAITHFUL basis — harvests reserve** | med |

**Cross-cutting infidelity classes:**
1. **Non-conservation (First-Law violations)** — terms 4, 7, 17 create energy from nothing.
2. **Carnivory-independent kill** — term 16 sterilizes the photo base (the measured inverted-pyramid mechanism).
3. **Movement outside the fitness loop** — terms 14/15 charge ~4–5% of resting metabolism for swimming, with no cost-of-transport and no muscle efficiency.
4. **Flat-vs-allometric stocks** — terms 8/20/21/24/25 fight the size-continuum / giants goal and invert fasting endurance.

## (c) Prioritized fixes

### Law-fixes (code / form) — highest whole-sim leverage first

1. **Enable predation energy conservation (`predConserve` path) + assimilation/egestion.** At `predConserve=0` the mean-field bite adds energy to the predator with zero debit to prey — a First-Law violation. Route the bite through the finite prey-energy pool, debit prey, bank only AE≈0.8·take, egest (1−AE) to marine snow.
2. **Re-pin chemo mat-grazing to the vent free-energy flux.** `ventGrazeRate=60` returns ~5–30× the vent's entire chemical flux. Track mat biomass in energy units, grow by ε_chemo·flux (~0.10), credit grazers AE·(energy removed), add Holling saturation so mat-grazing yields below direct symbiosis.
3. **Scale the capture seize (grip accrual) by carnivory / derived predatory phenotype.** Flat `gripRate` gated only by binary `carnivory>0.01` lets a near-herbivore subdue prey as fast as an apex — the confirmed pyramid-inverting mechanism. Make grip += `gripRate·f(carnivory, gape/prey-size, burst)·dt` (saturating, super-linear).
4. **Retire the `dragTax` fin-area proxy** in favour of the distance-based mechanical-work ledger (`ΔE_loco` from `SwimEval` MechWork; water-relative so drift pays ~0).
5. **Add muscle chemical→mechanical efficiency divisor to `ΔE_loco`:** `ΔE_loco = ΔWorkDone/(η_muscle·N)`, `η_muscle≈0.20` (fish aerobic muscle; Webb trout 0.17–0.20), so both budget sides are chemical and loco/basal lands in the ~2–5× aerobic-scope band.
6. **Make `energyCap`, `reproEnergy`, `startEnergy` allometric (∝ mass).** Flat reserves with mass-linear burn invert fasting endurance to ~1/mass (giants starve faster). Set `energyCap = capPerMass·mass`, gate reproduction on reserve *density*, pin so the median body is byte-neutral.
7. **Add an ontogenetic growth term (DEB κ-rule).** `mass` is fixed at adult value at birth; the largest juvenile sink (K1 ~12–46% of intake) routes to nothing. Split assimilated surplus κ≈0.8 to a von-Bertalanffy mass flux, (1−κ) to a reproduction buffer, gate fission on a maturity-size threshold.
8. **Make basal mass-exponent sub-linear (hypometric), ideally emergent.** `burn ∝ mass^1.0` over-charges giants per-kg vs real `b≈0.75–0.89`. **Measure the realized exponent first**, then bend toward ~0.8 via a faithful surface-area/O2-supply mechanism — not a hardcoded ^0.75.
9. **Carnivory upkeep → linear, small.** `carnCost=1+0.6·carn²` double-counts the pyramid (already carried by conserved prey-flow) and uses a quadratic where real BMR-vs-diet is ~linear at +20–50%. Make linear (`carnUpkeep≈0.2–0.4`).
10. **Clamp and cost-couple the metabolic-efficiency gene (`metBase`).** `F_Met` is exempt from upkeep AND uncapped → a free discount that fixates. Clamp `eff[F_Met]∈[0,1]` (floor ~0.70), couple low basal to a reduced aerobic-scope ceiling (slow-vs-fast pace-of-life tradeoff).
11. **Harvest predation energy from prey BODY calories, not labile reserve.** `take=transferFrac·prey.energy` transfers whatever reserve the victim holds (decoupled from size). Harvest `AE(~0.7)·bodyEnergy(prey)` scaled by structural mass so yield tracks prey size.
12. **Replace flat distance-tax dispersal cost with mortality + derived transit metabolism.** `S=exp(−m·distance)` for the filter; energy as `basal·mass·(distance/v_disperse)` so cost reduces to the frozen basal anchor, not a new knob.
13. **(Optional) reproduction overhead κ_R≈0.9–0.95** on the fission split — real soma→propagule conversion inefficiency; gently damps boom cycles.

### Knob-settings (values only)

| Knob | From | To | Why |
|------|------|----|-----|
| `predConserve` | 0 | 1 | Turn ON conservation for the mean-field path (pairs with law-fix 1); at 0 predation is a perpetual-motion source. |
| `LocoCostGain` | 0.05 | 1.0 | Ramp mechanical-work loco charge to full so swimming enters the fitness loop; with η_muscle lands at ~2–5× SMR. Validate via `[LOCO]`; don't retune N/η to hit balance. |
| `swimCostK` | 0.3 | 0 | Retire the `dragTax` standing-tax proxy; loco is now carried faithfully by `ΔE_loco`. |
| `senesceRate` | 0.005 | 0.00013 (or 0) | Current kills at ~2.4× maturity; real senescers run 5–20×. Lower ~40× or revert to 0. Magnitude unanchored until 1 sim-sec is pinned to real time. |
| `pressPenalty` | 1.5 | 0.75 | +150% sustained tax sits above the sub-lethal acute-hyperbaric range; trim to ~+75%, leave lethal extreme to the crush term. |
| `carnUpkeep` | 0.6 / 0.4 | ~0.25 (LINEAR) | Only with the quadratic→linear law-fix; a full carnivore's residual BMR premium once loco is charged separately. Don't drop to 0.1 (herbivore band). |
| `assimGraze` | 0.35 | ~0.6 (or document 0.35) | 0.35 sits at the low edge of marine-herbivore AE (canon ~0.70). Raise if grazeRate = true caloric density; else document. |
| `filterGain` | 0 | keep 0 until calibrated | When ramped (SP2), size so effective AE ~0.5–0.7 and a canonical filterer clears < grazeDeplete/tick; add a Holling ceiling. |
| `metabolicRate` | 0.25 | **0.25 (FROZEN)** | Anchors 0.30 W/kg (cod SMR) and N=300 J/sim-energy. A measurement, not a balance knob. |

## (d) Viability metrics — confirm a right-side-up pyramid + sustained diversity has EMERGED

Run over a **seed sweep** (never a single seed); the pyramid/efficiency numbers must be **measured emergents**, not targets.

1. **Right-side-up biomass pyramid:** standing biomass decreases by realized trophic role (producer-grazers > detritivores > mixed-herbivores > carnivores), stable across seeds.
2. **Photosynthetic base survives predation:** a near-herbivorous sea (mean carnivory ~0.05) still sustains nonzero photo/plankton-grazer mix — carnivory-scaled seize no longer sterilizes producers.
3. **Emergent ecological transfer efficiency** per trophic step in the Lindeman band (~5–20%), as an OUTPUT of conserved flow + separately-charged respiration, never a single transfer knob.
4. **Energy-conservation audit passes:** per-tick Σ(predator intake) == Σ(prey debit) − egestion-to-snow; chemo-mat round-trip gain ≤ 1; zero net energy minted anywhere.
5. **Locomotion in the fitness loop:** after `LocoCostGain=1` + η_muscle, `[LOCO]` loco/basal at cruise sits ~2–5× SMR, and mean cost-of-transport DECLINES under selection (gait efficiency evolves).
6. **Fasting endurance increases with body size:** measured `energyCap/burn` rises ~mass^0.25 (or at least mass-neutral) instead of ~1/mass — a real size-refuge.
7. **Basal metabolic-vs-mass exponent emerges in [0.75, 0.90]** (log burn vs log mass), not pinned at 1.0.
8. **Viable small→large size continuum with giants present**, no artificial cap; body-mass distribution stable and broad across seeds.
9. **Sustained morphological / niche diversity:** no single-guild monoculture, no founder-guild extinction across the seed sweep; predation can rise under selection without collapsing lower levels.
10. **Trophic-mobility decoupling honored:** governors and labels key on realized diet/role; reproduction is reserve-density gated so births track food, not a flat reserve.
