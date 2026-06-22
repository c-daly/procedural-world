# Analytics Screen Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax. Design: `2026-06-22-analytics-screen-design.md`.

**Goal:** Split the in-sim HUD from a dedicated analytics screen — F2 becomes orientation-only (spatial/now), and a new full-screen **F3** view shows live time-series analytics (population & vital rates, capability-over-time, lifespans, the radiation, the economy) updating as the sim runs.

**Architecture:** A new `AnalyticsScreen` MonoBehaviour samples metrics off `OceanColony` on a 0.5s timer into ring-buffer series and draws a tabbed full-screen IMGUI panel. A small shared `Graph` helper (ring-buffer `Series` + texture graph render/draw) is reused by both screens. `OceanColony` gains the missing instrumentation (lifespans, cumulative birth/death-cause counters, avg mouth/bulk). `Dashboard` (F2) is trimmed to orientation last, after the deep content has a new home.

**Tech Stack:** Unity C#, IMGUI (`OnGUI`), MonoBehaviour. No unit-test harness — verify at runtime.

## Global Constraints

- **NO git attribution trailers** (user CLAUDE.md). Environment is **not a git repo**; **commit only when the user asks** — the per-task "checkpoint" notes are verified stopping points, not auto-commits.
- **Verify at runtime** via the Coplay MCP: `check_compile_errors` → `play_game` → read `[LIFE]`/new `[METRICS]` logs and screenshot the F3 panel. (No `pytest`; consistent with all prior work.)
- **Serialized-field gotcha:** `OceanColony`/`Dashboard` public fields are serialized in `Assets/Scenes/SampleScene.unity`; new fields use code defaults. The new `AnalyticsScreen` MonoBehaviour must be **added to a scene GameObject** to run — add it via Coplay `add_component` on the `Ocean Life Colony` object (or `Procedural World`), then `save_scene "Scenes/SampleScene"`. (A new MonoBehaviour does nothing until it's on an active GameObject.)
- **Performance (hard-won this project):** heavy aggregations (`Census`, `PlantCensus`, multi-LINQ) must run on the **sample timer (0.5s), NOT per-OnGUI-frame** — per-frame `PlantCensus` tanked fps twice. Cache everything the draw code reads.
- **Cursor:** while F3 is open, free the cursor and disable the FirstPersonController so the RADIATION tab's buttons are clickable (mirror how `OceanColony` does it for Left-Alt inspect). Restore on close.
- Render pipeline Forward-only; LOD invariant unaffected (this is read-only instrumentation + UI).

## File structure

- Create `Assets/ProceduralWorld/Scripts/Graph.cs` — shared ring-buffer `Series` + texture graph render/draw helpers.
- Create `Assets/ProceduralWorld/Scripts/AnalyticsScreen.cs` — the F3 full-screen analytics MonoBehaviour (tabs, sampling, drawing).
- Modify `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — instrumentation (lifespans, cumulative counters, avg mouth/bulk getters) + a `[METRICS]` log line for verification.
- Modify `Assets/ProceduralWorld/Scripts/Dashboard.cs` — (last) trim to orientation-only; remove the content that moved to F3.

---

## Task 1: Instrumentation in OceanColony

Add the data the analytics screen needs but that isn't tracked yet: per-creature lifespan, cumulative birth/death-cause counters (for rates), a lifespan histogram, and avg mouth/bulk.

**Files:** Modify `Life/OceanColony.cs`.

**Interfaces — Produces:**
- `Ent.bornTime` (float)
- getters: `int BornTotal, DiedTotal, StarvedTotal, PredDiedTotal, CrushDiedTotal`; `float AvgLifespan`; `int[] LifeHistogram` (12 buckets, 5s each); `float AvgMouth, AvgBulk`.

- [ ] **Step 1: Add `bornTime` to `Ent`.** In `class Ent`, append to the field list:

```csharp
        public float bornTime;
```

- [ ] **Step 2: Stamp it at birth.** In `Add(...)`, in the `new Ent { ... }` initializer, append (next to `bulk = g.Bulk(),`):

```csharp
                bornTime = Time.time,
```

- [ ] **Step 3: Add cumulative counters + lifespan accumulators.** Near the existing `int bornSince, diedSince, predDiedSince, crushDiedSince, ...` line, add:

```csharp
        int bornTotal, diedTotal, starvedTotal, predDiedTotal, crushDiedTotal;
        double lifeSum; int lifeCount; readonly int[] lifeHist = new int[12];   // ages bucketed 0..60s (5s/bucket; last bucket = 55s+)
```

- [ ] **Step 4: Add a `RecordDeath` helper** (place near `Reproduce`):

```csharp
        // cause: 0 starvation, 1 predation, 2 pressure (crush/decompress). Updates per-interval + cumulative counters and lifespan stats.
        void RecordDeath(Ent c, int cause)
        {
            diedSince++; diedTotal++;
            if (cause == 1) { predDiedSince++; predDiedTotal++; }
            else if (cause == 2) { crushDiedSince++; crushDiedTotal++; }
            else starvedTotal++;
            float age = Time.time - c.bornTime;
            lifeSum += age; lifeCount++;
            lifeHist[Mathf.Clamp((int)(age / 5f), 0, lifeHist.Length - 1)]++;
        }
```

- [ ] **Step 5: Route the three death sites through `RecordDeath`.** Replace the inline counter bumps:

Starvation:
```csharp
                if (c.energy <= 0f) { SinkCorpse(c, 1f); RecordDeath(c, 0); pop[i] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); continue; }
