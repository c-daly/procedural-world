using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;

namespace ProceduralWorld.Life.Tests
{
    // ============================================================================================
    // FRONTIER-SWEEP HARNESS for the standalone EBT swim-evaluation module (SwimEval).
    //
    //   body-plans  x  gait-grid  ->  SwimEval.Evaluate  ->  (cruiseSpeed, costOfTransport, gamma)
    //
    // It sweeps a spread of body archetypes (slender multi-segment undulators ... compact stubby
    // bodies) across a gait grid (frequency x amplitude x body-wave), records every eval, and emits:
    //   (1) a FULL CSV at project-root  swim_frontier.csv  (one row per genome, header included);
    //   (2) a single self-interpreting FRONTIER SUMMARY via Debug.Log -- per cruiseSpeed bin it reports
    //       the MIN cost-of-transport (the efficient frontier), median CoT, count, and the gait that
    //       achieved the min; plus the max achievable cruiseSpeed (morphology ceiling) and a one-number
    //       super-linearity indicator (CoT(top bin)/CoT(low bin) along the frontier, + its exponent).
    //
    // This is TEST/EDITOR code: it may use any UnityEngine API (Debug.Log, Application.dataPath). It
    // ONLY CALLS SwimEval.Evaluate -- it does not modify SwimEval or any live-sim type. Deterministic:
    // a fixed, hand-built genome grid (no RNG), so re-runs are bit-identical.
    //
    // IMPORTANT GAIT NOTE (verified against SwimEval.cs):
    //   SwimEval drives the gait off the BODY-LEVEL genes  BodyGenome.swimFreq (frequency, Hz) and
    //   BodyGenome.swimWave (per-segment phase lag, rad), and the PER-PART  PartGene.jAmp  (joint
    //   amplitude, via ampDeg = clamp(jAmp+20, 32, 58) deg). PartGene.jFreq / jPhase are INERT in
    //   SwimEval (never read). So the meaningful frequency knob is swimFreq -- THIS is the "freqHz"
    //   axis below. (We also copy freqHz into every part's jFreq to keep the genome internally
    //   coherent, but it is swimFreq that the evaluator reads.) The amplitude axis is jAmp; it is
    //   swept across [10,42] because amp = clamp(jAmp+20,32,58) saturates outside jAmp in [12,38] --
    //   so [10,42] sweeps the FULL effective amplitude band 32..58 deg with good interior coverage
    //   rather than wasting evals on saturated duplicates.
    //
    // HOW TO RUN: Unity Test Runner -> EditMode -> select
    //   ProceduralWorld.Life.Tests / SwimFrontierSweep / Sweep_emit_csv_and_frontier_summary
    // and Run (it is [Explicit] so it does NOT run with the normal suite). Then read the Console log
    // and/or the CSV. Path is logged.
    // ============================================================================================
    public class SwimFrontierSweep
    {
        // ---------- body-plan archetypes (constructed the same way the SwimEval litmus builds genomes) ----------

        static PartGene Seg(Vector3 size, float density, Vector3 attach)
            => new PartGene { type = PartType.Segment, size = size, density = density, attach = attach, orient = Vector3.zero, mirror = false };

        // A straight axial chain root->c1->...->cn along +z. Each entry is (segment size, attach-z onto its
        // parent). No rotation, no mirror -> a clean undulator whose only gait is the swept (freq,amp,wave).
        static BodyGenome Chain(params (Vector3 size, float attachZ)[] parts)
        {
            var g = new BodyGenome();
            PartGene prev = null;
            for (int i = 0; i < parts.Length; i++)
            {
                var node = Seg(parts[i].size, 4f, i == 0 ? Vector3.zero : new Vector3(0f, 0f, parts[i].attachZ));
                if (i == 0) g.root = node; else prev.children.Add(node);
                prev = node;
            }
            return g;
        }

        struct Plan { public string id; public System.Func<BodyGenome> make; public Plan(string id, System.Func<BodyGenome> make) { this.id = id; this.make = make; } }

