# Analytics Plot Builder — Design Spec

**Date:** 2026-07-03
**Branch:** `embodied-substrate`
**Status:** Approved design, ready for implementation plan

## Problem

The F3 analytics panel (`AnalyticsScreen.cs`) is organized around the three
*founding tribes* (drifters / rifters / snow-eaters). That framing is now
misleading: trophic mobility has decoupled the genetic **tribe** you were born
into from the **realized diet** you actually eat and the **niche** you occupy
(see the `guild-overloads-trait-diet-niche` finding). The panel's guild tabs
bake in the founder framing the simulation has outgrown, and there is no way to
plot an arbitrary quantity — every view is a fixed, hand-built tab.

The owner wants the panel to be **genuinely useful for research**: the ability
to *build custom plots from a menu of data*, arranged as a **dashboard of
plots**, so the panel becomes a general instrument rather than a fixed set of
tribe views.

## Goals

- A **builder-first** panel: the primary surface is a user-assembled dashboard
  of small charts, each composed from series the user picks from a menu.
- Three plot types: **time-series lines**, **distributions (histograms)**, and
  **scatter (X vs Y)**.
- A **data menu** (registry) of plottable series that is trivially extensible —
  adding a new plottable thing is a one-line registration.
- Reframe away from founding tribes toward **realized niche / diet / species**;
  retire the tribe-centric tabs, keep a small set of curated essentials.
- **Persist** user-built dashboards across sessions, in a user file — never in
  the scene.
- **Zero impact on determinism**: this is UI state, read and written outside
  the fixed-step tick; the census and embodied-oracle checksums must be
  unchanged.

## Non-Goals

- No new *simulation* data or instrumentation. The registry wraps quantities the
  panel already computes each epoch (`Census`, `GuildAgg`, the live `EntView`
  snapshot, the plankton/snow fields). New metrics are added by registering an
  accessor over existing state, not by extending the sim.
- No change to the sim tick, RNG, or any golden baseline.
- No export-to-CSV / external plotting (possible future; out of scope here).
- No redesign of the TUNE reflection tab or the event log — both are kept.

## Architecture

The panel is data-driven off **two registries**. Everything the builder can
plot comes from them, so the menu *is* the registry.

```
Metric    { key, label, unit, category, Func<ColonySample,float> Sample }  // scalar over time
Dimension { key, label, unit, category, DimAccessor Value }               // per-creature value
```

`ColonySample` is a plain struct bundling the epoch's already-computed data
(`Snapshot`, `TrophyStats`, plankton/snow averages, species count, epoch
seconds); a metric is a one-line lambda over it. `DimAccessor` is a **named
delegate** `float DimAccessor(EntView e)` — *not* `Func<EntView,float>`: `EntView`
is an `internal readonly ref struct`, which cannot be a generic type argument,
so the accessor must be a hand-declared delegate whose parameter is the ref
struct. Dimensions are therefore `internal` (they reference the internal
delegate/`EntView`); their metadata keys are re-exposed publicly for tests.

- **Metrics** feed **line** plots. Each is sampled once per `AnalyticsEpoch`
  (the existing ~0.5s scan) into a fixed-length ring buffer (history depth on
  the order of the existing `Graph.Series` capacity). Sampling reuses the epoch
  cadence and the already-computed `Census` / `GuildAgg`, so no extra population
  pass is added for metrics.
- **Dimensions** feed **histogram** and **scatter** plots. They are per-creature
  accessors over `EntView`, sampled *on demand* the frame a plot needs them, by
  walking the colony's existing **internal `IColonyView` read seam**
  (`EntCount` + `ViewAt(i)` → `EntView`) — the same non-escaping cursor
  `ColonyAnalytics` already uses. No new `OceanColony` code is added, so the
  feature touches only analytics files and the determinism guarantee is airtight.
  Collection uses a reusable `List<float>` buffer (no per-frame allocation).

### Plot and Dashboard model

*(Implementation note: the enum ships as `PlotFilter` and the dashboard class as
`PlotDashboard` — renamed to avoid clashes with `UnityEngine.FilterMode` and the
existing HUD `Dashboard` MonoBehaviour respectively.)*

