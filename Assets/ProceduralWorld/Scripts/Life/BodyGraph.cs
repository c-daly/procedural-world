using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // ============================================================================================
    // Rung 3: a GRAPH-BASED DEVELOPMENTAL GENOME.
    //
    // A creature is a recursive tree of simple parts (the "body graph"). Development walks the tree
    // into a rigid compound body; mutation edits the graph structurally. The design rules:
    //   * open-world  — mutation builds on what already exists; nothing is a forbidden category.
    //   * simplest parts — segment (mass) + surface (lift). Function (fin, fang, fan) is emergent.
    //   * physics judges — there is no authored capability tree; the world decides what works.
    //
    // Ports (Intake / Sense) ride along for the ocean extension but are inert in the air lab.
    // Reuses AeroSurface / AeroForce from GliderLab.cs; leaves the flat GliderGenome untouched.
    // ============================================================================================

    public enum PartType { Segment, Surface }
    public enum PortMode { None, Intake, Sense }

    [System.Serializable]
    public class PartGene
    {
        public PartType type = PartType.Segment;
        public Vector3 size = new Vector3(0.4f, 0.3f, 0.6f); // box dims (surface forces a thin plate in y)
        public float density = 4f;
        public Vector3 attach = Vector3.zero;                // local position relative to parent pivot
        public Vector3 orient = Vector3.zero;                // euler (deg) relative to parent pivot
        public bool mirror = false;                          // build a bilateral pair of this part + subtree
        public PortMode port = PortMode.None;                // ocean extension; inert in the glider lab
        public float jFreq = 0f, jPhase = 0f, jAmp = 0f;     // hinge actuation for rung-4 swimming (inert in the rigid builders)
        public List<PartGene> children = new List<PartGene>();

        public PartGene Clone()
        {
            var p = new PartGene { type = type, size = size, density = density, attach = attach, orient = orient, mirror = mirror, port = port, jFreq = jFreq, jPhase = jPhase, jAmp = jAmp };
            foreach (var c in children) p.children.Add(c.Clone());
            return p;
        }
    }

    public struct Morpho
    {
        public float mass, area, intake, bulk, avgDensity;
        // NEW shape descriptors (dimensionless "form" ratios) -- read by Leg A (Task 11); nothing reads them yet.
        public float length;       // z-extent of the built body in body frame
        public float girth;        // vol-weighted mean cross-section sqrt(x*ey) of Segment parts
        public float fineness;     // length / max(0.15, girth), clamp [1,12]  -> streamlining
        public float propArea;     // PROPULSIVE lateral surface, walked to the 16/5 PHYSICS caps [fix C2/M5]
        public float asymmetry;    // |Sigma side*attach.x*vol| of non-mirrored parts / Sigma vol, clamp [0,1]
        public float compactness;  // 1 / (1 + spatialVar / max(length^2, 1e-3))  -- mass concentration [fix H3]
        public float swimProxy;    // scale-free cruise-speed proxy (filled post-walk; see Measure())
    }

    [System.Serializable]
    public class BodyGenome
    {
        public PartGene root = new PartGene();
        public float swimFreq = 1f;   // body-level swimming frequency (Hz) -- one coherent rhythm for the whole body
        public float swimWave = 1f;   // phase lag per body segment (rad) -- sets the traveling wave's wavelength
        public float sessility = 0f;  // P1: 0 = free-swimming (today's behavior under sessileFromGene=0), 1 = rooted; promotes SessileGate to an evolved gene
        public float tropism  = 0f;   // P1: 0 = no tilt (today's geometry under TropismAngle=0), 1 = full phototropic Surface tilt at develop time

        public BodyGenome Clone() => new BodyGenome { root = root.Clone(), swimFreq = swimFreq, swimWave = swimWave, sessility = sessility, tropism = tropism };

        static float F(System.Random r) => (float)r.NextDouble();
        static float J(System.Random r, float a) => (float)(r.NextDouble() - 0.5) * 2f * a;
        // P1: dedicated stream for INERT plant-gene jitter. Using a separate Random (not the shared `r`) keeps the
        // active swim/structure mutation stream byte-identical while sessility/tropism still drift heritably.
        static System.Random _geneRng = new System.Random(0x50A17);
        // Reset per-run so the plant-gene jitter stream is reproducible across play sessions (static state
        // otherwise persists under fast-enter-play-mode / disabled domain reload).
        public static void ResetGeneRng() => _geneRng = new System.Random(0x50A17);

        // ---- a random initial creature: a core segment + a few parts, kept small ----
        public static BodyGenome Random(System.Random r)
        {
            var g = new BodyGenome
            {
                swimFreq = 0.5f + 1.5f * F(r),   // born with a coherent wave -> random bodies actually swim, with variation
                swimWave = 0.4f + 1.6f * F(r),
                sessility = 0f,   // P1: born free-swimming; LITERAL 0 consumes NO rng draw -> founder stream byte-identical
                tropism   = 0f,   // P1: born untilted;      LITERAL 0 consumes NO rng draw -> founder stream byte-identical
                root = new PartGene
                {
                    type = PartType.Segment,
                    size = new Vector3(0.3f + 0.4f * F(r), 0.2f + 0.3f * F(r), 0.6f + 0.9f * F(r)),
                    density = 3f + 4f * F(r),
                }
            };
            int n = 1 + r.Next(3);
            for (int i = 0; i < n; i++) g.root.children.Add(RandomPart(r, 0));
            EnsureMouth(g, r);   // a founder must be able to feed
            return g;
        }

        static PartGene RandomPart(System.Random r, int depth)
        {
            bool surface = r.NextDouble() < 0.6;   // bias toward lifting surfaces early
            var p = new PartGene
            {
                type = surface ? PartType.Surface : PartType.Segment,
                size = surface
                    ? new Vector3(0.6f + 1.2f * F(r), 0.04f, 0.3f + 0.5f * F(r))
                    : new Vector3(0.2f + 0.4f * F(r), 0.15f + 0.3f * F(r), 0.3f + 0.6f * F(r)),
                density = surface ? (1.5f + 2f * F(r)) : (3f + 4f * F(r)),
                attach = new Vector3(0.2f + 0.5f * F(r), -0.1f + 0.3f * F(r), -0.6f + 1.2f * F(r)),
                orient = new Vector3(-8f + 16f * F(r), -20f + 40f * F(r), -12f + 24f * F(r)),
                mirror = r.NextDouble() < 0.7,
                jFreq = 0.4f + 1.6f * F(r), jPhase = 6.283f * F(r), jAmp = 8f + 32f * F(r),
            };
            if (depth < 2 && r.NextDouble() < 0.25) p.children.Add(RandomPart(r, depth + 1));
            return p;
        }

        // ---- mutation: parametric jitter + open-world structural edits ----
        public BodyGenome Mutate(System.Random r, float rate)
        {
            var g = Clone();
            g.swimFreq = Mathf.Clamp(g.swimFreq + J(r, rate * 1.5f), 0.2f, 2.5f);   // gait frequency + wavelength evolve...
            g.swimWave = Mathf.Clamp(g.swimWave + J(r, rate * 2f), 0f, 3.5f);        // ...so optimal joint use is discovered
            // P1: plant genes drift from the SEPARATE _geneRng so the shared `r` mutation stream is untouched
            // -> heritable + variable (selection works once sessileFromGene/TropismAngle ramp) yet byte-identical while inert.
            g.sessility = Mathf.Clamp01(g.sessility + J(_geneRng, rate * 1.5f));
            g.tropism   = Mathf.Clamp01(g.tropism   + J(_geneRng, rate * 1.5f));
            var nodes = new List<(PartGene part, PartGene parent)>();
            Collect(g.root, null, nodes);

            foreach (var (p, parent) in nodes)
            {
                float sg = 1f + J(r, rate * 2.5f);   // multiplicative size drift -> "bigger" ENLARGES the part (size is its own axis, independent of part count)
                p.size = new Vector3(
                    Mathf.Clamp(p.size.x * sg + J(r, rate * 0.3f), 0.1f, 6f),
                    Mathf.Clamp(p.size.y * sg + J(r, rate * 0.3f), 0.04f, 2.5f),
                    Mathf.Clamp(p.size.z * sg + J(r, rate * 0.3f), 0.2f, 6f));
                p.density = Mathf.Clamp(p.density + J(r, rate * 4f), 1.2f, 9f);
                if (parent != null)   // root stays at the origin of the body
                {
                    p.attach += new Vector3(J(r, rate), J(r, rate * 0.6f), J(r, rate * 1.5f));
                    p.attach = new Vector3(Mathf.Clamp(p.attach.x, 0f, 1.2f), Mathf.Clamp(p.attach.y, -0.4f, 0.5f), Mathf.Clamp(p.attach.z, -1.3f, 1.3f));
                    p.orient += new Vector3(J(r, rate * 18f), J(r, rate * 22f), J(r, rate * 22f));
                    p.orient = new Vector3(Mathf.Clamp(p.orient.x, -25f, 25f), Mathf.Clamp(p.orient.y, -45f, 45f), Mathf.Clamp(p.orient.z, -35f, 35f));
                    if (r.NextDouble() < rate * 0.5) p.mirror = !p.mirror;
                    if (r.NextDouble() < rate * 0.3) p.type = p.type == PartType.Segment ? PartType.Surface : PartType.Segment;
                    if (r.NextDouble() < rate * 0.4) p.port = (p.port == PortMode.Intake) ? PortMode.None : PortMode.Intake;   // grow / lose a mouth (Intake port)
                    p.jFreq = Mathf.Clamp(p.jFreq + J(r, rate * 1.5f), 0f, 3f);
                    p.jPhase = Mathf.Repeat(p.jPhase + J(r, rate * 3f), 6.283f);
                    p.jAmp = Mathf.Clamp(p.jAmp + J(r, rate * 15f), 0f, 55f);
                }
            }

            int count = nodes.Count;
            // grow: add a fresh part somewhere
            if (r.NextDouble() < 0.30 && count < 24)
                nodes[r.Next(nodes.Count)].part.children.Add(RandomPart(r, 0));
            // duplicate-and-diverge: copy an existing subtree, attach it, nudge it
            if (r.NextDouble() < 0.22 && count < 22)
            {
                var copy = nodes[r.Next(nodes.Count)].part.Clone();
                copy.attach += new Vector3(J(r, 0.2f), J(r, 0.1f), J(r, 0.3f));
                copy.size = new Vector3(copy.size.x * (0.8f + 0.4f * F(r)), copy.size.y, copy.size.z * (0.8f + 0.4f * F(r)));
                nodes[r.Next(nodes.Count)].part.children.Add(copy);
            }
            // prune: remove a non-root part (with its subtree)
            if (r.NextDouble() < 0.15 && count > 2)
            {
                var (victim, parent) = nodes[1 + r.Next(nodes.Count - 1)];
                if (parent != null) parent.children.Remove(victim);
            }
            EnsureMouth(g, r);   // mutation must never leave a body unable to feed
            return g;
        }

        // needsMouth defaults TRUE so every existing caller (animals) is byte-identical. A P1 phototroph
        // (sessility high / carnivory==0) will pass false to skip the forced Intake -- the ONE neutrality seam.
        static void EnsureMouth(BodyGenome g, System.Random r, bool needsMouth = true)
        {
            if (!needsMouth) return;                                                // phototroph: no forced mouth
            var nodes = new List<(PartGene part, PartGene parent)>();
            Collect(g.root, null, nodes);
            foreach (var (p, _) in nodes) if (p.port == PortMode.Intake) return;   // already has a mouth
            nodes[r.Next(nodes.Count)].part.port = PortMode.Intake;                // otherwise give the body one
        }

        static void Collect(PartGene p, PartGene parent, List<(PartGene, PartGene)> outList)
        {
            outList.Add((p, parent));
            foreach (var c in p.children) Collect(c, p, outList);
        }

        public int PartCount()
        {
            var nodes = new List<(PartGene, PartGene)>();
            Collect(root, null, nodes);
            return nodes.Count;
        }

        // dragFromAsym: how strongly side-to-side imbalance penalizes the drag term in swimProxy. ~1f.
        const float dragFromAsym = 1f;
        // finK/muscleK: thrust-mix dials. finK keeps propArea first-class (fin stride = main driver).
        // muscleK adds a muscle-power term ∝ mass (∝L³) so bigger bodies outpace drag (∝L²) → v∝√L.
        // mass values are typically ~2.5–4; muscleK=0.6 makes muscle comparable to propArea ~1.5–2.4 for
        // average bodies and dominant for large ones. swimGain (OceanColony.Add) sets overall magnitude.
        const float finK    = 1f;
        const float muscleK = 0.6f;

        // Task 18a (byte-neutral behind fineUcurveGain): fineness -> streamline response, SHARED by BOTH this
        // Measure() (swimProxy) and OceanColony.StreamlineOf (agility). At gain 0 it reproduces today's MONOTONE
        // Lerp(0.7,1.3) over fineness [1.5,8] EXACTLY. Ramped to 1 it becomes a drag U-curve PEAKED at finenessOpt
        // ~= 4.5 (the classic minimum-drag fineness ratio): streamline falls off for BOTH too-slender (skin-friction
        // dominated) and too-stubby (form-drag dominated) bodies. BodyGraph is Unity-light with no OceanColony access,
        // so the knob is a const here and both duplicate Lerps route through this one helper.
        internal const float fineUcurveGain = 0f;
        const float finenessOpt = 4.5f;
        internal static float StreamlineFineness(float fineness, float gain)
        {
            float monotone = Mathf.Lerp(0.7f, 1.3f, Mathf.InverseLerp(1.5f, 8f, fineness));
            float d = (fineness - finenessOpt) / finenessOpt;
            float uCurve = Mathf.Max(0.5f, 1.3f - 0.6f * d * d);
            return Mathf.Lerp(monotone, uCurve, gain);
        }

        // Single-pass measurement: one recursive DFS accumulating all five aggregates PLUS the new shape
        // descriptors. The five base aggregates are accumulated EXACTLY as before (byte-identical lines);
        // the descriptors are ADDED on top in the same walk. propArea + the propulsive depth span are walked
        // in a SECOND pass to the 16/5 PHYSICS caps (fix C2/M5: a part the physics never builds = zero thrust),
        // reproducing SwimmerBuilder.BuildPart's transform + mirror double-count + early-out. swimProxy is a
        // SCALE-FREE genome function (post-walk): the swimBias/swimGain/locoFloor/locoCeil scaling lives in
        // OceanColony.Add() (Task 11), NOT here -- so Measure() carries no OceanColony tuning dials and there
        // is no double-application.
        public Morpho Measure()
        {
            int parts = 0;
            float massAccum = 0f, areaAccum = 0f, intakeAccum = 0f, bulkAccum = 0f;
            float vd = 0f, v = 0f;
            // ---- descriptor accumulators (data caps, walked alongside the base aggregates) ----
            float girthVol = 0f, girthW = 0f;          // vol-weighted mean cross-section over Segment parts
            float asymNum = 0f, asymDen = 0f;          // |Sigma side*attach.x*vol| / Sigma vol over non-mirrored parts
            float pwX = 0f, pwY = 0f, pwZ = 0f;        // Sigma vol*p (vol-weighted position, body frame)
            float p2 = 0f, pTot = 0f;                  // Sigma vol*|p|^2 and Sigma vol (running 2nd moment, no 2nd traversal)
            float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
            MeasureWalk(root, 0, 1f, Vector3.zero, Quaternion.identity, ref parts,
                ref massAccum, ref areaAccum, ref intakeAccum, ref bulkAccum, ref vd, ref v,
                ref girthVol, ref girthW, ref asymNum, ref asymDen,
                ref pwX, ref pwY, ref pwZ, ref p2, ref pTot, ref minZ, ref maxZ);

            float length = (maxZ > minZ) ? (maxZ - minZ) : 0f;
            float girth  = girthW > 1e-5f ? girthVol / girthW : 0f;
            float asymmetry = asymDen > 1e-5f ? Mathf.Clamp01(Mathf.Abs(asymNum) / asymDen) : 0f;
            // compactness from the running 2nd moment: spatialVar = E[|p|^2] - |E[p]|^2 (vol-weighted), no second walk.
            float compactness = 1f;
            if (pTot > 1e-5f)
            {
                Vector3 mean = new Vector3(pwX, pwY, pwZ) / pTot;
                float spatialVar = Mathf.Max(0f, p2 / pTot - mean.sqrMagnitude);
                compactness = 1f / (1f + spatialVar / Mathf.Max(length * length, 1e-3f));
            }
            float fineness = Mathf.Clamp(length / Mathf.Max(0.15f, girth), 1f, 12f);

            // ---- propArea + propulsive depth span: SECOND pass to the 16/5 PHYSICS caps (fix C2/M5) ----
            int pparts = 0;
            float propArea = 0f;
            int propMinDepth = int.MaxValue, propMaxDepth = int.MinValue;
            PropWalk(root, 0, ref pparts, ref propArea, ref propMinDepth, ref propMaxDepth);

            // ---- swimProxy: scale-free gait-honest closed form (body-level genes only; NO jAmp/jFreq/jPhase) ----
            float phaseSpan = (propMaxDepth >= propMinDepth)
                ? swimWave * (propMaxDepth - propMinDepth) : 0f;
            float waveCoherence = Mathf.Clamp01(1f - Mathf.Abs(phaseSpan - Mathf.PI) / Mathf.PI);
            float mass    = Mathf.Max(0.2f, massAccum);   // floored mass (∝L³) — same value as Morpho.mass
            float thrust = (finK * propArea + muscleK * mass) * swimFreq * waveCoherence;
            float drag   = girth * girth * (1f + dragFromAsym * asymmetry);
            float hydro  = Mathf.Sqrt(thrust / (drag + 1e-3f));
            float streamline = StreamlineFineness(fineness, fineUcurveGain);   // Task 18a: gain 0 == the monotone Lerp (byte-identical)
            float swimProxy = streamline * hydro;

            return new Morpho
            {
                mass      = Mathf.Max(0.2f, massAccum),
                area      = areaAccum,
                intake    = intakeAccum,
                bulk      = bulkAccum,
                avgDensity = v > 1e-4f ? vd / v : 4f,
                length    = length,
                girth     = girth,
                fineness  = fineness,
                propArea  = propArea,
                asymmetry = asymmetry,
                compactness = compactness,
                swimProxy = swimProxy,
            };
        }

        static void MeasureWalk(PartGene p, int depth, float side, Vector3 worldPos, Quaternion worldRot, ref int parts,
            ref float massAccum, ref float areaAccum, ref float intakeAccum, ref float bulkAccum,
            ref float vd, ref float v,
            ref float girthVol, ref float girthW, ref float asymNum, ref float asymDen,
            ref float pwX, ref float pwY, ref float pwZ, ref float p2, ref float pTot,
            ref float minZ, ref float maxZ)
        {
            if (parts >= 28 || depth > 6) return;
            parts++;

            bool isSurface = p.type == PartType.Surface;
            float ey  = isSurface ? 0.04f : Mathf.Max(0.08f, p.size.y);
            float sx  = Mathf.Max(0.08f, p.size.x);
            float sz  = Mathf.Max(0.2f,  p.size.z);

            // mass term (same as MassWalk L181-182: sx * ey * sz * 4)
            massAccum += sx * ey * sz * 4f;

            // area term (same as AreaWalk L203: Surface ? x*z : 0)
            if (isSurface) areaAccum += Mathf.Max(0.2f, p.size.x) * Mathf.Max(0.2f, p.size.z);

            // intake term (same as IntakeWalk L222: Intake port ? x*z : 0)
            if (p.port == PortMode.Intake)
                intakeAccum += Mathf.Max(0.1f, p.size.x) * Mathf.Max(0.1f, p.size.z);

            // bulk term (same as BulkWalk L238: Segment ? x*y*z*density : 0)
            if (!isSurface)
                bulkAccum += Mathf.Max(0.08f, p.size.x) * Mathf.Max(0.08f, p.size.y) * Mathf.Max(0.2f, p.size.z) * p.density;

            // density accumulators (same as DensityWalk L255-257: vol = sx*ey*sz)
            float vol = sx * ey * sz;
            vd += vol * p.density;
            v  += vol;

            // ---- NEW descriptor terms (added on top; the five base lines above are unchanged) ----
            // body-frame position of this part (reproduces SwimmerBuilder transform math, bodyScale = 1).
            Quaternion localRot = Quaternion.Euler(p.orient.x, p.orient.y * side, p.orient.z * side);
            Vector3 localPos = new Vector3(p.attach.x * side, p.attach.y, p.attach.z);
            Quaternion wr = worldRot * localRot;
            Vector3 wp = worldPos + worldRot * localPos;

            // girth: vol-weighted mean cross-section sqrt(x*ey) over Segment parts (frontal area drag acts on).
            if (!isSurface) { girthVol += Mathf.Sqrt(sx * ey) * vol; girthW += vol; }
            // asymmetry: side-signed lateral lever of NON-mirrored parts (a mirrored pair self-cancels).
            if (!p.mirror) asymNum += side * p.attach.x * vol;
            asymDen += vol;
            // length (z-extent) + running 2nd moment for compactness.
            if (wp.z < minZ) minZ = wp.z;
            if (wp.z > maxZ) maxZ = wp.z;
            pwX += vol * wp.x; pwY += vol * wp.y; pwZ += vol * wp.z;
            p2  += vol * wp.sqrMagnitude; pTot += vol;

            foreach (var c in p.children)
            {
                MeasureWalk(c, depth + 1, side, wp, wr, ref parts, ref massAccum, ref areaAccum, ref intakeAccum, ref bulkAccum, ref vd, ref v,
                    ref girthVol, ref girthW, ref asymNum, ref asymDen, ref pwX, ref pwY, ref pwZ, ref p2, ref pTot, ref minZ, ref maxZ);
                if (c.mirror)
                    MeasureWalk(c, depth + 1, -side, wp, wr, ref parts, ref massAccum, ref areaAccum, ref intakeAccum, ref bulkAccum, ref vd, ref v,
                        ref girthVol, ref girthW, ref asymNum, ref asymDen, ref pwX, ref pwY, ref pwZ, ref p2, ref pTot, ref minZ, ref maxZ);
            }
        }

        // propArea + propulsive depth span, walked to the 16/5 PHYSICS caps reproducing SwimmerBuilder.BuildPart's
        // budget-consumption control flow EXACTLY (parts>=16 || depth>5 early-out, mirror double-count each
        // consuming one slot). Only Surface parts the physics actually builds contribute thrust (fix C2/M5).
        static void PropWalk(PartGene p, int depth, ref int pparts, ref float propArea, ref int propMinDepth, ref int propMaxDepth)
        {
            if (pparts >= 16 || depth > 5) return;   // SwimmerBuilder MaxParts=16, MaxDepth=5
            pparts++;

            if (p.type == PartType.Surface)
            {
                // lateral plate area levered by tail-ward placement (matches where phase = -depth*swimWave makes thrust).
                propArea += (p.size.x * p.size.z) * (0.3f + Mathf.Abs(p.attach.z));
                if (depth < propMinDepth) propMinDepth = depth;
                if (depth > propMaxDepth) propMaxDepth = depth;
            }

            foreach (var c in p.children)
            {
                PropWalk(c, depth + 1, ref pparts, ref propArea, ref propMinDepth, ref propMaxDepth);
                if (c.mirror) PropWalk(c, depth + 1, ref pparts, ref propArea, ref propMinDepth, ref propMaxDepth);
            }
        }

        // Mass without building any GameObjects -- mirrors CreatureBuilder.BuildSubtree exactly.
        // (wrapper; the walk lives in Measure())
        public float EstimateMass()   => Measure().mass;

        // Total feeding/photosynthetic SURFACE -- the area of the flat plates. (wrapper)
        public float SurfaceArea()    => Measure().area;

        // Total mouth gape -- only Intake-port parts feed. (wrapper)
        public float IntakeCapacity() => Measure().intake;

        // Solid armored bulk -- Segment parts weighted by density. (wrapper)
        public float Bulk()           => Measure().bulk;

        // Volume-weighted average density. (wrapper)
        public float AvgDensity()     => Measure().avgDensity;
    }

    // ---- DEVELOPMENT: genome -> rigid compound body + aero surfaces -----------------------------
    // Each part is a pivot (unscaled, carries position/rotation; children attach here) with a scaled
    // cube child (the visual + collider). Keeping scale off the pivots means nesting never distorts
    // child parts. One Rigidbody on the root aggregates every cube collider into a single rigid body.
    public static class CreatureBuilder
    {
        const float SurfaceThickness = 0.04f;
        const int MaxParts = 28;
        const int MaxDepth = 6;
        public static float TropismAngle = 0f;   // P1: degrees of phototropic Surface tilt at full tropism; 0 = identity geometry (byte-neutral); P7 ramps it

        class Ctx { public Transform root; public List<AeroSurface> surfaces; public int parts; public BodyGenome g; }   // P1: g threaded for tropism tilt

        public static GameObject Develop(BodyGenome g, out List<AeroSurface> surfaces) => Develop(g, out surfaces, out _);

        public static GameObject Develop(BodyGenome g, out List<AeroSurface> surfaces, out int builtParts)
        {
            surfaces = new List<AeroSurface>();
            var root = new GameObject("Creature");
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var rb = root.AddComponent<Rigidbody>();
            rb.useGravity = true;
            rb.angularDamping = 2.5f;

            var ctx = new Ctx { root = root.transform, surfaces = surfaces, parts = 0, g = g };
            float mass = BuildSubtree(g.root, root.transform, 1f, 0, ctx);
            rb.mass = Mathf.Max(0.2f, mass);
            builtParts = ctx.parts;
            return root;
        }

        static float BuildSubtree(PartGene p, Transform parentPivot, float side, int depth, Ctx ctx)
        {
            if (ctx.parts >= MaxParts || depth > MaxDepth) return 0f;
            ctx.parts++;

            var pivot = new GameObject(p.type.ToString());
            pivot.transform.SetParent(parentPivot, false);
            pivot.transform.localPosition = new Vector3(p.attach.x * side, p.attach.y, p.attach.z);
            pivot.transform.localRotation = Quaternion.Euler(p.orient.x, p.orient.y * side, p.orient.z * side);
            // P1: phototropic tilt of lifting Surfaces. TropismAngle=0 short-circuits (&&) so ctx.g.tropism is never
            // read and localRotation is untouched -> identity geometry (byte-neutral). P7 ramps TropismAngle.
            if (p.type == PartType.Surface && TropismAngle > 0f)
                pivot.transform.localRotation = Quaternion.AngleAxis(ctx.g.tropism * TropismAngle, Vector3.right) * pivot.transform.localRotation;

            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.transform.SetParent(pivot.transform, false);
            float ey = (p.type == PartType.Surface) ? SurfaceThickness : Mathf.Max(0.08f, p.size.y);
            cube.transform.localScale = new Vector3(Mathf.Max(0.08f, p.size.x), ey, Mathf.Max(0.2f, p.size.z));
            Paint(cube, p.type == PartType.Surface ? new Color(0.72f, 0.74f, 0.82f) : new Color(0.55f, 0.4f, 0.3f));

            Vector3 sc = cube.transform.localScale;
            float m = sc.x * sc.y * sc.z * p.density;

            if (p.type == PartType.Surface)
            {
                Vector3 lp = ctx.root.InverseTransformPoint(cube.transform.position);
                Vector3 ln = ctx.root.InverseTransformDirection(cube.transform.up).normalized;
                ctx.surfaces.Add(new AeroSurface { localPos = lp, localNormal = ln, area = Mathf.Max(0.2f, p.size.x) * Mathf.Max(0.2f, p.size.z) });
            }

            foreach (var c in p.children)
            {
                m += BuildSubtree(c, pivot.transform, side, depth + 1, ctx);
                if (c.mirror) m += BuildSubtree(c, pivot.transform, -side, depth + 1, ctx);
            }
            return m;
        }

        static readonly Dictionary<Color, Material> _mat = new Dictionary<Color, Material>();
        static void Paint(GameObject go, Color c)
        {
            if (!_mat.TryGetValue(c, out var m))
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = c };
                _mat[c] = m;
            }
            go.GetComponent<Renderer>().sharedMaterial = m;
        }
    }
}
