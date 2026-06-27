# Animal-Virus Tribe-Balancer — Implementation Plan

> **For agentic workers:** execute task-by-task; each task is byte-neutral or config-only until the
> ramp. NO unit-test framework — every task verifies **live** via the in-sim logs
> (`[LIFE]`/`[CAP]`/`[TROPHY]`/`[METRICS]` + a new `[VIRUS]` line) per the project's live-verify rule.

**Goal:** Brake the dominant trophic tribe with a **natural, emergent, density-dependent** mechanism —
a host-specific virus that preferentially lyses the *most abundant* tribe (**kill-the-winner**) — i.e.
the ecological version of the artificial `densityBrake` the owner forbade. It holds 3-tribe coexistence
**without** needing trophic mobility (which is blocked by canalization) and **without** an artificial cap.

**Why this, why now:** the food surface is bistable (rifter-dominant at prod ≤ 3.0, drifter-dominant +
booming at prod ≥ 3.1 — no stable middle); trophic mobility is canalized (frozen guilds); the only
mobility hack (`larvalScatter`) ignited a carnivory runaway. Kill-the-winner is the one untried lever
that brakes the winner ecologically. Source: design workflow `w3ygoz823`, re-scoping the parked virus
spec (`docs/superpowers/specs/2026-06-24-virus-kingdom-design.md`).

**Architecture:** an **animal-virus FIELD** (not entities), inline arrays in `OceanColony` mirroring the
existing `preyMass`/`predPressure` per-cell pattern. The **plankton-virus is DEFERRED** (it fixes a
different monoculture — plankton strains — and is lower priority).

## Global Constraints
- **Byte-neutral first.** Every dial defaults to its no-op value; `virulenceA=0` short-circuits the lysis
  block **before any `rng` draw** so the rng stream — and all logs — stay byte-identical. Any dial → 0 is
  an instant, code-free rollback.
- **`densityBrake` stays 0, `nicheCapFrac` untouched.** The virus IS the natural density-dependent brake;
  it's a *death* source, orthogonal to the birth-side cap (no duplication, no fight). (Scene already
  persists `densityBrake=0`.)
- **A FIELD, not entities** — ride the existing field tick; ~5 MB (same order as the `predPressure` family).
- **Lysed bodies → marine snow only** (`SinkCorpse`), never to `preyMass` — structurally cannot feed
  carnivory (verified: `SinkCorpse` writes only `marineSnow.Produce`; `preyMass` is rebuilt from live mass).
- No NaN: guard every divisor with `Mathf.Max(.,1e-3)`, clamp match `max(0,.)` and `avLoad` to `[0,avLoadCap]`.
- Verify each task live (no unit tests); the economy is boom-bust-sensitive — small steps.

## Re-scoped design (reference)

**Field arrays** (inline in `OceanColony`, beside `preyMass`/`predPressure`; sized off `plankton.Cells`;
`const int AV_H = 8`):
- `float[] avLoad` `[Cells]` — standing viral load per (x,z) cell (the `predPressure` analogue).
- `float[] avKey` `[Cells*AV_H]` — coevolving virus key per cell (starts all-zero).
- `float[] avHostSum` `[Cells*AV_H]` — mass-weighted host-identity accumulator.
- `float[] avHostMass` `[Cells]` — host mass in the cell (host-density saturation term).
- `float[] avLysisAcc` `[Cells]` — realized-lysis burst fuel for `AdvanceAnimalVirus`.

**L(c) identity projection** (into a reused member `float[] _Lscratch`, no per-creature GC):
`L[0]=eff[F_Photo]; L[1]=eff[F_Chemo]; L[2]=eff[F_Detritus]` (trophy block, **×`trophyWeight`=2** before
the Cosine so the one-hot trophy axes dominate); `L[3..5]=Clamp01(eff[F_Crack/F_Detox/F_Press])`;
`L[6]=carnivory; L[7]=bulk`.

**Match** = `max(0, Cosine(avKey@cell, L(c)))^lysisP` (`lysisP=2`); add a `Cosine(a, aOff, b, len)`
offset-overload (zero-length-guarded) so the slice isn't copied on the hot path.

**Lysis** (PASS-2, gated block after the predation-death removal, before senescence):
```
if (virulenceA > 0f) {
  FillL(_Lscratch, c);
  float match  = pow(max(0, Cosine(avKey, cCell*AV_H, _Lscratch, AV_H)), lysisP);
  float load   = avLoad[cCell]; float hostM = avHostMass[cCell];
  float resist = Clamp01(c.eff[F_Immune]);
  float lysisRisk = virulenceA * match * (load/(load+avHalf)) * (hostM/(hostM+avDensHalf)) * (1-resist) * cDt;
  if (lysisRisk > 0f && rng.NextDouble() < lysisRisk) {            // >0 guard short-circuits rng at virulenceA=0
    SinkCorpse(c,1f); RecordDeath(c,4); avLysisAcc[cCell] += match*c.mass;
    effPool.Push(c.eff); entPool.Push(c); pop[i]=pop[last]; pop.RemoveAt(last); continue;
  }
}
```

