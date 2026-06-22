# Organism Model v2 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax. Design: `2026-06-22-organism-model-v2-design.md`.

**Goal:** Make every body feature earn its keep through a distinct function across two evolvable kingdoms — animals feed via mouths and defend via solid bulk; plankton becomes an evolvable plant kingdom of depth-banded strains competing for light and radiating into named lineages.

**Architecture:** Three phases. **A** rewires animal feeding to `Intake`-port mouths and predation defense to solid `Bulk()` (ends free gigantism) — small, self-contained. **B** restructures `PlanktonField` from a single-strain 2-defense grid into `N×N×B` depth-banded plant strains, each with a full plant trait-vector, sun-driven per-band growth, and niche-local spread → a plant radiation. **C** couples them: grazers eat the band nearest their depth; per-band senescence feeds marine snow.

**Tech Stack:** Unity C#, MonoBehaviour data-tier sim. No physics in this tier. Trait-architecture laws: every trait paired with a field, every trait costs upkeep.

## Global Constraints

- **NO git attribution trailers** (user CLAUDE.md). This environment is **not a git repo** and the standing rule is **commit only when the user asks** — so the per-task "checkpoint" notes below are *not* auto-commits; they mark a verified stopping point.
- **No unit-test harness exists.** Verify at runtime via Coplay MCP: `check_compile_errors` → `play_game` → read `[LIFE]`/`[NAME]` logs + F2 panel → tune dials. (Every prior Life feature was verified this way.)
- **Serialized-field gotcha:** `OceanColony` public fields are serialized in `Assets/Scenes/SampleScene.unity`. Changing a code default for an **existing** public field is INERT at runtime — set it via `set_property` (edit mode) + `save_scene "Scenes/SampleScene"`. **New** public fields and plain-C# class fields (`PlanktonField`, `BodyGenome`) use code defaults. `save_scene` takes a name that becomes `Assets/<name>.unity`, so always pass `Scenes/SampleScene` (not `SampleScene`).
- **Founder-mouth landmine:** after Phase A, every founder genome MUST contain ≥1 `Intake` port or the whole population starves on frame 1. This is the #1 risk.
- **Current working baseline (do not regress):** drifters dominant (~6000), detritivores (~3700), rifters (~230), all coexisting, fps 50 at `maxCount=10000`. Sun-driven plankton + marine snow + pressure-both-ways + carnivory pyramid all working and persisted.
- Render pipeline Forward-only; captures `CopyFrom Camera.main`. LOD invariant: data-tier abstract, physics near-field only.

## File structure

- `Assets/ProceduralWorld/Scripts/Life/BodyGraph.cs` — add `IntakeCapacity()`, `Bulk()`; guarantee a mouth in `Random`; port/gape mutation + `EnsureMouth` in `Mutate`.
- `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — cache `Ent.mouth`/`Ent.bulk`; feeding via mouths; defense via bulk; depth-band grazing; per-band snow; dials.
- `Assets/ProceduralWorld/Scripts/PlanktonField.cs` — restructure to `N×N×B` plant strains (plant `eff[]` per band), sun+depth growth, niche-local spread, band-aware API.
- `Assets/ProceduralWorld/Scripts/Life/Narrative.cs` — `NamePlant(eff)` + plant descriptions.
- `Assets/ProceduralWorld/Scripts/Dashboard.cs` — plant radiation in the Evolution tab; plant readouts.

---

## PHASE A — Animal morphology (size⊥count, mouths → feeding, bulk → defense)

### Task A0: Decouple size from part-count (size = part dimensions; count = structure)

Today a part's dimensions are clamped small (`x≤2.4, y≤0.6, z≤2.2` in `Mutate`), so the ONLY way to get bigger is to **add parts**. That couples size to count — which is the user's objection ("size as the determiner of count doesn't make sense") AND the fps killer (near-field cost = part-count = rigidbodies). Fix: make **size its own free axis** (let parts grow large) so "bigger" enlarges parts instead of adding them. **Count stays freely evolvable** — it should still change for STRUCTURE/FUNCTION (gain a fin, a mouth, an appendage), just not as a size proxy. `EstimateMass`/`Bulk` are volume-based, so bigger parts raise mass/bulk naturally.

**Files:** `BodyGraph.cs` (`Mutate` size clamps + structural rates), `OceanColony.cs` (`MakeAvatar` bodyScale).

- [ ] **Step 1: Let parts grow large (multiplicative size drift + raised clamps).** In `Mutate`, replace the per-part size block:

```csharp
                p.size = new Vector3(
                    Mathf.Clamp(p.size.x + J(r, rate), 0.1f, 2.4f),
                    Mathf.Clamp(p.size.y + J(r, rate), 0.04f, 0.6f),
                    Mathf.Clamp(p.size.z + J(r, rate), 0.2f, 2.2f));
```
with:
```csharp
                float sg = 1f + J(r, rate * 2.5f);   // multiplicative drift -> "bigger" is achieved by ENLARGING the part
                p.size = new Vector3(
                    Mathf.Clamp(p.size.x * sg + J(r, rate * 0.3f), 0.1f, 6f),
                    Mathf.Clamp(p.size.y * sg + J(r, rate * 0.3f), 0.04f, 2.5f),
                    Mathf.Clamp(p.size.z * sg + J(r, rate * 0.3f), 0.2f, 6f));
