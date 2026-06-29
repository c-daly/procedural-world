# Evolvable Movement & Open-Ended Body-Graph Genetics — Design

**Status:** Design approved (brainstorm 2026-06-29). North-star document for a phased rollout; Phase 1 is the first build target. Later phases get their own spec → plan cycles.

## 1. The insight (why this exists)

Two threads — "creatures don't move well / I want real joint types" and "I want genetics expressive enough for open-ended evolution and exaptation" — are the **same problem**, and grounded code investigation found the root cause:

1. **Movement is not in the fitness loop.** Data-tier selection judges a creature by `swimProxy`, a closed-form morphology estimate that **explicitly excludes the actuation genes** (`Measure()`: *"body-level genes only; NO jAmp/jFreq/jPhase"*). The real physics swimmer was **removed from the birth/selection path** (*"swim-eval removed — it spawned a real physics swimmer per birth and discarded the result"*). The articulated near-field body is **cosmetic** — it never touches reproduction. So joint genes are not merely flagged inert; **nothing selective reads them**, and no joint can evolve to "move well."

2. **`eff[]` is a closed, enumerated space; the body graph is the open one.** Regulating the fixed 15-trait `eff[]` vector only changes the *provenance* of 15 numbers, never their cardinality — it cannot mint a function the designer never enumerated. The **body graph** (`PartGene` tree) is judged by physics with *"no authored capability tree"*, so a duplicated part can *become* a gill, a brake, a hydrofoil — emergently, with no designer category. **Exaptation lives on the body graph, not the trait vector.**

3. **Legibility moves from "what is it?" to "where did it come from?"** Open-endedness fights nameability. The resolution (SLiM-style): keep *genealogy* rigorous (lineage / descent / centroid clusters) and let *phenotypes* get unnameable. Species are already emergent clusters around a moving centroid; legibility rides that, not a fixed category list.

## 2. North star & the honest ceiling

The goal is to move the genome from the far-closed end of the expressivity spectrum toward open-endedness and **emergent exaptation**, **without the designer pre-specifying outcomes** — by building the *enabling properties* (context-dependence, duplication→divergence, neutral drift, modular reuse), not the results.

**Honest ceiling (a first-class design constraint, not a footnote):** true open-ended evolution is unsolved; no sim produces Earth-like unbounded novelty. The binding limit *in this sim* is **ecological niche / selection diversity, not encoding expressivity** — a more expressive genome can manufacture structural variety the ecology has no way to reward ("complexity without emergence"). This work **stages** co-option; the ecology must **pay** for it. Phase 3 is explicitly gated on niche diversity for this reason.

## 3. Constraints

- **Seeded determinism — kept now, relaxable later behind one seam.** The data tier stays byte-reproducible (golden-master gated). The single determinism-affecting decision — how the deferred eval queue is paced — is isolated behind a swappable **pacing policy** so a later move to wall-clock pacing ("organic" mode) is a one-line change, not a rewrite. (Owner: not sure seed-reproducibility is *needed* long-term; build deterministic first, keep the door open.)
- **O(N)** per-creature; expensive work amortized per-*species*, not per-individual.
- **Legibility via lineage** (centroid clusters / descent), not fixed categories.
- **Augment, don't rewrite** — evolve the existing `eff[]` + `BodyGraph`/`PartGene`, no greenfield.
- **Forward-only render; near-field bodies are GameObjects.**

## 4. Architecture A — Movement enters the fitness loop

The prerequisite for everything else: make movement something the deterministic far tier can *reward*.

**A1. Analytical actuation proxy (per-individual, deterministic, birth-time).** Extend `swimProxy` with a hydrodynamics-derived actuation term — oscillating-surface thrust minus drag — computed from the joint genes (`jFreq/jPhase/jAmp` + the new evolvable axis gene) inside the existing deterministic `Measure` walk. This is what finally makes the joint genes **selectable**. It is the *fast selective filter* and the thing that spots a divergent mutant (the mutant is the individual *off* the centroid). Cost: a few ops in the birth-time walk already run; O(parts), not per-tick.

