# Ecological Realism Overhaul — design

Status: design, proposed (not yet approved-for-build). Source: 9-dimension multi-agent biology audit of the live sim (energetics, trophic structure, evolution/genetics, speciation/taxonomy, population ecology, life history, biogeochemistry, plant/sea-to-land, sexual reproduction) → adversarial verification (real flaw vs reasonable abstraction) → synthesis. This is the **biology/ecology viewpoint**; it is one of several docs (code-quality, feasibility, …) an integrator will reconcile.

---

## Scope & seams (read first — this doc is one input among several)

**What this doc owns:** the *biological rationale* (why a mechanism is needed and what real-world effect it reproduces) and the *mechanism design* (what to build, at the level of fields, equations, and integration points). It is opinionated about biology on purpose.

**What this doc does NOT own:** code quality, refactoring strategy, performance budgets, and effort/feasibility. Those live in the sibling docs and are the integrator's to weigh. Where this doc mentions cost, O(N), or hot-path impact, it is a **CLAIM-TO-VERIFY** (tagged inline), flagged for the feasibility/code-quality docs to confirm or veto — never a verdict.

**How to read it against the others:** every module uses the same schema (below) and ends with *Open questions for feasibility/code-quality*. A dedicated **Conflict surfaces** section lists, in one place, where the biologically-ideal choice is most likely to collide with feasibility/code-health, so the integrator can arbitrate without hunting. The **Decision/risk table** gives the whole shape at a glance. Load-bearing biological choices are stated as explicit **Decisions** with their justification, so the integrator can see what is essential vs swappable.

**What is deliberately preserved:** this is an *augment-don't-rewrite* program. The sim already does several things right (see "Foundations to preserve"); the overhaul attaches to them rather than replacing them.

---

## Thesis

The sim reliably reproduces the *signature* of a biological process by installing it as a tunable coefficient or a one-way flow, instead of building the **conserved, closed-loop, relational constraint** whose dynamics make that signature unavoidable. In a real ocean the trophic pyramid, carrying capacity, trophic cascades, oligotrophic deserts, self-terminating blooms, the latitudinal productivity map, body-size structure, and even the discreteness of species are **derived** quantities. They fall out of three things the sim mostly lacks:

1. **Strict conservation** of energy *and of a limiting element* as it moves along a who-eats-whom network.
2. **Closed material cycles** — the same atoms are remineralized and reused.
3. **Relational/historical structure** — food-web links, genealogies, reproductive/spatial-contact graphs.

The design replaces imposed outputs with these constraints so the dynamics that *live on* the constraints can emerge. Each module is independently shippable behind its own blend knob, defaulting to today's behavior.

---

## Foundations to preserve (do not regress these)

These are verified-correct and are load-bearing for the overhaul; modules attach to them.

- **Conserved predation is already ON in the live scene** (`predConserve=1`): a hunter's gain is bounded by a finite per-cell prey-*energy* pool and debited back to real prey, energy-weighted. Architecture is correct (one-tick lag is the only leak). M3 builds on this; it does not reintroduce minting.
- **Local, emergent density dependence** via per-cell / per-vent flux-sharing: per-capita intake falls as a patch fills, reproduction stops where intake < metabolism, and the hardcoded `carryingCap`/`nicheCapFrac` governor is OFF in the shipped config. **Carrying capacity is already emergent and local — the overhaul does not re-solve it**, it makes the *resource* the consumer draws on conserved (M1).
- **Implicit selection** (no explicit fitness function) — keep.
- **Holling type-II** saturating responses on intake/predation/snow — keep; reuse for stability when M1 removes the 1/N share-split.
- **Vent chemosynthesis is the most budget-constrained base** (mat regrowth capped by finite vent flux). M1 makes the *photic* base look like the vent base.
- **Biological pump topology** (senescence + fecal pump + sinking corpses → attenuated marine snow → dark-gated deep detritivores) — keep; M1 closes its far end (remineralization → nutrient pool).
- **Generative body genome** (recursive `PartGene` tree, duplicate-and-diverge, mirror) with a real genotype→phenotype map; **continuous reversible alleles**; **heritable evolvable trophy + carnivory with generalism taxed by `InvestSum`**; **sessility as a continuous fingerprint gene** ("kingdoms are regions of morphospace, not flags"); **larval scatter** as a faithful broadcast-spawn r-strategist abstraction. Modules M3–M5 extend these, not replace them.

