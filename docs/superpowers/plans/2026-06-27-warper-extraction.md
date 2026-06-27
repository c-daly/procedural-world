# Warper (observer-mobility) Extraction Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Extract the world-warp / observer-teleport responsibility out of the `OceanColony` God-class into a dedicated `Warper` unit, built on a reusable `PlaceAt(mover, standPos, lookAt)` move primitive. The extraction (Tasks 0–2) is behavior-preserving (the `[LIFE]` census stays byte-identical) and keeps `OceanColony`'s public `WarpTo*` forwarders so existing `AnalyticsScreen` callers are untouched. Then (Task 3) add one new capability on the same primitive: **click a spot on the F3 SPATIAL map to warp there** — to that world XZ, keeping current altitude.

**Architecture:** `Warper` owns the teleport: a reusable `PlaceAt` primitive (CharacterController-toggle move-a-transform-to-a-point, optionally facing a look-target) plus the query+warp API (`WarpToEnt`/`WarpToId`/`WarpTo`/`WarpToGenus`/`WarpToSpecies`/`WarpToPlant`). It reads the colony state it needs through a tiny `IWarpHost` seam (population, naming, `nearRadius`, a plant stand-point resolver); it finds the `FirstPersonController` itself. `OceanColony` becomes the `IWarpHost` and forwards its existing public `WarpTo*` methods to `_warper`. This is the third A0 inert extraction (after `ColonyAvatars`), part of the **observer-mobility** surface — the sibling of the `FirstPersonController` (free movement: WASD / Shift-sprint / double-tap-Space fly), which is **out of scope** here.

