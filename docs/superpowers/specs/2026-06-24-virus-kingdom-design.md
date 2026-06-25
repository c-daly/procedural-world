# Virus Kingdom — Design (PARKED 2026-06-24)

**Status: designed, NOT built.** Owner: *"Save the design for now. I'll come back to it later."*
Source: design workflow `w7jg0bvc8` (4-lens investigation + synthesis). Builds on the
food-governed + Stage-2 deep-microbe sim (see `planet-simulation-direction` memory).

**Goal.** A rich, evolvable virus kingdom — host-specific **coevolving viruses** across
plankton AND animals — delivering three real-ocean roles, each of which fits the sim:
1. **Kill-the-winner** → maintains diversity (the answer to the recurring MONOCULTURE collapse).
2. **Viral shunt** → lysed hosts become marine snow → feeds the deep (alongside the fecal pump).
3. **Host-virus coevolution** → a virus "key" vector matches a host "lock" vector → an arms race
   (the trait × field × matching ethos, same shape as crack↔tough).
Hard constraint: viruses are ~10× the microbes → **never entities**; model as coevolving FIELDS,
amortized on the existing harness.

## OWNER DECISIONS (resolved — use these when building)
- **Aggressiveness: MODERATE.** Steady lysed ~0.5× the senescence flux; `[PLANT]` top-5 fracs
  flatten from ~[80,12,5] toward ~[35,28,20]; Shannon index rises clearly without collapse.
- **Mortality: ADDITIVE** (ship this). Lysis is a new death source on top of existing mortality.
  Add the optional `lysisShare` (replace-a-fraction-of-senescence, turnover-conserving) ONLY if
  the additive ramp proves boom-bust-prone on the food-governed pop.
- **Key richness: FULL 6-allele** coevolving `vkey` over host antigens {light, structure, tough,
  toxic, chemo, hetero} — the direct PlanktonField mirror, observable arms race. ~9MB. (Droppable
  to 3 antigens {tough,toxic,light} only if perf/memory is tight.)
- **Sequencing: land PLANKTON-virus fully first** (verify kill-the-winner + shunt + coevolution)
  BEFORE enabling the animal loop. Lower-risk; it's the direct monoculture fix.

## Architecture — TWO separate coevolving fields, one shared marine-snow shunt
Separate because the host classes differ (plankton genotype lives IN the grid; animal genotype
lives in entities) and viruses are host-specific (a unified key would fuse the two economies into
one oscillator). Cross-kingdom richness comes from BOTH shunting into the same snow.

### Plankton-virus = `VirusField.cs` (new), a direct mirror of `PlanktonField`
Same N=256 × N × B=5 grid; flat arrays sized cb = Cells*Bands:
- `vload[cell*b+band]` — standing viral concentration (the abundance / predPressure analogue).
- `vkey[(cell*b+band)*V_Count+k]`, **V_Count=6** antigen alleles {K_Light,K_Structure,K_Tough,
  K_Toxic,K_Chemo,K_Hetero} mirroring the host eff[] antigen subset (P_Growth/P_Disperse are RATE
  traits, excluded). Keys clamped [0,1].

`VirusField.TickRows(z0,z1,dt,plankton)` — 3 passes mirroring PlanktonField, ticked on the
**identical `_planktonRow` slice immediately AFTER `plankton.TickRows`** (same dt*fte scaling):
- **PASS 1** per cell-band: read host `d=biomass[i]`, lock `L[k]` via new `PlanktonField.LockAt`.
  - `match = exp(-D2/matchSigma2)`, D2 = Σ(V[k]−L[k])² → sharp near-match, →0 far (host-specificity).
  - `lysed = min(d, lyseRate * match * (vload/(vload+halfV)) * d * dt)` (type-II in load, ≤ d).
  - `plankton.Deplete(lysed)`; **`plankton.Loss[i] += lysed*shuntEff`** (ADD, AFTER the L217
    `Loss[i]=senesce…` overwrite — routes via the existing Loss→ColumnSnowSource→snow path).
  - **RECOMPUTE `sat[i]=biomass[i]/capB` AFTER lysis** so pass-2 disperse sees the knocked-down
    winner — *this is THE diversity lever*.
  - `vCap = vCapScale*d` (virus capped at a multiple of its host → intrinsic refuge).
  - `burst=burstGain*match*d; vGrow=burst*vload*(1−vload/vCap)*dt; vDecay=(decay0+decayMiss*(1−match))*vload*dt; vSeed=vSeedRate*d*dt`; `vload=clamp(vload+vGrow−vDecay+vSeed,0,vCap)`.
  - one-key mutation: `k=rng.Next(V_Count); V[k]=clamp01(V[k]+(L[k]−V[k])*keyTrack*dt+(rng−.5)*vMut)`.
- **PASS 2/3** disperse: copy `vkey` toward the most-LOADED of the 6 neighbours (4 lateral wrap +
  2 vertical) at `vDisperse*dt` — exact mirror of PlanktonField pass-2 but by `vload` not `sat`.

Host **resistance needs no new plankton code**: lysis lowers the dominant strain's sat; a host
whose lock drifts off the local key is lysed less → higher sat → wins the existing disperse. Red
Queen emerges from the existing mutate/disperse + the virus's keyTrack.

### Animal-virus = inline arrays in `OceanColony` (2D Cells grid, mirrors predPressure)
- `avLoad[cell]` (load), `avKey[cell*AV_H+k]` (key, AV_H=8), `avHostSum[cell*AV_H+k]`
  (density-weighted host-identity accumulator — the abundance signal animals lack in-grid),
  `avHostMass[cell]`, `avLysisAcc[cell]`.
