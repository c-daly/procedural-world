# SP0a — Headless Embodied EBT Body Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Wire the already-built `SteerableEbtBody` into the running sim behind a default-OFF flag, add the three pieces it is missing (a live mechanical-work ledger, AmpMax-safe turn calibration, and deterministic fixed-step navigation on a dedicated RNG stream), and profile it — while the `maxAvatars=0` golden stays byte-identical.

**Architecture:** The deterministic Lighthill EBT integrator (`SwimEval.Sim`) already runs a persistent live body (`CreateLive`/`StepLive`) wrapped by `SteerableEbtBody : IAvatar`, but nothing instantiates or ticks it. This plan (1) makes `StepLive` accumulate the mechanical work it performs, (2) derives the turn-bias cap from the evolved gait range, (3) gives EBT bodies their own RNG stream drawn on the fixed step, and (4) fills `ColonyAvatars.FixedTick` + flips the avatar factory behind a flag so near-field bodies become EBT swimmers. All new behavior is gated OFF by default (`useEbtBodies=false`) and is inert at `maxAvatars=0`, so the golden census is unchanged until the flag is deliberately turned on.

**Tech Stack:** Unity C# (`ProceduralWorld.Life`). EditMode unit tests (`Assets/ProceduralWorld/Tests/`, NUnit) for the pure paths; USER-RUN golden master + Coplay `check_compile_errors`/`get_worst_cpu_frames` for the sim-integration + perf paths.

## Global Constraints

