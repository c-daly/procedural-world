# SP2 + SP3 Embodied Energetics Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make a body's *speed* selectively meaningful — speed wins predatory pursuits/escapes (SP3) and costs real mechanical work (SP2) — with no authored "fast is good" term, reading both benefit and cost off the same live EBT body.

**Architecture:** SP2 retargets the existing `LocoCostGain` burn seam from the pre-embodiment species-SwimPerf cache to the live `SteerableEbtBody.WorkDone` ledger (already SI Joules, already drift-free). SP3 adds a deterministic persistent-pursuit predation pass under `smallWorld`: a uniform spatial hash → light-gated radius detection → sticky target lock → pursuit/flee heading override → a per-pair grip integral that converts held contact into a single-channel kill-transfer. Everything advances on the fixed step, resolves in Ent-id order, and uses no new RNG.

**Tech Stack:** Unity C# (Mono), the `ProceduralWorld.Life` assembly. `SwimEval.Sim` (pure/deterministic EBT integrator). NUnit EditMode/PlayMode tests (Unity Test Runner — **RUN BY THE USER**, there is no test-runner tool in this environment).

## Global Constraints

- **Determinism is a hard requirement.** No new RNG stream. All new per-tick work resolves in **Ent-id order** (order-independent). No async, no `Time.*` in sim logic, no mutable static state. (`sim-determinism-restored`, `physical-substrate-redesign-direction`.)
- **Gate-0 byte-identity.** Every phase ships default-OFF / identity-gated. At `LocoCostGain=0` and `EncounterGain=0` the burn block and the predation path must read **nothing new** — byte-for-byte the current code, including the `rng.NextDouble()` draw position at `OceanColony.cs:1392`.
- **Oracle re-baseline is by design, not regression.** A behaviour-changing ramp (`LocoCostGain>0`, capture live) changes the embodied checksum. Re-seed `EmbodiedOracleTests.EXPECTED` when a phase's change is accepted; keep the **two-framerate test green** throughout (framerate-independence is invariant).
- **`N` is derived, never tuned.** `N = SimUnits.JoulesPerSimEnergy(metabolicRate)` is a measurement. If balance breaks, move the labelled **ramp** (`LocoCostGain`), never `N`. Economy magnitudes (`senseRadius`, `gripRate`, `transferFrac`, …) are **live-tuned** per the Wave-4 protocol (boom-bust-sensitive, no unit tests → verify each change live, commit small).
- **Scope gate:** the new predation model runs **only under `smallWorld`**; the legacy (non-`smallWorld`) mean-field path is untouched. Only carnivore-eats-animal becomes contact-based; field foraging (plankton/snow/vent) is unchanged.
- **Git:** targeted `git add` of the specific files each task names — **never** `-A`, never stage `Assets/ProceduralWorld/Sky.mat` or `Assets/Scenes/SampleScene.unity`. **No attribution trailers** in commit messages (no `Co-Authored-By`, no "Generated with Claude Code").
- **Verification reality:** the user runs Unity tests and drives live-play checks (`play_game`/`stop_game`/`execute_script`/`get_unity_logs` are controller tools, but the *test-runner* is user-run). Steps that say "run the test" mean **ask the user to run it in the Test Runner and report the result.**

---

## File Structure

