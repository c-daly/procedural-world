# Ecosystem Carrying Capacity + Snow-as-Lagged-Plankton + Senescence — design

Status: design, approved-in-principle (the data-tier "economy" bundle; tune **once** at the end). Source: multi-agent design (4 approaches → 3 judges → synthesis) + owner directives. Supersedes the interim flat `carryingCap` fix.

This is the **economy** half of the data-tier area. The form→locomotion + niche-optima half lives in `2026-06-23-evolution-of-form-design.md`; both land in `OceanColony.FarTick` and are tuned together.

---

## A. Ecosystem-derived carrying capacity (shared-flux competition)

**Idea:** there is no carrying-capacity *number*. Generalize the vent's existing per-capita **share-split** (already proven bust-free in this codebase) to plankton and snow, so each grazer's intake falls ~**1/N** as its cell fills; at some density intake < metabolism, energy stops reaching `reproEnergy`, and *that density is K* — emergent per-cell, sun-tracking, and bounded **at the energy source** (closes both explosion routes: armor and the dark deep, regardless of predation).

**Exact change (anchors from the live file; re-confirm at execution):**
- **`PlanktonField.GrowthAt(x,z,band)`** (new, after `CapAt`): returns the real per-cell-band logistic regrowth (`g·d·(1−d/capB)`) already computed and discarded in `Tick` — so drifter flux is first-principles, O(1).
- **`OceanColony` header:** replace the flat field with
  `productivityScale = 1f` (**THE fps/population knob** — linearly scales yields → equilibrium pop scales ~linearly),
  `[Range(0,1)] kBlend = 1f` (1 = pure emergent economy; 0 = old flat cap — A/B without recompiling),
  keep `carryingCap = 3000f` (used only when `kBlend < 1`),
  `float[] grazeClaim, snowClaim`.
- **`Start()`:** allocate `grazeClaim`/`snowClaim` (size `plankton.Cells`).
- **New `PASS 1c`** in `FarTick` (after PASS 1b; one O(N) loop, same shape as the predation pass): clear + fill `grazeClaim[cell] += eff[F_Photo]·feedArea·herb` and `snowClaim[cell] += eff[F_Detritus]·feedArea·herb`.
- **Photosynthetic feeding:** `flux = GrowthAt(...)`, `share = w / max(grazeClaim[cell], w)` (lone grazer → ~1, founder floor), `energy += grazeRate·productivityScale·flux·share·palat·fe·dt`; deplete by the shared amount (cell can't be over-stripped).
- **Detrital feeding:** same share-split on the snow stock (see B).
- **Reproduction gate:** `if (energy ≥ reproEnergy && pop.Count < maxCount) { chance = lerp(clamp01(1 − pop/carryingCap), 1, kBlend); if (rng < chance) Reproduce(c); }` — at `kBlend=1` births are gated purely by the energetic brake; `maxCount` stays the hard ceiling.
- **Vent (`546-554`) and carnivore-hunt (`574`, `avail/(avail+4)`) paths: UNTOUCHED** — already saturating share-splits.

**Per-guild equilibrium:** drifters largest (plankton flux, patchy/sun-driven), rifters small + vent-pinned (unchanged), snow-eaters smallest (tiny snow stock split thin). Each cell settles where per-grazer intake = metabolism; summed over the ocean that *is* the emergent K (never written down, always current).

**Performance:** O(N) PASS 1c + one extra divide per creature; no new allocations in the hot path; nothing O(N²).

**Migration:** augment, don't delete — ship at `kBlend=1`, keep the flat path behind `kBlend` as instant fallback, `maxCount` as panic ceiling. Yields shift from standing-stock to flux, so **re-tune `grazeRate`/`snowGrazeRate` upward** and watch founder-starvation (the lone-grazer floor protects first colonists). Add a `[CAP]` log on the existing 8 s timer: per-guild mean `intake/metabolism` (should cluster ≈ 1.0 at equilibrium).

---

## B. Snow = a lagged image of the plankton above (owner directive)

Today marine snow is fed by plankton senescence (`Loss`). Change the **supply** so snow is a **first-order lag (EMA) of the overhead plankton**, while keeping it a **depletable stock** grazed via the A share-split:

`snow[i] += (snowYield · planktonColumn[i] − snow[i]) · (dt/lagTau)` (then minus grazing).

- Snow becomes a delayed reflection of the plankton above (blooms feed the deep after `lagTau`, famines starve it after `lagTau`).
- **Must stay a depletable stock** (not a read-only signal) so grazers compete (the share-split applies) → **snow-eater K = lagged plankton productivity ÷ N** — the ecosystem-derived bound for that guild, and the reason the snow-eater explosion can't recur.
- Dials: `snowYield`, `lagTau` (sink time). Default lag = EMA from the whole column (band-by-band sinking is a later refinement).

This composes cleanly with A (supply model + competition model) and is **forward-compatible**: when benthic plants land they add another flux term + claim, no rewrite.

---

## C. Senescence — 4th death cause (folded in here; from `docs/ideas.md`)

Add age-based mortality so a fed/unpredated/depth-safe creature isn't immortal and the lifespan analytics are truthful:
- Past a maturity age, each `FarTick` rolls a small **rising** death probability → `RecordDeath(c, 3)` ("old age") + a slot in the death-cause breakdown. `Ent.bornTime` already exists.
- Density-**independent** (turnover/realism + a backstop against the armor route); the shared-flux K (A) is still the *primary* population bound.
- **Tune alongside A** (it raises the death rate) — part of the single economy re-tune pass. Dials: `matureAge`, `senesceRate`.
- (Evolvable longevity trait = deferred follow-up.)

---

## Sequencing within the data-tier area

Small, individually-verifiable commits (the project has no unit tests — verify each live via `[LIFE]`/`[CAP]` logs): **A (carrying cap) → verify → B (snow-lag) → verify → C (senescence) → verify**, then **one re-tune pass** over `grazeRate`/`snowGrazeRate`/`productivityScale`/`senesceRate`. Form→locomotion (evo-form Leg A) also lands in this area and is tuned in the same pass.

## Global constraints
- NO git attribution trailers (user CLAUDE.md). Render Forward-only. New dials use code defaults; existing serialized fields set via inspector.
- LOD invariant (data-tier abstract). Boom-bust sensitivity → all risky terms behind `kBlend`/ramps, default to today's behavior; verify each step in-sim.
