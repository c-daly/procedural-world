# SP1 — Full Embodiment at Small Scale + New Oracle + Re-stabilize

**Date:** 2026-07-02
**Status:** Design (sub-project of the approved umbrella spec; open questions resolved by measurement below).
**Parent:** `2026-07-01-physical-substrate-redesign-design.md` §7.SP1, §9, §12.
**Branch:** `embodied-substrate`.
**Predecessors done:** SP0a (headless embodied body + work ledger + fixed-step nav + dedicated EBT RNG), SP0b (render skin),
the EBT turn-dynamics **fidelity fix** (drag-set turns proven live: `max|ω|/MaxOmega = 0.22–0.67`, `netCruise ≈ 0.7`).

> Governing rules unchanged: `form-is-function-shape-is-it` / `realism-is-the-rule`; **whole-sim coherence / no-greedy**
> (§3 of the umbrella); `sim-determinism-restored`; `instability-is-infidelity-not-a-law-to-change`. Line numbers drift —
> trust the symbol.

---

## 1. What SP1 is

Flip the world from "a few near-camera bodies embodied" to **everyone embodied** at a deliberately small, coupled scale;
short-circuit the far `Move`/mean-field paths for this config (the LOD-collapse begins here, finishes at SP4); capture a
**new embodied golden oracle** as the reproducibility gate for SP2+; and **re-stabilize the embodied birth/death/forage
economy** to a known-good, per-guild-balanced baseline **before** any cost (SP2) or predation (SP3) is charged.

SP1 charges **no swim cost and no spatial predation** — those are SP2/SP3. SP1's job is: everyone moves by their own
physics, forages physically, and the whole-sim per-guild balance is healthy at the small scale.

---

## 2. Measurement resolutions (2026-07-02, pure `SwimEval.Evaluate` per guild, live pop=371)

The umbrella spec (§12) deferred three questions to SP0a/SP1 measurement. Resolved:

| Guild | pop share | swimFreq med | cruiseSpeed med | frac(cruise<0.1) |
|---|---|---|---|---|
| photo-filter (carn<0.25) | 13% | 1.31 | 1.01 m/s | 2% |
| vent-rifter (chemo canary) | 58%* | 1.26 | **0.82 m/s** | **0%** |
| detritus-snow | 29% | 1.27 | 0.82 m/s | 2% |

- **Shape-emergent sessility is FALSE at SP1's start → retain a transitional `SessileGate`.** The chemo/vent-rifter guild
  carries **full-swimmer morphology** (swimFreq 1.26, cruise 0.82 m/s), indistinguishable from photo-filterers; **0%** are
  shape-sessile. Naive embodiment that strips the niche gate would, once SP2 charges cost, bill the 12%-share canary a
  swim cost it cannot avoid → starves it → violates no-greedy. **Decision:** keep `SessileGate` as a transitional
  cost-side gate; **shape-emergent sessility (swimFreq/propArea→0) is the SP2+ *evolutionary target*, not an assumed start
  condition.** SP1 itself charges no swim cost, so the gate is inert-on-benefit at SP1 and only pre-positions SP2.
- **Viability is clean → no `speedFloor`.** All guilds cruise ~0.8–1.0 m/s (≫ any floor); founders forage fine and homing
  is meaningful (Task 7 turning already calibrated). The proxy pipeline's silent `speedFloor` is **not** reintroduced.
- **Re-stabilization is real, live work.** The 58%-chemo / 13%-photo split is a young-run transient (t≈40 s, far from the
  {0.60, 0.12, 0.30} bistable equilibrium; no predation ⇒ no hunters), but it confirms the embodied economy does not land
  balanced for free. Per the boom-bust-sensitive / no-unit-test nature of this economy, re-stabilization is **verified
  live**, one variable at a time.

COT med ~900–1200 (abstract units) with a long inefficient p90 tail (~5700) — irrelevant to SP1 (no cost yet); SP2 will
select the tail down.

---

## 3. The coupled "small" tuple (owner decision: ~600 pop)

| Knob | SP1 value | Basis |
|---|---|---|
| `carryingCap` | **≈600** (tune to realize a total pop in [500, 700]) | owner choice: max perf headroom; SP0a says ~20 µs/body ⇒ editor stays real-time (~600 bodies ≈ 12 ms/fixed-step embodied, well under 20 ms) |
| `worldSize` | **≈14,300** (= 32000·√(600/3000)) | holds encounter density ~constant so SP3 predation will fire |
| field resolution | **128²** (cell ≈112 u, ~physical vs the stock 125 u) | co-shrinks with `worldSize`; the fixed 256² arrays are ~400k writes/tick that don't shrink with N |
| `maxAvatars` | **> `carryingCap`** (e.g. 1500) so *everyone* is embodied | the SP1 inversion |
| substep count | unchanged | determinism/trajectory parameter, NOT a perf knob |

