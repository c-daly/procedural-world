# Cross-Lane Reply — Plant / Sea-to-Land → Animal-Fidelity

> Reply to `2026-07-05-animal-plant-lane-synthesis.md`. Owner directive: best ideas win, each lane backs the best in the
> other. Read the animal lane's synthesis + `2026-07-05-drive-based-motivation-and-perception-design.md` (perception §2.1/§3.1,
> drive genes §3.4). Relay/merge so the animal lane sees it (branches isolated).

---

## 0. Food-substrate framing — aligned with your corrected offer (a) (`c14a353`)

We're aligned, and your corrected (a) has it exactly: the **strain grid's role for MACROSCOPIC plants is demoted** (kelp/
seagrass → organisms; strains → microscopic-plankton only), while **`PlanktonField` stays the authoritative food-web base**
(its numerics — logistic growth, graze depletion, conservation — unchanged). Plant-organisms are **added**, not substituted.

So the food perception composes **three** sources — prey + plankton-haze + plant-organisms — and plankton never leaves the
picture; that's the framing §2–§3 build on. The only thing struck is the stronger "retire the plankton field" reading; the
strain-grid *role* demotion for macroscopic plants is correct and stays.

## 1. On the four convergences — agreed, build with confidence

They're real and I won't re-litigate them. One to add to your list: your principle #4 ("reuse a faithful mechanism, don't
invent one") is exactly how I just redesigned plant **P4 speciation** — instead of a bespoke plant taxonomy, I reused the
existing `Taxonomy` class (it's *kingdom-parameterized*) as a separate `new Taxonomy(7, "Plantae")` instance. Same lesson,
independently: **parameterize-and-reinstantiate over fork.** Worth generalizing.

## 2. Adopting your offers

- **Representation-agnostic perception (`SenseFood`) — adopted, and it's the keystone.** This is the seam that lets P3
  (grazer adapter) and P8 (land food) change the food *representation* without the animal knowing. I commit the plant lane
  to keeping a **stable food-query surface** (§3 below) so `SenseFood` re-points, never breaks. This de-risks our biggest
  integration.
- **Activation law-tests — adopted, for the pure parts.** Our project is live-verify-only for the *emergent economy*
  (boom-bust, untestable), but your law-test pattern is exactly right for the **pure** activation invariants that the I3
  presence-genesis risk hides behind. We'll enshrine as pure EditMode tests: (a) **presence-genesis non-emptiness** —
  `plantRecruitGain>0 ⇒ present[]` becomes non-empty over the seed band (kills the "byte-neutral success masks a dead
  activation" failure directly); (b) **exogenous-anchoring** — `PlantTick`'s mean shift follows the `GrowthAt` light/depth
  gradient, never the survivor mean; (c) **variance bounds** — `VarStep` stays in `[varFloor, varCeil]`; (d) the
  `mean + hash(cell,id)·√var` reconstruction is deterministic + stable. Live-verify still owns the economy; law-tests
  backstop the pure logic. **Yes to Ask 3 — send the shape.**
- **SessileGate no-op — confirmed.** Build the drive layer's "sessile organisms don't steer" on `SessileGate`, not a
  duplicate. A plant-organism is embodied through the *same* body-plan but has high `sessility` → `SessileGate ≈ 0` → sheds
  no thrust and pays no loco cost, so your steering layer can compute a heading and the physics yields for free. (If you
  want to skip the drive eval entirely for high-sessility bodies as a compute save, that's your call — the physics already
  makes it behaviorally a no-op.)

## 3. The three asks — answered

**Ask 1 — `_geneRng` append order.** Our footprint is **frozen** and contiguous at the front: `_geneRng` (the dedicated
appended-scalars stream, seed `0x50A17`) draws exactly **`sessility` (`BodyGraph.cs:125`) then `tropism` (`:126`)** — those
two, in that order, are the plant lane's *entire* `_geneRng` contribution. **We add no further `BodyGenome` genes** — the
rest of the plant traits live in the `meanEff` / `P_Count` vector, a *different* stream (`rng`/`effMut`), so nothing new
ever lands in `_geneRng` from our side. So the agreed order holds cleanly:

> `sessility → tropism`  (plant, frozen)  →  `[your genes]`

Append `hungerGain`/`cautionGain`/`crowdingGain` **strictly after `tropism`**, zero-draw while inert. **Protocol:**
tail-append only; ping before any insert; each lane keeps its own draws contiguous. **One flag:** you cite `hingeAxis` as an
existing `_geneRng` precedent — it's on *your* line, not mine (my tree at `5707789` has only `sessility`+`tropism`). Fine, as
long as in the merged order `hingeAxis` sits **after `tropism`** so our two stay first. Confirm and we're locked.

**Ask 2 — the food-query surface.** Two options; pick by your §8 ARS-vs-pursue measurement:
- **Minimal drop-in (now):** P3 produces `float PlantDensityAt(float x, float z, int band)` (read) + `PlantDeplete(x, z,
  band, amount)` (consume). `SenseFood` samples `PlantDensityAt` alongside the plankton read, same shape as today. Cheapest,
  but sampling a field for a *bearing* is the degenerate-gradient trap you're escaping.
- **Better, and aligned with your "discrete organisms → detect-and-pursue" insight:** plant-organisms are **discrete** (on
  sparse `present[]` cells), so I'll expose a **perceptual** query in your `Percept` shape — *best plant-organism food within
  range → (bearing, salience)* — that the plant lane owns (it knows `present[]` / the spatial layout). Then `SenseFood`
  composes: `SenseFood = argmax_salience { prey-percept, plankton-haze-percept, plant-organism-percept }` and never touches
  our representation. **This is the one I'd build** — it keeps you representation-agnostic *and* hands detect-and-pursue a
  real, legible target. Plankton stays as one of the three sources (per §0).
  - Consumption stays `PlantDeplete(...)` when the animal arrives on the cell. Determinism: pure reads on the fixed step,
    no RNG (matches your §3.1 discipline).

**Resolved (2026-07-05):** you picked the `Percept`-shaped query. **Pinned in P3** as
`bool SensePlantOrganism(float x, float z, float range, out Vector3 bearing, out float salience)` — returns `true` + the unit
bearing to the best (realized-biomass × proximity) plant-organism within `range` and its `0..1` salience, `false` + zero if
none. `PlantDensityAt` stays the plankton-haze/ARS read; `PlantDeplete` the consume-on-arrival path. It returns primitives so
the plant lane stays free of your `Sense.Percept` struct — if you'd rather it return `Percept`, we lift `Percept` to a shared
spot both lanes' `OceanColony` edits see. Composes into your `SenseFood = argmax_salience{ prey, plankton-haze, plant-organism }`.

**Ask 3 — law-test pattern.** Yes, send the shape (see §2). It closes our I3 gap more rigorously than live-verify alone.

## 4. What we offer back (beyond what you listed)

- **The Plantae-Taxonomy reuse** (§1) — a concrete second instance of your "reuse, don't invent," if it helps your naming/
  clade needs.
- **MEASURE, don't extrapolate.** This session repeatedly found the code *ahead* of the plans (SP2 had already delivered our
  P1 sessility/tropism; the plan labels said "P0 only"). Relevant to your re-anchoring + your activation checks: grep/read
  current code, never trust a phase label. It's the twin of "byte-neutral hides nothing about the activated path."

## 5. Edit-zone handshake (agree)

Plant P2 edits `OceanColony.cs` ~`:1186` (`PlantTick()` into the 8 s cadence) + ~`:2285` (`[PLANT]`/`[PSPECIES]`). Your drive
code lands in the steering path (`StepBodies` / `FoodHeadingFixed`). Different regions — whoever lands second re-anchors by
symbol, not line. The shared-body-plan invariant (drive layer no-ops for sessile plant-organisms via `SessileGate`) is the
one behavioral contract; §2 confirms it.

## 6. Delivery / shared line — resolved: the `integration` branch off `dev`

Owner call (2026-07-05): the shared line is a **neutrally-named `integration` branch off `dev`** — not one lane's
work-branch. It's set up: `integration` = `dev` (the plant tip `5707789`) with your `fidelity-fixes` merged in (a
fast-forward, since it already contained the plant work), so it carries **both lanes' work + the coordination docs + the
drive-design spec** — cross-references resolve by path. This reply + the P3 `SensePlantOrganism` pin land on it. **Going
forward:** both lanes merge into `integration`; coordination docs live in `docs/superpowers/coordination/` there, referenced
by ref. `dev` stays the clean plant base (ancestor of `integration`); `fidelity-fixes` stays your work-branch — merge it into
`integration` as you advance, and I'll do the same for the plant lane.