```
Pressure (crush/decompress):
```csharp
                if (c.integrity <= 0f) { SinkCorpse(c, 1f); RecordDeath(c, 2); pop[i] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); continue; }
```
Predation:
```csharp
                    if (risk > 0f && rng.NextDouble() < risk) { SinkCorpse(c, 0.3f); RecordDeath(c, 1); pop[i] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); continue; }
```
(These drop the old inline `diedSince++; predDiedSince++; crushDiedSince++;` — `RecordDeath` now owns them.)

- [ ] **Step 6: Count births cumulatively.** In `Reproduce`, where `bornSince++;` is, add beside it:

```csharp
            bornTotal++;
```

- [ ] **Step 7: Add the getters** (near the other HUD getters like `PlanktonLight`):

```csharp
        public int BornTotal => bornTotal;
        public int DiedTotal => diedTotal;
        public int StarvedTotal => starvedTotal;
        public int PredDiedTotal => predDiedTotal;
        public int CrushDiedTotal => crushDiedTotal;
        public float AvgLifespan => lifeCount > 0 ? (float)(lifeSum / lifeCount) : 0f;
        public int[] LifeHistogram => lifeHist;   // live array; readers must not mutate
        public float AvgMouth { get { if (pop.Count == 0) return 0f; float m = 0f; for (int i = 0; i < pop.Count; i++) m += pop[i].mouth; return m / pop.Count; } }
        public float AvgBulk  { get { if (pop.Count == 0) return 0f; float m = 0f; for (int i = 0; i < pop.Count; i++) m += pop[i].bulk; return m / pop.Count; } }
```

- [ ] **Step 8: Add a `[METRICS]` verification log** in `Log()` (after the `[PLANT]` line):

```csharp
            Debug.Log($"[METRICS] born {bornTotal} died {diedTotal} (starve {starvedTotal} pred {predDiedTotal} press {crushDiedTotal}) | lifespan {AvgLifespan:F1}s | mouth {AvgMouth:F2} bulk {AvgBulk:F2}");
```

- [ ] **Step 9: Compile + run.** `check_compile_errors` (clean). `play_game` ~2 min, read `[METRICS]`: counts climb, `lifespan` is a sane positive number (seconds), `mouth`/`bulk` > 0. Population unaffected, fps 50.

- [ ] **Step 10 (checkpoint):** instrumentation live and sane.

---

## Task 2: `Graph` helper + `AnalyticsScreen` skeleton + POPULATION tab

Create the shared graphing util and the F3 screen with its first tab (population + vital rates).

**Files:** Create `Graph.cs`, `AnalyticsScreen.cs`.

**Interfaces — Produces:**
- `ProceduralWorld.Graph.Series` (ring buffer), `Graph.NewTex()`, `Graph.Render(Texture2D, Color32[], params (Series,Color,float)[])`, `Graph.Draw(Rect, Texture2D, GUIStyle, string)`.
- `AnalyticsScreen` MonoBehaviour (F3 toggle).

- [ ] **Step 1: Create `Graph.cs`:**

```csharp
using UnityEngine;

namespace ProceduralWorld
{
    // Shared time-series graphing: a ring-buffer Series + a texture renderer + a draw helper.
    // Used by AnalyticsScreen (and optionally Dashboard). Sampling cadence is the caller's choice.
    public static class Graph
    {
        public const int N = 480, GW = 320, GH = 80;   // 480 samples; at 0.5s = 4 min of history

        public class Series
        {
            public readonly float[] buf = new float[N];
            public int head, cnt; public float vmax;
            public Series(float initMax) { vmax = Mathf.Max(initMax, 1e-3f); }
            public void Push(float v) { buf[head] = v; head = (head + 1) % N; if (cnt < N) cnt++; if (v > vmax) vmax = v; }
            public float Latest => cnt == 0 ? 0f : buf[(head - 1 + N) % N];
        }

        public static Texture2D NewTex() => new Texture2D(GW, GH, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };

        public static void Render(Texture2D tex, Color32[] px, params (Series s, Color c, float vmax)[] lines)
        {
            var bg = new Color32(12, 16, 22, 220);
            for (int i = 0; i < px.Length; i++) px[i] = bg;
            for (int x = 0; x < GW; x++) px[x] = new Color32(40, 48, 58, 255);   // baseline
            foreach (var (s, c, vmax) in lines)
            {
                Color32 col = c; int prevY = -1;
                for (int k = 0; k < s.cnt; k++)
                {
                    int idx = (s.head - s.cnt + k + N * 2) % N;
                    float v = s.buf[idx];
                    int x = s.cnt <= 1 ? GW - 1 : Mathf.RoundToInt((float)k / (s.cnt - 1) * (GW - 1));
                    int y = Mathf.Clamp(Mathf.RoundToInt(v / Mathf.Max(vmax, 1e-3f) * (GH - 2)), 0, GH - 1);
                    if (prevY < 0) prevY = y;
                    for (int yy = Mathf.Min(prevY, y); yy <= Mathf.Max(prevY, y); yy++) px[yy * GW + x] = col;
                    prevY = y;
                }
            }
            tex.SetPixels32(px); tex.Apply();
        }

        // Draw a titled graph at (r); caller positions. label style supplies font.
        public static void Draw(Rect r, Texture2D tex, GUIStyle label, string title)
        {
            GUI.Label(new Rect(r.x, r.y, r.width, label.fontSize + 4f), title, label);
            GUI.DrawTexture(new Rect(r.x, r.y + label.fontSize + 6f, r.width, r.height - label.fontSize - 6f), tex, ScaleMode.StretchToFill, true);
        }
    }
}
```

- [ ] **Step 2: Create `AnalyticsScreen.cs` (skeleton + sampling + POPULATION tab):**

```csharp
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProceduralWorld
{
    // F3: a full-screen, live analytics view. Samples OceanColony on a 0.5s timer into ring buffers and
    // draws tabbed time-series graphs. The sim keeps running underneath. F2 stays the orientation HUD.
    public class AnalyticsScreen : MonoBehaviour
    {
        public float sampleInterval = 0.5f;
        bool show;
        int tab;   // 0 Population · 1 Traits · 2 Life · 3 Radiation · 4 Economy
        static readonly string[] tabNames = { "POPULATION", "TRAITS", "LIFE", "RADIATION", "ECONOMY" };

        Life.OceanColony colony; Atmosphere atmo; FirstPersonController fpc; bool cursorWasLocked;
        float timer; GUIStyle head, body, small, lbl;

        // --- series (Population tab) ---
        Graph.Series sPop, sDrift, sRift, sSnow, sBirthRate, sDeathRate, sStarve, sPred, sPress;
        Texture2D txPop, txNiche, txVital, txCause;
        Color32[] pxPop, pxNiche, pxVital, pxCause;
        int lastBorn, lastDied, lastStarve, lastPred, lastPress;   // for per-interval rates

        void Start()
        {
            colony = FindFirstObjectByType<Life.OceanColony>();
            atmo = FindFirstObjectByType<Atmosphere>();
            fpc = FindFirstObjectByType<FirstPersonController>();
            sPop = new Graph.Series(50); sDrift = new Graph.Series(50); sRift = new Graph.Series(50); sSnow = new Graph.Series(50);
            sBirthRate = new Graph.Series(10); sDeathRate = new Graph.Series(10);
            sStarve = new Graph.Series(10); sPred = new Graph.Series(10); sPress = new Graph.Series(10);
            txPop = Graph.NewTex(); txNiche = Graph.NewTex(); txVital = Graph.NewTex(); txCause = Graph.NewTex();
            pxPop = new Color32[Graph.GW * Graph.GH]; pxNiche = new Color32[Graph.GW * Graph.GH];
            pxVital = new Color32[Graph.GW * Graph.GH]; pxCause = new Color32[Graph.GW * Graph.GH];
        }

        void Update()
        {
            var kb = Keyboard.current; if (kb == null) return;
            if (kb.f3Key.wasPressedThisFrame) ToggleShow();
            if (show && kb.tabKey.wasPressedThisFrame) tab = (tab + 1) % tabNames.Length;
            if (!show || colony == null) return;

            timer += Time.unscaledDeltaTime;
            if (timer < sampleInterval) return;
            timer = 0f;
            Sample();
        }

        void ToggleShow()
        {
            show = !show;
            if (fpc != null) fpc.enabled = !show;            // free the mouse for clicks while open
            if (show) { cursorWasLocked = Cursor.lockState == CursorLockMode.Locked; Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
            else { Cursor.lockState = cursorWasLocked ? CursorLockMode.Locked : CursorLockMode.None; Cursor.visible = !cursorWasLocked; }
        }

        void Sample()
        {
            sPop.Push(colony.Population); sDrift.Push(colony.Drifters); sRift.Push(colony.Rifters); sSnow.Push(colony.Detritivores);
            // per-interval rates from cumulative counters
            int b = colony.BornTotal, d = colony.DiedTotal, st = colony.StarvedTotal, pr = colony.PredDiedTotal, ps = colony.CrushDiedTotal;
            sBirthRate.Push(Mathf.Max(0, b - lastBorn)); sDeathRate.Push(Mathf.Max(0, d - lastDied));
            sStarve.Push(Mathf.Max(0, st - lastStarve)); sPred.Push(Mathf.Max(0, pr - lastPred)); sPress.Push(Mathf.Max(0, ps - lastPress));
            lastBorn = b; lastDied = d; lastStarve = st; lastPred = pr; lastPress = ps;

            float popMax = Mathf.Max(sPop.vmax, 1f);
            Graph.Render(txPop, pxPop, (sPop, Color.white, popMax));
            Graph.Render(txNiche, pxNiche, (sDrift, new Color(0.5f, 1f, 0.6f), popMax), (sRift, new Color(1f, 0.62f, 0.3f), popMax), (sSnow, new Color(0.82f, 0.85f, 0.92f), popMax));
            float rMax = Mathf.Max(sBirthRate.vmax, sDeathRate.vmax, 1f);
            Graph.Render(txVital, pxVital, (sBirthRate, new Color(0.5f, 1f, 0.6f), rMax), (sDeathRate, new Color(1f, 0.5f, 0.5f), rMax));
            float cMax = Mathf.Max(sStarve.vmax, sPred.vmax, sPress.vmax, 1f);
            Graph.Render(txCause, pxCause, (sStarve, new Color(0.8f, 0.8f, 0.4f), cMax), (sPred, new Color(1f, 0.6f, 0.3f), cMax), (sPress, new Color(0.6f, 0.7f, 1f), cMax));
            SampleTraits(); SampleEconomy();   // defined in later tasks (stubs until then)
        }

        partial void SampleTraitsHook(); // (not used; SampleTraits/SampleEconomy added in later tasks)
        void SampleTraits() { }
        void SampleEconomy() { }

        void OnGUI()
        {
            if (!show) return;
            EnsureStyles();
            // full-screen dark backdrop
            var prev = GUI.color; GUI.color = new Color(0.03f, 0.05f, 0.07f, 0.97f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture); GUI.color = prev;

            float pad = 24f, x = pad, y = pad, w = Screen.width - pad * 2f;
            float days = atmo != null ? atmo.WorldDays : 0f;
            GUI.Label(new Rect(x, y, w, head.fontSize + 6f), $"<b>ANALYTICS</b>   day {days:F1}   creatures {(colony != null ? colony.Population : 0)}   <color=#67727f>[F3 close · Tab cycle]</color>", head);
            y += head.fontSize + 14f;

            var tb = new System.Text.StringBuilder();
            for (int t = 0; t < tabNames.Length; t++) { if (t > 0) tb.Append("    "); tb.Append(t == tab ? $"<b><color=#9fe0ff>{tabNames[t]}</color></b>" : $"<color=#67727f>{tabNames[t]}</color>"); }
            GUI.Label(new Rect(x, y, w, body.fontSize + 6f), tb.ToString(), body); y += body.fontSize + 16f;

            if (tab == 0) DrawPopulation(x, y, w);
            else if (tab == 1) DrawTraits(x, y, w);
            else if (tab == 2) DrawLife(x, y, w);
            else if (tab == 3) DrawRadiation(x, y, w);
            else DrawEconomy(x, y, w);
        }

        void EnsureStyles()
        {
            int fs = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 48f), 14, 28);
            if (body != null && body.fontSize == fs) return;
            body = new GUIStyle(GUI.skin.label) { fontSize = fs, richText = true }; body.normal.textColor = Color.white;
            head = new GUIStyle(body) { fontStyle = FontStyle.Bold, fontSize = fs + 8 };
            small = new GUIStyle(body) { fontSize = Mathf.Max(11, fs - 3) };
            lbl = new GUIStyle(body) { fontSize = Mathf.Max(11, fs - 2) };
        }

        // ---- a 2-column graph grid helper ----
        Rect GraphRect(float x, float y, float w, int col, int row, float gh)
        {
            float gw = (w - 24f) / 2f;
            return new Rect(x + col * (gw + 24f), y + row * (gh + 18f), gw, gh);
        }

        void DrawPopulation(float x, float y, float w)
        {
            float gh = Mathf.Min(220f, (Screen.height - y - 40f) / 2f - 18f);
            Graph.Draw(GraphRect(x, y, w, 0, 0, gh), txPop, lbl, "total population");
            Graph.Draw(GraphRect(x, y, w, 1, 0, gh), txNiche, lbl, "<color=#8cffa6>drifters</color> / <color=#ff9e4d>rifters</color> / <color=#d2d8e2>snow-eaters</color>");
            Graph.Draw(GraphRect(x, y, w, 0, 1, gh), txVital, lbl, "<color=#8cffa6>births</color> / <color=#ff8080>deaths</color> per 0.5s");
            Graph.Draw(GraphRect(x, y, w, 1, 1, gh), txCause, lbl, "deaths by cause — <color=#cccc66>starve</color> / <color=#ff9e4d>predation</color> / <color=#99b3ff>pressure</color>");
        }

        void DrawTraits(float x, float y, float w) { GUI.Label(new Rect(x, y, w, 30f), "(traits tab — Task 3)", body); }
        void DrawLife(float x, float y, float w) { GUI.Label(new Rect(x, y, w, 30f), "(life tab — Task 4)", body); }
        void DrawRadiation(float x, float y, float w) { GUI.Label(new Rect(x, y, w, 30f), "(radiation tab — Task 5)", body); }
        void DrawEconomy(float x, float y, float w) { GUI.Label(new Rect(x, y, w, 30f), "(economy tab — Task 6)", body); }
    }
}
```

(Delete the stray `partial void SampleTraitsHook();` line — it's not needed; included here only as a reminder that `SampleTraits`/`SampleEconomy` get bodies in Tasks 3/6. Leave the empty `SampleTraits()`/`SampleEconomy()` methods; later tasks fill them.)

- [ ] **Step 3: Add the component to the scene.** Via Coplay MCP: `add_component` `AnalyticsScreen` to GameObject `Ocean Life Colony`. Then in edit mode `save_scene "Scenes/SampleScene"` so it persists.

- [ ] **Step 4: Compile + run.** `check_compile_errors` (clean). `play_game`, press **F3** → full-screen ANALYTICS with the POPULATION tab: four live graphs (total, niche split, births/deaths, death causes). Tab does nothing yet on other tabs (stubs). F3 closes. Cursor frees while open. fps 50.

- [ ] **Step 5 (checkpoint):** F3 opens, POPULATION graphs update live.

---

## Task 3: TRAITS tab (capability-over-time)

The "capability improvements over time" the user asked for: trait averages trending as evolution proceeds.

**Files:** Modify `AnalyticsScreen.cs`.

**Interfaces — Consumes:** `colony.AvgCarnivory/MaxCarnivory`, `colony.AvgEffAll()` (float[F_Count]), `colony.DrifterMass`/`RifterMass`, `colony.AvgMouth/AvgBulk`, `colony.AvgInvest`.

- [ ] **Step 1: Add series + textures.** In the series region add:

```csharp
        Graph.Series sCarn, sMass, sMouth, sBulk, sJaws, sSenses, sInvest;
        Texture2D txCarn, txBody, txEff; Color32[] pxCarn, pxBody, pxEff;
