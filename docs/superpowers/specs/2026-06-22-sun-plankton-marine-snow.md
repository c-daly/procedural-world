# Sun-Dependent Plankton + Marine Snow Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Couple the ocean's surface and deep into one connected energy column — the sun drives surface plankton productivity (latitude × season × day/night), dead surface biomass and corpses sink as *marine snow*, that detrital rain feeds a new deep detritivore guild, and pressure becomes dangerous in **both** directions so the deep is a true commitment.

**Architecture:** Four interlocking changes to the LOD data-tier ecology in `Assets/ProceduralWorld/Scripts/`. (1) `PlanktonField` carrying capacity becomes a sun-driven function and reports per-cell biomass *loss*. (2) A new `MarineSnowField` (2D column field, plankton-grid-aligned) accumulates that loss + creature deaths, remineralizes as it sinks, and is grazed. (3) `OceanColony` gains a third trophy trait `F_Detritus` (detritivory) paired with the snow field, with its own upkeep, habitat (deep), and seeding — opening a deep "snow-eater" guild. (4) The pressure/integrity model gains a decompression term so deep-adapted bodies are harmed if they rise too shallow, not only if they sink too deep.

**Tech Stack:** Unity (C#), MonoBehaviour data-tier simulation. No physics in this tier (physics is near-field only). Trait-architecture laws apply: every trait is paired with a field and every trait costs upkeep.

## Global Constraints

- **NO git attribution trailers** on any commit (user CLAUDE.md). No `Co-Authored-By`, no "Generated with Claude Code".
- **No unit-test harness exists in this project.** Verification is at runtime, exactly as every prior Life feature was verified: compile-check via the Coplay Unity MCP (`check_compile_errors`), run the sim (`play_game`), read the `[LIFE]`/`[NAME]` log lines (`get_unity_logs`), and screenshot the F2 panel for visual checks. Each task's "verify" steps reflect this, not `pytest`.
- **`F_Count` consistency is load-bearing.** It rises 13 → 14. Every hand-written enumeration of the efficiency vector (the two `invest` sums, the `invAvg` in `Log`, the inspector display, `Narrative` indices, `Dashboard` length guards) must be updated together or per-creature upkeep / naming silently desync.
- **The owner is sensitive to boom-bust instability.** The economy was tuned for flat plankton; sun-coupling must stay *soft* (capacity breathes, never hard-cuts to zero). All new magnitudes are inspector dials so they can be retuned at runtime.
- **Render pipeline is Forward-only**; no new rendering work here, but any capture must `CopyFrom Camera.main`. (See `render-pipeline-forward-only` memory.)
- LOD invariant: data tier is abstract; physics is near-field only. Marine snow is a data field; no per-particle physics.
- **Two current-sim bugs (Task 0) are fixed first** so the new economy is read on a sane population: the data-tier `speed` is a flat 1.5 (swim-eval decoupled), and carnivory has no upkeep so the whole pop saturates to "apex predator".

**File structure (created / modified):**
- Modify `Assets/ProceduralWorld/Scripts/PlanktonField.cs` — sun-driven capacity + per-cell `Loss[]`.
- Create `Assets/ProceduralWorld/Scripts/MarineSnowField.cs` — the detritus field.
- Modify `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — wiring, `F_Detritus`, feeding, habitat, seeding, pressure-both-ways, counts.
- Modify `Assets/ProceduralWorld/Scripts/Life/Narrative.cs` — detritivore guild naming.
- Modify `Assets/ProceduralWorld/Scripts/Dashboard.cs` — F2 panel: detritivore count + snow readouts.

---

### Task 0: Foundation fixes — varied speed + carnivory pyramid (DO FIRST)

Two bugs in the *current* build, fixed before any new feature so the new economy is verified on a sane population. (A) The data-tier `speed` is a flat constant (1.5 drifters / 2.0 rifters) — swim-eval was decoupled; make `speed` reflect evolved `F_Loco` so it varies and evolves. (B) Carnivory has no upkeep and out-pays grazing, so the whole population saturates to "apex predator"; add a metabolic cost to carnivory and lower `predGain` so a trophic pyramid emerges.

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (`Add` speed init ~line 143; `Move` step ~line 502; metabolic burn ~line 423; `predGain` default ~line 31)

**Interfaces:**
- Consumes: existing `eff[F_Loco]`, `effBenefit`, `c.carnivory`, `metabolicRate`.
- Produces: a new `carnUpkeep` dial; `speed` now baked from `F_Loco` (no API change).

- [ ] **Step 1: Make `speed` reflect evolved locomotion**

In `Add` (line ~143), change:

```csharp
                speed = vent ? riftSpeed : driftSpeed   // flat, stable data-tier speed (swim-eval decoupled); the body still physically swims, it just doesn't gate survival yet
```
to:
```csharp
                // data-tier cruising speed reflects evolved locomotion (varies + evolves); near-field bodies still self-propel via real physics
                speed = (vent ? riftSpeed : driftSpeed) * (1f + effBenefit * (eff != null ? eff[F_Loco] : 0f))
```

In `Move` (line ~502), remove the now-redundant `F_Loco` re-application:

```csharp
            float step = c.speed * dt;   // F_Loco is already baked into c.speed at birth
```

- [ ] **Step 2: Carnivory costs upkeep + lower the meat payoff**

Add a dial next to the predation dials (line ~31). Change:

```csharp
        public float carnivoryMut = 0.03f, predGain = 6f, predLethality = 0.5f;   // predation: meat->energy, hunting->mortality
```
to:
```csharp
        public float carnivoryMut = 0.03f, predGain = 3f, predLethality = 0.5f;   // predation: meat->energy, hunting->mortality (predGain lowered so hunting doesn't dominate grazing)
        public float carnUpkeep = 0.6f;   // hunting apparatus + activity: predation is metabolically expensive -> a trophic pyramid, not all-apex
```

In the metabolic burn (line ~423), change:

```csharp
                c.energy -= metabolicRate * c.mass * (metBase + effUpkeep * invest) * pressTax * dt;
```
to:
```csharp
                float carnCost = 1f + carnUpkeep * c.carnivory;   // trait-arch law: every capability costs upkeep -> apex predation must pay its way
                c.energy -= metabolicRate * c.mass * (metBase + effUpkeep * invest) * pressTax * carnCost * dt;
```

- [ ] **Step 3: Compile**

`check_compile_errors`. Expected: clean.

- [ ] **Step 4: Run and verify the pyramid + speed spread**

`play_game` ~3 min. `get_unity_logs` `[LIFE]`: `carn {avg}/{max}` — `avg` should settle well below 0.66 (a pyramid; e.g. 0.1–0.35) with `max` possibly apex but apex a minority. Hold Left Alt and inspect several creatures: diet should read mostly "grazer"/"omnivore", speeds should vary (not all 1.5). If carnivory still saturates, lower `predGain` (→2) or raise `carnUpkeep` (→0.9); if it collapses to all-grazer, ease them back.

- [ ] **Step 5: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "Foundation: data-tier speed reflects evolved locomotion; carnivory costs upkeep (trophic pyramid, not all-apex)"
```

---

### Task 1: Sun-driven plankton capacity + loss reporting

Make plankton productivity track the sun: `cap(x,z,t) = baseCap(x,z) × seasonFactor(lat,season) × diel`. `baseCap` bakes patchiness × `|cos(lat)|` (equatorial belt richer). Season swing scales by `|sin(lat)|` (strong at poles, ~none at equator) and flips by hemisphere. Diel is a *soft* surface-daylight factor (floor 0.7, never zero). Also report per-cell biomass `Loss` (turnover + over-capacity die-off) so Task 2 can source marine snow from it.

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/PlanktonField.cs` (whole class — constructor signature, fields, `Tick`, `CapAt`)
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (`Start` construction ~line 95; `FarTick` ~line 345; add `atmo` field + `Daylight` helper)

**Interfaces:**
- Consumes: `WorldSettings.equatorZ`, `WorldSettings.poleDistance`, `WorldSettings.worldSize`; `Atmosphere.CurrentSeason` (public get), `Atmosphere.timeOfDay` (public float).
- Produces: `PlanktonField(float worldSize, int n, int seed, float capScale, float equatorZ, float poleDistance)`; `PlanktonField.SetSun(float season, float diel)`; `public readonly float[] PlanktonField.Loss` (length `Cells`, per-cell biomass lost this Tick); unchanged `Tick(float dt)`, `DensityAt`, `CapAt`, `Deplete`, `CellOf`, `Cells`, `AverageDensity/Tough/Toxic`.

- [ ] **Step 1: Rewrite `PlanktonField` with sun-driven capacity + `Loss[]`**

Replace the fields, constructor, and `Tick` in `PlanktonField.cs`. New constructor signature adds `equatorZ, poleDistance`; bakes `baseCap` (patch × `|cos lat|`) plus per-cell `seasonW = |sin lat|` and `hemiSign`. Add `SetSun`. `Tick` computes the effective cap per cell and writes `Loss[i]`.

```csharp
public class PlanktonField
{
    readonly int n;
    readonly float worldSize, cell;
    readonly float[] density, baseCap, tough, toxic, seasonW, hemiSign;
    public readonly float[] Loss;        // per-cell biomass lost this Tick (turnover + die-off) -> marine snow
    readonly System.Random rng;
    public float growth = 0.30f;
    public float seedRate = 0.02f;
    public float defenseCost = 0.45f;
    public float defenseSpread = 0.06f;
    public float defenseMut = 0.03f;
    public float mortality = 0.05f;       // steady turnover: a fraction of standing biomass dies each second
    public float seasonAmp = 0.6f;        // seasonal swing depth, scaled per-cell by |sin lat|
    public float dielFloor = 0.7f;        // night productivity floor (cap never drops below this fraction)

    float seasonFac, diel = 1f;           // set each frame via SetSun

    public PlanktonField(float worldSize, int n, int seed, float capScale, float equatorZ, float poleDistance)
    {
        this.worldSize = worldSize; this.n = Mathf.Max(8, n); cell = worldSize / this.n;
        int m = this.n * this.n;
        density = new float[m]; baseCap = new float[m]; tough = new float[m]; toxic = new float[m];
        Loss = new float[m]; seasonW = new float[m]; hemiSign = new float[m];
        rng = new System.Random(seed);
        float ox = (float)rng.NextDouble() * 1000f, oz = (float)rng.NextDouble() * 1000f;
        const float halfPi = 1.5707963f; float pd = Mathf.Max(poleDistance, 1f);
        for (int z = 0; z < this.n; z++)
        {
            float wz = (z + 0.5f) * cell;
            float latA = (wz - equatorZ) / pd * halfPi;
            float warm = Mathf.Abs(Mathf.Cos(latA));    // |cos lat| -> equatorial productivity belt
            float sw = Mathf.Abs(Mathf.Sin(latA));      // seasonality grows toward the poles
            float hs = Mathf.Sign(wz - equatorZ);
            for (int x = 0; x < this.n; x++)
            {
                float bloom = Mathf.PerlinNoise(ox + x * 0.05f, oz + z * 0.05f);
                int i = z * this.n + x;
                baseCap[i] = Mathf.Lerp(0.2f, 1f, bloom) * capScale * warm;   // patchiness x latitude
                density[i] = baseCap[i] * 0.6f;
                seasonW[i] = sw; hemiSign[i] = hs;
                tough[i] = 0.04f + 0.04f * (float)rng.NextDouble();
                toxic[i] = 0.04f + 0.04f * (float)rng.NextDouble();
            }
        }
    }

    // The sun: season 0..1 through the year, diel 0..1 surface daylight (noon=1, night=0). Call before Tick.
    public void SetSun(float season, float dielDaylight)
    {
        seasonFac = Mathf.Sin(season * 6.2831853f);                 // +1 N-summer .. -1 N-winter
        diel = Mathf.Lerp(dielFloor, 1f, Mathf.Clamp01(dielDaylight));
    }

    int Idx(float x, float z)
    {
        int ix = Mathf.FloorToInt(Mathf.Repeat(x, worldSize) / cell);
        int iz = Mathf.FloorToInt(Mathf.Repeat(z, worldSize) / cell);
        ix = Mathf.Clamp(ix, 0, n - 1); iz = Mathf.Clamp(iz, 0, n - 1);
        return iz * n + ix;
    }

    public void Tick(float dt)
    {
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                int i = z * n + x;
                float seasonMul = Mathf.Clamp(1f + seasonW[i] * seasonAmp * seasonFac * hemiSign[i], 0.1f, 1.6f);
                float c = Mathf.Max(1e-3f, baseCap[i] * seasonMul * diel);   // sun-driven effective capacity
                float d = density[i];
                float g = growth * (1f - defenseCost * (tough[i] + toxic[i]));
                float grow = g * d * (1f - d / c) * dt + seedRate * baseCap[i] * dt;
                float die = mortality * d * dt;
                d += grow - die;
                Loss[i] = die + Mathf.Max(0f, -grow);   // turnover + over-capacity die-off -> sinks as snow
                density[i] = Mathf.Clamp(d, 0f, c);

                // defense coevolution (unchanged): the densest neighbour's strain colonizes this cell
                int xe = (x + 1) % n, xw = (x - 1 + n) % n, zn = (z + 1) % n, zs = (z - 1 + n) % n;
                int best = i; float bd = density[i];
                int e = z * n + xe; if (density[e] > bd) { bd = density[e]; best = e; }
                int w = z * n + xw; if (density[w] > bd) { bd = density[w]; best = w; }
                int north = zn * n + x; if (density[north] > bd) { bd = density[north]; best = north; }
                int south = zs * n + x; if (density[south] > bd) { best = south; }
                if (best != i)
                {
                    tough[i] += (tough[best] - tough[i]) * defenseSpread * dt;
                    toxic[i] += (toxic[best] - toxic[i]) * defenseSpread * dt;
                }
                tough[i] = Mathf.Clamp(tough[i] + (float)(rng.NextDouble() - 0.5) * defenseMut * dt, 0f, 1f);
                toxic[i] = Mathf.Clamp(toxic[i] + (float)(rng.NextDouble() - 0.5) * defenseMut * dt, 0f, 1f);
            }
    }

    public float DensityAt(float x, float z) => density[Idx(x, z)];
    public float CapAt(float x, float z) => baseCap[Idx(x, z)];   // steady potential (used for dispersal pressure)
    public float ToughAt(float x, float z) => tough[Idx(x, z)];
    public float ToxicAt(float x, float z) => toxic[Idx(x, z)];
    public int Cells => n * n;
    public int CellOf(float x, float z) => Idx(x, z);
    public void Deplete(float x, float z, float amount) { int i = Idx(x, z); density[i] = Mathf.Max(0f, density[i] - amount); }
    // AverageDensity / AverageTough / AverageToxic: keep exactly as the current file has them.
}
```

(Keep the three `Average*` methods from the current file verbatim — they are unchanged.)

- [ ] **Step 2: Wire the sun in `OceanColony`**

In `OceanColony.cs`, add an `Atmosphere` field next to the other system refs (near `OceanField field;` ~line 64):

```csharp
        Atmosphere atmo;