- **L(c) = identity projection** over {F_Photo,F_Chemo,F_Detritus, F_Crack, F_Detox, F_Press,
  carnivory, bulk} (identity-bearing, not free-function alleles). Reuse the Leg-C `Cosine` helper.
- **PASS 1v** (FUSE into the existing predPressure scatter, zero extra iteration): clear +
  accumulate `avHostMass[cellPre]+=c.mass`, `avHostSum[…k]+=L_k(c)*c.mass`.
- **PASS 2** (new block after predation-death, gated `if(virulenceA>0f)` → default no-op):
  `match=max(0,Cosine(avKey,L(c)))^p` (p~2); `resist=clamp01(c.eff[F_Immune])`;
  `lysisRisk=virulenceA*match*(avLoad/(avLoad+avHalf))*(avHostMass/(avHostMass+avDensHalf))*(1−resist)*cDt`;
  if `rng<lysisRisk` → `SinkCorpse(c,1f)` (full body → shunt) + `RecordDeath(c,4)` +
  `avLysisAcc[cCell]+=match*c.mass` + pool/swap-remove.
- **AdvanceAnimalVirus()** once per sweep (beside `marineSnow.Tick`): `avKey=lerp(avKey,
  normalize(avHostSum),trackRate)` (tracks the density-weighted winner); `avLoad+=(avBurst*avLysisAcc
  −avDecay*avLoad)*dt` clamp [0,avLoadCap]; 4-neighbour wrap disperse; clear avLysisAcc.
- **New trait `F_Immune`** (TraitSchema F_Count 14→15): resistance, auto-taxed by InvestSum
  (specialization tradeoff → diversity); mutates via the existing MutateEff (zero new code).

### Shunt (role 2) — ZERO new plumbing, no double-count
Plankton: `Loss[i]+=lysed*shuntEff` → existing snow path (grazers read biomass AFTER Deplete →
a lysed unit can't also be grazed; (1−shuntEff) remineralized, uncredited). Animal: `SinkCorpse(c,1f)`
+ entity removal → credited once. (Loss[i] MUST be `+=` AFTER the L217 overwrite, else silent loss.)

### Naming/analytics (Narrative.cs + a [VIRUS] line on the 8s logTimer)
`NameVirus(lockEff,hostGenus)` → Phycophage/Cyanophage/Bathyphage/Zoophage (argmax like NamePlant).
`[VIRUS]`: avg load, avg match (does the high-frac host band carry the highest load? = kill-the-winner),
dominant-key vs dominant-lock (= arms race), lysis deaths/s, **Shannon index** over PlantCensus
fracs (the diversity payoff), and the snow split (senescence vs fecal vs SHUNT).

## Phased plan (behavior-neutral first, like the Stage-2 ramp; every dial defaults OFF)
1. **F_Immune** to TraitSchema (F_Count 14→15, "immunity"); [LIFE] boot-log F_Count. Byte-neutral.
2. **VirusField.cs scaffold** + `PlanktonField.LockAt`; construct beside plankton; call after
   `plankton.TickRows`. All dials OFF (virulence=0 short-circuits TickRows). Replicate the
   Deplete/Produce NaN guards. Byte-identical; ~9MB alloc.
3. **Implement the plankton-virus passes** + `VirusField.PerBand` + `[VIRUS]` line + a `snowShunt`
   accumulator split out of ColumnSnowSource. Dials still 0 → still byte-identical (guarded zero path).
4. **RAMP the plankton virus** (config only): vDecay floor >0, raise burstGain low, then virulence
   slowly to MODERATE. Watch [PLANT] fracs flatten + Shannon rise + snow-shunt + bounded D/R/S.
5. **Animal-virus arrays** + fused PASS-1v + gated PASS-2 lysis + RecordDeath cause 4 +
   AdvanceAnimalVirus. virulenceA=0 → byte-identical.
6. **RAMP the animal virus** + NameVirus/Zoophage census. Watch Leg-C cluster count stay HIGHER,
   a deep-detritivore bump, lysis deaths/s bounded, no guild collapse.

## Guarantees (from the synthesis)
- **Emergence:** kill-the-winner is NOT coded — `lysed ~ match*abundance*load` + the existing
  saturation-disperse hill-climb. Falsification: Shannon rises ONLY when virulence>0, with no
  diversity term anywhere.
- **Stability (bounded, no mutual-extinction oscillation):** the refuge+type-II+decay triad —
  `vDecay>0 ALWAYS` (default 0.12; a host-free sink so a knocked-down strain's virus fades and it
  recovers), `vload/(vload+halfV)` (marginal lysis falls as load rises), `vCap=vCapScale*d`,
  `decayMiss*(1−match)` (poorly-matched virus self-extinguishes → resistant-host refuge), tiny
  vSeed, `lysed≤d`. Ramp virulence with burst low; if [VIRUS] amplitude grows, raise halfV/vDecay
  BEFORE virulence. Economy: keep lysis deaths/s ≪ predation+starvation initially (the per-guild
  cap brakes BIRTHS not deaths); optional `lysisShare` conserves turnover if needed.
- **Perf:** ~11.5MB total (same order as PlanktonField.eff). Plankton-virus rides the identical
  `_planktonRow`/fieldTickEvery slice (≈ doubles the field-tick portion, which is NOT the
  bottleneck); animal PASS-1v fused (no extra iteration), PASS-2 gated, Advance is O(Cells).
  `virusTickEvery ≥ fieldTickEvery` is the escape hatch. Measure each ramp with get_worst_cpu_frames.
- **No double-count / No NaN:** see Shunt above; replicate all field guards; clamp keys [0,1] and
  vload [0,vCap]; guard every divisor with Mathf.Max(.,1e-3); Cosine zero-length guard.

## Rollback
Any dial → 0 restores byte-identical behavior. A destabilizing ramp is instantly reversible with no
code change.
