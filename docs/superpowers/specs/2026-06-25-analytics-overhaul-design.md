# Analytics + Live-Tuning Overhaul — Design

**Status:** design for owner approval (2026-06-25). Source: inventory/audit workflow `wyt4jq4f2` (full data catalog, dials catalog, UI audit).
**Decided up front:** platform = **in-game F3 (IMGUI) overhaul, in place**; controls = **all dials, grouped + flagged**.

## Goals
1. **Legible** — charts you can actually read (scales, axes, legends, no fuzzy tangles).
2. **Complete** — every metric the sim tracks is surfaced; nothing buried.
3. **Interactive** — all ~115 dials adjustable live, grouped by system, dangerous ones flagged.
4. **Performant** — opt-in cost (paid only when F3 is open), **zero per-frame GC**, verified.

## Root cause of "half the graphs are illegible" (`Graph.cs`)
1. **`vmax` only ratchets up, never decays** (`Graph.cs:16`) — one transient spike (a birth burst, a founder trait spike) permanently squashes the whole series flat against the floor. This single bug degrades POPULATION, TRAITS and PLANTS at once. **Highest-leverage fix in the project.**
2. **No Y-axis, ticks, gridlines, or numeric scale** — you can't read a value without hovering.
3. **No in-chart legend** — series identity lives only in coloured title words.
4. **Hover formats `F0`** — every 0..1 series (carnivory, senses, plant traits) reads "0" or "1".
5. **4–6 overlapping 1px lines** (deaths-by-cause, dark-senses, plant traits) — indistinguishable.
6. **Space-padded text tables** (MOBILITY) — columns break at any non-default font size.