```

In `Start()`, after `sampler = world.Sampler; seaY = world.seaLevelY;` add:

```csharp
            atmo = FindFirstObjectByType<Atmosphere>();
```

Change the plankton construction (currently line ~95) from:

```csharp
            plankton = new PlanktonField(sampler.Settings.worldSize, 256, seed + 7, 1f) { growth = planktonGrowth };
```
to:
```csharp
            plankton = new PlanktonField(sampler.Settings.worldSize, 256, seed + 7, 1f,
                sampler.Settings.equatorZ, sampler.Settings.poleDistance) { growth = planktonGrowth };
```

At the top of `FarTick`, replace `plankton.Tick(dt);` (line ~345) with:

```csharp
            if (atmo != null) plankton.SetSun(atmo.CurrentSeason, Daylight(atmo.timeOfDay));
            plankton.Tick(dt);
```

Add the helper method (anywhere in the class, e.g. just after `FarTick`):

```csharp
        // Surface daylight 0..1 from the time-of-day clock (noon=1, night=0). timeOfDay: 0 midnight, .25 sunrise, .5 noon.
        static float Daylight(float timeOfDay) => Mathf.Max(0f, Mathf.Sin((timeOfDay - 0.25f) * 6.2831853f));
```

- [ ] **Step 3: Add a latitude/plankton probe to the `[LIFE]` log**

So the sun-coupling is observable, extend the existing `Debug.Log("[LIFE] ...")` line in `Log()` (line ~583). Append to the end of the format string (before the closing `"`):