        // Five archetypes spanning the achievable (speed, cost) space: segment counts {6,5,4,3,3} and
        // fineness (length/girth) from very high (eel) to low (fat compact body). MaxDepth=5 in the
        // physics build, so the deepest chain is root + 5 children = 6 segments (depths 0..5).
        static readonly Plan[] Plans =
        {
            // SlenderEel -- 6 segments, long + thin, light taper -> very high fineness, anguilliform.
            new Plan("SlenderEel", () => Chain(
                (new Vector3(0.20f, 0.16f, 0.55f), 0f),
                (new Vector3(0.18f, 0.14f, 0.55f), 0.50f),
                (new Vector3(0.17f, 0.13f, 0.52f), 0.50f),
                (new Vector3(0.15f, 0.13f, 0.50f), 0.48f),
                (new Vector3(0.14f, 0.12f, 0.48f), 0.46f),
                (new Vector3(0.13f, 0.12f, 0.45f), 0.44f))),

            // LongUndulator -- 5 segments, moderate slenderness, steady taper.
            new Plan("LongUndulator", () => Chain(
                (new Vector3(0.40f, 0.28f, 0.60f), 0f),
                (new Vector3(0.34f, 0.26f, 0.56f), 0.55f),
                (new Vector3(0.28f, 0.22f, 0.52f), 0.52f),
                (new Vector3(0.22f, 0.18f, 0.48f), 0.50f),
                (new Vector3(0.18f, 0.15f, 0.44f), 0.46f))),

            // MidFish -- 4 segments, carangiform-ish: fuller front, tapering tail.
            new Plan("MidFish", () => Chain(
                (new Vector3(0.50f, 0.34f, 0.70f), 0f),
                (new Vector3(0.42f, 0.30f, 0.62f), 0.62f),
                (new Vector3(0.32f, 0.24f, 0.54f), 0.56f),
                (new Vector3(0.22f, 0.18f, 0.46f), 0.50f))),

            // CompactBody -- 3 segments, wide + tall -> low fineness, high form drag (a "box").
            new Plan("CompactBody", () => Chain(
                (new Vector3(0.70f, 0.50f, 0.60f), 0f),
                (new Vector3(0.60f, 0.44f, 0.50f), 0.50f),
                (new Vector3(0.45f, 0.34f, 0.42f), 0.42f))),

            // ThunniformStub -- MISNAMED CONTROL (kept for the A/B). 3 segments: heavy BLUFF head
            // (0.80x0.55 frontal ~= 0.44 m^2, ~14x the SlenderEel's), thin peduncle, and a caudal that is
            // wide on the STROKE axis (x=0.60) but thin on the SPAN axis (y=0.13). Slowest plan in the sweep;
            // the two variants below decompose WHY (head drag vs tail-axis) -- see notes on each.
            new Plan("ThunniformStub", () => Chain(
                (new Vector3(0.80f, 0.55f, 0.85f), 0f),
                (new Vector3(0.22f, 0.18f, 0.40f), 0.60f),
                (new Vector3(0.60f, 0.13f, 0.42f), 0.40f))),

            // ThunSlimHead -- ISOLATES HEAD DRAG: the Stub's peduncle + caudal UNCHANGED, but a streamlined
            // fusiform head (frontal 0.34x0.30 ~= 0.10 m^2, ~1/4 the Stub's). If this is much faster than the
            // Stub, the bluff head was the dominant limiter (form drag), not the tail.
            new Plan("ThunSlimHead", () => Chain(
                (new Vector3(0.34f, 0.30f, 0.85f), 0f),
                (new Vector3(0.22f, 0.18f, 0.40f), 0.60f),
                (new Vector3(0.60f, 0.13f, 0.42f), 0.40f))),

            // ThunProper -- ISOLATES TAIL AXIS (on top of the slim head): fusiform body tapering to a thin
            // peduncle, then a LUNATE caudal that is thin on the stroke axis (x=0.10) but TALL on the span axis
            // (y=0.58) with a short chord (z=0.24) -> high Lamb kx * span -> real lateral added mass at the tail.
            // This is what "thunniform" should geometrically be. Faster still than ThunSlimHead confirms the
            // Stub also had the tail on the wrong axis. (Still undulatory: the sweep applies uniform jAmp, so
            // this does NOT yet exercise stiff-body/rear-only oscillation or lift-based foil thrust -- see A(b).)
            new Plan("ThunProper", () => Chain(
                (new Vector3(0.34f, 0.30f, 0.85f), 0f),
                (new Vector3(0.16f, 0.15f, 0.55f), 0.60f),
                (new Vector3(0.08f, 0.10f, 0.32f), 0.46f),
                (new Vector3(0.10f, 0.58f, 0.24f), 0.26f))),

            // ThunFoil -- SAME fusiform body as ThunProper, but the caudal is a SURFACE FIN (thin-x, tall-span-y,
            // short-chord-z) instead of a tall Segment: exercises the fin-lift channel. The reactive added-mass
            // channel restores the fin's true span (self-start from rest); the circulatory foil term (AR = y/z)
            // drives cruise + the efficiency signature. reactiveRatio drops toward 0 (thrust is circulatory).
            new Plan("ThunFoil", () => {
                var g = new BodyGenome();
                g.root = Seg(new Vector3(0.34f, 0.30f, 0.85f), 4f, Vector3.zero);
                var c1 = Seg(new Vector3(0.16f, 0.15f, 0.55f), 4f, new Vector3(0f, 0f, 0.60f)); g.root.children.Add(c1);
                var c2 = Seg(new Vector3(0.08f, 0.10f, 0.32f), 4f, new Vector3(0f, 0f, 0.46f)); c1.children.Add(c2);
                var fin = new PartGene { type = PartType.Surface, size = new Vector3(0.03f, 0.58f, 0.10f),
                                         density = 4f, attach = new Vector3(0f, 0f, 0.26f), orient = Vector3.zero, mirror = false };
                c2.children.Add(fin);
                return g;
            }),
        };