*(Every task's requirements implicitly include this section. Values copied from the committed spec `docs/superpowers/specs/2026-07-01-physical-substrate-redesign-design.md`.)*

- **BYTE-IDENTICAL at default.** The `[LIFE]` census is byte-identical at `maxAvatars=0`, `seed=20260621` (the **D=39** baseline) after every task. `useEbtBodies` defaults **false**; the EBT drive is inert at `maxAvatars=0` (empty `_avatars` → `FixedTick` early-returns). This gate is USER-RUN.
- **`SwimEval` stays Unity-LIGHT + pure.** Only `Vector3`/`Quaternion`/`Mathf` from UnityEngine; no `GameObject`/`MonoBehaviour`/`Rigidbody`/`Physics*`/render type/`Time.*`/`UnityEngine.Random`/`Debug.Log`. Same `BodyGenome` → bit-identical output; fixed `Dt = 1/120`; no mutable static state; no RNG in the mechanics.
- **Determinism discipline.** No new draw on the shared `navRng` stream. EBT navigation draws a **dedicated** `ebtNavRng`, on the **fixed step** (`FixedTick`), in `pop[]` order. No async mutation. Reset all RNG in `Start`. The eval `Dt=1/120` does not divide `fixedDeltaTime=0.02` → the 2,2,3 substep accumulator is load-bearing; do not change `fixedDeltaTime`.
- **The measurement path is untouched.** `Sim.Step`/`Run`/`Evaluate`/`RunEpisode` and all of `SwimEvalTests` stay bit-identical. New live-path work is additive to `StepLive` only.
- **Targeted `git add`** (only the named files; never `-A`, never `Sky.mat`). **No attribution trailers** in commit messages. Branch `embodied-substrate`. Forward-only render.

---

## File Structure

- **Modify `Assets/ProceduralWorld/Scripts/Life/SwimEval.cs`** — add the live work ledger to `Sim.StepLive` + a `LiveWork` field; derive `_maxTurnCmd` at construction (const→readonly) + relabel `_gainK`; add small internal accessors (`MaxTurnCmd`, `MaxOmegaBackstop`).
- **Modify `Assets/ProceduralWorld/Scripts/Life/SteerableEbtBody.cs`** — expose `WorkDone`, `YawRate`, `Speed`, `OmegaRatio` off the wrapped `Sim`.
- **Modify `Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs`** — add `IAvatarHost.FoodHeadingFixed`; fill `FixedTick`'s EBT branch; gate `Sync`'s write-back/latch to `SwimmerAvatar`; add `EbtStats`.
- **Modify `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs`** — add `ebtNavRng` + reset; split `FoodHeading`→`FoodHeadingCore(c, nav)`; add `FoodHeadingFixed` + `IAvatarHost.FoodHeadingFixed`; `fixedDeltaTime` assert; `useEbtBodies` flag + gated factory swap; `logEbt` + `[EBT]` log.
- **Modify `Assets/ProceduralWorld/Tests/EbtBodyDeterminismTests.cs`** — work-ledger test + AmpMax-safe turn-cap test.
- **Modify `Assets/ProceduralWorld/Tests/ColonyAvatarsFixedTickTests.cs`** — rewrite the "drives nothing" test to "drives EBT bodies on the fixed step"; add `FoodHeadingFixed` to `CountingHost`.
- **Modify `Assets/ProceduralWorld/Tests/ColonyAvatarsSyncTests.cs`** — add `FoodHeadingFixed` to `FakeHost` (interface now requires it).

---

## Task 1: `StepLive` mechanical-work ledger (+ expose on `SteerableEbtBody`)

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/SwimEval.cs` (`Sim` fields ~:403; `StepLive` :702–799)
- Modify: `Assets/ProceduralWorld/Scripts/Life/SteerableEbtBody.cs:25`
- Test: `Assets/ProceduralWorld/Tests/EbtBodyDeterminismTests.cs`

**Interfaces:**
- Produces: `public float SwimEval.Sim.LiveWork` (accumulated live mechanical work, J); `internal float SteerableEbtBody.WorkDone` (reads `_sim.LiveWork`).
- Consumes: existing `Crossflow`, `WakePower`, `IsFinite`, and the `StepLive` locals `U/Vt/s/uj/fworld`.

**Note (determinism):** the ledger only READS existing per-substep quantities and WRITES the new `LiveWork` field. It does not touch `_pos/_rot/_vCom/_xCom/_omegaY/_orientation`, so the trajectory (positions+orientations) is bit-identical — `EbtBody_SameGenome_SameTrajectory_TwoRuns` and the (currently self-ignored) `EbtBody_GoldenHash` are unaffected.

- [ ] **Step 1: Write the failing test** — append to `EbtBodyDeterminismTests.cs` (before the `---------- hashing ----------` helpers region). Uses the existing `Seg`/`Swimmer` helpers already in the file:

```csharp
        // A single-segment (root-only) body: no joints -> no gait -> no tail crossflow and (from rest) no motion,
        // so the live work ledger stays ~0. The strongest available "rigid" control for the work-ledger litmus.
        static BodyGenome RootOnly()
        {
            var g = new BodyGenome { swimFreq = 2f, swimWave = 1f };
            g.root = Seg(new Vector3(0.5f, 0.35f, 0.7f), 4f, Vector3.zero);
            return g;
        }

        [Test]
        public void EbtBody_StepLive_LedgersMechanicalWork_UndulatorPositive_RootOnlyZero()
        {
            // Undulator: does positive mechanical work on the fluid each StepLive (shed-wake KE + axial drag).
            var su = SwimEval.Reconstruct(Swimmer(), out int tu);
            SwimEval.CenterOfMass(su, out float mu);
            var u = SwimEval.Sim.CreateLive(su, tu, mu, 2f, Vector3.forward, Vector3.zero);
            for (int i = 0; i < 600; i++) u.StepLive();
            Assert.That(u.LiveWork, Is.GreaterThan(0f), "an undulator accumulates positive live mechanical work");

            // Root-only control: ~no work (no gait, no motion from rest).
            var sr = SwimEval.Reconstruct(RootOnly(), out int tr);
            SwimEval.CenterOfMass(sr, out float mr);
            var r = SwimEval.Sim.CreateLive(sr, tr, mr, 2f, Vector3.forward, Vector3.zero);
            for (int i = 0; i < 600; i++) r.StepLive();
            Assert.That(r.LiveWork, Is.LessThan(u.LiveWork * 0.05f), "a root-only body does ~no mechanical work");

            // Deterministic: two identical runs accumulate a BIT-identical ledger.
            var u2seg = SwimEval.Reconstruct(Swimmer(), out int tu2);
            SwimEval.CenterOfMass(u2seg, out float mu2);
            var u2 = SwimEval.Sim.CreateLive(u2seg, tu2, mu2, 2f, Vector3.forward, Vector3.zero);
            for (int i = 0; i < 600; i++) u2.StepLive();
            AssertBitEqual(u.LiveWork, u2.LiveWork, 600, "LiveWork");
        }
```

- [ ] **Step 2: Run the test, verify it FAILS**

Run (USER-RUN, Unity EditMode runner): `EbtBodyDeterminismTests.EbtBody_StepLive_LedgersMechanicalWork_UndulatorPositive_RootOnlyZero`
Expected: FAIL — `SwimEval.Sim` has no `LiveWork` member (compile error).

- [ ] **Step 3: Add the `LiveWork` field.** In `SwimEval.cs`, extend the accumulator declaration (currently at ~:403):

```csharp
            public float ReactiveImpulse, DragImpulse, MechWork;   // accumulated only while measuring
            public float ForwardThrustImpulse;                     // SIGNED streamwise thrust impulse Sum(T_react*Dt); for the L6 ledger
            public float LiveWork;                                 // (STEP 2a LIVE path) mechanical work the body does on the fluid
                                                                   // (shed-wake KE + axial-drag dissipation), accumulated by StepLive.
                                                                   // Inert on the one-shot path (StepLive never runs there). SP2 burns from this.
```

- [ ] **Step 4: Accumulate the work in `StepLive`.** Three additive edits inside `StepLive` (:702–799), none of which touch the dynamics:

(a) after `float tReact = ReactiveThrust(_mt, Vt, U, s);` (:726), add the wake-power term (mirrors `Step` :542–543):

```csharp
                float tReact = ReactiveThrust(_mt, Vt, U, s);
                float Wt = Crossflow(Vt, U, s);                                    // crossflow shed at the tail (work ledger)
                float pWake = WakePower(_mt, Mathf.Max(0f, U), Wt);               // irrecoverable shed-wake power (mirrors Step)
```

(b) at the drag-accumulation setup (currently `Vector3 fDrag = Vector3.zero;` at :730), add a dissipation accumulator:

```csharp
                Vector3 fDrag = Vector3.zero;
                float wDrag = 0f;                                                  // dissipated axial-drag power (work ledger; mirrors Step)
```

(c) inside the segment loop, right after `fDrag += fworld;` (:748):

```csharp
                    fDrag += fworld;
                    wDrag += Mathf.Max(0f, -Vector3.Dot(fworld, uj));            // dissipated power (>= 0), mirrors Step
```

(d) at the very end of `StepLive`, after the finite-guard block (:798), accumulate the ledger (finite-guarded so a degenerate step can't poison it):

```csharp
                if (!IsFinite(_xCom)) _xCom = _lastGoodXCom; else _lastGoodXCom = _xCom;

                if (IsFinite(pWake) && IsFinite(wDrag)) LiveWork += (pWake + wDrag) * Dt;   // live mechanical-work ledger (SP2 consumes this)
            }
