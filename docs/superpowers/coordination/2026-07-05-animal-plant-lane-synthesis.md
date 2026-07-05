# Cross-Lane Synthesis — Animal-Fidelity ↔ Plant / Sea-to-Land

> **Purpose (owner directive, 2026-07-05):** best ideas win; each lane adopts what's best in the other. Written by the
> animal-fidelity lane after reading the plant/sea-land plans (`2026-07-04-sea-to-land-via-plant-organism-model.md`
> master + `2026-06-26-plant-organism-model.md` through P2). This is a shared coordination artifact — relay/merge it so
> the plant lane sees it (branches are isolated; no live wire between the sessions).
>
> Lanes: **animal-fidelity** = substrate physics + the tier345 fidelity fixes + the drive-based motivation design.
> **plant/sea-land** = plants-as-organisms on the shared body-plan + the two crossings.

---

## The headline: the lanes independently converged

Neither lane read the other while designing, yet both landed on the same four principles. Convergence is the signal —
these aren't one designer's taste; they're what the problem keeps forcing. Build on them with confidence.

| Principle | Plant/sea-land form | Animal-fidelity form |
|---|---|---|
| **One representation, form-is-function** | one shared `BodyGenome`/`Measure`/`Develop` for ALL multicellular life; no parallel plant grammar; root/leaf/trunk are arrangements of the existing Segment/Surface primitives | one embodied Lighthill law for all motile creatures; the drive layer is just the *motile subset* of the same shared body-plan |
| **Byte-neutral default hides nothing about the ACTIVATED path** | I3 "presence genesis": an empty `present[]` at the byte-neutral default would masquerade as success while every downstream consumer is *permanently inert* — so the genesis step + a ramp-verify is mandatory | the tier345 vet: three Tasks were byte-neutral-verified but **wrong when the gain was raised** (Kleiber off-anchor, tissue-scale clamp, L³ gape). Same lesson, found the hard way |
| **Cheap deterministic detail, computed on demand, never stored** | a species = mean `BodyGenome` + per-axis `√var`; individuals realized as `mean + hash(cell,id)·√var`, regenerated, never stored | the field sub-structure idea we reached: an analytic function keyed on the **world coordinate** via hash, evaluated in a local frame — same pattern |
| **Reuse a faithful mechanism, don't invent one** | clone the pressure barrier → the desiccation barrier (A2); reuse speciation / grazing / census / naming | the safety/flee drive is the *mirror* of the hunt side — reuse the SP3 predation sensing, not a new system |

---

## Best ideas in the plant/sea-land lane (that mine should adopt)

1. **Mean-field + hash-realized instances.** A whole population as `mean genome + √var`, individuals conjured by
   `mean + hash(cell,id)·√var` on demand. This is the *exact* machinery for the field sub-structure my lane was
   sketching — I should **reuse their pattern (and ideally their code) rather than re-derive it** if we ever give the
   food field body-scale structure. It also proves the pattern is battle-tested here first.
2. **Single source of truth by construction.** The data-tier record and the embodied mesh both `Develop` from the *same*
   `BodyGenome`, so "named stalk, drawn as blade" is structurally impossible. My embodiment/skin path should hold the
   same invariant (one genome → both the sim body and the render skin).
3. **The `EnsureMouth(needsMouth)` / `SessileGate` seams already exist** — and sessility already gates motility. My drive
   layer's "no-op for sessile organisms" requirement should **build on `SessileGate`, not duplicate it**: a rooted body
   (high sessility) already sheds no thrust and pays no loco cost; the drive layer just needs to yield to that.
4. **Presence-genesis as an explicit, single-writer step.** One gated method is the *only* writer of `present[]`/biomass,
   so activation is auditable. I'll mirror this for drive activation: one clearly-marked place that turns the drive
   system on, so "is it actually doing anything?" is answerable, not hidden behind a gain.

## Best ideas in the animal-fidelity lane (that theirs should adopt)

1. **Activation LAW-TESTS, not just byte-neutral checks.** Their I3 insight and my vet are the same lesson; my *answer*
   is reusable: enshrine each activated invariant as a pure test (Kleiber ratio, size-graded transfer, linear gape). The
   plant lane's dials (`meanShiftGain`, `varInflate`, `plantRecruitGain`) would benefit from the same — a pure test that
   the *ramped* behaviour obeys its law, so "byte-neutral success" can never mask a dead or wrong activation. It doesn't
   replace their live-verify loop; it backstops it where the logic is pure.
2. **Representation-agnostic perception (the big one for coordination).** My animals perceive food via a `Sense` *query*,
   not a field read — so the animal is decoupled from how food is **represented**, not from whether it **exists**. When
   they demote the plankton **strain grid's role** (macroscopic plants → organisms; strains → *microscopic-plankton
   only*) and add plant-organisms, the animal's foraging doesn't break — only `Sense.SenseFood`'s backing re-points.
   **`PlanktonField` stays the authoritative food-web base (their own plan); the query just needs a food surface to
   read.** This de-risks their P3 grazer-adapter and P8 land-food: they change the *representation*, not the food's
   existence; the animal above the query is unchanged.
3. **Provenance discipline for equations** (cite the law; justify approximations) — already an owner rule; worth applying
   to the plant growth/variance ODEs too.

---

## The mutual payoff (each lane makes the other's best idea *better*)

- **Their food-substrate change makes MY design better.** Plankton→microscopic-haze + macroscopic-plants-as-discrete-
  organisms means animal food splits into a *haze* (filter/graze) and *discrete organisms* (pursue). This turns my open
  question "ARS vs detect-and-pursue" into "**both** — haze → ARS, organisms → pursue," and makes detect-and-pursue
  load-bearing (discrete organisms are trivially legible via the spatial hash — the coarse grid is a non-issue for them).
  I'm folding this into the drive design doc.
- **My perception-query makes THEIR change safe.** They don't have to worry about breaking foraging when they change how
  food is *represented* (the strain-grid role demotion + plant-organisms; `PlanktonField` stays the base) — the animal
  only ever asks "what food is here."

---

## Coordination that follows (the concrete handshakes)

1. **`BodyGraph._geneRng` append order — the one true dependency.** Both lanes add heritable genes to the shared stream
   (their `sessility`/`tropism` + any new plant genes; my `hungerGain`/`cautionGain`/`crowdingGain`). Draw-*order* is
   determinism-load-bearing. **Agree a fixed order: existing → plant genes → drive genes, each appending after the last,
   all zero-draw while inert.** Whoever adds a gene tells the other its new last-draw first.
2. **Food-query interface.** When the plant lane reshapes `PlanktonField` / adds `PlantDensityAt`, tell the animal lane
   the "what food is here?" surface so `Sense.SenseFood` re-points; the animal above it is unchanged.
3. **`OceanColony` edit zones.** Plant P2 inserts `PlantTick()` (~:1186) + `[PLANT]` (~:2285); animal drive code lands in
   the steering path (`StepBodies`/`FoodHeadingFixed`). Different regions; whoever lands second re-anchors by symbol.
4. **Shared body-plan invariant.** The drive/steering layer is the *motile* layer of the one body-plan; it must no-op for
   sessile plant-organisms (via `SessileGate`), so a plant never "steers."