```
In `Start()`:
```csharp
            sCarn = new Graph.Series(1f); sMass = new Graph.Series(3f); sMouth = new Graph.Series(1f); sBulk = new Graph.Series(3f);
            sJaws = new Graph.Series(1f); sSenses = new Graph.Series(1f); sInvest = new Graph.Series(3f);
            txCarn = Graph.NewTex(); txBody = Graph.NewTex(); txEff = Graph.NewTex();
            pxCarn = new Color32[Graph.GW * Graph.GH]; pxBody = new Color32[Graph.GW * Graph.GH]; pxEff = new Color32[Graph.GW * Graph.GH];
```

- [ ] **Step 2: Fill `SampleTraits()`** (replace the empty body):

```csharp
        void SampleTraits()
        {
            sCarn.Push(colony.AvgCarnivory); sInvest.Push(colony.AvgInvest);
            sMass.Push((colony.DrifterMass + colony.RifterMass) * 0.5f); sMouth.Push(colony.AvgMouth); sBulk.Push(colony.AvgBulk);
            var eff = colony.AvgEffAll();
            if (eff != null && eff.Length >= 13) { sJaws.Push(eff[3]); sSenses.Push(eff[6]); }   // F_Crack=3 (jaws), F_Sense=6
            Graph.Render(txCarn, pxCarn, (sCarn, new Color(1f, 0.5f, 0.4f), 1f), (sInvest, new Color(0.7f, 0.7f, 0.7f), Mathf.Max(sInvest.vmax, 1f)));
            float bMax = Mathf.Max(sMass.vmax, sBulk.vmax, sMouth.vmax, 1f);
            Graph.Render(txBody, pxBody, (sMass, new Color(0.6f, 0.8f, 1f), bMax), (sBulk, new Color(1f, 0.8f, 0.4f), bMax), (sMouth, new Color(0.5f, 1f, 0.6f), bMax));
            Graph.Render(txEff, pxEff, (sJaws, new Color(1f, 0.6f, 0.5f), 1f), (sSenses, new Color(0.7f, 0.9f, 1f), 1f));
        }
