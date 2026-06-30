using System.Collections.Generic;
using UnityEngine;   // ASSEMBLY-LIGHT: only Vector3, Quaternion, Mathf are referenced from UnityEngine.

namespace ProceduralWorld.Life
{
    // ============================================================================================
    // SwimEval -- a deterministic, Unity-LIGHT, pure-function swim evaluator.
    //
    //     BodyGenome  ->  SwimPerf { cruiseSpeed, costOfTransport, reactiveRatio }
    //
    // It measures what a body CAN do (top sustainable cruise speed + cost-of-transport) by:
    //   1. reconstructing the articulated geometry from the genome with PURE MATH that mirrors
    //      SwimmerBuilder.BuildPart's DFS + transform algebra + physics clamps (NO GameObjects,
    //      NO Rigidbody/HingeJoint, NO PhysX) -- see Reconstruct();
    //   2. forward-kinematicising the body from its gait genes each fixed step (Task 3);
    //   3. applying the Lighthill elongated-body-theory (EBT) trailing-edge force law (Task 2);
    //   4. integrating the COM over a warmup+measure episode (Task 3).
    //
    // HARD CONSTRAINTS (a reviewer checks these by inspection):
    //   * UnityEngine usage is limited to Vector3 / Quaternion / Mathf. There is NO GameObject,
    //     MonoBehaviour, Component, Transform, Rigidbody, HingeJoint, UnityEngine.Physics*, render
    //     type, Time.*, UnityEngine.Random, or Debug.Log anywhere in this file. (System.Math is used
    //     for the once-per-segment added-mass quadrature; it is not a UnityEngine type.)
    //   * Deterministic + pure: same BodyGenome -> bit-identical SwimPerf. Fixed dt, fixed summation
    //     order (the reconstruction DFS order), no RNG, no wall-clock, no mutable static state.
    //   * Standalone: it calls into / is called by NOTHING in the live sim. It only computes scalars.
    //
    // Physics reference: docs/superpowers/plans/2026-06-29-form-is-function-movement-design.md (v2/EBT).
    // ============================================================================================

    /// The entire output of the evaluator. All three are finite, deterministic functions of the genome.
    public struct SwimPerf
    {
        public float cruiseSpeed;       // m/s -- net COM displacement on the warmup-frozen axis / measure time
        public float costOfTransport;   // dimensionless -- mechanical work / (body mass * distance travelled)
        public float reactiveRatio;     // Gamma -- reactive streamwise impulse / (reactive + form-drag) impulse
    }

    public static class SwimEval
    {
        // ---- fixed simulation constants (no Time.*, no tunables read from the sim) ----
        public const float Dt = 1f / 120f;          // fixed integration timestep (s)
        const float RhoWater = 1000f;               // water density (kg/m^3) -- buoyancy + added mass

        // ---- geometry caps + clamps, MIRRORED from SwimmerBuilder (physics build, NOT the 28/6 measure caps) ----
        const int MaxParts = 16;                    // SwimmerBuilder.MaxParts
        const int MaxDepth = 5;                     // SwimmerBuilder.MaxDepth
        const float SurfaceThickness = 0.1f;        // SwimmerBuilder.SurfaceThickness
        const float MinX = 0.12f, MinY = 0.12f, MinZ = 0.3f;   // SwimmerBuilder.cs:106-107 clamps

        // ---- gait amplitude clamp, MIRRORED from SwimmerBuilder.cs:133 ----
        const float AmpBias = 20f, AmpMin = 32f, AmpMax = 58f;   // amp = clamp(jAmp + 20, 32, 58) degrees

        /// One reconstructed body part: a scaled unit sphere = ellipsoid, with its rest pose in body frame,
        /// its ellipsoid volume, its box inertial mass (matching live rb.mass), and its diagonal added-mass
        /// tensor (Lamb k-factors * rho * V). Pure data -- no Unity object behind it.
        public struct Segment
        {
            public Vector3 restPos;       // body-frame rest CENTER (== BuildPart wp at bodyScale=1)
            public Quaternion restRot;    // body-frame rest ORIENTATION (== BuildPart wr); local +z is the long axis
            public float a, b, c;         // semi-axes: a = sc.x/2 (half-width, lateral), b = sc.y/2, c = sc.z/2 (half-length)
            public float volume;          // ELLIPSOID displaced volume (pi/6)*sc.x*sc.y*sc.z -> buoyancy + added mass
            public float mass;            // BOX inertial mass max(0.1, sc.x*sc.y*sc.z*density) (matches live rb.mass)
            public float areaX, areaY, areaZ;   // anisotropic drag reference areas (local): X=sc.y*sc.z, Y=sc.x*sc.z, Z=sc.x*sc.y
            public float maX, maY, maZ;   // added-mass tensor diagonal (body frame): k_i * rho * V
            public int parentIndex;       // -1 for the root
            public int depth;             // graph depth (root = 0)
            public float side;            // +1 / -1 mirror side
            public float ampDeg;          // gait amplitude (deg) of THIS part's joint; 0 if it has no joint (root)
            public float phase;           // gait phase = -depth * swimWave (rad)
            public bool hasJoint;         // parentIndex >= 0 -> carries a hinge actuator (live: parentRb != null)
            public bool isTail;           // the trailing edge (posterior-most segment, largest +z reach)
        }