```

- [ ] **Step 2: Keep part-count freely evolvable — it just stops being the SIZE lever.** Do NOT suppress the structural operators; count should still change for structure/function. **Leave `grow` (0.30), `duplicate-and-diverge` (0.22), and `prune` as-is.** With size now its own axis (Step 1), the everyday "get bigger" mutation enlarges parts (no new rigidbody) instead of adding them, so count drifts only for genuine structural reasons — naturally moderate, not a size-driven runaway. Near-field physics then tracks *real* structural complexity (managed by `maxAvatars`), not gigantism. (Optional, only if a lineage still spams parts after testing: add a mild per-part metabolic surcharge so gratuitous parts cost more than enlarging existing ones — verify in-sim first, don't pre-suppress.)

- [ ] **Step 3: Drop the avatar mass-scale (size is now intrinsic to the parts).** In `MakeAvatar`, the `bodyScale = Mathf.Pow(...mass...)` multiplier now double-counts (parts already encode size). Replace:

```csharp
            float bodyScale = Mathf.Clamp(Mathf.Pow(Mathf.Max(0.05f, e.mass) / 3f, 1f / 3f), 0.5f, 2.5f);   // visible size tracks evolved mass, so big / well-defended bodies look big
            var go = SwimmerBuilder.Develop(e.genome, e.pos, bodyScale, out var sw);   // real articulated physics swimmer -- self-propels, the colony only steers it
```
with:
```csharp
            var go = SwimmerBuilder.Develop(e.genome, e.pos, 1f, out var sw);   // size is intrinsic to the (now larger) parts -> no extra mass-scaling, and mass stays visible
```

- [ ] **Step 4: Compile + verify.** `play_game` a few min. Expected: as lineages enlarge, `[LIFE]` `m` (mass) climbs while `p` (parts) stays LOW/flat (the decoupling). Raise `maxAvatars` back toward 60+ and confirm fps holds even with large-mass creatures (few rigidbodies each). This is the durable fix for the recurring 2 fps.

- [ ] **Step 5 (checkpoint).** Big creatures = few big parts; fps stable at higher `maxAvatars`.

### Task A1: Genome `IntakeCapacity()` + `Bulk()`

**Files:** Modify `BodyGraph.cs` (add two methods + walkers, next to `EstimateMass`/`SurfaceArea` ~line 159-198).

**Interfaces — Produces:** `float BodyGenome.IntakeCapacity()` (Σ Intake-port gape, L²), `float BodyGenome.Bulk()` (Σ segment volume×density).

- [ ] **Step 1: Add the two methods** after `SurfaceArea()`/`AreaWalk` (~line 198):

```csharp
        // Total mouth gape -- only parts flagged as Intake ports feed. An animal eats through mouths, not skin.
        public float IntakeCapacity()
        {
            int parts = 0;
            return IntakeWalk(root, 0, ref parts);
        }
        static float IntakeWalk(PartGene p, int depth, ref int parts)
        {
            if (parts >= 28 || depth > 6) return 0f;
            parts++;
            float m = (p.port == PortMode.Intake) ? Mathf.Max(0.1f, p.size.x) * Mathf.Max(0.1f, p.size.z) : 0f;
            foreach (var c in p.children) { m += IntakeWalk(c, depth + 1, ref parts); if (c.mirror) m += IntakeWalk(c, depth + 1, ref parts); }
            return m;
        }

        // Solid, armored bulk -- only thick Segment parts count (thin Surface plates give no protection),
        // weighted by density. This is what resists predation; a tissue-thin sheet has almost none.
        public float Bulk()
        {
            int parts = 0;
            return BulkWalk(root, 0, ref parts);
        }
        static float BulkWalk(PartGene p, int depth, ref int parts)
        {
            if (parts >= 28 || depth > 6) return 0f;
            parts++;
            float b = (p.type == PartType.Segment)
                ? Mathf.Max(0.08f, p.size.x) * Mathf.Max(0.08f, p.size.y) * Mathf.Max(0.2f, p.size.z) * p.density
                : 0f;
            foreach (var c in p.children) { b += BulkWalk(c, depth + 1, ref parts); if (c.mirror) b += BulkWalk(c, depth + 1, ref parts); }
            return b;
        }
```

- [ ] **Step 2: Compile** (`check_compile_errors`) — expect clean.

### Task A2: Founders get a mouth; mutation evolves mouths

**Files:** Modify `BodyGraph.cs` — `Random` (~line 56-72), `Mutate` (~line 94-142), add `EnsureMouth`.

**Interfaces — Consumes:** `PortMode.Intake`. **Produces:** every `Random()`/`Mutate()` genome has ≥1 Intake port.

- [ ] **Step 1: Guarantee a mouth in `Random`.** In `BodyGenome.Random`, after the `for` loop that adds children (`for (int i = 0; i < n; i++) g.root.children.Add(RandomPart(r, 0));`) and before `return g;`, insert:

```csharp
            EnsureMouth(g, r);   // a founder must be able to feed
