# SP1 Wave 4 — Economy Re-stabilization Protocol (LIVE, not SDD)

**Date:** 2026-07-02
**Status:** Protocol (a live-tuning loop, NOT a task plan — the spec holds this out of SDD).
**Parent:** `docs/superpowers/specs/2026-07-02-sp1-full-embodiment-design.md` §4.B (objective), §5 (gate), §3 (tuple + chemo floor);
umbrella `2026-07-01-physical-substrate-redesign-design.md` §3 (no-greedy), §9 (guardrails).
**Governing memories:** `trophic-mobility-and-balance` (the balance is bistable + canalized — do NOT try to knob-equalize it),
`incremental-commits-and-area-plans` (boom-bust-sensitive, no unit tests → verify EACH change live), `economy-allometric-size-continuum`.

---

## 1. Why this exists — and why it's LIVE

The physics/render split (Wave 3) made movement **real for the whole population** (physics-for-all), so reaching food is now a
physical consequence of each body's shape — poor swimmers starve, good swimmers thrive. That **shifts the economy** off the old
proxy-`Move` equilibrium (which reached food by gradient regardless of morphology). Wave 4 re-settles the *embodied* birth/death/
forage economy to a known-good, per-guild-balanced baseline **before** SP2 (cost) or SP3 (predation) perturb it — so each later step
moves ONE variable against a stable reference.

**It is LIVE, not SDD**, because the economy is boom-bust-sensitive with no unit tests, and the 3-guild balance is a **bistable,
canalized** surface (`trophic-mobility-and-balance`): you cannot dial the guild shares to a target with a knob — you nudge the
resource/metabolism structure and let the equilibrium settle. Each change is one variable, verified live, committed small.

---

## 2. The gate (from §5) — Wave 4 is done when, at the ~600 tuple:
- Per-guild `[CAP]` intake/metabolism ratios (D/R/S) sit in a **healthy band** (≈ 1.0 at equilibrium — see §5);
- The **chemo canary survives** across a sustained run (not just the young transient);
- Guild shares **approach** the {0.60, 0.12, 0.30}-ish bistable band (NOT forced to it — see §6);
- The embodied oracle (`0x53727248`) stays green + the two-framerate test passes;
- No `speedFloor`; sessile niches uncharged (SP2), transitional `SessileGate` in place; founders forage; **no guild tipped**.

---

## 3. Instruments (what to read each run — all already emitted every ~8s)
- **`[CAP]`** — `D i/m … R i/m … S i/m …`: per-guild intake/metabolism ratio. **THE headline.** >1 = guild growing, <1 = starving, ≈1 = at carrying cap. `(OceanColony.cs:1880)`.
- **`[LIFE]`** — census: D/R/S counts + energy/mass/parts per guild, plankton/snow standing, `troph` realized-diet. Read at a MATURE tick (not the young transient).
- **`[CHURN]`** — lineage fidelity % + buds + extinctions + established species count. Diversity/turnover health.
- **`[TROPHY]`** (`logTrophy`) — realized diet vs trait tribe + the parent→child transition matrix (trophic mobility).
- **Guild-share probe** (`GuildProbe.MeasureGuilds`, scratchpad) — per-guild pop share + morphology (swimFreq/cruiseSpeed) — confirms who's swimming/starving.
- **`alwaysScanAnalytics=true`** — so the F3 ECONOMY/`[CAP]` charts accumulate while you watch.

---

## 4. Knob inventory (grounded, with defaults; the levers §4.B names)

**Reproduction / dispersal:**
- `carryingCap` (3000 legacy; **SP1 ≈600**) — density-dependent reproduction brake, PER-GUILD via `nicheCapFrac`.
- `nicheCapFrac` `{0.60, 0.12, 0.30}` — per-guild share of `carryingCap` (photo / chemo / detritus). The structural balance dial.
- `mutationRate` (0.12), `disperseBase` (0.12), `disperseCostPerM` (0.002), `larvalScatter` (0) — **larvalScatter seeds the vent niche** (chemo canary lifeline).

