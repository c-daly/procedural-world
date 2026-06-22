# Near-Field Embodied Hunting — Phase 1 Implementation Plan (Hunt + Kill Visibility)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace abstract field-predation *for near-field bodies* with an embodied, opportunistic hunt — a carnivore locks a specific nearby prey, physically pursues it (the prey flees), and a probabilistic strike resolves a real A-kills-B at a place and moment, shown with a death throe + burst and a named feed line.

**Architecture:** Pure additions to `OceanColony` (the LOD data tier) plus a small `Swimmer` death mode and a pooled FX helper. The far field keeps the existing per-cell `predPressure` model unchanged; only the ≤150 near-field avatars switch to embodied hunting (exempt from the field roll, reduced cell-HUNT trickle). Catch is already emergent — near-field bodies self-propel by their evolved gait physics and are steered by `desiredHeading`; we only add targeting/steering/strike resolution.

**Tech Stack:** Unity (C#), MonoBehaviour data tier + articulated rigidbody `Swimmer`. No new packages. Spec: `docs/superpowers/specs/2026-06-22-near-field-hunting-design.md` (this is Phase 1 of 3).

**Scope note:** This plan is Phase 1 only (embodied hunt + kill FX). Phase 2 (calorie ledger) and Phase 3 (`perf` estimate + drift, `F_Loco` repurpose) are deferred to their own plans — written after Phase 1 lands and is tuned. Phase 1 keeps the **current** energy model and `c.speed` untouched; kills pay via the existing `predGain`.

## Global Constraints

- **NO git attribution trailers** on any commit (user CLAUDE.md). No `Co-Authored-By`, no "Generated with Claude Code".
- **No unit-test harness exists** (consistent with all prior Life work). Verification is at runtime via the Coplay Unity MCP: `check_compile_errors` → `play_game` → seed/observe → `get_unity_logs` → screenshot. Each task's verification reflects this, not `pytest`.
- **Render pipeline Forward-only** (`PC_RPAsset`); the FX material must be a Forward/`UniversalPipeline`-compatible (or `Sprites/Default`, as the existing haze uses) — invisible under Forward+.
- **`OceanColony` public fields are serialized in the scene.** New `public` dials added by this plan use their code defaults on first add (fine). Do NOT rely on changing a code default of an *existing* serialized field; if an existing dial needs a new value, set it via the inspector/`set_property` + save.
- **LOD invariant:** the hunt FSM + strike live strictly in the near field (only entities in `avatars`); the far field stays the cheap abstract model.
- **Coordinate:** another agent recently landed the banded `PlanktonField` + death-metrics layer. This plan is insulated (it does not touch `PlanktonField`), but re-confirm landmark line numbers before editing — they may have shifted.

---

## File Structure

- **`Assets/ProceduralWorld/Scripts/Life/OceanColony.cs`** (modify) — the data tier. Owns the new `DeathEvent` stream, the near-field hunt FSM, the avatar exemptions, and the kill path. All hunt state and dials live here.
- **`Assets/ProceduralWorld/Scripts/Life/SwimmerBuilder.cs`** (modify) — the `Swimmer` MonoBehaviour gains a death mode (`Die()`): stop the gait + steering, enable gravity so the body sinks, fade, self-destruct.
- **`Assets/ProceduralWorld/Scripts/Life/DeathFX.cs`** (create) — a tiny pooled particle-burst helper for the kill flash, colored by cause. One responsibility: spawn a short burst at a world point.

Current landmark anchors in `OceanColony.cs` (re-confirm before editing):
- `Ent` fields — line ~67 (already has `bornTime`).
- `Update()` near-avatar loop — lines ~211-252; per-avatar `desiredHeading`/`waterVel` set at ~223; cull/Destroy at ~227-237.
- `FarTick` HUNT block — ~469-478; predation-death block — ~503-516.
- `RecordDeath(Ent c, int cause)` — ~631-641 (cause 0 starve / 1 predation / 2 pressure); called at death sites ~488, ~501, ~515.
- `SinkCorpse(Ent, float)` — ~567; `Perception(Ent)` — ~614; `MakeAvatar` — ~329; `Emit(string,int)` — ~678; `Narrative.Name(eff,carnivory)`.
- Dials: `electroKill`/`lateralEvade` ~42, `sizeDefense` ~40, `predGain` ~38. `F_Electro = 12`, `F_Lateral = 11`.

---

## Task 1: Positional DeathEvent stream + named near-field kill feed

Add a public, positional record of *visible* deaths (the foundation Task 2's kills and Task 3's FX consume), and a named feed line for predation kills near the player. Works with the current field predation, so it is verifiable on its own.

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (`DeathEvent` struct + buffer near the `GEvent` block ~671; extend `RecordDeath` ~631; new `EmitDeath` helper).

**Interfaces:**
- Consumes: `viewer` (Transform, set in `Update`), `nearRadius`, `Narrative.Name`, `Emit`.
- Produces: `public struct OceanColony.DeathEvent { float t; Vector3 pos; byte cause; float mass; int killerId; string victim; }`; `public readonly List<DeathEvent> Deaths`; `void RecordDeath(Ent c, int cause, int killerId = -1)` (new optional param, back-compatible with the three existing 2-arg calls).

- [ ] **Step 1: Add the `DeathEvent` struct + ring buffer**

In `OceanColony.cs`, just below the `GEvent`/`Events` declarations (~line 673), add:

```csharp
        // --- positional death stream (FX + named feed read this; only VISIBLE deaths are recorded) ---
        public struct DeathEvent { public float t; public Vector3 pos; public byte cause; public float mass; public int killerId; public string victim; }
        public readonly List<DeathEvent> Deaths = new List<DeathEvent>();
        const int MaxDeaths = 64;
```

- [ ] **Step 2: Add the `EmitDeath` helper**

Add next to `Emit` (~line 678). It records only deaths within `nearRadius` of the viewer (bounds volume + matches "kill-visibility = what you can see"), and posts a named feed line for predation:

```csharp
        // Record a VISIBLE death (within nearRadius) for FX + the feed. cause: 0 starve, 1 predation, 2 pressure.
        void EmitDeath(Ent c, int cause, int killerId)
        {
            if (viewer == null) return;
            if ((c.pos - viewer.position).sqrMagnitude >= nearRadius * nearRadius) return;
            Deaths.Add(new DeathEvent { t = Time.time, pos = c.pos, cause = (byte)cause, mass = c.mass, killerId = killerId, victim = Narrative.Name(c.eff, c.carnivory) });
            if (Deaths.Count > MaxDeaths) Deaths.RemoveAt(0);
            if (cause == 1) Emit($"a {Narrative.Name(c.eff, c.carnivory)} was killed", 2);   // named, near-field; the aggregate counts stay in Log()
        }
```

- [ ] **Step 3: Route `RecordDeath` through `EmitDeath`**

Change the `RecordDeath` signature (~631) to take an optional killer and call `EmitDeath`:

```csharp
        void RecordDeath(Ent c, int cause, int killerId = -1)
        {
            diedSince++; diedTotal++;
            if (cause == 1) { predDiedSince++; predDiedTotal++; }
            else if (cause == 2) { crushDiedSince++; crushDiedTotal++; }
            else starvedTotal++;
            float age = Time.time - c.bornTime;
            lifeSum += age; lifeCount++;
            lifeHist[Mathf.Clamp((int)(age / 5f), 0, lifeHist.Length - 1)]++;
            EmitDeath(c, cause, killerId);
        }
```

(The three existing call sites — `RecordDeath(c, 0)`, `RecordDeath(c, 2)`, `RecordDeath(c, 1)` at ~488/501/515 — are unchanged; they pass `killerId = -1` by default.)

- [ ] **Step 4: Compile**

Coplay MCP `check_compile_errors`. Expected: clean (no new errors).

- [ ] **Step 5: Run + verify named kills appear near the player**

`play_game`. Because carnivory starts near zero, seed some hunters to make predation happen, then observe near them. Via Coplay `execute_script`, call:

```csharp
public static class P1Verify { public static void Seed() {
    var col = UnityEngine.Object.FindFirstObjectByType<ProceduralWorld.Life.OceanColony>();
    col.DebugSeedCarnivory(0.15f, 0.9f, 0.6f);   // 15% become keen hunters
} }
```

Then `get_unity_logs` for `[LIFE]` — `carn` avg should jump. Stand the camera in a populated layer (warp the player camera into a cluster). Open the F2 panel → EVENTS: expect lines like **"a Pelagovenator vorax was killed"** as field-predation kills happen near you. (No FX yet — that's Task 3.)
Expected: named kill lines accrue in EVENTS only when you are near the action; far-away kills do not spam the feed.

- [ ] **Step 6: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "Near-field kills: positional DeathEvent stream + named kill feed (visible deaths only)"
```

---

## Task 2: Near-field embodied hunt FSM + avatar exemption from the field roll

Give each near-field carnivore avatar a lock→pursue→strike→kill loop. The prey flees when it senses the hunter; catch is the bodies' real gait physics; the strike is a probabilistic matchup. Near-field avatars stop dying to the abstract `predPressure` roll and stop drawing the full cell-HUNT (a small scavenging trickle remains so they don't starve between kills).

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (`Ent` hunt fields; dials; the `Update` near loop; new hunt methods; exemptions in `FarTick`).

**Interfaces:**
- Consumes: `avatars` (Dictionary<int,Swimmer>), `nearIds`, `viewer`, `Perception(Ent)`, `electroKill`, `lateralEvade`, `sizeDefense`, `predGain`, `energyCap`, `SinkCorpse`, `RecordDeath(Ent,int,int)` (Task 1), `Swimmer.desiredHeading`, `SwimCenter`.
- Produces: hunt dials (`huntThreshold`, `worthThreshold`, `detectRangeBase`, `strikeRange`, `strikeK`, `loseT`, `strikeCooldown`, `scavengeFrac`, `mealFactorK`); `Ent.huntTarget/strikeCd/loseTimer`; `float Advantage(Ent,Ent)`; `int FindPrey(Ent)`; `void HuntPass()`; `Ent EntById(int)`.

- [ ] **Step 1: Add hunt state to `Ent`**

In the `Ent` class (~67) append:

```csharp
            public int huntTarget = -1; public float strikeCd; public float loseTimer;   // near-field hunting FSM (only used while an avatar exists)
```

- [ ] **Step 2: Add hunt dials**

In the `[Header("Drifters...")]` block near the predation dials (~38), add:

```csharp
        [Header("Near-field hunting")]
        public float huntThreshold = 0.4f;    // carnivory at/above which a near-field body actively hunts
        public float worthThreshold = 1.0f;   // only lock prey whose matchup advantage clears this (opportunistic screen)
        public float detectRangeBase = 35f;   // base sense range to spot prey (scaled by Perception)
        public float strikeRange = 3.5f;      // distance at which a strike is attempted
        public float strikeK = 0.7f;          // kill-probability scale: pKill = saturate(strikeK * advantage)
        public float loseT = 3f;              // seconds out of sense range before giving up the chase
        public float strikeCooldown = 1.0f;   // seconds between strike attempts after a miss
        public float scavengeFrac = 0.25f;    // near-field carnivores still sip this fraction of the cell HUNT (no starving between kills)
        public float mealFactorK = 0.6f;      // a kill's energy = predGain * (mealFactorK * preyMass), capped at energyCap
```

- [ ] **Step 3: Add `EntById` + `Advantage` + `FindPrey` helpers**

Add near `Perception` (~614):

```csharp
        Ent EntById(int id) { for (int i = 0; i < pop.Count; i++) if (pop[i].id == id) return pop[i]; return null; }

        // Relative predator/prey advantage: keen, big hunters beat small, armored, evasive prey. Reuses the
        // same terms the abstract roll uses (acuity / bulk-defense / lateral-evasion), applied to a SPECIFIC pair.
        float Advantage(Ent h, Ent p)
        {
            float acuity = h.carnivory * (0.4f + Perception(h) + electroKill * h.eff[F_Electro]);
            float preyDef = 1f + sizeDefense * p.bulk;
            float evasion = 1f + lateralEvade * p.eff[F_Lateral];
            float sizeAdv = h.mass / (h.mass + p.mass);   // big predator vs small prey
            return acuity * sizeAdv / (preyDef * evasion);
        }

        // Nearest near-field prey worth chasing (advantage >= worthThreshold). Self + non-avatars excluded.
        int FindPrey(Ent hunter)
        {
            float range = detectRangeBase * (0.5f + Mathf.Clamp01(Perception(hunter)));
            float r2 = range * range, bestD = r2; int best = -1;
            foreach (var id in nearIds)
            {
                if (id == hunter.id) continue;
                var p = EntById(id); if (p == null) continue;
                float d2 = (p.pos - hunter.pos).sqrMagnitude;
                if (d2 >= bestD) continue;
                if (Advantage(hunter, p) < worthThreshold) continue;
                bestD = d2; best = id;
            }
            return best;
        }
```

- [ ] **Step 4: Add the kill bookkeeping + `HuntPass`**

Add a per-frame killed set near the avatar fields (~85):

```csharp
        readonly HashSet<int> killedThisFrame = new HashSet<int>();
```

Add the hunt pass (call it from `Update`, Step 5). It runs after all near avatars have their default heading set, overrides headings for engaged hunters/prey, resolves strikes, and queues kills:

```csharp
        // Second pass over near avatars: run the hunt FSM for carnivores. Overrides desiredHeading for the
        // hunter (intercept) and its target (flee, if the prey senses it), and resolves strikes -> kills.
        void HuntPass()
        {
            killedThisFrame.Clear();
            float dt = Time.deltaTime;
            foreach (var id in nearIds)
            {
                var h = EntById(id);
                if (h == null || h.carnivory < huntThreshold) continue;
                if (!avatars.TryGetValue(id, out var hsw) || hsw == null) continue;

                // validate / acquire target
                Ent target = h.huntTarget >= 0 ? EntById(h.huntTarget) : null;
                bool targetNear = target != null && nearIds.Contains(target.id) && avatars.ContainsKey(target.id);
                if (!targetNear) { h.huntTarget = -1; target = null; }
                if (target == null) { int t = FindPrey(h); h.huntTarget = t; if (t >= 0) target = EntById(t); h.loseTimer = 0f; }
                if (target == null) continue;   // nothing worth chasing -> keep the gradient heading from the main loop

                Vector3 toPrey = target.pos - h.pos; float dist = toPrey.magnitude;
                if (dist > detectRangeBase * (0.5f + Mathf.Clamp01(Perception(h))))
                {
                    h.loseTimer += dt; if (h.loseTimer > loseT) h.huntTarget = -1;   // lost it
                    continue;
                }
                h.loseTimer = 0f;

                // PURSUE: hunter intercepts; prey flees IF it senses the hunter
                if (dist > 1e-3f) hsw.desiredHeading = toPrey / dist;
                if (avatars.TryGetValue(target.id, out var psw) && psw != null)
                {
                    float preySense = detectRangeBase * (0.5f + Mathf.Clamp01(Perception(target)));
                    if (dist < preySense) psw.desiredHeading = -toPrey / Mathf.Max(dist, 1e-3f);
                }

                // STRIKE
                h.strikeCd -= dt;
                if (dist < strikeRange && h.strikeCd <= 0f)
                {
                    h.strikeCd = strikeCooldown;
                    float pKill = Mathf.Clamp01(strikeK * Advantage(h, target));
                    if (rng.NextDouble() < pKill && !killedThisFrame.Contains(target.id))
                    {
                        killedThisFrame.Add(target.id);
                        h.energy = Mathf.Min(energyCap, h.energy + predGain * (mealFactorK * target.mass));
                        SinkCorpse(target, 0.3f);
                        RecordDeath(target, 1, h.id);
                        h.huntTarget = -1;
                    }
                }
            }
        }
```

- [ ] **Step 5: Call `HuntPass` + apply kills in `Update`**

In `Update`, immediately after the existing near-avatar loop that sets `desiredHeading`/`waterVel` (after ~line 225, before the cull block ~227), insert:

```csharp
            HuntPass();
            if (killedThisFrame.Count > 0)
            {
                // despawn the killed avatars and drop the ents (swap-remove)
                for (int i = pop.Count - 1; i >= 0; i--)
                    if (killedThisFrame.Contains(pop[i].id))
                    {
                        int kid = pop[i].id;
                        if (avatars.TryGetValue(kid, out var ksw)) { if (ksw != null) Destroy(ksw.gameObject); avatars.Remove(kid); }
                        nearIds.Remove(kid);
                        pop[i] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1);
                    }
            }
```

(In Task 3 the `Destroy(ksw.gameObject)` becomes `ksw.Die()` so it plays a throe instead of vanishing.)

- [ ] **Step 6: Exempt near-field avatars from the field predation roll**

In `FarTick`, guard the predation-death block (~503) so avatars never die to the abstract roll — they die only to embodied strikes. Change:

```csharp
                if (predPressure != null)
```
to:
```csharp
                if (predPressure != null && !avatars.ContainsKey(c.id))
```

- [ ] **Step 7: Reduce the cell-HUNT to a scavenging trickle for avatars**

In `FarTick`'s HUNT block (~469), scale the bite for near-field bodies so they rely on real kills but don't starve in a prey gap. Change:

```csharp
                if (c.carnivory > 0.01f && preyMass != null)
                {
                    int hc = plankton.CellOf(c.pos.x, c.pos.z);
                    float hunt = c.carnivory * (0.4f + Perception(c) + electroKill * c.eff[F_Electro]);            // tendency x acuity
                    float avail = preyMass[hc];
                    float bite = hunt * predGain * (avail / (avail + 4f)) * dt;    // saturating in local prey density
                    c.energy += bite;
                    preyMass[hc] = Mathf.Max(0f, avail - bite);                    // leaves less for the next hunter
                }
```
to:
```csharp
                if (c.carnivory > 0.01f && preyMass != null)
                {
                    int hc = plankton.CellOf(c.pos.x, c.pos.z);
                    float hunt = c.carnivory * (0.4f + Perception(c) + electroKill * c.eff[F_Electro]);            // tendency x acuity
                    float avail = preyMass[hc];
                    float scav = avatars.ContainsKey(c.id) ? scavengeFrac : 1f;    // near-field bodies eat mostly by real kills; this is a thin scavenging subsidy
                    float bite = hunt * predGain * (avail / (avail + 4f)) * scav * dt;
                    c.energy += bite;
                    preyMass[hc] = Mathf.Max(0f, avail - bite * scav);
                }
```

- [ ] **Step 8: Compile**

`check_compile_errors`. Expected: clean.

- [ ] **Step 9: Run + verify an embodied chase ending in a kill**

`play_game`. Seed hunters and bring the camera into a cluster (reuse the Task 1 `execute_script` seeder + warp the player camera into a populated layer). Watch a hunter avatar: it should turn toward a specific nearby prey, the prey should swim away, and on closing to within `strikeRange` the prey should vanish (Task 3 adds the throe) with a **"a … was killed"** line and the hunter's energy ticking up. `get_unity_logs` `[LIFE]`/`[METRICS]`: `pred` deaths should accrue; the near-field carnivores should persist (not starve out). 
Tune: if hunters never catch anything, raise `strikeRange`/`strikeK` or lower `worthThreshold`; if they kill instantly/too often, lower `strikeK` or raise `worthThreshold`; if near-field carnivores starve, raise `scavengeFrac` or `mealFactorK`.

- [ ] **Step 10: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "Near-field embodied hunting: lock->pursue->strike->kill; avatars exempt from the field roll (scavenge trickle)"
```

---

## Task 3: Death throe + kill burst FX

Make the kill legible in-world: the struck body stops swimming, sinks under gravity, fades, and self-destructs; a short red burst marks the strike point.

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/SwimmerBuilder.cs` (add `Swimmer.Die()` + dead handling in `FixedUpdate`).
- Create: `Assets/ProceduralWorld/Scripts/Life/DeathFX.cs` (pooled burst).
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (build/own a `DeathFX`; call `Die()` + `Burst` on a kill).

**Interfaces:**
- Consumes: `Swimmer.drags` (rigidbodies), the existing `HazeSprite`-style material pattern.
- Produces: `Swimmer.Die()`; `DeathFX.Burst(Vector3 pos, int cause)`.

- [ ] **Step 1: Add a death mode to `Swimmer`**

In `SwimmerBuilder.cs`, in the `Swimmer` class, add a `dead` flag, guard `FixedUpdate`, and add `Die()`:

```csharp
        bool dead; float deadAge;
        public void Die()
        {
            if (dead) return; dead = true;
            for (int i = 0; i < drags.Count; i++) if (drags[i].rb != null) drags[i].rb.useGravity = true;   // the corpse sinks
        }
```

Change `FixedUpdate` from:

```csharp
        void FixedUpdate() { Step(Time.fixedDeltaTime); SteerToward(); }
```
to:
```csharp
        void FixedUpdate()
        {
            if (dead)
            {
                // no gait, no steering -- only the drag in Step keeps it sinking slowly through the water; then despawn
                for (int i = 0; i < drags.Count; i++)
                {
                    var d = drags[i]; if (d.rb == null) continue;
                    Vector3 v = d.rb.linearVelocity - waterVel;
                    d.rb.AddForce(-(perpDrag * Vector3.ProjectOnPlane(v, d.rb.transform.forward) + alongDrag * Vector3.Project(v, d.rb.transform.forward)) * d.area);
                }
                deadAge += Time.fixedDeltaTime;
                if (deadAge > 1.4f) Destroy(gameObject);
                return;
            }
            Step(Time.fixedDeltaTime); SteerToward();
        }
```

- [ ] **Step 2: Compile (Swimmer change in isolation)**

`check_compile_errors`. Expected: clean. (No behaviour change yet — nothing calls `Die()`.)

- [ ] **Step 3: Create `DeathFX.cs`**

```csharp
using UnityEngine;

namespace ProceduralWorld.Life
{
    // A one-shot kill burst: a short red puff at the strike point so a death READS in-world. Re-emits from a
    // single pooled ParticleSystem (Burst), so a flurry of kills costs one system, not N GameObjects.
    public class DeathFX : MonoBehaviour
    {
        ParticleSystem ps;

        void Awake()
        {
            ps = gameObject.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = false; main.playOnAwake = false;
            main.startLifetime = 0.6f; main.startSpeed = 2.5f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.25f, 0.7f);
            main.maxParticles = 400;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = 0f;
            var em = ps.emission; em.enabled = true; em.rateOverTime = 0f;   // burst-only
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.4f;
            var rend = ps.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.material = new Material(Shader.Find("Sprites/Default"));   // Forward-safe, like the haze
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // cause: 0 starve (grey), 1 predation (red), 2 pressure (blue)
        public void Burst(Vector3 pos, int cause)
        {
            transform.position = pos;
            var main = ps.main;
            main.startColor = cause == 1 ? new Color(0.85f, 0.12f, 0.12f, 0.9f)
                            : cause == 2 ? new Color(0.4f, 0.6f, 1f, 0.8f)
                            : new Color(0.7f, 0.7f, 0.72f, 0.7f);
            ps.Emit(cause == 1 ? 24 : 12);
        }
    }
}
```

- [ ] **Step 4: Build a `DeathFX` in `OceanColony.Start` + field**

Add a field near `haze` (~89):

```csharp
        DeathFX deathFX;
```

In `Start()`, after `BuildHaze();` (~111), add:

```csharp
            deathFX = new GameObject("DeathFX").AddComponent<DeathFX>();
            deathFX.transform.SetParent(transform, false);
```

- [ ] **Step 5: Fire the throe + burst on a kill**

In `Update`, in the kill-application block from Task 2 Step 5, change the despawn line. Replace:

```csharp
                        if (avatars.TryGetValue(kid, out var ksw)) { if (ksw != null) Destroy(ksw.gameObject); avatars.Remove(kid); }
```
with:
```csharp
                        if (avatars.TryGetValue(kid, out var ksw)) { if (ksw != null) ksw.Die(); avatars.Remove(kid); }   // throe instead of vanish; the Swimmer self-destructs after it sinks
                        if (deathFX != null) deathFX.Burst(pop[i].pos, 1);
```

(Removing it from the `avatars` dict but NOT destroying it hands the GameObject's lifetime to the `Swimmer` throe; the cull loop won't touch it because it's no longer in `avatars`.)

- [ ] **Step 6: Compile**

`check_compile_errors`. Expected: clean.

- [ ] **Step 7: Run + verify the visible kill**

`play_game`, seed hunters (Task 1 seeder), bring the camera into a cluster. On a kill expect: a **red burst** at the strike point and the prey body **tumbling + sinking** for ~1.4 s before it disappears (not an instant pop). Confirm fps holds at the avatar cap. Screenshot a kill (render `Camera.main` to a RenderTexture; OnGUI overlays won't appear, but the 3D burst + throe will).
Tune: burst count/size in `DeathFX.Burst`; throe duration (`deadAge > 1.4f`) in `Swimmer.FixedUpdate`.

- [ ] **Step 8: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/Life/SwimmerBuilder.cs Assets/ProceduralWorld/Scripts/Life/DeathFX.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "Kill FX: death throe (sink + fade) + red strike burst at the kill point"
```

---

## Self-Review

**Spec coverage (Phase 1 scope):**
- Embodied hunt FSM (SEEK→LOCK→PURSUE→STRIKE→give up) → Task 2 (`HuntPass`, `FindPrey`, `loseTimer`). ✓
- Physics catch (bodies pursue/flee by their own gait via `desiredHeading`) → Task 2 Step 4 (heading overrides; no scripted speed). ✓
- Probabilistic bite from the trait matchup → Task 2 (`Advantage` + `pKill = saturate(strikeK·advantage)`). ✓
- Real A→B with killer + place → Task 1 (`DeathEvent` w/ `killerId`) + Task 2 (`RecordDeath(target,1,h.id)`). ✓
- Avatars exempt from the field roll + scavenging trickle → Task 2 Steps 6-7. ✓
- Kill-visibility FX (throe + burst + named feed) → Task 1 (feed) + Task 3 (throe + burst). ✓
- *Deferred (not Phase 1):* calorie ledger, `perf` estimate/drift, `F_Loco` repurpose — own plans.

**Placeholder scan:** No TBD/TODO; every code step shows full code. Verification uses the project's runtime loop (compile/seed/observe), not stub tests. ✓

**Type consistency:** `RecordDeath(Ent,int,int=-1)` defined in Task 1, called with the killer in Task 2; `EntById`/`Advantage`/`FindPrey`/`HuntPass` defined in Task 2 and used only there; `killedThisFrame` declared once (Task 2 Step 4) and consumed in `HuntPass` + `Update` (Step 5); `Swimmer.Die()` defined Task 3 Step 1, called Task 3 Step 5; `DeathFX.Burst(Vector3,int)` defined Task 3 Step 3, called Step 5. Hunt dials declared once (Task 2 Step 2). ✓

**Ordering note:** Task 2 Step 5's despawn line is rewritten in Task 3 Step 5 — intended (Task 2 ships with `Destroy`, Task 3 upgrades it to `Die()` + burst).

---

## Roadmap (Phases 2 & 3 — own plans, written after Phase 1 lands)

- **Phase 2 — Calorie ledger.** Assimilation efficiency (carnivore > herbivore), Kleiber `mass^0.75` basal, **effort-based locomotion cost** (near = physics work, far = distance), **mass-scaled reserves** replacing the flat `energyCap`, meal bolus. Makes chasing costly and "parts not free." Big retune (boom-bust sensitivity) → all soft dials.
- **Phase 3 — `perf` estimate + drift.** `Ent.perf` sampled per-lineage off-screen, **used-as-stored on far→near then drifting to measured physics**, carried back out; far-field `Move` + far-field predation read `perf`; `F_Loco` repurposed from a free speed scalar to a thrust investment; movement metric for the analytics screen.

---

## Execution Handoff

Plan complete and saved to `docs/superpowers/plans/2026-06-22-near-field-hunting-phase1.md`. Two execution options:

1. **Subagent-Driven (recommended)** — I dispatch a fresh subagent per task, review between tasks, fast iteration.
2. **Inline Execution** — execute tasks in this session with checkpoints for review.

Which approach?
