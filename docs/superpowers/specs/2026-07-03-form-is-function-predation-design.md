# Form-is-Function Predation — Umbrella Architecture Design

**Date:** 2026-07-03
**Status:** Architecture spec. Governs the redesign's *structure* and cross-cutting constraints; spawns per-bucket specs (each bucket gets its own spec → plan → implementation cycle).
**Branch context:** `embodied-substrate`.

---

## Goal

Replace stat-driven predation — `carnivory²` (attack) contested against `speed` (evasion) — with a **staged contest between two bodies' capabilities derived from form + physics**, on an encoding that can later host organs and open-ended novelty.

## Why now — the motivating finding (verified by two code traces)

The entire predation contest today reads only **`carnivory` (stat) + sense genes (stat) + body mass → `BodyRadius`** (the one wired form quantity). Every other form capability is **computed by the substrate and then ignored by the loop**:

- `mouth`/gape — computed (`BodyGraph`), read only as feeding intake, never for prey-size.
- `F_Crack` "jaws" — computed, used only to chew *plants* (grazing palatability), never in a bite/grip.
- `bulk` — computed, used only as legacy defense, which is *gated off* under the embodied path.
- `agility` — a *real* drag-set yaw (torque vs yaw-drag ∝ moment-arm³), plus a proxy scalar; both unused for evasion (`escapeAgility`/`huntAgility` ship at 0, and straight-line policies give turning no purchase).
- burst acceleration — genuine F=ma + added-mass physics exist, but there is no gait throttle to trade cruise for a fast-start.

Evasion today = **detection + top speed, only**. The redesign is therefore mostly **wiring quantities that already exist** — the `huntAgility`/`escapeAgility` hooks are literally scaffolded-then-disabled. Direct evidence of the decoupling: during the recent population boom, `mouth` fell 25.7 → 12.8 and `bulk` 2.6 → 0.83 — attack/defense morphology *atrophied* because nothing selected on it.

## Scope

This spec governs the **architecture** (buckets **B2–B7** + the **Foundation** seam) and the cross-cutting **encoding constraints**. It does **not** contain per-bucket math (envelope formulas, overpower curves, control-coupling functions) — those live in each bucket's own spec.

**B0 (consolidate the current uncommitted session work)** and **B1 (the population runaway)** are **prerequisites / parallel tracks**: they must be resolved to build on a clean baseline, but they are not form-is-function questions and are **not designed here**.

---

## Thesis

A predation encounter is a **staged contest — `find → close → seize → consume`** — where each stage reads **capabilities computed from the phenotype and intents produced by the controller**, never stats. "Predator," "attack," and "evasion" cease to be numbers and become *what a body, run through physics, does*.

## Architecture — the layers

```
Genotype (BodyGraph parts  +  TraitRegistry descriptors)      ← an ORGAN = a part that owns descriptors
   → Phenotype (form metrics + trait values + LIVE state: WakePower, pos, vel, energy)
   → Capabilities   interface ICapabilities                   ← the organ-ready SEAM (reads; +Emit write at B6)
        v1: GeneFormCapabilities (reads mouth/agility/bulk/eff[]/WakePower)
        B6: OrganCapabilities    (reads organs on the BodyGraph)   ← swapped in; nothing above changes
   → Control        interface IController                     ← WHEN capabilities are used (the proto-brain)
        v1: ReactiveController (evolvable sensor→activation couplings)
   → Effectors (steer, throttle gait, fire discharge, emit into a field, bite…)
   → Encounter (PredationSystem: find→close→seize→consume)  +  World fields
```

**Layer responsibilities**

- **Genotype** — `BodyGraph` (open-ended part graph) + `TraitRegistry` (descriptor-based trait table, B7). An organ is a part that owns trait/coupling descriptors (B6).
- **Phenotype** — static form metrics (mouth, agility, bulk, mass, fineness…) computed at birth + live state (`WakePower`, pos, vel, energy) updated per tick.
- **Capabilities** (`ICapabilities`) — see the frozen contract below.
- **Control** (`IController`) — see the frozen contract below.
- **Effectors** — apply the controller's activation outputs (steer, gait throttle, fire organ = `Emit`, bite). The controller's `Emit` activation *is* the capability write-side; there is no separate emit effector.
- **Encounter** (`PredationSystem`) — owns the staged contest; extracts today's scattered `PredationSense`/`PredationHeading`/`GripStep`/`ResolveCaptures`. Reads `ICapabilities` + `IController` activations.
- **World** — persistent spatial **fields** (the four modalities below) that capabilities read *and write*; the shared medium for sensing, signaling, stigmergy, co-option.

