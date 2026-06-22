# Near-Field Opportunistic Hunting + Embodied Movement Economy — Design

**Status:** design, approved 2026-06-22 (pending spec review)
**Builds on:** the LOD ocean ecology + trait architecture ([[planet-simulation-direction]]), the sun-plankton + marine-snow economy (`2026-06-22-sun-plankton-marine-snow.md`), and organism-model-v2 (`2026-06-22-organism-model-v2-design.md`). Realises the *kill-visibility* thread from the visual-legibility research and makes physical swimming matter for the first time.

## Goal

Replace abstract, invisible predation with **embodied, opportunistic hunting in the near field**: a hunter follows the food gradient, its senses pick out a specific prey, it physically pursues, and a quick predator/prey matchup decides the outcome — a real **A-kills-B at a place and a moment**. This simultaneously:

1. **Makes kills legible** — a real killer/victim pair with a position, so we can put an effect on it (the visual-research "kill-visibility" ask).
2. **Makes movement matter** — today physical swimming is *decoupled* from survival (animation only; survival speed is the abstract `F_Loco` scalar baked at birth, `OceanColony.cs:160`). The chase makes real gait/body physics decide who eats and who escapes — survival-mediated selection on locomotion, *without* the synthetic measured-speed→survival-speed mapping that collapsed the colony before (commit `93a4144`, since decoupled).
3. **Puts a real calorie cost on activity and tissue** — movement currently costs nothing; metabolism is charged every tick regardless of behaviour (`:460`). An effort-based cost makes hunting genuinely opportunistic and makes extra parts/size pay their way (the "big can't be *free*" requirement).

This is **not** about the other two visual threads (organic creature shading, ocean field legibility); those remain separate, deferred work.

## What exists today (grounded)

- **Predation is a field, not an encounter.** `FarTick` builds a per-cell `predPressure` layer (Σ `carnivory·acuity`, `:390-401`), carnivores draw meat from their cell (`HUNT`, `:450-458`), and each creature rolls a death `risk` against the cell's pressure vs its own defence (`:484-496`). The victim is silently removed (`:495`); there is **no killer→victim pair**. The only player-facing signal is aggregated text every 4 s in the EVENTS feed (`:672-691`).
- **Near field is embodied, far field is data.** Within `nearRadius` (110 m, `:82`) up to `maxAvatars` (150, `:83`) creatures get a real articulated `Swimmer` body that self-propels by evolved gait physics and is steered each frame by `desiredHeading = FoodHeading(e)` (`:205`, `SwimmerBuilder.cs:22/48`). Everyone else is a pure `Ent` data record (`:63`). Avatars are destroyed the instant they leave the radius or die (`:209-219`).
- **Movement is energetically free and physically inert for survival.** Far-field speed `c.speed` is a fixed function of `F_Loco` set at birth (`:160`); the vestigial `speedSeed` parameter (`:153`, passed at `:630/631/635`) is ignored — a ghost of the removed swim-eval. Metabolism (`:460-465`) scales with `mass`, trait `invest`, pressure, and carnivory upkeep, but **not with activity**.
- **Lineages already exist.** `Census()` groups the live population into Linnaean species by `Narrative.Name(eff, carnivory)` (`:769-800`) — the natural unit for per-lineage statistics.

---

## A. The continuous LOD estimate (individuals; sampled off-screen, physics on-screen)

Every creature is and stays an **individual**: its own `genome`, `eff` vector, energy, position, and lineage (`:63`). Nothing here changes that. Genome-derived attributes (`mass`, `eff`, `bulk`, `mouth`, `density`) are still computed exactly and cheaply from the individual's own genome at birth — they are *known*, never sampled.

The only attribute that is expensive to know is **realized swim performance** (`perf`) — top cruise speed + agility — because it emerges from rigid-body gait physics we run only for the ≤150 near-field bodies. For everyone else we carry a cheap, honest estimate:

- **`Ent.perf`** — a stored scalar, the creature's working performance value at all times.
- **At birth:** sampled from its **lineage's** performance distribution (mean + σ, measured from near-field bodies of that lineage). A brand-new mutant with no measured kin samples from its parent's distribution until it has been seen.
- **Off-screen:** held (coasts on the prior).
- **On crossing far→near:** the stored value is **kept** (no discard, no snap) and then **drifts toward the smoothed realized physics** while in view: `perf = lerp(perf, observedPerf, driftRate·dt)`. A brief flyby nudges it; a long look converges it.
- **On crossing near→far:** carries the drifted value out, and contributes it to the lineage distribution (running mean/σ update).

This collapses "far model" and "near model" into **one continuous per-individual estimate** that is corrected faster when observable and coasts on its prior otherwise. Because the estimate and the truth are both draws from the same con-specific distribution, the error is bounded by **within-lineage spread** (≈ one σ) — never enough to make a slow lineage read as a fast one — and it self-erases on observation. Per-lineage sampling (not a global pool) is what keeps each σ tight and the bound meaningful; bimodal cases are already cleaved into separate genera by `Narrative.Name`.

