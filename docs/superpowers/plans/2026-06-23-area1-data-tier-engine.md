# Area 1 — Data-tier / engine implementation plan (economy + senescence + form-locomotion)

Status: ready to execute. Branch: `trait-architecture`. Area sequence position: **1** (assumes Area 0
Foundations has landed: `BodyGenome.Measure() → Morpho`, `TraitSchema` with public `F_*`, and the
static helpers `OceanColony.TrophyOf(float[] eff)`, `OceanColony.InvestSum(float[] eff)`,
`Narrative.Palatability(...)`, `GridMath.CellOf(...)`).

Source designs reconciled here:
- `docs/superpowers/specs/2026-06-23-ecosystem-carrying-capacity-design.md` (economy A/B/C)
- `docs/superpowers/specs/2026-06-23-evolution-of-form-design.md` (Leg A form→locomotion, Leg B niche-optima — the slices that live in `FarTick`/`Add`)
- `docs/superpowers/specs/2026-06-23-consolidation-optimization-audit.md` (folded audit items #3, #4, #13, #14, #15, #23)

## The area discipline (owner's hard rules, restated)

- **One small commit per task.** No mega-commits. The big coupled `FarTick` economy bundle is split
  into pieces that are each committed separately; the **single re-tune pass at the very end** (Task 14)
  is the only place the coupled dials move together.
- **No unit tests → verify every step at RUNTIME** via the Coplay MCP loop:
  `check_compile_errors` → `play_game` → read `[LIFE]` / `[CAP]` / `[METRICS]` / `[BIRTHS]` logs +
  F2/F3 panels → `stop_game` → commit. Each task below ends with an explicit VERIFY block stating
  exactly what to read.
- **Foundations first; risky terms behind ramps.** Every behavior-changing (BC) term is introduced
  **defaulting to today's behavior** (`kBlend=0` flat-cap path live until proven; new repro gate dual-path;
  `swimGain=0`, `swimCostK/escapeAgility/huntAgility=0`, `formSelectionStrength=0`). The colony is
  boom-bust sensitive — we ramp in, never switch on.
- **No git attribution trailers** (user CLAUDE.md). Render Forward-only (no shader/material changes here).
  New dials = public serialized fields with `[Header]` + code defaults; existing serialized fields are
  set via the inspector. LOD invariant preserved (data-tier abstract; physics is near-field only).

## Cross-area dependencies assumed (from Area 0)

These MUST exist before Task 1. If Area 0 has not landed them, do those slices first (they are
behavior-preserving) — this plan does **not** re-derive them:

1. `BodyGenome.Measure() → Morpho` (the single cap-parameterized walk; the six legacy walks are
   wrappers over it). Used by Task 9 (`Add()` reads `Morpho`). Audit #6.
2. `TraitSchema` / public `F_*` constants (currently private `const int` at `OceanColony.cs:60`,
   duplicated in `Narrative.cs:10`). Task 9/10 read named symbols.