- **Create** `Assets/ProceduralWorld/Scripts/Life/SpatialHash.cs` — a pure, deterministic uniform-grid neighbour index over `Ent` positions. One responsibility: `Build(pop)` + `Query(pos, radius, buffer)`. No Unity types beyond `Vector3`, no RNG, EditMode-testable in isolation.
- **Create** `Assets/ProceduralWorld/Tests/SpatialHashTests.cs` — EditMode unit tests for the hash (build/query correctness, id-order determinism).
- **Create** `Assets/ProceduralWorld/Tests/PredationPursuitTests.cs` — EditMode unit tests for the pure grip integral + strike-range geometry helper (Task 4's deterministic core, extracted as static pure functions).
- **Modify** `Assets/ProceduralWorld/Scripts/Life/Ent.cs` — add `workPrev`, `preyTargetId`, `grip` per-Ent scratch.
- **Modify** `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` — SP2 burn retarget (`~:1291-1328`); new predation sense/pursuit/grip passes; gate the legacy `bite`/mortality channels on `EncounterGain`; new knobs + telemetry.
- **Modify** `Assets/ProceduralWorld/Tests/EmbodiedOracleTests.cs` — re-seed `EXPECTED` at P1 and P3 (comment records each re-baseline + why).

**Interfaces produced across tasks (so out-of-order readers agree on names/types):**

```csharp
// SpatialHash.cs (Task 3)
internal sealed class SpatialHash {
    internal SpatialHash(float cellSize, int expectedCount);
    internal void Build(System.Collections.Generic.List<Ent> pop);   // id-order insert (pop is already id-ascending)
    internal int  Query(Vector3 at, float radius, int[] outIdx);      // fills outIdx with pop-indices within radius; returns count (clamped to outIdx.Length)
}

// Ent.cs (Task 1 + Task 3)
public float workPrev;      // last tick's body.WorkDone (SP2 debit; SI Joules). Reset in ResetEnt.
public int   preyTargetId;  // SP3 sticky lock: id of the pursued prey Ent, -1 = none. Reset in ResetEnt.
public float grip;          // SP3 pursuit accumulator [0, gripThreshold]. Reset in ResetEnt.

// OceanColony.cs predation helpers (Task 3/4) — pure statics so EditMode can test them:
internal static float BodyRadius(Ent e);                                   // isometric length scale from mBodyEval;
                                                                           //   strike range = BodyRadius(pred)+BodyRadius(prey)+strikeReach
internal static float GripStep(float grip, float dist, float strikeRange,  // deterministic integral; returns new grip
    float gripRate, float releaseRate, float gripThreshold, float dt);
```

---

## Task 1 (P0): SP2 — retarget the loco-cost debit to the live WorkDone ledger, inert

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/Ent.cs` (add `workPrev`)
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs:520-546` (reset `workPrev`), `:1291-1328` (burn branch)

**Interfaces:**
- Consumes: `SteerableEbtBody.WorkDone` (`SteerableEbtBody.cs:51`), `SimUnits.JoulesPerSimEnergy(metabolicRate)`.
- Produces: `Ent.workPrev`; a `c.body != null` sub-branch inside the existing `if (LocoCostGain > 0f)` block that debits `(body.WorkDone − workPrev)/N`.

**Deliverable:** at `LocoCostGain=0`, byte-identical (embodied oracle unchanged). The new path is *wired but inert*.

- [ ] **Step 1: Add the field to `Ent.cs`.** After `public Vector3 posLoco;` (`Ent.cs:19`) add:

```csharp
// SP2 (energy-from-work): last tick's cumulative body.WorkDone (SI Joules). The per-tick increment
// (WorkDone - workPrev) is the real mechanical work this body did (shed-wake KE + axial-drag dissipation,
// drift-free by construction), debited to c.energy /N. Reset in ResetEnt; init 0 (a fresh body's LiveWork=0).
// Plain per-Ent scratch: no RNG, not serialized, not in any census/checksum -> byte-neutral at gain 0.
public float workPrev;
```

- [ ] **Step 2: Reset it in `ResetEnt`.** After `e.body = null;` (`OceanColony.cs:545`) add `e.workPrev = 0f;` (a fresh `MakeBody` in `Add` starts `LiveWork=0`, so 0 is the correct baseline).

- [ ] **Step 3: Add the live-ledger sub-branch in the burn block.** In `OceanColony.cs`, inside `if (LocoCostGain > 0f)` (`:1291`), replace the species-cache `dELoco` computation (`:1300-1326`) so the live body takes precedence and the cache remains the `c.body == null` (legacy) fallback:

```csharp
float dELoco = 0f;
if (c.body != null)
{
    // EMBODIED (smallWorld): debit the body's REAL integrated mechanical work this tick. LiveWork is SI Joules
    // (pWake + wDrag, RhoWater=1000) and DRIFT-FREE (AddWorldDrift does no work) -> no CurrentVel subtraction,
    // no species cache. Increment only (LiveWork is monotone), sanitized finite.
    float w = c.body.WorkDone;
    float dW = w - c.workPrev;
    c.workPrev = w;
    if (dW > 0f)
    {
        dELoco = dW / SimUnits.JoulesPerSimEnergy(metabolicRate);
        if (float.IsNaN(dELoco) || float.IsInfinity(dELoco)) dELoco = 0f;
        float basalPerSec = metabolicRate * c.mass;
        if (basalPerSec > 1e-6f) { _locoRealRatioSum += (dELoco / cDt) / basalPerSec; _locoRealCount++; }
    }
}
else
{
    int serial = _taxonomy.SerialOf(c.plan);
    if (serial >= 0 && _swimCache.TryGetPerf(serial, out var perf))
    {
        Vector3 swimDelta = (c.pos - c.posLoco) - CurrentVel(c.pos) * cDt;
        float work = perf.costOfTransport * c.mBodyEval * swimDelta.magnitude;   // SI mechanical work [J]
        dELoco = work / SimUnits.JoulesPerSimEnergy(metabolicRate);
        if (float.IsNaN(dELoco) || float.IsInfinity(dELoco)) dELoco = 0f;
        float basalPerSec = metabolicRate * c.mass;
        if (basalPerSec > 1e-6f) { _locoRealRatioSum += (dELoco / cDt) / basalPerSec; _locoRealCount++; }
    }
}
float burnLoco = burnBase + dELoco * SessileGate(c);
burn = Mathf.Lerp(burnDrag, burnLoco, LocoCostGain);
```

(Leave the `else` gate-0 branch at `:1330-1352` untouched — it stays byte-identical.)

- [ ] **Step 4: Confirm gate-0 byte-identity (user-run).** Ask the user to run `EmbodiedOracleTests.Embodied_oracle_is_reproducible_at_seed_20260621` (scene `smallWorld=true`). Expected: **PASS unchanged** — `LocoCostGain` defaults to 0, so the new branch is never entered; `WorkDone` is read by nothing.
Also confirm compile: `check_compile_errors` clean.

- [ ] **Step 5: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/Ent.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "feat(SP2): retarget LocoCostGain debit to live WorkDone ledger (drift-free SI Joules), inert at gain 0"
```

---

## Task 2 (P1): SP2 — ramp LocoCostGain live, re-baseline the oracle

**Files:**
- Modify: `Assets/ProceduralWorld/Tests/EmbodiedOracleTests.cs` (re-seed `EXPECTED`)

**Interfaces:**
- Consumes: Task 1's live-ledger debit.
- Produces: a non-zero `LocoCostGain` operating point + a re-baselined embodied oracle.

**Deliverable:** energy-from-work is live; per-guild `[CAP]` stays healthy across a seed sweep; oracle re-seeded.

This is a **LIVE tuning task** (Wave-4 protocol), not a code-logic change. One variable (`LocoCostGain`), verified live, committed small.

- [ ] **Step 1: Measure the raw magnitude first.** With `LocoCostGain=0` but `logLoco=true`, play `smallWorld` to maturity and read `[LOCO]`: the realized loco/basal ratio the population *would* pay. Design expectation: comparable-to-2–3× basal (a predicted consequence, not a target). Record the number.

- [ ] **Step 2: Ramp in small increments.** Set `LocoCostGain` to a small value (e.g. 0.25), play to maturity, read `[CAP]` per-guild i/m + `[LIFE]` shares + `[CHURN]` + `GuildProbe.MeasureGuilds`. Confirm no guild starves (`[CAP]` i/m collapsing <1) and the chemo canary survives. Step toward 1.0 as balance allows. If a guild tips, **back off the ramp** — never touch `N`.

- [ ] **Step 3: Seed sweep at the chosen gain.** Run ≥3 seeds (e.g. 20260621, 11111, 424242). Gate: stable + sustained diversity every seed; chemo alive. Record the outcome table. Chase any consistent surprise to its mechanism (`unexpected-results-are-leads-not-noise`).

- [ ] **Step 4: Re-seed the embodied oracle.** With the accepted `LocoCostGain`, run `EmbodiedOracleTests` once to capture the new checksum (it will report the new `0x…` via the `[EMBHASH]`/assert path). Update `EmbodiedOracleTests.cs:16` `EXPECTED` to the new value; update the comment to record the re-baseline (`// re-baselined <date>: LocoCostGain=<v> landed (energy-from-work live)`). Ask the user to run **both** oracle tests — reproducible + two-framerate — Expected: PASS.

- [ ] **Step 5: Restore the scene's canonical config** (seed 20260621) and commit.

```bash
git add Assets/ProceduralWorld/Tests/EmbodiedOracleTests.cs
git commit -m "feat(SP2): energy-from-work live at LocoCostGain=<v>; re-baseline embodied oracle"
```

*(Note: `LocoCostGain` is a serialized scene field — set it via `set_property` on `Ocean Life Colony`. If the plan chooses to change its serialized default, that touches the scene; prefer leaving the default and documenting the operating value, to keep `SampleScene.unity` unstaged per the Global Constraints.)*

---

## Task 3 (P2): SP3 — spatial hash + detection + pursuit/flee steering (no capture)

**Files:**
- Create: `Assets/ProceduralWorld/Scripts/Life/SpatialHash.cs`
- Create: `Assets/ProceduralWorld/Tests/SpatialHashTests.cs`
- Modify: `Assets/ProceduralWorld/Scripts/Life/Ent.cs` (`preyTargetId`, `grip`)
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (knobs; `PredationSense` pass; heading override in `StepBodies`)

**Interfaces:**
- Consumes: `SteerableEbtBody.Center` (`:74`), `SteerableEbtBody.DesiredHeading` (`:76`); `FoodHeadingFixed` (`StepBodies` pre-pass, `:568-570`).
- Produces: `SpatialHash`; `Ent.preyTargetId`/`grip`; an `EncounterGain` knob; a `PredationSense(dt)` pass that updates carnivore locks and prey nearest-predator; a heading override applied AFTER the (unconditional) `ebtNavRng` draw.

**Deliverable:** carnivores lock + pursue real prey; alarmed prey flee; **no capture yet**. Gate-0 (`EncounterGain=0`) byte-identical. At gain>0 the economy shifts only via changed trajectories (validated live).

- [ ] **Step 1: Write the failing SpatialHash test.** `SpatialHashTests.cs`:

```csharp
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ProceduralWorld.Life;

public class SpatialHashTests
{
    static Ent E(int id, Vector3 p) => new Ent { id = id, pos = p };

    [Test]
    public void Query_returns_only_points_within_radius()
    {
        var pop = new List<Ent> { E(0, Vector3.zero), E(1, new Vector3(5,0,0)), E(2, new Vector3(50,0,0)) };
        var hash = new SpatialHash(cellSize: 10f, expectedCount: pop.Count);
        hash.Build(pop);
        var buf = new int[8];
        int n = hash.Query(Vector3.zero, radius: 10f, buf);
        var got = new HashSet<int>(); for (int k = 0; k < n; k++) got.Add(pop[buf[k]].id);
        Assert.IsTrue(got.Contains(0) && got.Contains(1), "near points found");
        Assert.IsFalse(got.Contains(2), "far point excluded");
    }

    [Test]
    public void Query_is_order_independent_on_rebuild()
    {
        var a = new List<Ent> { E(0, Vector3.zero), E(1, new Vector3(3,0,0)) };
        var b = new List<Ent> { E(1, new Vector3(3,0,0)), E(0, Vector3.zero) };   // same set, different list order
        var h1 = new SpatialHash(10f, 2); h1.Build(a);
        var h2 = new SpatialHash(10f, 2); h2.Build(b);
        var buf1 = new int[8]; var buf2 = new int[8];
        int n1 = h1.Query(Vector3.zero, 10f, buf1);
        int n2 = h2.Query(Vector3.zero, 10f, buf2);
        var ids1 = new HashSet<int>(); for (int k=0;k<n1;k++) ids1.Add(a[buf1[k]].id);
        var ids2 = new HashSet<int>(); for (int k=0;k<n2;k++) ids2.Add(b[buf2[k]].id);
        Assert.AreEqual(ids1, ids2, "same neighbour id-set regardless of list order");
    }
}
```

- [ ] **Step 2: Run it — verify it fails** (SpatialHash not defined). Ask the user to run `SpatialHashTests` in the Test Runner. Expected: compile error / FAIL.

- [ ] **Step 3: Implement `SpatialHash.cs`.** Uniform grid; deterministic float ops; distance filter in `Query`:

```csharp
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Pure, deterministic uniform-grid neighbour index over Ent positions (XZ plane; y ignored -- 2a horizontal).
    // Build in the caller's list order (pop is id-ascending, so inserts are id-ordered); Query returns pop-indices
    // within a radius. No RNG, no Unity beyond Vector3. Rebuilt each fixed tick by OceanColony.
    internal sealed class SpatialHash
    {
        readonly float _cell;
        readonly Dictionary<long, List<int>> _buckets;
        List<Ent> _pop;

        internal SpatialHash(float cellSize, int expectedCount)
        {
            _cell = Mathf.Max(1f, cellSize);
            _buckets = new Dictionary<long, List<int>>(Mathf.Max(16, expectedCount));
        }

        static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
        int C(float v) => Mathf.FloorToInt(v / _cell);

        internal void Build(List<Ent> pop)
        {
            _pop = pop;
            foreach (var b in _buckets.Values) b.Clear();
            for (int i = 0; i < pop.Count; i++)
            {
                var p = pop[i].pos;
                long k = Key(C(p.x), C(p.z));
                if (!_buckets.TryGetValue(k, out var list)) { list = new List<int>(4); _buckets[k] = list; }
                list.Add(i);
            }
        }

        // Fills outIdx with pop-indices whose XZ distance to `at` <= radius; returns count (clamped to outIdx.Length).
        internal int Query(Vector3 at, float radius, int[] outIdx)
        {
            int n = 0; float r2 = radius * radius;
            int minx = C(at.x - radius), maxx = C(at.x + radius);
            int minz = C(at.z - radius), maxz = C(at.z + radius);
            for (int cx = minx; cx <= maxx; cx++)
                for (int cz = minz; cz <= maxz; cz++)
                    if (_buckets.TryGetValue(Key(cx, cz), out var list))
                        for (int j = 0; j < list.Count; j++)
                        {
                            int idx = list[j];
                            var p = _pop[idx].pos;
                            float dx = p.x - at.x, dz = p.z - at.z;
                            if (dx * dx + dz * dz <= r2) { if (n < outIdx.Length) outIdx[n++] = idx; else return n; }
                        }
            return n;
        }
    }
}
```

- [ ] **Step 4: Run the SpatialHash tests — verify PASS** (user-run).

- [ ] **Step 5: Add `preyTargetId`/`grip` to `Ent.cs`** (after `workPrev`):

```csharp
// SP3 (persistent-pursuit predation): sticky lock + grip accumulator. preyTargetId = id of the pursued prey
// (-1 = none); grip integrates held contact toward capture. Reset in ResetEnt. Byte-neutral at EncounterGain=0.
public int preyTargetId;
public float grip;
```

Reset in `ResetEnt` (after `e.workPrev = 0f;`): `e.preyTargetId = -1; e.grip = 0f;`

- [ ] **Step 6: Add SP3 knobs to `OceanColony.cs`** (in the predation header region near `predConserve`, `~:55`):

```csharp
[Header("SP3 — persistent-pursuit predation (default 0 = byte-identical; smallWorld only)")]
public float EncounterGain = 0f;   // 0 = legacy mean-field predation (bite + predPressure roll). >0 = contact-based pursuit/capture.
public float senseRadius   = 60f;  // predator prey-detection + prey predator-alarm radius (XZ), light-gated (live-tuned)
public float gripRate      = 1f;   // grip gained per second while in strike range (live-tuned)
public float releaseRate   = 1.5f; // grip decayed per second out of strike range (live-tuned; > gripRate = escape is achievable)
public float gripThreshold = 1.5f; // grip needed to convert (≈ seconds of held contact) (live-tuned)
public float transferFrac  = 0.6f; // fraction of victim energy delivered to the predator on capture (economy knob, NOT the anchor)
public float strikeReach   = 1.5f; // extra strike range beyond summed body radii (m) (live-tuned)
```

- [ ] **Step 7: Add the `PredationSense` pass + `_predHash`/`_predBuf` fields.** Near `_headings` (`:563`):

```csharp
SpatialHash _predHash;
int[] _predBuf;
// SP3 P2: update carnivore locks (sticky: keep target until it dies or leaves senseRadius, else nearest sensed prey)
// and each body's flee direction. Deterministic: id-order, distance-filtered, no RNG. Runs only smallWorld+EncounterGain>0.
void PredationSense(float dt)
{
    int n = pop.Count;
    if (_predHash == null) { _predHash = new SpatialHash(Mathf.Max(1f, senseRadius), Mathf.Max(64, n)); _predBuf = new int[256]; }
    _predHash.Build(pop);
    // (lock update + prey nearest-predator are computed here; headings applied in StepBodies via PredationHeading)
    for (int i = 0; i < n; i++)
    {
        var c = pop[i];
        if (c.body == null) continue;
        if (c.carnivory > 0.01f)
        {
            // validate current lock (alive + in range + still non-carnivore prey); else re-acquire nearest sensed prey
            Ent tgt = LiveTarget(c.preyTargetId);
            bool ok = tgt != null && tgt.body != null && (tgt.carnivory < 0.5f)
                      && Dist2XZ(c.body.Center, tgt.body.Center) <= senseRadius * senseRadius
                      && DetectGate(c, tgt) > 0f;
            if (!ok) c.preyTargetId = AcquireNearestPrey(c);
        }
    }
}
```

with helpers (deterministic; `LiveTarget` validates by id against the live pop — see Step 8 for the id→Ent map):

```csharp
static float Dist2XZ(Vector3 a, Vector3 b) { float dx=a.x-b.x, dz=a.z-b.z; return dx*dx+dz*dz; }
// light-gated detection (deep = refuge unless smell/electro), mirrors cAcuity's gate shape:
float DetectGate(Ent pred, Ent prey)
{
    float light = Mathf.Clamp01(1f - (seaY - pred.pos.y) / lightDepth);
    return huntBase * light + Perception(pred) + electroKill * pred.eff[F_Electro];
}
int AcquireNearestPrey(Ent c)
{
    int cnt = _predHash.Query(c.body.Center, senseRadius, _predBuf);
    int best = -1; float bestD2 = float.MaxValue;
    for (int k = 0; k < cnt; k++)
    {
        var p = pop[_predBuf[k]];
        if (p.id == c.id || p.body == null || p.carnivory >= 0.5f) continue;
        if (DetectGate(c, p) <= 0f) continue;
        float d2 = Dist2XZ(c.body.Center, p.body.Center);
        if (d2 < bestD2) { bestD2 = d2; best = p.id; }
    }
    return best;
}
```

- [ ] **Step 8: Add an id→Ent lookup for `LiveTarget`.** The pop is swap-removed, so ids are not indices. Add a per-tick dictionary rebuilt in `PredationSense` (id-order):

```csharp
readonly System.Collections.Generic.Dictionary<int, Ent> _byId = new System.Collections.Generic.Dictionary<int, Ent>(1024);
Ent LiveTarget(int id) { return id >= 0 && _byId.TryGetValue(id, out var e) ? e : null; }
```

Populate at the top of `PredationSense` after `Build`: `_byId.Clear(); for (int i=0;i<n;i++) _byId[pop[i].id] = pop[i];`

- [ ] **Step 9: Apply the heading override in `StepBodies`, AFTER the unconditional `ebtNavRng` draw.** Change the pre-pass (`:569-570`) to:

```csharp
for (int i = 0; i < n; i++)
{
    Vector3 h = pop[i].body != null ? FoodHeadingFixed(pop[i]) : Vector3.zero;   // ALWAYS draw ebtNavRng (stream-stable)
    if (smallWorld && EncounterGain > 0f && pop[i].body != null) h = PredationHeading(pop[i], h);
    _headings[i] = h;
}
```

with:

```csharp
// Pursuit (carnivore -> locked prey) / flee (prey -> away from nearest sensed predator) override; else the food heading.
Vector3 PredationHeading(Ent c, Vector3 foodHeading)
{
    if (c.carnivory > 0.01f)
    {
        var tgt = LiveTarget(c.preyTargetId);
        if (tgt != null && tgt.body != null)
        {
            Vector3 d = tgt.body.Center - c.body.Center; d.y = 0f;
            if (d.sqrMagnitude > 1e-6f) return d.normalized;
        }
        return foodHeading;
    }
    // prey: flee the nearest sensed predator within senseRadius (light-gated: only flee what could hunt it)
    int cnt = _predHash.Query(c.body.Center, senseRadius, _predBuf);
    int best = -1; float bestD2 = float.MaxValue;
    for (int k = 0; k < cnt; k++)
    {
        var p = pop[_predBuf[k]];
        if (p.id == c.id || p.body == null || p.carnivory <= 0.01f) continue;
        if (DetectGate(p, c) <= 0f) continue;                     // it can only threaten what it can detect
        float d2 = Dist2XZ(c.body.Center, p.body.Center);
        if (d2 < bestD2) { bestD2 = d2; best = k; }
    }
    if (best >= 0) { Vector3 away = c.body.Center - pop[_predBuf[best]].body.Center; away.y = 0f; if (away.sqrMagnitude > 1e-6f) return away.normalized; }
    return foodHeading;
}
```

- [ ] **Step 10: Call `PredationSense` before `StepBodies`.** In `FixedUpdate` where `StepBodies(dt)` is called (`:981`): `if (smallWorld) { if (EncounterGain > 0f) PredationSense(dt); StepBodies(dt); } else _avatars.FixedTick(pop, dt);`

- [ ] **Step 11: Confirm gate-0 byte-identity + compile.** `check_compile_errors` clean. Ask the user to run `EmbodiedOracleTests` (reproducible + two-framerate) with `EncounterGain=0`. Expected: **PASS unchanged** (the pre-pass still calls `FoodHeadingFixed` for everyone; `PredationHeading` is never entered).

- [ ] **Step 12: Live-validate steering at gain>0.** Set `EncounterGain=1`, seed the pred/detr debug spawners so carnivores exist, play `smallWorld`. Confirm (visually via the render overlay + `[EBT]`/`[CAP]`): carnivores turn toward prey, prey veer away, no NaN/instability, economy stays stable (no capture yet, so deaths still via the legacy roll — which still runs because capture isn't wired until Task 4; that's fine for this step, it validates *steering* only).

- [ ] **Step 13: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/SpatialHash.cs Assets/ProceduralWorld/Tests/SpatialHashTests.cs Assets/ProceduralWorld/Scripts/Life/Ent.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "feat(SP3): spatial hash + light-gated detection + sticky lock + pursuit/flee steering (no capture; gate-0 byte-identical)"
```

---

## Task 4 (P3): SP3 — grip integral + capture + single-channel kill-transfer

**Files:**
- Create: `Assets/ProceduralWorld/Tests/PredationPursuitTests.cs`
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (grip/capture pass after `StepBodies`; gate legacy `bite` + mortality roll on `EncounterGain`)
- Modify: `Assets/ProceduralWorld/Tests/EmbodiedOracleTests.cs` (re-seed `EXPECTED`)

**Interfaces:**
- Consumes: Task 3's locks + hash; `SteerableEbtBody.Center`.
- Produces: `StrikeRange`/`GripStep` pure statics; a `ResolveCaptures(dt)` pass; `EncounterGain`-gated legacy channels.

**Deliverable:** held contact converts to a conserved kill; the free-mint `bite`, the `predConserve` drain, and the `predPressure` mortality roll are **skipped when `EncounterGain>0`** (gate-0 unchanged). Conservation audit passes; oracle re-baselined.

- [ ] **Step 1: Write the failing pure-logic test.** `PredationPursuitTests.cs`:

```csharp
using NUnit.Framework;
using ProceduralWorld.Life;

public class PredationPursuitTests
{
    [Test]
    public void Grip_accumulates_in_range_and_converts()
    {
        float g = 0f; float sr = 2f;
        for (int t = 0; t < 100 && g < 1.5f; t++) g = OceanColony.GripStep(g, dist: 1f, strikeRange: sr, gripRate: 1f, releaseRate: 1.5f, gripThreshold: 1.5f, dt: 0.02f);
        Assert.GreaterOrEqual(g, 1.5f, "in-range contact converts to capture threshold");
    }

    [Test]
    public void Grip_decays_out_of_range_so_prey_escapes()
    {
        float g = 1.0f;
        for (int t = 0; t < 100; t++) g = OceanColony.GripStep(g, dist: 10f, strikeRange: 2f, gripRate: 1f, releaseRate: 1.5f, gripThreshold: 1.5f, dt: 0.02f);
        Assert.AreEqual(0f, g, 1e-4f, "sustained out-of-range decays grip to 0 (escape)");
    }
}
```

- [ ] **Step 2: Run it — verify it fails** (`GripStep` not defined). User-run. Expected: compile error / FAIL.

- [ ] **Step 3: Implement the pure statics** in `OceanColony.cs` (near `SessileGate`):

```csharp
// SP3 pure grip integral (EditMode-testable, deterministic): held contact accrues, breaks decay -> capture at threshold.
internal static float GripStep(float grip, float dist, float strikeRange, float gripRate, float releaseRate, float gripThreshold, float dt)
{
    grip += (dist <= strikeRange ? gripRate : -releaseRate) * dt;
    if (grip < 0f) grip = 0f;
    if (grip > gripThreshold) grip = gripThreshold;
    return grip;
}
// Strike range = summed body radii + reach. Body radius approximated from the cached reconstructed mass (mBodyEval)
// as an isometric length scale; strikeReach adds the pred's grab beyond contact. (Live-tuned via strikeReach.)
internal static float BodyRadius(Ent e) => 0.5f * Mathf.Pow(Mathf.Max(1e-3f, e.mBodyEval), 1f / 3f);
```

- [ ] **Step 4: Run the grip tests — verify PASS** (user-run).

- [ ] **Step 5: Add the `ResolveCaptures` pass** (called AFTER `StepBodies`, so contact uses post-move positions). Uses the existing kill-list/`Reap` death discipline:

```csharp
readonly System.Collections.Generic.List<(Ent pred, Ent prey)> _captures = new System.Collections.Generic.List<(Ent, Ent)>(64);
// SP3 P3: for each locked carnivore, integrate grip on the post-move distance to its target; convert at threshold.
// Deterministic id-order; captures collected then applied (never mutate pop mid-iteration). No RNG.
void ResolveCaptures(float dt)
{
    _captures.Clear();
    for (int i = 0; i < pop.Count; i++)
    {
        var c = pop[i];
        if (c.body == null || c.carnivory <= 0.01f || c.preyTargetId < 0) continue;
        var tgt = LiveTarget(c.preyTargetId);
        if (tgt == null || tgt.body == null) { c.preyTargetId = -1; c.grip = 0f; continue; }
        float dist = Mathf.Sqrt(Dist2XZ(c.body.Center, tgt.body.Center));
        float sr = BodyRadius(c) + BodyRadius(tgt) + strikeReach;
        c.grip = GripStep(c.grip, dist, sr, gripRate, releaseRate, gripThreshold, dt);
        if (c.grip >= gripThreshold) { _captures.Add((c, tgt)); c.grip = 0f; c.preyTargetId = -1; }
    }
    // apply: energy transfer + prey death via the existing path. A prey can be claimed once (guard by null-out).
    for (int k = 0; k < _captures.Count; k++)
    {
        var (pred, prey) = _captures[k];
        if (prey.energy <= 0f) continue;                       // already dead this tick (double-claim guard)
        pred.energy += transferFrac * prey.energy;
        pred.intakeThisTick += transferFrac * prey.energy;
        pred.inSrc[(int)Src.Hunt] += transferFrac * prey.energy;   // OBSERVATION-ONLY
        if (pred.energy > energyCap) pred.energy = energyCap;
        int pi = pop.IndexOf(prey);                            // O(n) but captures are few; deterministic
        if (pi >= 0) { if (_render != null && prey.body != null) _render.HuntFlashAt(prey.pos); SinkCorpse(prey, 0.3f); RecordDeath(prey, 1); Reap(prey); pop[pi] = pop[pop.Count - 1]; pop.RemoveAt(pop.Count - 1); }
    }
}
```

*(If `CreatureRender` has no `HuntFlashAt`, drop that call — hunt-flash-under-smallWorld is a known follow-up, out of scope; the capture itself must not depend on render.)*

- [ ] **Step 6: Call it after `StepBodies`** in `FixedUpdate`: `if (smallWorld) { if (EncounterGain > 0f) PredationSense(dt); StepBodies(dt); if (EncounterGain > 0f) ResolveCaptures(dt); } else _avatars.FixedTick(pop, dt);`

- [ ] **Step 7: Gate the legacy channels on `EncounterGain`.** In the forage/PASS-2 loop:
  - Free-mint `bite` (`:1256`): change `if (c.carnivory > 0.01f && preyMass != null)` to `if (c.carnivory > 0.01f && preyMass != null && !(smallWorld && EncounterGain > 0f))`.
  - Mortality roll (`:1378`): change `if (predPressure != null)` to `if (predPressure != null && !(smallWorld && EncounterGain > 0f))`.
  This preserves the `rng.NextDouble()` draw position when `EncounterGain=0` (byte-identical), and removes double-killing when capture is on.

- [ ] **Step 8: Confirm gate-0 byte-identity** (user-run `EmbodiedOracleTests`, `EncounterGain=0`). Expected: PASS unchanged.

- [ ] **Step 9: Live conservation audit at gain>0.** With `EncounterGain=1`, play `smallWorld` with carnivores seeded. Add/read a temporary `[PREDAUDIT]` log (predator gains this window vs prey energy removed) — assert `gains ≤ removed`. Confirm the dispersing-ball behaviour (prey flee, predators chase, no colony collapse) and `[CAP]`/`[TROPHY]`: carnivory doesn't run away; the deep prey refuge survives.

- [ ] **Step 10: Seed sweep + re-baseline oracle.** ≥3 seeds: stable + sustained diversity, chemo alive, **a real pred–prey speed gap emerging** (the success signal). Capture the new checksum, update `EmbodiedOracleTests.EXPECTED` + comment (`// re-baselined <date>: capture-on-contact live`). User runs both oracle tests → PASS.

- [ ] **Step 11: Commit.**

```bash
git add Assets/ProceduralWorld/Tests/PredationPursuitTests.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs Assets/ProceduralWorld/Tests/EmbodiedOracleTests.cs
git commit -m "feat(SP3): persistent-pursuit capture-on-contact + single-channel kill-transfer; gate legacy bite/mortality on EncounterGain; re-baseline oracle"
```

---

## Task 5 (P4): retire scaffolding + add SP3 telemetry

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (telemetry; retire dead knobs where the far path is gone)

**Interfaces:**
- Consumes: the live SP2+SP3 operating point.
- Produces: `[PRED]`-style telemetry; a smaller knob surface.

**Deliverable:** the operator can read the arms race; dead scaffolding is gone (only where nothing else references it).

- [ ] **Step 1: Add SP3 telemetry** on the existing census cadence: per-guild mean `NetCruise`, the **pred−prey mean-speed gap**, capture rate (captures/window), mean `grip` among locked carnivores, and prey-speed-vs-depth (the §3.2 regime split). Extend `EbtStatsPop` or add a `[PRED]` line. Observation-only, byte-neutral.

- [ ] **Step 2: Retire the species-cache ONLY if unreferenced.** If the far/legacy `Move` path is still live (non-`smallWorld`), the `c.body==null` branch in Task 1 still needs `_swimCache`/`SerialOf` — **leave them**, and add a comment tying their retirement to the roadmap's SP4 (far-tier deletion). If the far path is already gone, delete `_swimCache`/`Taxonomy.SerialOf`/`CentroidOf` + the `c.body==null` branch in its own commit. (Do NOT delete anything still referenced — verify with a find-references pass first.)

- [ ] **Step 3: Confirm compile + gate-0 oracle** (telemetry is observation-only → oracle unchanged). User-run.

- [ ] **Step 4: Commit** (telemetry and any retirement as separate small commits).

```bash
git add Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "feat(SP3): arms-race telemetry (pred-prey speed gap, capture rate, grip, regime-vs-depth)"
```

---

## Gate (plan complete when)

Across a seed sweep at the ~600 embodied tuple: **stable + sustained diversity** every seed; **speed measurably selective** (a real pred–prey speed gap emerges — speed stopped being inert); **chemo canary alive**; **conservation audit passes**; **embodied oracle green at each phase baseline** + **two-framerate test green** throughout; any consistent surprise chased to its mechanism and classified faithful/artifact.

---

## Self-Review notes (for the executor)

- **Spec coverage:** SP2 (Tasks 1–2) = spec §1; SP3 detection/pursuit (Task 3) = §2.1–2.2; grip/capture/kill-transfer (Task 4) = §2.3–2.5; determinism (all tasks) = §3; telemetry/retire (Task 5) = §5 P4. The closed-loop dynamics (§4) are validated live in Tasks 2/4, not coded as a term (no authored reward — correct).
- **Type consistency:** `EncounterGain`/`senseRadius`/`gripRate`/`releaseRate`/`gripThreshold`/`transferFrac`/`strikeReach` are the SP3 knobs used identically in Tasks 3–4; `GripStep`/`StrikeRange`(via `BodyRadius`)/`SpatialHash`/`LiveTarget`/`DetectGate`/`Dist2XZ` are defined once and reused.
- **Determinism watch:** the `ebtNavRng` draw stays unconditional (Task 3 Step 9) so only capture energy perturbs the stream; `pop.IndexOf`/`_byId` are deterministic; captures are collected-then-applied. `BodyRadius` uses `mBodyEval` (life-fixed) — confirm it's populated for embodied Ents (it is, set in `ResetEnt` for the loco path); if not, compute from `SwimEval.CenterOfMass` at birth like `MakeBody` does.
- **Live-tuning honesty:** every magnitude (`senseRadius`, `gripRate`, `releaseRate`, `gripThreshold`, `transferFrac`, `strikeReach`, the `LocoCostGain` operating point) is Wave-4 live-tuned, not frozen — the plan's constants are starting points, and the `[CAP]`/seed-sweep gates decide them.