```

- [ ] **Step 2: Add port mutation in `Mutate`.** Inside the `foreach (var (p, parent) in nodes)` loop, within the `if (parent != null)` block (after the `p.type` flip line ~116), add:

```csharp
                    if (r.NextDouble() < rate * 0.4) p.port = (p.port == PortMode.Intake) ? PortMode.None : PortMode.Intake;   // grow / lose a mouth
```

- [ ] **Step 3: Keep at least one mouth after mutation.** Just before `return g;` at the end of `Mutate`, insert:

```csharp
            EnsureMouth(g, r);   // mutation must never leave a body unable to feed
```

- [ ] **Step 4: Add the `EnsureMouth` helper** (next to `Collect`, ~line 148):

```csharp
        static void EnsureMouth(BodyGenome g, System.Random r)
        {
            var nodes = new List<(PartGene part, PartGene parent)>();
            Collect(g.root, null, nodes);
            foreach (var (p, _) in nodes) if (p.port == PortMode.Intake) return;   // already has one
            nodes[r.Next(nodes.Count)].part.port = PortMode.Intake;                // otherwise give the body a mouth
        }
```

- [ ] **Step 5: Compile** — expect clean.

### Task A3: Wire feeding to mouths, defense to bulk

**Files:** Modify `OceanColony.cs` — `Ent` fields; `Add`; the three feeding blocks + predation block in `FarTick`; new dials.

**Interfaces — Consumes:** `g.IntakeCapacity()`, `g.Bulk()` (Task A1). **Produces:** `Ent.mouth`, `Ent.bulk`; dials `mouthRef`, `mouthCapMax`.

- [ ] **Step 1: Add `Ent` fields.** In `class Ent` add to the field list:

```csharp
        public float mouth; public float bulk;
```

- [ ] **Step 2: Cache them at birth.** In `Add(...)`, in the `new Ent { ... }` initializer (next to `area = g.SurfaceArea()`), add:

```csharp
                mouth = g.IntakeCapacity(), bulk = g.Bulk(),
```

- [ ] **Step 3: Add dials** near the drifter dials (after `feedAreaRef`):

```csharp
        public float mouthRef = 0.4f, mouthCapMax = 3f;   // mouth gape that yields ~1x feeding; saturation ceiling
```

- [ ] **Step 4: Replace the `feedArea` definition with a mouth factor.** In `FarTick` PASS 2, change:

```csharp
                float feedArea = 0.6f + 0.4f * c.area / feedAreaRef;   // surface bonus, used by both energy bases
```
to:
```csharp
                float feedArea = Mathf.Clamp(c.mouth / mouthRef, 0f, mouthCapMax);   // feeding scales with MOUTH gape, not skin -> no mouth, no food
```

(All three feeding blocks already multiply by `feedArea`, so this rewires photo, chemo, and snow feeding at once.)

- [ ] **Step 5: Defense via bulk.** In the predation-death block, change:

```csharp
                    float defense = 1f + sizeDefense * c.mass;
```
to:
```csharp
                    float defense = 1f + sizeDefense * c.bulk;   // solid bulk armors you; a thin sheet (low bulk) does not
```

- [ ] **Step 6: Show mouth/bulk in the inspector.** In `OnGUI`, extend the `met/feed/loco/det` line:

```csharp
                $"met {e.eff[F_Met]:F2}  feed {e.eff[F_Feed]:F2}  loco {e.eff[F_Loco]:F2}  det {e.eff[F_Detritus]:F2}\n" +
                $"mouth {e.mouth:F2}  bulk {e.bulk:F2}  mass {e.mass:F2}\n" +