3. `static int OceanColony.TrophyOf(float[] eff)` (the argmax dedup, audit #1) — Tasks 1c/11/13 call
   the eff-overload directly off `c.eff` without an `Ent` round-trip.
4. `static float OceanColony.InvestSum(float[] eff)` (audit #2) — already needed by the existing
   `FarTick:579` / `Log:796` / `AvgInvest:972`; the metabolism line touched in Task 11 uses it.
5. `static float Narrative.Palatability(crack, detox, tough, toxic)` (audit #3) and
   `GridMath.CellOf(...)` (audit #4). Used by Tasks 2 and 1c respectively.

If any helper is absent at execution, STOP and confirm with Area 0 owner rather than re-introducing a
duplicate (the audit's whole point is single-source).

---

## TASK LIST (each = one small commit, in order)

0. Pre-flight: re-confirm anchors + Area-0 helpers, no code change (verify-only gate)
1. (BC, ramped) Carrying capacity scaffold: `GrowthAt`, dials, claim arrays, `Start()` alloc — inert at `kBlend=0`
2. (CARE) PASS 1c claim-fill loop (`grazeClaim`/`snowClaim`) — populated but unread
3. (BC, ramped) Share-split photosynthetic + detrital feeding behind `kBlend`
4. (BC, ramped) Repro gate: blend flat-cap ↔ emergent energetic brake via `kBlend`
5. `[CAP]` diagnostic log (per-guild mean intake/metabolism)
6. (BC) Snow = lagged plankton column (EMA supply), stay depletable — behind `snowLagBlend`
7. (BC, ramped) Senescence: 4th death cause behind `senesceRate=0`; `[METRICS]` + F3 slot
8. (audit #13) FarTick per-creature cache (cell/perception/acuity) — post-Move only, behavior-preserving
9. (audit #14) Log() single-pass partition + double accumulators — behavior-preserving
10. (audit #15) Genome-churn pooling: pool `eff[]` + dead `Ent` records (safe path only)
11. (BC, ramped) Leg A wiring in `Add()`: cache Morpho shape fields + form-speed behind `swimGain=0`
12. (BC, ramped) Leg A FarTick terms A2/A3/A4 + A1 probe-reach, each dial from 0
13. (BC, ramped) Leg B niche-optima: mean-normalized `formFit` on the repro brake, `formSelectionStrength=0`
14. THE re-tune pass: ramp `kBlend`→1, snow-lag→1, `swimGain`/cost dials/`formSelectionStrength` up; tune yields/`senesceRate` together; commit final dial set

> Audit #23 (retire/demote `F_Loco`) is realized inside Task 11 per the design's `locoCoef` lerp —
> the slot stays inert (we do NOT reindex 14→13; AnalyticsScreen `eff[3]/eff[6]` + Narrative indices
> depend on the numbering). Flagged BC at Task 11.

---

## Task 0 — Pre-flight anchor + helper re-confirmation (no code change)

**Subject:** (no commit — gate only)

**Files / anchors to re-confirm against live source:**
- `OceanColony.cs`: header dials `21-57`; `Ent` record `65-69`; `Start()` field allocs `108-113`;
  `Add()` `156-167` (speed line `163`); `FarTick` `484-620`; PASS 1b `507-519`; PASS 2 feed sites
  photo `533-543`, vent `546-555` (UNTOUCHED), snow `559-566`, hunt `569-577`; metabolism `579-584`;
  death sites starve `587`, crush `600`, pred `614`; repro gate `618`; `Move()` `685-707`;
  `RecordDeath` `732-741`; `Reproduce` `743-770`; `Log()` `787-838`; `Census()` `980-1006`;
  `WarpTo` `879-903`.
- `PlanktonField.cs`: `Tick`/`TickRows` `122-175` (the discarded logistic regrowth is at `138-143`);
  `CapAt` `179`; `DensityAt` `178`; `Deplete` `182`; `Bands`/`Cells` `39-40`.
- `MarineSnowField.cs`: `Tick(dt, planktonLoss)` `35-45`; `ConcentrationAt` `48`; `Deplete` `49`.
- `BodyGraph.cs`: confirm `Measure()`/`Morpho` exist (Area 0). Physics caps `SwimmerBuilder.cs:72`
  `MaxParts=16, MaxDepth=5`; transform math `98-101`; mirror double-visit `136-139`.

**Confirm Area-0 helpers compile-present:** `OceanColony.TrophyOf(float[])`, `OceanColony.InvestSum(float[])`,
`Narrative.Palatability(...)`, `GridMath.CellOf(...)`, `BodyGenome.Measure()`.

**VERIFY:** `check_compile_errors` returns clean on the current tree; the five helpers + `Measure()`
resolve (grep). If any anchor line has drifted, update the line refs in this plan before proceeding.
No commit.

---

## Task 1 — Carrying-capacity scaffold (BC infra, INERT at `kBlend=0`)

**Subject:** `Carrying-cap scaffold: GrowthAt + shared-flux dials + claim arrays (inert at kBlend=0).`

**Files / anchors:**
- `PlanktonField.cs` — add `GrowthAt` after `CapAt` (`179`).
- `OceanColony.cs` — header `Energy economy` block (`21-24`); `Start()` field alloc (`112`).

**Change:**

1. `PlanktonField.GrowthAt(x,z,band)` — return the **per-cell-band logistic regrowth already computed
   and discarded** in `TickRows` (`138-141`), O(1), first-principles flux:
   ```csharp
   // The real per-tick regrowth flux at a cell-band (the same g·d·(1−d/capB) computed in TickRows
   // line 141, exposed so grazers can split FLUX, not standing stock). Sun-state via SetSun.
   public float GrowthAt(float x, float z, int band)
   {
       int ci = CellOfXZ(x, z); if (!ocean[ci]) return 0f;
       band = Mathf.Clamp(band, 0, b - 1);
       float dielF = Mathf.Lerp(dielFloor, 1f, diel);
       float seasonMul = Mathf.Clamp(1f + seasonW[ci] * seasonAmp * seasonFac * hemiSign[ci], 0.1f, 1.6f);
       float env0 = warmRow[ci] * seasonMul * dielF;
       int i = ci * b + band, o = i * P_Count;
       float light = env0 * bandLightArr[band];
       float photo = light * (1f + lightGain * eff[o + P_Light]);
       float costs = 1f - defenseCost * (eff[o + P_Tough] + eff[o + P_Toxic]) - structureCost * eff[o + P_Structure];
       float g = baseGrowth * (1f + growthGain * eff[o + P_Growth]) * photo * Mathf.Max(0.05f, costs);
       float capB = Mathf.Max(1e-3f, baseCap[ci] * bandLightArr[band] + 0.05f * baseCap[ci]);
       float d = biomass[i];
       return Mathf.Max(0f, g * d * (1f - d / capB));   // seedRate term omitted (it is recruitment, not grazeable flux)
   }
   ```
   (Keep the discarded computation in `TickRows` as-is; do NOT refactor `TickRows` to call this — the
   tick mutates state and is row-sliced; `GrowthAt` is a pure read. Faithful duplication of the
   formula is the safe choice here.)

2. `OceanColony` header — replace the flat-only field with the dual-path knobs (keep `carryingCap`):
   ```csharp
   [Header("Carrying capacity (shared-flux)")]
   public float productivityScale = 1f;          // THE fps/population knob: linearly scales emergent yields
   [Range(0,1)] public float kBlend = 0f;        // 0 = today's flat cap (DEFAULT, behavior-neutral); 1 = pure emergent economy
   public float[] grazeClaim, snowClaim;         // per plankton cell: total grazing pressure this tick (filled PASS 1c)
   ```
   `carryingCap = 3000f` stays (`23`); it is read whenever `kBlend < 1`.

3. `Start()` (`112`, beside `preyMass`/`predPressure`): allocate
   `grazeClaim = new float[plankton.Cells]; snowClaim = new float[plankton.Cells];`

**BC / safety:** `kBlend` defaults **0** → the new arrays are allocated and `GrowthAt` exists but
**nothing reads them yet**; feeding + repro are byte-identical to today. The risky terms land in Tasks
3–4, each guarded by `kBlend`.

**VERIFY:** `check_compile_errors` clean → `play_game` ~60 s. `[LIFE]` line: D/R/S counts, `Dfood`,
`Dcur`, `plkAvg`, `fps` **unchanged vs pre-change baseline** (D≈355). No new allocations in the hot
path (the arrays are allocated once in `Start`). `stop_game`. Commit.

---

## Task 2 — PASS 1c claim-fill loop (populated, still unread)

**Subject:** `PASS 1c: fill grazeClaim/snowClaim (one O(N) loop; not yet read).`

**Files / anchors:** `OceanColony.cs` FarTick, immediately **after PASS 1b** (`519`), before PASS 2 (`521`).

**Change:** one O(N) loop, same shape as PASS 1b. Clear then accumulate each grazer's claim weight on
its cell — the weight is the **same product** the feeding term will divide by in Task 3 (so the
share-split is internally consistent):
```csharp
// PASS 1c -- shared-flux claims: each grazer's pressure on its plankton cell + snow column, so feeding
// can fall ~1/N as a cell fills (emergent carrying capacity). Same grid + same weight the feed uses.
if (grazeClaim != null)
{
    System.Array.Clear(grazeClaim, 0, grazeClaim.Length);
    System.Array.Clear(snowClaim, 0, snowClaim.Length);
    for (int i = 0; i < pop.Count; i++)
    {
        var c = pop[i];
        int cell = GridMath.CellOf(c.pos.x, c.pos.z, plankton);   // Area-0 helper; same cell index as PASS 1b/feed
        float herb = 1f - c.carnivory;
        float feedArea = Mathf.Clamp(c.mouth / mouthRef, 0f, mouthCapMax);
        float w = feedArea * herb;
        if (c.eff[F_Photo] > 0.01f)     grazeClaim[cell] += c.eff[F_Photo] * w;
        if (c.eff[F_Detritus] > 0.01f)  snowClaim[cell]  += c.eff[F_Detritus] * w;
    }
}
```
(If `GridMath.CellOf` is not yet the Area-0 signature, use `plankton.CellOf(c.pos.x, c.pos.z)` — the
identical index — and leave a TODO for the helper swap. The index MUST match the feed-site cell.)

**BC / safety:** nothing reads `grazeClaim`/`snowClaim` yet → behavior unchanged. CARE note (audit #13
neighbor): this loop runs **before Move()** but it only reads `c.pos` for cell indexing and writes
claim totals; it is recomputed every tick, so pre/post-move drift is not a correctness issue here (the
share is approximate by design). Do NOT fold this into PASS 1b — keep guild-distinct clears explicit.

**VERIFY:** compile clean → play. `[LIFE]` identical to Task 1 baseline; `fps` unchanged (one extra
O(N) pass, no allocations). Commit.

---

## Task 3 — Share-split feeding behind `kBlend` (BC, ramped)

**Subject:** `Share-split photo + detrital feeding (kBlend-blended flux economy; neutral at 0).`

**Files / anchors:** `OceanColony.cs` PASS 2 — photo feed (`533-543`), snow feed (`559-566`).

**Change:** make each grazer's intake a `kBlend`-blend of **today's standing-stock formula** and the
**flux-share formula**. At `kBlend=0` the expression collapses to exactly the current line.

Photosynthetic (`541-542`):
```csharp
int pband = plankton.BandOf(seaY - c.pos.y);
float dens = plankton.DensityAt(c.pos.x, c.pos.z, pband);
float grazeable = Mathf.Max(0f, dens - planktonRefuge);
float palat = Narrative.Palatability(c.eff[F_Crack], c.eff[F_Detox],
                  plankton.ToughAt(c.pos.x, c.pos.z, pband), plankton.ToxicAt(c.pos.x, c.pos.z, pband)); // audit #3
int cell = GridMath.CellOf(c.pos.x, c.pos.z, plankton);
float w = photo * feedArea * herb;                                  // this grazer's weight on the cell
// FLUX path: split this tick's regrowth ~1/N; lone grazer -> share~1 (founder floor via max(claim,w))
float flux  = plankton.GrowthAt(c.pos.x, c.pos.z, pband);
float share = w / Mathf.Max(grazeClaim[cell], w);
float fluxGain  = grazeRate * productivityScale * flux * share * palat * fe * dt;
float stockGain = grazeRate * grazeable * palat * photo * fe * feedArea * herb * dt;   // today's line
c.energy += Mathf.Lerp(stockGain, fluxGain, kBlend);
// deplete by the SHARED amount so the cell can't be over-stripped (flux path); stock path unchanged
float fluxDep  = grazeImpact * flux * share * palat * dt;
float stockDep = grazeImpact * grazeable * palat * photo * feedArea * herb * dt;
plankton.Deplete(c.pos.x, c.pos.z, pband, Mathf.Lerp(stockDep, fluxDep, kBlend));
```

Detrital (`564-565`): same share-split on the snow stock, using `snowClaim`:
```csharp
float snow = marineSnow.ConcentrationAt(c.pos.x, c.pos.z);
float dark = Mathf.Clamp01((seaY - c.pos.y) / lightDepth);
float gate = 0.25f + 0.75f * dark;
int scell = GridMath.CellOf(c.pos.x, c.pos.z, plankton);
float sw = detr * feedArea * herb;
float sshare = sw / Mathf.Max(snowClaim[scell], sw);
float fluxGain  = snowGrazeRate * productivityScale * snow * gate * sshare * fe * dt;     // snow is a STOCK; share splits it
float stockGain = snowGrazeRate * snow * gate * detr * fe * feedArea * herb * dt;          // today's line
c.energy += Mathf.Lerp(stockGain, fluxGain, kBlend);
float fluxDep  = snowImpact * snow * gate * sshare * dt;
float stockDep = snowImpact * snow * gate * detr * feedArea * herb * dt;
marineSnow.Deplete(c.pos.x, c.pos.z, Mathf.Lerp(stockDep, fluxDep, kBlend));
```

**BC / safety (flag):** This is the **first economy BC step**, but it is **identity at `kBlend=0`**
(default). The vent path (`546-555`) and carnivore-hunt path (`569-577`, `avail/(avail+4)`) are
**UNTOUCHED** — already saturating share-splits (design §A, audit). Do not ramp `kBlend` here — leave
0; ramping happens in Task 14 after the repro gate (Task 4) and `[CAP]` log (Task 5) exist to watch it.

**VERIFY:** compile clean → play at `kBlend=0`: `[LIFE]` byte-identical to baseline (this is the
neutrality proof). Then in the inspector nudge `kBlend` to ~0.2 for ~60 s **as a smoke test only**:
watch `[LIFE]` D-count + `Dfood` + `[BIRTHS]` — no extinction, no spike. Set `kBlend` back to 0 before
commit. Commit at `kBlend=0`.

---

## Task 4 — Repro gate: flat-cap ↔ emergent brake blend (BC, ramped)

**Subject:** `Repro gate: lerp flat-cap brake to pure-energetic brake via kBlend (neutral at 0).`

**Files / anchors:** `OceanColony.cs` repro gate (`618`).

**Change:** at `kBlend=1` births are gated **purely** by the energetic brake (energy ≥ reproEnergy);
at `kBlend=0` the existing density brake `clamp01(1 − pop/carryingCap)` is intact. `maxCount` stays the
hard ceiling either way.
```csharp
// density-dependent flat brake (today) blended toward the pure energetic brake (kBlend=1): when the
// shared-flux economy bounds intake, births need no separate density term -- the energy gate IS K.
if (c.energy >= reproEnergy && pop.Count < maxCount)
{
    float flat = Mathf.Clamp01(1f - pop.Count / carryingCap);
    float chance = Mathf.Lerp(flat, 1f, kBlend);
    if (rng.NextDouble() < chance) Reproduce(c);
}
```

**BC / safety (flag):** identity at `kBlend=0`. This is the gate that makes the emergent economy the
population bound — it MUST be tuned together with Task 3 yields in Task 14. Leave `kBlend=0` here.

**VERIFY:** compile clean → play at `kBlend=0`: `[LIFE]`/`[BIRTHS]` identical to baseline. Commit at 0.

---

## Task 5 — `[CAP]` diagnostic log (per-guild intake/metabolism ratio)

**Subject:** `[CAP] log: per-guild mean intake/metabolism on the 8s timer (equilibrium watch).`

**Files / anchors:** `OceanColony.cs` `Log()` (after the `[METRICS]` line, `810`). Add a per-creature
intake accumulator written during PASS 2.

**Change:**
- Add `Ent.intakeThisTick` (float) — reset to 0 at the top of each creature's PASS 2 iteration; add the
  per-base `c.energy +=` amounts into it (photo/vent/snow/hunt). (One field, one `+=` per feed branch.)
- In `Log()`, accumulate per-guild mean `intake / metabolicBurn`. The metabolic burn per creature is
  the `metabolicRate * c.mass * (...) * dt` already computed at `584`; cache it on `Ent.burnThisTick`
  the same way, OR recompute the cheap ratio from `intakeThisTick` vs a stored `burnThisTick`.
  Emit:
  ```csharp
  Debug.Log($"[CAP] kB {kBlend:F2} prod {productivityScale:F2} | D i/m {dRatio:F2} R i/m {rRatio:F2} S i/m {snRatio:F2} (≈1.0 = at K)");
  ```
  (Use the existing `d`/`r`/`sn` partition lists from `Log()`; average `intakeThisTick/max(burnThisTick,1e-4)`.)

**BC / safety:** purely additive logging (two new `Ent` scratch fields, written in the hot loop, read
only in `Log()`). Behavior unchanged. Keep the two fields out of any pooled-reset hazard (Task 10):
they are per-tick scratch, fine to leave dirty between births.

**VERIFY:** compile clean → play. New `[CAP]` line appears every 8 s. At `kBlend=0` the ratios are
whatever the standing-stock economy yields (informational). Nudge `kBlend`→0.3 briefly: ratios should
move toward ~1.0 as cells fill. Reset to 0, commit.

---

## Task 6 — Snow = lagged plankton column (EMA supply), still depletable (BC, ramped)

**Subject:** `Snow supply = first-order lag (EMA) of overhead plankton; depletable stock (snowLagBlend).`

**Files / anchors:**
- `MarineSnowField.cs` `Tick(dt, planktonLoss)` (`35-45`) — add an EMA-from-column supply mode.
- `OceanColony.cs` — header dials; the `marineSnow.Tick(...)` call site (`492`); `ColumnSnowSource()`
  (`182-194`) reused as the "plankton column" signal.

**Change:**
1. New dials on `OceanColony` `[Header("Snow")]`: `snowYield = 0.6f`, `lagTau = 8f`,
   `[Range(0,1)] snowLagBlend = 0f` (0 = today's `fromPlankton*loss` supply; 1 = pure EMA-of-column).
2. Extend `MarineSnowField.Tick` to accept a blend + tau and a per-column **target** signal
   (the plankton column standing signal, not just this tick's loss). Add an overload:
   ```csharp
   public void Tick(float dt, float[] planktonLoss, float[] planktonColumn, float snowYield, float lagTau, float lagBlend)
   {
       float invTau = 1f / Mathf.Max(0.1f, lagTau);
       int m = Mathf.Min(snow.Length, planktonLoss != null ? planktonLoss.Length : snow.Length);
       int mc = planktonColumn != null ? Mathf.Min(snow.Length, planktonColumn.Length) : 0;
       for (int i = 0; i < snow.Length; i++)
       {
           float s = snow[i];
           float lossSupply = (i < m) ? fromPlankton * planktonLoss[i] : 0f;           // today's supply
           float emaSupply  = (i < mc) ? (snowYield * planktonColumn[i] - s) * (dt * invTau) : 0f; // first-order lag
           s += Mathf.Lerp(lossSupply, emaSupply, lagBlend);
           s -= remin * s * dt;
           snow[i] = Mathf.Clamp(s, 0f, cap);
       }
   }
   ```
   Keep the old 2-arg `Tick` (delegate to the new one with `lagBlend=0`) so no other caller breaks.
3. `OceanColony` needs a **per-column plankton standing** array (the EMA target). Reuse the
   `ColumnSnowSource()` pattern but sum `plankton.DensityAt`-equivalent standing biomass per column,
   not loss. Add `ColumnPlanktonStanding()` mirroring `ColumnSnowSource()` (`182-194`) but accumulating
   the band biomass (expose a `PlanktonField.ColumnBiomass(ci)` summing `biomass[ci*b+band]`, or sum via
   existing `DensityAt` over bands at the cell center). Cache in a reused `_colPlk` array.
4. Update the call site (`492`):
   ```csharp
   if (_planktonRow == 0 && marineSnow != null)
       marineSnow.Tick(dt * fte, ColumnSnowSource(), ColumnPlanktonStanding(), snowYield, lagTau, snowLagBlend);
   ```

**BC / safety (flag):** identity at `snowLagBlend=0` (delegates to today's loss-supply). The snow stays
a **depletable stock** in both modes (the Task-3 share-split on snow is unchanged) → the snow-eater K
remains "lagged plankton ÷ N", the reason the snow-eater explosion cannot recur (design §B). Ramp
`snowLagBlend` only in Task 14, alongside `kBlend`.

**VERIFY:** compile clean → play at `snowLagBlend=0`: `[LIFE]` `snow` average + S-count identical to
baseline. Nudge `snowLagBlend`→0.5 for ~90 s: `snow` should track the plankton column with a visible
lag (blooms feed the deep after ~`lagTau`); S-count must NOT spike. Reset to 0, commit.

---

## Task 7 — Senescence: 4th death cause (BC, ramped from `senesceRate=0`)

**Subject:** `Senescence: age-based mortality as death cause 3 (senesceRate=0 default); METRICS + F3 slot.`

**Files / anchors:** `OceanColony.cs` — header dials; a new death roll in PASS 2 (insert after the
predation-death block `615`, before the repro gate `618`); `RecordDeath` (`732-741`); the cumulative
counters (`776`); `[METRICS]` log line (`810`); public death-total accessors (`912-916`).

**Change:**
1. Dials `[Header("Senescence")]`: `matureAge = 30f` (s), `senesceRate = 0f` (rising per-tick hazard
   slope). Default 0 → no senescence death (behavior-neutral).
2. PASS 2, after the predation block (`615`):
   ```csharp
   // SENESCENCE -- past maturity, a small RISING per-tick death hazard (density-INDEPENDENT turnover;
   // the shared-flux K is still the primary bound). cause 3 = old age.
   if (senesceRate > 0f)
   {
       float ageOver = (Time.time - c.bornTime) - matureAge;
       if (ageOver > 0f && rng.NextDouble() < senesceRate * ageOver * dt)
       { SinkCorpse(c, 1f); RecordDeath(c, 3); pop[i] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); continue; }
   }
   ```
3. `RecordDeath` (`732-737`): add cause 3 branch + counter:
   ```csharp
   else if (cause == 3) { ageDiedSince++; ageDiedTotal++; }
   else starvedTotal++;     // (keep the existing fall-through for cause 0)
   ```
   Add `int ageDiedSince, ageDiedTotal;` beside the other death counters (`776`). Add public
   `AgeDiedTotal => ageDiedTotal;` (`916`).
4. `[METRICS]` line (`810`): add ` age {ageDiedTotal}` to the death breakdown:
   `(starve {starvedTotal} pred {predDiedTotal} press {crushDiedTotal} age {ageDiedTotal})`.
5. F3 death-cause breakdown slot: the AnalyticsScreen consumes the public totals — adding
   `AgeDiedTotal` here is the data hook; the F3 panel rendering of the 4th slice is an **Area-3
   (Analytics) task**. Note this cross-area handoff in the commit body (data exposed here, drawn there).

**BC / safety (flag):** identity at `senesceRate=0`. Senescence **raises the death rate**, so it MUST
be tuned alongside the economy in Task 14 (a non-zero `senesceRate` lowers equilibrium pop; balance
against yields). Density-independent by design (turnover/realism + armor-route backstop). Evolvable
longevity is explicitly deferred.

**VERIFY:** compile clean → play at `senesceRate=0`: `[METRICS]` shows `age 0`, lifespan unchanged,
D≈355. Set `senesceRate`→0.01 for ~2 min: `age` death count climbs, `[METRICS] lifespan` falls toward
a natural cap, no extinction. Reset to 0, commit.

---

## Task 8 — FarTick per-creature cache (post-Move) — audit #13 (CARE, behavior-preserving)

**Subject:** `FarTick: cache cell/perception/acuity once per creature after Move (audit #13).`

**Files / anchors:** `OceanColony.cs` PASS 2 top (`522-525`); the repeated rebuilds at hunt `571`,
pred-death `605`, and `Perception(c)` calls `517/572/606/648/695`.

**Change:** at the top of the PASS 2 per-creature body, **after `Move(c,dt)` (`525`)**, compute once:
```csharp
int cCell = GridMath.CellOf(c.pos.x, c.pos.z, plankton);   // post-move cell
float cPerc = Perception(c);
float cAcuity = c.carnivory * (0.4f + cPerc + electroKill * c.eff[F_Electro]);  // tendency x acuity (hunt + pred-pressure)
```
Replace the in-line recomputations at `571-573` (hunt) and `605-606` (pred death) with `cCell` /
`cAcuity`. Leave the **PASS 1b** `predPressure` accumulation (`517`) as-is — it runs pre-move on a
different position; do NOT pre-store the cache from PASS 1b (the audit's CRITICAL note: pre-move vs
post-move pos → BC).

**BC / safety (flag, audit #13):** the cache MUST be taken **after** `Move()`, never from PASS 1b. The
hunt/pred-death sites already used post-move `c.pos` (they're inside PASS 2 after Move), so caching
there is behavior-preserving. Confirm `cAcuity` exactly equals the two inlined expressions byte-for-byte.

**VERIFY:** compile clean → play. `[LIFE]` + `[METRICS]` (esp. `pred` death count + `carn`) identical
to baseline over ~2 min (predation is the sensitive consumer of `cAcuity`). `fps` same or slightly
better (fewer `CellOf`/`Perception` calls). Commit.

---

## Task 9 — Log() single-pass partition + double accumulators — audit #14 (behavior-preserving)

**Subject:** `Log(): single-pass partition, drop per-stat LINQ, accumulate in double (audit #14).`

**Files / anchors:** `OceanColony.cs` `Log()` (`787-816`).

**Change:** the partition loop at `792` already builds `d`/`r`/`sn`. Extend that single pass to
accumulate the per-guild sums currently computed by ~20 `List.Average`/`Max` LINQ closures
(`793-807`). Accumulate in `double` to match `Enumerable.Average` rounding; reuse a scratch
`float[F_Count]` for the eff sums rather than per-call closures. Drop the LINQ `.Average(...)` /
`.Max(...)` calls; keep the **exact same printed numbers** (double accumulation is the faithfulness
guarantee per the audit). Do NOT cache Census across components (different cadences — audit's explicit
DON'T).

**BC / safety (flag, audit #14):** numbers must be bit-identical (use `double` sums / count). This is
the largest single-task diff in the area but is **pure refactor** — verify by hard-diffing one `[LIFE]`
line against the pre-change run with the same seed.

**VERIFY:** compile clean → play with the fixed `seed` (`20260621`). Capture the first post-warmup
`[LIFE]` line; compare field-by-field to a pre-change capture at the same sim time — must match to the
printed precision. `fps` improved on the 8 s log frames (no `[LIFE]` spike). Commit.

---

## Task 10 — Genome-churn pooling: `eff[]` + dead `Ent` pool (safe path) — audit #15

**Subject:** `Pool eff[] + dead Ent records to cut per-birth GC (safe path; full reset + id=nextId++).`

**Files / anchors:** `OceanColony.cs` `Add()` (`156-167`), `MutateEff` (`169-174`), the three death
removals (`587`, `600`, `614`, + Task-7 `615`), `Reproduce` (`743-770`).

**Change (safe wins ONLY — the `EnsureMouth`-shortcut is UNSAFE and out of scope):**
1. **Pool dead `Ent` records.** On each death removal, instead of dropping the `Ent` to GC, push it to
   a `Stack<Ent> entPool`. In `Add()`, pop from `entPool` if available; otherwise `new Ent()`. CRITICAL
   (audit): **fully zero/reset every field** on reuse (pos/energy/genome/eff/vent/home/ventIdx/prox/
   parts/area/carnivory/integrity/density/mouth/bulk/bornTime/intakeThisTick/burnThisTick AND the
   Task-11 morpho fields) **and still assign `id = nextId++`** — a stale field or reused id breaks
   determinism. Write a single `ResetEnt(e)` helper so no field is missed.
2. **Pool `eff[]`.** Return dead creatures' `eff[]` arrays to a `Stack<float[]> effPool` (only if
   length == F_Count); `MutateEff` and `StarterEff`/founder-eff allocate from the pool when possible,
   else `new float[F_Count]`. Zero on reuse before filling.
3. The genome tree itself (`Clone`/`Mutate` in `BodyGraph.cs`) is **left allocating** — the audit's
   "pass nodes to EnsureMouth" pooling is explicitly UNSAFE (stale list / shifted RNG → divergence). Do
   NOT touch `BodyGenome.Mutate`/`Clone`/`EnsureMouth`.

**BC / safety (flag, audit #15):** determinism is the contract. The reused record MUST be value-identical
to a fresh `new Ent{}` except for pooled identity — verify the seed-locked run is unchanged. The RNG
draw order in `Reproduce` (`genome.Mutate → MutateEff → carnivory`) MUST NOT change (pooling touches
allocation, never draw order).

**VERIFY:** compile clean → play with fixed seed. Hard-diff `[LIFE]`/`[METRICS]`/`[BIRTHS]` at matched
sim times against the pre-pool run — **identical** (determinism proof). `get_worst_gc_frames` (or the
F2/F3 GC readout) shows reduced per-birth alloc vs baseline. Commit.

---

## Task 11 — Leg A in `Add()`: cache Morpho shape + form-speed behind `swimGain=0` (BC, ramped)

**Subject:** `Add(): cache Morpho shape fields + agility; form-speed + F_Loco demotion neutral at swimGain=0.`

**Files / anchors:** `OceanColony.cs` `Ent` record (`65-69`), `Add()` (`156-167`, speed line `163`),
header (`Form` block, new); assumes `BodyGenome.Measure() → Morpho` (Area 0). Audit #23 realized here.

**Change:**
1. `Ent` gains cached shape fields (design §5.1): `float fineness, girth, propArea, asymmetry,
   compactness, swimProxy, agility;` (`plan` is Leg-C, an Area-2/Analytics concern — NOT added here;
   only the locomotion-relevant fields land in Area 1).
2. `[Header("Form")]` dials (all default to today's behavior):
   ```csharp
   public float swimGain = 0f;          // ramp from 0; 0 == today's abstract speed exactly
   public float swimBias = 1f;
   public float speedFloor = 0.8f, speedCeil = 2.8f;   // keeps commit 93a4144's anti-collapse floor
   public float agilK = 0.5f;
   ```
   `swimGain01` = `Mathf.Clamp01(swimGain / swimGainMax)` with a `swimGainMax` ramp constant (code
   default, e.g. 1f).
3. `Add()` (`161-163`) — replace the six legacy walks + abstract speed line with the Measure() read +
   the lerp-guarded form speed (design §5.1):
   ```csharp
   var m = g.Measure();
   e.mass=m.mass; e.area=m.area; e.mouth=m.intake; e.bulk=m.bulk; e.density=m.avgDensity; e.parts=m.parts;
   e.fineness=m.fineness; e.girth=m.girth; e.propArea=m.propArea;
   e.asymmetry=m.asymmetry; e.compactness=m.compactness; e.swimProxy=m.swimProxy;
   e.agility = (1f + agilK * m.compactness) * StreamlineOf(m);
   float swimGain01 = Mathf.Clamp01(swimGain / Mathf.Max(1e-3f, swimGainMax));
   float locoCoef = Mathf.Lerp(effBenefit, 0.5f * effBenefit, swimGain01);          // == effBenefit at swimGain=0 (F_Loco demotion, audit #23)
   float locoEff  = 1f + locoCoef * (eff != null ? eff[F_Loco] : 0f);
   float formSpeed = Mathf.Lerp(1f, swimBias + swimGain * e.swimProxy, swimGain01);  // == 1 at swimGain=0
   e.speed = Mathf.Clamp((vent ? riftSpeed : driftSpeed) * locoEff * formSpeed, speedFloor, speedCeil);
   ```
   Add `StreamlineOf(Morpho)` (design §4.3 `streamline = lerp(0.7,1.3, invlerp(1.5,8,fineness))`) as a
   small static helper in `OceanColony` or `BodyGraph` (wherever Area 0 put `Morpho`).

> **Note on the calibrator:** the one-time `SwimCalibrator` (design §4.3, fix M1) and
> `useConstantCalibration` are an **evolution-of-form / Morphology (Area 2)** concern. For Area 1,
> `swimProxy` is consumed as produced by `Measure()`; if Area 0/2 has not shipped the calibrator,
> `swimBias`/`swimGain` are the scale knobs and `swimProxy` is used raw. Flag this cross-area dep in
> the commit body. Do NOT add the K×600-step physics calibrator inside `FixedUpdate` (the M1 hazard).

**BC / safety (flag, design M4 + audit #23):** at `swimGain=0`, `locoCoef==effBenefit` and
`formSpeed==1`, so `e.speed` is **byte-identical to today's line 163** — Phase-2 neutrality holds.
`F_Loco` slot stays inert (NOT reindexed; AnalyticsScreen `eff[3]/eff[6]` + Narrative depend on the
14-slot numbering). `speedFloor=0.8` preserves 93a4144.

**VERIFY:** compile clean → play at `swimGain=0`: `[LIFE]` `m`(mass)/`p`(parts) + Census `avgSpeed`
identical to baseline (Measure() neutrality, leaning on Area-0's hard-diff). Inspect a creature (Alt):
`mouth`/`bulk`/`mass`/`parts` shown match pre-change. Nudge `swimGain`→0.3: Census `avgSpeed` spreads
(streamlined bodies faster); D-count + `Dcur` stable, no extinction. Reset to 0, commit.

---

## Task 12 — Leg A FarTick terms A2/A3/A4 + A1 probe-reach (BC, each dial from 0)

**Subject:** `FarTick form fitness: niche-gated drag-tax A2, two-strategy escape A3, hunt acuity A4, probe-reach A1 (all dials 0).`

**Files / anchors:** `OceanColony.cs` — A1 probe (`648` and `695`); A2 metabolism (`584`); A3 defense
(`611`); A4 hunt (`572/574`). Uses Task-8 `cAcuity`.

**Change (every term is multiply/add around 1, behind its own dial defaulting neutral):**
1. **A4 hunt acuity** (`572`): fold `+ huntAgility * c.agility` into the hunt term (and the matching
   PASS 1b `predPressure` term `517` for symmetry):
   `float hunt = c.carnivory * (0.4f + cPerc + electroKill * c.eff[F_Electro]) + huntAgility * c.agility;`
   (Dial `huntAgility = 0f` → identity.)
2. **A2 niche-gated drag-tax** (`584` metabolism): multiply the burn by
   `(1f + swimCostK * SessileGate(c) * c.propArea * c.genome.swimFreq / Mathf.Max(c.mass, 0.2f))`,
   where `SessileGate(c) = 1f - Sessility(TrophyOf(c.eff), c.carnivory)` (design §5.2/§6, fix C3) — a
   small static mapping: vent rifter / detritus cruiser / photic filterer ≈ sessile (gate≈0 → no tax),
   pelagic hunter ≈ 1 (full tax). Dial `swimCostK = 0f` → identity. **CRITICAL (fix C3):** the gate
   prevents the "shed all fins → converge" attractor; do not tax niches whose optimum is low-propulsion.
3. **A3 two-strategy escape** (`611`): replace `defense = 1 + sizeDefense*c.bulk` with
   `defense = (1f + sizeDefense * c.bulk) * (1f + escapeAgility * c.agility);` — armored OR fast.
   Dial `escapeAgility = 0f` → identity.
4. **A1 probe-reach** (`648` and `695`, both probe lines): add opt-in speed coupling
   `+ reachFromSpeed * (c.speed - 1f)` to the probe radius. Dial `reachFromSpeed = 0f` → identity
   (design fix M2: reach is step-length only unless opted in).

Add the dials to the `[Header("Form")]` block: `swimCostK=0, escapeAgility=0, huntAgility=0,
reachFromSpeed=0`.

**BC / safety (flag, design Phase 3, risk medium):** ramp **one dial at a time** in Task 14, not here.
A2 is niche-gated (fix C3) — verify sessile guilds don't shed structure. A3 is the disruptive axis
(armored AND fast must both persist). Each defaults to identity; commit with all four at 0.

**VERIFY:** compile clean → play with all four dials 0: `[LIFE]`/`[METRICS]` identical to Task-11
baseline. Then smoke-test each dial alone (~90 s each): `huntAgility`→0.5 (pred deaths rise modestly,
no collapse), `swimCostK`→0.3 (no guild collapse; sessile guild stable — fix C3 check),
`escapeAgility`→0.5 (pred deaths fall; both armored + agile lineages persist in Census),
`reachFromSpeed`→2 (no boom). Reset all to 0, commit.

---

## Task 13 — Leg B niche-optima: mean-normalized `formFit` on the repro brake (BC, `formSelectionStrength=0`)

**Subject:** `Leg B: mean-normalized formFit repro bias + exogenous T_niche + niche-recovery floor (strength 0).`

**Files / anchors:** `OceanColony.cs` repro gate (the Task-4 blended gate); the slow timer (`Log()`,
8 s) for `meanRawFit` / `nichePop` / `T_niche` maintenance; `[Header("Form")]` dials.

**Change (design §6, fixes H1/H2):**
1. Dials: `formSelectionStrength = 0f`, `sigma = 0.5f`, `nicheMeanBlend = 0.1f` (small),
   `nicheRecoveryFloor = 30f`. Running accumulators: `float meanRawFit = 1f;` `int[] nichePop;`
   `Vector?/float[] T_niche per (troph, carnBand)` (use a small fixed morphospace vector — fineness,
   bulk/area, propArea, asymmetry — per the design's `formVec`).
2. In the repro gate, multiply the Task-4 `chance` by the mean-normalized, clamped, strength-lerped
   `formFit`, guarded by the niche-recovery floor:
   ```csharp
   float misfit  = MorphoDistance(FormVec(c), T_niche[troph, carnBand]);   // weighted L2
   float raw_i   = Mathf.Exp(-misfit / sigma);
   float formFit = Mathf.Clamp(raw_i / Mathf.Max(meanRawFit, 1e-4f), 0.5f, 1.5f);  // RELATIVE bias, pop-mean ~1 (fix H2)
   formFit = Mathf.Lerp(1f, formFit, formSelectionStrength);                       // strength 0 => identity
   bool floorOK = nichePop[troph] > nicheRecoveryFloor;                            // never fires while a niche recovers (fix H2)
   float chance = Mathf.Lerp(flat, 1f, kBlend) * (floorOK ? formFit : 1f);
   if (c.energy >= reproEnergy && pop.Count < maxCount && rng.NextDouble() < chance) Reproduce(c);
   ```
   Accumulate `raw_i` into a running sum during PASS 2 → refresh `meanRawFit` and `nichePop` on the 8 s
   timer (one accumulator each; off the per-frame path).
3. `T_niche` is **exogenously anchored** (fix H1): compute each niche optimum as the morphospace point
   maximizing that niche's A1/A4 − A2 terms against its food field (closed-form on the cached metrics),
   blended weakly toward the survivor mean: `T_niche ← lerp(T_exogenous, survivorMean, nicheMeanBlend)`
   on the slow timer. The exogenous anchor stops the self-chasing drift loop.

**BC / safety (flag, design Phase 4, fixes H1+H2):** `formFit` is **mean-normalized + clamped** →
total realized births stay governed solely by the `carryingCap`/`kBlend` brake; it **redistributes**
births, never adds or lowers the total budget → no new bust vector. `formSelectionStrength=0` is
identity. `T_niche` exogenous → no drift. The niche-recovery floor is the second guard. Ramp
`formSelectionStrength` only in Task 14.

**VERIFY:** compile clean → play at `formSelectionStrength=0`: `[LIFE]`/`[BIRTHS]` identical to Task-12
baseline; total birth rate unchanged. Ramp `formSelectionStrength`→0.5 for several minutes: Census
shows distinct forms per niche separating into **stable** clusters (not drifting — fix H1); total birth
rate **unchanged** by the term (fix H2 check via `[BIRTHS]`); no extinction over many generations.
Reset to 0, commit. (The morphospace scatter visualization is an Area-3 Analytics task.)

---

## Task 14 — THE single re-tune pass (the only coupled-dial commit)

**Subject:** `Re-tune the data-tier economy: kBlend->1, snow-lag, form selection on; balance yields + senesceRate.`

**Files / anchors:** `OceanColony` serialized dials (set via inspector, then persisted) — no new code,
just the converged dial set + any code-default updates the owner approves.

**Process (the coupled bundle tuned ONCE, per the owner rule):**
1. Ramp `kBlend` 0 → 1 in steps (0.25/0.5/0.75/1.0), each step ~2–3 min, watching `[CAP]` ratios
   converge toward ~1.0 and `[LIFE]` D/R/S + `[BIRTHS]` for any spike. Re-tune `grazeRate` /
   `snowGrazeRate` / `productivityScale` **upward** as needed (yields shifted from standing-stock to
   flux — design §A migration note); watch founder-starvation (the lone-grazer floor protects first
   colonists).
2. Ramp `snowLagBlend` 0 → target; confirm snow tracks plankton with lag and the snow-eater guild stays
   bounded (no recurrence of the snow-eater explosion).
3. Bring `senesceRate` to its target; rebalance yields so equilibrium pop holds (senescence lowers it).
4. Ramp Leg-A cost dials (`swimGain`, `swimCostK`, `escapeAgility`, `huntAgility`, `reachFromSpeed`)
   and `formSelectionStrength` to their targets — **one at a time**, re-checking the economy each time
   (form terms ride the creature side, never the field math, so they shouldn't move K, but verify).
5. Land on the converged dial set; if any code default should change, update it in source.

**BC / safety:** this is the documented single re-tune pass for the coupled economy bundle. Do it
last, after every piece is individually committed and individually verified neutral-at-default. If any
ramp triggers boom-bust, back the offending dial down — every term has a neutral default to fall back to.

**VERIFY:** extended play (10+ min): `[CAP]` per-guild i/m ≈ 1.0 (at K); `[LIFE]` D/R/S stable, no
extinction; `[BIRTHS]` no spike warnings; `[METRICS]` lifespan reflects senescence; Census shows
distinct niche forms (Leg B). Capture the final dial values into the commit body. Commit the converged
economy.

---

## Per-task BC / safety flag summary

| Task | Tag | Safety ramp / note |
|---|---|---|
| 1 | BC infra | inert at `kBlend=0`; arrays + `GrowthAt` exist, unread |
| 2 | CARE | claim loop pre-Move but recomputed each tick (approximate by design); index must match feed site |
| 3 | **BC** | identity at `kBlend=0`; vent + hunt paths untouched |
| 4 | **BC** | identity at `kBlend=0`; the brake that makes the emergent economy K — tune in Task 14 |
| 5 | additive | two per-tick scratch `Ent` fields; logging only |
| 6 | **BC** | identity at `snowLagBlend=0`; snow stays depletable (K = lagged plankton ÷ N) |
| 7 | **BC** | identity at `senesceRate=0`; raises death rate → tune in Task 14; F3 4th slice is Area-3 |
| 8 | CARE | cache AFTER Move only; never from PASS 1b (audit #13 CRITICAL) |
| 9 | refactor | `double` accumulators → bit-identical numbers (audit #14) |
| 10 | CARE | full `ResetEnt` + `id=nextId++`; never touch genome `Mutate`/`EnsureMouth`/draw order (audit #15) |
| 11 | **BC** | identity at `swimGain=0` (`locoCoef==effBenefit`, `formSpeed==1`); F_Loco inert, NOT reindexed (audit #23); `speedFloor=0.8` keeps 93a4144 |
| 12 | **BC** | each dial 0 = identity; A2 niche-gated (fix C3); A3 disruptive (armored OR fast) |
| 13 | **BC** | `formSelectionStrength=0` = identity; `formFit` mean-normalized + clamped + recovery floor (fix H2); `T_niche` exogenous (fix H1) |
| 14 | re-tune | the single coupled-dial pass; every dial has a neutral fallback |

## Cross-area dependencies assumed / handed off

- **Assumed from Area 0 (must exist before Task 1):** `BodyGenome.Measure()→Morpho`, public `F_*` /
  `TraitSchema`, `OceanColony.TrophyOf(float[])`, `OceanColony.InvestSum(float[])`,
  `Narrative.Palatability(...)`, `GridMath.CellOf(...)`.
- **Handed to Area 2 (Morphology):** the one-time `SwimCalibrator` / `useConstantCalibration` (design
  §4.3, fix M1) and `Ent.plan` / `Narrative.PlanCode` / Census 3-key / `WarpTo` 3-key. Area 1 consumes
  `swimProxy` raw (scaled by `swimBias`/`swimGain`) if the calibrator hasn't shipped.
- **Handed to Area 3 (Analytics):** the F3 4th death-cause slice (senescence — data exposed via
  `AgeDiedTotal` in Task 7), the `[CAP]` series surfacing, and the morphospace scatter visualization of
  the Leg-B radiation (Task 13).