**Kill-the-winner loop** (in `AdvanceAnimalVirus`, once per full sweep): `avKey` lerps toward
`normalize(avHostSum)` at `trackRate=0.1` (mass-weighted → points at the locally-dominant genotype → the
key *chases whoever is on top*; when a tribe is culled its share drops and the key rotates to the new
winner). `avLoad = Clamp(avLoad + (avBurst*avLysisAcc − avDecay*avLoad)*sweepDt, 0, avLoadCap)`; 4-neighbour
wrap-disperse of `avLoad`; clear `avLysisAcc`.

**F_Immune** (resistance): `TraitSchema` `F_Count` 14→15, `F_Immune=14`, append `"immunity"` to `Names[]`.
That schema edit is the **only** manual change — `MutateEff` auto-jitters it, `InvestSum` auto-taxes it
(the arms-race tradeoff for free).

## Depth resolution (decided)
**A plain 2D (x,z) grid is correct — no per-(cell,depth-band) accumulation.** (1) The `preyMass`/`predPressure`
pattern we mirror already drops depth (`CellOf` takes only x,z) and works; the virus is *more* selective
(Cosine-gated). (2) The winner-take-all trophy block of L(c) is one-hot-ish per guild → a drifter-tuned key
matches ~1 on drifters, ~0 on a co-located rifter/detritivore → it lyses only its guild despite three
stacking in one column. (3) Per-band keys would each hold their own band's guild at setpoint and **destroy**
the tribe-level brake. Escape hatch if shared body traits ever fuse two keys: raise `trophyWeight` (one
scalar); a `[VIRUS]` cross-guild-cosine diagnostic makes it observable, not silent.

---

## Task 1 — GATE (throwaway probe): validate kill-the-winner with the free `nichePop` signal
**Files:** `OceanColony.cs` only.
**Change:** Add `public float vTestKill = 0f`. In PASS-2 after the predation-death block, gated
`if (vTestKill > 0f)`: `int dom = argmax(nichePop[0],nichePop[1],nichePop[2]); if (c.troph==dom) { float
risk = vTestKill*(nichePop[dom]/(float)Max(1,pop.Count))*cDt; if (risk>0f && rng.NextDouble()<risk) {
SinkCorpse(c,1f); RecordDeath(c,0); <pool/swap-remove>; continue; } }`. `nichePop[]` is already refreshed
every 8s in `Log()` — read it directly, **zero new accumulation**. Add a `[VTEST]` console line.
**Expected:** `vTestKill=0` → short-circuits before any rng draw → byte-identical. Live at **prod=3.1**
(the D-boom regime), raising `vTestKill` 0.05→0.2.
**Verify — GO/NO-GO:** PASS = the dominant guild's share falls, the laggards rise toward a **persistent**
3-way split (not collapse-rebound), D stops hitting the cap, `[CAP]` i/m stays ~≥1 for all guilds → build
Tasks 2-5. FAIL = any guild crashes to 0, or no pushback → kill-the-winner is the wrong tool, **STOP**
(30 throwaway lines, not 300). This probe is deleted/gated-off when Task 4 lands.

## Task 2 — F_Immune trait (byte-neutral)
**Files:** `TraitSchema.cs` (+ optional `F_Count` echo in the `[LIFE]` boot log).
**Change:** `F_Count` 14→15, insert `F_Immune=14`, append `"immunity"` to `Names[]`.
**Expected:** all `eff[]` grow one slot defaulting 0 → `resist=0` everywhere → no behavior change;
`MutateEff`/`InvestSum` auto-handle it; the static-ctor assert catches a Names/F_Count mismatch at boot.
**Verify:** boot clean, `[LIFE]` shows `F_Count 15`, a fresh run byte-identical at default dials.

## Task 3 — Animal-virus field scaffold (byte-neutral, `virulenceA=0`, NO lysis yet)
**Files:** `OceanColony.cs`.
**Change:** declare the 5 arrays + `AV_H` + `_Lscratch` beside `preyMass`; allocate in `Start`. Add
`FillL(dst,c)` (with `L[0..2]*=trophyWeight`) and the `Cosine` offset-overload. Add dials (all no-op:
`virulenceA=0, avHalf=2, avDensHalf=8, avBurst=0.5, avDecay=0.12, avLoadCap=50, trackRate=0.1, lysisP=2,
trophyWeight=2, avDisperse`). **Fuse** `avHostMass`/`avHostSum` accumulation into the existing PASS-1b loop
(+ clear them beside the existing clears). Add `AdvanceAnimalVirus()` at the full-sweep gate beside
`marineSnow.Tick` (lerp key toward `normalize(avHostSum)` guarded `avHostMass>1e-3`; update+disperse
`avLoad`; clear `avLysisAcc`).
**Expected:** nothing reads `avLoad`/`avKey` yet → byte-identical; only added cost is the fused
accumulation + an O(Cells) Advance.
**Verify:** `[LIFE]`/`[CAP]`/`[METRICS]` byte-identical to Task 2; no NRE/NaN; `get_worst_cpu_frames`
flat (gate the PASS-1v accumulation behind `virulenceA>0` if hot).

