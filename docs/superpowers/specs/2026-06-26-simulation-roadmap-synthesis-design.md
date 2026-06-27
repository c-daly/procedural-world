# Simulation Roadmap — Synthesis & Forward Plan

**Status:** synthesis / design for owner approval (2026-06-26).

**Purpose.** Reconcile the project's parallel review streams into one coherent roadmap the
owner can build from. It is the *integrator* output the biology review explicitly anticipated
("one of several docs … an integrator will reconcile").

**Synthesizes:**
- **Biology / ecology** — `2026-06-26-ecological-realism-overhaul-design.md` (the M1–M5 program),
  plus `ecosystem-carrying-capacity`, `evolution-of-form`, `emergent-taxonomy`,
  `virus-kingdom` / `virus-tribe-balancer`, `plant-organism-model`, and the
  `sea-to-land-transition` designs.
- **Software engineering / architecture** — `2026-06-23-consolidation-optimization-audit.md`
  (treated as **code-only**; any biological-fidelity commentary from engineering reviews is out
  of scope and ignored, per owner direction 2026-06-26), the `area0`–`area4` plans, the
  `master-sequence`, **plus a direct read of the live source** (file sizes, the
  `OceanColony`/`AnalyticsScreen` structure) so the engineering claims are grounded, not inherited.
- **Embodiment** — the `docs/ocean-sim-embodiment/` set (feasibility, Talos sim-spec / ROS 2
  contract, integration roadmap).

**Method.** A 20-document, 26-agent cross-lens read (biology / software-engineering / embodiment /
product) → per-lens synthesis → integration → completeness critique, then four rounds of owner
steering that re-centred the plan. The owner decisions that shaped it are recorded in §2.

---

## 1. Thesis — the desired product

**Text, used exclusively, is an insufficient substrate for proper learning.** That is the root
motivation. The product is a single Unity world-simulation whose job is to be a **grounded,
non-text, consequence-bearing substrate** in which the owner's AI cognitive core (**Sophia**, part
of the **LOGOS** framework) can *autonomously occupy a body and learn* — continuous perception and
action with real stakes (energy, predation, reproduction, death, selection) that a text corpus or a
gridworld cannot provide.

From that root, two commitments follow:

1. **Fidelity is the product, not polish.** You cannot ground learning in a world that fakes its own
   causality. The sim's signatures — trophic pyramid, carrying capacity, blooms and deserts,
   speciation, taxonomy, plant form, the sea-to-land crossing — must be **derived** from conserved,
   closed-loop, relational constraints, not imposed by tunable coefficients. The credibility of the
   world *is* what makes it worth learning in.