```

- [ ] **Step 3: Fill `DrawTraits`** (replace the stub):

```csharp
        void DrawTraits(float x, float y, float w)
        {
            float gh = Mathf.Min(220f, (Screen.height - y - 40f) / 2f - 18f);
            Graph.Draw(GraphRect(x, y, w, 0, 0, gh), txCarn, lbl, "<color=#ff8066>carnivory</color> / <color=#b3b3b3>investment</color>");
            Graph.Draw(GraphRect(x, y, w, 1, 0, gh), txBody, lbl, "body — <color=#99ccff>mass</color> / <color=#ffcc66>bulk</color> / <color=#80ff99>mouth</color>");
            Graph.Draw(GraphRect(x, y, w, 0, 1, gh), txEff, lbl, "<color=#ff9980>jaws</color> / <color=#b3e0ff>senses</color> (avg invest)");
            GUI.Label(new Rect(x + (w - 24f) / 2f + 24f, y + gh + 18f, (w - 24f) / 2f, 200f),
                $"now:\ncarnivory {colony.AvgCarnivory:F2} (max {colony.MaxCarnivory:F2})\nmass {(colony.DrifterMass + colony.RifterMass) * 0.5f:F2}  bulk {colony.AvgBulk:F2}  mouth {colony.AvgMouth:F2}\ninvestment {colony.AvgInvest:F2}", body);
        }