```

- [ ] **Step 5: Expose it on the wrapper.** In `SteerableEbtBody.cs`, after `internal SwimEval.Sim Sim => _sim;` (:25):

```csharp
        internal SwimEval.Sim Sim => _sim;

        // Mechanical work the body has done on the fluid so far (shed-wake KE + axial-drag dissipation),
        // accumulated by StepLive. SP2 debits energy from this; here it is exposed but consumed by nothing.
        internal float WorkDone => _sim.LiveWork;
```

- [ ] **Step 6: Run the test, verify it PASSES** (USER-RUN). Also run the full `EbtBodyDeterminismTests` + `SwimEvalTests` classes: all still green (trajectory + measurement path unchanged).

- [ ] **Step 7: Compile + commit.** Coplay `check_compile_errors` clean, then:

```bash
git add Assets/ProceduralWorld/Scripts/Life/SwimEval.cs Assets/ProceduralWorld/Scripts/Life/SteerableEbtBody.cs Assets/ProceduralWorld/Tests/EbtBodyDeterminismTests.cs
git commit -m "feat(SwimEval): live mechanical-work ledger in StepLive (LiveWork) + SteerableEbtBody.WorkDone"
```

---

## Task 2: Derive `_maxTurnCmd` (AmpMax-safe) + honestly label `_gainK` (Task 7 calibration)

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/SwimEval.cs` (provisional consts :387–401; ctor :406–419)
- Test: `Assets/ProceduralWorld/Tests/EbtBodyDeterminismTests.cs`

**Interfaces:**
- Produces: `_maxTurnCmd` becomes a per-body `readonly float` derived at construction; `internal float SwimEval.Sim.MaxTurnCmd` accessor.
- Consumes: `Segment.ampDeg`, `Segment.depth`, `Segment.hasJoint` (public fields); `AmpMax` (SwimEval const = 58).

**Note:** `LatchTurnCmd` already reads `_maxTurnCmd`; the const→readonly-field swap needs no call-site change. The turn tests (`EbtBody_HomesToHeading_NoOvershoot`, `EbtBody_TurnRate_NotClampLimited`, `EbtBody_AsymmetricGait_PathTurns_SignCoherent`) assert SHAPE (homes within budget, `|ω| < MaxOmega`, sign-coherent), which survive a smaller derived cap. `MaxOmega`/`MinSpeedSq` stay `const` numerical backstops. `EbtBody_GoldenHash` is self-ignored (`EXPECTED=0u`).

- [ ] **Step 1: Write the failing test** — append to `EbtBodyDeterminismTests.cs`:

```csharp
        // A moderately stiff, deep chain: ampDeg = clamp(jAmp+20,32,58) = 45 for jAmp=25, depth up to 5.
        static BodyGenome StiffChain()
        {
            var g = new BodyGenome { swimFreq = 1.3f, swimWave = 1f };
            g.root = Seg(new Vector3(0.5f, 0.35f, 0.7f), 4f, Vector3.zero);
            PartGene cur = g.root;
            for (int d = 0; d < 5; d++)   // depths 1..5
            {
                var ch = Seg(new Vector3(0.3f, 0.25f, 0.5f), 4f, new Vector3(0f, 0f, 0.5f), jAmp: 25f);
                cur.children.Add(ch); cur = ch;
            }
            return g;
        }

        [Test]
        public void EbtBody_MaxTurnCmd_KeepsBiasedGaitWithinAmpMax()
        {
            // Task 7: the DERIVED _maxTurnCmd must keep the biased peak joint angle (ampDeg_j + turnCmd*depth_j)
            // within the evolved gait clamp AmpMax=58 for EVERY jointed segment, on a stiff/deep genome.
            var segs = SwimEval.Reconstruct(StiffChain(), out int tail);
            SwimEval.CenterOfMass(segs, out float mBody);
            var sim = SwimEval.Sim.CreateLive(segs, tail, mBody, 1.3f, Vector3.forward, Vector3.zero);
            float cmd = sim.MaxTurnCmd;
            Assert.That(cmd, Is.GreaterThanOrEqualTo(0f), "the turn-bias cap is non-negative");
            for (int j = 0; j < segs.Count; j++)
                if (segs[j].hasJoint)
                    Assert.That(segs[j].ampDeg + cmd * segs[j].depth, Is.LessThanOrEqualTo(58f + 1e-3f),
                        $"seg {j}: biased peak {segs[j].ampDeg + cmd * segs[j].depth}° must be <= AmpMax (58°)");
            Assert.That(cmd, Is.GreaterThan(0f), "a non-maxed gait must retain SOME turn authority (non-trivial)");
        }
```

- [ ] **Step 2: Run the test, verify it FAILS** (USER-RUN). Expected: FAIL — `Sim` has no `MaxTurnCmd` member (compile error).

- [ ] **Step 3: Convert `_maxTurnCmd` to a derived readonly field + relabel `_gainK`.** In `SwimEval.cs`, replace the provisional motor-policy const block (:392–401):