```
 | plkAvg {plankton.AverageDensity():F2}
```

(It already prints `Dfood {dPlk}/{dCap}` per-drifter; the global average lets you watch the diel/seasonal breathing.)

- [ ] **Step 4: Compile**

Via Coplay MCP `check_compile_errors`. Expected: no errors. (If the Edit tool refuses a long single-line field decl, replace the whole line — known gotcha.)

- [ ] **Step 5: Run and verify the sun drives plankton**

`play_game` for ~60s with time fast-forward (hold T) so a day/season passes. Read `get_unity_logs` for `[LIFE]`. Expected: `plkAvg` rises and falls smoothly (no crash to ~0), and over a year `Dfood` differs by latitude band. Population `D` stays alive (no extinction). If `plkAvg` whiplashes, raise `dielFloor` toward 0.85.

- [ ] **Step 6: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/PlanktonField.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "Plankton productivity is now sun-driven (latitude x season x diel) + reports per-cell loss"
```

---

### Task 2: Marine snow field (the biological pump)

Create `MarineSnowField`: a 2D column field aligned to the plankton grid. It accumulates plankton `Loss` + creature deaths at each column, remineralizes (decays) as it sinks, and can be grazed/depleted. Seeded with a modest starting concentration so the first detritivore founders (Task 3) have something to eat.

**Files:**
- Create: `Assets/ProceduralWorld/Scripts/MarineSnowField.cs`
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (field + `Start` construction; `FarTick` Tick + death injection; `Log`)

**Interfaces:**
- Consumes: `PlanktonField.Loss` (Task 1), `PlanktonField` resolution = 256 (so indices align).
- Produces: `MarineSnowField(float worldSize, int n)`; `Tick(float dt, float[] planktonLoss)`; `Produce(float x, float z, float amount)`; `ConcentrationAt(float x, float z)`; `Deplete(float x, float z, float amount)`; `CellOf`, `Cells`, `Average()`.

- [ ] **Step 1: Create `MarineSnowField.cs`**

```csharp
using UnityEngine;