        // ---------- gait grid ----------
        // freqHz == BodyGenome.swimFreq, swept across its live clamp [0.2, 2.5] (the frequency SwimEval reads).
        static readonly float[] Freqs = Linspace(0.2f, 2.5f, 8);
        // jAmp swept across [10,42]: amp = clamp(jAmp+20,32,58) so this spans the full effective amplitude band.
        static readonly float[] Amps = Linspace(10f, 42f, 8);
        // swimWave (per-segment phase lag, rad): 3 values spanning the traveling-wave coherence curve.
        static readonly float[] Waves = { 0.5f, 1.0f, 2.0f };

        const int NumBins = 10;   // cruiseSpeed bins for the frontier summary

        struct Row { public string plan; public float freq, amp, wave, cruise, cot, gamma; }

        // [Explicit] one-off measurement instrument: runs ONLY when selected directly, NOT in a Run All
        // (its job — producing swim_frontier.csv + the frontier summary — is on-demand; keeping it out of
        // the regression suite also avoids a CSV sharing-violation failure when the file is open elsewhere).
        [Test, Explicit("Frontier sweep over body-plans x gait; writes swim_frontier.csv + logs the efficient frontier. Run on demand.")]
        public void Sweep_emit_csv_and_frontier_summary()
        {
            var rows = new List<Row>(Plans.Length * Freqs.Length * Amps.Length * Waves.Length);

            foreach (var plan in Plans)
                foreach (float wave in Waves)
                    foreach (float amp in Amps)
                        foreach (float freq in Freqs)
                        {
                            var g = plan.make();          // fresh genome (no shared mutable state)
                            ApplyGait(g, freq, amp, wave);
                            SwimPerf perf = SwimEval.Evaluate(g);
                            rows.Add(new Row
                            {
                                plan = plan.id, freq = freq, amp = amp, wave = wave,
                                cruise = perf.cruiseSpeed, cot = perf.costOfTransport, gamma = perf.reactiveRatio,
                            });
                        }

            string csvPath = WriteCsv(rows);
            string summary = BuildFrontierSummary(rows, csvPath);
            Debug.Log(summary);

            // Sanity asserts (cheap, keep the run honest): the sweep produced data and a positive ceiling.
            Assert.That(rows.Count, Is.EqualTo(Plans.Length * Freqs.Length * Amps.Length * Waves.Length));
            float maxCruise = 0f; foreach (var r in rows) if (r.cruise > maxCruise) maxCruise = r.cruise;
            Assert.That(maxCruise, Is.GreaterThan(0f), "at least one body-plan/gait must self-propel forward");
        }