```csharp
            // ---- motor-policy constants (spec §4.2). ----
            const float _gainK = 1.0f;      // CONTROL-POLICY parameter (the placeholder "brain-slot" steering gain),
                                            // NOT derived physics: it sets how hard the P-controller steers toward the
                                            // goal. The turn RATE itself is real physics (yaw form-drag _Cyaw); this is
                                            // the control-decision layer, a named frontier gap-filler (spec: sensing/
                                            // steering-from-form). Chosen over-damped (monotone homing). Honest constant.
            readonly float _maxTurnCmd;     // AmpMax-safe DC gait-bias cap (deg/level), DERIVED at construction: the Pose
                                            // bias adds turnCmd*depth° to a jointed segment already at ampDeg°, so we bound
                                            // turnCmd s.t. maxAmpDeg + turnCmd*maxDepth <= AmpMax (safe: ampDeg_j<=maxAmpDeg,
                                            // depth_j<=maxDepth) -> the biased gait never exceeds the evolved joint range.
            const float MinSpeedSq = 0.04f; // (0.2 u/s)^2: below this the COM travel direction is ill-defined
                                            // (spawn / at rest), so LatchTurnCmd falls back to the body axis.
```

Then in the ctor, after `_Cyaw = ComputeCyaw(segs, cd);` (:412):

```csharp
                _Cyaw = ComputeCyaw(segs, cd);                              // rest-pose yaw form-drag coeff (Part A/§11.1)
                _maxTurnCmd = DeriveMaxTurnCmd(segs);                       // Task 7: AmpMax-safe turn-bias cap
```

And add the static helper next to `ComputeCyaw` (after :464):

```csharp
            // AmpMax-safe turn-bias cap (Task 7): keeps the biased peak posed angle (ampDeg_j + turnCmd*depth_j) within
            // the evolved gait clamp AmpMax for every jointed segment. Safe single bound: maxAmpDeg + turnCmd*maxDepth
            // <= AmpMax. A fully-maxed gait (maxAmpDeg == AmpMax) yields 0 authority; a normal gait retains a positive cap.
            static float DeriveMaxTurnCmd(List<Segment> segs)
            {
                float maxAmp = 0f; int maxDepth = 0;
                for (int j = 0; j < segs.Count; j++)
                    if (segs[j].hasJoint)
                    {
                        if (segs[j].ampDeg > maxAmp) maxAmp = segs[j].ampDeg;
                        if (segs[j].depth > maxDepth) maxDepth = segs[j].depth;
                    }
                if (maxDepth <= 0) return 0f;                               // no biasable jointed segment
                return Mathf.Max(0f, (AmpMax - maxAmp) / maxDepth);        // AmpMax = 58 (SwimmerBuilder clamp)
            }
```

- [ ] **Step 4: Add the `MaxTurnCmd` accessor.** Next to `OmegaNow()` (:515):

```csharp
            internal float OmegaNow() => _omegaY;

            // Task 7 test accessor: the derived AmpMax-safe turn-bias cap for this body.
            internal float MaxTurnCmd => _maxTurnCmd;
```

- [ ] **Step 5: Run the test, verify it PASSES** (USER-RUN). Re-run the whole `EbtBodyDeterminismTests` class: the shape-based turn tests (`HomesToHeading`, `TurnRate_NotClampLimited`, `AsymmetricGait_PathTurns`) must still pass with the (now smaller) derived cap.

- [ ] **Step 6: Compile + commit.** Coplay `check_compile_errors` clean, then:

```bash
git add Assets/ProceduralWorld/Scripts/Life/SwimEval.cs Assets/ProceduralWorld/Tests/EbtBodyDeterminismTests.cs
git commit -m "feat(SwimEval): derive AmpMax-safe _maxTurnCmd at construction; label _gainK a control-policy param (Task 7)"
```

---

## Task 3: Dedicated EBT RNG stream + `FoodHeading` split + `fixedDeltaTime` assert

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs` (`IAvatarHost` :8–13)
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (`Start` :326–328; `FoodHeading` :1389; `IAvatarHost` impl :1303–1305; `navRng` field :1388)
- Modify: `Assets/ProceduralWorld/Tests/ColonyAvatarsFixedTickTests.cs` (`CountingHost`), `Assets/ProceduralWorld/Tests/ColonyAvatarsSyncTests.cs` (`FakeHost`)

**Interfaces:**
- Produces: `IAvatarHost.FoodHeadingFixed(Ent e)`; `OceanColony.FoodHeadingFixed(Ent c)` (draws `ebtNavRng`); `OceanColony.FoodHeadingCore(Ent c, System.Random nav)`.
- Consumes: the existing `FoodHeading` body verbatim (only the `navRng.NextDouble()` call is parameterized).

**Note (golden):** the `FoodHeading(c)` path must stay byte-identical — the refactor moves the exact body into `FoodHeadingCore(c, navRng)`. `ebtNavRng` is drawn by nothing until Task 4, so the census is unchanged. This task has no EditMode unit test for the OceanColony internals (it is a `MonoBehaviour` not constructible in EditMode); its gate is the USER-RUN golden + the fakes compiling.

- [ ] **Step 1: Add `FoodHeadingFixed` to the seam.** In `ColonyAvatars.cs`, extend `IAvatarHost` (:8):

```csharp
    internal interface IAvatarHost
    {
        Vector3 FoodHeading(Ent e);          // shared-navRng heading (Update path / SwimmerAvatars, FarTick.Move)
        Vector3 FoodHeadingFixed(Ent e);     // dedicated-ebtNavRng heading, drawn on the FIXED step (EBT bodies)
        Vector3 CurrentVel(Vector3 pos);
        float SeaY { get; }
    }