        // Threaded through the reconstruction DFS (mirrors SwimmerBuilder.Ctx, data-only).
        sealed class Ctx
        {
            public int parts;
            public float swimWave;
            public readonly List<Segment> segs = new List<Segment>();
        }

        // -----------------------------------------------------------------------------------------
        // GEOMETRY RECONSTRUCTION (Task 1) -- pure mirror of SwimmerBuilder.BuildPart.
        // -----------------------------------------------------------------------------------------

        /// Reconstruct the articulated body geometry from a genome. Returns the segments in DFS order
        /// (the fixed summation order) and the index of the trailing-edge segment. bodyScale is 1
        /// (matches the live ColonyAvatars build seam). NO GameObjects, NO PhysX.
        internal static List<Segment> Reconstruct(BodyGenome g, out int tailIndex)
        {
            var ctx = new Ctx { parts = 0, swimWave = g.swimWave };
            BuildPart(g.root, -1, 1f, 0, ctx, Vector3.zero, Quaternion.identity);

            // Trailing edge = the posterior-most segment (largest +z reach in body frame). Ties are broken
            // by DFS index (the later-built one wins), so it is a fully deterministic pure function of the
            // genome -- mirrors "builds[] last element along the deepest tail chain" (v2 design 1.3).
            tailIndex = 0;
            for (int i = 1; i < ctx.segs.Count; i++)
                if (ctx.segs[i].restPos.z >= ctx.segs[tailIndex].restPos.z) tailIndex = i;

            if (ctx.segs.Count > 0)
            {
                var t = ctx.segs[tailIndex];
                t.isTail = true;
                ctx.segs[tailIndex] = t;
            }
            return ctx.segs;
        }

        /// Pure DFS that mirrors SwimmerBuilder.BuildPart (SwimmerBuilder.cs:93-141) EXACTLY in recursion
        /// shape, order, caps, transform algebra and physics clamps -- but emits ONLY data.
        static void BuildPart(PartGene p, int parentIndex, float side, int depth, Ctx ctx, Vector3 worldPos, Quaternion worldRot)
        {
            if (ctx.parts >= MaxParts || depth > MaxDepth) return;   // SwimmerBuilder.cs:95
            ctx.parts++;

            // --- transform math (SwimmerBuilder.cs:98-101), bodyScale = 1 ---
            Quaternion localRot = Quaternion.Euler(p.orient.x, p.orient.y * side, p.orient.z * side);
            Vector3 localPos = new Vector3(p.attach.x * side, p.attach.y, p.attach.z);
            Quaternion wr = worldRot * localRot;
            Vector3 wp = worldPos + worldRot * localPos;

            // --- physics clamps (SwimmerBuilder.cs:106-107) ---
            float ey = (p.type == PartType.Surface) ? SurfaceThickness : Mathf.Max(MinY, p.size.y);
            float scx = Mathf.Max(MinX, p.size.x);
            float scy = ey;
            float scz = Mathf.Max(MinZ, p.size.z);

            float a = scx * 0.5f, b = scy * 0.5f, c = scz * 0.5f;
            float volEllipsoid = (Mathf.PI / 6f) * scx * scy * scz;             // (pi/6)(2a)(2b)(2c)
            float massBox = Mathf.Max(0.1f, scx * scy * scz * p.density);       // live rb.mass (SwimmerBuilder.cs:116)

            // anisotropic drag reference areas (local frame): area perpendicular to each local axis.
            float areaX = scy * scz;   // lateral (broadside on local x)
            float areaY = scx * scz;   // vertical
            float areaZ = scx * scy;   // frontal (along local +z, the long axis)

            // added-mass tensor diagonal (body frame) via Lamb k-factors of the axis ratios.
            LambK(a, b, c, out float kx, out float ky, out float kz);
            float maX = kx * RhoWater * volEllipsoid;
            float maY = ky * RhoWater * volEllipsoid;
            float maZ = kz * RhoWater * volEllipsoid;

            bool hasJoint = parentIndex >= 0;   // live: only non-root parts (parentRb != null) get an actuator
            float ampDeg = hasJoint ? Mathf.Clamp(p.jAmp + AmpBias, AmpMin, AmpMax) : 0f;
            float phase = -depth * ctx.swimWave;

            ctx.segs.Add(new Segment
            {
                restPos = wp,
                restRot = wr,
                a = a, b = b, c = c,
                volume = volEllipsoid,
                mass = massBox,
                areaX = areaX, areaY = areaY, areaZ = areaZ,
                maX = maX, maY = maY, maZ = maZ,
                parentIndex = parentIndex,
                depth = depth,
                side = side,
                ampDeg = ampDeg,
                phase = phase,
                hasJoint = hasJoint,
                isTail = false,
            });
            int myIndex = ctx.segs.Count - 1;

            // children: the live builder recurses child, then a mirrored copy with negated side (SwimmerBuilder.cs:136-139).
            foreach (var ch in p.children)
            {
                BuildPart(ch, myIndex, side, depth + 1, ctx, wp, wr);
                if (ch.mirror) BuildPart(ch, myIndex, -side, depth + 1, ctx, wp, wr);
            }
        }

