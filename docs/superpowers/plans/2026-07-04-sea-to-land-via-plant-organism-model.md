# Sea-to-Land via the Plant-Organism-Model — Master Sequence

**Date:** 2026-07-04 · **Status:** master index over the phase-level plans (no new tasks of its own).

The single ordered roadmap for the sea→land transition **with plants as organisms**. It stitches the plant-organism-model buildout, the coastal field seam, and the two crossings into one dependency-ordered sequence. Task-level detail lives in the referenced plans; this doc owns the *order, dependencies, and gates*.

**Decision it encodes (owner, 2026-07-04):** macroscopic plants — including the sea→land plant foundation — are **organisms** in the plant-organism-model (`PlantSpeciesState` mean-field: one mean `BodyGenome` + per-axis `√var`, instances realized as `mean + hash(cell,id)·√var`). The `PlanktonField` **strain grid is demoted to microscopic plankton only.** The strain-grid plant work is superseded (see the banners on the two source docs). Rationale: *form is function / one representation for all multicellular life.*

**Source plans (task detail):**
- `plans/2026-06-26-plant-organism-model.md` — P0–P8: the plant engine, **P6** carnivorous plants, **P7.5 = the field seam** (task-detailed here, not just design), **P8** plants-on-land. **Canonical plant plan.** Its P2–P8 anchors are re-grounded in → `plans/2026-07-04-plant-plan-P2-P8-regrounding.md`. **P4 redesigned (2026-07-04):** daughters register via a separate `Plantae` Taxonomy instance (see the REDESIGN block in the plant plan's P4 section).
- `plans/2026-07-04-animal-sea-to-land-crossing.md` — **the animal crossing (A1–A8), task-level.** Consumes the field seam (P7.5) + plant P3/P8 for land food.
- `specs/2026-06-25-sea-to-land-transition-design-and-plan.md` — the *design* for Part B (the animal-crossing plan above is the task-level version); Part A (strain plants) superseded entirely.
- `plans/2026-06-22-coastal-transition-phase1-benthic-niche.md` — Task 1 (shelf detection) folded into the field seam; Tasks 2–3 superseded.

**Planning status (2026-07-04):** complete task-level plans now exist for the whole program — the plant plan (P0–P8) + the animal-crossing plan (A1–A8), with the field seam as plant-plan P7.5. Two caveats before execution: **P4's redesign is specified** (daughters register via a `Plantae` Taxonomy instance — see the plant plan's P4 REDESIGN block) but unimplemented like the rest, and all P2–P8 line anchors need the per-phase re-confirm noted in the re-grounding companion. Everything is editor-free to *plan*; *building* needs the live-verify loop.

---

## Where it starts (already landed, byte-neutral / inert)

- **P0** species-mean-field scaffold (`PlantSpeciesState` + seeded registry + boot assert).
- **P0b** `EnsureMouth(needsMouth)` phototroph mouth-skip seam.
- **P1 scaffold** — sessility + tropism genes, heritable, with `SessileGate` (live consumer) + `sessileFromGene`/`TropismAngle` ramp seams. Delivered incidentally by the **SP2 substrate work**; all gated off.

*Measured against code 2026-07-04. Everything below is unbuilt.*

## Critical path (one line)

`P1-ramp → P2 (engine) → {P3, P7} → P8 → animal crossing` — with the **field seam (FS) running in parallel** until it joins at P8.

---

## The sequence