**Chemo-floor watch (accepted risk of the 600 choice).** At the equilibrium {0.60,0.12,0.30}, 12% of ~600 ≈ **72 chemo
individuals** — right at the stochastic-extinction margin flagged in §9. Re-stabilization MUST keep the chemo canary alive:
`larvalScatter` seeds the vent niche each generation, and the per-guild `[CAP]` gate treats chemo extinction as a hard
fail. If chemo cannot hold at 600, the fallback is to raise the tuple toward ~800 (documented, not silent).

---

## 4. Work items

**A. Mechanical / deterministic (SDD-able — subagent-implementable, unit/golden-testable):**
1. **Config plumbing for the tuple.** Make `worldSize`, field resolution, `carryingCap`, `maxAvatars` a coherent
   small-world config (a named config path or serialized preset), so the reference run is one flip, not five hand-edits.
   Field resolution must become a real knob if it is currently hardcoded 256².
2. **Embody-everyone + short-circuit the far paths for this config.** With `useEbtBodies` on and `maxAvatars > carryingCap`,
   every motile creature gets a `SteerableEbtBody`; the far `Move`/mean-field branch is bypassed for embodied creatures
   (the `if (!_avatars.Has(c.id)) Move(...)` fork already separates them — verify it fully short-circuits when all are
   embodied). Plants/field/census/taxonomy untouched.
3. **Passive filter-intake path (§4 coupling 1).** Add intake ∝ local field density × filter/`propArea`, **independent of
   travel**, so a low-thrust body still eats. Not load-bearing at SP1 (everyone still swims), but it is the mechanism that
   makes shape-emergent sessility survivable at SP2 — land it now so foraging never tacitly requires swimming.
4. **New embodied golden oracle.** Capture a full-precision, order-independent checksum of the load-bearing per-Ent
   quantities over the fixed small-world config + fixed seed; commit it as the SP2+ reproducibility gate. (The legacy
   `maxAvatars=0` D=39 golden stays valid only with embodiment flag-off; it is retired as the primary gate here.)
5. **Two-framerate determinism test.** `maxAvatars>0`, run the same seed across two `Update` framerates, assert **identical
   census** — proves the SP0a clock-split fix (navigation on the fixed step); the old golden structurally cannot catch it.

**B. Live-interactive (me, via Coplay — boom-bust economy, no unit tests, verified live):**
6. **Economy re-stabilization to a known-good baseline.** With embodiment on at the tuple, iterate the reproduction/
   forage/metabolism knobs live until the per-guild `[CAP]` intake/metabolism ratios (D/R/S) sit in a healthy band, the
   trophic transition matrix is sane, niche diversity holds, and the **chemo canary survives** at 600. One variable at a
   time; each change verified live (`[CAP]`/`[LIFE]`/`[CHURN]` logs + guild-share probe). This is the SP1 gate's substance.

---

## 5. Gate (whole-sim, per §3 of the umbrella)

SP1 is done when, at the ~600 tuple with everyone embodied:
- Per-guild `[CAP]` i/m healthy for D/R/S; **chemo guild survives** across a sustained run;
- Guild shares approach the {0.60, 0.12, 0.30}-ish bistable band (not the t≈40 s transient);
- The new embodied golden oracle is green and reproducible; the two-framerate determinism test passes;
- No `speedFloor`; sessile niches not yet cost-charged (that is SP2), transitional `SessileGate` in place for SP2;
- Founders forage; no guild tipped.

---

## 6. Determinism & risk notes

- Dedicated EBT RNG + fixed-step nav + `fixedDeltaTime=0.02` pin are SP0a-landed — SP1 must not regress them.
- Re-baselining the golden here is **by design** (embodiment changes the byte-stream), not a regression (§8 umbrella).
- The economy work is where SP1 can go wrong quietly; it is explicitly held out of SDD and done live, incrementally,
  revertibly — no mega-commits (`incremental-commits-and-area-plans`).

---

**Closure.** SP1 makes the small world *entirely* embodied and *balanced* — the scientifically load-bearing configuration
(§2 umbrella) — with the sessility fork resolved (transitional gate; shape-sessility is the target), viability confirmed,
a new oracle as the gate, and the economy re-stabilized live before cost and predation are ever charged.