```

- [ ] **Step 7: Compile** — expect clean.

### Task A4: Verify Phase A in-sim

- [ ] **Step 1:** `play_game` ~3 min. `get_unity_logs` `[LIFE]`. Expected: population persists (founders can feed — if `D`/`R`/`S` all crash to ~0, the founder-mouth guarantee failed → revisit A2). Drifter mass should **stop runaway gigantism** and show a *range* (inspect several: some low-bulk/flat, some high-bulk). fps 50.
- [ ] **Step 2:** Inspect (hold Left Alt) several creatures: confirm `mouth > 0` on living animals, and that high-`bulk` ones survive predation while low-`bulk` ones are taken. Tune `mouthRef`/`sizeDefense` if feeding too weak / defense too strong.
- [ ] **Step 3 (checkpoint):** Phase A done when the population is stable, sizes are diverse, and feeding clearly depends on mouths. (Commit only if the user asks.)

---

## PHASE B — Plant kingdom (depth-banded evolvable strains)

### Task B1: Restructure `PlanktonField` to `N×N×B` plant strains

This is the largest change. `PlanktonField` becomes a stack of `B` depth bands per column; each cell-band is a plant **strain** carrying a plant trait-vector. Replace the whole file body (keep the namespace + class name so `OceanColony`'s reference compiles, then adapt call sites in B-later/C tasks).

**Files:** Rewrite `PlanktonField.cs`.

**Interfaces — Produces:**
- `PlanktonField(float worldSize, int n, int seed, float capScale, float equatorZ, float poleDistance, int bands, float seaY)`
- `void SetSun(float season, float diel)` (unchanged signature)
- `void Tick(float dt)`
- `int Bands`, `float BandDepth(int b)`, `int BandOf(float depthMeters)`
- band-aware reads: `float DensityAt(float x,float z,int band)`, `ToughAt(...,int band)`, `ToxicAt(...,int band)`, `CapAt(...,int band)`
- `void Deplete(float x,float z,int band,float amount)`
- `int Cells` (= n*n), `int CellOf(float x,float z)`, `int Index(int cell,int band)`
- `float[] Loss` (length `n*n*B`, per cell-band senescence this tick)
- plant trait access for naming: `float[] StrainEff(int cell,int band)`, plus `AverageDensity()`, `AverageTough()`, `AverageToxic()`
- plant trait constants `P_Light=0, P_Structure=1, P_Tough=2, P_Toxic=3, P_Growth=4, P_Disperse=5, P_Count=6`

> **⚠ PERF GUARDRAILS (required — from the 2026-06-22 optimization audit). The illustrative code below is written for clarity; apply ALL of these when implementing or it will re-tank fps (projected ~70M growth-evals/sec + ~10M closure allocs/sec at 256²×3 otherwise):**
> 1. **Flat trait array, not jagged.** Use a single `float[] eff` of length `cb * P_Count` indexed `(cell*b + band)*P_Count + k` — NOT `float[][]` (196k separate heap arrays = cache-hostile + GC). Update `StrainEff` to return a span/copy or take a `(cell,band,k)` accessor.
> 2. **Precompute `RealisedGrowth` once per cell-band into a scratch `float[] rg`** at the top of `Tick`; `SpreadNicheLocal` reads `rg[...]` instead of recomputing it ~7× per cell (incumbent + 6 neighbours).
> 3. **No closures in the spread loop.** Replace the `void Consider(...)` local function with inline comparisons (it captures `best`/`bestCi` → a per-cell-band delegate allocation = catastrophic GC). Compare neighbours with plain `if`s against the `rg` scratch.
> 4. **The field Tick is already throttled** by `OceanColony.fieldTickEvery` (runs every Nth FixedUpdate with scaled dt — added in the optimization pass). Keep that; do NOT call `plankton.Tick` every FixedUpdate.
> 5. **Cut per-cell RNG:** mutate ONE random trait per cell-band per tick (not all `P_Count`), or mutate on a strided subset of cells each tick.
> 6. **Resolution:** default `plantBands = 3`; if fps suffers, drop the horizontal grid 256²→128² (4× fewer cells) — a data-tier food field doesn't need 256².

- [ ] **Step 1: Write the new `PlanktonField.cs`** (apply the guardrails above to this illustrative version — flat `eff[]`, scratch `rg[]`, closure-free spread):

```csharp
using UnityEngine;

namespace ProceduralWorld
{
    // The PLANT kingdom: photosynthetic producers as evolvable STRAINS on an N x N x B grid (B depth bands
    // per column). Each cell-band carries a plant trait-vector (light, structure, tough, toxic, growth,
    // disperse). Growth = sun (latitude x season x diel) x depth-attenuated light x the strain's traits,
    // minus the cost of its defenses/structure. Strains mutate and spread to neighbours ONLY where they are
    // locally fitter (niche-local), so divergent lineages persist -> a plant radiation. Senescence (the
    // ungrazed surplus) is reported per cell-band as marine-snow source.
    public class PlanktonField
    {
        public const int P_Light = 0, P_Structure = 1, P_Tough = 2, P_Toxic = 3, P_Growth = 4, P_Disperse = 5, P_Count = 6;

        readonly int n, b;
        readonly float worldSize, cell, seaY;
        readonly float[] biomass, baseCap, warmRow, seasonW, hemiSign;   // baseCap/warmRow are per-cell (n*n); biomass per cell-band
        readonly float[][] eff;        // [cell*b + band][P_Count] -- the strain's traits
        readonly float[] bandDepth;    // metres below sea for each band
        public readonly float[] Loss;  // per cell-band senescence this tick -> marine snow
        readonly System.Random rng;

        public float baseGrowth = 0.4f, seedRate = 0.06f, lightK = 45f;     // regrowth, recovery, Beer-Lambert depth scale (m)
        public float lightGain = 1.2f, defenseCost = 0.4f, structureCost = 0.25f, growthGain = 0.8f;
        public float mut = 0.03f, disperseSpread = 0.05f;
        public float mortality = 0.03f;     // density-dependent senescence -> snow
        public float capScale = 1f;

        float seasonFac, diel = 1f;

        public int Bands => b;
        public int Cells => n * n;
        public float BandDepth(int band) => bandDepth[Mathf.Clamp(band, 0, b - 1)];
        public int Index(int cellIdx, int band) => cellIdx * b + band;