### M1 — Plant organisms come alive  *(critical path; the real first build)*
- **P1-ramp** *(config only)* — flip `sessileFromGene`/`TropismAngle` > 0; confirm sessility is load-bearing (sessile plants hold station / don't pay loco cost) and tropism tilts geometry without breaking determinism.
- **P2 — the engine** — `PlantTick` mean-evolution + `VarStep` variance + **presence genesis** (`PlantRecruitStep` populates `present[]`). *The linchpin: nothing downstream lives until this exists.*
- **Gate:** `[PSPECIES]` shows species recruiting + drifting; byte-neutral at gain 0; economy stable over a multi-minute run.

### M2 — Plants enter the food web and become visible  *(each needs P2; P4/P7 parallelize)*
- **P3 — grazer adapter** — `PlantDensityAt`/`Deplete` + `plantGrazeShare` so animals eat plant *organisms*; plankton stays the base. *Gate:* grazers feed on plant biomass, no boom-bust.
- **P4 — speciation** — `SplitPlantSpecies`/`TopBimodalAxis` → a plant radiation. *Gate:* `[PSPLIT]` fires, species persist.
- **P7 — render** — `PlantScatter` instanced standing geometry (kelp you swim through). *Gate:* renders, GC flat via reused MPB + throttle. *(P5 niche-rows optional here.)*

### FS — The coastal field seam  *(independent of M1/M2; buildable in parallel now)*
- **Shelf detection** — `IsShelf`/`SeabedY`/`WaterDepthAt` (surviving benthic Task 1, retargeted to today's `PlanktonField` — note the `EvalGrowth`/`TickRows` refactor; anchors are stale).
- **Exposure field** — tide-driven `ExposureAt(int)`/`(float,float)` (sea→land spec P2).
- **Land cells hostable** — world infra so organisms/animals can occupy land. *Gate:* sane shelf fraction (~5–25%), intertidal exposure oscillates, deep = 0, byte-neutral.

### M3 — Plants cross to land (P8)  *(Track A meets the seam)*
- **P8** — emerge-adapted plant species colonize land/emergent cells using the exposure field + land geometry. **Needs M1 (P2) + FS.** *Gate:* land greens with real plant organisms only where an emerge-adapted species reaches productive land; no runaway.

### M4 — Animals cross to land (sea→land Part B, A1–A8)  *(needs FS + P8 + P3)*
- **A1** land-trait scaffold (`F_Air`/`F_Desicc`/`F_Limb`, `F_Count` 15→18) → **A2** desiccation/asphyx barrier (cloned from the pressure barrier, new death cause 5) → **A3** land-graze intake (eats the P8 plant organisms via P3, `F_Limb`-gated) → **A4** substrate-aware surface clamps → **A5** near-field land-crawling embodiment → **A6** Baldwin `Src.Shore` assimilation → **A7** margin-scatter jump (the trigger) → **A8** land carrying cap + far land-sensing + telemetry.
- **Gate:** a self-sustaining land animal population emerges *unscripted*, bounded by its own `nicheCapFrac` land share; no `[BIRTHS]` runaway; `carn` flat.

---

## Dependencies & parallelism

```
[landed: P0 · P0b · P1-scaffold]
        |
   P1-ramp ──> P2 ──┬──> P3 ─────────────┐
   (config)  (engine)├──> P4              │
                     ├──> P5 (opt)        │
                     └──> P7              │
                          |               v
[FS: shelf ──> exposure ──> land-hostable]│
                     |                     |
                     └────────┬────────────┘
                              v
                          P8 (plants on land)
                              |
                              v
                   Animal crossing A1..A8  (A3 reads P3+P8; A5 = embodiment)
```

- **P2 is the linchpin** — the one build that unblocks P3/P4/P7/P8. If one thing gets built, it's P2.
- **FS is embarrassingly parallel** — no dependency on the plant engine until P8; good hand-off / interleave candidate.
- **Two consumers meet at the seam:** P8 (plant land) and M4 (animal land) both read the exposure field; the animals' land *food* is the plants P8 puts there.

## Flags to hold

- **Coordination.** P1 and A5 both touch `BodyGraph` / the near-field embodiment — shared with the substrate/embodiment thread. Islandable but not clean; coordinate before editing.
- **Determinism.** Every phase byte-neutral-first, ONE dial at a time, verified live (project rule; the economy is boom-bust-sensitive with no unit tests).
- **Scope, honestly.** Multi-week L program. P2 alone is a substantial build; M4 is its own arc. This is the faithful path, not a slice.
- **Standing gate.** All of it runs on the editor verify loop (`compile → play → read [PSPECIES]/[PLANT]/[LIFE]`), currently fenced off (owner: hands-off the editor while another thread runs).