**Metabolism / mortality:**
- `metabolicRate` (0.25), `energyCap` (16), `carnUpkeep` (0.6 — hunting is expensive → a pyramid), `matureAge`/`senesceRate` (age mortality; senesceRate=0 off).

**Forage — per guild (the intake side of `[CAP]`):**
- Photo/drifters: `grazeRate` (6), `grazeImpact` (0.04), `planktonGrowth` (0.3), `planktonRefuge` (0.1 — a floor that damps boom-bust).
- Detritus/snow: `snowGrazeRate` (2), `snowImpact` (0.05), `deepGraze` (0.6).
- Chemo/rifters: `ventGrazeRate` (60), `ventGrazeImpact` (0.1), `matCap` (2.5), `matGrowth` (0.7), `ventDirectShare` (0).

**Keep OFF during Wave 4** (they belong to later steps): `filterGain` (SP2 cost seam — 0), predation/`predConserve` ramps (SP3), `senesceRate` unless deliberately tuning lifespan.

---

## 5. Target bands
- **`[CAP]` i/m ≈ 1.0** per guild at equilibrium (the density brake pulls each guild toward its cap). Sustained <1 for a guild = it's starving under embodiment (likely can't physically reach/hold its food); sustained >>1 = it's booming (will crowd via the shared brake).
- **Guild shares** drift toward **{0.60, 0.12, 0.30}** (photo/chemo/detritus) — the bistable attractor, NOT a setpoint.
- **Chemo canary alive:** ≳ ~50–72 individuals held across a sustained run (12% of ~600). Below that = extinction risk.

---

## 6. The loop (one variable at a time)
1. **Run to EQUILIBRIUM, not the transient.** The young run is chemo-heavy (this session: `D50 R215 S121` ≈ 56% chemo at ~epoch 4, healthy growth). Let it settle (minutes of sim / many `[LIFE]` epochs) before judging — the {0.60,0.12,0.30} attractor only shows at maturity.
2. **Read** `[CAP]` (headline) + `[LIFE]` shares + `[CHURN]` + the guild probe. Diagnose which guild is off and HOW (starving `[CAP]`<1 vs booming >1 vs share-collapsed).
3. **Change ONE knob** toward the target — usually the offending guild's **forage rate** (intake) or the shared **metabolism**, or its **`nicheCapFrac`** share. Prefer the resource-structure knob over a blunt global.
4. **Re-run, verify live** the change moved the right dial WITHOUT tipping another guild (whole-sim gate). Watch the chemo canary especially.
5. **Commit small** (one verified change per commit; no mega-commits). Re-check the oracle isn't accidentally broken by a NON-observational change (a forage/metabolism change RE-BASELINES the embodied oracle by design — re-seed `0x53727248` when a deliberate economy change lands, exactly like the golden re-baseline).
6. Repeat until the §2 gate holds across a sustained run.

**Chemo-canary rule:** if chemo drifts toward extinction, FIRST prop the vent niche (`larvalScatter` ↑, `ventGrazeRate`/`nicheCapFrac[1]` ↑). If it still can't hold at 600, **raise the tuple toward ~800** (the documented §3 fallback) — do NOT special-case chemo with an unphysical subsidy.

---

## 7. What NOT to do (canalization discipline — `trophic-mobility-and-balance`)
- **Do NOT try to force {0.60,0.12,0.30} exactly.** The surface is bistable + canalized; knobs relocate the attractor, they don't set the shares. The goal is **healthy + stable + chemo-alive**, not exact ratios.
- **Do NOT chase the young-run transient** — settle first.
- **Do NOT charge swim cost or predation here** (SP2/SP3). Wave 4 stabilizes the FORAGE/repro/metabolism economy on the new physical movement, nothing more.
- **Do NOT batch multiple knob changes** — one variable, or you can't attribute the effect (no unit tests to catch a regression).

---

## 8. Note
Every Wave-4 economy change is a deliberate **re-baseline** of the embodied oracle (the byte-stream changes by design), not a
regression — re-seed `EmbodiedOracleTests.EXPECTED` when a change lands and is accepted, and keep the two-framerate test green
throughout (it must stay framerate-independent regardless of the tuning).