        public PlanktonField(float worldSize, int n, int seed, float capScale, float equatorZ, float poleDistance, int bands, float seaY)
        {
            this.worldSize = worldSize; this.n = Mathf.Max(8, n); this.b = Mathf.Max(1, bands);
            this.seaY = seaY; this.capScale = capScale; cell = worldSize / this.n;
            rng = new System.Random(seed);
            int cells = this.n * this.n, cb = cells * this.b;
            biomass = new float[cb]; Loss = new float[cb]; eff = new float[cb][];
            baseCap = new float[cells]; warmRow = new float[cells]; seasonW = new float[cells]; hemiSign = new float[cells];
            bandDepth = new float[this.b];
            for (int band = 0; band < this.b; band++) bandDepth[band] = (band + 0.5f) / this.b * 120f;   // 0..120 m across the bands
            float ox = (float)rng.NextDouble() * 1000f, oz = (float)rng.NextDouble() * 1000f;
            const float halfPi = 1.5707963f; float pd = Mathf.Max(poleDistance, 1f);
            for (int z = 0; z < this.n; z++)
            {
                float wz = (z + 0.5f) * cell;
                float latA = (wz - equatorZ) / pd * halfPi;
                float warm = Mathf.Abs(Mathf.Cos(latA)), sw = Mathf.Abs(Mathf.Sin(latA)), hs = Mathf.Sign(wz - equatorZ);
                for (int x = 0; x < this.n; x++)
                {
                    int ci = z * this.n + x;
                    float bloom = Mathf.PerlinNoise(ox + x * 0.05f, oz + z * 0.05f);
                    baseCap[ci] = Mathf.Lerp(0.2f, 1f, bloom) * capScale * warm;
                    warmRow[ci] = warm; seasonW[ci] = sw; hemiSign[ci] = hs;
                    for (int band = 0; band < this.b; band++)
                    {
                        int i = ci * this.b + band;
                        eff[i] = RandomStrain();
                        biomass[i] = baseCap[ci] * 0.4f * BandLight(band);   // seed more where it's bright
                    }
                }
            }
        }

        float[] RandomStrain()
        {
            var e = new float[P_Count];
            e[P_Light] = 0.4f + 0.4f * (float)rng.NextDouble();
            e[P_Growth] = 0.4f + 0.4f * (float)rng.NextDouble();
            e[P_Structure] = 0.1f * (float)rng.NextDouble();
            e[P_Tough] = 0.04f + 0.04f * (float)rng.NextDouble();
            e[P_Toxic] = 0.04f + 0.04f * (float)rng.NextDouble();
            e[P_Disperse] = 0.2f + 0.3f * (float)rng.NextDouble();
            return e;
        }

        float BandLight(int band) => Mathf.Exp(-bandDepth[band] / Mathf.Max(lightK, 1f));   // depth attenuation 0..1

        public void SetSun(float season, float dielDaylight)
        {
            seasonFac = Mathf.Sin(season * 6.2831853f);
            diel = Mathf.Clamp01(dielDaylight);
        }

