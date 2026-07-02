# SP1 Wave 3b — Parallelize Physics + Full-Precision Oracle + Two-Framerate Test

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development. Steps use checkbox (`- [ ]`).
> Determinism-critical: the CONTROLLER proves determinism (two-run bit-identical) and measures perf LIVE, not by
> relaying a diff review (`controller-catches-systemic-mistakes`). Every perf/determinism claim is a measured gate.

**Goal:** Buy ~600-at-real-time by parallelizing the (independent) physics stepping — **losslessly** (bit-exact Mono
floats) — then lock the deterministic embodied run behind a full-precision oracle and a two-framerate determinism test.

**Architecture:** `StepBodies` splits into a SERIAL heading pre-pass (draws the shared `ebtNavRng` in `pop` order) and a
PARALLEL body-advance (`Parallel.For` over independent bodies — each writes only its own `e.body`/`e.pos`). Then a
`[UnityTest]` captures an IEEE-bit, order-independent per-Ent checksum over the fixed small-world config (the SP2+ gate),
and a second `[UnityTest]` runs the same seed at two `Update` cadences and asserts identical census.

**Tech Stack:** Unity C#, `System.Threading.Tasks.Parallel.For` (managed, NOT Burst — Burst needs a blittable rewrite +
carries Burst-vs-Mono float-determinism risk; deferred), Unity Test Framework, Coplay for measured gates.

## Global Constraints
- **Design:** `docs/superpowers/specs/2026-07-02-sp1-wave3-physics-render-split-design.md` §3.3 (parallelize), §4 (two-framerate), §5 (oracle).
- **Lossless + bit-exact:** parallelization must NOT change the trajectory — same Mono float ops, independent writes → order-independent. Proven by two-run **bit-identical** census, not assumed. If it diverges, fall back to serial.
- **`ebtNavRng` serial in `pop` order** — hoisted to the pre-pass; the parallel section draws NO RNG.
- **Thread-safety (grounded):** `SwimEval` is pure (`:22` — no `Time.*`/`Random`/`Debug`, no mutable statics); `Tick`/`StepLive` touch only per-instance state; `CurrentVel` reads the field read-only. NO Unity main-thread API in the parallel body.
- **Behind `smallWorld`:** flag-off legacy path byte-identical (D=39 golden, already pinned).
- **Perf + determinism are MEASURED gates.**
- Targeted `git add`; never `Sky.mat`/`SampleScene.unity`.

---

### Task 1: Parallelize `StepBodies` (serial heading pre-pass + `Parallel.For` advance)

**Files:** `OceanColony.cs` (`StepBodies` + a heading buffer field).

**Interfaces:** Produces the same `e.pos`/`e.body` state as the serial version, bit-identical, faster.

- [ ] **Step 1: Add a reusable heading buffer** (avoid per-tick alloc): `Vector3[] _headings;` field.

- [ ] **Step 2: Rewrite `StepBodies` in two phases**

```csharp
        Vector3[] _headings;
        void StepBodies(float fixedDt)
        {
            int n = pop.Count;
            if (_headings == null || _headings.Length < n) _headings = new Vector3[Mathf.Max(n, 64)];
            // SERIAL pre-pass: draw the SHARED ebtNavRng in pop index order (deterministic) -> heading per body.
            for (int i = 0; i < n; i++)
                _headings[i] = pop[i].body != null ? FoodHeadingFixed(pop[i]) : Vector3.zero;
            // PARALLEL advance: bodies are independent (each writes only its own e.body/e.pos); no RNG here; SwimEval is
            // pure (SwimEval.cs:22) so Tick/StepLive are thread-safe; CurrentVel reads the field read-only. Order-
            // independent -> bit-identical to the serial version regardless of thread scheduling.
            System.Threading.Tasks.Parallel.For(0, n, i =>
            {
                var c = pop[i];
                if (c.body == null) return;
                c.body.DesiredHeading = _headings[i];
                c.body.WaterVel = CurrentVel(c.pos);
                c.body.Tick(fixedDt);
                c.pos = c.body.Center;
                if (c.pos.y > seaY - 1.5f) { c.body.ClampBelowSurface(seaY); c.pos.y = seaY - 1.5f; }
            });
        }
```

- [ ] **Step 3: Compile-check (Coplay).**

- [ ] **Step 4: DETERMINISM gate (USER-RUN + Coplay) — the load-bearing check.** Two separate `smallWorld` runs from
  the seed -> **byte-identical** `[LIFE]` census (parallelization preserved bit-exactness). If it diverges, STOP — either
  a float-order issue or a hidden shared read; fall back to serial and investigate. Also: economy unchanged.

- [ ] **Step 5: PERF gate (Coplay, MEASURED).** Re-time `StepBodies` (the `MeasureTick` probe) vs the ~7.4 ms serial
  baseline at ~370 bodies; record the parallel number + the fixed-step total. Confirm the physics share drops.

