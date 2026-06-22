# Analytics Screen + HUD Cleanup — Design (DEFERRED until after organism-model-v2)

**Status:** brainstorming PAUSED by user request — *implement only after the organism-model-v2 work lands*, so the analytics can chart v2 data (plants, mouths, bulk) from the start. Decisions captured below; finalize remaining open items + write the plan when we return to it.

## Decisions made

1. **Split principle:** the live in-sim HUD shows *spatial / now* info (glanceable while moving); a separate analytics screen shows *temporal / aggregate* history (sit-and-study).
2. **Live HUD (F2) — orientation only.** Keep: global bar (creatures, day, temp, fps); where-you-are (depth, biome, weather, current, nearby vents/colonies); live guild counts (drifters/rifters/snow-eaters). **Move everything time-series / evolutionary OFF the HUD.**
3. **Analytics screen — F3, full-screen, LIVE.** Separate key (F3) opens a full-screen analytics view; the sim keeps running so graphs update in real time. F2 remains the orientation HUD. F3 again returns to the sim.

## Intended content (from the user; confirm/refine when we build it)

Grouped into tabbed sections on the analytics screen:
- **Population & vital rates:** total + per-guild over time; **births/deaths per interval**; death-cause breakdown (starvation / pressure / predation).
- **Evolution / capability-over-time:** trait-average trends — the eff vector (jaws, detox, pressure, senses incl. smell/lateral/electro/baro, photo/chemo/detritus), plus mass, **mouth, bulk**, speed; **carnivory** mean/max. This is the "capability improvements over time" the user asked for.
- **Life history:** **lifespans** (running average + histogram).
- **Radiation:** species/genus count over time + current census (animals, and **plants** once v2 Phase B lands).
- **Economy:** plankton density, snow, vent biomass over time (+ per-band plant productivity post-v2).

## Instrumentation needed (new tracking — note for the plan)

- **Lifespans:** add `Ent.bornTime` (set at `Add`); on each death path record `age = now - bornTime` into a running average + histogram.
- **Capability-over-time:** a metrics recorder that snapshots trait averages (the single manual aggregation pass — reuse the one introduced in the perf cleanup) into ring buffers on the existing sample timer.
- **Vital rates:** `bornSince`/`diedSince`/`predDiedSince`/`crushDiedSince` already exist — feed them into per-interval rate series.
- Keep it cheap: sample on the existing ~0.5s timer, fixed-size ring buffers (the current `Dashboard.Series` pattern), no per-frame work.

## Open items for when we resume

- Exact tab set + per-tab layout (how many graphs per screen).
- History depth / sample cadence (fixed window like today's 240 samples, or longer / zoomable).
- Whether the analytics screen is a new file (e.g. `AnalyticsScreen.cs`) vs an expansion of `Dashboard.cs` (likely a new file; `Dashboard` shrinks to the orientation HUD).
- Plant-specific panels (depends on v2 Phase B/C data being in place).