        int CellOfXZ(float x, float z)
        {
            int ix = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(x, worldSize) / cell), 0, n - 1);
            int iz = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(z, worldSize) / cell), 0, n - 1);
            return iz * n + ix;
        }
        public int CellOf(float x, float z) => CellOfXZ(x, z);
        public int BandOf(float depthMeters)
        {
            float t = Mathf.Clamp01(depthMeters / 120f);
            return Mathf.Clamp(Mathf.FloorToInt(t * b), 0, b - 1);
        }

        // realised growth rate of a strain's traits in a given cell-band's conditions (used for growth AND
        // for niche-local colonisation: a strain only invades where IT would grow faster).
        float RealisedGrowth(float[] e, int ci, int band)
        {
            float seasonMul = Mathf.Clamp(1f + seasonW[ci] * 0.6f * seasonFac * hemiSign[ci], 0.1f, 1.6f);
            float light = warmRow[ci] * seasonMul * Mathf.Lerp(0.7f, 1f, diel) * BandLight(band);   // sun x depth
            float photo = light * (1f + lightGain * e[P_Light]);
            float costs = 1f - defenseCost * (e[P_Tough] + e[P_Toxic]) - structureCost * e[P_Structure];
            return baseGrowth * (1f + growthGain * e[P_Growth]) * photo * Mathf.Max(0.05f, costs);
        }

        public void Tick(float dt)
        {
            for (int ci = 0; ci < n * n; ci++)
                for (int band = 0; band < b; band++)
                {
                    int i = ci * b + band;
                    var e = eff[i];
                    float capB = Mathf.Max(1e-3f, baseCap[ci] * BandLight(band) + 0.05f * baseCap[ci]);   // deeper bands hold less standing crop
                    float g = RealisedGrowth(e, ci, band);
                    float d = biomass[i];
                    float grow = g * d * (1f - d / capB) * dt + seedRate * capB * dt;
                    float senesce = mortality * d * (d / capB) * dt;   // density-dependent surplus -> snow (ungrazed only)
                    d += grow - senesce;
                    Loss[i] = senesce + Mathf.Max(0f, -grow);
                    biomass[i] = Mathf.Clamp(d, 0f, capB);
                    // mutate the strain's traits
                    for (int k = 0; k < P_Count; k++) e[k] = Mathf.Clamp01(e[k] + (float)(rng.NextDouble() - 0.5) * mut * dt);
                }
            SpreadNicheLocal(dt);
        }

        // A neighbour strain colonises this cell-band only if it would grow FASTER here than the incumbent
        // (niche-local) -> divergent lineages coexist instead of one global winner. Cheap: sample the 4
        // horizontal neighbours in the same band + the two adjacent bands.
        void SpreadNicheLocal(float dt)
        {
            for (int z = 0; z < n; z++)
                for (int x = 0; x < n; x++)
                {
                    int ci = z * n + x;
                    for (int band = 0; band < b; band++)
                    {
                        int i = ci * b + band;
                        float mine = RealisedGrowth(eff[i], ci, band) * eff[i][P_Disperse];   // weak incumbents are invadable
                        int bestCi = -1, bestBand = band; float best = mine; 
                        void Consider(int nci, int nb)
                        {
                            int ni = nci * b + nb;
                            float challenge = RealisedGrowth(eff[ni], ci, band) * eff[ni][P_Disperse];
                            if (challenge > best) { best = challenge; bestCi = nci; bestBand = nb; }
                        }
                        Consider(z * n + (x + 1) % n, band); Consider(z * n + (x - 1 + n) % n, band);
                        Consider(((z + 1) % n) * n + x, band); Consider(((z - 1 + n) % n) * n + x, band);
                        if (band + 1 < b) Consider(ci, band + 1);
                        if (band - 1 >= 0) Consider(ci, band - 1);
                        if (bestCi >= 0)
                        {
                            var src = eff[bestCi * b + bestBand]; var dst = eff[i];
                            for (int k = 0; k < P_Count; k++) dst[k] += (src[k] - dst[k]) * disperseSpread * dt;   // strain converges toward the local winner
                        }
                    }
                }
        }

        public float DensityAt(float x, float z, int band) => biomass[CellOfXZ(x, z) * b + Mathf.Clamp(band, 0, b - 1)];
        public float CapAt(float x, float z, int band) { int ci = CellOfXZ(x, z); return baseCap[ci] * BandLight(Mathf.Clamp(band, 0, b - 1)); }
        public float ToughAt(float x, float z, int band) => eff[CellOfXZ(x, z) * b + Mathf.Clamp(band, 0, b - 1)][P_Tough];
        public float ToxicAt(float x, float z, int band) => eff[CellOfXZ(x, z) * b + Mathf.Clamp(band, 0, b - 1)][P_Toxic];
        public float[] StrainEff(int cell, int band) => eff[cell * b + Mathf.Clamp(band, 0, b - 1)];
        public void Deplete(float x, float z, int band, float amount)
        {
            int i = CellOfXZ(x, z) * b + Mathf.Clamp(band, 0, b - 1);
            biomass[i] = Mathf.Max(0f, biomass[i] - amount);
        }

        public float AverageDensity() { float s = 0f; for (int i = 0; i < biomass.Length; i++) s += biomass[i]; return s / biomass.Length; }
        public float AverageTough() { float s = 0f, w = 0f; for (int i = 0; i < biomass.Length; i++) { s += eff[i][P_Tough] * biomass[i]; w += biomass[i]; } return w > 1e-3f ? s / w : 0f; }
        public float AverageToxic() { float s = 0f, w = 0f; for (int i = 0; i < biomass.Length; i++) { s += eff[i][P_Toxic] * biomass[i]; w += biomass[i]; } return w > 1e-3f ? s / w : 0f; }
        public float AverageLight() { float s = 0f, w = 0f; for (int i = 0; i < biomass.Length; i++) { s += eff[i][P_Light] * biomass[i]; w += biomass[i]; } return w > 1e-3f ? s / w : 0f; }
    }
}
```

- [ ] **Step 2: Update the construction call** in `OceanColony.Start` to pass bands + seaY:

```csharp
            plankton = new PlanktonField(sampler.Settings.worldSize, 256, seed + 7, 1f,
                sampler.Settings.equatorZ, sampler.Settings.poleDistance, plantBands, seaY) { baseGrowth = planktonGrowth };