        // -----------------------------------------------------------------------------------------
        // LAMB ADDED-MASS k-FACTORS -- exact ellipsoid theory by deterministic quadrature.
        // -----------------------------------------------------------------------------------------

        /// Added-mass coefficient k_i for translation along each semi-axis of an ellipsoid (a,b,c).
        /// k_i = alpha_i / (2 - alpha_i), where alpha_i = a*b*c * Integral_0^inf dλ / ((axis_i^2 + λ) * Δ(λ)),
        /// Δ = sqrt((a^2+λ)(b^2+λ)(c^2+λ)) (Lamb, Hydrodynamics §114). Sphere -> 0.5 each; slender body ->
        /// transverse ->1, axial ->~0. Computed ONCE per segment (not in the hot loop). Deterministic:
        /// fixed-step composite-Simpson quadrature in double, the substitution λ = L*t/(1-t) folding [0,inf)
        /// onto t in [0,1). The exact identity alpha+beta+gamma = 2 is enforced by normalisation, which
        /// removes the common quadrature bias and makes the sphere case bit-exact.
        internal static void LambK(float a, float b, float c, out float kx, out float ky, out float kz)
        {
            double a2 = (double)a * a, b2 = (double)b * b, c2 = (double)c * c;
            double abc = (double)a * b * c;
            double L = a2; if (b2 > L) L = b2; if (c2 > L) L = c2;   // scale = max semi-axis^2
            if (L <= 0.0) { kx = ky = kz = 0.5f; return; }          // degenerate guard -> sphere defaults

            const int N = 2048;             // even number of Simpson intervals (fixed -> deterministic)
            double sx = 0.0, sy = 0.0, sz = 0.0;
            for (int i = 0; i <= N; i++)
            {
                double t = (double)i / N;
                double om = 1.0 - t;
                double gx, gy, gz;
                if (om < 1e-9) { gx = 0.0; gy = 0.0; gz = 0.0; }    // integrand -> 0 like (1-t)^(1/2) at the tail
                else
                {
                    double lam = L * t / om;
                    double jac = L / (om * om);                      // dλ/dt
                    double fa = a2 + lam, fb = b2 + lam, fc = c2 + lam;
                    double baseTerm = jac / System.Math.Sqrt(fa * fb * fc);
                    gx = baseTerm / fa; gy = baseTerm / fb; gz = baseTerm / fc;
                }
                double w = (i == 0 || i == N) ? 1.0 : ((i % 2 == 1) ? 4.0 : 2.0);
                sx += w * gx; sy += w * gy; sz += w * gz;
            }
            double h = 1.0 / N;
            double alpha = abc * sx * h / 3.0;
            double beta = abc * sy * h / 3.0;
            double gamma = abc * sz * h / 3.0;
            double sum = alpha + beta + gamma;
            if (sum > 1e-12) { double scl = 2.0 / sum; alpha *= scl; beta *= scl; gamma *= scl; }   // enforce alpha+beta+gamma=2
            kx = (float)(alpha / (2.0 - alpha));
            ky = (float)(beta / (2.0 - beta));
            kz = (float)(gamma / (2.0 - gamma));
        }

        // -----------------------------------------------------------------------------------------
        // small helpers
        // -----------------------------------------------------------------------------------------

        /// Mass-weighted body-frame centre of mass of the reconstructed segments.
        internal static Vector3 CenterOfMass(List<Segment> segs, out float totalMass)
        {
            float m = 0f; Vector3 c = Vector3.zero;
            for (int i = 0; i < segs.Count; i++) { m += segs[i].mass; c += segs[i].mass * segs[i].restPos; }
            totalMass = m;
            return m > 1e-6f ? c / m : Vector3.zero;
        }

        // -----------------------------------------------------------------------------------------
        // TEST SEAMS (Task 1) -- pure, allocation-light entry points for the EditMode litmus.
        // -----------------------------------------------------------------------------------------

        /// Reconstruct the geometry for tests. Returns the DFS-ordered segments and the trailing-edge index.
        public static Segment[] ReconstructForTest(BodyGenome g, out int tailIndex)
        {
            var segs = Reconstruct(g, out tailIndex);
            return segs.ToArray();
        }

        /// Lamb k-factors for tests (sphere -> 0.5 each; slender -> transverse ->1, axial ->~0).
        public static void LambKForTest(float a, float b, float c, out float kx, out float ky, out float kz)
            => LambK(a, b, c, out kx, out ky, out kz);
    }
}