**A2. Deferred per-body-plan physics eval (the ground truth).** This revives the deleted swim-eval, fixing why it was deleted (it ran **per-birth / O(N)**):
- A **queue** of body plans needing a physics eval, **keyed by body-plan identity (≈ species centroid)** so one eval serves every identical body — **O(species), not O(N)**.
- Drained on a **deterministic sim-time budget** (K evals per fixed tick), prioritized deterministically (e.g. population × staleness). *Not* wall-clock paced.
- Each eval is a **fixed-step deterministic swimmer sim** (not live PhysX), → a movement value **cached by plan-key** and **broadcast** to all individuals of that plan, near *and* far.
- **Pending plans ride the A1 proxy** (or inherit their parent species' value) — progressive refinement. Compute flows to populous/persistent plans; rare transient mutants ride the proxy until they prove themselves (become a real species → climb priority → earn a real eval).
- **Pacing policy is a swappable seam** (`SimTimeBudget` now; `WallClockBudget` later). Spare CPU may *prefetch* evals ahead of their deterministic application tick (latency hiding) without affecting *when* results apply in sim-time.

**A3. Near-field live PhysX = embodiment only.** The camera-local articulated body actually swims (visual truth + dev-time sanity check) but **never feeds fitness** — it is non-deterministic (PhysX, frame-rate, camera-driven) and must stay out of the determinism contract.

**Why the proxy and the physics agree:** the proxy is *physics-derived* (same hydrodynamics the eval/near-body obey), so creatures cannot evolve to game a proxy that lies. Empirical calibration (fit the proxy to the eval) is a deferred refinement, likely unnecessary.

## 5. Architecture B — The body graph as the open-ended substrate

- **Animals = per-individual genomes + species-centroid summaries.** Individuals carry their own `PartGene` genome so mutants are *real, persistent, selectable* — evolution's interesting events are the individuals off the mean. The centroid is a cheap summary for eval-amortization (§A2) and legibility.
- **Plants = mean-field** (`mean genome + variance`, individual = `mean + hash·√var`) — kept as-is; the asymmetry is deliberate (plants' interesting evolution is the mean drifting; animals' is individual structural innovation).
- **Exaptation engine = duplicate→divergence on the body graph** (already shipping: subtree copy + nudge, Segment↔Surface flip, mouth toggle) judged by physics with no authored capability tree.

## 6. Phase plan (the staircase)

**Phase 1 — Now (the foundation + the cheap real wins).** Makes movement selectable and turns the shipping duplicate-diverge operator into an exaptation pump.
- **A1 + A2**: the actuation proxy + the deferred per-body-plan physics-eval queue (deterministic, swappable pacing seam).
- **Joint genes**: replace the hardwired `hj.axis = Vector3.up` with a per-part evolvable axis gene (identity-default), and feed the real per-part `jFreq/jPhase` into the actuator instead of the body-level override. Now selectable via A1.
- **Per-part `expressed` toggle (neutral drift)**: a duplicated part can be *silenced* (zero mass/drag/upkeep → drifts freely) then re-expressed into a new context = textbook co-option. Independent of A1/A2 (selectable via existing feeding/propulsion), can land in parallel.

**Phase 2 — Next.** Positional regulation: a feed-forward head→tail readout layered over `eff[]` *without changing its output shape* — **only** with position-differentiated coupling (e.g. `F_Loco` × tail-ward `propArea`, trophic × depth) that defeats the cosmetic-averaging trap. Adds regional expressivity within the enumerated space (not new functions — see §7).

**Phase 3 — Deferred.** Generative segment grammar (`repeat:int` serial extrusion) + module library + per-segment phase (a real traveling-wave swimmer). **Gated on ecological niche diversity** being the binding constraint, because it manufactures morphospace the ecology may not reward.

## 7. Key risks & invariants (folded in from adversarial review)

- **The cosmetic-averaging trap (Phase 2).** The economy reads only the *aggregate* `eff[]`. A positional readout that sums back to `eff[15]` is a richer *parameterization of a closed space* — it cannot mint a 16th function (genuine designer-unspecified function lives only on the body graph). Ship Phase 2 ONLY with position-differentiated coupling; a bare weighted-sum readout is cosmetic. State this honestly — do not oversell regulation as "open-ended."
- **RNG draw discipline.** Every new heritable-but-inert gene (`expressed`, joint axis, `jFreq/jPhase` activation, regulatory slopes) routes through the separate `_geneRng`, **appended after** the existing draws, with identity defaults that consume **no draw** at rate 0. Structural decisions on the shared `r` stream use `&&` short-circuit so they consume no draw when disabled. Validate D-baseline byte-identity at `maxAvatars=0` with every feature dialled to 0 before ramping.
- **`AccumGenes` is uncapped (Phase 3 landmine).** Five walkers read the `PartGene` tree, not three; `AccumGenes` (the fingerprint builder) recurses with no parts/depth cap. Any grammar must cap it (or fingerprint the compact genotype) and **forbid module→module references** so termination is structural.
- **Determinism float-sum-order.** Any new accumulator (`ExpressWalk`, actuation term) must reuse `MeasureWalk`'s exact DFS traversal + transform math + caps, or it perturbs the D-baseline.
- **GC churn.** Expand any grammar in the cost-walks by *recursion*, never by allocating `Clone` copies per birth; source realized `eff[]` from `effPool`.
- **Fingerprint surgery.** `GenoVecLen` is a const; new genes must be appended to `GenomeVec` or convergent genotypes blur distinct lineages into one species.
- **Truncation-cliff / expression-toggle interaction.** Silencing changes how much of the 28/16 DFS budget expressed parts consume; the skip must be in-place (no reorder); the `maxAvatars=0` test must cover a silence→re-express round-trip near the part cap.

## 8. Legibility plan

Naming/taxonomy stays on the **lineage/centroid** axis (clusters by descent). Each expressive gene added in any phase requires fingerprint surgery (append to `GenomeVec`, bump `GenoVecLen`) so distinct lineages stay distinct. Regional phenotypes (Phase 2) need region-labeling to be *surfaced* in analytics, but are not required for selection.

## 9. Open questions / deferred decisions

- **Calibration** of the analytical proxy against the deferred physics eval (fit vs derive-only) — start derive-only; revisit if the proxy proves crude.
- **Relax-determinism upgrade** (world 2): swap the pacing policy to wall-clock when/if seed-reproducibility is no longer wanted. Design keeps it a one-line change.
- **Ecological niche diversity** — the work that actually gates Phase 3's payoff; tracked separately (it is a *selection* problem this genetics work enables but does not close).

## 10. Self-review

- **Scope:** large but coherently decomposed by the staircase; each phase is its own spec→plan cycle. Phase 1 is the first build target. ✓
- **No placeholders:** every section is concrete; the honest ceiling and the cosmetic-averaging caveat are stated, not hidden. ✓
- **Internal consistency:** §1's "exaptation lives on the body graph" matches §7's "regulation can't mint a 16th function" and Phase 2's honest framing. The determinism stance (§3) matches A2's pacing seam (§4) and the relax-later note (§9). ✓
- **Ambiguity:** the determinism decision is explicit (deterministic now, swappable seam, relax later); the proxy-vs-physics roles are explicit (proxy selects per-individual; physics ground-truths per-species). ✓