namespace ProceduralWorld
{
    // Marine snow: the rain of detritus -- dead plankton and dead animals -- sinking from the productive
    // sunlit surface into the dark below. A 2D field, one column per surface cell (aligned to the plankton
    // grid), holding standing detritus. It is PRODUCED at the top (plankton turnover + creature deaths),
    // REMINERALIZED as it sinks (decay), and GRAZED by detritivores. This is the deep's second food base,
    // derived from the sun above -- the biological pump that couples the lit surface to the lightless deep.
    public class MarineSnowField
    {
        readonly int n;
        readonly float worldSize, cell;
        readonly float[] snow;
        public float remin = 0.05f;        // fraction remineralized (lost) per second on the way down
        public float fromPlankton = 0.6f;  // share of plankton turnover that becomes snow
        public float cap = 4f;             // max standing snow per column (bounds it)

        public MarineSnowField(float worldSize, int n)
        {
            this.worldSize = worldSize; this.n = Mathf.Max(8, n); cell = worldSize / this.n;
            snow = new float[this.n * this.n];
            for (int i = 0; i < snow.Length; i++) snow[i] = cap * 0.25f;   // a little standing detritus to start
        }

        int Idx(float x, float z)
        {
            int ix = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(x, worldSize) / cell), 0, n - 1);
            int iz = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(z, worldSize) / cell), 0, n - 1);
            return iz * n + ix;
        }

        // planktonLoss: the plankton field's per-cell turnover THIS tick (already a per-tick amount,
        // same resolution & indexing -> index-aligned). Adds fallout, then remineralizes.
        public void Tick(float dt, float[] planktonLoss)
        {
            int m = Mathf.Min(snow.Length, planktonLoss != null ? planktonLoss.Length : snow.Length);
            for (int i = 0; i < snow.Length; i++)
            {
                float s = snow[i];
                if (i < m) s += fromPlankton * planktonLoss[i];
                s -= remin * s * dt;
                snow[i] = Mathf.Clamp(s, 0f, cap);
            }
        }

        public void Produce(float x, float z, float amount) { int i = Idx(x, z); snow[i] = Mathf.Min(cap, snow[i] + amount); }
        public float ConcentrationAt(float x, float z) => snow[Idx(x, z)];
        public void Deplete(float x, float z, float amount) { int i = Idx(x, z); snow[i] = Mathf.Max(0f, snow[i] - amount); }
        public int Cells => n * n;
        public int CellOf(float x, float z) => Idx(x, z);
        public float Average() { float s = 0f; for (int i = 0; i < snow.Length; i++) s += snow[i]; return s / snow.Length; }
    }
}
```

- [ ] **Step 2: Construct it in `OceanColony.Start` (same resolution as plankton)**

Add a field next to `PlanktonField plankton;` (~line 65):

```csharp
        MarineSnowField marineSnow;
```

In `Start()`, right after the `plankton = new PlanktonField(...)` line:

```csharp
            marineSnow = new MarineSnowField(sampler.Settings.worldSize, 256);
```

(Both use 256, the same `worldSize`, and the same `Repeat/cell` indexing, so `plankton.Loss[i]` maps to `marineSnow` cell `i`.)

- [ ] **Step 3: Tick the snow from plankton loss**

In `FarTick`, immediately after `plankton.Tick(dt);` add:

```csharp
            if (marineSnow != null) marineSnow.Tick(dt, plankton.Loss);
```

- [ ] **Step 4: Sink corpses as snow at the three death sites**

Add a dial near the other drifter dials (e.g. after `planktonGrowth`):

```csharp
        public float snowFromDeath = 0.5f;   // fraction of a corpse's mass that sinks as marine snow
```

At each death `continue` in `FarTick`, inject snow before removing. For starvation (line ~426) and crush (line ~433):

```csharp
                if (c.energy <= 0f) { if (marineSnow != null) marineSnow.Produce(c.pos.x, c.pos.z, c.mass * snowFromDeath); pop.RemoveAt(i); diedSince++; continue; }
```
```csharp
                if (c.integrity <= 0f) { if (marineSnow != null) marineSnow.Produce(c.pos.x, c.pos.z, c.mass * snowFromDeath); pop.RemoveAt(i); diedSince++; crushDiedSince++; continue; }
```

For predation (line ~442), a smaller fraction (most of the body was eaten):

```csharp
                    if (risk > 0f && rng.NextDouble() < risk) { if (marineSnow != null) marineSnow.Produce(c.pos.x, c.pos.z, c.mass * snowFromDeath * 0.3f); pop.RemoveAt(i); diedSince++; predDiedSince++; continue; }
```

- [ ] **Step 5: Add snow to the `[LIFE]` log**

Extend the `[LIFE]` format string (the one edited in Task 1 Step 3), append:

```
 snow {(marineSnow != null ? marineSnow.Average() : 0f):F2}
```

- [ ] **Step 6: Compile + run**

`check_compile_errors` (expect clean). `play_game` ~60s. `get_unity_logs`: `snow` should be > 0 and roughly track `plkAvg` (more snow where/when plankton is productive). It must stay bounded (≤ `cap`=4) and not collapse to 0.

- [ ] **Step 7: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/MarineSnowField.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "Add marine snow field: plankton turnover + corpses sink, remineralize, accumulate in the deep"
```

---

### Task 3: F_Detritus trophy trait + the deep detritivore guild

Add a third energy base `F_Detritus` (detritivory), paired with the snow field, upkeep-costed like every other trait. Detritivores graze marine snow (favoured in the dark deep), live at `detritusDepth` (below the photic zone), are seeded as a founder group, and are classified/counted by dominant trophy.

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (constants; `invest` sums; feeding; `TrophyOf`; `Move`/`FoodHeading`; `SeedColony`; `Reproduce`; counts; tint; inspector; debug seeder)