```

- [ ] **Step 2: Make the fakes compile (they now must implement `FoodHeadingFixed`).**

In `ColonyAvatarsFixedTickTests.cs`, `CountingHost` (:16) — add a SEPARATE counter so Task 4 can assert the fixed-step draw:

```csharp
        class CountingHost : IAvatarHost
        {
            public int foodHeadingCalls, foodHeadingFixedCalls, currentVelCalls;
            public Vector3 FoodHeading(Ent e) { foodHeadingCalls++; return Vector3.forward; }
            public Vector3 FoodHeadingFixed(Ent e) { foodHeadingFixedCalls++; return Vector3.forward; }
            public Vector3 CurrentVel(Vector3 pos) { currentVelCalls++; return Vector3.zero; }
            public float SeaY => 100f;
        }
```

In `ColonyAvatarsSyncTests.cs`, `FakeHost` (:26) — add the method (:28 region):

```csharp
        public Vector3 FoodHeading(Ent e) => Vector3.forward;
        public Vector3 FoodHeadingFixed(Ent e) => Vector3.forward;
```

- [ ] **Step 3: Verify the seam change FAILS to compile** until OceanColony implements it. Coplay `check_compile_errors`: expected error — `OceanColony` does not implement `IAvatarHost.FoodHeadingFixed`.

- [ ] **Step 4: Split `FoodHeading` + add `ebtNavRng` + implement the seam.** In `OceanColony.cs`:

(a) Add the dedicated stream field next to `navRng` (:1388):

```csharp
        System.Random navRng = new System.Random(99173);
        System.Random ebtNavRng = new System.Random(99174);   // DEDICATED EBT-body navigation stream: drawn on the fixed
                                                               // step by FoodHeadingFixed, so embodiment never perturbs the
                                                               // shared navRng order that drives far-creature navigation.
```

(b) Rename `Vector3 FoodHeading(Ent c)` (:1389) to `FoodHeadingCore(Ent c, System.Random nav)`, change ONLY the draw at :1402 from `navRng.NextDouble()` to `nav.NextDouble()`, and add the two thin wrappers directly above it:

```csharp
        // The shared-navRng heading (Update path + FarTick.Move) and the dedicated-ebtNavRng fixed-step heading
        // (EBT bodies) share ALL logic via FoodHeadingCore; only which RNG rolls the hunt-vs-graze choice differs.
        Vector3 FoodHeading(Ent c) => FoodHeadingCore(c, navRng);
        Vector3 FoodHeadingFixed(Ent c) => FoodHeadingCore(c, ebtNavRng);
        Vector3 FoodHeadingCore(Ent c, System.Random nav)
        {
            int troph = c.troph;
            if (troph == 1 && c.ventIdx >= 0 && food != null)
            {
                Vector3 d = food.Vents[c.ventIdx] - c.pos; d.y = 0f;
                return d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.zero;
            }
            Vector3 p = c.pos;
            float probe = 35f + 60f * Mathf.Clamp01(Perception(c)) + reachFromSpeed * (c.speed - 1f);
            bool hunt = nav.NextDouble() < c.carnivory;   // was navRng; parameterized so EBT bodies use ebtNavRng
            int mode = hunt ? 1 : (troph == 2 ? 2 : 0);
            int sband = plankton.BandOf(seaY - p.y);
            float best = Sense3(mode, p.x, p.z, sband); Vector3 dir = Vector3.zero;
            float e = Sense3(mode, p.x + probe, p.z, sband); if (e > best) { best = e; dir = new Vector3(1, 0, 0); }
            float w = Sense3(mode, p.x - probe, p.z, sband); if (w > best) { best = w; dir = new Vector3(-1, 0, 0); }
            float nn = Sense3(mode, p.x, p.z + probe, sband); if (nn > best) { best = nn; dir = new Vector3(0, 0, 1); }
            float ss = Sense3(mode, p.x, p.z - probe, sband); if (ss > best) { dir = new Vector3(0, 0, -1); }
            if (fieldReady && field != null) { Vector2 cur = field.CurrentAt(p.x, p.z); dir += new Vector3(cur.x, 0f, cur.y) * 0.4f; }
            return dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.zero;
        }
```

*(FarTick.Move at :1476 still calls `FoodHeading(c)` — unchanged, still `navRng`. Do not touch it.)*

(c) Implement the seam member (:1303 region):

```csharp
        Vector3 IAvatarHost.FoodHeading(Ent e) => FoodHeading(e);
        Vector3 IAvatarHost.FoodHeadingFixed(Ent e) => FoodHeadingFixed(e);
        Vector3 IAvatarHost.CurrentVel(Vector3 pos) => CurrentVel(pos);
        float IAvatarHost.SeaY => seaY;