        // Apply a gait to EVERY actuated joint uniformly: set body-level swimFreq/swimWave, and every part's
        // jAmp (the per-joint amplitude SwimEval reads) + jFreq (kept coherent though inert in SwimEval).
        static void ApplyGait(BodyGenome g, float freq, float jAmp, float wave)
        {
            g.swimFreq = freq;
            g.swimWave = wave;
            ApplyToAll(g.root, freq, jAmp);
        }

        static void ApplyToAll(PartGene p, float freq, float jAmp)
        {
            p.jFreq = freq;   // inert in SwimEval, set only for genome coherence
            p.jAmp = jAmp;    // amp = clamp(jAmp+20, 32, 58) deg per actuated joint
            foreach (var c in p.children) ApplyToAll(c, freq, jAmp);
        }

        // ---------- CSV ----------

        static string WriteCsv(List<Row> rows)
        {
            var sb = new StringBuilder(rows.Count * 64);
            sb.Append("bodyPlan,swimFreq,jAmp,swimWave,cruiseSpeed,costOfTransport,reactiveRatio\n");
            foreach (var r in rows)
            {
                sb.Append(r.plan).Append(',')
                  .Append(F(r.freq)).Append(',').Append(F(r.amp)).Append(',').Append(F(r.wave)).Append(',')
                  .Append(F(r.cruise)).Append(',').Append(F(r.cot)).Append(',').Append(F(r.gamma)).Append('\n');
            }
            string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "swim_frontier.csv"));
            try { File.WriteAllText(path, sb.ToString()); }
            catch (System.IO.IOException e) { Debug.LogWarning($"[SwimFrontierSweep] could not write {path} ({e.Message}); the frontier summary is still logged below."); }
            return path;
        }

        // ---------- frontier summary ----------

        static string BuildFrontierSummary(List<Row> rows, string csvPath)
        {
            float maxCruise = 0f;
            foreach (var r in rows) if (r.cruise > maxCruise) maxCruise = r.cruise;
            float span = Mathf.Max(maxCruise, 1e-6f);

            // Bin by cruiseSpeed into NumBins over [0, maxCruise]. Per bin: min CoT (frontier) + argmin gait,
            // median CoT, count. (CoT for near-zero-speed gaits is large-but-finite, so it never wins the MIN
            // frontier -- the efficient frontier is robust to non-propulsive thrashing.)
            var bins = new List<Row>[NumBins];
            for (int i = 0; i < NumBins; i++) bins[i] = new List<Row>();
            foreach (var r in rows)
            {
                int b = Mathf.Clamp(Mathf.FloorToInt(Mathf.Max(0f, r.cruise) / span * NumBins), 0, NumBins - 1);
                bins[b].Add(r);
            }

            var sb = new StringBuilder(4096);
            sb.Append("===== SWIM FRONTIER SUMMARY (CoT vs cruiseSpeed) =====\n");
            sb.Append("evals=").Append(rows.Count)
              .Append("  bodyPlans=").Append(Plans.Length)
              .Append("  grid=freq").Append(Freqs.Length).Append("x amp").Append(Amps.Length).Append("x wave").Append(Waves.Length)
              .Append("\n");
            sb.Append("CSV (full per-genome rows): ").Append(csvPath).Append('\n');
            sb.Append("MAX achievable cruiseSpeed (morphology ceiling across swept bodies) = ")
              .Append(F4(maxCruise)).Append(" m/s\n");
            sb.Append("Efficient frontier = MIN costOfTransport per cruiseSpeed bin (lower = more efficient).\n");
            sb.Append(string.Format(CultureInfo.InvariantCulture,
                "{0,-12} {1,8} {2,12} {3,12} {4,6}   {5}\n",
                "speedBin", "midV", "minCoT", "medCoT", "n", "argmin gait (freq,jAmp,wave,plan,cruise,gamma)"));

            // collect non-empty bins (sorted by speed already, bin 0..N-1)
            var fb = new List<(int bin, float mid, float minCot, float medCot, int n, Row arg)>();
            for (int b = 0; b < NumBins; b++)
            {
                var list = bins[b];
                if (list.Count == 0) continue;
                float lo = span * b / NumBins, hi = span * (b + 1) / NumBins, mid = 0.5f * (lo + hi);
                float minCot = float.PositiveInfinity; Row arg = list[0];
                var cots = new List<float>(list.Count);
                foreach (var r in list) { cots.Add(r.cot); if (r.cot < minCot) { minCot = r.cot; arg = r; } }
                cots.Sort();
                float med = cots[cots.Count / 2];
                fb.Add((b, mid, minCot, med, list.Count, arg));

                sb.Append(string.Format(CultureInfo.InvariantCulture,
                    "[{0,5}-{1,-5}] {2,8} {3,12} {4,12} {5,6}   freq={6} amp={7} wave={8} {9} v={10} g={11}\n",
                    F2(lo), F2(hi), F3(mid), F4(minCot), F4(med), list.Count,
                    F2(arg.freq), F1(arg.amp), F2(arg.wave), arg.plan, F3(arg.cruise), F2(arg.gamma)));
            }

            // most-efficient operating point (global min frontier CoT) + super-linearity indicator.
            if (fb.Count >= 1)
            {
                var best = fb[0]; foreach (var e in fb) if (e.minCot < best.minCot) best = e;
                sb.Append("MOST-EFFICIENT cruise (global min frontier CoT): midV=")
                  .Append(F3(best.mid)).Append(" m/s  CoT=").Append(F4(best.minCot)).Append('\n');
            }
            if (fb.Count >= 2)
            {
                var low = fb[0];                 // lowest non-empty speed bin
                var top = fb[fb.Count - 1];      // highest non-empty speed bin
                float cotRatio = top.minCot / Mathf.Max(low.minCot, 1e-9f);
                float speedRatio = top.mid / Mathf.Max(low.mid, 1e-9f);
                sb.Append("SUPER-LINEARITY INDICATOR (along the MIN-CoT frontier):\n");
                sb.Append("  low bin  midV=").Append(F3(low.mid)).Append(" CoT=").Append(F4(low.minCot)).Append('\n');
                sb.Append("  top bin  midV=").Append(F3(top.mid)).Append(" CoT=").Append(F4(top.minCot)).Append('\n');
                sb.Append("  CoT(top)/CoT(low) = ").Append(F3(cotRatio))
                  .Append("   vs speed ratio = ").Append(F3(speedRatio)).Append('\n');
                if (speedRatio > 1.0001f && low.minCot > 1e-9f && top.minCot > 1e-9f)
                {
                    float p = Mathf.Log(cotRatio) / Mathf.Log(speedRatio);   // CoT ~ speed^p
                    sb.Append("  => CoT ~ cruiseSpeed^").Append(F3(p))
                      .Append("  (p>1 super-linear, p~1 linear, p<1 sub-linear; read the per-bin table for the U-shape).\n");
                }
            }
            sb.Append("======================================================\n");
            return sb.ToString();
        }

        // ---------- small helpers ----------

        static float[] Linspace(float a, float b, int n)
        {
            var r = new float[n];
            for (int i = 0; i < n; i++) r[i] = (n == 1) ? a : a + (b - a) * i / (n - 1);
            return r;
        }

        static string F(float v) => v.ToString("0.######", CultureInfo.InvariantCulture);
        static string F1(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);
        static string F2(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);
        static string F3(float v) => v.ToString("0.000", CultureInfo.InvariantCulture);
        static string F4(float v) => v.ToString("0.0000", CultureInfo.InvariantCulture);
    }
}