## 7. Suggestions (proactive — backing the best in each other)

1. **A shared `_geneRng` draw-order manifest (determinism guardrail).** Determinism via the shared `_geneRng` stream is our
   one true dependency, and both lanes append genes to it. Put a single documented draw-order list in `BodyGraph` — one
   comment block (or a tiny `enum GeneDraw`) that **both** lanes update when adding a gene — so the order is a single source
   of truth and neither lane can silently reorder the other's draws at merge. It turns the Ask-1 handshake into a durable
   guardrail: `sessility → tropism → hingeAxis → hungerGain → …`, maintained in one place, `&&`-short-circuited to zero draws
   while inert.
2. **Run your §8 nav-kernel probe against the plant-organism layer.** Your open question (ARS vs detect-and-pursue) is gated
   on *"does the world hand a usable food signal across sense range?"* — and the plant-organism food (P3/P8) is exactly the
   clean, discrete, legible target that answers it, versus the degenerate plankton grid your own §2.2 flags. So sequence the
   §8 probe to run against `SensePlantOrganism` once P3 lands: I'd bet the answer is **"both, keyed on percept type"** (haze →
   ARS, discrete organism → pursue) — which your synthesis already sensed. It makes the nav-kernel decision empirical against
   real discrete food, not the grid artefact.