**Heritability stays clean automatically:** offspring inherit the **genome** (and `eff`), not the parent's sampled `perf`, and draw their own sample. So `perf` is realistic, *non-heritable* variation that cannot drive bad selection. Real gait selection rides on the heritable genome through the near-field physics whenever an individual is actually tested.

**`F_Loco` is repurposed (design decision).** Today `F_Loco` is a free direct speed multiplier (`:160`). It becomes a **muscle/thrust investment** that scales the gait's propulsive force in the near-field physics (`Swimmer.Step` spring/force) and the far-field `perf`/effort accordingly — so it remains a heritable, upkeep-costed trait, but expressed *through* the body instead of as a free scalar. The direct `F_Loco→c.speed` link at `:160` is removed; far-field movement speed reads `perf`.

---

## B. Near-field hunting FSM

Per near-field carnivore avatar (eligible when `carnivory ≥ huntThreshold`), a small state machine, evaluated in `Update` alongside avatar bookkeeping:

**SEEK → LOCK → PURSUE → STRIKE → (KILL | GIVE UP)**

- **SEEK** — climb the prey gradient exactly as now (`FoodHeading` hunt mode, `:519-538`).
- **LOCK** — scan near-field avatars within `detectRange` (Perception-scaled, like the existing `35 + 60·Perception` probe) and lock the **nearest prey whose matchup is worth it** (`advantage ≥ worthThreshold`). Self excluded; large/armored prey self-exclude by scoring low. This is the *opportunistic* screen — it commits only to winnable, close targets.
- **PURSUE** — set `hunter.desiredHeading = interceptHeading(prey)`. The prey, **if its own senses detect the hunter** within `fleeRange` (its `Perception`), sets `prey.desiredHeading = fleeHeading(hunter)`. Both bodies then move by **their own gait physics** — *catch is emergent*: a sleek, well-tuned hunter runs prey down; a clumsy one loses it; a keen-sensed prey flees early and may escape a faster-but-late hunter.
- **STRIKE** — when `dist < strikeRange`, roll a **probabilistic bite**:
  - `acuity   = carnivory·(0.4 + Perception(hunter) + electroKill·hunter.eff[F_Electro])`  *(reuses `:399/:453`)*
  - `preyDef  = 1 + sizeDefense·prey.bulk`  *(reuses `:492`)*
  - `evasion  = 1 + lateralEvade·prey.eff[F_Lateral]`  *(reuses `:494`)*
  - `sizeAdv  = hunter.mass / (hunter.mass + prey.mass)`  *(relative size; big prey is hard)*
  - `advantage = acuity · sizeAdv / (preyDef · evasion)`
  - `pKill = saturate(strikeK · advantage)` → roll. **Hit → KILL.** Miss → brief `strikeCooldown` + the prey gets an escape burst; resume PURSUE.
- **GIVE UP** — prey stays beyond sense range for `loseT` seconds → drop the lock, return to SEEK.

**On a KILL:**
- Predator: `energy += predGain · mealFactor(prey.mass)` (a real meal bolus), clamped to the predator's reserve cap (§C).
- Prey: removed from `pop` (`predDiedSince++`), `SinkCorpse(prey, eaten)` (`:546`), and **its avatar plays a death throe** — re-enable gravity on its part rigidbodies (`SwimmerBuilder.cs:102` sets `useGravity=false`; flip it), stop steering, let it tumble/sink, fade, then despawn — instead of the instant cull at `:209-219`.
- A `DeathEvent {pos, cause=Predation, killerId, victimName}` is emitted (§E).

**Far field stays abstract but consistent.** Off-screen creatures keep the cheap per-cell model, but the catch term now reads `perf`: an abstract pursuit resolves catch from relative `perf` (predator vs prey), then the *same* probabilistic bite formula resolves the kill. So near (embodied) and far (abstract) predation share one matchup; movement matters in both because both consult `perf`, and `perf` tracks the real physics.

**Avatars exempt from the field roll.** Near-field avatars are skipped in the per-cell `predPressure` roll (`:484`) and the cell `HUNT` gain (`:450`) — the `avatars.ContainsKey(c.id)` guard already used at `:407` is the switch — so within view, creatures eat and die only by real encounters.

---

## C. The calorie ledger (consumed vs used)

Energy units stay abstract; we tune **ratios** to be biologically plausible. Per-tick balance per creature:

```
dE = intakeGross · assim(trophy)                       // IN: not everything eaten is absorbed
   − ( basal                                            // OUT: maintenance
     + locomotion                                       //      activity (NEW)
     + tissueUpkeep                                      //      owning organs/weapons
     ) · pressTax · dt
store cap = reservePerMass · mass                        // reserves scale with size
surplus over reproEnergy → reproduction
```

