# SP1 Wave 2 — Passive Filter-Intake (default-OFF seam) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Add a travel- and mouth-independent passive filter-intake path (intake ∝ local plankton density × `propArea`), wired behind a default-OFF `filterGain` knob so it's testable now but inert at SP1 — the mechanism that lets a low-mouth / low-thrust filter-feeder eat without swimming when SP2 charges cost.

**Architecture:** A pure helper `OceanColony.FilterIntake(density, propArea, filterGain, dt)` computes the intake; a guarded block in the FarTick foraging loop calls it, credits energy, and depletes the plankton it filters (conservation). `filterGain = 0` by default ⇒ the block never executes ⇒ byte-identical to Wave 1 (the new embodied oracle and the flag-off golden are both unperturbed).

**Tech Stack:** Unity C#, Unity Test Framework (EditMode), the existing `PlanktonField` grazing API.

## Global Constraints

- **Parent spec:** `docs/superpowers/specs/2026-07-01-physical-substrate-redesign-design.md` §4 coupling 1 ("Low-motility/sessile bodies retain a passive filter-intake path (intake ∝ local field density × filter/`propArea`, independent of travel), so this coupling never tacitly requires swimming"). And `2026-07-02-sp1-full-embodiment-design.md` §4.A.3.
- **Inert at SP1 / economy-safe:** `filterGain` defaults **0**; the FarTick block is guarded `if (filterGain > 0f …)` so it does not execute at default → **no intake added, no plankton depleted, byte-identical** to the current economy. The measurement (all guilds swim, have mouths) confirms nothing needs it yet; ramping it is SP2/Wave-4 live work.
- **Conservation:** when active, the filter path **depletes** the plankton stock it consumes — never a free-energy source.
- **Travel- and mouth-independence** is the whole point: the intake must NOT scale by `c.mouth` or by distance moved (unlike the mouth-gated graze). The pure helper's signature carries neither, making this structural.
- **Determinism:** no new RNG; the block is deterministic and rides the existing fixed-step FarTick.
- **Targeted `git add`** — never `-A`, never `Sky.mat`/`SampleScene.unity`.

---

### Task 1: Passive filter-intake path behind `filterGain`

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (add `filterGain` knob near the forage knobs; add the `FilterIntake` static helper; add the guarded block in the FarTick foraging loop after the plankton-graze block, ~`:1068`)
- Test: `Assets/ProceduralWorld/Tests/Sp1FoundationTests.cs` (extend)

**Interfaces:**
- Produces: `public float filterGain` (default 0f); `internal static float FilterIntake(float density, float propArea, float filterGain, float dt)`. No consumer beyond FarTick + the test.

- [ ] **Step 1: Write the failing test — the helper is inert at gain 0, proportional above it, and mouth/travel-free by signature**

```csharp
        [Test]
        public void FilterIntake_InertAtZeroGain_ProportionalAbove()
        {
            // Inert default: gain 0 => exactly 0 (economy safety — the FarTick block won't fire).
            Assert.AreEqual(0f, OceanColony.FilterIntake(density: 5f, propArea: 2f, filterGain: 0f, dt: 0.02f));
            // Proportional to density * propArea * gain * dt; independent of mouth/travel (no such args exist).
            float a = OceanColony.FilterIntake(density: 4f, propArea: 2f, filterGain: 0.5f, dt: 0.02f);
            Assert.That(a, Is.EqualTo(4f * 2f * 0.5f * 0.02f).Within(1e-6f));
            // Scales linearly with propArea (the filter-area term) and never goes negative on empty water.
            Assert.That(OceanColony.FilterIntake(4f, 4f, 0.5f, 0.02f), Is.EqualTo(2f * a).Within(1e-6f));
            Assert.AreEqual(0f, OceanColony.FilterIntake(density: -3f, propArea: 2f, filterGain: 0.5f, dt: 0.02f), "no intake from negative/empty density");
        }
```

- [ ] **Step 2: Run it to verify it fails**

EditMode suite. Expected: FAIL — `OceanColony.FilterIntake` not defined.

- [ ] **Step 3: Add the knob + the pure helper**

Near the other forage knobs in `OceanColony.cs` (with `grazeRate`/`snowGrazeRate`):