### The two frozen contracts (the seams every bucket builds against)

**`interface ICapabilities`** — all "vs" methods are evaluated against the encounter's opponent:

| member | meaning |
|---|---|
| `Detect(modality) → strength/range` | how far/well THIS body senses in a channel |
| `Signature(modality) → level` | how detectable THIS body is in that channel (emergent from `WakePower`/effort) |
| `Sense(field, pos) → scalar` · `SampleGradient(field, pos) → vec` | read a world field at a point (foraging, trail-following) |
| `Reach(vsTarget) → range` | strike reach vs the target |
| `GripRate(vsPrey) → rate` | grip accrual (gape / jaw / size-ratio inputs) |
| `Overpower(vsPrey) → factor` | subdue factor (size **ratio**, jaws) |
| `Evade(vsPredator) → factor` | grip-slip / escape factor |
| `CanDigest(prey) → bool` | digestion gate — surfaces the B5 digestion physiology trait through the seam |
| `CanCapture(prey) → bool` | **derived predicate**, not a stat: `Reach reachable AND GripRate(prey)>0 AND Overpower(prey) ≥ 1` |
| `Emit(field, strength[, payload])` | **write** into a world field. *Introduced at B6*; v1 `GeneFormCapabilities` is a no-op |

`modality` and `field` are the same four-valued enum: **{ vision ↔ light, smell ↔ chemical, lateral-line ↔ flow, electro ↔ electric }**.

**`interface IController`** — the swap boundary for reactive → network → learned → inhabited:

```
Decide(perceptions, internalState) → activations
  perceptions   : Detect(...) outputs + Sense/SampleGradient reads (prey, threats, gradients)
  internalState : { hunger, threat, energy }
  activations   : per-effector levels { headingBias, gaitThrottle, fire(organ), emit, huntIntent, fleeIntent }
v1 ReactiveController: activations = evolvable_couplings(perceptions, internalState)   // deterministic
```

**Load-bearing invariant (restated precisely):** the **Encounter** reads only `ICapabilities`, sensed world state, and the **activation outputs of `IController`**. The **Control** layer reads only `ICapabilities`, perceptions, and internal state. **Neither reads `carnivory`/`eff[]`/trait fields directly.** Behavior traits (disposition) enter *only* through the controller's couplings; physiology (digestion) enters *only* through `ICapabilities` (`CanDigest`). This is what makes "genes today / organs tomorrow" a *swap*, not a *rewrite*.

**Code home:** `TraitRegistry`, `ICapabilities`/`GeneFormCapabilities`, `IController`/`ReactiveController`, and `PredationSystem` are **new responsibility-owning types** (not partial classes), which `OceanColony` delegates to — consistent with the standing God-class-decomposition goal.

## The encounter stages

Stages state **architectural requirements**; the mechanism *and* math for each are owned by the named bucket spec.

- **find** *(→ B2 spec)* — each side's `Detect(modality)` vs the target's `Signature`. **Required:** two-sided (predator detects prey; prey detects predator) and multi-modal with **per-sense trade-offs that yield non-dominance (rock-paper-scissors)** — no single sense wins everywhere. (Illustrative trade-offs — light-gated vision, dark-but-diffuse smell, motion-only lateral, short-range electro — are B2's to fix.)
- **close** *(→ B3 spec; burst → B4)* — **Required:** the closing/tracking outcome must key on **relative velocity/heading**, not scalar distance, so `agility` gets purchase; and a real burst gear (B4 gait throttle). *Until B4 lands, B3 ships close with burst stubbed to cruise-only.*
- **seize** *(→ B3 spec)* — **Required:** a **two-sided contest** where prey `Evade(vsPredator)` opposes predator `GripRate(vsPrey)`, with overpower **relative** (predator/prey size ratio) — resolving today's size-sign contradiction (SP3 geometry makes big prey *easier*; legacy makes big prey *safer*). ("strike-slip": the prey shears/slips out of the grip faster than the predator re-grips — mechanism is B3's.)
- **consume** *(implemented by `PredationSystem`, B3)* — energy transfer gated by `CanDigest(prey)` (the demoted `carnivory`, a B5 physiology trait surfaced through the seam).

**Emergent predator role (honors the invariant):** hunting is an **intent produced by Control**, not a trait read by the Encounter. `ReactiveController` couples the **disposition** behavior trait (B5) with `Capabilities(c).CanCapture(prey)` to emit a `huntIntent` activation; the Encounter acts on `huntIntent`. So "predator" is a *realized role* — the controller chose to hunt **and** capture succeeded — with no `carnivory ≥ 0.5` cutoff and no raw trait read in the contest. `carnivory` splits into a **disposition** behavior trait (Control) + **digestion** physiology (`CanDigest`).

