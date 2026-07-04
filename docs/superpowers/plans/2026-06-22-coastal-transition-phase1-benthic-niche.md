# Coastal Transition — Phase 1 Implementation Plan (Benthic Niche + Visualization)

> **SUPERSEDED (2026-07-04).** Owner decision: macroscopic plants are **organisms** (`plans/2026-06-26-plant-organism-model.md`), not plankton strains. **Tasks 2 (`P_Structure` cost→benefit) and 3 (`BenthicScatter`) are dropped** — shelf "kelp-ness" and plant rendering now come from the organism model (sessility/tropism genes + its `PlantScatter`). **Only Task 1 (shelf/seabed detection — `IsShelf`/`SeabedY`/`WaterDepthAt`) survives**, folded into the reduced sea→land *field seam* that the plant-model P8 and the animal crossing consume. Do not execute Tasks 2–3.

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Open the drift→root barrier — turn `P_Structure` from a pure cost into a *benefit on the shallow shelf* so rooted benthic plant strains (kelp/seagrass) evolve and win along coasts while phytoplankton stay offshore, and make them visible as standing vegetation on the seabed.

**Architecture:** Pure additions to the existing field-based plant kingdom. `PlanktonField` learns which cells are *shelf* (shallow, lit seabed) from the terrain depth it already samples at init, flips the sign of the structure term there, and seeds shelf cells with structure-investing founders so the niche ignites. A new near-field `BenthicScatter` renders standing plant proxies on shelf seabed around the player, keyed to local biomass × structure (the same near-field, range-culled pattern as the creature avatars). No `P_Count` change, no new traits — `P_Emerge`, tides, current-dispersal and land colonisation are later phases.