---

## Decision/risk summary table (for the integrator)

| Module | Biological payoff | Depends on | Main feasibility risk (CLAIM-TO-VERIFY) | Ship-behind default |
|---|---|---|---|---|
| **M1 Material Loop** | Bottom-up control, self-terminating blooms, correct biogeography, basis for cascades | — (foundation) | Closed-loop **tuning fragility** in a boom-bust economy; new scalar-transport field work on `OceanField` | `matBlend=0` (today: light-only, open loop) |
| **M2 Metabolic Theory** | Economy of scale, large-body famine buffer, size/temperature gradients | M1 (for context) | Re-tune pass interacts with energy economy; Q10 needs the climate field readable in `FarTick` | `metBlend=0` (today: M¹ burn, flat reserves) |
| **M3 Size-structured predation** | Trophic level as an evolvable axis, size spectrum, >3-level cascades | M1; benefits M2 | **O(N) invariant** vs pairwise size-matching → needs per-cell sampling | `predBlend=0` (today: single meat pool) |
| **M4 Process-based speciation** | Real morphospace gaps, emergent allopatry, honest split-and-fuse tree | M1 (disruptive selection) | Reticulation **revisits the deliberate one-way latch** (emergent-taxonomy R1) | `speciesMode=cosine` (today's ruler) |
| **M5 Reproductive strategy** | Sexual selection (new form axis), emergent reproductive isolation & hybridization, Red-Queen test | M4 + **virus kingdom** | Changes the **reproduction hot path** and **genome layout** (`GenoVec` length) | `reproMode` allele defaults asexual; `sexBlend` gated |

---

## Program-wide invariants & global constraints

(Inherited from the existing area docs — restated so the integrator can check each module against them.)

- **LOD data-tier invariant:** the far tier stays abstract and field-driven. Modules operate per-cell/per-field where possible; **O(N), nothing O(N²)** (CLAIM-TO-VERIFY per module).
- **Augment, don't delete:** every risky term ships behind a blend/ramp knob that **defaults to today's behavior** (the proven `kBlend` pattern). A/B without recompiling; instant fallback.
- **Boom-bust sensitivity → verify live:** no unit tests; each step is verified in-sim via `[LIFE]`/`[CAP]`-style logs. Small, individually-verifiable commits; **tune once per area** at the end of that area.
- **New dials use code defaults; existing serialized fields set via inspector** (so saved scenes keep working).
- Render Forward-only; no git attribution trailers (user CLAUDE.md).

---

## Module schema

Each module below is specified as: **Biological goal · Why the current model can't produce it · Mechanism · Integration surface · Dials · What emerges · Dependencies · Open questions for feasibility/code-quality.**

---

## M1 — The Material Loop *(foundation)*

**Biological goal.** Make primary production limited by a *conserved, recycled* limiting nutrient, and make every trophic transfer remove exactly what it credits, so the base of the food web is a constrained, closed system rather than an unbounded light-driven fountain.

**Why the current model can't produce it.** Production is light-only (no N/P/Fe), so Liebig limitation, Redfield stoichiometry, HNLC/iron, and oligotrophic gyres are impossible. Remineralization (`remin*s` in `MarineSnowField`) is a pure destruction sink — nothing returns. The producer→grazer link is unconserved even in the live config: energy *gained* (`grazeRate`) and biomass *removed* (`grazeImpact`) are independent knobs, and depletion is share-normalized (offtake ≈ independent of grazer number, i.e. **donor-controlled**), so consumers cannot draw the stock down and the ~10% (Lindeman) rule is not enforced at the base. The production-flux function the carrying-capacity design specified (`PlanktonField.GrowthAt`) exists but is never called.

**Mechanism.**
- **(A) One conserved limiting-nutrient field** `N(x,z,band)` co-located on the existing `PlanktonField` grid. **Decision: a single nutrient proxy, not multi-element stoichiometry** — captures Liebig/recycling dynamics at a fraction of the state; multi-element (N+P+Fe+C) is explicitly out of scope (YAGNI). Justification: the *effects* we want (bottom-up limitation, recycling-driven regenerated production, nutrient deserts) need only one binding constraint, not the full stoichiometric matrix.
- **(B) Liebig-limited production.** `growth = baseGrowth · (1+growthGain·eff[P_Growth]) · min(lightTerm, nutrientTerm) · costs`, where `nutrientTerm` is a Monod/saturating function of local `N`. Producer uptake debits `N` by `growth · rN` (fixed stoichiometric ratio `rN`).
- **(C) Consumer-controlled offtake.** Replace the 1/N share-split with conserved offtake = **Σ of individual consumption**, so total removal scales with grazer number; retain Holling-II *per-capita* saturation and the existing refuge floor for stability. Tie energy gained to biomass removed by a fixed assimilation efficiency `ε` (Lindeman): `intakeEnergy = ε · biomassRemoved`. **Retire the decoupled `grazeRate`/`grazeImpact`; wire in `GrowthAt`** as the flux basis.
- **(D) Close the loop.** Death + egestion + senescence already route biomass to marine snow; change remineralization from a decay sink into a **conversion that returns `N`** to the dissolved field at the cell where snow remineralizes. Add a small external **input** (riverine/atmospheric proxy) balanced by a small **burial** loss so the pool is bounded and reaches a non-conservative steady state (a fully closed system either grinds down or rings); these two terms are the only non-conserved flows and are explicit.
- **(E) Upwelling.** Couple the existing `OceanField` circulation to **vertical `N` transport**: upwelling cells lift deep-remineralized `N` into the photic zone; downwelling/gyre interiors starve. `baseCap` stops being the productivity map — **`N` supply is**.

**Integration surface.** `PlanktonField` (new `N` array parallel to density; Liebig in `Tick`/`GrowthAt`; uptake debit). `OceanColony.FarTick` grazing pass (share-split → conserved offtake; `ε` energy tie). `MarineSnowField` (remineralization → `N` deposit). `OceanField` (scalar advection of `N` + a vertical/Ekman term — **new field work; the solver today advects creatures only** — CLAIM-TO-VERIFY with feasibility). Existing `productivityScale` becomes the input/throughput knob.

**Dials.** `matBlend` (1=conserved loop, 0=today), `rN` (stoichiometry), `ε` (assimilation efficiency), `nutrientInput`, `burialRate`, `upwellGain`, `nutrientHalfSat` (Monod). All default so `matBlend=0` reproduces current behavior.

**What emerges.** Bottom-up nutrient control; self-terminating blooms (bloom draws `N` down → crash) without a hand-coded cap; the new-vs-regenerated production split; right-side-up biogeography (eutrophic upwelling provinces vs oligotrophic gyre deserts as distinct selective habitats); and the conserved substrate that lets M3 cascades propagate.

**Dependencies.** None — this is the foundation. M3 and M4 depend on it.

**Open questions for feasibility/code-quality.** (1) Cost/architecture of adding scalar transport + a vertical term to `OceanField` (currently creature-advection only). (2) Whether the `N` field shares `PlanktonField`'s grid/resolution cleanly. (3) Tuning fragility: a closed loop can oscillate; is the `matBlend` ramp + input/burial damping sufficient, or is staged rollout (B→C→D→E) needed? (4) Magnitude/source of the external input/burial terms.

---

## M2 — Metabolic Theory layer

**Biological goal.** Give body size and temperature their real consequences, so body-size evolution and spatial rate gradients become emergent.

**Why the current model can't produce it.** Burn is linear in mass (`metabolicRate·mass`), not Kleiber `M^0.75` — no economy of scale. Energy storage (`energyCap`) and the reproduction threshold (`reproEnergy`) are flat scalars while burn scales with mass, so fasting endurance scales `~1/M` — **inverted** from the real `M^0.25`; large bodies are pure cost with no buffer or fecundity payoff. There is no temperature dependence on metabolism or remineralization despite a thermal field existing.

**Mechanism.**
- **Kleiber burn:** `burn = metabolicRate · mass^kleiberExp · (metBase + effUpkeep·InvestSum) · pressTax · carnCost · dragTax`, `kleiberExp=0.75`.
- **Arrhenius/Q10 multiplier** on burn *and* on remineralization (M1's loop), read from the climate/thermal field.
- **Mass-scaled reserves & investment:** `energyCap = capPerMass · mass` (so fasting endurance `~M^0.25`), `reproEnergy` scaled with mass, and **fecundity** (offspring number/size in `Reproduce`) scaled with body size — restoring the offspring-size/number and size-fecundity relationships.

**Integration surface.** `OceanColony` burn formula; `energyCap`/`reproEnergy` (scalar → mass-function); `Reproduce` (fecundity scaling); `MarineSnowField` remineralization (Q10); climate-field read in `FarTick`.

**Dials.** `metBlend`, `kleiberExp` (0.75), `q10` (~2–3), `capPerMass`, `reproPerMass`. Defaults reproduce today at `metBlend=0`.

**What emerges.** Economy of scale; large-body famine buffer; size–longevity and size–abundance relations; the temperature–size rule; latitudinal/depth metabolic gradients; a genuine selective rationale for large size that balances its predation-defense benefit (with M3).

**Dependencies.** Near-independent; best **after M1** so size has an energetic/temperature context, and it feeds M3 by making body size meaningful.

**Open questions for feasibility/code-quality.** (1) Is the thermal/climate field cheaply sampleable in the far-tick hot loop? (2) `mass^0.75` cost per creature per tick — acceptable, or precompute at birth? (CLAIM-TO-VERIFY) (3) Re-tune interaction with M1's energy economy (do M1 and M2 share one tuning pass?).

---

## M3 — Size-structured predation

**Biological goal.** Turn predation into a size/trait-structured interaction so trophic level among consumers becomes a continuous, heritable, selectable niche axis — a real food-web topology instead of a scalar meat pool.

**Why the current model can't produce it.** Predation reads `preyMass` = summed mass of *all* creatures in a cell and draws from this homogeneous biomass with no prey-type/species/size selectivity; defense is generic (size+agility), not tuned to the attacker. A predator-of-predators is energetically identical to a predator-of-grazers, so trophic level never becomes a niche axis and pairwise arms races can't specialize.

**Mechanism.**
- **Body-mass-ratio window (Sheldon):** encounter/capture probability peaks at a preferred predator:prey size ratio with a width — predators target a size band, not all biomass. Capture probability multiplies the existing acuity term.
- **Prey-specific, co-evolving defense:** resolve defense against the *specific* attacker trait (armor vs `eff[F_Crack]`, agility/escape vs predator speed, etc.) rather than one generic factor — so defense and attack co-evolve pairwise.
- **Conserved transfer retained:** keep `predConserve=1` (energy debited from a finite prey-energy pool); optionally tighten the one-tick lag if cheap.
- **Performance:** keep per-cell binning; predators **sample** prey within their cell/neighborhood rather than evaluating all pairs (keeps it O(N), CLAIM-TO-VERIFY).

**Integration surface.** `OceanColony` predation pass (`preyMass` aggregate → size-binned/sampled selection + per-attacker defense); creature mass already available; carnivory/acuity terms unchanged in spirit.

**Dials.** `predBlend`, `preySizeOpt` (log size-ratio optimum), `preySizeWidth`, defense-mapping weights. Default `predBlend=0` reproduces the single-pool behavior.

**What emerges.** Trophic level as a continuous heritable axis; distinct meso/apex guilds; a Sheldon size spectrum; cascades across more than ~3 levels; specialized predator–prey arms races.

**Dependencies.** M1 (a conserved currency for transfers to mean anything); benefits strongly from M2 (meaningful body size).

**Open questions for feasibility/code-quality.** (1) The central one: **size-matched selection within the O(N) invariant** — is per-cell sampling adequate, or does it need a size-sorted structure per cell? (CLAIM-TO-VERIFY) (2) How much new per-creature state the prey-specific defense needs.

---

## M4 — Process-based speciation

**Biological goal.** Make species and the taxonomic tree *emerge from process* — disruptive selection that carves real gaps, isolation grounded in actual contact, and a tree that can split *and* fuse — rather than from a fixed similarity ruler.

**Why the current model can't produce it (calibrated).** A genetic-distance cut is a *legitimate* species concept for clonal life (microbiology uses ~95% ANI), so the cosine ruler is not the crime it first appears. The real, narrower problems: (a) **nothing in the sim creates gaps** — disruptive selection/character displacement are off, so the 0.90 cut slices a unimodal-per-guild cloud and the species *count is a property of the ruler*; (b) the rank ladder uses uniform steps with a population gate only at species rank, so a single drifting lineage can found a singleton family→…→**phylum** in one census; (c) the sim *already* produces rich spatial isolation structure (vents, depth bands, larval-dispersal radius, `disperseCostPerM`) that the genome-cosine species concept throws away; (d) the `Established` latch is **one-way** (emergent-taxonomy R1) — the tree is strictly bifurcating, no fusion/reticulation.

**Mechanism.**
- **Gap-generating force:** frequency-dependent/disruptive selection — *largely a free consequence of M1's consumer-controlled local depletion* (like phenotypes competing for the same local resource depress each other's intake), optionally activating the currently-neutral morphospace niche fitness (`formSelectionStrength>0`). Lineages repel in trait space → real morphospace gaps.
- **Species by process, not ruler. Decision: ground delimitation on the spatial-contact/dispersal graph the sim already produces** (allopatric species = lineages weakly connected by dispersal), with the cosine threshold demoted to a fast clustering heuristic *calibrated to gaps in the genome distribution* rather than a fixed 0.90. Justification: this is the cheapest route to emergent (not imposed) species and needs no sex; it upgrades to the actual-interbreeding graph once M5 lands.
- **Rank-breadth gate:** higher ranks may found only on member breadth/diversity, not single-lineage drift — kills the singleton-phylum cascade.
- **Reticulation/fusion:** allow the `Established` latch to clear and daughter clades to re-fuse when centroids re-converge (or when interbreeding resumes under M5). **This explicitly revisits emergent-taxonomy R1** (a prior, deliberate one-way decision) — flagged for the integrator.

**Integration surface.** `Taxonomy.Place` / `EndCensus` (species assignment, rank founding, latch); a dispersal/contact signal from the existing larval-scatter/zone machinery; `OceanColony` competition (disruptive selection, mostly from M1).

**Dials.** `speciesMode` (`cosine` | `contactGraph`), existing rank thresholds, `rankBreadthMin`, `fusionThreshold`. Default `speciesMode=cosine` = today.

**What emerges.** Non-arbitrary species (cuts fall on real gaps); emergent allopatric speciation from existing spatial structure; an honest tree that splits and fuses; defensible higher ranks.

**Dependencies.** M1 (disruptive selection needs consumer-controlled local depletion); synergizes with and is upgraded by M5.

**Open questions for feasibility/code-quality.** (1) Reconciling reticulation with R1 — does the integrator accept revisiting the one-way latch? (2) Building/maintaining a dispersal-contact signal cheaply. (3) Whether to keep cosine as a heuristic layer or replace it.

---

## M5 — Reproductive strategy *(most contingent)*

**Biological goal.** Let reproduction mode evolve, so sexual selection, emergent reproductive isolation, and the hybridization continuum ("when do different species reproduce together?") become possible — and so the Red Queen has a strategy to act on.

**Why the current model can't produce it (calibrated).** Asexual cloning is a *good* abstraction (realistic for corals, cnidarians, parthenogens, the whole producer base) and the deliberate no-gene-flow speciation enabler — **the flaw is universality, not asexuality.** Because nothing ever combines genomes: (a) a **viability-only engine structurally cannot produce a survival-reducing ornament** (sexual selection is absent by construction); (b) **reproductive isolation is a binary switch** (the cosine cut) — no hybrid zones, BDM incompatibilities, Haldane's rule, introgression, ring species, or cryptic species; (c) the **virus kingdom (Red Queen)** is being designed as the textbook reason sex pays, while reproduction is hard-wired asexual, so that payoff can never be expressed; (d) the **sea-to-land design models only adult somatic desiccation**, omitting the reproductive water-tether (amniote egg / pollen / internal fertilization), the actual hardest terrestrialization gate.

**Mechanism.**
- **Evolvable `reproMode`** (asexual clone | find-a-mate-and-recombine). Asexuals keep the two-fold fecundity edge and pay no mate-finding cost; sexuals get per-locus recombination + (with the virus kingdom) escape from the locally-matched virus key. **Decision: gate this module on the virus kingdom landing** — without that driver, sex has cost and no payoff and would simply be purged, so selection on `reproMode` is only meaningful once the Red Queen exists. **Decision: keep the haploid genome** (no diploidy/dominance — YAGNI for a continuous-trait engine).
- **Sexual reproduction = spatial mate-finding** within a local radius. **Mate compatibility** `P_mate = f(d) · preference(prefVec, partner)`, `d` = genetic distance. **Hybrid viability declines smoothly with `d`:** full below an isolation onset; reduced viability/fertility in an intermediate hybrid-zone band; ~0 past a divergence ceiling (BDM `~d²`; optional Haldane if sexes are later added).
- **Evolvable mate-preference vector** under selection → **assortative mating, reinforcement, and reproductive isolation emerge** (preference for like-genotypes is favored where hybrids are unfit).
- **Sexual selection:** a heritable **ornament** gene taxed by `InvestSum` (so it costs survival) + the preference gene raising mating weight for high-ornament partners → Fisherian runaway → ornaments and dimorphism (a new axis of form).
- **Sea-to-land reproductive tether:** an evolvable **propagule/egg-protection** trait gating land breeding (offspring viability scales with egg-protection × local exposure) — captures the amniote-egg/pollen gate. **Can ship independently of full sex** (a cheap add on the clone-budding step).
- **Species upgrade (with M4):** "species" becomes connected components of the **actual-interbreeding graph**; the cosine ruler is retired.

**Integration surface.** `OceanColony.Reproduce` (the reproduction hot path — new `reproMode` branch, mate search, recombination, `P_mate`, hybrid viability); genome layout (`GenoVec` gains ornament + preference dimensions → **fingerprint length changes**, touches Taxonomy/centroids); sea-to-land design (propagule trait); virus-kingdom design (Red-Queen payoff).

**Dials.** `reproMode` (evolvable; default asexual), `sexBlend`/feature gate, `mateRadius`, `isolationOnset`, `divergenceCeiling`, BDM curvature, `ornamentCost`, `prefStrength`, `eggProtectGain`. All default to asexual/today.

**What emerges.** Sexual selection → ornaments/dimorphism; emergent assortative mating → reproductive isolation as a *continuum*; **hybrid zones, introgression, ring species, cryptic species, and the divergence-dependent answer to "when do different species interbreed"**; a mate-finding Allee effect (low density → colonization friction); a genuine in-sim test of Red Queen sex-maintenance.

**Dependencies.** **M4** (species-as-interbreeding-graph) **and the virus kingdom** (cost-of-sex payoff). The most contingent, last module. (The sea-to-land propagule trait is the one piece that can land earlier, independently.)

**Open questions for feasibility/code-quality.** (1) Changing the reproduction hot path and **genome-fingerprint length** is a large code-quality/feasibility surface — sequencing and migration. (2) Mate-search cost within O(N) (per-cell neighbor sampling). (3) Whether ornament/preference are new genes or repurpose existing `eff` slots. (4) Whether the sea-to-land propagule trait ships in M1-era work rather than waiting for M5.

---

## Conflict surfaces (where biology-ideal may collide with feasibility/code-health — for the integrator)

1. **M1 closed-loop tuning vs a boom-bust economy.** A conserved nutrient loop can oscillate; the sim is tuning-sensitive and has no unit tests. *Biology asks for* the closed loop; *feasibility may ask for* staged rollout (Liebig → conserved offtake → remineralization-return → upwelling), each behind `matBlend`/sub-ramps, with the input/burial terms damping. Integrator to decide rollout granularity.
2. **M1 upwelling vs `OceanField` scope.** Coupling circulation to nutrient transport adds scalar advection + a vertical/Ekman term to a solver that today only advects creatures — genuinely new field work. Biology wants it (it's what flips the biogeography); feasibility owns the cost.
3. **M3 size-structured predation vs the O(N) invariant.** Pairwise size-matching is naively O(N²); the design assumes per-cell sampling suffices. If feasibility finds sampling inadequate, the biological payoff (a real size spectrum) is at risk and may need a size-sorted per-cell structure.
4. **M4 reticulation vs emergent-taxonomy R1.** The prior design made the `Established` latch deliberately one-way. Biology argues real trees fuse (reticulation, speciation reversal); this revisits a settled decision. Integrator to reconcile the two docs.
5. **M1 retiring `grazeRate`/`grazeImpact` vs existing tuning.** These are current population/fps knobs; conservation re-bases them on `ε` + flux. The main control knob's semantics change (toward `productivityScale`/`nutrientInput`). Interacts with whatever the feasibility/tuning doc says about the live balance.
6. **M5 vs the reproduction hot path and genome layout.** Adding sex changes `Reproduce` and lengthens the genome fingerprint (touching Taxonomy centroids and saved-state). Highest code-quality/feasibility surface; mitigated by being gated and last.

---

## Dependency graph & build order

```
                 ┌─────────────┐
                 │ M1 Material │  (foundation: conserved nutrient loop)
                 │    Loop     │
                 └──┬───┬───┬──┘
        ┌───────────┘   │   └───────────┐
        ▼               ▼               ▼
 ┌────────────┐  ┌─────────────┐  ┌──────────────────┐
 │ M2 Metabolic│  │ M3 Size-    │  │ M4 Process-based │
 │   Theory    │─▶│ structured  │  │   speciation     │
 │ (near-indep)│  │  predation  │  └─────────┬────────┘
 └────────────┘  └─────────────┘            │
                                             ▼
                                  ┌────────────────────────┐
                                  │ M5 Reproductive strategy│
                                  │  (also needs VIRUS      │
                                  │   KINGDOM for cost-of-sex)│
                                  └────────────────────────┘
```

**Recommended order:** `M1 → M2 → M3 → M4 → M5`. M1 first (everything downstream needs a conserved currency / disruptive selection). M2 near-independent but best after M1 and it makes M3's body size meaningful. M3 and M4 both sit on M1 and can be parallelized if the integrator/feasibility allows. M5 last and gated on M4 + the virus kingdom. The sea-to-land propagule trait (inside M5) is separable and may be pulled forward.

Each module is an "area" in the project's existing sense: small individually-verifiable commits, **one tune pass at the end of the area**, all risky terms behind the module's blend knob defaulting to today.

---

## What this doc deliberately does NOT do (YAGNI / scope guards)

- **No multi-element stoichiometry** (single nutrient proxy; not N+P+Fe+C).
- **No diploidy / Mendelian genetics** (haploid continuous-trait genome is fine; balancing selection sourced from niches instead).
- **No anisogamy / sexes / operational sex ratio / mating systems** — `reproMode` + preference is enough to get sexual selection and isolation; the sex/gamete machinery is high-detail, low-base-ecology payoff.
- **No explicit ontogeny/growth curves** unless a later need appears (size remains genetic/birth-set).
- **No full 3-D circulation** — reuse the existing field-based advection; add only the scalar/vertical terms M1 needs.
- **Does not re-solve carrying capacity** — it is already emergent and local; M1 only makes the underlying resource conserved.

---

## Open questions for the integrator (cross-cutting)

1. **Rollout granularity of M1** — single area, or split into Liebig / conserved-offtake / remineralization-return / upwelling sub-areas each verified live?
2. **Whether to revisit emergent-taxonomy R1** (one-way latch) to allow M4 reticulation.
3. **Sequencing of the sea-to-land propagule trait** — pull forward (independent) or hold inside M5.
4. **Virus-kingdom timing** — M5's cost-of-sex payoff is gated on it; does the program schedule the virus kingdom before M5?
5. **Tuning ownership** — M1+M2 likely share one economy re-tune pass; confirm against the feasibility/tuning doc.