```
enum PlotType   { Line, Histogram, Scatter }
enum FilterMode { All, Species, Vent }

Plot {
    PlotType type
    string[] keys          // Line: 1+ metric keys; Histogram: 1 dimension key; Scatter: 2 dimension keys
    FilterMode filterMode  // Histogram/Scatter only
    int filterArg          // Species: clade/plan id; Vent: 0|1; ignored for All
    PlotOptions options    // normalize (line), bins (hist), logScale, dualAxis
    string title           // user-editable; defaults to a generated label
}

Dashboard {
    string name
    List<Plot> plots
    int columns            // grid flow width
}
```

- **Line plot:** one or more **metric** keys drawn as overlaid series. `normalize`
  rescales each series to its own max so different-magnitude series share the
  frame; `dualAxis` is the two-scale alternative.
- **Histogram:** one **dimension** key + a filter; `bins` controls resolution.
- **Scatter:** two **dimension** keys (X, Y) + a filter; each dot is one
  creature from the filtered live population.
- **Filter** (histogram/scatter): `All`, `Species(cladeId)` (the **emergent**
  taxonomic unit — `EntView.Plan`, named via `GenusOf`/`BinomialOf`), or
  `Vent(bool)`. These are the axes cleanly derivable per creature from the
  existing `EntView` read seam. `FilterMode` is evaluated over extracted
  primitives (`plan`, `vent`) — not the `EntView` itself, which is a ref struct
  and cannot be captured — so the predicate is pure and unit-testable.
  *Realized-diet is represented at the population level by the `pop.diet.*` line
  metrics; a per-creature realized-diet / tribe filter is a documented
  follow-up (see Open Questions) — it needs a new per-creature accessor the sim
  does not expose today.*

### Renderers

Three pure renderers, each `(Rect, Plot, data) → IMGUI/texture`, reusing the
existing `Graph` texture plumbing where it fits:

- `DrawLine` — overlaid ring-buffer series, optional normalize / dual-axis,
  reusing the existing `Graph.Render` / hover-bubble machinery.
- `DrawHistogram` — bins a dimension's filtered values into a bar chart.
- `DrawScatter` — plots (dimX, dimY) points for the filtered population.

### Persistence

- **Default dashboards** are defined in **code** — a `DefaultDashboards` static,
  committable, following the `LifeEconomyConfig` pattern (authoritative, not
  trapped in the scene). Ships an **Overview** dashboard and an empty
  **Custom** dashboard.
- **User edits** serialize to JSON at
  `Application.persistentDataPath/analytics-dashboards.json`, loaded on `Awake`
  and written on edit. If the file is missing or corrupt, fall back to the code
  defaults without throwing.
- This is pure UI state, read/written outside the fixed tick — determinism is
  unaffected.

## Data Menu (initial registry)

All entries are one-line registrations; the lists below are the initial set, not
a ceiling. Accessors wrap already-computed state (`Census`, `GuildAgg`,
`EntView`, plankton/snow fields).

### Metrics (line series)

- **Population** — `pop.total`; `pop.diet.{photo,chemo,snow}` (realized diet,
  from `Census.diet*`); `pop.tribe.{photo,chemo,snow}` (genetic tribe, from
  `Census.trait*`); `pop.inTransit`; `species.count`.
- **Vital rates** — `births/s`; `deaths/s`; per-cause `death.{starve,pred,crush,age,lysis}/s`
  (from the `*DiedDelta` fields).
- **Energy / diet mix** — `energy.mean` (`GuildAgg.AvgEnergy`); `mix.{photo,deep,chemo,snow,hunt,bacteria}`
  (intake-fraction by source); `plankton.avg`; `snow.avg`; `purity`; `switches`
  (lineage crossings).
- **Trait means** — `carnivory`, `mouth`, `mass`, `bulk`, `area`, `density`,
  `swimProxy`, `fineness`, `propArea` (from `GuildAgg.Avg*`). A desired mean with
  no existing aggregate — e.g. `speed` — is added by folding a `sum*` accumulator
  into the existing `GuildAgg` epoch loop (still one pass, no new population
  scan), not by a separate walk.

### Dimensions (per-creature → histogram / scatter)