```

(d) Reset `ebtNavRng` + assert `fixedDeltaTime` in `Start`, right after the existing resets (:328):

```csharp
            navRng = new System.Random(99173);    // determinism: reset per run ...
            ebtNavRng = new System.Random(99174); // determinism: reset the dedicated EBT-nav stream per run
            BodyGenome.ResetGeneRng();             // determinism: reset per run ...
            if (!Mathf.Approximately(Time.fixedDeltaTime, 0.02f))
                Debug.LogWarning($"[EBT] Time.fixedDeltaTime={Time.fixedDeltaTime} != 0.02 -- the EBT substep accumulator (Dt=1/120) assumes 0.02; embodied determinism depends on it.");
```

- [ ] **Step 5: Compile clean.** Coplay `check_compile_errors`: no errors (all `IAvatarHost` implementers now satisfy the interface).

- [ ] **Step 6: GOLDEN (USER-RUN).** `[LIFE]` census byte-identical at `maxAvatars=0`, `seed=20260621` (D=39): `FoodHeading(c)` is unchanged (same `navRng` draw at the same point), `ebtNavRng` is drawn by nothing, and the `fixedDeltaTime` check is a no-op at 0.02. *(Batched for the owner.)*

- [ ] **Step 7: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs Assets/ProceduralWorld/Tests/ColonyAvatarsFixedTickTests.cs Assets/ProceduralWorld/Tests/ColonyAvatarsSyncTests.cs
git commit -m "feat(EBT): dedicated ebtNavRng + FoodHeadingFixed (fixed-step nav) + fixedDeltaTime assert (golden byte-identical)"
```

---

## Task 4: Fill `FixedTick` (drive EBT bodies) + gate `Sync` to Swimmers + factory swap behind a flag

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs` (`Sync` :199; `FixedTick` :233–242)
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (`useEbtBodies` field ~:309; factory swap :385)
- Test: `Assets/ProceduralWorld/Tests/ColonyAvatarsFixedTickTests.cs`

**Interfaces:**
- Consumes: `IAvatarHost.FoodHeadingFixed` (Task 3), `SteerableEbtBody`/`EbtAvatarFactory` (existing), `IAvatar.Tick`/`Center`/`ClampBelowSurface`.
- Produces: `OceanColony.useEbtBodies` (default false); a live `FixedTick` EBT drive.

- [ ] **Step 1: Rewrite the "drives nothing" test into "drives EBT bodies on the fixed step."** In `ColonyAvatarsFixedTickTests.cs`, REPLACE `FixedTick_WithNearFieldBodies_DrivesAndDrawsNothing_AtThisStage` (:43–61) with:

```csharp
        [Test]
        public void FixedTick_DrivesEbtBodies_OnTheFixedStep_UsingFixedHeading()
        {
            var host = new CountingHost();
            var f = new FakeFactory();
            var av = new ColonyAvatars(null, host, f);
            var pop = new List<Ent> { At(1, new Vector3(0, 0, 2)), At(2, new Vector3(0, 0, 3)) };

            av.Sync(pop, Vector3.zero, 10f, 8, null);     // create fake (non-Swimmer) near-field bodies
            Assert.AreEqual(2, av.Count);
            host.foodHeadingCalls = 0; host.foodHeadingFixedCalls = 0; host.currentVelCalls = 0;
            foreach (var a in f.live) a.ticks = 0;

            av.FixedTick(pop, 1f / 60f);

            // Each non-Swimmer body is advanced ONCE and latched from the FIXED-STEP heading (dedicated ebtNavRng),
            // never the shared Update-path FoodHeading.
            foreach (var a in f.live) Assert.AreEqual(1, a.ticks, "FixedTick advances each non-Swimmer body once");
            Assert.AreEqual(2, host.foodHeadingFixedCalls, "FixedTick draws the FIXED-STEP heading once per EBT body");
            Assert.AreEqual(0, host.foodHeadingCalls, "FixedTick must NOT draw the shared (Update-path) FoodHeading");
            Assert.AreEqual(2, host.currentVelCalls, "FixedTick latches the current once per EBT body");
        }
```

*(Keep `FixedTick_WithNoAvatars_...` and `SwimmerAvatar_Tick_IsNoOp` as-is — both still hold.)*

- [ ] **Step 2: Run the test, verify it FAILS** (USER-RUN). Expected: FAIL — `FixedTick` is still the no-op; `a.ticks == 0` and `foodHeadingFixedCalls == 0`.

- [ ] **Step 3: Fill `FixedTick`'s EBT branch.** In `ColonyAvatars.cs`, replace the loop body (:236–241):

```csharp
        public void FixedTick(List<Ent> pop, float fixedDt)
        {
            if (_avatars.Count == 0) return;   // nothing near-field (always true at maxAvatars=0) -> provably no side effects
            float seaY = _host.SeaY;
            for (int i = 0; i < pop.Count; i++)
            {
                var e = pop[i];
                if (!_avatars.TryGetValue(e.id, out var a) || !a.IsAlive) continue;
                if (a is SwimmerAvatar) continue;   // PhysX swimmers self-tick in their own FixedUpdate
                // Self-steering EBT body: latch navigation on the FIXED step (FoodHeadingFixed draws the DEDICATED
                // ebtNavRng -> the far-creature navRng order is invariant to embodiment), advance, then write the
                // physics COM back into the data record BEFORE FarTick reads e.pos.
                a.DesiredHeading = _host.FoodHeadingFixed(e);
                a.WaterVel = _host.CurrentVel(e.pos);
                a.Tick(fixedDt);
                e.pos = a.Center;
                if (e.pos.y > seaY - 1.5f) { a.ClampBelowSurface(seaY); e.pos.y = seaY - 1.5f; }
            }
        }