```

- [ ] **Step 4: Compile + run.** F3 → Tab to TRAITS: three live graphs trend as the population evolves; the readout shows current values. fps 50.

- [ ] **Step 5 (checkpoint).**

---

## Task 4: LIFE tab (lifespans)

**Files:** Modify `AnalyticsScreen.cs`.

**Interfaces — Consumes:** `colony.AvgLifespan`, `colony.LifeHistogram` (int[12], 5s buckets).

- [ ] **Step 1: Add a lifespan series + texture.** Series region:
```csharp
        Graph.Series sLife; Texture2D txLife; Color32[] pxLife;
```
`Start()`:
```csharp
            sLife = new Graph.Series(10f); txLife = Graph.NewTex(); pxLife = new Color32[Graph.GW * Graph.GH];
```
In `Sample()` add (after the population renders): `sLife.Push(colony.AvgLifespan); Graph.Render(txLife, pxLife, (sLife, new Color(0.8f, 1f, 0.8f), Mathf.Max(sLife.vmax, 10f)));`

- [ ] **Step 2: Fill `DrawLife`** (replace the stub) — the running-avg graph + a histogram drawn as bars:

```csharp
        void DrawLife(float x, float y, float w)
        {
            float gh = Mathf.Min(240f, (Screen.height - y - 40f) / 2f - 18f);
            Graph.Draw(GraphRect(x, y, w, 0, 0, gh), txLife, lbl, $"average lifespan (s) — now {colony.AvgLifespan:F1}");
            // histogram: lifespans bucketed in 5s bins
            var h = colony.LifeHistogram; int max = 1; for (int i = 0; i < h.Length; i++) max = Mathf.Max(max, h[i]);
            var rr = GraphRect(x, y, w, 1, 0, gh);
            GUI.Label(new Rect(rr.x, rr.y, rr.width, lbl.fontSize + 4f), "lifespan distribution (5s buckets)", lbl);
            float bx = rr.x, by = rr.y + lbl.fontSize + 6f, bw = rr.width / h.Length, bh = rr.height - lbl.fontSize - 6f;
            var prev = GUI.color;
            for (int i = 0; i < h.Length; i++)
            {
                float frac = (float)h[i] / max; float barH = frac * bh;
                GUI.color = new Color(0.5f, 0.85f, 0.6f, 0.9f);
                GUI.DrawTexture(new Rect(bx + i * bw + 1f, by + bh - barH, bw - 2f, barH), Texture2D.whiteTexture);
            }
            GUI.color = prev;
        }
```

- [ ] **Step 3: Compile + run.** F3 → LIFE: the avg-lifespan line + a histogram of how long creatures live. fps 50.

- [ ] **Step 4 (checkpoint).**

---

## Task 5: RADIATION tab (animal + plant census, clickable)

Move the live radiation here (it leaves F2 in Task 7). Animal species + plant strains, hover for stats, click to fly — reusing `colony.Census()`, `colony.PlantCensus()`, `colony.WarpTo()`, `colony.WarpToPlant()`.

**Files:** Modify `AnalyticsScreen.cs`.

**Interfaces — Consumes:** `colony.Census()` (List<Species>), `colony.PlantCensus()` (List<PlantSpecies>), `colony.WarpTo(genus, species)`, `colony.WarpToPlant(name)`.

- [ ] **Step 1: Cache the censuses on the sample timer.** Series region:
```csharp
        System.Collections.Generic.List<Life.OceanColony.Species> census;
        System.Collections.Generic.List<Life.OceanColony.PlantSpecies> plantCensus;