---

## Encoding tier — binding constraints on every bucket

### B7 — TraitRegistry (how genes are added)

A trait is a descriptor:

```
{ name    : string
  mutate  : (gene, rng) → gene            // deterministic, no new RNG stream
  upkeep  : (phenotype) → energy/tick     // the metabolic cost
  benefit : how it feeds a capability or controller coupling   // (per-bucket specifics deferred)
  hostPart: (optional) the BodyGraph part that owns it → the B6 organ hook }
```

**Mutation, inheritance, `InvestSum`, and the species genome-vector iterate the registry** — no hard-coded `F_*` indices in those paths. Adding a trait = registering a descriptor. This is both the near-term gene-add convention *and* the organ stepping-stone: an organ (B6) is a part whose `hostPart` owns trait descriptors.

### B6 — Organs = composable primitives + world media (emergent, not enumerated)

Organs are **not** a catalog of named types. A part expresses **coupling primitives** — `(field, emit|sense, strength·form)` where `strength·form` is a strength coefficient scaled by a form metric — over the four world fields. **Force/thrust is a separate effector coupling, not a world field** (the world-field set stays four everywhere). An "organ" is a part's current *bundle of couplings*.

- **Co-option is free** — function *is* current couplings, so a mutation adding a sense-coupling to a locomotion part turns it into a sensory leg (the sea robin) with **no new type invented**. You can't co-opt an atomic "leg organ" into a "sensor organ", but you *can* add a sense-coupling to a part that happens to be a leg. This is why primitives-not-organs is non-negotiable.
- **Novelty emerges** — a chemical trail = (emit-chemical coupling) + (a **persistent advecting** chemical field) + (chemo-`Sense`/`SampleGradient` + follow-gradient behavior) + a social selective reason. Never coded as a "trail organ."
- `ICapabilities` gains its **write** side (`Emit`) at B6; the **read** side (`Sense`/`SampleGradient`) exists from v1 for foraging.
- **Honest limit:** the encoding *enables* novelty; the **ecology** (selective gradients, kin/social structure for cooperative signals) decides what actually evolves. Niche diversity remains the ceiling.

### Organ-ready seam (the invariant tying B6/B7 to everything)

Because Encounter and Control read only the two contracts above, and traits/organs both resolve through the registry + capability layer, the gene→organ transition swaps implementations without touching the contest. **Every bucket must honor this seam** — no direct `eff[]`/`carnivory` reads in encounter or control code.

## Control layer — WHEN capabilities are used

Activation is **evolved, not coded.** `IController.Decide` maps perceptions + internal state → effector activations via **evolvable couplings**. **Cost makes the control problem real:** every activation (discharge, burst, emit) costs energy + raises `Signature`, so firing-always is selected against and evolution *discovers* the context (e.g., an electric organ fires when hungry-and-prey-close-or-cornered, because that is what pays).

- v1 = `ReactiveController` — reflex arcs, parameter-coupled, deterministic.
- Same seam trick as organs: deepen to a **network → lifetime learning → an inhabited agent**, behind `IController`, without changing effectors. This is the embodiment doorway (the `fixed → evolvable → learned → inhabited` progression).
- **Discipline:** never hard-code activation heuristics (`if prey-near discharge`) — that is the carnivory-as-stat mistake applied to behavior. Give the primitive + the cost; evolve the "when."

## World media

A small set of **persistent, spatial, advecting fields** — the four modalities: **chemical, flow, light, electric**. Capabilities read (`Sense`/`SampleGradient`) and write (`Emit`, B6) them; the field carries information across creatures and time (stigmergy, signaling, co-option). Status:

- **Existing (confirm during B2/B6):** plankton/chemical, currents (flow), light-by-depth.
- **Likely new (B6):** a persistent, followable chemical-trail field; and an **electric field** (no persistent electric medium exists today).

---

## Bucket decomposition, interfaces, dependency spine