**Interfaces:**
- Consumes: `MarineSnowField` (Task 2); `F_Count` rises 13 → 14.
- Produces: `OceanColony.Detritivores` (int); `OceanColony.SnowDensity` (float) — consumed by `Dashboard` in Task 5. `TrophyOf(Ent)` private helper (0 photo / 1 chemo / 2 detritus).

- [ ] **Step 1: Add the trait index and bump `F_Count`**

Change line 50 from:

```csharp
        const int F_Met = 0, F_Feed = 1, F_Loco = 2, F_Crack = 3, F_Detox = 4, F_Press = 5, F_Sense = 6, F_Photo = 7, F_Chemo = 8, F_Baro = 9, F_Smell = 10, F_Lateral = 11, F_Electro = 12, F_Count = 13;
```
to:
```csharp
        const int F_Met = 0, F_Feed = 1, F_Loco = 2, F_Crack = 3, F_Detox = 4, F_Press = 5, F_Sense = 6, F_Photo = 7, F_Chemo = 8, F_Baro = 9, F_Smell = 10, F_Lateral = 11, F_Electro = 12, F_Detritus = 13, F_Count = 14;
```

- [ ] **Step 1b: Raise the population cap for the third guild**

A third guild plus the now-populated depth zones need more headroom. Project memory pegs the data tier at ~1000 creatures @ 50fps (the proven ceiling before fps drops); raise to 800 for margin. In the `[Header("Population")]` line (line ~19), change `maxCount = 400` to `maxCount = 800`:

```csharp
        public int sites = 6, driftPerSite = 4, riftPerSite = 3, maxCount = 800, seed = 20260621;
```

(`maxAvatars = 150` — the near-field physics-body cap — stays; only the data-tier total rises. If fps drops below ~45 with all three guilds full, lower `maxCount` toward 600.)

- [ ] **Step 2: Include F_Detritus in both upkeep sums**

In `FarTick`, the `invest` sum (line ~419) — append `+ c.eff[F_Detritus]` before the `;`. In `Log()`, the `invAvg` lambda (line ~572) — append `+ c.eff[F_Detritus]` before the `)` that closes the `Average(...)`. (Both are hand-written enumerations; `AvgEff`/`AvgInvest`/`Census` already loop to `F_Count` and need no change.)

- [ ] **Step 3: Add dials + the `TrophyOf` helper**

Add dials near the drifter block:

```csharp
        public float snowGrazeRate = 5f, snowImpact = 0.05f;   // detritivory: snow -> energy, and how fast it's grazed down
        public float detritusDepth = 130f;                      // the layer detritivores sink to (below the photic zone)
        public int detrPerSite = 2;                             // detritivore founders per site
```

Add the helper (near `Perception`):

```csharp
        // The dominant energy base: 0 photo (sunlit plankton), 1 chemo (vent mat), 2 detritus (marine snow).
        int TrophyOf(Ent c)
        {
            float p = c.eff[F_Photo], ch = c.eff[F_Chemo], d = c.eff[F_Detritus];
            if (ch >= p && ch >= d) return 1;
            if (d >= p && d >= ch) return 2;
            return 0;
        }
```

- [ ] **Step 4: Detritivore feeding on marine snow**

In `FarTick` PASS 2, after the CHEMOSYNTHETIC feeding block (after line ~406) and before the HUNT block, add:

```csharp
                // DETRITAL base -- graze marine snow. It rains everywhere but is the deep's resource: the
                // gate makes detritivory pay off below the photic zone, where there's no sunlight to compete.
                float detr = c.eff[F_Detritus];
                if (detr > 0.01f && marineSnow != null)
                {
                    float snow = marineSnow.ConcentrationAt(c.pos.x, c.pos.z);
                    float dark = Mathf.Clamp01((seaY - c.pos.y) / lightDepth);   // 0 surface .. 1 in the dark
                    float gate = 0.25f + 0.75f * dark;
                    c.energy += snowGrazeRate * snow * gate * detr * fe * feedArea * herb * dt;
                    marineSnow.Deplete(c.pos.x, c.pos.z, snowImpact * snow * gate * detr * feedArea * herb * dt);
                }
```

- [ ] **Step 5: Habitat — route detritivores to the deep snow gradient**

Rewrite `FoodHeading` (lines ~466-483) to a clean 3-way by trophy:

```csharp
        Vector3 FoodHeading(Ent c)
        {
            int troph = TrophyOf(c);
            if (troph == 1 && c.ventIdx >= 0 && food != null)
            {
                Vector3 d = food.Vents[c.ventIdx] - c.pos; d.y = 0f;
                return d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.zero;
            }
            Vector3 p = c.pos;
            float probe = 35f + 60f * Mathf.Clamp01(Perception(c));
            bool hunt = c.carnivory > 0.5f;
            System.Func<float, float, float> sense =
                hunt ? PreyAt : (troph == 2 ? SnowAt : (System.Func<float, float, float>)((xx, zz) => plankton.DensityAt(xx, zz)));
            float best = sense(p.x, p.z); Vector3 dir = Vector3.zero;
            float e = sense(p.x + probe, p.z); if (e > best) { best = e; dir = new Vector3(1, 0, 0); }
            float w = sense(p.x - probe, p.z); if (w > best) { best = w; dir = new Vector3(-1, 0, 0); }
            float nn = sense(p.x, p.z + probe); if (nn > best) { best = nn; dir = new Vector3(0, 0, 1); }
            float ss = sense(p.x, p.z - probe); if (ss > best) { dir = new Vector3(0, 0, -1); }
            if (fieldReady && field != null) { Vector2 cur = field.CurrentAt(p.x, p.z); dir += new Vector3(cur.x, 0f, cur.y) * 0.4f; }
            return dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.zero;
        }

        float SnowAt(float x, float z) => marineSnow != null ? marineSnow.ConcentrationAt(x, z) : 0f;
```

Rewrite `Move` (lines ~487-508) so the target *depth* follows trophy:

```csharp
        void Move(Ent c, float dt)
        {
            int troph = TrophyOf(c);
            Vector3 target;
            if (troph == 1 && c.ventIdx >= 0 && food != null)
            {
                target = food.Vents[c.ventIdx];   // chemotroph holds its vent
            }
            else
            {
                float probe = 35f + 60f * Mathf.Clamp01(Perception(c));
                Vector3 h = FoodHeading(c);
                float ty = (troph == 2) ? seaY - detritusDepth : seaY - photicTarget;   // detritivore: deep; photo: surface
                target = new Vector3(c.pos.x + h.x * probe, ty, c.pos.z + h.z * probe);
            }
            Vector3 to = target - c.pos;
            float step = c.speed * (1f + effBenefit * c.eff[F_Loco]) * dt;
            c.pos = (to.sqrMagnitude > step * step) ? c.pos + to.normalized * step : target;
            c.pos += CurrentVel(c.pos) * dt;
            c.pos.y += Rand((1f - Mathf.Clamp01(c.eff[F_Baro])) * baroWobble) * dt;
            c.pos.y += (neutralDensity - c.density) * buoyancyForce * dt;
            c.pos.y = Mathf.Clamp(c.pos.y, seaY - 320f, seaY - 1f);
        }
```

- [ ] **Step 6: Seed a detritivore founder group**

Add the founder-eff helper next to `VentFounderEff` (line ~132):

```csharp
        float[] DetrFounderEff() { var e = new float[F_Count]; e[F_Detritus] = 1f; e[F_Press] = 0.8f; return e; }   // born deep-adapted for the snow layer
```

In `SeedColony`, inside the `for (int k...)` loop, after the rifter seeding loop, add:

```csharp
                Vector3 mid = new Vector3(v.x, seaY - detritusDepth, v.z);
                for (int i = 0; i < detrPerSite; i++)
                    Add(BodyGenome.Random(rng), mid + new Vector3(Rand(18f), Rand(8f), Rand(18f)), startEnergy, false, Vector3.zero, DetrFounderEff());
```

- [ ] **Step 7: Place dispersing/born detritivores at the right depth**

In `Reproduce` (lines ~539-555), replace the `bool chemo = ...` line and the dispersal placement to be trophy-aware. Replace:

```csharp
            bool chemo = ce[F_Chemo] > ce[F_Photo];   // the CHILD's evolved energy base decides where it belongs
```
with:
```csharp
            int ct = (ce[F_Chemo] >= ce[F_Photo] && ce[F_Chemo] >= ce[F_Detritus]) ? 1
                   : (ce[F_Detritus] >= ce[F_Photo] && ce[F_Detritus] >= ce[F_Chemo]) ? 2 : 0;
            bool chemo = ct == 1;   // a chemotroph belongs at a vent (deep); used for the vent-seeking flag
```

And in the dispersal branch, replace the non-chemo `else` placement:

```csharp
                    else Add(child, new Vector3(dest.x + Rand(20f), seaY - photicTarget, dest.z + Rand(20f)), arriveE, false, Vector3.zero, ce, c.gen + 1, cv, c.speed);
```
with:
```csharp
                    else { float dy = (ct == 2) ? seaY - detritusDepth : seaY - photicTarget; Add(child, new Vector3(dest.x + Rand(20f), dy, dest.z + Rand(20f)), arriveE, false, Vector3.zero, ce, c.gen + 1, cv, c.speed); }
```

(The non-dispersing local birth keeps `c.pos` — the parent is already at the correct depth — so it needs no change.)

- [ ] **Step 8: Count + classify by trophy; expose `Detritivores` and `SnowDensity`**

Replace the `Drifters`/`Rifters` properties (lines ~623-624) with trophy-based counts and add `Detritivores`:

```csharp
        public int Drifters { get { int n = 0; for (int i = 0; i < pop.Count; i++) if (TrophyOf(pop[i]) == 0) n++; return n; } }
        public int Rifters { get { int n = 0; for (int i = 0; i < pop.Count; i++) if (TrophyOf(pop[i]) == 1) n++; return n; } }
        public int Detritivores { get { int n = 0; for (int i = 0; i < pop.Count; i++) if (TrophyOf(pop[i]) == 2) n++; return n; } }
        public float SnowDensity => marineSnow != null ? marineSnow.Average() : 0f;
```

In `Log()`, change the D/R split (lines ~567-568) to trophy and add a snow-eater line. Replace:

```csharp
            var d = pop.Where(c => !c.vent).ToList();
            var r = pop.Where(c => c.vent).ToList();
```
with:
```csharp
            var d = pop.Where(c => TrophyOf(c) == 0).ToList();   // photic
            var r = pop.Where(c => TrophyOf(c) == 1).ToList();   // vent chemo
            var sn = pop.Where(c => TrophyOf(c) == 2).ToList();  // detritivores
```

Append to the `[LIFE]` format string a detritivore count: ` S {sn.Count,3}`.

- [ ] **Step 9: Tint near-field detritivores pale (snow-eaters)**

In `MakeAvatar` (line ~295), replace the `Tint(...)` call:

```csharp
            Color col = e.vent ? new Color(1f, 0.5f, 0.2f) : (TrophyOf(e) == 2 ? new Color(0.82f, 0.85f, 0.92f) : new Color(0.45f, 0.85f, 0.55f));
            Tint(go, col);
```

- [ ] **Step 10: Show detritivory in the inspector**

In `OnGUI`, the `body` string (lines ~266-274), append `det {e.eff[F_Detritus]:F2}` to the trophy/feed line — extend the `met/feed/loco` line:

```csharp
                $"met {e.eff[F_Met]:F2}  feed {e.eff[F_Feed]:F2}  loco {e.eff[F_Loco]:F2}  det {e.eff[F_Detritus]:F2}\n" +
```

- [ ] **Step 11: Add a debug detritivory seeder (parallels `DebugSeedCarnivory`)**

After `DebugSeedCarnivory` (~line 638):