```
Add the dial near the drifter block: `public int plantBands = 3;`. (`baseGrowth` is the new name for the regrowth dial; `planktonGrowth` serialized value still drives it.)

- [ ] **Step 3: Fix the now-broken call sites** so it compiles. Everywhere `OceanColony` calls `plankton.DensityAt(x,z)`, `ToughAt`, `ToxicAt`, `CapAt`, `Deplete`, default to the grazer's band: `int band = plankton.BandOf(seaY - c.pos.y);` then pass `band`. (The proper depth-matched grazing is Task C1; here just pass the band so it builds.) The `preyMass`/`predPressure` arrays index by `plankton.CellOf` (unchanged, horizontal only). `marineSnow.Tick(dt, plankton.Loss)` — `Loss` is now length `n*n*B`; `MarineSnowField` is `n*n` — adapt in Task C2 (for now pass it; `MarineSnowField.Tick` already guards `Min(length)`).

- [ ] **Step 4: Compile** — resolve all signature errors until clean.

### Task B2: Confirm the plant field grows + feeds animals

- [ ] **Step 1:** `play_game` ~2 min. `[LIFE]`: `plkAvg` > 0 and breathing with the sun; animals still feeding (population alive). If animals starve because band grazing reads an empty deep band, verify Step B1.3 band defaulting. Tune `baseGrowth`/`lightK`/`seedRate`.
- [ ] **Step 2 (checkpoint):** plant field alive, animals fed.

### Task B3: Plant naming + radiation census

**Files:** `Narrative.cs` (add `NamePlant`), `OceanColony.cs` (a plant census helper for the HUD).

**Interfaces — Produces:** `Narrative.NamePlant(float[] eff)`, `string Narrative.DescribePlant(float[] eff)`.

- [ ] **Step 1: Add to `Narrative.cs`:**

```csharp
        // Plant strains named by dominant strategy (indices match PlanktonField.P_*).
        public static string NamePlant(float[] e)
        {
            const int Light = 0, Structure = 1, Tough = 2, Toxic = 3, Growth = 4;
            int d = 0; float bestv = e[0];
            for (int i = 1; i < e.Length && i < 5; i++) if (e[i] > bestv) { bestv = e[i]; d = i; }
            string genus = d == Light ? "Heliophyton" : d == Structure ? "Stylophyton" : d == Tough ? "Thoracophyton" : d == Toxic ? "Toxiphyton" : "Tachyphyton";
            string sp = bestv >= 0.5f ? "valida" : "vulgaris";
            return $"{genus} {sp}";
        }
        public static string DescribePlant(float[] e)
        {
            const int Light = 0, Tough = 2, Toxic = 3, Growth = 4;
            if (e[Toxic] > 0.4f) return "toxic bloom";
            if (e[Tough] > 0.4f) return "armored alga";
            if (e[Growth] > 0.6f) return "fast bloomer";
            if (e[Light] > 0.6f) return "light-greedy";
            return "plain plankton";
        }
```

- [ ] **Step 2: Add a plant census** to `OceanColony` (samples the strain grid sparsely for the HUD). Add:

```csharp
        public System.Collections.Generic.List<(string name, float frac)> PlantCensus()
        {
            var map = new System.Collections.Generic.Dictionary<string, float>();
            if (plankton == null) return new System.Collections.Generic.List<(string, float)>();
            int n = plankton.Cells, step = Mathf.Max(1, n / 512);   // sparse sample
            float total = 0f;
            for (int ci = 0; ci < n; ci += step)
                for (int band = 0; band < plankton.Bands; band++)
                {
                    string nm = Narrative.NamePlant(plankton.StrainEff(ci, band));
                    map.TryGetValue(nm, out float v); map[nm] = v + 1f; total += 1f;
                }
            var list = new System.Collections.Generic.List<(string, float)>();
            foreach (var kv in map) list.Add((kv.Key, total > 0 ? kv.Value / total : 0f));
            list.Sort((a, b2) => b2.Item2.CompareTo(a.Item2));
            return list;
        }
```

- [ ] **Step 3: Compile + run.** `[NAME]`/HUD should show ≥2-3 distinct plant genera once strains diverge. (HUD wiring in Task C3.)
- [ ] **Step 4 (checkpoint):** plant radiation present.

---

## PHASE C — Coupling

### Task C1: Depth-matched grazing

**Files:** `OceanColony.cs` — the photo feeding block (+ snow/chemo unaffected by band except photo grazes plant bands).

**Interfaces — Consumes:** `plankton.BandOf`, band-aware `DensityAt`/`Tough`/`Toxic`/`Deplete`.

- [ ] **Step 1:** In the PHOTO feeding block, compute the grazer's band from its depth and graze that band:

```csharp
                if (photo > 0.01f)
                {
                    int band = plankton.BandOf(seaY - c.pos.y);
                    float dens = plankton.DensityAt(c.pos.x, c.pos.z, band);
                    float grazeable = Mathf.Max(0f, dens - planktonRefuge);
                    float crack = Mathf.Clamp01(c.eff[F_Crack]), detox = Mathf.Clamp01(c.eff[F_Detox]);
                    float palat = (1f - plankton.ToughAt(c.pos.x, c.pos.z, band) * (1f - crack))
                                * (1f - plankton.ToxicAt(c.pos.x, c.pos.z, band) * (1f - detox));
                    c.energy += grazeRate * grazeable * palat * photo * fe * feedArea * herb * dt;
                    plankton.Deplete(c.pos.x, c.pos.z, band, grazeImpact * grazeable * palat * photo * feedArea * herb * dt);
                }