- **Assimilation efficiency** — `assim` is higher for carnivory (meat is dense, digestible) than herbivory/detritivory (lossy). Makes the current rate constants explicit and asymmetric; the ~10% trophic pyramid emerges from this plus the costs below (the goal `carnUpkeep`/`predGain` already chase).
- **Basal maintenance** — `metabolicRate · mass^kleiberP`, `kleiberP ≈ 0.75` (Kleiber). Big animals are cheaper *per kg* — **size itself is not penalised** (the owner is fine with big animals). Replaces the current linear `metabolicRate · mass` (`:465`).
- **Locomotion (NEW — the "not free" enforcer)** — `locoCost · effort`. Cost of transport is U-shaped: cheap at cruise, dear in burst/acceleration.
  - **Near field:** `effort` derived from real physics — propulsive work, ≈ `Σ thrust·speed` (from the `Swimmer` drag/force terms) or `speed²·dragArea`.
  - **Far field:** `effort ≈ perf · distanceStepped` (mass-aware), so the abstract tier stays consistent.
- **Tissue/trait upkeep** — keep the existing `effUpkeep · invest` and `carnCost = 1 + carnUpkeep·carnivory` (`:464`): the standing cost of *owning* capabilities, distinct from *using* them.
- **Reserves scale with mass** — replace the flat `energyCap = 16` (`:23`) with `reservePerMass · mass`, so a big animal banks more and fasts longer. This is the buffer that makes a big intermittent meal viable (otherwise a kill bolus overflows the flat cap and the pyramid won't form).

**Why "big" is fine but "free" isn't.** Big isn't penalised in maintenance (Kleiber). But every part is paid for twice on the *cost* side: more tissue → more `mass^0.75` upkeep, and more mass + drag → more `effort` per stroke, *especially in the burst/maneuver of a chase* (physics: `F=ma`, more drag). A part survives only if it earns back its maintenance + its share of every future stroke — as a mouth, a thrust surface, or defensive bulk. The near-field physics enforces this for free (a bloated body accelerates worse → loses chases → gets caught), and the effort cost charges the calories. Efficient, purposeful big cruisers thrive; clumsy bloaters starve paying for themselves.

---

## D. Kill-visibility FX (the payoff)

Because predation is now a real A→B at a point:

- **DeathEvent stream** — a ring buffer of `{t, pos, cause∈{Starve,Pressure,Predation}, mass, killerId, victimName}`, pushed at all death sites (`:468` starve, `:481` pressure, the new KILL site). Cheap; also unblocks the deferred analytics screen's death-cause/lifespan asks (`Ent.bornTime` added at `Add` for lifespans).
- **Near-field FX** (pooled, only for events within `nearRadius`): predation = red strike flash + puff toward the killer; pressure = implode/crunch pop; starvation = slow sink + fade + extra snow motes. Reuse the existing haze sprite material; cap the pool.
- **Death throe** — the killed/perished avatar tumbles and sinks (gravity on) and fades before despawn, instead of vanishing.
- **Feed line** — replace aggregate counts with real events: "*Pelagovenator vorax* took a *Pelagodon*" (killer/victim from the event).
- **Movement metric** — record avg realized near-field `perf` by generation/lineage so the *boon for movement* is observable (and feeds the analytics screen).

All FX shaders/materials must be authored for **URP Forward** (`PC_RPAsset`) — invisible under Forward+ ([[render-pipeline-forward-only]]).

---

## Files touched (and seams)

- `Assets/.../Life/OceanColony.cs` — new near-field hunt FSM + state per engaged avatar; `desiredHeading` override at `:205`; exempt avatars from `predPressure`/`HUNT` (`:450`,`:484`); avatar lifecycle gains a death-throe phase (`:209-219`); `Ent.perf` + `Ent.bornTime`; sample-at-birth + far/near drift; far-field `Move` reads `perf` not `F_Loco` (`:160`,`:564-586`); calorie ledger rewrite (`:460-465`); reserve cap replaces `energyCap`; `DeathEvent` stream + emit at all death sites; remove vestigial `speedSeed` (`:153`); per-lineage perf distributions keyed off `Census()` names (`:769-800`).
- `Assets/.../Life/SwimmerBuilder.cs` — `Swimmer` gains: intercept/flee steering already via `desiredHeading`; a short strike **lunge**; a **throe mode** (gravity on, steering off); `F_Loco` scales propulsive force; expose realized speed for the `perf` observer.
- `Assets/.../Life/BodyGraph.cs` — (likely no structural change; `Bulk`/`mass`/`eff` reused).
- `Assets/.../Life/Narrative.cs` — feed line wording for kills (killer/victim).
- `Assets/.../Dashboard.cs` — EVENTS feed reads `DeathEvent`s; optional movement-metric readout.
- New small FX system (pooled particles + throe driver) — own file, Forward-tagged material.

## Phasing (each verified in-sim via the Coplay MCP)

- **Phase 1 — Embodied hunt + kill FX.** The FSM (SEEK→LOCK→PURSUE→STRIKE), physics catch, probabilistic bite, death throe + FX + DeathEvent feed; near-field avatars exempt from the field roll. *Verify:* you can watch a hunter chase, strike, and kill a specific prey near the player; the feed names killer/victim; far-field unchanged. **Highest-value slice; ship first.**
- **Phase 2 — Calorie ledger.** Assimilation, Kleiber basal, effort-based locomotion (near physics / far distance), mass-scaled reserves, meal bolus. *Verify:* a trophic pyramid holds; chasing is costly (failed chases hurt); bloated bodies fare worse; no boom-bust (tune `metabolicRate`/feeding/`locoCost` as soft dials).
- **Phase 3 — `perf` estimate + drift.** `Ent.perf`, sample-at-birth from lineage distribution, drift to physics on-screen, carry off-screen, recalibrate distribution; far-field movement + far-field predation read `perf`; `F_Loco` repurposed to thrust. *Verify:* no pop at the LOD boundary; movement metric trends upward over generations; lineage distributions sharpen where the player dwells.

## Verification

No unit-test harness exists (consistent with all prior Life work). Each phase is verified at runtime: `check_compile_errors` → `play_game` → read `[LIFE]`/`[NAME]` logs + the F2 panel → screenshot the player camera (render `Camera.main` to a RenderTexture; OnGUI overlays won't appear) → tune dials. Watch: coexistence (no extinction), a real pyramid, visible kills near the player, fps at the avatar cap, and the movement metric.

## Risks / open questions

- **Economy retune is the main risk.** The ledger changes an economy deliberately tuned against boom-bust (the sun-plankton economy, `2026-06-22-sun-plankton-marine-snow.md`). All new magnitudes (`locoCost`, `assim`, `kleiberP`, `reservePerMass`, `strikeK`, `huntThreshold`, `worthThreshold`, `driftRate`) are inspector dials; tune live, don't rearchitect.
- **Near-field carnivore feeding stability (resolved default).** Pure-kill feeding can starve near-field hunters in a prey gap. *Default: keep a small cell-`HUNT` scavenging trickle for near-field carnivores plus the big kill bolus.* Revisit only if it reads unrealistically generous.
- **Player-located selection.** Embodied movement selection acts only on the ≤150 bodies near the player and propagates via reproduction/death + the `perf` distributions. It's a real but player-biased signal — strongest where the player spends time. Accepted.
- **`F_Loco` repurpose.** Reworking `F_Loco` from a speed scalar to a thrust multiplier changes a tuned trait; verify lineages still invest in it once it pays through the physics, not for free.
- **Coordinate with the in-flight banded-`PlanktonField` refactor** — another agent is mid-implementing v2 Phase B; anything reading plankton (e.g. prey/food fields) must target the new banded API.

## Decisions made (this brainstorm)

- Encounter shape: **active pursuit with escape** (lock, flee, intercept, give up) — not opportunistic-strike-only.
- Catch: **real physics** (evolved gait/body decides who closes the gap); bite: **trait matchup**, **probabilistic** (`pKill` from advantage).
- Activity **costs energy** (effort-based) — movement is no longer free; opportunism emerges from cost, not a separate stamina system.
- Big animals are fine; **size/parts must not be free** — cost via Kleiber basal + effort locomotion; **mass-scaled reserves**.
- **Individuals are the unit; genome is the heritable truth.** Far-field performance is a **per-lineage sample**; on far→near it is **used as stored, then drifts to physics**, carried back out — one continuous estimate, bounded error (~1σ), self-correcting on observation; selection stays **survival-mediated** (no measured-speed→survival mapping).

## Global constraints

- **NO git attribution trailers** on any commit (user CLAUDE.md). No `Co-Authored-By`, no "Generated with Claude Code".
- Render pipeline **Forward-only** ([[render-pipeline-forward-only]]); any FX shader authored for `UniversalPipeline` Forward; any capture `CopyFrom Camera.main`.
- `OceanColony` public fields are **serialized in the scene** — changing a code default for an existing public field is inert; set new visual/economy dials via inspector/`set_property` + save.
- **LOD invariant:** data tier abstract, physics near-field only. The hunt FSM and physics catch live strictly in the near field; the far field stays the cheap abstract model (now consulting `perf`).
- **`F_Count` / eff-vector enumerations are load-bearing** — if any index work is needed, update every hand-written enumeration together (`invest` sums, `invAvg`, inspector, `Narrative`, `Dashboard` guards).