## Pillar 1 — Legibility
**`Graph.cs` (fixes all line charts at once):**
- Replace the up-only `vmax` ratchet with a **decaying/windowed (percentile) vmax**, plus a **per-series fixed-scale option** (0..1 traits pin to vmax=1 so they fill the cell instead of squashing).
- Draw **axis ticks + 3–4 gridlines + min/mid/max numeric labels** as OnGUI overlays on top of the (locked-in, Point-filtered) texture — generalize the lifespan histogram, the one chart that already has labels.
- Add an **in-chart legend** (colour swatch + label per series).
- **Adaptive hover** formatting: `F2` for sub-1 series, `F0` for counts.
- **Non-obscuring tooltips/readouts** (a reusable placement helper used everywhere): offset every hover bubble/tip away from the cursor and **flip it to the opposite side near a screen/panel edge** so it never covers the point, creature, or data being inspected, and never runs off-screen. Applies to the chart-hover bubble, the RADIATION `DetailTip`, and the Alt-inspect panel (today the inspect panel offsets but doesn't reliably flip; the chart bubble can sit on top of the value it's reporting). Keep tips compact; consider a slight transparency so the chart line/creature reads through.
- **Compositions → stacked-area** (deaths-by-cause incl. lysis, diet mix — they're parts-of-a-whole); **tangles → small-multiples or per-series toggles** (reuse the MORPHOLOGY toggle).
- Raise source vertical resolution so detail survives the stretch on tall cells.

**Shell/layout:** clickable tab buttons (today tabs are keyboard-only); **GUILayout/Rect tables everywhere — ban space-padding**; OUTLIERS/Hall-of-Fame bumped off the smallest font (`tiny`→`small`), given scroll + inter-group spacing + a visible "→fly" button.

## Pillar 2 — Live controls ("play with it and adjust it")
A **TUNE tab + slide-out right rail** exposing **all ~115 dials**, `[Header]`-grouped (Population, Energy economy, Carrying capacity, Drifters/plankton, Marine snow, Predation, Pressure/crush, Senses, Density/buoyancy, Rifters/vents, Form, Virus, Near-field/perf, **+ a PLANTS group that exposes `PlanktonField`** — it's not a MonoBehaviour, so it has *no* inspector surface today, the single biggest control gap). Plus **per-tab co-located** key dials (the ones driving each tab's charts sit on that tab).

**Live-edit safety (the economy is boom-bust-sensitive, no tests):**
- Apply edits at the **0.5s epoch edge, debounced** — never per-OnGUI-frame.
- **BOOM-BUST dials** (reproEnergy, metabolicRate, grazeRate, predGain, predLethality, predConserve, predKillBoost, densityBrake→0, larvalScatter, virulenceA-enable, senesceRate-enable, baseGrowth, …) get small step sizes / change-velocity clamp / confirm-to-apply.
- **STABILIZING dials** (planktonRefuge, seedRate, carryingCap, densityBrake→1, predHalf, carnUpkeep, nicheRecoveryFloor, speedFloor, avDensHalf, avDecay, sizeDefense, mortality) surfaced prominently as "safety" sliders, **paired in the UI with the aggressive dial they damp**.
- **Feature-toggle section** for the default-0 byte-neutral experimental dials (larvalScatter, kBlend, predConserve, snowLagBlend, senesceRate, swimGain+Form, formSelectionStrength, virulenceA, chemGain, heteroGain, assimRate) — 0-origin marker + ramp affordance.
- **Trap handling** (these silently no-op or apply late today):
  - **SEED / restart-only** (sites, *PerSite, seed, plantBands, field-geometry): read-only with a "restart to apply" badge + a **Reseed** button.
  - **WIRED no-op** (planktonGrowth→expose `PlanktonField.baseGrowth`; matCap/matGrowth→expose `VentMat`; lightK/photicDepth/fieldDepth/bands/chemFloor/chemMaxFrac→need a **Rebuild Field** button): expose the real target or rebuild.
  - **STATIC naming** (binHysteresis, binMargin*): "restart to apply to naming."
  - **PHASE-IN** (driftSpeed/riftSpeed/effBenefit/swimGain+Form/agilK/massAgilK): label "phases in over ~1 generation" so a working slider doesn't look broken.
  - **GATED**: grey/disable a block unless its gate>0 (whole Virus block unless virulenceA>0; predKillBoost unless predConserve>0; swim sub-dials unless swimGain>0; etc.).

## Pillar 3 — Complete the data ("know ALL the data")
- **Decouple the rich 0.5s scan from F3 being open** — today avgEff + per-guild MorphAgg + 0.5s deltas only sample while F3 is visible, so there's no history when you open it. Sample to ring buffers always.
- **Add the missing time-series** (all tracked, none trended today): **virus** (infection prevalence, avgLoad, lysis/sec, per-strain), **speciation/churn** (species count, speciation rate, extinctions, bin occupancy), **trophic-mobility** (diet-mix stacked-area, guild purity, off-diagonal transitions, switch%), **CapRatios drift** (with a 1.0 reference line), **per-guild lifespan**, **birth composition** (by guild / by mutation).
- **New tabs:** VIRUS, SPECIATION (SPATIAL heatmaps — nichePop / per-cell maps — a stretch).
- **LOG:** tag-filter chips ([LIFE]/[VIRUS]/[BIRTHS]/[SPECIES]/…), search, colour-by-category.
- **MORPHOLOGY:** add the unsurfaced axes (Fineness/PropArea/Asymmetry/SwimProxy) + variance/spread; fix the lo/hi bar register (drive bar-y from the same per-row math as the text); per-axis scale so mouth(0..1) isn't squashed under mass/bulk(0..3); extend the per-guild toggle to TRAITS/PLANTS.

## Perf budget (a checked requirement, not a hope)
- **Opt-in:** F3 `OnGUI` early-returns when closed → **zero cost while exploring**. The sim (`FixedUpdate`) stays the dominant cost; the screen is only paid while you're looking at it.
- **Zero per-frame GC:** cache all `GUIContent`/strings, rebuild only on the epoch sample — this *kills* the current per-frame `GetMeshInfo`/`GetDimensions` allocations and likely makes the new screen **cheaper than today's**.
- **Sampled updates:** charts re-render to texture only on a new sample; data reads stay on existing timers; never recompute per frame.
- **Visible-tab-only:** never lay out hidden tabs/panels.
- **Controls are free** (a field write).
- **Verify** with `get_worst_gc_frames` / `get_worst_cpu_frames` before/after each phase (not the fps HUD); target ≤ current open-screen cost.

## Phasing (each phase independently shippable + perf-verified)
- **Phase 1 — Legibility:** `Graph.cs` (vmax decay + fixed scales + axis/legend overlays + adaptive hover + stacked-area/small-multiples), clickable tabs, GUILayout tables, OUTLIERS font/scroll. *Biggest immediate win, touches existing tabs.*
- **Phase 2 — Live controls:** TUNE rail + per-tab dials + safety/traps + expose `PlanktonField`. *Delivers "adjust it."*
- **Phase 3 — Complete data:** decouple the scan, add the missing series + VIRUS/SPECIATION tabs, LOG filters, MORPHOLOGY axes/spread. *Delivers "all the data."*

## Preserve (already-good surfaces — don't rebuild)
RADIATION (virtualized lists + rich DetailTip), LOG (virtualized firehose), the lifespan **histogram** (the axis-label template to generalize), the ECONOMY derived-ratio **K-story** text (add sliders beside it), the MORPHOLOGY **per-guild toggle** (the one good interactive pattern — extend it), the density chart's **neutral-buoyancy reference line** (generalize to a reusable horizontal-reference-line helper, e.g. for CapRatios=1.0).

## Resolved decisions (owner, 2026-06-25)
- **Phasing:** **Legibility → Controls → Data** (build order; each phase ships + perf-verifies independently).
- **TUNE placement:** a **dedicated TUNE tab** — a full screen of `[Header]`-grouped sliders with the safety pairings + flags.
- **SPATIAL heatmaps:** **included**, as part of the Phase 3 data-completeness work (per-cell maps of crowding / virus load / niche population).

## Global constraints
In-game IMGUI; Render Forward-only; no git attribution trailers; boom-bust-sensitive economy (debounced/clamped live edits); verify live (no unit tests) via `get_worst_gc/cpu_frames` + the in-sim logs.