```

- [ ] **Step 4: Gate `Sync`'s write-back/latch to SwimmerAvatars.** In `ColonyAvatars.cs`, change the per-avatar branch (:199) so EBT bodies are NOT driven from `Update` (they are driven on the fixed step in `FixedTick`):

```csharp
                if (_avatars.TryGetValue(e.id, out var a)) { if (a.IsAlive && a is SwimmerAvatar) { e.pos = a.Center; if (e.pos.y > seaY - 1.5f) { a.ClampBelowSurface(seaY); e.pos.y = seaY - 1.5f; } a.DesiredHeading = _host.FoodHeading(e); a.WaterVel = _host.CurrentVel(e.pos); } }   // SwimmerAvatars drive here (Update, PhysX); self-steering EBT bodies drive on the FIXED step (FixedTick) for determinism
                else if (d2 < addR2 && _avatars.Count < maxAvatars) _avatars[e.id] = _factory.Make(e);
```

- [ ] **Step 5: Run the test, verify it PASSES** (USER-RUN). Full `ColonyAvatarsFixedTickTests` + `ColonyAvatarsSyncTests` green.

- [ ] **Step 6: Add the `useEbtBodies` flag + gated factory swap.** In `OceanColony.cs`, add the field in the Near-field header block (after `maxAvatars`, :309):

```csharp
        public int maxAvatars = 150;          // safety cap on instantiated near-field bodies
        public bool useEbtBodies = false;     // SP0a: OFF -> SwimmerAvatar (PhysX render body). ON -> deterministic
                                              // SteerableEbtBody (EBT). Flip only for embodied runs (SP1+). Default
                                              // OFF keeps the golden byte-identical.
```

Then the factory construction (:385):

```csharp
            IAvatarFactory avatarFactory = useEbtBodies
                ? (IAvatarFactory)new EbtAvatarFactory()
                : new SwimmerAvatarFactory(transform);
            _avatars = new ColonyAvatars(transform, this, avatarFactory);   // owns the near-field bodies + haze (builds the haze)
```

- [ ] **Step 7: Compile clean.** Coplay `check_compile_errors`.

- [ ] **Step 8: GOLDEN (USER-RUN).** `[LIFE]` census byte-identical at `maxAvatars=0`, `seed=20260621` (D=39): `_avatars` is empty → `FixedTick` early-returns and `Sync` creates no bodies; `useEbtBodies=false` keeps the SwimmerAvatar path. Then a small-N sanity: set `useEbtBodies=true`, `maxAvatars=8`, fly the camera to a cluster → confirm near-field creatures move under EBT (positions advance) and nothing throws. *(Batched for the owner.)*

- [ ] **Step 9: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs Assets/ProceduralWorld/Tests/ColonyAvatarsFixedTickTests.cs
git commit -m "feat(EBT): drive EBT bodies from FixedTick (fixed-step nav) + Sync gated to Swimmers + gated EbtAvatarFactory swap"
```

---

## Task 5: `[EBT]` instrumentation + profiling

**Files:**
- Modify: `Assets/ProceduralWorld/Scripts/Life/SwimEval.cs` (`Sim` accessor)
- Modify: `Assets/ProceduralWorld/Scripts/Life/SteerableEbtBody.cs`
- Modify: `Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs` (`EbtStats`)
- Modify: `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (`logEbt` + `[EBT]` log)

**Interfaces:**
- Produces: `SwimEval.Sim.MaxOmegaBackstop`; `SteerableEbtBody.{YawRate, Speed, OmegaRatio}`; `ColonyAvatars.EbtStats(...)`; `OceanColony.logEbt`.
- Consumes: `_sim.OmegaNow()`, `_sim.Velocity`.

**Note:** this task is instrumentation + a USER-RUN/Coplay profile; there is no EditMode oracle (it reads live near-field state). Its gate is: compiles clean, golden still byte-identical (all new code gated by `logEbt`/`useEbtBodies`, unread at `maxAvatars=0`), and the USER-RUN observations below.

- [ ] **Step 1: Expose the backstop + wrapper readouts.** In `SwimEval.cs`, next to `MaxTurnCmd` (Task 2 accessor):

```csharp
            internal float MaxTurnCmd => _maxTurnCmd;
            internal static float MaxOmegaBackstop => MaxOmega;   // [EBT] instrumentation: the §11.1 numerical yaw-rate cap
```

In `SteerableEbtBody.cs`, after `WorkDone` (Task 1):

```csharp
        internal float WorkDone => _sim.LiveWork;
        internal float YawRate => _sim.OmegaNow();                                  // rad/s (yaw)
        internal float Speed => _sim.Velocity.magnitude;                            // m/s (COM)
        internal float OmegaRatio => Mathf.Abs(_sim.OmegaNow()) / SwimEval.Sim.MaxOmegaBackstop;   // |ω|/MaxOmega -- must stay < 1 (drag-set turns, §11.1)
