# ColonyInspector (on-screen creature inspector) Extraction Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Extract the on-screen creature-inspector responsibility (hold Left-Alt → click a visible creature → read its evolved trait profile) out of the `OceanColony` God-class into a dedicated `ColonyInspector` unit — behavior-preserving (the `[LIFE]` census stays byte-identical) — and drop `OceanColony`'s now-unused `fpc` field.

**Architecture:** `ColonyInspector` owns the inspect state (`picked`/`inspecting`/the GUI style) and the three behaviors: `Tick()` (Alt-toggle + click-to-pick + highlight, called each `Update`), `DrawGUI()` (the modal, called each `OnGUI`), and the private `PickNearest`/`StillPickable`. It reads colony state through a tiny `IInspectorHost` seam (population, viewer transform, `nearRadius`/`pickRadius`, avatar membership/highlight, naming/sense helpers) and finds the `FirstPersonController` itself (the same lazy pattern `Warper` uses). `OceanColony` becomes the `IInspectorHost`, constructs `_inspector` in `Start`, routes `Update → _inspector.Tick()` and `OnGUI → _inspector.DrawGUI()`, and deletes the moved members plus the orphaned `fpc` field. This is the next A0 inert extraction after `ColonyAvatars` and `Warper`.

**Tech Stack:** Unity (C#), namespace `ProceduralWorld.Life`. No new packages. Verification via the Coplay Unity MCP (`check_compile_errors`) + the committed golden-master determinism test (golden @ `846ab3e`).

## Global Constraints

From the roadmap synthesis (`docs/superpowers/specs/2026-06-26-simulation-roadmap-synthesis-design.md` §4):

- **Augment, don't rewrite.** Pure relocation: the inspect operations do not change, only their home. The `[LIFE]` census must stay **byte-identical**.
- **Seeded determinism is a hard contract.** `ColonyInspector` draws **zero** simulation RNG (`rng`/`navRng`) and mutates **no** `Ent` simulation state — it reads `pop`, renders GUI, and toggles the FPC. The regression oracle is the golden-master PlayMode test.
- **Verification:** `check_compile_errors` (stopped) → run the golden test → green → `play_game` for the manual inspect check → `stop_game` → commit. Small, individually-verifiable commits.
- **Single source of truth.** `ColonyInspector` is an `internal` plain class (not a `MonoBehaviour`), matching `ColonyAvatars`/`Warper`/`Ent`; visible to the test assembly via the existing `InternalsVisibleTo`.
- **Forward-only render; no git attribution trailers** (owner CLAUDE.md). Targeted `git add` only (never `-A` — an unrelated `Sky.mat` shows incidental Unity churn that must not be swept in).

## Scope

- **In scope:** the interactive inspector (`UpdateInspector`→`Tick`, `StillPickable`, `PickNearest`, `OnGUI`→`DrawGUI`, the `picked`/`inspecting`/`inspStyle` fields) → `ColonyInspector`; delete the now-unused `OceanColony.fpc` field + its `Start` lookup.
- **Stays in `OceanColony`:** `pickRadius` (serialized tuning dial, exposed via the seam); `FullNameOf`/`SeesBy` (naming/sense helpers, exposed via the seam — they have other users); `viewer` (the camera transform, set in `Update` and used elsewhere).
- **Out of scope:** the F3 analytics screen (`AnalyticsScreen` is its own component, untouched); the `Warper` (already extracted).

---

## Task 0 — Pre-flight gate (no commit)

**Re-confirm anchors against live source** (line numbers as of 2026-06-27, post-`Warper`; the implementer matches exact strings, not line numbers):
- `OceanColony.cs`: class decl `public class OceanColony : MonoBehaviour, IAvatarHost, IWarpHost` (~`:288`); the `ColonyAvatars _avatars;` field (`:304`) and the `Ent picked; bool inspecting; FirstPersonController fpc; GUIStyle inspStyle;` field line (`:310`); the `Start` FPC lookup `fpc = FindFirstObjectByType<FirstPersonController>();` (`:328`) and the `_avatars = new ColonyAvatars(...)` / `_warper = new Warper(this);` construction block (~`:374`); `Update`'s `UpdateInspector();` call (~`:856`); `UpdateInspector` (`:863`); `StillPickable` (`:886`); `PickNearest` (`:894`); `OnGUI` (`:912`); `FullNameOf` (private) and `SeesBy` (private) still present.
- Confirm `fpc` has exactly three references in `OceanColony.cs` (`grep -n '\bfpc\b'` → field decl, `Start` lookup, the `UpdateInspector` toggle) — i.e. it is used ONLY by the inspector, so it is deletable once the inspector moves.

**VERIFY:**
- [ ] **Step 1:** `check_compile_errors` → clean.
- [ ] **Step 2:** Golden green @ current HEAD (the baseline this extraction preserves). (Coplay can't drive the Test Runner — this is a user-run confirmation; it was last green @ `846ab3e`.)
- No commit.

---

## Task 1 — Create `ColonyInspector` + `IInspectorHost` (the unit, not yet wired)

**Subject:** `ColonyInspector: on-screen creature inspector unit (IInspectorHost seam); not yet wired.`

**Files:**
- Create: `Assets/ProceduralWorld/Scripts/Life/ColonyInspector.cs`

**Interfaces:**
- Consumes (from Task 2's `OceanColony : IInspectorHost`): `List<Ent> Pop { get; }`, `Transform Viewer { get; }`, `float NearRadius { get; }`, `float PickRadius { get; }`, `bool HasAvatar(int id)`, `void SetHighlight(int id)`, `string FullNameOf(Ent e)`, `string SeesBy(Ent e)`.
- Produces (Task 2 calls these): `ColonyInspector(IInspectorHost host)`; `void Tick()`; `void DrawGUI()`.

- [ ] **Step 1: Create `ColonyInspector.cs` with the seam + the moved logic.**

```csharp
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using static ProceduralWorld.Life.TraitSchema;

namespace ProceduralWorld.Life
{
    // What the inspector reads from the colony. Small + read-mostly: the population to scan/pick from, the
    // viewer (camera) transform + nearRadius for proximity, the pickRadius dial, avatar membership/highlight,
    // and the naming/sense helpers for the readout. No simulation rng, no Ent mutation.
    internal interface IInspectorHost
    {
        List<Ent> Pop { get; }
        Transform Viewer { get; }
        float NearRadius { get; }
        float PickRadius { get; }
        bool HasAvatar(int id);
        void SetHighlight(int id);
        string FullNameOf(Ent e);
        string SeesBy(Ent e);
    }

    // The on-screen creature inspector: hold Left Alt to free the cursor and click the nearest visible
    // creature to read its evolved trait profile. Moved out of OceanColony 2026-06-27 (A0 inert extraction,
    // sibling of ColonyAvatars/Warper). PURE presentation + input -- draws no simulation rng and mutates no
    // Ent, so the [LIFE] census (and the golden master) is unaffected. Reads colony state via IInspectorHost.
    internal class ColonyInspector
    {
        readonly IInspectorHost _host;
        Ent _picked;
        bool _inspecting;
        FirstPersonController _fpc;
        GUIStyle _style;

        public ColonyInspector(IInspectorHost host) { _host = host; }

        // Hold Left Alt: free the cursor (disable the FPC) and turn the mouse into a pointer that picks the
        // nearest creature on screen. Called every Update from the host.
        public void Tick()
        {
            var kb = Keyboard.current; var ms = Mouse.current;
            if (kb == null || ms == null) return;
            if (kb.leftAltKey.wasPressedThisFrame)   // toggle inspect mode (frees the cursor)
            {
                _inspecting = !_inspecting;
                if (_fpc == null) _fpc = Object.FindFirstObjectByType<FirstPersonController>();
                if (_fpc != null) _fpc.enabled = !_inspecting;
                Cursor.lockState = _inspecting ? CursorLockMode.None : CursorLockMode.Locked;
                Cursor.visible = _inspecting;
                if (!_inspecting) _picked = null;
            }
            if (_inspecting)
            {
                if (ms.leftButton.wasPressedThisFrame)
                    _picked = PickNearest(ms.position.ReadValue());   // on a creature -> select; empty water -> null (deselect)
                else if (_picked != null && !StillPickable(_picked)) _picked = null;   // selection died or swam out of range
            }
            // glow the selected creature's body (clears the previously-highlighted one)
            _host.SetHighlight((_inspecting && _picked != null) ? _picked.id : -1);
        }

        bool StillPickable(Ent e)
        {
            var viewer = _host.Viewer;
            if (e == null || viewer == null) return false;
            float nr = _host.NearRadius;
            if ((e.pos - viewer.position).sqrMagnitude >= nr * nr) return false;
            var pop = _host.Pop;
            for (int i = 0; i < pop.Count; i++) if (pop[i] == e) return true;
            return false;
        }

        Ent PickNearest(Vector2 screenPos)
        {
            var cam = Camera.main; if (cam == null) return null;
            var viewer = _host.Viewer;
            Vector3 center = viewer != null ? viewer.position : cam.transform.position;
            float nr = _host.NearRadius;
            float r2 = nr * nr, pr = Mathf.Max(_host.PickRadius, 130f), bestD = pr * pr; Ent best = null;
            var pop = _host.Pop;
            for (int i = 0; i < pop.Count; i++)
            {
                var e = pop[i];
                if (!_host.HasAvatar(e.id)) continue;          // only pick VISIBLE creatures (those with a body), not data-only records
                if ((e.pos - center).sqrMagnitude >= r2) continue;
                Vector3 sp = cam.WorldToScreenPoint(e.pos);
                if (sp.z <= 0f) continue;
                float dd = (new Vector2(sp.x, sp.y) - screenPos).sqrMagnitude;
                if (dd < bestD) { bestD = dd; best = e; }
            }
            return best;
        }

        // The inspect modal. Called every OnGUI from the host.
        public void DrawGUI()
        {
            if (!_inspecting) return;
            GUI.depth = -100;   // draw the inspect modal above the other HUD panels
            int fs = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 30f), 24, 46);
            if (_style == null || _style.fontSize != fs)
            {
                _style = new GUIStyle(GUI.skin.box) { richText = true, alignment = TextAnchor.UpperLeft, fontSize = fs, padding = new RectOffset(14, 14, 12, 12) };
                _style.normal.textColor = Color.white;
            }
            GUI.Label(new Rect(12, Screen.height - 30, 680, 26), "<b>INSPECT</b>  click a creature to select · click water to clear · Alt toggles / flies", _style);
            if (_picked == null) return;
            var cam = Camera.main; if (cam == null) return;
            Vector3 sp = cam.WorldToScreenPoint(_picked.pos);
            if (sp.z <= 0f) return;                  // selected creature is behind the camera
            float guiY = Screen.height - sp.y;       // GUI space (y down)
            float box = Mathf.Clamp(1200f / sp.z, 30f, 180f);   // approx on-screen size, for panel placement (body is highlighted via the shader)
            var e = _picked;
            string diet = e.carnivory > 0.66f ? "apex predator" : e.carnivory > 0.25f ? "omnivore" : "grazer";
            string body =
                $"<b>{_host.FullNameOf(e)}</b>\n" +
                $"gen {e.gen}   {(e.vent ? "rifter" : "drifter")} · {diet}   energy {e.energy:F1}   mass {e.mass:F2}   hull {(e.integrity * 100f):F0}%\n" +
                $"density {e.density:F1} ({(e.density < 3.4f ? "buoyant" : e.density > 5f ? "dense" : "neutral")})\n" +
                $"{Narrative.Describe(e.eff, e.vent)}\n" +
                $"met {e.eff[F_Met]:F2}  feed {e.eff[F_Feed]:F2}  loco {e.eff[F_Loco]:F2}  det {e.eff[F_Detritus]:F2}\n" +
                $"mouth {e.mouth:F2}  bulk {e.bulk:F2}  mass {e.mass:F2}  parts {e.parts}\n" +
                $"crack {e.eff[F_Crack]:F2}  detox {e.eff[F_Detox]:F2}  press {e.eff[F_Press]:F2}\n" +
                $"baro {e.eff[F_Baro]:F2}  carnivory {e.carnivory:F2}\n" +
                $"senses ({_host.SeesBy(e)}) — eye {e.eff[F_Sense]:F2} nose {e.eff[F_Smell]:F2} line {e.eff[F_Lateral]:F2} spark {e.eff[F_Electro]:F2}";
            var content = new GUIContent(body);
            Vector2 sz = _style.CalcSize(content);
            // Place the panel in the roomy quadrant AWAY from the creature (never over it); solid opaque backing so it reads over the busy 3D scene.
            float gx = sp.x < Screen.width * 0.5f ? sp.x + box * 0.5f + 12f : sp.x - box * 0.5f - 12f - sz.x;
            gx = Mathf.Clamp(gx, 6f, Screen.width - sz.x - 6f);
            float gy = guiY < Screen.height * 0.5f ? guiY + 12f : guiY - 12f - sz.y;
            gy = Mathf.Clamp(gy, 6f, Screen.height - sz.y - 6f);
            var insPrev = GUI.color; GUI.color = new Color(0.04f, 0.06f, 0.09f, 0.98f);
            GUI.DrawTexture(new Rect(gx - 4f, gy - 4f, sz.x + 8f, sz.y + 8f), Texture2D.whiteTexture);   // opaque backing -> readable over the scene
            GUI.color = insPrev;
            GUI.Label(new Rect(gx, gy, sz.x, sz.y), content, _style);
        }
    }
}
```

- [ ] **Step 2: Compile.**

Run: `check_compile_errors`.
Expected: **no errors**. `ColonyInspector` is currently unreferenced (dead code) — fine. Every external symbol already exists: `Ent`, `Narrative.Describe` (`Narrative.cs`), `FirstPersonController`, the `TraitSchema.F_*` constants (`using static`), `ColonyInspector`'s Unity types. If a `F_*` symbol does not resolve, confirm it is a public member of `TraitSchema` and the `using static ProceduralWorld.Life.TraitSchema;` is present.

- [ ] **Step 3: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/ColonyInspector.cs Assets/ProceduralWorld/Scripts/Life/ColonyInspector.cs.meta
git commit -m "refactor: add ColonyInspector (on-screen creature inspector unit), not yet wired"
```

---

## Task 2 — Wire `OceanColony` to `ColonyInspector` (route + delete) — the load-bearing verify

**Subject:** `Route inspect through ColonyInspector: OceanColony implements IInspectorHost, drives Tick/DrawGUI, drops the inspector members + fpc.`

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (class decl `~:288`; fields `:304`/`:310`; `Start` `:328`/`~:374`; `Update` `~:856`; the inspector cluster `:863`–`:950`)

**Interfaces:**
- Consumes (from Task 1): `ColonyInspector(IInspectorHost)`, `_inspector.Tick()`, `_inspector.DrawGUI()`.
- Produces: `OceanColony : …, IInspectorHost`.

- [ ] **Step 1: Add the interface to the class declaration.**

Change (`OceanColony.cs`):
```csharp
    public class OceanColony : MonoBehaviour, IAvatarHost, IWarpHost
```
to:
```csharp
    public class OceanColony : MonoBehaviour, IAvatarHost, IWarpHost, IInspectorHost
```

- [ ] **Step 2: Replace the inspector fields with the subsystem handle, deleting `fpc`.**

Replace the field line:
```csharp
        Ent picked; bool inspecting; FirstPersonController fpc; GUIStyle inspStyle;
```
with:
```csharp
        ColonyInspector _inspector;
```
(`picked`/`inspecting`/`inspStyle` now live in `ColonyInspector`; `fpc` is deleted — it had no other user. `pickRadius` on the preceding line stays.)

- [ ] **Step 3: Delete the `Start` FPC lookup and construct the subsystem.**

Delete this line from `Start()`:
```csharp
            fpc = FindFirstObjectByType<FirstPersonController>();    // disabled while inspecting so the mouse is a pointer
```
Then, immediately after the `_warper = new Warper(this);` line, add:
```csharp
            _inspector = new ColonyInspector(this);   // on-screen creature inspector (finds the FPC itself)
```

- [ ] **Step 4: Route `Update` to `Tick`.**

In `Update()`, replace:
```csharp
            UpdateInspector();
```
with:
```csharp
            _inspector.Tick();
```

- [ ] **Step 5: Route `OnGUI` to `DrawGUI` (replacing the whole method body).**

Replace the entire `OnGUI()` method (from `void OnGUI()` through its closing `}`, was `:912`–`:950`) with:
```csharp
        void OnGUI() => _inspector?.DrawGUI();
```

- [ ] **Step 6: Implement `IInspectorHost` explicitly (place beside the existing `IAvatarHost`/`IWarpHost` members).**

Add directly below the existing `IWarpHost` block:
```csharp
        // --- IInspectorHost: the on-screen inspector reads population + viewer + naming through this seam ---
        List<Ent> IInspectorHost.Pop => pop;
        Transform IInspectorHost.Viewer => viewer;
        float IInspectorHost.NearRadius => nearRadius;
        float IInspectorHost.PickRadius => pickRadius;
        bool IInspectorHost.HasAvatar(int id) => _avatars.Has(id);
        void IInspectorHost.SetHighlight(int id) => _avatars.SetHighlight(id);
        string IInspectorHost.FullNameOf(Ent e) => FullNameOf(e);
        string IInspectorHost.SeesBy(Ent e) => SeesBy(e);
```
(`pop`, `viewer`, `nearRadius`, `pickRadius`, `_avatars`, `FullNameOf`, `SeesBy` all already exist and **stay**.)

- [ ] **Step 7: Delete the now-moved inspector members.**

Delete these from `OceanColony` (they live in `ColonyInspector` now): `void UpdateInspector()` (was `:863`), `bool StillPickable(Ent e)` (was `:886`), `Ent PickNearest(Vector2 screenPos)` (was `:894`). (The old `OnGUI` body was already replaced in Step 5.)

- [ ] **Step 8: Compile.**

Run: `check_compile_errors`.
Expected: **no errors**. If `"name 'fpc'/'picked'/'inspecting'/'inspStyle'/'UpdateInspector'/'PickNearest'/'StillPickable' does not exist"` appears, a reference was missed — grep `OceanColony.cs` for each token; every one should now resolve to zero references in `OceanColony` (they moved to `ColonyInspector`). If `"does not implement IInspectorHost.X"` appears, match the explicit member signatures from Task 1 exactly.

- [ ] **Step 9: Verify byte-identical (determinism gate).**

Run `GoldenMasterDeterminismTests` (Test Runner → PlayMode) → **green**.
Expected: **identical** to the Task-0 baseline. `ColonyInspector` draws no sim RNG and mutates no `Ent`; the golden runs at `maxAvatars=0` with no input, so the census cannot change. If red, the extraction touched simulation state — re-check that only the inspector members moved.

- [ ] **Step 10: Verify inspect behavior (manual, the real behavior check the golden can't exercise).**

`play_game` → press **Left Alt** (cursor frees, FPC disabled, mouse becomes a pointer) → click a visible creature → the INSPECT modal shows its name/gen/traits and the creature glows (highlight); click open water → selection clears; press **Left Alt** again → cursor re-locks, FPC re-enabled. Confirm identical to before the refactor. `stop_game`.

- [ ] **Step 11: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "refactor: route the on-screen inspector through ColonyInspector; drop fpc field"
```

---

## Self-review (run after drafting; fixes folded in)

- **Spec coverage:** the A0 synthesis lists `ColonyInspector`/UI as the next inert extraction after `ColonyAvatars`. This plan extracts the interactive inspector (`Tick`/`DrawGUI`/`PickNearest`/`StillPickable` + state) behind `IInspectorHost`, leaving `OceanColony` a thinner host, and removes the orphaned `fpc`. The `warp-to` part the synthesis grouped here is already its own `Warper` module. ✓
- **Determinism:** `ColonyInspector` is presentation/input only; both tasks gate on the golden master green + a manual inspect check. ✓
- **Type consistency:** the 8 `IInspectorHost` members defined in Task 1 match their explicit implementations in Task 2 Step 6; `Tick()`/`DrawGUI()`/`ColonyInspector(IInspectorHost)` are the same in Task 1 and the Task 2 wiring. ✓
- **No placeholders:** every code step has complete code; the inspector logic is reproduced verbatim (only field access routed through `_host` and `_fpc` found lazily). ✓
- **`fpc` deletion safety:** Task 0 verifies `fpc` has exactly three references (decl, `Start` lookup, the inspector toggle); after Steps 2–3 + 7 move/delete all three, Step 8's compile confirms no orphan reference. ✓