```

- [ ] **Step 2:** In `Reproduce`/`Move`, the drifter dispersal-pressure read `plankton.CapAt`/`DensityAt` must pass a band — use `plankton.BandOf(seaY - c.pos.y)`.
- [ ] **Step 3: Compile + run.** Verify drifters at the surface graze the surface band; if a deeper photic grazer exists it eats the deeper living strain. Tune.

### Task C2: Per-band senescence → marine snow

**Files:** `MarineSnowField.cs` (accept per-cell-band loss collapsed to columns) and/or `OceanColony.cs` Tick wiring.

- [ ] **Step 1:** Since `MarineSnowField` is a 2-D column field, sum the plant `Loss` bands into a per-column array before feeding it in. In `OceanColony.FarTick`, replace `marineSnow.Tick(dt, plankton.Loss)` with:

```csharp
            if (marineSnow != null) marineSnow.Tick(dt, ColumnSnowSource());
```
and add the helper (allocates once into a cached `float[] _colSnow`):

```csharp
        float[] _colSnow;
        float[] ColumnSnowSource()
        {
            int cells = plankton.Cells, bands = plankton.Bands;
            if (_colSnow == null || _colSnow.Length != cells) _colSnow = new float[cells];
            var loss = plankton.Loss;
            for (int ci = 0; ci < cells; ci++)
            {
                float s = 0f; int basei = ci * bands;
                for (int band = 0; band < bands; band++) s += loss[basei + band];   // all bands' senescence rains down the column
                _colSnow[ci] = s;
            }
            return _colSnow;
        }
```

(`MarineSnowField` indexing already matches `plankton.CellOf` since both are `n=256` over the same `worldSize`.)

- [ ] **Step 2: Compile + run.** `snow` > 0 and tracks plant productivity; detritivores still fed.

### Task C3: Plant radiation on the F2 panel

**Files:** `Dashboard.cs`.

- [ ] **Step 1:** In `DrawLife`, after the plankton line, add a plant-strain readout:

```csharp
                var plants = colony.PlantCensus();
                if (plants.Count > 0)
                {
                    var top = plants[0];
                    GUI.Label(new Rect(x, y, w, lineH), $"<color=#9be7a0>plants</color>  {plants.Count} strains · top {top.name} {(top.frac * 100f):F0}%", body); y += lineH;
                }
```

- [ ] **Step 2:** In `DrawEvolution`, append a plant section under the animal radiation:

```csharp
            var pc = colony != null ? colony.PlantCensus() : null;
            if (pc != null && pc.Count > 0)
            {
                GUI.Label(new Rect(x, y, w, smH), "<color=#9be7a0><b>PLANTS</b></color>", small); y += smH;
                for (int i = 0; i < pc.Count && i < 6; i++) { GUI.Label(new Rect(x + 16f, y, w - 16f, smH), $"· {pc[i].name}  <color=#9aa6b2>{(pc[i].frac * 100f):F0}%</color>", small); y += smH; }
            }
```

- [ ] **Step 3: Compile + screenshot** the F2 EVOLUTION tab: animals + a PLANTS section with ≥2-3 genera.

### Task C4: Full-integration verification + persist

- [ ] **Step 1:** `play_game` 5+ min. Confirm: three animal guilds + a plant radiation all coexist; vertical structure (surface vs deep strains differ); fps holds at the 10k cap. Read `[LIFE]` for stability over time.
- [ ] **Step 2: Tune dials** (`lightK`, `baseGrowth`, `mut`, `disperseSpread`, `mouthRef`, `sizeDefense`, `plantBands`) until the radiation is diverse and stable and no guild collapses.
- [ ] **Step 3: Persist** the final serialized values: stop → `set_property` any changed `OceanColony` serialized dials → `save_scene "Scenes/SampleScene"`.
- [ ] **Step 4 (checkpoint):** v2 complete. (Commit only if the user asks.)

---

## Self-Review

**Spec coverage:** A1/A2/A3 = animal mouths+bulk (spec A1/A2). B1 = field-strains × depth bands + plant trait-vector + growth + niche-local spread (spec B1-B4). B3 = plant naming/radiation (spec B5). C1 = depth-matched grazing, C2 = per-band senescence→snow (spec C). C3 = HUD plant radiation. Sense-port (spec A3, optional) intentionally deferred — noted, not dropped silently. ✓

**Placeholder scan:** No TBD/TODO; every code step shows full code. The B1 rewrite is complete; B1.3 explicitly lists the call-site fixes needed to compile. ✓

**Type consistency:** Plant trait constants `P_*` defined once in `PlanktonField` and referenced via index in `Narrative.NamePlant` (documented mapping). Band-aware signatures (`DensityAt/ToughAt/ToxicAt/CapAt/Deplete` all take `int band`) are used consistently in C1. `Ent.mouth`/`Ent.bulk` produced in A3, consumed in the same task. `PlantCensus()` produced in B3, consumed in C3. `Loss` length `n*n*B` collapsed to columns in C2 before `MarineSnowField`. ✓

**Risk note (carry into execution):** founder mouths (A2) — if the population dies on frame 1, that's the cause. Plant homogenisation vs no-spread — tune `disperseSpread`. `MarineSnowField` index alignment depends on both grids being `n=256`. The B1 rewrite changes a serialized-construction call (B1.2) — verify `planktonGrowth` still flows to `baseGrowth`.