```

- [ ] **Step 2: Add `EbtStats` to `ColonyAvatars`.** After `Count` (:183):

```csharp
        // [EBT] instrumentation (diagnostic, order-independent): population count + mean cruise + mean |yaw rate| +
        // the worst |ω|/MaxOmega ratio across live EBT bodies. The ratio must stay < 1 (turns are drag-set, §11.1).
        public void EbtStats(out int n, out float meanSpeed, out float meanAbsYaw, out float maxOmegaRatio)
        {
            n = 0; float sSpeed = 0f, sYaw = 0f; maxOmegaRatio = 0f;
            foreach (var kv in _avatars)
                if (kv.Value is SteerableEbtBody b && b.IsAlive)
                {
                    n++; sSpeed += b.Speed; sYaw += Mathf.Abs(b.YawRate);
                    if (b.OmegaRatio > maxOmegaRatio) maxOmegaRatio = b.OmegaRatio;
                }
            meanSpeed = n > 0 ? sSpeed / n : 0f;
            meanAbsYaw = n > 0 ? sYaw / n : 0f;
        }
```

- [ ] **Step 3: Add the gated `[EBT]` log.** In `OceanColony.cs`, add the flag by `useEbtBodies` (:309):

```csharp
        public bool logEbt = false;           // [EBT] instrumentation: population cruise/turn-rate/|ω|-ratio, on the 8s log
```

Then in the 8 s log block in `FixedUpdate` (:847):

```csharp
            if (logTimer >= 8f)
            {
                logTimer = 0f; RecomputeBinQuantiles(); Log();
                if (logEbt && useEbtBodies)
                {
                    _avatars.EbtStats(out int en, out float ec, out float ey, out float er);
                    Debug.Log($"[EBT] n={en} cruise={ec:F2} m/s | mean|ω|={ey:F3} rad/s | max|ω|/MaxOmega={er:F2} (must be <1 = drag-set)");
                }
            }
```

- [ ] **Step 4: Compile clean.** Coplay `check_compile_errors`.

- [ ] **Step 5: GOLDEN (USER-RUN).** Byte-identical at `maxAvatars=0` (all new code is behind `logEbt`/`useEbtBodies`, unread when off).

- [ ] **Step 6: PROFILE (USER-RUN + Coplay).** Set `useEbtBodies=true`, `logEbt=true`, a **small** config (e.g. `carryingCap≈800`, `worldSize` co-shrunk per the spec §9 tuple), and `maxAvatars` high enough to embody the visible cluster. Then:
  - Read the `[EBT]` line: confirm `max|ω|/MaxOmega < 1` (turns are drag-set, not clamp-set), non-zero cruise, no NaN.
  - Coplay `get_worst_cpu_frames` at a steady near-field population → record the per-frame `FixedTick`/`StepLive` cost at N bodies.
  - Coplay `get_worst_cpu_frames` / `get_worst_gc_frames` across a **reproduction burst** → record the per-birth `Reconstruct`+`LambK` spike SEPARATELY from steady stepping (births are the amortization risk; steady stepping is not the same cost as a birth burst).
  - Record both numbers in the SP1 notes — they fix the "how small must small be" tuple (spec §9). Do NOT frame-amortize `StepLive` (breaks determinism); if it is too costly, that is a *scale* decision (shrink the tuple), per the spec.

- [ ] **Step 7: Commit.**

```bash
git add Assets/ProceduralWorld/Scripts/Life/SwimEval.cs Assets/ProceduralWorld/Scripts/Life/SteerableEbtBody.cs Assets/ProceduralWorld/Scripts/Life/ColonyAvatars.cs Assets/ProceduralWorld/Scripts/Life/OceanColony.cs
git commit -m "feat(EBT): [EBT] instrumentation (cruise/turn-rate/|ω|-ratio) + EbtStats; wrapper readouts for profiling"
```

---

## Self-Review

- **Spec coverage (SP0a bullets):** work ledger → Task 1; Task 6 wiring (FixedTick + factory swap behind a flag) → Task 4; Task 7 calibration (`_maxTurnCmd` derived, `_gainK` labeled) → Task 2; dedicated RNG stream + fixed-step nav + `fixedDeltaTime` assert → Task 3 (+ the fixed-step drive in Task 4); profile (StepLive-at-N AND per-birth cost, separated) → Task 5; golden byte-identical at `maxAvatars=0` → gated in every task (Tasks 3/4/5 USER-RUN golden). ✓
- **Determinism:** the ledger is trajectory-neutral (writes only `LiveWork`); `ebtNavRng` is separate from `navRng`; EBT nav is drawn in `FixedTick` (fixed step), not `Sync`; `FoodHeading(c)` path preserved verbatim; `fixedDeltaTime` asserted. ✓
- **Placeholder scan:** no TBD/TODO; every code step shows the exact edit. The `EbtBody_GoldenHash` literal stays owner-seeded (`EXPECTED=0u`, self-ignores) — Task 1/2 do not change positions so it needs no refill. ✓
- **Type consistency:** `LiveWork` (field) / `WorkDone` (wrapper); `_maxTurnCmd` (readonly) / `MaxTurnCmd` (accessor); `FoodHeadingFixed` on the interface, both fakes, and OceanColony; `useEbtBodies`/`logEbt` flags; `EbtStats(out int,out float,out float,out float)`; `MaxOmegaBackstop`/`YawRate`/`Speed`/`OmegaRatio`. Consistent across tasks. ✓
- **Scope:** SP0a only (headless body + wiring + calibration + profile). The two-Update-framerate determinism test, full embodiment, the new embodied oracle, and economy re-stabilization are **SP1** (not here). The render skin is **SP0b**. ✓