```csharp
        // debug: convert a fraction of the population to detritivores, to watch the snow guild engage at once
        public void DebugSeedDetritivory(float frac, float detr, float press)
        {
            int k = 0;
            for (int i = 0; i < pop.Count; i++)
                if (rng.NextDouble() < frac) { pop[i].eff[F_Detritus] = detr; pop[i].eff[F_Photo] = 0f; pop[i].eff[F_Press] = press; k++; }
            Debug.Log($"[DETR] seeded {k} detritivores (detr {detr}, press {press})");
        }
```

- [ ] **Step 12: Compile + run**

`check_compile_errors` (clean). `play_game` ~3-5 min (the guild needs time). `get_unity_logs`: `S` (detritivore count) should persist > 0; `snow` bounded; `D`/`R` still alive. Confirm detritivores sit deep (their `Dfood` is irrelevant; check via inspector that an `S` creature shows `det > 0` and lives near `detritusDepth`). If detritivores starve out immediately, raise `snowGrazeRate` or `MarineSnowField.cap`.

- [ ] **Step 13: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "Add F_Detritus trophy + deep detritivore guild grazing marine snow"
```

---

### Task 4: Pressure dangerous both ways

Currently the body is only damaged when it goes *too deep* (crush). Add a decompression term: a deep-adapted body (high `F_Press`) is damaged if it rises *too shallow*. Gas-light bodies are fragile at both extremes (implode deep / expand shallow); dense bodies tolerate both but must swim against sinking. This confines each lineage to the pressure band its tolerance + density fit — making the deep (and the detritivore/rifter guilds) a real commitment.

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (the crush block in `FarTick`, lines ~428-433; detritivore founder tuning already set to `F_Press=0.8` in Task 3)

**Interfaces:**
- Consumes: existing `c.integrity`, `c.density`, `c.eff[F_Press]`, `pressure`, `crushMargin`, `crushRate`, `crushHeal`, `densityCrushScale`, `neutralDensity`.
- Produces: no new public API; `crushDiedSince` now also counts decompression deaths (rename the log word).

- [ ] **Step 1: Replace the crush block with a symmetric (both-ways) model**

Replace lines ~428-433:

```csharp
                // PRESSURE CRUSH: past your depth tolerance the body itself fails -- structural damage no amount
                // of feeding can offset. Heals in shallower water; at zero integrity the body implodes.
                float crush = pressure - Mathf.Clamp01(c.eff[F_Press]) - densityCrushScale * (c.density - neutralDensity) - crushMargin;   // dense bodies resist, gas implodes
                if (crush > 0f) c.integrity -= crushRate * crush * dt;
                else if (c.integrity < 1f) c.integrity += crushHeal * dt;
                if (c.integrity <= 0f) { pop.RemoveAt(i); diedSince++; crushDiedSince++; continue; }
```
with:
```csharp
                // PRESSURE IS DANGEROUS BOTH WAYS. Too deep -> the hull is CRUSHED. Too shallow for a
                // deep-adapted body -> it DECOMPRESSES (gas expands, deep-tuned tissues fail). The body is
                // only safe in the pressure band its tolerance + density fit, so the deep is a commitment,
                // not a day trip. Gas-light bodies are fragile at BOTH extremes; dense bodies resist both.
                float tol = Mathf.Clamp01(c.eff[F_Press]);
                float dens = densityCrushScale * (c.density - neutralDensity);
                float crush = (pressure - tol) - dens - crushMargin;    // sank below tolerance
                float decomp = (tol - pressure) - dens - crushMargin;   // rose above the adapted band
                float damage = Mathf.Max(0f, crush) + Mathf.Max(0f, decomp);
                if (damage > 0f) c.integrity -= crushRate * damage * dt;
                else if (c.integrity < 1f) c.integrity += crushHeal * dt;
                if (c.integrity <= 0f) { if (marineSnow != null) marineSnow.Produce(c.pos.x, c.pos.z, c.mass * snowFromDeath); pop.RemoveAt(i); diedSince++; crushDiedSince++; continue; }
```

(Note: this death site already gained the `marineSnow.Produce` in Task 2 Step 4 — keep it; it is shown here for the full replacement.)

- [ ] **Step 2: Relabel the death-cause log word**

In `Log()`, the event message (line ~596) says `crushed by the deep`. Generalize to cover both directions:

```csharp
                if (crushDiedSince > 0) m += $"  ·  {crushDiedSince} lost to pressure";
```

- [ ] **Step 3: Compile + run a both-ways test**

`check_compile_errors` (clean). `play_game`. Then, via the console / a debug hook, confirm both directions bite:
- A surface drifter (`F_Press≈0`) forced deep loses hull (existing behaviour).
- A vent rifter or detritivore (`F_Press≈0.8`) that drifts to the surface loses hull and dies (new behaviour).

Practical check: use the inspector (hold Left Alt) on a deep `S`/`R` creature, note `hull %`. Over minutes, confirm deep lineages stay deep (population doesn't bleed out by wandering up) and that `lost to pressure` events appear in the EVENTS feed. If deep guilds collapse because founders spawn outside their band, widen `crushMargin` (0.15 → 0.22) or lower `detritusDepth`/raise founder `F_Press`.

- [ ] **Step 4: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "Pressure is dangerous both ways: deep-adapted bodies decompress if they rise too shallow"
```

---

### Task 5: Narrative + HUD for the snow guild

Name the detritivore guild (energy base = detritus → *Nivophagus* / *Nivovenator*, the "snow-eaters"), and surface snow + detritivore metrics on the F2 panel so the new niche is legible.

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/Narrative.cs` (`Name` energy-base logic)
- Modify: `Assets/ProceduralWorld/Scripts/Dashboard.cs` (`DrawLife` counts + snow; niche graph third series; species-tip length guard)

**Interfaces:**
- Consumes: `OceanColony.Detritivores`, `OceanColony.SnowDensity` (Task 3).
- Produces: no new API.

- [ ] **Step 1: Detritivore genus in `Narrative.Name`**

In `Narrative.cs`, add `Detritus = 13` to the const list (line 10):

```csharp
        const int Met = 0, Feed = 1, Loco = 2, Crack = 3, Detox = 4, Press = 5, Sense = 6, Photo = 7, Chemo = 8, Detritus = 13;