From `EntView`: `mass`, `energy`, `area`, `carnivory`, `density`, `mouth`,
`bulk`, `fineness`, `girth`, `propArea`, `asymmetry`, `compactness`, `swimProxy`,
`agility`, `speed`, `depth` (`pos.y`), `age` (`Time.time − bornTime`), `gen`,
`parts`.

### Filters (histogram / scatter)

`All` · `Species(cladeId)` (emergent taxonomic unit) · `Vent(bool)`. See the
Architecture note on why realized-diet / tribe per-creature filters are
deferred.

## Builder UI

IMGUI, reusing the existing chart/texture rendering.

```
[ my-dashboard v ]  [+ dashboard]  [save]        <- switch / create saved dashboards
+- pop by niche -----+ +- size histogram ---+ +- size x speed ------+
|  /\___ photo       | |   bars (all)       | |  . .:. .            |
| _/    chemo        | |                    | | :.. .               |
| [edit v] [x]       | | [edit v] [x]       | | [edit v] [x]        |
+--------------------+ +--------------------+ +---------------------+
[ + new plot ]
```

- **`+ new plot`** → pick type (Line / Histogram / Scatter) → a **categorized
  checklist** of the registry (Metrics for Line; Dimensions for Histogram/Scatter)
  → for Histogram/Scatter also a filter dropdown → options (normalize / bins /
  log).
- **`edit v`** reopens that plot's menu; **`x`** removes it. Plots live-update on
  each epoch edge.
- The grid auto-flows at `Dashboard.columns`; the top dropdown switches between
  saved dashboards; `+ dashboard` / rename / `save` manage them.

## Retire / Keep

- **Retire** the founding-tribe tabs: the per-guild breakdown columns, the
  per-guild trophy panels, and the boom-bust guild views. These encode the
  founder framing the redesign moves away from.
- **Keep two curated essentials:**
  1. An **Overview** dashboard shipped as a code default (total pop, pop-by-
     realized-diet, mean energy, species count, plankton/snow) so F3 opens to
     something useful with zero setup.
  2. The **event log** (births / deaths / notable events) — a feed, not a plot;
     kept as-is.
- **Keep** the **TUNE** reflection tab — an orthogonal control surface, not a
  tribe view.

## File Structure

- `AnalyticsData.cs` — `Metric` / `Dimension` types, the `AnalyticsRegistry`
  (static registration + the initial series list), epoch sampling into ring
  buffers.
- `PlotModel.cs` — `Plot`, `Dashboard`, `PlotType` / `FilterMode` / `PlotOptions`,
  JSON (de)serialize, `DefaultDashboards`.
- `PlotRenderers.cs` — `DrawLine` / `DrawHistogram` / `DrawScatter` (pure).
- `AnalyticsScreen.cs` — reworked host: dashboard switcher, grid layout, the
  plot-editor popup, `+ new plot`; the retired `Draw*` tab methods deleted.

## Testing

- **EditMode unit tests** (registry + model are plain C#):
  - the registry has no duplicate keys and every metric/dimension resolves;
  - a `Dashboard` round-trips through JSON unchanged;
  - a `Plot` referencing a since-removed series key degrades gracefully (skips
    it, no throw) — the corrupt/stale-file resilience path.
- **Renderers + IMGUI:** manual/visual verification in-editor (IMGUI is not
  unit-testable).
- **Determinism guard:** this is UI-only, so the `Life_census` golden and the
  embodied-oracle checksum must be **unchanged** by it — a regression check, not
  a new baseline.

## Open Questions / Future

- **Per-creature realized-diet / tribe filters.** Realized diet is population-
  level today (`Trophy.dietPhoto/chemo/snow`, exposed as line metrics). A
  per-creature `DietGuild` / `Tribe` histogram/scatter filter would need a new
  per-creature realized-diet classifier surfaced through `EntView` (a small,
  separable sim change). Deferred; the `FilterMode` enum can grow when it lands.
- CSV/PNG export of a plot or dashboard (deferred).
- Species selector UX when species counts are large (initial: dropdown of
  established species by `GenusOf`/`BinomialOf`; revisit if unwieldy).
- Per-plot time-window / zoom on line charts (initial: fixed history depth).