**Tech Stack:** Unity (C#), namespace `ProceduralWorld.Life`. No new packages. Runtime verification via the Coplay Unity MCP (`check_compile_errors`, `play_game`, `get_unity_logs`, `stop_game`) + the committed golden-master determinism test (`846ab3e`).

## Global Constraints

Copied from the roadmap synthesis (`docs/superpowers/specs/2026-06-26-simulation-roadmap-synthesis-design.md` §4) — every task obeys these:

- **Augment, don't rewrite.** This is a pure relocation: the warp operations and their order do not change, only their home. The `[LIFE]` census must stay **byte-identical**.
- **Seeded determinism is a hard contract.** `Warper` draws **zero** simulation RNG (`rng`/`navRng`) and never mutates `Ent` simulation state — it only moves a `Transform` and reads `pop`. So it cannot perturb draw-order. The regression oracle is the committed golden-master PlayMode test (`GoldenMasterDeterminismTests`, golden at `Assets/ProceduralWorld/Tests/Golden/life-census.seed20260621.golden.txt`).
- **Verification:** `check_compile_errors` (stopped) → run the golden test → green → `play_game` for the manual warp behavior check → `stop_game` → commit. Small, individually-verifiable commits.
- **Single source of truth.** `OceanColony` keeps its existing public `WarpTo*` signatures (as forwarders) so the 7 `AnalyticsScreen` call-sites are not touched. The internal teleport lives in exactly one place (`Warper.PlaceAt`).
- **Forward-only render; no git attribution trailers** (owner CLAUDE.md). `Warper` is an `internal` plain class (not a `MonoBehaviour`), matching `ColonyAvatars`/`Ent` and visible to the test assembly via the existing `InternalsVisibleTo`.

## Scope & deferral

- **In scope:** the `WarpTo*` teleport API + the reusable `PlaceAt` primitive → `Warper` (Tasks 0–2, byte-identical), **plus** a new `WarpToPosition(worldX, worldZ)` on the same primitive wired to a click on the F3 SPATIAL map (Task 3, additive feature — keeps current altitude).
- **Out of scope (explicit):** the `FirstPersonController` free-movement (WASD / `sprintSpeed=22` / double-tap-Space fly `flyBoost=2.4×` / swim) — it already provides "move very quickly" and is its own component; the owner chose **"warp + move-primitive only."** If fast-travel speed ever needs tuning, that is a separate change to `FirstPersonController`, not this plan.
- **Reuse seam left open (YAGNI, not built):** `PlaceAt(Transform, …)` is deliberately general so a later caller can move *other* things (the camera rig, eventually an agent body). No such caller is added now.

---

## Task 0 — Pre-flight gate (no commit)

**Subject:** verify-only gate.

**Re-confirm anchors against live source** (line numbers as of 2026-06-27; update this plan if drifted):
- `OceanColony.cs`: class decl `public class OceanColony : MonoBehaviour, IAvatarHost` (~`:288`); `fpc` field (`:309`, stays — the inspector still uses it); `Start()` subsystem construction (`_avatars = new ColonyAvatars(...)` at `:374`); `WarpToEnt` (`:2683`, private); `WarpTo(genus,species)` (`:2702`); `WarpToId` (`:2718`); `WarpTo(genus,species,plan)` (`:2731`); `WarpToPlant` (`:2825`); `WarpToGenus` (`:2910`); `WarpToSpecies` (`:2923`); `GenusNameOf` (`:2937`, private — **stays**, exposed via the seam); `PlantCensusCached`, `plankton`, `seaY`, `nearRadius` fields (used by the plant resolver, **stay**).
- `AnalyticsScreen.cs`: the 7 warp call-sites (`:1340 WarpToSpecies`, `:1365 WarpToPlant`, `:1497 WarpToId`, `:1674 WarpToId`, `:1682 WarpToSpecies`, `:1727 WarpToId`, `:1838 WarpToPlant`) — these call `colony.WarpTo*` and must keep compiling unchanged.
- `Warper`-adjacent: `ColonyAvatars.cs` shows the established `internal` plain-class + host-interface pattern; `FirstPersonController` has a `CharacterController` (the toggle target).

**VERIFY:**
- [ ] **Step 1:** `check_compile_errors` → clean on the current tree.
- [ ] **Step 2:** Run `GoldenMasterDeterminismTests` (Test Runner → PlayMode) → **green** (establish the byte-identical baseline this extraction must preserve).
- No commit.

---

## Task 1 — Create `Warper` + `IWarpHost` (the unit, not yet wired)

**Subject:** `Warper: world-teleport unit + reusable PlaceAt primitive (IWarpHost seam); not yet wired.`

**Files:**
- Create: `Assets/ProceduralWorld/Scripts/Life/Warper.cs`

**Interfaces:**
- Consumes (from Task 2's `OceanColony : IWarpHost`): `List<Ent> Pop { get; }`, `float NearRadius { get; set; }`, `string FullNameOf(Ent)`, `string GenusNameOf(Ent)`, `bool TryPlantStandPoint(string name, out Vector3 standPos, out int band)`.
- Produces (Task 2 calls these): `Warper(IWarpHost host)`; `void PlaceAt(Transform mover, Vector3 standPos, Vector3? lookAt = null)`; `bool WarpToId(int id)`; `bool WarpTo(string genus, string species)`; `bool WarpTo(string genus, string species, int plan)`; `bool WarpToGenus(string genus)`; `bool WarpToSpecies(string genus, int plan)`; `bool WarpToPlant(string name)`.

- [ ] **Step 1: Create `Warper.cs` with the seam + the moved logic.**

```csharp
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // What Warper reads from the colony. Kept tiny + read-mostly: population to scan, naming for the
    // [WARP] log + name matching, nearRadius (WarpToPlant bumps it so the destination instantiates bodies),
    // and a plant stand-point resolver (keeps the plant-census/plankton lookup inside OceanColony so Warper
    // stays decoupled from those types).
    internal interface IWarpHost
    {
        List<Ent> Pop { get; }
        float NearRadius { get; set; }
        string FullNameOf(Ent e);
        string GenusNameOf(Ent e);
        // Resolve a clicked plant strain name to an in-ocean stand point (just under the surface above its
        // cell). Returns false if the name isn't in the current plant census.
        bool TryPlantStandPoint(string name, out Vector3 standPos, out int band);
    }

    // The observer-mobility / world-teleport utility. Today its only consumer is the player warping to
    // analytics targets (genus / species / plant / outlier row clicks); PlaceAt is deliberately general so
    // other things (camera rig, an eventual agent body) can be moved later with no rewrite. Moved out of
    // OceanColony 2026-06-27 (A0 inert extraction, sibling of ColonyAvatars). PURE NAVIGATION: draws no
    // simulation rng and mutates no Ent state, so the [LIFE] census (and the golden master) is unaffected.
    internal class Warper
    {
        readonly IWarpHost _host;
        FirstPersonController _fpc;
        // The body we move. Found lazily (same pattern the old WarpToEnt used); it's the single scene FPC.
        FirstPersonController Fpc => _fpc != null ? _fpc : (_fpc = Object.FindFirstObjectByType<FirstPersonController>());

        public Warper(IWarpHost host) { _host = host; }

        // --- The reusable primitive ---
        // Teleport `mover` to `standPos`; if `lookAt` is given, yaw to face it (flattened to horizontal).
        // A CharacterController overrides direct transform writes, so it is toggled off across the move
        // (exactly as the original WarpToEnt/WarpToPlant did).
        public void PlaceAt(Transform mover, Vector3 standPos, Vector3? lookAt = null)
        {
            if (mover == null) return;
            var cc = mover.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            mover.position = standPos;
            if (lookAt.HasValue)
            {
                Vector3 look = lookAt.Value - standPos; look.y = 0f;
                if (look.sqrMagnitude > 1e-3f) mover.rotation = Quaternion.LookRotation(look);
            }
            if (cc != null) cc.enabled = true;
        }

        // Fly the player to a few metres back from a creature, facing it. (Was OceanColony.WarpToEnt.)
        void WarpToEnt(Ent c)
        {
            var fpc = Fpc;
            if (fpc != null) PlaceAt(fpc.transform, c.pos + new Vector3(0f, 1f, -12f), c.pos);
            // No nearRadius inflation: the player lands ~12 m from the target, well within nearRadius, so it
            // instantiates normally. (Permanently inflating it crowded the view to 200+ bodies and broke inspection.)
            Debug.Log($"[WARP] -> {_host.FullNameOf(c)} at ({c.pos.x:F0},{c.pos.y:F0},{c.pos.z:F0})");
        }

        // Linear scan for a living entity by id; on hit warps and returns true; false if the id is no longer
        // in pop (click-time liveness check, M1). Ent.id is nextId++ -- never reused, so no ABA problem.
        public bool WarpToId(int id)
        {
            var pop = _host.Pop;
            for (int i = 0; i < pop.Count; i++)
            {
                if (pop[i].id != id) continue;
                WarpToEnt(pop[i]);
                Debug.Log($"[WARP] -> #{id}");
                return true;
            }
            return false;   // creature is dead or was never in pop; caller greys the row (M1)
        }

        // 2-arg match: back-compat for any legacy/plant-adjacent caller.
        public bool WarpTo(string genus, string species)
        {
            string full = genus + " " + species;
            var pop = _host.Pop;
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                if (Narrative.Name(c.eff, c.carnivory) != full) continue;
                WarpToEnt(c);
                return true;
            }
            return false;
        }

        // 3-key warp: matches the full name (genus + eff-epithet + cluster-epithet) shown in the Evolution panel.
        public bool WarpTo(string genus, string species, int plan)
        {
            string full = genus + " " + species;
            var pop = _host.Pop;
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                if (_host.FullNameOf(c) != full) continue;
                WarpToEnt(c);
                return true;
            }
            return false;
        }

        // Warp to any living member of a given genus name.
        public bool WarpToGenus(string genus)
        {
            var pop = _host.Pop;
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                if (_host.GenusNameOf(c) == genus) { WarpToEnt(c); return true; }
            }
            return false;
        }

        // Warp to any living member of the species = (genus, cosine body-plan cluster). Used by RADIATION row
        // clicks and OUTLIERS species-extreme warp (Census keys on genus x plan).
        public bool WarpToSpecies(string genus, int plan)
        {
            var pop = _host.Pop;
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                if (c.plan != plan) continue;
                if (_host.GenusNameOf(c) == genus) { WarpToEnt(c); return true; }
            }
            return false;
        }

        // Fly the player to where a clicked plant strain lives (a representative cell-band of that genus).
        public bool WarpToPlant(string name)
        {
            if (!_host.TryPlantStandPoint(name, out Vector3 dst, out int band)) return false;
            var fpc = Fpc;
            if (fpc != null) PlaceAt(fpc.transform, dst);   // no facing: drop in just under the surface, swim down to the band
            _host.NearRadius = Mathf.Max(_host.NearRadius, 120f);
            Debug.Log($"[WARP] -> plant {name} at ({dst.x:F0},{dst.z:F0}) band {band}");
            return true;
        }
    }
}
```

- [ ] **Step 2: Compile.**

Run: `check_compile_errors`.
Expected: **no errors**. `Warper` is currently unreferenced (dead code) — that is fine; it compiles standalone because every external symbol it uses already exists: `Ent`, `Narrative.Name` (`Narrative.cs`), `FirstPersonController` (`FirstPersonController.cs`), `CharacterController`/`Transform`/`Quaternion` (UnityEngine). If a `using` is missing, add it until clean.

- [ ] **Step 3: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/Warper.cs Assets/ProceduralWorld/Scripts/Life/Warper.cs.meta
git commit -m "refactor: add Warper (world-teleport unit + reusable PlaceAt primitive), not yet wired"
```

---

## Task 2 — Wire `OceanColony` to `Warper` (forward + delete) — the load-bearing verify

**Subject:** `Route warp through Warper: OceanColony implements IWarpHost, forwards WarpTo*, deletes WarpToEnt.`

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (class decl `:288`; `Start` `:374`; the `WarpTo*` cluster `:2683`–`:2933`)

**Interfaces:**
- Consumes (from Task 1): `Warper(IWarpHost)`, `_warper.WarpToId/WarpTo/WarpToGenus/WarpToSpecies/WarpToPlant`.
- Produces: `OceanColony : …, IWarpHost`; the public `WarpTo*` methods now forward (signatures unchanged — `AnalyticsScreen` keeps compiling).

- [ ] **Step 1: Add the interface to the class declaration.**

Change (`OceanColony.cs:288`):
```csharp
    public class OceanColony : MonoBehaviour, IAvatarHost
```
to:
```csharp
    public class OceanColony : MonoBehaviour, IAvatarHost, IWarpHost
```

- [ ] **Step 2: Add the `_warper` field and construct it in `Start`.**

Add the field next to `_avatars` (near `OceanColony.cs:304`, the `ColonyAvatars _avatars;` line):
```csharp
        Warper _warper;
```
In `Start()`, immediately after the `_avatars = new ColonyAvatars(transform, this, avatarFactory);` line (`:374`), add:
```csharp
            _warper = new Warper(this);   // observer-mobility: teleport-to-target (finds the FPC itself)
```

- [ ] **Step 3: Implement `IWarpHost` explicitly (place beside the existing `IAvatarHost` members).**

Find the existing `// --- IAvatarHost: …` block (the `IAvatarHost.FoodHeading`/`CurrentVel`/`SeaY` explicit members) and add directly below it:
```csharp
        // --- IWarpHost: the Warper reads population + naming + nearRadius through this seam ---
        List<Ent> IWarpHost.Pop => pop;
        float IWarpHost.NearRadius { get => nearRadius; set => nearRadius = value; }
        string IWarpHost.FullNameOf(Ent e) => FullNameOf(e);
        string IWarpHost.GenusNameOf(Ent e) => GenusNameOf(e);
        bool IWarpHost.TryPlantStandPoint(string name, out Vector3 standPos, out int band)
        {
            standPos = default; band = 0;
            var cache = PlantCensusCached;
            if (cache == null) return false;
            foreach (var ps in cache)
                if (ps.name == name)
                {
                    Vector2 xz = plankton.CellCenter(ps.cell);
                    standPos = new Vector3(xz.x, seaY - 8f, xz.y);   // just under the surface above the plant cell
                    band = ps.band;
                    return true;
                }
            return false;
        }
```
(`FullNameOf`, `GenusNameOf`, `PlantCensusCached`, `plankton`, `seaY`, `nearRadius` already exist in `OceanColony` and **stay** — the seam only re-exposes them.)

- [ ] **Step 4: Replace the public `WarpTo*` method bodies with forwarders.**

Replace each public overload's body (`OceanColony.cs:2702`, `:2718`, `:2731`, `:2825`, `:2910`, `:2923`) with a one-line forward. Delete each method's original body and any now-orphaned comments above it; the public signatures are unchanged:
```csharp
        public bool WarpTo(string genus, string species)            => _warper.WarpTo(genus, species);
        public bool WarpToId(int id)                                 => _warper.WarpToId(id);
        public bool WarpTo(string genus, string species, int plan)  => _warper.WarpTo(genus, species, plan);
        public bool WarpToPlant(string name)                         => _warper.WarpToPlant(name);
        public bool WarpToGenus(string genus)                        => _warper.WarpToGenus(genus);
        public bool WarpToSpecies(string genus, int plan)            => _warper.WarpToSpecies(genus, plan);
```

- [ ] **Step 5: Delete the now-moved `WarpToEnt`.**

Delete the private `void WarpToEnt(Ent c)` method (was `OceanColony.cs:2683`–`:2700`) entirely — its only callers were the overloads above, which now forward to `Warper` (whose own `WarpToEnt` does the teleport). **Keep** `GenusNameOf` (`:2937`) — it is the `IWarpHost.GenusNameOf` target.

- [ ] **Step 6: Compile.**

Run: `check_compile_errors`.
Expected: **no errors**. If `"WarpToEnt does not exist"` appears, a caller of the old private method was missed — grep `OceanColony.cs` for `WarpToEnt` (should resolve to zero references in `OceanColony` after this task). If `"OceanColony does not implement IWarpHost.X"` appears, an explicit member in Step 3 is misnamed — match the `IWarpHost` signatures from Task 1 exactly.

- [ ] **Step 7: Verify byte-identical (determinism gate).**

Run `GoldenMasterDeterminismTests` (Test Runner → PlayMode) → **green**.
Expected: **identical** to the Task-0 baseline. `Warper` draws no sim RNG and mutates no `Ent`; the golden runs at `maxAvatars=0` with no warp triggered, so the `[LIFE]` census cannot change. If it is red, the extraction touched simulation state — re-check that only `WarpTo*`/`WarpToEnt` moved and `pop`/`rng` were not.

- [ ] **Step 8: Verify warp behavior (manual, the real behavior check the golden can't exercise).**

`play_game` → open the F3 analytics screen → for each, confirm the player teleports exactly as before and a `[WARP]` line logs:
- a **RADIATION** species row → warps to that creature, facing it (`WarpToSpecies`)
- an **OUTLIERS** living row → warps by id (`WarpToId`); a dead row greys instead of warping (returns false)
- a **PLANTS** genus row → warps just under the surface above the plant cell (`WarpToPlant`), and the view fills with bodies (`nearRadius` bumped to ≥120)
Read with `get_unity_logs` (filter `[WARP]`). `stop_game`.
Expected: identical destinations/log lines to before the refactor.

- [ ] **Step 9: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "refactor: route warp through Warper -- OceanColony forwards WarpTo*, drops WarpToEnt"
```

---

## Task 3 — Click the SPATIAL map to warp (additive feature, not a relocation)

**Subject:** `Warper.WarpToPosition + click the F3 SPATIAL map to fly to that world XZ (current altitude).`

This task **adds a capability** (it is not byte-neutral relocation like Tasks 1–2). It stays **inert w.r.t. the simulation** — it only moves the camera and reads `_geoWorldSize` — so the golden master still gates it (green), and the real check is manual: click the map, arrive there.

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/Warper.cs` (add `WarpToPosition`)
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (add the forwarder)
- Modify: `Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs` (`DrawSpatial`, the two top-down tiles `leftRect`/`rightRect` at `:2514`–`:2515`)

**Interfaces:**
- Consumes: `Warper.PlaceAt` (Task 1); `_geoWorldSize` + `leftRect`/`rightRect` + `fpc` (existing locals/fields in `DrawSpatial`).
- Produces: `bool Warper.WarpToPosition(float worldX, float worldZ)`; `bool OceanColony.WarpToPosition(float worldX, float worldZ)` (forwarder, public — the SPATIAL tab calls it).

- [ ] **Step 1: Add `WarpToPosition` to `Warper`.**

In `Warper.cs`, add this public method (next to `WarpToPlant`):
```csharp
        // Warp to an arbitrary world XZ, KEEPING the current altitude — the SPATIAL map is top-down, so a
        // click sets XZ only. No facing change. Same PlaceAt primitive as the creature/plant warps.
        public bool WarpToPosition(float worldX, float worldZ)
        {
            var fpc = Fpc;
            if (fpc == null) return false;
            Vector3 cur = fpc.transform.position;
            PlaceAt(fpc.transform, new Vector3(worldX, cur.y, worldZ));   // keep current y
            Debug.Log($"[WARP] -> map ({worldX:F0},{worldZ:F0}) y{cur.y:F0}");
            return true;
        }
```

- [ ] **Step 2: Add the `OceanColony` forwarder.**

Next to the other `WarpTo*` forwarders (added in Task 2 Step 4), add:
```csharp
        public bool WarpToPosition(float worldX, float worldZ)       => _warper.WarpToPosition(worldX, worldZ);
```

- [ ] **Step 3: Add the click handler to `DrawSpatial`.**

In `AnalyticsScreen.DrawSpatial`, immediately **after** the player-locator block closes (the `GUI.matrix = prevMtx;` that ends the `if (Event.current.type == EventType.Repaint …)` block, ~`:2573`) and **before** `cy += tileH + 10f;` (~`:2575`), insert:
```csharp
            // Click-to-warp: clicking either top-down tile flies you to that world XZ at your current altitude.
            // Inverse of the player-locator mapping above (u = world-x fraction, v = world-z fraction, GUI-y flipped).
            var spEv = Event.current;
            if (spEv.type == EventType.MouseDown && spEv.button == 0 && _geoWorldSize > 0f && colony != null)
            {
                Rect hit = leftRect.Contains(spEv.mousePosition)  ? leftRect
                         : rightRect.Contains(spEv.mousePosition) ? rightRect
                         : default;
                if (hit.width > 0f)
                {
                    float u =       (spEv.mousePosition.x - hit.x) / hit.width;
                    float v = 1f -  (spEv.mousePosition.y - hit.y) / hit.height;
                    colony.WarpToPosition(u * _geoWorldSize, v * _geoWorldSize);
                    spEv.Use();   // consume so the click doesn't fall through to other tab controls
                }
            }
```
(The F3 SPATIAL view stays open — the yellow player-locator dot jumps to the new spot, confirming the move. If you'd prefer it to close on warp, call `ToggleShow();` before `spEv.Use();` — matching the row-click warps.)

- [ ] **Step 4: Compile.**

Run: `check_compile_errors`.
Expected: **no errors**. `leftRect`/`rightRect`/`_geoWorldSize`/`colony` are already in scope in `DrawSpatial`; `Event`/`EventType`/`Rect` are UnityEngine.

- [ ] **Step 5: Verify byte-identical (determinism gate).**

Run `GoldenMasterDeterminismTests` (Test Runner → PlayMode) → **green**.
Expected: unchanged. The new code is a click-driven camera move + a new method; the golden run never opens F3 or clicks, and `WarpToPosition` touches no `Ent`/`rng`. If red, something other than the camera was changed.

- [ ] **Step 6: Verify click-to-warp behavior (manual).**

`play_game` → open F3 → **SPATIAL** tab → click a spot on either top-down tile (crowding or virus). Confirm: the player teleports to that world XZ **at the same depth/altitude** you were at; the yellow locator dot jumps to the clicked point; a `[WARP] -> map (x,z) y…` line logs (`get_unity_logs`, filter `[WARP]`). Click a few spots; click near the existing dot → minimal move. `stop_game`.

- [ ] **Step 7: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/Warper.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs
git commit -m "feat: click the SPATIAL map to warp to that world XZ (current altitude) via Warper.WarpToPosition"
```

---

## Self-review (run after drafting; fixes folded in)

- **Spec coverage:** the owner's ask — "a mobility module … the warp … a utility to move other things … move quickly … click a spot on the map and go there" — maps to: `Warper` owns the warp (Tasks 1–2); the reusable `PlaceAt(Transform, …)` primitive is the "move other things" seam (Task 1, left open per YAGNI); **click-the-SPATIAL-map → `WarpToPosition`, current altitude (Task 3)**; "move quickly" is the `FirstPersonController` (out of scope, documented). ✓
- **Determinism:** `Warper` is presentation/navigation only; every task gates on the golden-master being green + a manual warp check. ✓
- **Type consistency:** `IWarpHost` members defined in Task 1 (`Pop`, `NearRadius {get;set}`, `FullNameOf`, `GenusNameOf`, `TryPlantStandPoint`) match their explicit implementations in Task 2 Step 3. The six public `WarpTo*` signatures forwarded in Task 2 Step 4 match `Warper`'s public methods from Task 1. ✓
- **No placeholders:** every code step shows complete code; `WarpToEnt`/`WarpToPlant` logic is reproduced verbatim (only the CharacterController-toggle move is factored into `PlaceAt`). ✓
- **Consumer safety:** `AnalyticsScreen`'s 7 `colony.WarpTo*` call-sites are untouched because the public signatures stay; no `AnalyticsScreen` edit is in the plan. ✓