```csharp
        // SP1 Wave 2: passive filter-intake. A body filters ambient plankton by its propArea (filter surface),
        // INDEPENDENT of mouth gape and travel -> a low-mouth / low-thrust filter-feeder can still eat without
        // swimming (spec §4 coupling 1). Default 0 => inert (the FarTick block is guarded off) -> byte-identical.
        // Ramp live in SP2 once shape-emergent sessility makes it load-bearing.
        public float filterGain = 0f;
```

Add the pure helper (static, testable):

```csharp
        // Passive filter intake for this tick: filterGain * (grazeable ambient density) * propArea * dt.
        // No mouth term and no distance term BY CONSTRUCTION -> travel- and gape-independent. Clamps density >= 0.
        internal static float FilterIntake(float density, float propArea, float filterGain, float dt)
            => filterGain * Mathf.Max(0f, density) * propArea * dt;
```

- [ ] **Step 4: Add the guarded FarTick block** (after the plankton-graze block, ~`:1068`, where `c`, `cCell`, `seaY` are in scope)

```csharp
                // PASSIVE FILTER-INTAKE (SP1 Wave 2) -- ambient plankton filtered by propArea, independent of mouth
                // and travel. Default filterGain=0 -> this block does not execute (byte-identical). When ramped, it
                // depletes the plankton it filters (conservation) and can never draw below the refuge.
                if (filterGain > 0f && c.propArea > 0f)
                {
                    int fband = plankton.BandOf(seaY - c.pos.y);
                    float fgrazeable = Mathf.Max(0f, plankton.DensityAt(c.pos.x, c.pos.z, fband) - planktonRefuge);
                    float filterIntake = FilterIntake(fgrazeable, c.propArea, filterGain, cDt);
                    if (filterIntake > 0f)
                    {
                        c.energy += filterIntake;
                        c.intakeThisTick += filterIntake;
                        c.inSrc[(int)Src.Photo] += filterIntake;   // OBSERVATION-ONLY: filtered plankton = photic source
                        plankton.Deplete(c.pos.x, c.pos.z, fband, filterIntake);   // conservation: remove filtered stock
                    }
                }
```

- [ ] **Step 5: Run the test to verify it passes**

EditMode suite. Expected: PASS.

- [ ] **Step 6: Golden/oracle safety (USER-RUN)**

Confirm `filterGain` defaults 0 in the inspector. With `smallWorld=false, maxAvatars=0`: the D=39 golden stays byte-identical (block guarded off). With `smallWorld=true, filterGain=0`: the Wave-1 embodied run is unchanged (the new oracle, once captured in Wave 3, is unperturbed).

- [ ] **Step 7: Live sanity (Coplay, optional) — the path fires when ramped**

Set `filterGain` to a small value (e.g. 0.01) at `smallWorld`; confirm via probe that `intakeThisTick` gains a filter component and plankton depletes — then set it back to 0. (Balance tuning of the ramp is SP2/Wave-4 live work, not this task.)

- [ ] **Step 8: Commit**

```bash
git add Assets/ProceduralWorld/Scripts/Life/OceanColony.cs Assets/ProceduralWorld/Tests/Sp1FoundationTests.cs
git commit -m "feat(SP1): passive filter-intake seam (propArea-scaled, default-OFF filterGain)"
```

---

## Self-Review

- **Spec coverage:** §4 coupling 1 (passive filter-intake ∝ density × propArea, travel-independent) → Task 1. Mouth-independence is structural (helper signature). Conservation via `Deplete`. Inert-at-SP1 via `filterGain=0` default.
- **Placeholder scan:** none — concrete paths, code, and the exact insertion anchor.
- **Type consistency:** `filterGain` (public float), `FilterIntake` (internal static float) used identically in the helper, the FarTick block, and the test. `Src.Photo`, `plankton.DensityAt/BandOf/Deplete`, `planktonRefuge`, `c.propArea` all pre-exist (grounded).
- **Determinism/economy:** default-OFF guard ⇒ byte-identical; no RNG. The one judgment call — depleting 1:1 by `filterIntake` — is moot at gain 0 and tunable when ramped (flagged for Wave 4).