2. **The agent occupies the world autonomously.** Sophia inhabits a creature with its own
   survival-grounded drives — affect grounded in genuine selection pressure, not hand-tuned rewards.
   This is the LOGOS thesis, and it is exactly what CWM-G (Sophia's grounded, JEPA-style world model)
   is starving for today with its synthetic stubs.

**Embodiment is deferred, not abandoned.** The owner's current interest is the *simulation*; the
embodiment loop, CWM-G grounding, and any sim-to-real transfer to a physical **TurtleBot3** are a
later annex (§8). The roadmap's job now is to make the world faithful **while keeping the embodiment
door cheap to open** — protected by a handful of near-zero-cost guard-rails (§8.1), because almost
everything the agent will need (determinism, a data-only tick, a reusable physical body,
splittable perception, a clean trait vocabulary) is something good simulation hygiene wants anyway.

> **One line:** build a world faithful enough that an autonomous agent can learn in it the way it
> never could from text — and don't foreclose that agent while building it.

---

## 2. Owner decisions on record (2026-06-26)

These reshaped the analysis's original (transfer-centric) ordering into the plan below.

| # | Decision | Effect on the plan |
|---|---|---|
| D1 | **Sequencing: embodiment-leaning *parallel*** — read as "de-risk the *seam* cheaply, don't optimise for a *robot*." | Two interlocking tracks; engineering leads, biology is the spine. |
| D2 | **North star: a faithful sim is paramount** — "a worthwhile place for Sophia to practice learning." | Biology-credibility epochs become the core spine; transfer demotes. |
| D3 | **Control model: Sophia acts *autonomously*** (own drives, survival-grounded), not teleoperated. | Embodiment annex aims at autonomous occupation + CWM-G, not robot teleop. |
| D4 | **Text-exclusive is insufficient** — the grounding rationale. | Fidelity is the product; CWM-G grounding is the eventual payoff, not a throwaway. |
| D5 | **Simulation first; embodiment can wait** — "as long as we don't paint ourselves into a corner." | Embodiment → deferred annex + cheap guard-rails (§8). |
| D6 | **Software-engineering work was under-weighted** — specifically the monolithic God-classes. | A first-class **Engineering & Architecture track** (§5), decomposition-led. |

---

## 3. Where the system is today (grounded)

**Landed / live:**
- A **LOD ocean ecology**: a data-far O(N) tier (`Ent` as a plain record, `FarTick` over arrays) and
  a physics-near avatar tier (`Swimmer` within `nearRadius`).
- A unified **trait architecture** (continuous fields × evolvable trait-vectors × matching × narrative;
  every trait paired with a field and taxed by `InvestSum`); **BodyGenome** form evolution
  (recursive `PartGene` tree, continuous reversible alleles).
- A 3-tribe trophic balance running at an accepted **"natural lean."**
- **Research-grade determinism**: seeded `System.Random`, strict draw-order discipline; baseline
  the first census reads D=39 R=105 at seed 20260621 (the older `D≈355` figure is **stale** — the sim's balance evolved since 2026-06-23). Verification = run-to-run reproducibility of the stripped `[LIFE]` sequence (fps token onward stripped). **Caveat (measured 2026-06-27):** that reproducibility was *broken* — an async-currents thread race + two unreset RNG streams (`navRng`, `_geneRng`) — and is now restored for the data tier (`maxAvatars=0`) by commits `21215c6` + `eaa7bbd`; the near-field physics tier stays non-deterministic by design.
- Several **correct foundations to preserve** (do not regress): conserved predation (`predConserve=1`,
  only a one-tick-lag leak), emergent *local* per-cell/per-vent density dependence (the hardcoded
  `carryingCap` governor is OFF), Holling type-II saturation, vent chemosynthesis as a
  budget-constrained base, the biological-pump topology, and implicit selection (no explicit fitness
  function).
- **Taxonomy / plant scaffolding has begun** in code but is uncommitted (`Taxonomy.cs` 521 L,
  `TaxonomyNames.cs` 428 L, `PlantSpeciesState.cs`, `Clade.cs`).

**Faked today (the fidelity gap):** production is light-only (no conserved nutrient); the
producer→grazer link is unconserved (independent `grazeRate`/`grazeImpact`, donor-controlled
share-split); remineralization is a pure destruction sink; metabolism is linear in mass with no
temperature term; predation reads summed cell biomass with no size/prey selectivity; species are cut
by a fixed 0.90 cosine ruler; forms weakly drive fitness; taxonomy is (was) a fixed 6-name lookup.

**Designed but unbuilt:** ecological-realism M1–M5, the conserved-economy substrate, evolution-of-form
radiation, emergent Linnaean taxonomy, the kill-the-winner virus, plants-as-organisms (P0–P8), the
sea-to-land arc. Most ship with byte-neutral-first phase ladders ready.

**The engineering reality (the §5 driver):** two **God-classes** dominate the codebase —
`OceanColony.cs` is **3,137 lines** and `AnalyticsScreen.cs` is **2,697 lines**, together ~5,800 lines
and roughly **5× the next-largest file** (`WorldSampler` 538, `Taxonomy` 521, `BodyGraph` 458).
`OceanColony` alone carries ~10 unrelated responsibilities (data model, the sim hot path, genome math,
virus, avatars, UI, a ~1,000-line analytics/census subsystem, binning, naming, debug). Every new
biology epoch currently dumps more code into this same file.

**Known sharp edges:** the `Graph.cs` vmax up-only ratchet (silently flattens every chart), per-frame
IMGUI GC (~60 KB/frame), and `Physics.BakePhysXCollisionMeshData` main-thread spikes (45–69 ms) during
terrain streaming.

---

## 4. Invariants (the rules every change obeys)

Shared by all lenses; each is simultaneously a quality rule *and* a future-embodiment enabler.

1. **Augment, don't rewrite.** Every behaviour-changing term ships behind a blend/gain knob that
   defaults **byte-identically to today** (`matBlend`/`kBlend`/`virulence`/`gain=0`). Ramp one dial at
   a time; any dial→0 is instant, code-free rollback. A single RNG draw *before* the `>0` guard breaks
   byte-neutrality and the whole method.
2. **Seeded determinism is a hard contract.** Preserve the shared-RNG instance and exact draw order
   through every refactor and every new field. It is the verification method (no unit tests), and the
   future agent-reproducibility guarantee — one investment, two payoffs.
3. **The LOD invariant.** Data-far tier stays abstract and **O(N)** (never O(N²)); new subsystems are
   amortized **fields / per-species mean-fields**, never entities; physics lives only in the bounded
   near tier.
4. **Single source of truth.** One `TraitSchema`, one `Measure()→Morpho` walk, one genome→phenotype
   path shared by data tier and rendered body, so the named thing and the drawn/simulated thing cannot
   desync.
5. **Live verification.** Small individually-verifiable commits; exactly **one** coupled re-tune pass
   per coupled bundle; perf read via `get_worst_cpu/gc_frames`, never the fps HUD; edit `.cs` while
   stopped, recompile, play, read `[TAG]` logs/panels, stop, commit.
6. **Forward-only render; no git attribution trailers** (owner CLAUDE.md).

---

## 5. Track A — Engineering & Architecture (leads, then runs throughout)

The codebase cannot absorb M1–M5 + plants + virus + taxonomy on top of two 3,000-line God-classes.
Decomposition is **not a detour from the simulation work — it is the precondition for doing it
safely.** This track leads (A0 front-loads), then becomes a standing discipline.

### A0 — Decomposition & foundations (front-loaded, in S0)

**The problem is responsibilities, not line-count.** So the fix is genuine extraction into cohesive
types that each own one job and talk through a defined interface — **not** `partial` classes, which
split the *file* but leave *one class still doing everything*: same coupling, same shared mutable
state, nothing actually isolated or independently testable. Real extraction is harder, because
`OceanColony` shares the `Ent[]` arrays, the per-cell grids, and the RNG across its jobs and the hot
path has strict draw-order discipline — so it is done **incrementally, inert units first, the
determinism-critical core last, each step verified byte-identical** by the seed-locked hard-diff (the
operations and their order don't change — only their home does).

**Target architecture** — each unit owns one responsibility and communicates through a defined interface:

| Unit | One responsibility | Determinism exposure |
|---|---|---|
| `Ent` + `ColonyState` | the entity arrays + per-cell grids (owned state) | data |
| `PopulationSim` | the deterministic step: `FarTick` → move / perceive / feed / predate / reproduce / die; owns the `Ent` arrays + RNG + draw order | **the core — extract last** |
| `Genotype` / `TraitMath` | genome & trait math (`GenomeVec`, `MutateEff`, `Palatability`, `BodyVecM`, `Cosine`) | RNG-drawing parts take the shared `rng`, keep draw order |
| field classes (+ new `AnimalVirusField`) | each scalar field's tick (plankton / snow / ocean already separate) | self-contained |
| `ColonyAnalytics` / `Census` | read sim state → stats, census, `[TAG]` logs, notables | **reads a read-only view; draws no sim RNG** |
| `ColonyAvatars` | the near-tier `Swimmer` GameObjects for the visible set | none (presentation) |
| `ColonyInspector` / UI | `OnGUI`, inspect, pick, warp-to | none (presentation) |
| `OceanColony` (MonoBehaviour) | **thin composition root** — hold config, wire the units, drive `FixedUpdate → sim.Step → analytics.Sample → avatars.Sync` | orchestration only |

**A0 lands the foundations + the safe (inert) end of that extraction:**
1. **Foundations** — **✅ already landed on this branch (verified against live source 2026-06-26; the
   2026-06-23 audit was stale).** `TraitSchema` is the public single-source-of-truth *with* the
   static-ctor assert and hosts `TrophyOf`/`InvestSum`; `Palatability` (`OceanColony.cs:596`) and
   `GridMath.CellOf` (own file) exist with all sites delegating; the `Measure()→Morpho` walk is fused
   *and extended*; the dead-code sweep (`CreatureSwim`/`SwimEval`, legacy `Plankton`, vestigial
   dials/`Ent.shade`/`home`/`TraitNames`/`speedSeed`) is done (commits `0638958`, `2880c5d`). Only
   residue: stale comments in `BodyGraph.cs` L291–305 + an un-asserted `worldSize`/`n=256`
   field-alignment invariant. **So A0's real work is the extractions (below) + the legibility items.**
2. **Extract the determinism-inert units** (they touch no sim RNG/draw-order, so the `[LIFE]` diff is
   unaffected and risk is low): `ColonyAvatars`, then `ColonyInspector`/UI.
3. **Extract `ColonyAnalytics`/`Census`** behind a **read-only view** of colony state — the single
   biggest decoupling (~1,000 lines that aren't simulation). Verify it reads at the same tick points
   and perturbs no RNG (seed-locked diff). *That read-only view is also the future agent observation
   substrate — guard-rail §8.1 falls out for free.*
4. **Legibility:** fix the `Graph.cs` vmax ratchet (it silently flattens every series — must precede
   any analytics-driven tuning) + ship the always-on **GC-free ring-buffer telemetry** + opt-in
   analytics (zero cost when closed) — the only verification harness the no-unit-test economy has.

Treat `AnalyticsScreen.cs` the same way: extract **per-tab renderer classes** over shared series/graph
infrastructure (real types, not partials).

> **Gate A0:** every extraction is byte-identical under the seed-locked diff; foundations land
> byte-neutral; analytics is legible, opt-in, zero per-frame GC.

### A1 — The core extraction & perf (early)

1. **Extract `Genotype`/`TraitMath`** — genome/trait math becomes real units; the mutation path keeps
   the shared `rng` instance and exact draw order (seed-locked diff). Overlaps audit #24.
2. **Carve out `PopulationSim`** — the `Ent` arrays + the step move out of the MonoBehaviour into a
   plain class that *owns* the determinism, leaving `OceanColony` the thin orchestrator. The most
   delicate extraction (state ownership + the draw-order-critical hot path), so it goes **last** and is
   seed-locked. *Its clean `Step(dt)` is also the future `driven`-clock seam — guard-rail §8.1, again
   for free.*
3. **Promote the animal-virus to an `AnimalVirusField`** (matching `PlanktonField`/`MarineSnowField`) —
   sets up S3's virus as a field, not entities.
4. **Perf (each determinism-safe):** IMGUI GC dedup; `FarTick` cell/perception/acuity cache taken
   **post-`Move`** (audit #13); single-pass `Log()` partition (double accumulators matching
   `Enumerable.Average`); pool `eff[]` + dead `Ent` records (fully zero/reset, still `id=nextId++`);
   **off-thread PhysX collision bake** — pure perf, no ecology risk, a good warm-up workstream.

### A-ongoing — Standing discipline (through S1–S4)

- **New biology code lands in the right module, never back in the monolith.** "Don't grow the
  God-class" is a standing rule; each epoch's new mechanics attach to clean seams.
- **Saved-state / `GenoVec`-length migration.** Adding *any* trait dimension (`F_Immune`, `P_Emerge`,
  sessility/tropism, ornament/preference) changes `F_Count`/`P_Count`/fingerprint length and ripples
  into Taxonomy centroids, naming, and persisted scenes. Every new-trait epoch handles this
  explicitly (tail-append, keep retired slots inert rather than reindexing — e.g. `F_Loco`).
- **Verify activation, not just byte-neutrality.** A gated feature can ship "byte-neutral success"
  while structurally dead (e.g. an empty `present[]` that `Clone()` propagates). Confirm the feature
  actually activates when its dial is ramped.
- Seed-locked diffs, one-dial-at-a-time, `get_worst_*` for perf — always.

### A-late — The capstone (deferred, its own session)

The **one-`Genotype`/one-`Reproduce` unification** (audit #25) collapses the two parallel heritable
systems into a single `Genotype.Reproduce(rng)`. High value, but it is the one place draw-order can
silently break — **it gets its own determinism-locked session**, after A0/A1 land, not folded into any
biology epoch.

### A-DI — Dependency Injection / Inversion of Control (the wiring principle)

Decomposition pays off only if the extracted units **depend on interfaces and receive their
collaborators**, never reaching back into the monolith or `new`-ing concrete dependencies in the hot
path. Grounded in this build's constraints (IL2CPP/AOT, a deterministic `FixedUpdate` loop, two-phase
seeded init), the decision is **manual constructor injection against interfaces, wired once at the
`OceanColony` composition root — no reflection DI container.**

- **`OceanColony` is the single composition root and becomes a thin driver.** In `Start()`, *after*
  `rng = new System.Random(seed)`, build the graph in explicit dependency order (load-bearing — `rng`
  must exist before any unit that draws): `rng` → fields → stateless `TraitMath`/`Genotype` →
  `PopulationSim(rng, navRng, fields, clock)` → `SwimmerAvatarFactory` →
  `ColonyAvatars(transform, this, factory)` → `ColonyAnalytics(view)`. Collaborators live in `readonly`
  fields, **resolved once, never re-resolved per frame**: `FixedUpdate → _sim.Step(dt)`,
  `Update → _avatars.Sync(...)`.
- **This is genuine IoC and is container-agnostic.** One root, a shallow static graph of ~8 plain
  classes resolved once: a 15–30 line hand-wired `Start()` gives full IoC with zero reflection, zero
  package, zero per-frame cost. It forecloses nothing — the day a real trigger appears (a *second*
  composition root, or per-scene scoped sim lifetimes), a **VContainer** `LifetimeScope` (source-gen,
  AOT-safe) can wrap the **identical** constructors with no class rewrite. **`Microsoft.Extensions.DependencyInjection`
  is rejected for this build** — it activates via runtime reflection (`ActivatorUtilities`), the exact
  thing IL2CPP strips.
- **Interface seams (each a one-job boundary, all AOT-trivial):** `IAvatarHost` (sim→avatar nav;
  exists) · `IAvatarFactory`/`IAvatar` (pulls GameObject/physics out of `ColonyAvatars.Sync` so the
  membership logic tests with no GameObjects) · `IClock` (wraps `Time.fixedDeltaTime`/`Time.time`; the
  driven step + the headless aging clock) · `IColonyView`/`ICensusSource` (read-only view for analytics
  — also the future agent-observation substrate, §8.1).
- **RNG is injected by concrete reference, not behind an abstraction.** `PopulationSim` takes the
  seeded `System.Random` (and the independent `navRng`) as named ctor params — the determinism contract
  *is* that exact draw-order algorithm. An `IRandom` is not introduced to swap implementations; if ever
  added, its only production impl wraps `System.Random` verbatim and exists solely as a recording spy
  for tests. (Reconciles with Invariant 2.)

### A-Test — Testing (first-class pillar; keystone = the golden-master determinism test)

The project has **no unit tests today**; verification is a manual, seed-locked, eyeball `[LIFE]` diff —
trustworthy but not automated, re-run by hand every commit. This pillar makes the *existing* invariant
executable, then deepens it as the DI seams land. The real prerequisite is **not DI — it is that no
`.asmdef` exists** (the code is one predefined `Assembly-CSharp`; a test assembly can't reference that).
Unity Test Framework 1.7.0 is already installed.

- **Pillar 0 — assemblies first.** Land a runtime `ProceduralWorld.Life.asmdef` + an EditMode/PlayMode
  `ProceduralWorld.Life.Tests.asmdef` referencing it, with
  `[assembly: InternalsVisibleTo("ProceduralWorld.Life.Tests")]` so tests see `internal`
  `Ent`/`ColonyAvatars`. Verify byte-identical (it regroups compilation, not draw-order).
- **Keystone — golden-master determinism test (automates the manual `[LIFE]` diff).** Capture once,
  from a known-good run, the stripped `[LIFE]` census prefix at seed `20260621` over a **fixed tick
  budget**, commit it as human-readable golden text + a SHA256; the test asserts hash-equality (dumping
  the actual on mismatch). The `[LIFE]` line is already deterministically formatted and is the existing
  invariant — strip from `' | fps '` (the only nondeterministic tail). **v1 is PlayMode** (the sim
  can't boot in EditMode: `FindFirstObjectByType` vents/sampler/atmo, `Time.time`, an async
  `OceanField`, `Camera.main`): load `SampleScene`, pin `Time.fixedDeltaTime=0.02`, gate capture until
  `CurrentsReady` (`:2849`), run N `FixedUpdate`s, capture/strip/hash/compare. **From here every A0/A1
  extraction commit is guarded by a one-command automated regression, not a hand-run editor session.**
- **Graduation to headless EditMode rides with the `PopulationSim` extraction (A1)** — driving
  `Step(dt)` headlessly requires injecting a `_simTime` clock (replacing the `Time.time` aging reads), a
  synchronous/deterministic currents provider (replacing the `Task.Run` `OceanField`), atmo values, the
  seeded RNG, and vent/sampler data — ~70–80% of the carve-out. The *same* golden then runs with no
  scene/physics/camera as a fast CI gate.
- **Unit + interaction tests (enabled by the A-DI seams, EditMode, zero GameObjects):** pure
  `TraitMath`/`Genotype` (`Cosine`, `Palatability`, `InvestSum`/`TrophyOf`, `MutateEff` draw-order vs a
  recording RNG spy); `ColonyAvatars.Sync` membership lifecycle (add / `1.15×` hysteresis / cap / cull +
  the `e.pos` write-back) via fake `IAvatarFactory`/`IAvatarHost`; `ColonyAnalytics`/`Census` against a
  fake `IColonyView` (proving analytics can't write the sim). A per-`Ent` pop-state hash is parked as a
  future deeper signal (brittle to float formatting).

> **Gate additions:** **A0** — asmdef split byte-identical; the golden-master PlayMode test committed
> (golden + SHA256) and green; thereafter it (not the eyeball diff) is the extraction oracle.
> **A1** — the golden-master runs headless in EditMode against `PopulationSim.Step(dt)×N` with the
> identical golden.

---

## 6. Track S — The faithful-world spine (biology)

The credibility program, ordered by dependency. Every term ramps from today's behaviour behind its
blend knob; each epoch is an "area" (small commits, **one** tune pass at its end). New code lands in
the Track-A modules.

### S0 — Foundations & legibility *(= Track A0; shared prerequisite)*
The decomposition + foundations + the vmax fix + always-on telemetry above. Nothing biological
changes; this is the clean, legible base everything else needs.

### S1 — The conserved living economy *(the fidelity keystone)*
Complete the emergent-economy substrate (shared-flux carrying capacity via `GrowthAt` + claim
share-split + the energetic reproduction brake; snow-as-lagged-plankton; **senescence** as a 4th,
density-independent death cause), then land **M1** in damped sub-stages, each behind `matBlend`/sub-ramps:
**(A)** single conserved limiting-nutrient field + Liebig/Monod production → **(B)** consumer-controlled
offtake enforcing the Lindeman ~10% rule (retire decoupled `grazeRate`/`grazeImpact`, wire in the
never-called `GrowthAt`) → **(C)** remineralization-*return* + bounded input/burial (the only two
non-conserved flows) → **(D)** upwelling: couple `OceanField` to vertical `N` transport (new scalar
advection + an Ekman term — *CLAIM-TO-VERIFY*, genuine new field work). **One** coupled economy re-tune.

> **Why first:** it is the keystone of fidelity *and* makes the world self-regulating (a stable place
> to occupy), *and* it is the genuine survival pressure the autonomous agent's affect will ground in —
> three payoffs. Caveat honestly carried: a closed loop **can oscillate or grind down**; the staged
> ramp + input/burial damping + live `[CAP]` verification are the guard, and upwelling (E) is
> lower-confidence/higher-effort than B–D.
>
> **Gate S1:** trophic pyramid / carrying capacity / blooms / oligotrophic deserts / biogeography are
> **derived, not imposed**; the artificial `carryingCap`/`densityBrake` stay off; each signature holds
> multi-minute; byte-neutral rollback intact.

### S2 — Body, predation & form realism
- **M2:** Kleiber burn `mass^0.75`, an Arrhenius/Q10 multiplier on burn *and* remineralization,
  mass-scaled reserves/`reproEnergy`/fecundity (so fasting endurance becomes `~M^0.25`, not inverted).
- **M3:** Sheldon predator:prey **size-ratio window** + prey-specific co-evolving defense (armor vs
  `F_Crack`, agility vs speed), keeping conserved transfer and **O(N)** via per-cell sampling/binning
  (flagged perf risk: may need a size-sorted per-cell structure).
- **Evolution-of-form:** one shared genome walker → form drives loco/hunt/escape/metabolic cost (no
  far/near speed teleport); hold niche optima apart with **exogenously-anchored** `T_niche` (stops
  self-chasing drift under asexual repro) + a mean-normalized `formFit` that redistributes births
  without changing the budget; retire `F_Loco` to a form-derived speed with slot 2 **inert**.
- **Benthic/coastal niche** substrate + the **near-field hunting FSM** (lock→pursue→strike→kill, avatar
  field-roll exemption) — visible predation while the data tier stays abstract.

> **Gate S2:** body size is a payoff-bearing axis; a Sheldon size spectrum + multi-level cascades
> emerge; distinct bauplans hold multi-minute.

### S3 — Emergent speciation, taxonomy & the diversity brake
- **M4:** gap-generating disruptive selection (largely *free* from M1's local depletion) + species
  delimited by **process** on the spatial-contact/dispersal graph (cosine demoted to a gap-calibrated
  heuristic) + a **rank-breadth gate** (kills the singleton-phylum cascade).
- **Emergent 7-rank Linnaean taxonomy** (the in-flight `Taxonomy`/`TaxonomyNames`/`Clade` work):
  uniform lineage+centroid+threshold budding, procedural Latin/Greek names (no `-a`/`-b` tags),
  **one-way establishment latch (R1)**; kingdoms assigned by life-system/metabolism
  (Plantae / Bacteria / Virus / Animalia), not lazy heuristics.
- **Kill-the-winner animal-virus** as a coevolving **field** (never entities), routed to marine snow
  only, behind a throwaway **GO/NO-GO probe**; `F_Immune` resistance trait (one `TraitSchema` slot →
  `MutateEff`/`InvestSum` auto-handle it) for the Red Queen arms race. Stability triad kept:
  `vDecay>0` always, type-II load saturation, host-multiple `vCap`, poorly-matched-virus
  self-extinction.

> **Gate S3:** species fall on real morphospace gaps, not the cosine ruler; 3-tribe coexistence held
> by the *emergent* brake (artificial `densityBrake` never reinstated); taxonomy legible and stable.

### S4 — Plants as organisms & the sea-to-land crossing *(world expansion)*
- **Plants P0–P7:** one shared `BodyGraph` for all multicellular life + a per-species **mean-field
  registry** (mean genome + variance + sparse presence; realized cell = `mean + hash·√var`); two
  tail-appended genes (`sessility`, `tropism`) + a gated `EnsureMouth`; mean evolution by scored
  trial-mean gradient follow; a **variance floor > 0** (the anti-collapse guard giving real
  within-species diversity); bimodal-variance speciation; exogenous plant `T_niche`; **carnivorous
  plants** = the predation shape minus the chase (trap = `gape × carnivory`, no new predation code);
  a `PlantScatter`/`PlantMeshBuilder` embodiment walking the **same** `Develop` tree (no per-plant
  GameObject/physics in v1).
- **Sea-to-land P8 (hard, unscripted):** `P_Emerge` + the exposure field + band-0 land food (keep the
  sea-to-land doc's shelf/exposure/band-0 seam; replace only its per-cell plant strains); three animal
  crossing traits (`F_Air`, `F_Desicc`, `F_Limb`, each independently lethal/gating, `F_Limb` gates land
  travel *and* feeding); margin larval-scatter + a survival-filter conjunction + Baldwin shore
  commitment; reuse `F_Photo` (no new land trophy axis). Hardness ramps **up**, never down.
- **Cross-kingdom taxonomy view** (Animalia ladder first, then phytoplankton=Plantae, vent
  mat=Bacteria, viruses=Virus).

> **Gate S4:** ~a dozen plant species hold multi-minute with real within-species variance; the animal
> land crossing is hard (most pioneers die) and holds — never scripted.

---

## 7. Cross-lens tensions & how the synthesis resolves them

| Tension | Resolution in this plan |
|---|---|
| **Open-ended emergence vs. a stable substrate to occupy** | Pull S1's conserved economy first (self-regulating world) and run control in the bounded near tier; lean on determinism — "unstable" still means *byte-identically replayable*. Creature mortality is a **feature** (genuine survival pressure grounding affect), with `reset(seed)` for episodes. |
| **Realism/breadth vs. minimal-substrate discipline** | Depth-first: S1 economy + S2 form/body make the *existing* world credible on a clean base before S3/S4 breadth; embodiment loop deferred entirely (D5). |
| **Biological realism vs. the O(N) LOD invariant** | All relational mechanics (M3 size-matching, M4 contact graph, mate-finding) use per-cell binning/sampling, never pairwise; subsystems are fields/mean-fields; accept single-nutrient + Ekman term as explicit YAGNI. Flag M3/M4 O(N) as a perf-spike-before-commit risk. |
| **Honest split-*and*-fuse tree vs. the one-way latch (R1)** | Keep the one-way latch for v1 (stability/legibility). Reticulation/fusion only becomes meaningful once an actual-interbreeding graph exists (post-M5), which is itself deferred — so **owner-confirm R1 stays for now; revisit only if/when M5 lands** (§9). |
| **Determinism vs. a future cross-process agent loop** | Dual clock modes (realtime free-run for live; `driven` `step(dt)`/`reset(seed)` for reproducible runs); inject any controlled action at the fixed `Move` point; gate the `Genotype` capstone to its own session. (Guard-rail, §8.1.) |

**Leverage points (one investment, several payoffs):** the analytics/telemetry overhaul is the
verification harness *and* the legibility surface *and* the future read-only observation substrate; the
Track-A foundations are SWE hygiene *and* the agent's compiled observation/action vocabulary; the
byte-neutral blend-knob discipline is safety *and* live A/B *and* the determinism agent rollouts need;
the conserved economy is credibility *and* the survival pressure that grounds affect; the near-tier
grounded-avatar physics (built for biology) *is* the future controllable body.

---

## 8. Embodiment annex (deferred) + guard-rails

Sequenced and ready, but off the critical path until the owner chooses to start it.

- **E-spike:** verify Sophia's **live** action API (R1 — read real code, not `ExecutorShim`); stand up
  the thinnest creature↔Python bridge (one creature publishes `odom`+`range`, accepts `cmd_vel`, a stub
  controller closes the loop). **Hard gate:** does the intent↔continuous boundary hold?
- **E-loop:** the four sim-side seams (controlled-bypass flag, pre-fusion perception split,
  `BuildObservation`/`ApplyCommand`, pinned avatar) + the `driven` clock + EntitySpec core/ext manifest
  → Sophia occupies a creature and acts on its **own** drives in the living economy.
- **E-ground (the payoff):** stream perception-action into `logos_perception` + the JEPA runner; CWM-G
  learns to predict the real continuous world — *the "text alone is insufficient" claim, demonstrated.*
- **E-optional:** ROS 2 port + TurtleBot3 sim-to-real transfer; multi-entity/swarm; transfer-grade
  sensor fidelity. Earned-only.

### 8.1 Guard-rails — keep the door open at ~0 cost

Simulation work must not break these (all are good hygiene regardless):
1. **`FarTick` stays data-only and decoupled from rendering/wall-clock** → a `driven` step/reset stays
   a cheap later add.
2. **Hold seeded determinism + draw-order** through every trait/field addition (`ResetEnt` zeroes every
   new field) → verification method now, agent reproducibility later.
3. **Keep perception *splittable*** — the evolved population may keep fused `Perception`, but never make
   fusion irreversible (the per-modality scalars stay computable).
4. **Build the near-tier grounded-avatar physics once, reusable** (S2/S4) — it *is* the future
   controllable body; don't fork a second one.
5. **`TraitSchema` as the clean centralized vocabulary** (A0 anyway) → the agent's structured
   observation/action interface later.

---

## 9. Open decisions

**Owner leans recorded (none block S0/S1):**

| Decision | Lean |
|---|---|
| First creature Sophia occupies (when embodiment starts) | **Free-swimmer** — truest to *this* world; the planar→differential-drive argument died with the transfer demotion |
| Transport / API shape | **Thin custom API first** ("an API or something similar"); ROS 2 only if/when robot transfer is pursued |
| Taxonomy R1 latch vs. fusion | **Keep the one-way latch for v1**; revisit reticulation only if M5/interbreeding lands |
| Virus target outcome | **Keep the accepted "natural lean"** — the virus is a diversity/coexistence brake, not an even-split forcer |

**Needs owner input when its epoch arrives (S4):** the single/multicellular boundary metric (D-D), the
plant diversity budget (~a dozen species) and variance floor/ceiling (D-F), the distinct-mesh/perf
ceiling (D-G).

**Needs an explicit owner call before S3 builds M4 reticulation** (only if reticulation is ever
pursued): R1 one-way latch vs. fusion. The plan's default is *keep R1*; no action needed unless that
changes.

---

## 10. Deliberately deferred / YAGNI

M5 sexual reproduction (gated on the virus; haploid genome kept) and sexual selection/ornaments; M4
reticulation/fusion; multi-element stoichiometry (full Redfield); diploidy/Mendelian genetics;
anisogamy/sexes; full 3-D circulation (the Ekman term suffices); plankton-field retirement;
plankton-virus + the full virus kingdom (animal-virus first); the cross-kingdom *view* before the
macro-plant tier; the one-`Genotype` capstone (own session); CWM-G grounding, headless/N-parallel
throughput, TurtleBot3 transfer, and transfer-grade fidelity (all embodiment-annex, earned-only);
evolvable longevity (senescence ships fixed-rate first).

---

## 11. Sequencing summary

```
Track A (engineering):  A0 ──► A1 ──────── A-ongoing (standing) ───────────► A-late capstone
                         │      │                                              (own session)
                         ▼      ▼
Track S (faithful world): S0 ──► S1 ──► S2 ──► S3 ──► S4
                        (=A0)  econ   body   spec    plants /
                               keystone form  /tax    sea-to-land
                                              /virus
                                                   ┊
Embodiment annex (deferred): ─────────────────────┄┄► E-spike ► E-loop ► E-ground ► E-optional
                                                        (start when owner chooses; guard-rails hold the door)
```

**Hard ordering facts:** A0 (decomposition + foundations) before all biology; M1 before M2/M3/M4;
virus + `F_Immune` before any M5; plants P0–P7 before P8 (and the exposure/shelf/band-0 seam before
P8); Animalia ladder before the cross-kingdom view; the `Genotype` capstone in its own
determinism-locked session; the embodiment spike's R1 gate before any further embodiment build.

---

## 12. Next step

On approval, this synthesis becomes the input to an **implementation plan** (writing-plans): each epoch
(A0, S1, …) decomposed into the small, individually-verifiable, blend-knob-gated commits the
verification method requires, with the seed-locked diff / `[TAG]`-log checkpoints made explicit.