**Tech Stack:** Unity (C#), the data-tier `PlanktonField` (plain C# class) + a MonoBehaviour visualizer. Spec: `docs/superpowers/specs/2026-06-22-zone-barrier-breaching-design.md` (Part II.A/B). This is Phase 1 of 4.

## Global Constraints

- **NO git attribution trailers** on any commit (user CLAUDE.md). No `Co-Authored-By`, no "Generated with Claude Code".
- **No unit-test harness** — verify at runtime via the Coplay MCP: `check_compile_errors` → `play_game` → read `[PLANT]`/`[LIFE]` logs → screenshot. No `pytest`.
- **Render pipeline Forward-only** (`PC_RPAsset`); the benthic material must be Forward-compatible (`Universal Render Pipeline/Lit`, as the creature builders use) — invisible under Forward+.
- **`PlanktonField` is a plain C# class** with no scene serialization; its code-default dials apply directly (no inspector round-trip needed). `OceanColony` public fields **are** serialized — but this plan adds none to `OceanColony` that need non-default values.
- **Do not change `P_Count`** in this phase (no new plant trait). The benthic niche reuses `P_Structure` (index 1), which already exists.
- **Coordinate:** the banded `PlanktonField` landed recently; this plan is written against that current file — re-confirm landmark line numbers before editing.

---

## File Structure

- **`Assets/ProceduralWorld/Scripts/PlanktonField.cs`** (modify) — owns the niche. Adds per-cell shelf/seabed capture at init, shelf-aware structure (cost→benefit) in `Tick`, shelf-aware founder structure in `InitStrain`, and cheap index-based accessors + structure readouts for verification and the visualizer.
- **`Assets/ProceduralWorld/Scripts/Life/BenthicScatter.cs`** (create) — near-field visualizer: standing plant proxies on shelf seabed around the player, pooled + range-culled, keyed to biomass × structure, tinted by defense.
- **`Assets/ProceduralWorld/Scripts/Life/OceanColony.cs`** (modify) — build/drive `BenthicScatter` (it owns `plankton` + `viewer`); add the structure readout to the `[PLANT]` log line.

Current landmark anchors (re-confirm before editing):
- `PlanktonField` dials ~32-35; constructor + init loop ~45-85 (samples `sampler.Sample(wx,wz)` → `sm`, sets `ocean[ci]`); `InitStrain` ~87-96; `Tick` growth-cost line ~132; queries/averages ~173-191.
- `OceanColony` builds the field in `Start` ~107; the `[PLANT]` log in `Log()` ~700-701; `haze` build ~348 and the per-frame haze update in `Update` ~239-250 (the pattern `BenthicScatter` mirrors); `viewer` ~214.

---

## Task 1: Shelf + seabed capture in `PlanktonField`

Record, per cell, how deep the water is and where the seabed sits — derived from the terrain the field already samples at init — and expose a shelf test. Foundation for the niche (Task 2) and the visualizer (Task 3).

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/PlanktonField.cs` (fields; constructor init loop; new dial + queries).

**Interfaces:**
- Consumes: the per-cell `WorldSample sm` already fetched in the constructor.
- Produces: `public bool IsShelf(int cell)`, `public float SeabedY(int cell)`, `public float WaterDepthAt(int cell)`, `public float shelfDepth`.

- [ ] **Step 1: Note the `WorldSample` units (CONFIRMED — read carefully)**

`WorldSample` (`WorldSampler.cs:88,92`) exposes `height` (world-space Y, in **metres**) and `waterDepth` (a **normalized 0..1 fraction, NOT metres** — `WorldSampler.cs:198` clamps it 0..1). For an ocean cell `height = -waterDepth * waterDepthScale` (`waterDepthScale = 95`), i.e. the seabed Y in metres below the sea surface (sea level Y = 0). **So shelf depth must come from `height` (metres), never from `waterDepth`** — see Step 3. This is the #1 correctness point in Task 1: using `sm.waterDepth` would make `shelfDepth = 25` flag the entire ocean as shelf.

- [ ] **Step 2: Add the storage fields + dial + queries**

In `PlanktonField.cs`, add to the per-cell `readonly` arrays (next to `baseCap, warmRow, seasonW, hemiSign`, ~line 25):

```csharp
        readonly float[] colDepth, seabedYArr;   // per-cell: water-column depth (m) + world-Y of the seabed (for the benthic niche + visualizer)
```

Add a dial with the others (~line 32-35):

```csharp
        public float shelfDepth = 25f;   // water shallower than this (lit, reachable seabed) is "shelf" -> the benthic niche
```

Allocate them in the constructor where the other per-cell arrays are sized (~line 53):

```csharp
            colDepth = new float[cells]; seabedYArr = new float[cells];
```

Add the public queries near the other accessors (~line 173):

```csharp
        public bool IsShelf(int cell) => cell >= 0 && cell < ocean.Length && ocean[cell] && colDepth[cell] < shelfDepth;
        public float SeabedY(int cell) => seabedYArr[Mathf.Clamp(cell, 0, seabedYArr.Length - 1)];
        public float WaterDepthAt(int cell) => colDepth[Mathf.Clamp(cell, 0, colDepth.Length - 1)];
```

- [ ] **Step 3: Capture depth + seabed in the init loop**

In the constructor's per-cell loop, right after the line that sets `ocean[ci]` (`var sm = sampler.Sample(wx, wz); ocean[ci] = sm.isWater && sm.waterLevel < 2f;`, ~line 72), add:

```csharp
                    seabedYArr[ci] = sm.height;                 // seabed world-Y in metres (negative, below sea level Y=0)
                    colDepth[ci] = Mathf.Max(0f, -sm.height);   // water-column depth in METRES (= waterDepth*waterDepthScale). DO NOT use sm.waterDepth -- it's a 0..1 fraction, so shelfDepth=25 would flag the whole ocean.
```

- [ ] **Step 4: Add a one-shot debug count (temporary)**

At the very end of the constructor (after the loops), add a log so Step 6 can confirm shelves are found:

```csharp
            int shelfN = 0; for (int ci = 0; ci < n * n; ci++) if (IsShelf(ci)) shelfN++;
            Debug.Log($"[PLANT] shelf cells: {shelfN} / {oceanCells} ocean ({(oceanCells > 0 ? 100f * shelfN / oceanCells : 0f):F0}% of sea is shelf)");
```

- [ ] **Step 5: Compile**

Coplay MCP `check_compile_errors`. Expected: clean.

- [ ] **Step 6: Run + verify shelves exist along coasts**

`play_game`. `get_unity_logs` for `[PLANT] shelf cells`. Expected: a non-zero shelf count that's a *minority* of ocean cells (coasts are a fraction of the sea). If `shelfN == 0`, the seabed is everywhere deeper than `shelfDepth` near the sampled grid — raise `shelfDepth` (e.g. 25 → 40) until a sane coastal fraction (~5–25%) appears. If it's ~100%, the world is very shallow — lower `shelfDepth`.

- [ ] **Step 7: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/PlanktonField.cs
git commit -m "Plankton: capture per-cell shelf depth + seabed Y (benthic niche foundation)"
```

---

## Task 2: `P_Structure` cost→benefit on the shelf + ignite the niche

On shelf cells, structure *raises* growth (anchoring) instead of lowering it; offshore it stays a cost. Seed shelf founders with real structure so selection has something to act on, and add readouts so the divergence is observable.

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/PlanktonField.cs` (`InitStrain`; the `Tick` growth-cost line; structure averages).
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (`[PLANT]` log line).

**Interfaces:**
- Consumes: `IsShelf` (Task 1), `P_Structure`, `structureCost`.
- Produces: `public float structCapGain`; `public float AverageStructure()`; `public float ShelfStructure()`; `public float OffshoreStructure()`.

- [ ] **Step 1: Add the shelf-benefit dial**

In `PlanktonField.cs` next to `structureCost` (~line 33):

```csharp
        public float structCapGain = 0.6f;   // shelf only: anchoring lets a strain hold MORE standing crop than the bare cap -> it overshoots the base cap, so it wins the saturation contest (real positive selection). Offshore, structure stays a pure growth-rate cost (structureCost), as before.
```

> **Why a *cap* overshoot, not a growth-*rate* boost** (this is the corrected fix for the adversarial "structure isn't selected" finding): selection (Tick pass 2) copies the strain with the highest **saturation = biomass/capB**. At carrying capacity every viable strain saturates to ~1, so a faster growth *rate* confers no lasting saturation advantage — structure would just random-walk back down. Note also that simply scaling `capB` does NOT help, because `capB` is the denominator of `sat` too (scaling it leaves `sat≈1`). The fix is to let shelf structure raise the **growth ceiling above the base cap while measuring `sat` against the base cap**, so a structured shelf strain reaches `sat > 1` and genuinely out-saturates its neighbours → structure is positively selected on the shelf.

- [ ] **Step 2: Seed shelf founders with structure (`InitStrain`)**

`InitStrain(i)` runs per cell-band during construction, after `colDepth`/`ocean` for that cell are already set (the band loop is nested inside the per-cell loop). Make the starting structure shelf-aware. Replace the structure init line (~line 92):

```csharp
            eff[o + P_Structure] = 0.1f * (float)rng.NextDouble();
```
with:
```csharp
            int ci = i / b;   // cell-band index -> cell
            eff[o + P_Structure] = IsShelf(ci) ? 0.4f + 0.3f * (float)rng.NextDouble()   // shelf founders invest in anchoring -> the benthic niche ignites
                                               : 0.1f * (float)rng.NextDouble();          // open water starts as free-floating phytoplankton
```

- [ ] **Step 3: Shelf cap-overshoot + don't diffuse structure across the coast (`Tick`)**

Leave the growth-cost line (~132) **unchanged** — structure keeps its small growth-rate cost (`structureCost`) *everywhere* (deadweight offshore; a minor cost on the shelf the cap overshoot outweighs).

In `Tick` pass 1, replace the cap / grow / clamp / sat block (~134-141):

```csharp
                    float capB = Mathf.Max(1e-3f, baseCap[ci] * bandLightArr[band] + 0.05f * baseCap[ci]);
                    float d = biomass[i];
                    float grow = g * d * (1f - d / capB) * dt + seedRate * capB * dt;
                    float senesce = mortality * d * (d / capB) * dt;
                    d += grow - senesce;
                    Loss[i] = senesce + Mathf.Max(0f, -grow);
                    biomass[i] = Mathf.Clamp(d, 0f, capB);
                    sat[i] = biomass[i] / capB;
```
with:
```csharp
                    float capB = Mathf.Max(1e-3f, baseCap[ci] * bandLightArr[band] + 0.05f * baseCap[ci]);
                    // shelf: anchoring lets a structured strain hold MORE standing crop than the bare cap (overshoots capB)
                    float capGrow = capB * (1f + structCapGain * eff[o + P_Structure] * (IsShelf(ci) ? 1f : 0f));
                    float d = biomass[i];
                    float grow = g * d * (1f - d / capGrow) * dt + seedRate * capB * dt;
                    float senesce = mortality * d * (d / capGrow) * dt;
                    d += grow - senesce;
                    Loss[i] = senesce + Mathf.Max(0f, -grow);
                    biomass[i] = Mathf.Clamp(d, 0f, capGrow);
                    sat[i] = biomass[i] / capB;   // saturation vs the BASE cap -> a structured shelf strain reaches sat>1 -> wins the pass-2 spread contest -> structure positively selected on the shelf
```

Then in `Tick` pass 2, stop structure diffusing across the shelf↔open-water boundary (which would muddy both niches). Replace the eff-copy (~164-166):

```csharp
                            int od = i * P_Count, os = best * P_Count;
                            float rate = disperseSpread * eff[os + P_Disperse] * dt;
                            for (int kk = 0; kk < P_Count; kk++) eff[od + kk] += (eff[os + kk] - eff[od + kk]) * rate;
```
with:
```csharp
                            int od = i * P_Count, os = best * P_Count;
                            float rate = disperseSpread * eff[os + P_Disperse] * dt;
                            bool cross = IsShelf(i / b) != IsShelf(best / b);   // i and best are cell-band indices; /b -> their cell
                            for (int kk = 0; kk < P_Count; kk++)
                            {
                                float r = (kk == P_Structure && cross) ? 0f : rate;   // structure doesn't bleed shelf<->open water -> crisp niches
                                eff[od + kk] += (eff[os + kk] - eff[od + kk]) * r;
                            }
```

- [ ] **Step 4: Add structure readouts**

Add next to `AverageLight()` (~line 191):

```csharp
        public float AverageStructure() { float s = 0f, w = 0f; for (int i = 0; i < biomass.Length; i++) { s += eff[i * P_Count + P_Structure] * biomass[i]; w += biomass[i]; } return w > 1e-3f ? s / w : 0f; }
        public float ShelfStructure() { float s = 0f, w = 0f; for (int ci = 0; ci < n * n; ci++) { if (!IsShelf(ci)) continue; for (int band = 0; band < b; band++) { int i = ci * b + band; s += eff[i * P_Count + P_Structure] * biomass[i]; w += biomass[i]; } } return w > 1e-3f ? s / w : 0f; }
        public float OffshoreStructure() { float s = 0f, w = 0f; for (int ci = 0; ci < n * n; ci++) { if (!ocean[ci] || IsShelf(ci)) continue; for (int band = 0; band < b; band++) { int i = ci * b + band; s += eff[i * P_Count + P_Structure] * biomass[i]; w += biomass[i]; } } return w > 1e-3f ? s / w : 0f; }
```

- [ ] **Step 5: Print structure split in `OceanColony`'s `[PLANT]` log**

In `OceanColony.Log()`, the `[PLANT]` line (~line 701) appends to its `psb`. Before the final `Debug.Log(psb.ToString())`, append:

```csharp
                psb.Append($" | struct shelf {plankton.ShelfStructure():F2} vs open {plankton.OffshoreStructure():F2}");
```

- [ ] **Step 6: Compile**

`check_compile_errors`. Expected: clean.

- [ ] **Step 7: Run + verify the niche diverges and HOLDS**

`play_game` ~2-4 min (let the field tick + spread settle; fast-forward helps). `get_unity_logs` for `[PLANT] ... struct shelf X vs open Y`. Expected: **shelf structure rises/holds high (≈0.4+) while open-water structure stays low (≈0), and shelf structure does NOT decay over the run** — the cap-overshoot gives it real positive selection, not just a seeded head-start, so watch a few minutes to confirm it's stable rather than a slow seeding-decay artifact. If shelf structure still decays, raise `structCapGain` (0.6 → 1.0) so the `sat>1` advantage is larger; if open-water structure creeps up despite the boundary gate, lower `disperseSpread` slightly.

- [ ] **Step 8: Remove the temporary debug count**

Delete the Task 1 Step 4 `[PLANT] shelf cells` log line (it was one-shot verification; the running split in Step 5 replaces it).

- [ ] **Step 9: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/PlanktonField.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "Benthic niche: P_Structure pays on the shelf (cost->benefit) + shelf founders; phytoplankton stay offshore"
```

---

## Task 3: `BenthicScatter` — standing plants on the shelf seabed

Make the niche visible: around the player, render simple standing plant proxies rooted on shelf seabed, taller/denser where biomass × structure is high, tinted by the strain's defenses — the same near-field, range-culled pattern as the creature avatars.

**Files:**
- Create: `Assets/ProceduralWorld/Scripts/Life/BenthicScatter.cs`.
- Modify: `Assets/ProceduralWorld/Scripts/PlanktonField.cs` (cheap index-based accessors for the visualizer).
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (build + drive `BenthicScatter`).

**Interfaces:**
- Consumes: `PlanktonField` (the new accessors below), `viewer` position, `seaY`.
- Produces: `BenthicScatter` MonoBehaviour with `Init(PlanktonField field)` + `Refresh(Vector3 center)`; `PlanktonField.CellOf`, `CellCenter`, `IsShelf`, `SeabedY`, `Bands`, and new `BiomassCell(cell,band)` / `StructureCell(cell,band)` / `ToughCell` / `ToxicCell`.

- [ ] **Step 1: Add cheap index-based accessors to `PlanktonField`**

Near the other accessors (~line 173), add allocation-free per-index reads (the existing `StrainEffCopy` allocates, so it's unsuitable per-frame):

```csharp
        public float BiomassCell(int cell, int band) => biomass[cell * b + Mathf.Clamp(band, 0, b - 1)];
        public float StructureCell(int cell, int band) => eff[(cell * b + Mathf.Clamp(band, 0, b - 1)) * P_Count + P_Structure];
        public float ToughCell(int cell, int band) => eff[(cell * b + Mathf.Clamp(band, 0, b - 1)) * P_Count + P_Tough];
        public float ToxicCell(int cell, int band) => eff[(cell * b + Mathf.Clamp(band, 0, b - 1)) * P_Count + P_Toxic];
```

- [ ] **Step 2: Create `BenthicScatter.cs`**

```csharp
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Near-field visualization of the benthic niche: standing plant proxies rooted on the shelf seabed around
    // the player, taller/greener where biomass x structure is high. Pooled + range-culled like the creature
    // avatars -- only the cells near the camera get GameObjects; everything else stays pure field data.
    public class BenthicScatter : MonoBehaviour
    {
        public float radius = 160f;       // render shelf cells within this of the player (>= the ~125 m grid pitch, or you'll see only ~1 cell)
        public int maxClumps = 220;       // safety cap on instantiated clumps
        public float showThreshold = 0.12f;   // biomass*structure below this -> no plant here
        public float maxHeight = 6f;      // tallest frond at full biomass
        public float refreshInterval = 0.25f;   // the field changes slowly (ticked every few FixedUpdates) -> rebuild a few Hz, not every frame

        PlanktonField field; float seaY; float _timer;
        readonly MaterialPropertyBlock _mpb = new MaterialPropertyBlock();   // reused -> no per-frame GC (project memory: per-frame MPB alloc is a known GC trap)
        readonly Dictionary<int, Transform> clumps = new();   // keyed by plankton cell index
        readonly HashSet<int> live = new();
        readonly List<int> cull = new();
        static Material _mat;

        public void Init(PlanktonField f, float seaLevelY) { field = f; seaY = seaLevelY; }

        static Material Mat()
        {
            if (_mat == null) _mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            return _mat;
        }

        public void Refresh(Vector3 center)
        {
            if (field == null) return;
            _timer += Time.deltaTime;
            if (_timer < refreshInterval) return;   // throttle: the plant field changes slowly, so don't rebuild every frame
            _timer = 0f;
            float r2 = radius * radius;
            live.Clear();

            // scan plankton cells in a box around the player (cell index from world XZ)
            int step = 1; float cellSize = field.WorldSize / field.GridN;
            int reach = Mathf.CeilToInt(radius / Mathf.Max(cellSize, 1f));
            int cx = field.CellOf(center.x, center.z) % field.GridN;
            int cz = field.CellOf(center.x, center.z) / field.GridN;
            for (int dz = -reach; dz <= reach; dz += step)
                for (int dx = -reach; dx <= reach; dx += step)
                {
                    int ix = ((cx + dx) % field.GridN + field.GridN) % field.GridN;
                    int iz = ((cz + dz) % field.GridN + field.GridN) % field.GridN;
                    int cell = iz * field.GridN + ix;
                    if (!field.IsShelf(cell)) continue;

                    // strongest band in this column
                    float bestBio = 0f, struc = 0f, tough = 0f, toxic = 0f;
                    for (int band = 0; band < field.Bands; band++)
                    {
                        float bio = field.BiomassCell(cell, band);
                        if (bio > bestBio) { bestBio = bio; struc = field.StructureCell(cell, band); tough = field.ToughCell(cell, band); toxic = field.ToxicCell(cell, band); }
                    }
                    float standing = bestBio * struc;
                    if (standing < showThreshold) continue;

                    Vector2 c = field.CellCenter(cell);
                    Vector3 pos = new Vector3(c.x, field.SeabedY(cell), c.y);
                    if ((pos - center).sqrMagnitude >= r2) continue;
                    live.Add(cell);

                    if (!clumps.TryGetValue(cell, out var t))
                    {
                        if (clumps.Count >= maxClumps) continue;
                        t = MakeClump(); clumps[cell] = t;
                    }
                    float h = Mathf.Clamp(standing, 0f, 1f) * maxHeight;
                    t.position = pos + new Vector3(0f, h * 0.5f, 0f);
                    t.localScale = new Vector3(0.5f + 0.4f * struc, Mathf.Max(0.3f, h), 0.5f + 0.4f * struc);
                    Color col = new Color(0.25f, 0.7f, 0.35f);                 // green frond
                    col = Color.Lerp(col, new Color(0.55f, 0.6f, 0.62f), tough); // grey = armored
                    col = Color.Lerp(col, new Color(0.6f, 0.35f, 0.7f), toxic);  // purple = toxic
                    var mr = t.GetComponent<MeshRenderer>();
                    _mpb.Clear(); _mpb.SetColor("_BaseColor", col); mr.SetPropertyBlock(_mpb);   // reused MPB -> no per-frame allocation
                }

            if (clumps.Count > live.Count)
            {
                cull.Clear();
                foreach (var kv in clumps) if (!live.Contains(kv.Key)) cull.Add(kv.Key);
                for (int i = 0; i < cull.Count; i++) { var t = clumps[cull[i]]; if (t != null) Destroy(t.gameObject); clumps.Remove(cull[i]); }
            }
        }

        Transform MakeClump()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);   // a simple tapered frond for v1 (mesh polish later)
            go.name = "Kelp~";
            var col = go.GetComponent<Collider>(); if (col != null) Destroy(col);
            go.GetComponent<MeshRenderer>().sharedMaterial = Mat();
            go.transform.SetParent(transform, true);
            return go.transform;
        }
    }
}
```

- [ ] **Step 3: Expose the two grid scalars `BenthicScatter` needs**

`BenthicScatter` uses `field.WorldSize` and `field.GridN`. Add to `PlanktonField` near `Cells` (~line 40):

```csharp
        public float WorldSize => worldSize;
        public int GridN => n;
```

- [ ] **Step 4: Build + drive `BenthicScatter` from `OceanColony`**

Add a field near `haze` (~line 89):

```csharp
        BenthicScatter benthic;
```

In `Start()`, after `BuildHaze();` (~line 111):

```csharp
            benthic = new GameObject("BenthicScatter").AddComponent<BenthicScatter>();
            benthic.transform.SetParent(transform, false);
            benthic.Init(plankton, seaY);
```

In `Update()`, inside the haze block (right after the haze update, ~line 250), drive it from the same `center`:

```csharp
            if (benthic != null) benthic.Refresh(center);
```

- [ ] **Step 5: Compile**

`check_compile_errors`. Expected: clean. (If `_BaseColor` isn't recognised by the URP/Lit material, it still tints via `color`; the MPB call is harmless.)

- [ ] **Step 6: Run + verify standing plants on the shelf**

`play_game`. Warp the player into a shallow coastal area (use the plant warp: via `execute_script` call `FindFirstObjectByType<ProceduralWorld.Life.OceanColony>().WarpToPlant(name)` for a benthic genus, or fly to a coast where `[PLANT] struct shelf` is high). Expected: green "kelp" fronds standing up from the seabed on shallow shelf cells, taller where biomass is high, **absent in deep open water**, greying/purpling where the strain is armored/toxic. **Check cost with `get_worst_gc_frames` and `get_worst_cpu_frames`, NOT the fps HUD** (project memory: the fps HUD is unreliable and per-frame GC is the exact trap this visualizer must avoid — the reused `_mpb` + the refresh throttle should keep GC flat). Screenshot (render `Camera.main` to a RenderTexture).
Tune: `showThreshold` (more/fewer plants), `maxHeight`, `radius`, `maxClumps`, `refreshInterval`.

- [ ] **Step 7: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/Life/BenthicScatter.cs Assets/ProceduralWorld/Scripts/PlanktonField.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "BenthicScatter: standing plants on the shelf seabed, keyed to biomass x structure (benthic niche made visible)"
```

---

## Self-Review

**Spec coverage (Phase 1 = Part II.A/B):**
- Shelf detection from terrain depth (Part II.A continuous shelf) → Task 1. ✓
- `P_Structure` cost→benefit on shelf + ignition by seeded founders (Part II.B) → Task 2. ✓
- Standing-scatter visualization keyed to structure (Part II.B "visualization") → Task 3. ✓
- *Deferred (later phases):* current-seed dispersal (P2), tides + `P_Emerge` + exposure (P3), land colonisation + strip TreeScatter + land-color (P4), sediment hook. Not in this plan.

**Placeholder scan:** No TBD/TODO; every code step is complete. Verification uses the project's runtime loop. The one external dependency (WorldSample field names) is a confirm-step (Task 1 Step 1), not a placeholder.

**Type consistency:** `IsShelf`/`SeabedY`/`WaterDepthAt` defined in Task 1, consumed in Tasks 2 & 3; `structCapGain` defined Task 2 Step 1, used Step 3; `ShelfStructure`/`OffshoreStructure` defined Task 2 Step 4, used Step 5; `BiomassCell`/`StructureCell`/`ToughCell`/`ToxicCell`/`WorldSize`/`GridN` defined in Task 3 (Steps 1 & 3), consumed by `BenthicScatter`; `BenthicScatter.Init(PlanktonField,float)`/`Refresh(Vector3)` defined Task 3 Step 2, called Task 3 Step 4. The temporary debug log (Task 1 Step 4) is explicitly removed in Task 2 Step 8.

**Scope check:** One barrier (drift→root) + its visualization — self-contained, no `P_Count` change, independently shippable. Good.

---

## Roadmap (later phases — own plans)

- **Phase 2 — Current-seed dispersal:** inject `OceanField` (precomputed per-cell direction), directional biomass+eff seeding that colonises empties along the flow.
- **Phase 3 — Tides + emergence:** tidal oscillation in cradle zones → an exposure field; new `P_Emerge` trait (**`P_Count` 6→7 — full enumeration discipline**) with the above-water light/grazer reward vs desiccation cost; plants poke out of the water.
- **Phase 4 — Land colonisation + bare-land rework:** land cells hostable (gated by `P_Emerge` + land productivity), strip `TreeScatter` vegetation, land greenness driven by the field.

---

## Execution Handoff

Plan complete and saved to `docs/superpowers/plans/2026-06-22-coastal-transition-phase1-benthic-niche.md`. Two execution options:

1. **Subagent-Driven (recommended)** — I dispatch a fresh subagent per task, review between tasks, fast iteration.
2. **Inline Execution** — execute tasks in this session with checkpoints for review.

Which approach?