## Task 4 — Live lysis + `[VIRUS]` log + analytics; delete the Task-1 probe (still byte-neutral at `virulenceA=0`)
**Files:** `OceanColony.cs` (+ `AnalyticsScreen.cs` for the F3 surfacing).
**Change:** replace the Task-1 probe with the real gated lysis block (above). `RecordDeath`: add an explicit
`else if (cause==4) { lysisDiedSince++; lysisDiedTotal++; }` **before** the trailing `else starvedTotal++`
(so lysis isn't miscounted as starvation); add the fields; append lysis to `[METRICS]`. Add a `[VIRUS]`
line (8s timer): avg `avLoad`, avg match on dominant-guild cells, lysis deaths/s, the **per-guild lysis
split** (which tribe is being culled — the kill-the-winner falsification test), and the cross-guild-cosine
diagnostic. Surface a `VirusStats` snapshot (mirror `TrophyStats`) and read it in `AnalyticsScreen`
(extend the MOBILITY tab or a sibling).
**Expected:** `virulenceA=0` short-circuits the whole block → byte-identical; cause-4 keeps `[METRICS]` honest.
**Verify:** byte-identical at `virulenceA=0`; then a one-session `virulenceA=0.01` burst-test confirms the
`[VIRUS]` line populates, lysis registers as cause 4 (not starve), and the dominant guild carries the
highest load; then return `virulenceA=0` for merge.

## Task 5 — RAMP (config-only, no code)
**Files:** Inspector dials only.
**Change:** at **prod=3.1** (so there's a winner to brake): (a) confirm `avDecay≥0.12` + start `avHalf`/
`avDensHalf` LARGE (heavy damping); (b) raise `virulenceA` 0.01→0.03→0.06, one dial per session; (c) only
once stable, lower `avHalf` to let load build; (d) once a stable lean holds, let `F_Immune` evolve (watch
`resist` rise in the most-lysed guild — the arms race).
**Expected:** the high-fraction guild carries the highest load/match; D/R/S converge toward a stable middle
without the bistable knife-edge; lysis deaths/s ≪ pred+starve; an S bump from the shunt; NO carnivory ignition.
**Verify:** `[VIRUS]` per-guild split = high-frac guild most-lysed; `[TROPHY]` `mixHunt` does NOT climb
(carnivory tripwire) + diet D/R/S reach a persistent 3-way balance; `[LIFE]` `carn` flat, D share falls, no
guild → 0; `[CAP]` i/m ~≥1 all guilds. **STOP** (→ `virulenceA=0` instant rollback) if any guild trends to
0, `carn` climbs, or a guild's i/m drops well below 1.

## Stability guarantee (summary)
A **rotating mass-weighted key always under-matches the loser** (it can't point two ways → pressure
releases the moment a tribe stops dominating → no mutual extinction). Bounded by the refuge+type-II+decay
triad: `loadSat`/`hostDensSat` (blooms self-limit; rare hosts are refuges), `avDecay>0` host-free sink (a
knocked-down tribe's load decays, it rebounds), `match^2` squashes residual cross-guild cosine. Damped
Lotka-Volterra, not a runaway. Carnivory-safe by construction (lysed bodies → snow only; the virus *deletes*
the prey bodies that drove the runaway). S-subsidy bounded by the snow cap(4)+remin(0.08); throttle with
`lysisSnowFrac` if needed.

## Open questions (owner sign-off)
1. **Target outcome:** a roughly *even* D/R/S split, or just "dominant tribe no longer runs to the cap +
   the other two persist" (a *braked lean*, mirroring the accepted prod=3 lean)? Sets the Task-5 done-line.
2. **`densityBrake=0` for the ramp** — confirm (scene already persists 0; the virus replaces the brake).
3. **`trophyWeight=2.0`** — accept as a tunable (not a fixed constant); tune in the Task-1 window.
4. **Analytics scope for v1:** ship the F3 `VirusStats` surfacing in Task 4, or console `[VIRUS]` only first
   (console is enough to run the ramp; the F3 tab is polish)?
5. **Plankton-virus deferral** — confirm dropping the spec's phases 2-4 until the animal-virus holds a lean.