- [ ] **Step 6: Commit** — `feat(SP1 W3b): parallelize StepBodies (serial ebtNavRng pre-pass + Parallel.For advance)`

---

### Task 2: Full-precision embodied oracle

**Files:** `OceanColony.cs` (an internal `EmbodiedChecksum()` over `pop`); `Assets/ProceduralWorld/Tests/EmbodiedOracleTests.cs` (new `[UnityTest]`).

**Interfaces:** Produces `internal uint EmbodiedChecksum()` — an order-independent (XOR/sum) FNV-1a over
`SingleToInt32Bits` of the load-bearing per-Ent quantities (`pos.x/y/z`, `energy`, `plan`, `carnivory`), so it is
independent of `pop` order and catches full-precision divergence (not the F2 `[LIFE]` line).

- [ ] **Step 1: Add the checksum** (order-independent — combine per-Ent hashes with XOR so pop order doesn't matter):

```csharp
        // SP1 W3b: full-precision, order-INDEPENDENT checksum of the load-bearing per-Ent state (IEEE bits). XOR-combined
        // so it is invariant to pop[] order. The embodied oracle (smallWorld); NOT the F2-rounded [LIFE] diagnostic.
        internal uint EmbodiedChecksum()
        {
            uint acc = 0;
            for (int i = 0; i < pop.Count; i++)
            {
                var c = pop[i];
                uint h = 2166136261u;
                void Mix(float f) { h = (h ^ (uint)System.BitConverter.SingleToInt32Bits(f)) * 16777619u; }
                Mix(c.pos.x); Mix(c.pos.y); Mix(c.pos.z); Mix(c.energy); Mix(c.carnivory); h ^= (uint)c.plan;
                acc ^= h;   // order-independent combine
            }
            return acc;
        }
```

- [ ] **Step 2: Write the oracle `[UnityTest]`** (mirrors `GoldenMasterDeterminismTests`: reuse the open scene, pin
  seed + `smallWorld=true` + `filterGain=0`, gate on `CurrentsReady`, advance a FIXED number of fixed-tick epochs by
  counting `[LIFE]` lines, then compare `EmbodiedChecksum()` to a committed hex literal; first run captures + `Assert.Ignore`).
  Full test code lands here during implementation (model it exactly on `GoldenMasterDeterminismTests.cs`).

- [ ] **Step 3: USER-RUN capture + commit the literal** (like the EBT golden re-seed): run once, paste the printed
  checksum literal, re-run GREEN, commit. Confirm a second run reproduces it (determinism).

- [ ] **Step 4: Commit** — `test(SP1 W3b): full-precision embodied oracle (order-independent per-Ent checksum)`

---

### Task 3: Two-framerate determinism test

**Files:** `Assets/ProceduralWorld/Tests/EmbodiedOracleTests.cs` (add a `[UnityTest]`).

- [ ] **Step 1: Write the two-framerate test** — run `smallWorld` from the seed at cadence A (`Time.captureDeltaTime =
  1f/60f`), capture `EmbodiedChecksum()` at N fixed-tick epochs; reload/reseed, run at cadence B (`1f/20f`), capture;
  `Assert.AreEqual`. `captureDeltaTime` forces a deterministic Update:FixedUpdate ratio, so the two differ ONLY in
  `Update` frequency — the exact thing the split was meant to make irrelevant. (Reset `captureDeltaTime = 0` in teardown.)
  Full code lands during implementation; the assertion shape is: **same seed, two Update cadences -> identical checksum**.

- [ ] **Step 2: USER-RUN** the test; it must pass GREEN (proves framerate-independence by construction on the split).

- [ ] **Step 3: Commit** — `test(SP1 W3b): two-framerate determinism test (embodied run is Update-cadence-independent)`

---

## Gates (all MEASURED)
- **Task 1:** two-run **bit-identical** census (lossless parallelization) + **measured** `StepBodies`/fixed-step drop + economy unchanged. Flag-off D=39 byte-identical.
- **Task 2:** oracle green + a second run reproduces the checksum.
- **Task 3:** two-framerate identical checksum (framerate-independence proven, not just inferred from the two-run check).

## Self-Review
- **Coverage:** design §3.3 (parallelize) → T1; §5 (oracle) → T2; §4 (two-framerate) → T3.
- **Determinism:** `ebtNavRng` hoisted serial (T1 Step 2); thread-safety grounded (`SwimEval.cs:22`, per-instance state, read-only `CurrentVel`). Parallel float bit-exactness is ASSERTED by the two-run test, not assumed — serial fallback if it fails.
- **Honest gap:** the T2/T3 test *bodies* are modeled on `GoldenMasterDeterminismTests` and finalized during implementation (the assertion shape + the checksum are fully specified; the scene-load boilerplate is lifted from the existing golden test, not a placeholder for undecided behavior).
- **Perf caveat:** `Parallel.For` overhead is real at tiny N but negligible at 370-600; if it ever regresses small runs, guard with a serial path below a body-count threshold (measure first).