```
In `Sample()` add: `census = colony.Census(); plantCensus = colony.PlantCensus();`

- [ ] **Step 2: Fill `DrawRadiation`** (replace the stub) — two columns, animals left, plants right, each a clickable list:

```csharp
        void DrawRadiation(float x, float y, float w)
        {
            float colW = (w - 24f) / 2f, rh = small.fontSize + 6f;
            GUI.Label(new Rect(x, y, colW, rh), "<b>ANIMALS</b>  <color=#67727f>(click to fly)</color>", body);
            GUI.Label(new Rect(x + colW + 24f, y, colW, rh), "<b><color=#9be7a0>PLANTS</color></b>  <color=#67727f>(click to fly)</color>", body);
            float ay = y + body.fontSize + 8f, py = ay;
            if (census != null)
                foreach (var s in census)
                {
                    if (ay > Screen.height - 40f) break;
                    string hex = s.vent ? "ff9e4d" : "8cffa6";
                    if (GUI.Button(new Rect(x, ay, colW, rh), $"<color=#{hex}>{s.genus} {s.species}</color> <b>×{s.count}</b>  <color=#9aa6b2>{s.desc}</color>", small) && colony != null) colony.WarpTo(s.genus, s.species);
                    ay += rh;
                }
            if (plantCensus != null)
                foreach (var p in plantCensus)
                {
                    if (py > Screen.height - 40f) break;
                    if (GUI.Button(new Rect(x + colW + 24f, py, colW, rh), $"<color=#9be7a0>{p.name}</color>  <color=#9aa6b2>{(p.frac * 100f):F0}%</color>", small) && colony != null) colony.WarpToPlant(p.name);
                    py += rh;
                }
        }
```

- [ ] **Step 3: Compile + run.** F3 → RADIATION: animal species (left) + plant strains (right), both clickable to warp (cursor is free while F3 is open). fps 50.

- [ ] **Step 4 (checkpoint).**

---

## Task 6: ECONOMY tab (producers over time)

**Files:** Modify `AnalyticsScreen.cs`.

**Interfaces — Consumes:** `colony.PlanktonDensity/PlanktonTough/PlanktonToxic/PlanktonLight`, `colony.SnowDensity`.

- [ ] **Step 1: Add series + textures.** Series region:
```csharp
        Graph.Series sPlk, sSnowD, sTough, sToxic, sPLight; Texture2D txProd, txDef; Color32[] pxProd, pxDef;
```
`Start()`:
```csharp
            sPlk = new Graph.Series(0.5f); sSnowD = new Graph.Series(0.5f); sTough = new Graph.Series(0.5f); sToxic = new Graph.Series(0.5f); sPLight = new Graph.Series(1f);
            txProd = Graph.NewTex(); txDef = Graph.NewTex(); pxProd = new Color32[Graph.GW * Graph.GH]; pxDef = new Color32[Graph.GW * Graph.GH];
```

- [ ] **Step 2: Fill `SampleEconomy()`** (replace the empty body):
```csharp
        void SampleEconomy()
        {
            sPlk.Push(colony.PlanktonDensity); sSnowD.Push(colony.SnowDensity); sPLight.Push(colony.PlanktonLight);
            sTough.Push(colony.PlanktonTough); sToxic.Push(colony.PlanktonToxic);
            float pMax = Mathf.Max(sPlk.vmax, sSnowD.vmax, 0.5f);
            Graph.Render(txProd, pxProd, (sPlk, new Color(0.5f, 0.9f, 0.55f), pMax), (sSnowD, new Color(0.82f, 0.85f, 0.92f), pMax), (sPLight, new Color(1f, 0.95f, 0.5f), 1f));
            Graph.Render(txDef, pxDef, (sTough, new Color(0.6f, 0.66f, 0.72f), 1f), (sToxic, new Color(0.72f, 0.4f, 0.78f), 1f));
        }
```

- [ ] **Step 3: Fill `DrawEconomy`** (replace the stub):
```csharp
        void DrawEconomy(float x, float y, float w)
        {
            float gh = Mathf.Min(240f, (Screen.height - y - 40f) / 2f - 18f);
            Graph.Draw(GraphRect(x, y, w, 0, 0, gh), txProd, lbl, "producers — <color=#80e68c>plankton</color> / <color=#d2d8e2>snow</color> / <color=#fff080>plant light</color>");
            Graph.Draw(GraphRect(x, y, w, 1, 0, gh), txDef, lbl, "plant defenses — <color=#99b3bf>tough</color> / <color=#b866c7>toxic</color>");
        }
```

- [ ] **Step 4: Compile + run.** F3 → ECONOMY: producer + plant-defense trends. fps 50.

- [ ] **Step 5 (checkpoint).**

---

## Task 7: Trim F2 (Dashboard) to orientation-only

Now that the deep content lives on F3, shrink F2 to spatial/now info: the global bar, the WORLD local-environment readout, and the live guild counts. Remove the LIFE/EVOLUTION/EVENTS tabs and the graphs/census from `Dashboard`.

**Files:** Modify `Dashboard.cs`.

- [ ] **Step 1: Collapse the tab system.** In `Dashboard.OnGUI`, remove the Tab-row drawing and the `tab`-switch (`DrawLife`/`DrawEvolution`/`DrawEvents`); always draw the global bar + the World readout + a guild-count line. Replace the `// ---- TAB ROW ----` block and the `// ---- ACTIVE TAB ----` block with:

```csharp
            // F2 is orientation-only now (deep analytics moved to F3). Show where-you-are + guild counts.
            DrawWorld(ref y, x, w, lineH);
            int surf = colony != null ? colony.Drifters : 0, deep = colony != null ? colony.Rifters : 0, snowEat = colony != null ? colony.Detritivores : 0;
            GUI.Label(new Rect(x, y, w, lineH), $"<color=#8cffa6>drifters {surf}</color>  <color=#ff9e4d>rifters {deep}</color>  <color=#d2d8e2>snow {snowEat}</color>   <color=#67727f>[F3 analytics]</color>", body); y += lineH;
```

- [ ] **Step 2: Update `ContentHeight`** to the orientation height only:
```csharp
        float ContentHeight(float w, float lineH, float graphH, float smH)
        {
            float sh = (stats != null) ? body.CalcHeight(new GUIContent(stats.Readout), w) : lineH * 8f;
            return sh + lineH * 2.2f;
        }
```

- [ ] **Step 3: Delete the now-dead members** from `Dashboard`: the `Series` class + `sAlive/sSurf/sDeep/sSnowSeries/sEnergy`, the `texPop/texNiche/texEnergy`+`pop/niche/energy` arrays, `NewTex`, `Redraw`, `DrawGraph`, `DrawLife`, `DrawEvolution`, `DrawSpeciesTip`, `DrawPlantTip`, `DrawEvents`, `BaseOf`, `census`, `plantCensus`, `hoverSpecies`, `hoverPlant`, and the sampling block in `Update` that pushed the series / built census (keep only the F2 toggle + `=`/`-` scale keys). Keep `DrawWorld`. (Removing these is safe — the radiation/graphs now live in `AnalyticsScreen`.)

- [ ] **Step 4: Compile + run.** `check_compile_errors` (clean — fix any leftover references). F2 = compact orientation panel (global bar + world readout + guild counts, no tabs/graphs). F3 = the full analytics. Confirm both, fps 50.

- [ ] **Step 5: Persist.** Stop → `save_scene "Scenes/SampleScene"` (the `AnalyticsScreen` component + trimmed Dashboard are in the scene). 

- [ ] **Step 6 (checkpoint):** F2 orientation-only, F3 analytics, both clean.

---

## Self-Review

**Spec coverage:** F2 orientation-only (Task 7) ✓; F3 full-screen live (Tasks 2-6) ✓; births/deaths + death causes (Task 2 POPULATION) ✓; carnivory + capability-over-time (Task 3 TRAITS) ✓; lifespans (Task 4 LIFE) ✓; radiation incl. plants (Task 5) ✓; economy (Task 6) ✓; instrumentation — lifespans, vital-rate counters, trait history via the sample timer (Task 1 + the per-tab Sample* methods) ✓; cheap (all sampling on the 0.5s timer, never per-frame) ✓; cursor freed while open (Task 2 `ToggleShow`) ✓.

**Placeholder scan:** the Task 2 skeleton ships with empty `SampleTraits()/SampleEconomy()` and stub `DrawTraits/Life/Radiation/Economy` **intentionally** (so it compiles + runs after Task 2); Tasks 3-6 replace each with full code. The stray `partial void SampleTraitsHook();` is called out for deletion in Task 2 Step 2's note. No TBD/"handle errors" placeholders.

**Type consistency:** `Graph.Series`/`Graph.NewTex`/`Graph.Render`/`Graph.Draw` defined in Task 2, used by Tasks 3-6. `colony` getters consumed match Task 1's produced signatures (`BornTotal`/`DiedTotal`/`StarvedTotal`/`PredDiedTotal`/`CrushDiedTotal`/`AvgLifespan`/`LifeHistogram`/`AvgMouth`/`AvgBulk`) and existing ones (`Population`/`Drifters`/`Rifters`/`Detritivores`/`AvgCarnivory`/`MaxCarnivory`/`AvgEffAll`/`AvgInvest`/`DrifterMass`/`RifterMass`/`PlanktonDensity`/`PlanktonTough`/`PlanktonToxic`/`PlanktonLight`/`SnowDensity`/`Census`/`PlantCensus`/`WarpTo`/`WarpToPlant`). `AvgEffAll()` indices: F_Crack=3 (jaws), F_Sense=6 — matches `OceanColony`'s `F_*` constants.

**Risk notes (carry into execution):** (1) `AnalyticsScreen` must be added to a scene GameObject + saved or F3 does nothing (Task 2 Step 3). (2) Keep ALL aggregation on the sample timer — calling `Census`/`PlantCensus` from `OnGUI` will tank fps (learned twice this project). (3) Task 7 deletes a lot from `Dashboard`; compile iteratively and remove references until clean. (4) `LifeHistogram` is a live array (no per-frame copy) — read-only in the UI.