| # | Bucket | Delivers | Owns / consumes | Depends on |
|---|---|---|---|---|
| **B0** | Consolidate (prereq) | Commit session work; revert demo tuple; re-baseline oracle; verify netCruise > eval | — | — |
| **B1** | Population regulation (parallel) | Tame the runaway boom | — | — |
| **Foundation** | Seam scaffold | Stand up **empty** `ICapabilities`+`GeneFormCapabilities`, `IController`+`ReactiveController`, `TraitRegistry` skeleton, and **extract `PredationSystem`** — all wired to **today's behavior, byte-identical** (`GeneFormCapabilities` returns current effective values; `ReactiveController` reproduces the current hard-coded policy) | *owns* all four seam types | — |
| **B2** | Perception (FIND) | Two-sided envelope + weaknesses; emergent `Signature` from `WakePower` | *owns* `Detect`/`Signature`/`Sense` impls; *consumes* world fields | Foundation |
| **B3** | Encounter (CLOSE+SEIZE+CONSUME) | `PredationSystem` staged contest; ratio overpower; relative-velocity capture; strike-slip; emergent role; consume via `CanDigest` | *owns* `Reach`/`GripRate`/`Overpower`/`Evade`/`CanCapture`; *consumes* B2 detect, B4 burst (stub until then) | Foundation, B2 |
| **B4** | Motor / burst | Gait throttle in `SwimEval`/`SteerableEbtBody` (first real Control coupling) | *owns* a throttle effector + the first `ReactiveController` coupling; *consumes* `IController` | Foundation |
| **B5** | Non-physical traits | Disposition, digestion, behavior (boldness/flee/pursuit/sociality/timing), life-history, physiology, signaling | *populates* `TraitRegistry` + `IController` couplings + `CanDigest` | Foundation, B7 |
| **B6** | Organs | Coupling primitives + media; `OrganCapabilities`; `Emit` write side; electric + trail fields | *swaps* `ICapabilities` impl; *extends* world fields | Foundation, B2/B3 seams |
| **B7** | TraitRegistry | Descriptor genotype (iterated by mutation/inheritance/InvestSum) | *owns* the registry contract | Foundation |

**Dependency spine:** **Foundation** stands up every seam first; **B7** underpins B2/B5/B6 (B2 needs only the registry skeleton); **B2 → B3** is the core path; **B4** feeds B3-`close` (soft — B3 ships a burst stub until B4 lands); **B6** is the organ swap that B2/B3 are built ready for; **B5** composes over all.

**Build-order lean:** B0 + B1 (solid ground) → **Foundation** → B7 skeleton + B2 (built organ-ready) → B3 (burst stubbed) → B4 (replaces the stub) → B5 → B6.

## Determinism, performance & testing

- **Determinism:** every behavior-changing bucket **re-baselines the embodied oracle** (`EmbodiedChecksum` EXPECTED) and keeps **feature-flag-off byte-identity** — the "gate-0" baseline: with a bucket's feature flag OFF, `EmbodiedChecksum` must reproduce the prior baseline byte-for-byte. No new RNG; id-order resolution; reset static state in `Start`.
- **Performance (this is the ALL-embodied substrate — every motile creature runs the full stack):** **no per-tick heap allocation** in capability/controller/encounter hot paths (pool or struct-of-arrays; the per-creature `ICapabilities`/`IController` must not allocate per tick); the encounter broad-phase **reuses the existing `SpatialHash`**; every behavior-changing bucket passes a **measure-first gate** (worst-CPU / worst-GC frames) before merge. This is a hard lesson from prior whole-frame perf misses.
- **Testing:** `ICapabilities`, `IController`, `TraitRegistry`, and the stage predicates are pure/deterministic and **unit-testable in isolation** (like the existing `GripStep`/`SpatialHash` EditMode tests) — no running sim. "Computed-but-unused → wired" changes are testable as behavior deltas (e.g., a gape gate changes which prey are targetable).

## Global constraints

- **Determinism is sacred** (research reproducibility — this project targets a paper).
- **Anti-arbitrary:** every capability/trait must be a real derived-from-form quantity *or* an irreducible physiology, each with a real **cost** — no free stat knobs.
- **Cost-for-everything:** capabilities and activations cost energy/signature; this is what makes selection *and* control meaningful.
- **Interface-only reads** in encounter/control (the organ-ready seam).
- **Perf boundary** (above) is a merge gate, not an afterthought.

## Non-goals (this spec)

- Full organ *implementation* (B6 is *constrained* here, built later).
- Learned/network control (v1 is reactive; seam only).
- Sexual reproduction / species-as-emergent (separate thread).
- Fixing B1 (referenced, not designed).

## Open risks

- The **gait throttle** (B4) reopens the gait-amplitude question (previously settled as an emergent floor) — it is now a real control channel, not a floor.
- **Cooperative novelty** (chemical trails) needs social/kin structure to be selected; may not emerge under pure individual selection.
- **netCruise 0.87 > eval 0.70** unverified (real morphology vs. dense-crowd artifact) — resolve in B0.
- **Scope:** six buckets + Foundation + encoding tier is large; discipline = one bucket per spec/plan, the umbrella holds the interfaces.