```

Replace the genus selection in `Name` (lines ~26-28):

```csharp
            int baseE = 0; float pe = eff.Length > Photo ? eff[Photo] : 0f, ce = eff.Length > Chemo ? eff[Chemo] : 0f, de = eff.Length > Detritus ? eff[Detritus] : 0f;
            if (ce >= pe && ce >= de) baseE = 1; else if (de >= pe && de >= ce) baseE = 2;
            bool pred = carnivory > 0.4f;
            string genus = baseE == 1 ? (pred ? "Bathyvenator" : "Bathynectes")
                         : baseE == 2 ? (pred ? "Nivovenator" : "Nivophagus")   // snow-hunter / snow-eater of the deep
                         : (pred ? "Pelagovenator" : "Pelagodon");
```

(The `vent` local and its use are replaced by `baseE`; `Dominant`/`Epithet` for the species half are unchanged.)

- [ ] **Step 2: Detritivores + snow on the LIFE tab**

In `Dashboard.cs` `DrawLife` (lines ~177-194), add the detritivore count to the niche line and snow to the plankton line. Replace the first label line:

```csharp
            int surf = colony != null ? colony.Drifters : 0, deep = colony != null ? colony.Rifters : 0, snowEat = colony != null ? colony.Detritivores : 0;
            float avgE = colony != null ? colony.AvgEnergy : 0f;
            float dm = colony != null ? colony.DrifterMass : 0f, rm = colony != null ? colony.RifterMass : 0f;
            GUI.Label(new Rect(x, y, w, lineH), $"<color=#8cffa6>drifters {surf}  m{dm:F1}</color>    <color=#ff9e4d>rifters {deep}  m{rm:F1}</color>    <color=#d2d8e2>snow-eaters {snowEat}</color>", body); y += lineH;
            GUI.Label(new Rect(x, y, w, lineH), $"energy <b>{avgE:F1}</b>", body); y += lineH + 4f;
```

And the plankton line (line ~192) — append snow:

```csharp
                GUI.Label(new Rect(x, y, w, lineH), $"plankton  density {colony.PlanktonDensity:F2}  tough {colony.PlanktonTough:F2}  toxic {colony.PlanktonToxic:F2}    <color=#d2d8e2>snow {colony.SnowDensity:F2}</color>", body); y += lineH;
```

- [ ] **Step 3: Plot detritivores as a third niche series**

In `Dashboard.cs`: add `sSnowSeries` to the `Series` declarations (line ~30):

```csharp
        Series sAlive, sSurf, sDeep, sSnowSeries, sEnergy;
```
Initialize it in `Start` (line ~48), alongside the others:

```csharp
            sAlive = new Series(50); sSurf = new Series(50); sDeep = new Series(50); sSnowSeries = new Series(50); sEnergy = new Series(2f);
```
Push it in `Update` (after `sDeep.Push(...)`, line ~71):

```csharp
                sSnowSeries.Push(colony.Detritivores);
```
Add it to the niche redraw (line ~78):

```csharp
            Redraw(texNiche, niche, (sSurf, new Color(0.5f, 1f, 0.6f), popMax), (sDeep, new Color(1f, 0.62f, 0.3f), popMax), (sSnowSeries, new Color(0.82f, 0.85f, 0.92f), popMax));
```
Update the graph caption (line ~184):

```csharp
            DrawGraph(ref y, x, w - 24f, graphH, "<color=#8cffa6>drifters</color> / <color=#ff9e4d>rifters</color> / <color=#d2d8e2>snow</color>", texNiche);
```

- [ ] **Step 4: Widen the species-tip eff guard**

In `DrawSpeciesTip` (line ~224), the guard `eff.Length < 13` is now satisfied by length 14, but make it explicit and safe:

```csharp
            var eff = s.avgEff; if (eff == null || eff.Length < 14) return;
```

- [ ] **Step 5: Compile + run + screenshot**

`check_compile_errors` (clean). `play_game` ~3-5 min. Open F2 → LIFE tab: confirm `snow-eaters N`, `snow X.XX`, and a third pale line in the niche graph. F2 → EVOLUTION: confirm `Nivophagus`/`Nivovenator` genera appear once detritivores establish. Screenshot both tabs (capture cam must `CopyFrom Camera.main` — Forward pipeline).

- [ ] **Step 6: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/Life/Narrative.cs Assets/ProceduralWorld/Scripts/Dashboard.cs
git commit -m "Name the snow-eater guild (Nivophagus/Nivovenator) + surface snow/detritivores on the F2 panel"
```

---

## Self-Review

**Spec coverage:**
- "Plankton sun-dependent (insolation-scaled capacity: latitude × season × soft day/night)" → Task 1. ✓
- "Marine snow fed by plankton fallout + creature death; sinks/remineralizes" → Task 2 (plankton `Loss` + corpse `Produce` at all death sites; `remin` decay). ✓
- "New `F_Detritus` trait paired with the snow field, upkeep-costed, opening a deep guild" → Task 3 (index, both upkeep sums, feeding, habitat, seeding, counts). ✓
- "Pressure dangerous both ways" → Task 4 (crush + decompression). ✓
- Legibility (naming + HUD) → Task 5. ✓

**Placeholder scan:** No TBD/TODO/"handle edge cases"; every code step shows full code. ✓

**Type consistency:** `F_Count = 14` set in Task 3 Step 1; both hand-written upkeep sums updated (Step 2). `TrophyOf` defined once (Task 3 Step 3) and reused by feeding/heading/move/counts/tint. `Narrative` mirrors the trophy argmax independently (it has its own indices; intentional — `Narrative` never imports `OceanColony`). `Detritivores`/`SnowDensity` produced in Task 3, consumed in Task 5. Death-site `marineSnow.Produce` is introduced in Task 2 and the crush site is re-shown intact in Task 4 (no double-add — same single statement). ✓

**Risk note (carry into execution):** the economy was balanced for flat plankton. Watch for (a) diel whiplash → raise `dielFloor`; (b) detritivore starvation at start → raise `snowGrazeRate`/`cap`; (c) deep guilds bleeding out via pressure-both-ways → widen `crushMargin`. All are runtime dials; tune, don't rearchitect.
