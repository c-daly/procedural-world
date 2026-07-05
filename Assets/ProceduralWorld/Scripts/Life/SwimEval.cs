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
        public float costOfTransport;   // J/(sim-mass·m) -- mechanical work / (body mass * distance travelled). NOT
                                        // dimensionless and NOT plain J/(kg·m): mBody uses the ABSTRACT density gene,
                                        // so this is ≈250× the SI J/(kg·m). The 250× inflation cancels ONLY inside the
                                        // COT·mBody product (= real SI MechWork Joules); pair it with SwimEval.BodyMass,
                                        // never with c.mass (which carries a different, fixed density). See SimUnits.
        public float reactiveRatio;     // Gamma -- reactive streamwise impulse / (reactive + form-drag) impulse
    }

    /// Diagnostic companion to SwimPerf (litmus / instrumentation only): the raw measured-window energy and
    /// impulse accumulators behind the eval, exposed so a test (or a future [LOCO] readout) can form the
    /// implied Froude efficiency and the SI cost-of-transport WITHOUT re-deriving the integrator. All fields
    /// are finite, deterministic functions of the genome. Never read by the live sim.
    public struct SwimDiag
    {
        public float cruiseSpeed;       // m/s          -- identical to SwimPerf.cruiseSpeed
        public float costOfTransport;   // J/(sim-mass·m) -- identical to SwimPerf.costOfTransport (see SwimPerf)
        public float mechWork;          // J (SI)       -- (pWake + AXIAL wDrag) integrated over the measure window
        public float dragImpulse;       // N·s          -- |forward (axial) drag| integrated over the measure window
        public float measureTime;       // s            -- the measure-window duration
    }

    public static class SwimEval
    {
        // ---- fixed simulation constants (no Time.*, no tunables read from the sim) ----
        public const float Dt = 1f / 120f;          // fixed integration timestep (s)
        const float RhoWater = 1000f;               // water density (kg/m^3) -- buoyancy + added mass
        // Structural-mass unit fix (2026-07-02): Reconstruct builds segment mass from the abstract DENSITY GENE
        // (neutral 4), but the added-mass tensor + all forces use SI RhoWater=1000, so structural inertia entered the
        // EoM ~250x too light (added-mass-dominated -> the body integrated too light in transients). The gene scale is
        // linear (gene_density * KgPerSimMass = real kg/m^3), so real SI mass = gene-mass * KgPerSimMass, a UNIVERSAL
        // factor. Applied ONLY at the inertia terms (m00/m11/m22, iYaw structural), NOT at comBF (a mass RATIO -> the
        // scale cancels) or COT (keeps sim-mass so density cancels in COT*mBody). LOCAL const so SwimEval stays
        // standalone (header HARD CONSTRAINT); RhoNeutral mirrors the BodyGraph density-gene neutral / SimUnits.
        const float RhoNeutral = 4f;
        const float KgPerSimMass = RhoWater / RhoNeutral;   // = 250 (matches SimUnits.KgPerSimMass)

        // ---- geometry caps + clamps, MIRRORED from SwimmerBuilder (physics build, NOT the 28/6 measure caps) ----
        const int MaxParts = 16;                    // SwimmerBuilder.MaxParts
        const int MaxDepth = 5;                     // SwimmerBuilder.MaxDepth
        const float SurfaceThickness = 0.1f;        // SwimmerBuilder.SurfaceThickness
        const float MinX = 0.12f, MinY = 0.12f, MinZ = 0.3f;   // SwimmerBuilder.cs:106-107 clamps

        // ---- gait amplitude cap, MIRRORED from SwimmerBuilder.cs:133 ----
        const float AmpMax = 58f;   // physical joint-flex cap (deg). Amplitude FLOOR REMOVED 2026-07-02 (was
                                    // clamp(jAmp+20, 32, 58)): the +20 bias + 32deg floor forced every body to thrash
                                    // regardless of genes, blocking efficient-gait evolution. jAmp now maps DIRECTLY to
                                    // ampDeg so amplitude + head->tail taper can evolve under the loco cost (form-is-function).

        // Task 18d (byte-neutral behind ellipMassGain): segment INERTIAL mass model. At gain 0 -> the box mass
        // (scx*scy*scz*density, == live rb.mass) EXACTLY. Ramped to 1, scale by pi/6 so the SAME segment is an
        // ELLIPSOID for BOTH inertia and hydrodynamics (volEllipsoid already uses pi/6), removing the pi/6~=0.5236
        // box-vs-ellipsoid mismatch. SwimEval is a standalone file, so the knob is an internal const here.
        internal const float ellipMassGain = 0f;
        internal static float SegmentMass(float boxMass, float gain) => boxMass * Mathf.Lerp(1f, Mathf.PI / 6f, gain);

        /// One reconstructed body part: a scaled unit sphere = ellipsoid, with its rest pose in body frame,
        /// its ellipsoid volume, its box inertial mass (matching live rb.mass), and its diagonal added-mass
        /// tensor (Lamb k-factors * rho * V). Pure data -- no Unity object behind it.
        public struct Segment
        {
            public Vector3 restPos;       // body-frame rest CENTER (== BuildPart wp at bodyScale=1)
            public Quaternion restRot;    // body-frame rest ORIENTATION (== BuildPart wr); local +z is the long axis
            public Vector3 localPos;      // attach offset relative to the parent (BuildPart localPos)
            public Quaternion localRot;   // rest local rotation relative to the parent (BuildPart localRot)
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
            public PartGene gene;         // the source part gene (render/skin metadata: size, type); no float coupling
        }

        // Threaded through the reconstruction DFS (mirrors SwimmerBuilder.Ctx, data-only).
        sealed class Ctx
        {
            public int parts;
            public float swimWave;
            public bool withAddedMass;   // when false, LambK is skipped and maX/maY/maZ stay 0 (BodyMass path)
            public readonly List<Segment> segs = new List<Segment>();
        }

        // -----------------------------------------------------------------------------------------
        // GEOMETRY RECONSTRUCTION (Task 1) -- pure mirror of SwimmerBuilder.BuildPart.
        // -----------------------------------------------------------------------------------------

        /// Reconstruct the articulated body geometry from a genome. Returns the segments in DFS order
        /// (the fixed summation order) and the index of the trailing-edge segment. bodyScale is 1
        /// (matches the live ColonyAvatars build seam). NO GameObjects, NO PhysX.
        internal static List<Segment> Reconstruct(BodyGenome g, out int tailIndex, bool withAddedMass = true)
        {
            var ctx = new Ctx { parts = 0, swimWave = g.swimWave, withAddedMass = withAddedMass };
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
            float massBox = SegmentMass(Mathf.Max(0.1f, scx * scy * scz * p.density), ellipMassGain);   // live rb.mass (SwimmerBuilder.cs:116); Task 18d: ellipMassGain=0 -> box mass (byte-identical)

            // anisotropic drag reference areas (local frame): area perpendicular to each local axis.
            float areaX = scy * scz;   // lateral (broadside on local x)
            float areaY = scx * scz;   // vertical
            float areaZ = scx * scy;   // frontal (along local +z, the long axis)

            // added-mass tensor diagonal (body frame) via Lamb k-factors of the axis ratios.
            // Skip on the BodyMass path (withAddedMass=false): maX/maY/maZ left at 0 (struct default).
            // CenterOfMass/BodyMass only read segment.mass and .restPos, so the zeroed tensor is never used.
            float maX = 0f, maY = 0f, maZ = 0f;
            if (ctx.withAddedMass)
            {
                LambK(a, b, c, out float kx, out float ky, out float kz);
                maY = ky * RhoWater * volEllipsoid;
                maZ = kz * RhoWater * volEllipsoid;
                if (p.type == PartType.Surface)
                {
                    // Restore the fin's TRUE span into the LATERAL (broadside) added mass ONLY. The reconstruction
                    // collapses a fin's height to SurfaceThickness (mass + frontal drag stay thin, correctly), which
                    // wrongly zeroes its lateral added mass -- the reactive/self-start thrust. span drives maX; maY,
                    // maZ, mass and areaZ keep the thin plate. (Garrick's added-mass half for the fin.)
                    float spanY = Mathf.Max(MinY, p.size.y);
                    LambK(a, spanY * 0.5f, c, out float kxSpan, out _, out _);
                    maX = kxSpan * RhoWater * (Mathf.PI / 6f) * scx * spanY * scz;
                }
                else
                {
                    maX = kx * RhoWater * volEllipsoid;   // Segment: bit-identical to the original single-LambK path
                }
            }

            bool hasJoint = parentIndex >= 0;   // live: only non-root parts (parentRb != null) get an actuator
            float ampDeg = hasJoint ? Mathf.Clamp(p.jAmp, 0f, AmpMax) : 0f;   // jAmp -> deg DIRECTLY (no +20 bias, no 32deg floor): a genome can now express a gentle efficient cruise (low jAmp) OR a thrash (high jAmp)
            float phase = -depth * ctx.swimWave;

            ctx.segs.Add(new Segment
            {
                restPos = wp,
                restRot = wr,
                localPos = localPos,
                localRot = localRot,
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
                gene = p,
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
        // EBT FORCE LAW (Task 2) -- Lighthill elongated-body theory, trailing-edge boundary term.
        // -----------------------------------------------------------------------------------------
        //
        // All thrust is a SINGLE boundary term: the lateral fluid-momentum flux shed at the trailing
        // edge. It is NOT a body-interior volume integral (which would telescope to ~0 for a steady
        // traveling wave). At the tail, with forward speed U along the heading, lateral tail velocity
        // V_t (= dh/dt), and tail-backbone slope s (= dh/dx), the crossflow shed into the wake is
        //
        //     W_t = V_t + U * s            (= dh/dt + U dh/dx)
        //
        // and the standard EBT bookkeeping (Lighthill 1960/1971) gives, per unit trailing length m_t:
        //
        //     T_react = m_t * ( V_t*W_t - 0.5*W_t^2 )          (reactive thrust)
        //     P_in    = m_t * U * ( V_t*W_t )                   (rate body works on the fluid)
        //     P_wake  = 0.5 * m_t * U * W_t^2                   (irrecoverable shed wake KE)
        //
        // The thrust term ALGEBRAICALLY reduces (substitute W_t = V_t + U s, expand) to the classic
        // Lighthill form, which is what ReactiveThrust evaluates:
        //
        //     T_react = 0.5 * m_t * ( V_t^2 - U^2 * s^2 )
        //
        // Consequences that EMERGE (no penalty terms anywhere):
        //   * Traveling wave h = a sin(kx - wt): <T_react> = 1/4 m_t a^2 k^2 (c^2 - U^2) > 0 for U<c,
        //     -> 0 as U->c (the famous EBT result; verified in the litmus).
        //   * No lateral motion (V_t=0) on a straight tail (s=0) -> T_react = 0 (rigid body, L1).
        //   * A standing/incoherent gait nets ~0 thrust at its operating speed (V_t^2 = U^2 s^2) yet
        //     still sheds wake KE (W_t != 0) -> cost-of-transport -> infinity (L2). A tail-wag IS
        //     propulsive (sculling); coherence shows up as EFFICIENCY (lower wake for equal thrust),
        //     not as a thrust penalty.
        //   * Energy closes EXACTLY, instantaneously: P_in == T_react*U + P_wake.

        /// Crossflow shed at the trailing edge: W_t = V_t + U*s = dh/dt + U dh/dx.
        public static float Crossflow(float Vt, float U, float s) => Vt + U * s;

        /// Reactive (thrust) boundary term, Lighthill reduced form: T_react = 0.5 m_t (V_t^2 - U^2 s^2).
        /// (Identically equal to the raw flux form m_t (V_t*W_t - 0.5 W_t^2); see ReactiveThrustFlux.)
        public static float ReactiveThrust(float mt, float Vt, float U, float s)
            => 0.5f * mt * (Vt * Vt - U * U * s * s);

        /// The same reactive thrust written as the raw shed-momentum flux m_t (V_t*W_t - 0.5 W_t^2).
        /// Provided so a test can confirm the two forms agree (the algebraic reduction holds numerically).
        public static float ReactiveThrustFlux(float mt, float Vt, float U, float s)
        {
            float Wt = Crossflow(Vt, U, s);
            return mt * (Vt * Wt - 0.5f * Wt * Wt);
        }

        /// Irrecoverable wake kinetic energy shed per unit time: P_wake = 0.5 m_t U W_t^2 (>= 0 for U>=0).
        public static float WakePower(float mt, float U, float Wt) => 0.5f * mt * U * Wt * Wt;

        /// Rate the body does work on the fluid: P_in = m_t U V_t W_t. Closes energy: P_in = T_react U + P_wake.
        public static float InputPower(float mt, float U, float Vt, float Wt) => mt * U * Vt * Wt;

        /// Transverse (lateral) added mass PER UNIT LENGTH at the tail: m_t = m_a_lateral / (2c).
        /// The lateral crossflow acts along the tail's local x (width); 2c is the tail length (local +z).
        internal static float TailMassPerLength(in Segment tail)
            => tail.maX / Mathf.Max(2f * tail.c, 1e-4f);

        // --- Circulatory (finite-wing foil) thrust: Garrick's OTHER half, for a caudal FIN (Surface tail) ---
        // The reactive term above is the added-mass half (m_t). A thin, high-aspect-ratio caudal fin ALSO
        // carries bound-circulation (Kutta-Joukowski) lift, which the elongated-body reactive term omits. This
        // supplies that second, physically-distinct half (additive, not a double-count). Lift uses the FORWARD
        // throughflow U as the KJ freestream (so lift -> 0 at rest); the finite-wing slope aL and induced drag
        // CDi = CL^2/(pi*e*AR) make ASPECT RATIO the efficiency lever; the fin is FEATHERED by the tail slope s
        // so it holds a near-optimal angle of attack across the stroke. Pure + deterministic + allocation-free.
        internal const float FinProfileCd = 0.02f;   // thin-foil profile/skin-friction drag coefficient
        internal const float FinSpanEff   = 0.9f;    // Oswald span efficiency (~0.9 for near-elliptical loading)
        internal const float FinStallAoA  = 0.35f;   // ~20 deg attached-flow AoA limit (dynamic-stall bound)

        /// Circulatory foil thrust [N] + its induced/profile wake loss pWake [W]. aL = finite-wing lift slope
        /// (1/rad), AR = span/chord, S = planform area [m^2]; U = forward speed, Vt = lateral heave speed,
        /// s = tail slope (feathering pitch = dh/dx). Energy closes EXACTLY: P_in = T*U + pWake (see companion).
        public static float CirculatoryLiftThrust(float aL, float AR, float S, float U, float Vt, float s, out float pWake)
        {
            pWake = 0f;
            float Ucl = Mathf.Max(0f, U);                        // no circulatory lift travelling backward
            float Q2 = Ucl * Ucl + Vt * Vt;
            if (Q2 < 1e-8f) return 0f;                           // truly still -> no throughflow -> no lift
            float Q = Mathf.Sqrt(Q2);
            float pitch = Mathf.Asin(Mathf.Clamp(s, -1f, 1f));   // fin geometric pitch from the backbone slope
            float alpha = Mathf.Clamp(Mathf.Atan2(Vt, Ucl) - pitch, -FinStallAoA, FinStallAoA);   // feathered AoA
            float CL  = aL * alpha;
            float q   = 0.5f * RhoWater * Ucl * Ucl * S;         // KJ dynamic pressure on the FORWARD throughflow
            float L   = q * CL;
            float CDi = FinProfileCd + (CL * CL) / (Mathf.PI * FinSpanEff * Mathf.Max(AR, 1e-4f));
            float D   = q * CDi;
            float sinB = Vt / Q, cosB = Ucl / Q;
            pWake = D * Q;                                       // shed downwash + profile loss (>= 0)
            return L * sinB - D * cosB;                          // forward: lift tilt minus induced-drag retardation
        }

        /// Energy/test companion: the muscle input power for the same inputs. Identically P_in = T*U + pWake
        /// (lift does zero net work; the muscle heaves against the lateral fluid reaction F_lat).
        public static float CirculatoryInputPower(float aL, float AR, float S, float U, float Vt, float s)
        {
            float Ucl = Mathf.Max(0f, U);
            float Q2 = Ucl * Ucl + Vt * Vt;
            if (Q2 < 1e-8f) return 0f;
            float Q = Mathf.Sqrt(Q2);
            float pitch = Mathf.Asin(Mathf.Clamp(s, -1f, 1f));
            float alpha = Mathf.Clamp(Mathf.Atan2(Vt, Ucl) - pitch, -FinStallAoA, FinStallAoA);
            float CL = aL * alpha;
            float q  = 0.5f * RhoWater * Ucl * Ucl * S;
            float L  = q * CL, D = q * (FinProfileCd + (CL * CL) / (Mathf.PI * FinSpanEff * Mathf.Max(AR, 1e-4f)));
            float sinB = Vt / Q, cosB = Ucl / Q;
            float Fn = L * cosB + D * sinB;                      // lateral fluid reaction the muscle heaves against
            return Fn * Vt;                                      // == T*U + pWake  (exact energy closure)
        }

        // -----------------------------------------------------------------------------------------
        // INTEGRATOR + EPISODE + EVALUATE (Task 3)
        // -----------------------------------------------------------------------------------------
        //
        // The body is driven KINEMATICALLY by its gait (no PhysX, no spring solver, no contacts):
        //   theta_j(t) = ampDeg_j * sin(2*pi*swimFreq*t + phase_j)        (degrees, about local up)
        // Only the COM translation is integrated. The reactive force is a momentum exchange with
        // entrained fluid, so the added mass is folded into an effective mass matrix M_eff on the LHS
        // (semi-implicit) -- this keeps the symplectic step stable when m_a >~ M_body, and is what the
        // momentum-conservation guard test (Cd=0, non-undulating coast) validates.
        //
        // This is a HORIZONTAL-cruise capability eval: the undulation is side-to-side about vertical
        // (live hj.axis = up), so the swim plane is horizontal. The net vertical force is zeroed
        // (no gravity/buoyancy asymmetry) so a neutrally-buoyant body does not spuriously sink.

        const float WarmupSeconds = 3f;
        const float MeasureSeconds = 5f;
        // AXIAL (streamwise) form-drag coefficient, referenced to the frontal cross-section (areaZ). A
        // streamlined fish body has a low frontal-area Cd (~0.02-0.1); 0.1 is a defensible mid-to-upper value
        // (slightly conservative -> a touch more drag, a touch lower cruise). It was 1.0 -- a flat-plate /
        // bluff-body value -- which, applied to the LATERAL broadside terms (now removed; see Step), charged
        // ~10^5-10^6x too much mechanical power on the 2-5 m/s tail-wag velocity (DOUBLE-COUNTING the EBT
        // added-mass/wake reaction that already carries the lateral momentum). Only genuine axial friction
        // is charged now.
        const float DragCoeff = 0.1f;

        // Per-CALL simulation state (NOT static -> no mutable static state, determinism preserved).
        // `internal` (was private-nested) so the persistent live path (SteerableEbtBody) + the EditMode
        // determinism tests can drive it via the CreateLive/StepLive surface; ALL fields stay private.
        internal sealed class Sim
        {
            readonly List<Segment> _segs;
            readonly int _tail;
            readonly float _mBody;
            readonly float _swimFreq;
            readonly float _cd;
            readonly Vector3 _fThrust, _nThrust;     // frozen heading (forward) + lateral unit, horizontal
            readonly float _mt;                      // trailing-edge transverse added mass per unit length
            readonly bool  _finActive;               // tail is a Surface (caudal fin) -> circulatory lift channel ON
            readonly float _finS, _finAR, _finAL;    // fin planform area [m^2], aspect ratio, finite-wing lift slope
            readonly float _Cyaw;                    // yaw FORM-DRAG TORQUE coefficient (Part A / §11.1): τ_drag = -Cyaw·ω|ω|,
                                                     // = 0.5·ρ·YawCd·Σ_j(areaX_j·rPlanar_j³) at the REST pose (per-body
                                                     // constant, physical -- NOT a free dial; r³ so Cyaw·ω² is a TORQUE,
                                                     // and broadside YawCd~1 for the sideways sweep). Read ONLY by StepLive
                                                     // (live path); inert on the one-shot Evaluate/RunEpisode path.

            readonly Vector3[] _pos, _prevPos;
            readonly Quaternion[] _rot;

            Vector3 _xCom, _vCom;
            float _t;

            // ---- LIVE rigid-body state (Task 2, spec §2). INERT on the one-shot Evaluate/RunEpisode path:
            // CreateLive is NEVER called there, so `_live` stays false, `_turnCmd` stays 0, and none of
            // these fields enter any computation on that path -> the measurement path is bit-identical. ----
            bool _live;                                    // true ONLY on the CreateLive (persistent) path
            Quaternion _orientation = Quaternion.identity; // body-in-world rotation (field-initialised to
                                                           // IDENTITY, not the (0,0,0,0) struct default; inert
                                                           // on the one-shot path where it is never read)
            float _omegaY;                                 // yaw angular velocity (rad/s), world up axis
            float _Lyaw;                                   // yaw angular MOMENTUM (integrated; omega = L/I, §11.2)
            float _turnCmd;                                // latched signed gait-bias (0 => Pose is unbiased)
            Vector3 _desiredHeading;                       // latched XZ unit heading (FoodHeading, fixed step)
            Vector3 _waterVel;                             // latched world transport (CurrentVel)
            Vector3 _lastGoodXCom;                         // last finite COM -- finite-guard fallback (§6.2)

            // ---- angular NUMERICAL BACKSTOP (§7.2/§11.1): a pure anti-explosion clamp, NOT a design dial and NOT
            // derived -- a normal turn is drag-set by _Cyaw and must never reach it. (Task 7 derived only _maxTurnCmd,
            // below; MaxOmega/MinSpeedSq stay fixed backstops by design.) ----
            const float MaxOmega = 8f;     // yaw-rate NUMERICAL BACKSTOP (rad/s), NOT a design dial (§7.2/§11.1);
                                           // a normal turn is DRAG-set by _Cyaw and must NEVER reach this (Task 4/7 guard)

            // ---- motor-policy constants (spec §4.2; Task 4 CONTROL fix -- H2). All CONTROL-POLICY parameters
            // below are the honest placeholder "brain-slot": a P(+damping) steering policy, NOT derived physics.
            // The turn RATE itself stays real physics (yaw form-drag _Cyaw, StepLive); these only decide WHAT
            // gait-bias to command. ----

            // Reference heading-error magnitude at which the P-controller reaches FULL command authority
            // (± _maxTurnCmd). Calibrates _gainK to THIS body's own (usually small, AmpMax-derived) _maxTurnCmd
            // scale, so saturation is an INTENTIONAL "hard turn at a genuinely large error" response -- not an
            // accident of comparing a fixed rad->deg/level slope against a per-body cap it was never scaled to
            // (H2: the old const _gainK=1 saturated for almost any real error, regardless of _maxTurnCmd). Below
            // this error the command is PROPORTIONAL (linear P response); at/above it, clamped.
            const float FullAuthorityErrRad = 60f * Mathf.PI / 180f;   // ~1.047 rad (60 deg)

            readonly float _gainK;           // (deg/level)/rad, DERIVED at construction (Task 4) = _maxTurnCmd /
                                             // FullAuthorityErrRad. Replaces the old fixed const 1.0 rad^-1, which
                                             // ignored this body's own _maxTurnCmd scale (the H2 unit mismatch).
            readonly float _maxTurnCmd;     // AmpMax-safe DC gait-bias cap (deg/level), DERIVED at construction: the Pose
                                            // bias adds turnCmd*depth° to a jointed segment already at ampDeg°, so we bound
                                            // turnCmd s.t. maxAmpDeg + turnCmd*maxDepth <= AmpMax (safe: ampDeg_j<=maxAmpDeg,
                                            // depth_j<=maxDepth) -> the biased gait never exceeds the evolved joint range.

            // Per-LATCH slew-rate limit on _turnCmd (Task 4, H2 defect 2), as a FRACTION of _maxTurnCmd per
            // LatchTurnCmd() call. "Per latch" (not per-second) is the natural dt-free rate unit here: the live
            // wrapper (SteerableEbtBody.Tick) calls LatchTurnCmd() exactly ONCE per external FixedTick, the SAME
            // cadence SetDesiredHeading is latched on (spec §6.5) -- no Time.* in this file. Bounds how fast the
            // commanded gait-bias can swing so a jittering (cardinal-quantized, H2) goal cannot flip _turnCmd
            // between +-_maxTurnCmd tick to tick. 0.2 => a full -max->+max reversal (spanning 2·_maxTurnCmd)
            // takes ~10 latches (a small fraction of a second of sim time) -- fast enough to still home briskly (negligible against the
            // ~40 s NoOvershoot test budget) but rejects single-latch jitter.
            const float SlewFractionPerLatch = 0.2f;

            // Per-LATCH low-pass blend factor for the latched _desiredHeading (Task 4, H2 defect 3): how far
            // toward a new raw heading sample _desiredHeading moves EACH SetDesiredHeading() call (Slerp
            // fraction, 0=frozen, 1=snap/no smoothing). FoodHeadingFixed is a cardinal-quantized probe that can
            // flip by up to ~180 deg tick-to-tick; smoothing it means the controller chases a settled goal, not
            // the raw jitter. 0.35 => a full reversal is ~58% resolved within 2 latches (1-0.65^2), ~92% within 6 (1-0.65^6).
            const float HeadingLowPassAlpha = 0.35f;

            const float MinSpeedSq = 0.04f; // (0.2 u/s)^2: below this the COM travel direction is ill-defined
                                            // (spawn / at rest), so LatchTurnCmd falls back to the body axis.

            public float ReactiveImpulse, DragImpulse, MechWork;   // accumulated only while measuring
            public float ForwardThrustImpulse;                     // SIGNED streamwise thrust impulse Sum(T_react*Dt); for the L6 ledger
            public float LiveWork;                                 // (STEP 2a LIVE path) mechanical work the body does on the fluid
                                                                    // (shed-wake KE + axial-drag dissipation), accumulated by StepLive.
                                                                    // Inert on the one-shot path (StepLive never runs there). SP2 burns from this.

            public Sim(List<Segment> segs, int tail, float mBody, float swimFreq, Vector3 fThrust, float cd, Vector3 v0)
            {
                _segs = segs; _tail = tail; _mBody = mBody; _swimFreq = swimFreq; _cd = cd;
                _fThrust = fThrust;
                _nThrust = Vector3.Cross(Vector3.up, fThrust).normalized;   // lateral horizontal unit
                _mt = segs.Count > 0 ? TailMassPerLength(segs[tail]) : 0f;
                // Circulatory foil channel (Garrick's circulatory half): ON when the trailing edge is a Surface
                // fin. Read the fin's TRUE span/chord from the retained gene (the physics build collapsed the
                // plate). Chord uses a small anti-zero guard, NOT MinZ -- MinZ would throttle the aspect ratio
                // into the low-efficiency regime and defeat the point. Segment tails leave the channel OFF.
                if (segs.Count > 0 && segs[tail].gene != null && segs[tail].gene.type == PartType.Surface)
                {
                    float span  = Mathf.Max(segs[tail].gene.size.y, MinY);
                    float chord = Mathf.Max(segs[tail].gene.size.z, 0.03f);
                    _finS  = span * chord;
                    _finAR = span / chord;
                    _finAL = 2f * Mathf.PI * _finAR / (_finAR + 2f);
                    _finActive = true;
                }
                _Cyaw = ComputeCyaw(segs, cd);                              // rest-pose yaw form-drag coeff (Part A/§11.1)
                _maxTurnCmd = DeriveMaxTurnCmd(segs);                       // Task 7: AmpMax-safe turn-bias cap
                _gainK = _maxTurnCmd / FullAuthorityErrRad;                 // Task 4: reconcile rad-error -> deg/level scale
                _pos = new Vector3[segs.Count];
                _prevPos = new Vector3[segs.Count];
                _rot = new Quaternion[segs.Count];
                _xCom = Vector3.zero; _vCom = v0; _t = 0f;
                Pose(0f);
                for (int i = 0; i < _pos.Length; i++) _prevPos[i] = _pos[i];   // zero initial flex velocity
            }

            /// LIVE construction path (Task 2; spec §7 + §11.3) -- a SEPARATE factory the one-shot
            /// Evaluate/RunEpisode path NEVER calls, so it cannot perturb the measurement path. Builds a
            /// persistent rigid body seeded so that ComNow() == spawnPos (COM-DIRECT: on the live path `_xCom`
            /// IS the COM, §11.3), at rest (`_vCom`=0), with zero angular state and orientation facing the
            /// horizontal heading. INERT until StepLive (Task 3) drives it. It reuses the existing ctor purely
            /// for array allocation + the identical t=0 Pose/_prevPos seeding (with `_turnCmd` still 0, so that
            /// Pose(0) is the unbiased pose); the ctor-stored `_fThrust`/`_nThrust`/`_cd` are inert on the live
            /// path (Task 3 derives heading from `_orientation`).
            internal static Sim CreateLive(List<Segment> segs, int tail, float mBody, float swimFreq, Vector3 fThrust, Vector3 spawnPos)
            {
                Vector3 fHat = Horizontal(fThrust);
                fHat = fHat.sqrMagnitude > 1e-8f ? fHat.normalized : Vector3.forward;
                var sim = new Sim(segs, tail, mBody, swimFreq, fHat, DragCoeff, Vector3.zero);
                sim._live = true;
                sim._orientation = Quaternion.LookRotation(fHat, Vector3.up);
                sim._xCom = spawnPos;             // COM-DIRECT: `_xCom` holds the COM itself (§11.3), so ComNow()==spawnPos
                sim._lastGoodXCom = spawnPos;     // finite-guard fallback seed (used by StepLive in Task 3)
                // _vCom = 0, _t = 0, _omegaY = 0, _Lyaw = 0, _turnCmd = 0 (defaults / ctor-set) -> at-rest, straight.
                return sim;
            }

            // Yaw FORM-DRAG coefficient Cyaw (Part A / §11.1), a PHYSICAL per-body constant approximated at the
            // REST pose: Cyaw = 0.5·ρ·YawCd · Σ_j ( lateralArea_j · rPlanar_j³ ), where lateralArea_j is the segment's
            // broadside (side) face `areaX` = (2b)(2c) -- the drag-relevant lateral face a body sweeps through the
            // water as it yaws -- and rPlanar_j³ (rPlanar_j = sqrt(dx²+dz²), the PLANAR moment arm) is the correct
            // TORQUE exponent (Σ ½ρ·YawCd·A_j·(ω r_j)²·r_j = ½ρ·YawCd·ω²·Σ A_j r_j³), about the rest-pose body-frame
            // COM (`CenterOfMass`, the same mass-weighted restPos centroid the rest of Sim uses). YawCd is a BROADSIDE
            // bluff-body coefficient (~1), not the streamlined AXIAL `cd`/DragCoeff (~0.1) -- a body sweeping sideways
            // as it yaws presents a bluff face, not a streamlined one. Folded into tauYaw as -Cyaw·ω|ω| (quadratic,
            // echoing the axial 0.5·ρ·Cd·areaZ·v² drag) so the STEADY turn rate is set by the physics (τ_thrust =
            // Cyaw·ω² at the drag-limited ω), momentum-integrated -- not clamp-set.
            // APPROXIMATION (documented): evaluated once at the rest pose; the gait's per-step variation of the arms
            // and the tilt of each face are a second-order modulation of the DC dissipation, so a constant coeff is
            // a faithful, cheap, allocation-free stand-in (no per-step recompute in the hot loop).
            const float YawCd = 1.0f;   // BROADSIDE crossflow drag coefficient for the yawing body (bluff-body ~1),
                                        // NOT the streamlined AXIAL DragCoeff=0.1 -- a body sweeping sideways as it
                                        // yaws is a bluff obstacle. Faithful magnitude, not a tuning dial.
            static float ComputeCyaw(List<Segment> segs, float cd)
            {
                if (segs.Count == 0) return 0f;
                Vector3 com = CenterOfMass(segs, out _);      // rest-pose body-frame COM (mass-weighted restPos)
                float sum = 0f;
                for (int j = 0; j < segs.Count; j++)
                {
                    float dx = segs[j].restPos.x - com.x;
                    float dz = segs[j].restPos.z - com.z;      // planar arm (yaw is about world/body up)
                    float r = Mathf.Sqrt(dx * dx + dz * dz);        // planar moment arm
                    sum += segs[j].areaX * r * r * r;               // areaX·r³ -> a TORQUE coefficient (N·m·s²), not a force (was r²)
                }
                return 0.5f * RhoWater * YawCd * sum;               // broadside YawCd, not the axial cd
            }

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

            public Vector3 Velocity => _vCom;

            // Forward kinematics: pose every segment in the body frame at time `time`, applying each
            // joint's gait angle about its local up. Parents precede children in DFS order, so a single
            // forward pass suffices. (No GameObjects -- pure quaternion algebra.)
            void Pose(float time)
            {
                float w = 2f * Mathf.PI * _swimFreq;
                for (int j = 0; j < _segs.Count; j++)
                {
                    var sg = _segs[j];
                    Vector3 pPos; Quaternion pRot;
                    if (sg.parentIndex < 0) { pPos = Vector3.zero; pRot = Quaternion.identity; }
                    else { pPos = _pos[sg.parentIndex]; pRot = _rot[sg.parentIndex]; }

                    Quaternion localFlexed = sg.localRot;
                    if (sg.hasJoint)
                    {
                        float theta = sg.ampDeg * Mathf.Sin(w * time + sg.phase);   // degrees
                        // LIVE turning bias (spec §4.1): a progressive DC body bend, head->tail, that makes
                        // the evolved gait asymmetric so the EBT force law produces a net yaw torque (Task 3).
                        // GUARDED on `_turnCmd != 0f` so the one-shot measurement path -- where `_turnCmd` is
                        // always the default 0 -- executes the ORIGINAL expression verbatim (no `+0f` add, hence
                        // no -0.0f/+0.0f sign-of-zero drift) => Pose is BIT-IDENTICAL there. On the live path
                        // (`_turnCmd != 0`) this adds `turnCmd*depth` degrees to each jointed segment.
                        if (_turnCmd != 0f) theta += _turnCmd * sg.depth;
                        localFlexed = sg.localRot * Quaternion.AngleAxis(theta, Vector3.up);
                    }
                    _rot[j] = pRot * localFlexed;
                    _pos[j] = pPos + pRot * sg.localPos;
                }
            }

            Vector3 ComWorld()
            {
                Vector3 c = Vector3.zero;
                for (int j = 0; j < _segs.Count; j++) c += _segs[j].mass * _pos[j];
                return _xCom + (_mBody > 1e-6f ? c / _mBody : Vector3.zero);
            }

            // The COM in world space. On the LIVE path `_xCom` IS the COM (COM-direct, §11.3), so ComNow
            // returns it directly. On the one-shot path `_live` is false and this returns the ORIGINAL
            // ComWorld() (where `_xCom` is the body origin) -> the measurement path is unchanged.
            internal Vector3 ComNow() => _live ? _xCom : ComWorld();

            internal Quaternion OrientationNow() => _orientation;

            // Yaw angular velocity (rad/s) accessor -- the §11.1 guard test asserts |OmegaNow()| never reaches
            // MaxOmega during a normal turn (drag-set, not clamp-set). Read-only view of _omegaY.
            internal float OmegaNow() => _omegaY;

            // Task 7 test accessor: the derived AmpMax-safe turn-bias cap for this body.
            internal float MaxTurnCmd => _maxTurnCmd;
            internal static float MaxOmegaBackstop => MaxOmega;   // [EBT] instrumentation: the §11.1 numerical yaw-rate cap

            // Segment count (== reconstructed parts). Render/skin bone count.
            internal int SegCount => _pos.Length;

            // Fill the per-segment WORLD pose for the LIVE path (COM-direct), Unity-light (writes caller arrays).
            // World pos = COM + orientation*(bodyFrameSegPos - bodyFrameCom); world rot = orientation*bodyFrameSegRot.
            // Reads the current gait pose (set by the last Pose(_t) in StepLive). Render-only accessor.
            internal void FillSegmentPoses(Vector3[] pos, Quaternion[] rot)
            {
                Vector3 comBF = Vector3.zero;
                for (int j = 0; j < _segs.Count; j++) comBF += _segs[j].mass * _pos[j];
                comBF = _mBody > 1e-6f ? comBF / _mBody : Vector3.zero;
                for (int j = 0; j < _pos.Length; j++)
                {
                    pos[j] = _xCom + _orientation * (_pos[j] - comBF);
                    rot[j] = _orientation * _rot[j];
                }
            }

            // Tail TIP world point in the body frame (excludes _xCom): the tail CENTER plus the tail's OWN
            // flexed +z axis times its half-length c. Unlike _pos[_tail] (the center), the tip MOVES with the
            // tail's own wag: Pose folds a segment's own joint rotation into _rot[j] but NOT into _pos[j]
            // (_pos[j] = pPos + pRot*localPos uses only the PARENT chain). Sampling U, V_t AND the slope s all
            // at this single tip keeps Lighthill's T = 1/4 m_t a^2 k^2 (c^2 - U^2) self-consistent (the EBT
            // derivation assumes trailing-EDGE/tip evaluation, not segment-center).
            Vector3 TailTip()
                => _segs.Count > 0 ? _pos[_tail] + _rot[_tail] * Vector3.forward * _segs[_tail].c : Vector3.zero;

            // One fixed semi-implicit step. `measuring` gates impulse/work accumulation.
            public void Step(bool measuring)
            {
                _t += Dt;
                for (int i = 0; i < _pos.Length; i++) _prevPos[i] = _pos[i];
                Vector3 prevTip = TailTip();                             // tail TIP at the PREVIOUS pose (pre-Pose arrays)
                Pose(_t);

                // --- trailing-edge reactive thrust (the only thrust term), sampled at the tail TIP ---
                Vector3 tipNow = TailTip();                             // tail TIP at the new pose
                Vector3 uTail = _vCom + (tipNow - prevTip) / Dt;        // tail-TIP world velocity (captures the tail's own wag)
                float U = Vector3.Dot(uTail, _fThrust);
                float Vt = Vector3.Dot(uTail, _nThrust);
                Vector3 tHat = _rot[_tail] * Vector3.forward;            // tail backbone (local +z) in world
                float s = Vector3.Dot(tHat, _nThrust);
                float tReact = ReactiveThrust(_mt, Vt, U, s);
                float Wt = Crossflow(Vt, U, s);
                float pWake = WakePower(_mt, Mathf.Max(0f, U), Wt);

                // Circulatory foil channel (Garrick's other half; ONLY a Surface caudal fin). The reactive term
                // above already carries the fin's ADDED-MASS half via its restored m_t (self-start); this adds the
                // bound-circulation LIFT (efficiency at speed). Distinct physics -> additive, not a double-count.
                float tFin = 0f, pFin = 0f;
                if (_finActive) tFin = CirculatoryLiftThrust(_finAL, _finAR, _finS, U, Vt, s, out pFin);

                // --- AXIAL-ONLY form drag over ALL segments (dissipative) + effective mass matrix ---
                Vector3 fDrag = Vector3.zero;
                float wDrag = 0f;
                float m00 = _mBody * KgPerSimMass, m01 = 0f, m02 = 0f, m11 = _mBody * KgPerSimMass, m12 = 0f, m22 = _mBody * KgPerSimMass;   // structural inertia in SI kg (gene-mass * KgPerSimMass) -> matches the SI added-mass tensor below
                float half = 0.5f * RhoWater * _cd;
                for (int j = 0; j < _segs.Count; j++)
                {
                    var sg = _segs[j];
                    Quaternion R = _rot[j];
                    Vector3 uj = _vCom + (_pos[j] - _prevPos[j]) / Dt;
                    Vector3 vloc = Quaternion.Inverse(R) * uj;            // segment velocity in local frame
                    // Charge form drag ONLY on the streamwise local +z (frontal area areaZ) -- genuine
                    // skin/form friction. The LATERAL broadside terms (areaX width, areaY height) are
                    // deliberately NOT charged: a slender undulator's lateral resistance is REACTIVE
                    // (added mass), already modeled by the EBT m_t / pWake / tReact reaction below;
                    // charging a v^2 form drag on the same lateral tail-wag double-counts that momentum
                    // and blows up as the 2-5 m/s wag velocity squared. (vloc.x/vloc.y intentionally unused.)
                    Vector3 floc = new Vector3(
                        0f,
                        0f,
                        -half * sg.areaZ * Mathf.Abs(vloc.z) * vloc.z);
                    Vector3 fworld = R * floc;
                    fDrag += fworld;
                    wDrag += Mathf.Max(0f, -Vector3.Dot(fworld, uj));     // dissipated power (>= 0)

                    // M_eff += R * diag(maX,maY,maZ) * R^T  (added-mass tensor in world frame)
                    Vector3 cx = R * Vector3.right, cy = R * Vector3.up, cz = R * Vector3.forward;
                    float ax = sg.maX, ay = sg.maY, az = sg.maZ;
                    m00 += ax * cx.x * cx.x + ay * cy.x * cy.x + az * cz.x * cz.x;
                    m01 += ax * cx.x * cx.y + ay * cy.x * cy.y + az * cz.x * cz.y;
                    m02 += ax * cx.x * cx.z + ay * cy.x * cy.z + az * cz.x * cz.z;
                    m11 += ax * cx.y * cx.y + ay * cy.y * cy.y + az * cz.y * cz.y;
                    m12 += ax * cx.y * cx.z + ay * cy.y * cy.z + az * cz.y * cz.z;
                    m22 += ax * cx.z * cx.z + ay * cy.z * cy.z + az * cz.z * cz.z;
                }

                Vector3 fStream = (tReact + tFin) * _fThrust + fDrag;    // reactive + circulatory foil; NO buoyancy: net vertical zeroed
                Vector3 dv = SolveSym3(m00, m01, m02, m11, m12, m22, fStream * Dt);
                _vCom += dv;
                _vCom.y = 0f;                                            // constrain to the horizontal swim plane
                _xCom += _vCom * Dt;

                if (measuring)
                {
                    ReactiveImpulse += Mathf.Abs(tReact) * Dt;
                    DragImpulse += Mathf.Abs(Vector3.Dot(fDrag, _fThrust)) * Dt;
                    MechWork += (pWake + pFin + wDrag) * Dt;            // + fin induced/profile wake loss (energy closes: P_in = T*U + pWake)
                    ForwardThrustImpulse += (tReact + tFin) * Dt;        // SIGNED; forward momentum both channels feed the COM (= shed rearward to the wake)
                }
            }

            public void Run(int steps, bool measuring) { for (int i = 0; i < steps; i++) Step(measuring); }

            // Test hook (spec §4.2 seam): set the latched gait-bias directly (Task 4 replaces this with the
            // LatchTurnCmd P-controller). Non-zero => the Pose(+turnCmd*depth) bias engages and the emergent
            // yaw torque appears. INERT to the one-shot path (which never calls it).
            internal void SetTurnCmd(float c) => _turnCmd = c;

            // ======================================================================================
            // CONTROL LAYER (Task 4; spec §4.2 / §6.3 / §7.2 / §11.1) -- the deterministic motor policy +
            // passive water transport + numerical saturation backstops. This is the *placeholder brain*
            // seam: LatchTurnCmd sets _turnCmd (a gait-SHAPE bias) from heading error; the TURN itself is
            // emergent physics in StepLive -- there is NO fiat in the force law. Latched ONCE per FixedTick
            // and reused across the N substeps. All INERT on the one-shot Evaluate/RunEpisode path (never
            // called there). No RNG, no Time.*, allocation-free.
            // ======================================================================================

            /// Latch the XZ goal heading (from FoodHeading, drawn on the fixed step). Stored horizontal + unit;
            /// a degenerate (near-zero) input leaves the previous heading unchanged. Task 4 (H2 defect 3): the
            /// stored heading is LOW-PASSED (Slerp toward the new sample by HeadingLowPassAlpha per call), not
            /// snapped -- FoodHeadingFixed is a cardinal-quantized probe (spec) that can flip up to ~180 deg
            /// tick-to-tick, so the controller should chase a settled goal, not the raw jitter. Slerp (not Lerp)
            /// because both operands are unit headings -- a constant-ANGULAR-rate blend, so even a near-180 deg
            /// flip doesn't pass through a near-zero (direction-less) magnitude dip. The very first call has no
            /// history to blend against, so it snaps directly to the sample (exact, not partial).
            internal void SetDesiredHeading(Vector3 xz)
            {
                Vector3 h = Horizontal(xz);
                if (h.sqrMagnitude <= 1e-8f) return;                 // degenerate input -> keep the previous heading
                h = h.normalized;
                _desiredHeading = _desiredHeading.sqrMagnitude > 1e-8f
                    ? Vector3.Slerp(_desiredHeading, h, HeadingLowPassAlpha).normalized
                    : h;                                              // first latch: no history yet -- snap to it
            }

            /// Latch the world-frame water transport (from CurrentVel). Applied as passive DRIFT into the COM by
            /// AddWorldDrift each substep -- NEVER injected as a _vCom impulse (spec §6.3 / §11 determinism table).
            internal void SetWaterVel(Vector3 v) => _waterVel = v;

            /// The motor policy (spec §4.2; Task 4 CONTROL fix): a deterministic, OVER-DAMPED P-controller on
            /// heading error with a slew-limited output. `errRad` is the signed yaw (rad) FROM the current
            /// heading (fThrustWorld = _orientation*forward) TO _desiredHeading; the raw target
            /// `clamp(-errRad*_gainK, ±_maxTurnCmd)` is the DC gait-curvature bias that the emergent force law
            /// (Pose +_turnCmd*depth -> asymmetric wake -> net yaw torque) turns into a real turn. Sign: for
            /// heading +Z & goal +X, SignedAngle(+Z,+X,up)=+90° => +errRad => the NEGATED target is +turnCmd; the
            /// +C-bend curves the backbone toward +X, the mean r_tip.x>0 gives a +yaw torque (heading rotates
            /// toward the goal) => NEGATIVE feedback with _gainK>0 (reasoned; USER-RUN homing test confirms).
            /// `_gainK` is now DERIVED from THIS body's own _maxTurnCmd (H2 defect 1, see FullAuthorityErrRad
            /// above) so saturation only happens for a genuinely large error, and the output is additionally
            /// slew-limited (H2 defect 2, SlewFractionPerLatch) so a jittering goal cannot hold _turnCmd pinned
            /// at ±_maxTurnCmd. New bit-exact Unity deps on the LIVE path only: Vector3.SignedAngle, Mathf.MoveTowards.
            internal void LatchTurnCmd()
            {
                // Heading is the direction of TRAVEL (COM velocity), NOT the recoiling nose (spec §4.2). The body
                // wags its nose +-~17 deg each stroke while the COM tracks a straight line, so steering on the nose
                // chases recoil (the homing oscillated); steering on the velocity is smooth. Below a small speed
                // (spawn / at rest) the travel direction is ill-defined, so fall back to the body axis.
                Vector3 travel = Horizontal(_vCom);
                Vector3 head = travel.sqrMagnitude > MinSpeedSq ? travel.normalized : _orientation * Vector3.forward;
                float errRad = Vector3.SignedAngle(head, _desiredHeading, Vector3.up) * Mathf.Deg2Rad;
                // SIGN FIX (2026-07-03): the closed loop was steering AWAY from large-error goals (err grew 90->180
                // under a saturated command). The open-loop turn physics is correct (AsymmetricGait_PathTurns passes),
                // so the FEEDBACK sign was inverted: turnCmd = +errRad*_gainK curves the travel path TOWARD the goal.
                float target = Mathf.Clamp(errRad * _gainK, -_maxTurnCmd, _maxTurnCmd);
                // SLEW-LIMIT the change in _turnCmd this latch (a fraction of _maxTurnCmd) so a jittering goal -- or the
                // heading low-pass still settling -- cannot flip the command between +-_maxTurnCmd tick to tick.
                float slew = SlewFractionPerLatch * _maxTurnCmd;
                _turnCmd = Mathf.MoveTowards(_turnCmd, target, slew);
            }

            /// Passive water transport (spec §6.3 / §11 determinism table): add world drift `d` to the COM (_xCom
            /// IS the COM on the live path, §11.3), NOT to _vCom. The wrapper calls this with _waterVel*Dt per
            /// substep -- matching Move's `c.pos += CurrentVel*dt`: transport, not an impulse the drag would fight.
            internal void AddWorldDrift(Vector3 d) => _xCom += d;

            /// Numerical anti-explosion backstop ONLY (spec §7.2): cruise speed is REALLY bounded by the axial v²
            /// drag saturation, not by this cap. Pass a VERY LARGE value; this exists so a degenerate genome cannot
            /// leak an unbounded _vCom, never as a design ceiling.
            internal void CapSpeed(float maxSpeed)
            {
                float sp = _vCom.magnitude;
                if (sp > maxSpeed && sp > 1e-9f) _vCom *= maxSpeed / sp;
            }

            /// Numerical anti-explosion backstop ONLY (spec §7.2 / §11.1): the STEADY turn rate is set by the yaw
            /// form-drag (_Cyaw) in StepLive, never by this cap. Scales BOTH _omegaY and _Lyaw by the same factor so
            /// the cap is self-consistent with the momentum integrator (ω = _Lyaw/I is re-derived next step).
            internal void CapAngularVelocity(float maxOmega)
            {
                float a = Mathf.Abs(_omegaY);
                if (a > maxOmega && a > 1e-9f) { float r = maxOmega / a; _omegaY *= r; _Lyaw *= r; }
            }

            /// Depth-column clamp (spec §7): keep the COM's Y within [minY, maxY]. In STEP 2a there is no vertical
            /// DOF (_vCom.y is forced 0 in StepLive), so the COM holds its spawn depth and this is a pure position
            /// safety net -- the wrapper's mirror of Move's below-surface push-down. Live path only (_xCom IS the COM).
            internal void ClampColumn(float minY, float maxY)
            {
                if (_xCom.y > maxY) _xCom.y = maxY;
                else if (_xCom.y < minY) _xCom.y = minY;
            }

            // ======================================================================================
            // StepLive -- ONE deterministic rigid-body substep on the PARALLEL LIVE path (Task 3).
            //
            // A body-frame gait pose is transformed to world by _orientation, each per-segment EBT force is
            // assembled in world frame, and they are summed to a NET FORCE (linear) *and* a NET YAW TORQUE
            // (Σ r×F about the moving COM) with a yaw moment-of-inertia (structural + added-mass). Linear
            // dynamics integrate semi-implicitly through the SAME M_eff/SolveSym3 as Step(); yaw integrates
            // ANGULAR MOMENTUM (_Lyaw += τ·Dt; ω = L/I -- §11.2, the figure-skater-faithful form), NOT ω with a
            // varying I. Turning EMERGES: turnCmd biases the gait shape (Pose), the asymmetric wake yields a
            // non-zero mean r_tip×F_thrust, the body yaws as a physical consequence -- no kinematic fiat.
            //
            // STEP 2a is YAW-ONLY, HORIZONTAL PLANE (§11.4): fStream carries NO buoyancy/depth term and _vCom.y
            // is forced to 0 each step (the vertical DOF is the separate STEP 2b). _orientation is a pure yaw
            // about world-up, so body-Y stays aligned with world-Y and the structural yaw inertia is computable
            // in the body frame (|rj|_xz² == |_pos-comBF|_xz²). The one-shot Step()/RunEpisode/Evaluate path is
            // UNTOUCHED -- this is a wholly separate method it never calls -> the measurement path stays
            // bit-identical. Allocation-free (reuses the preallocated _pos/_prevPos/_rot arrays + loop locals).
            //
            // NOTE (chosen approximation, §11 minor): the reactive thrust is applied along the nominal heading
            // (fwdWorld), not the bent-tail axis -- it understates turning torque for a strongly bent body but
            // the SIGN is unaffected (the emergent turn direction is correct). New bit-exact Unity deps here:
            // Quaternion.AngleAxis, Quaternion.Normalize (Quaternion.LookRotation is in CreateLive).
            // Spec: §3 (pose→force+torque+inertia), §6.2 (this substep), §11.2/§11.3/§11.4.
            // ======================================================================================
            internal void StepLive()
            {
                _t += Dt;
                for (int i = 0; i < _pos.Length; i++) _prevPos[i] = _pos[i];
                Vector3 prevTip = TailTip();               // tail TIP at the PREVIOUS pose (body frame)
                Pose(_t);                                  // body-frame gait, with the guarded +_turnCmd*depth bias (§4.1)

                // ---- body-frame COM offset, recomputed each step because _pos[] moves with the gait (§3.1) ----
                Vector3 comBF = Vector3.zero;
                for (int j = 0; j < _segs.Count; j++) comBF += _segs[j].mass * _pos[j];
                comBF = _mBody > 1e-6f ? comBF / _mBody : Vector3.zero;

                Vector3 omegaVec = new Vector3(0f, _omegaY, 0f);   // yaw-only angular velocity (world up)

                // ---- trailing-edge reactive thrust, sampled from COM + UNDULATORY gait crossflow (NOT rigid ω×r) (§3.4) ----
                Vector3 fwdWorld = _orientation * Vector3.forward;                 // == heading (_fThrust)
                Vector3 latWorld = _orientation * Vector3.right;                   // == lateral (_nThrust)
                Vector3 tipNow = TailTip();                                        // tail TIP at the new pose (body frame)
                Vector3 rTip = _orientation * (tipNow - comBF);                    // world tail-tip moment arm from COM
                Vector3 gaitVel = _orientation * ((tipNow - prevTip) / Dt);        // UNDULATORY tip velocity (gait ∂h/∂t)
                // REACTIVE thrust samples the undulatory crossflow relative to the through-flow -- NOT the rigid whole-
                // body spin (ω×rTip). Rigid rotation is resisted by drag + the yaw form-drag (below), never credited as
                // trailing-edge thrust; feeding ω×rTip here made tReact quadratic in ω -> a self-reinforcing +ω² yaw
                // torque -> clamp-pinned pinwheel (diagnosis 2026-07-02). The Lighthill law is unchanged; its INPUT is.
                Vector3 vReact = _vCom + gaitVel;                                  // (was: _vCom + Cross(omegaVec,rTip) + gaitVel)
                float U = Vector3.Dot(vReact, fwdWorld);
                float Vt = Vector3.Dot(vReact, latWorld);
                float s = Vector3.Dot(_orientation * (_rot[_tail] * Vector3.forward), latWorld);   // tail-backbone slope
                float tReact = ReactiveThrust(_mt, Vt, U, s);
                float Wt = Crossflow(Vt, U, s);                                    // crossflow shed at the tail (work ledger)
                float pWake = WakePower(_mt, Mathf.Max(0f, U), Wt);               // irrecoverable shed-wake power (mirrors Step)
                // Circulatory foil LIFT channel (Task 8; mirror one-shot Step :720-724): tReact already carries the fin's
                // added-mass half via m_t; this adds the bound-circulation lift -> additive physics, Surface caudal fin only.
                float tFin = 0f, pFin = 0f;
                if (_finActive) tFin = CirculatoryLiftThrust(_finAL, _finAR, _finS, U, Vt, s, out pFin);
                Vector3 fThrustW = (tReact + tFin) * fwdWorld;                              // thrust vector, applied at the tail tip

                // ---- ONE segment loop: world drag (§3.3) + M_eff (existing) + drag torque (§3.5) + I_yaw (§3.6) ----
                Vector3 fDrag = Vector3.zero;
                float wDrag = 0f;                                                  // dissipated axial-drag power (work ledger; mirrors Step)
                float m00 = _mBody * KgPerSimMass, m01 = 0f, m02 = 0f, m11 = _mBody * KgPerSimMass, m12 = 0f, m22 = _mBody * KgPerSimMass;   // structural inertia in SI kg (gene-mass * KgPerSimMass) -> matches the SI added-mass tensor below
                float half = 0.5f * RhoWater * _cd;
                float tauYaw = rTip.x * fThrustW.z - rTip.z * fThrustW.x;         // thrust torque (yaw), about the COM (§3.5)
                float iYaw = 0f;                                                   // structural + added-mass yaw inertia (§3.6)
                for (int j = 0; j < _segs.Count; j++)
                {
                    var sg = _segs[j];
                    Vector3 dPos = _pos[j] - comBF;                                // body-frame arm from COM
                    Vector3 rj = _orientation * dPos;                             // world moment arm (§3.1)
                    Quaternion R = _orientation * _rot[j];                        // world segment rotation (§3.3)
                    Vector3 uj = _vCom + Vector3.Cross(omegaVec, rj)              // rigid COM + rotation ...
                                 + _orientation * ((_pos[j] - _prevPos[j]) / Dt); // ... + gait velocity (rotated to world) (§3.2)
                    Vector3 vloc = Quaternion.Inverse(R) * uj;                    // segment velocity in local frame
                    // AXIAL-ONLY form drag on the streamwise local +z (form UNCHANGED from Step; §3.3). The
                    // lateral broadside terms stay unmodelled -- that momentum is REACTIVE (the EBT m_t below).
                    Vector3 floc = new Vector3(0f, 0f, -half * sg.areaZ * Mathf.Abs(vloc.z) * vloc.z);
                    Vector3 fworld = R * floc;
                    fDrag += fworld;
                    wDrag += Mathf.Max(0f, -Vector3.Dot(fworld, uj));            // dissipated power (>= 0), mirrors Step

                    // M_eff += R * diag(maX,maY,maZ) * R^T  (world-frame added-mass tensor; EXISTING assembly)
                    Vector3 cx = R * Vector3.right, cy = R * Vector3.up, cz = R * Vector3.forward;
                    float ax = sg.maX, ay = sg.maY, az = sg.maZ;
                    m00 += ax * cx.x * cx.x + ay * cy.x * cy.x + az * cz.x * cz.x;
                    m01 += ax * cx.x * cx.y + ay * cy.x * cy.y + az * cz.x * cz.y;
                    m02 += ax * cx.x * cx.z + ay * cy.x * cy.z + az * cz.x * cz.z;
                    m11 += ax * cx.y * cx.y + ay * cy.y * cy.y + az * cz.y * cz.y;
                    m12 += ax * cx.y * cx.z + ay * cy.y * cy.z + az * cz.y * cz.z;
                    m22 += ax * cx.z * cx.z + ay * cy.z * cy.z + az * cz.z * cz.z;

                    // drag torque about the COM (yaw component of r × F) (§3.5)
                    tauYaw += rj.x * fworld.z - rj.z * fworld.x;

                    // yaw inertia: structural (body-frame == world for a yaw-only orientation, §3.6) + added-mass
                    // (REUSES the cx/cy/cz columns just built -- the (y,y) reduction of the world added-mass tensor)
                    iYaw += sg.mass * KgPerSimMass * (dPos.x * dPos.x + dPos.z * dPos.z);   // structural yaw inertia in SI kg -> matches the SI added-mass yaw term below
                    float ex = cx.x * rj.z - cx.z * rj.x;
                    float ey = cy.x * rj.z - cy.z * rj.x;
                    float ez = cz.x * rj.z - cz.z * rj.x;
                    iYaw += ax * ex * ex + ay * ey * ey + az * ez * ez;
                }

                // ---- LINEAR (semi-implicit, EXISTING structure): NO vertical terms (§11.4), _vCom.y forced 0 ----
                Vector3 fStream = fThrustW + fDrag;                               // 2a: no buoyancy/depth (§11.4)
                Vector3 dv = SolveSym3(m00, m01, m02, m11, m12, m22, fStream * Dt);
                _vCom += dv;
                _vCom.y = 0f;                                                     // stay in the horizontal plane (§11.4)
                _xCom += _vCom * Dt;                                              // COM-DIRECT: _xCom IS the COM (§11.3)

                // ---- ANGULAR MOMENTUM (§11.2): integrate L, derive ω = L/I (NOT ω with a varying I) ----
                iYaw = Mathf.Max(iYaw, 1e-4f);                                    // epsilon-guard the degenerate body (§3.6)
                // Real dissipative YAW FORM-DRAG torque (§11.1, Part A): quadratic in ω (echoing the axial v² drag
                // law), folded into tauYaw BEFORE the momentum update so it is momentum-INTEGRATED. The old post-hoc
                // `_omegaY *= (1 - AngDampK·Dt)` decay was a BUG under momentum integration: ω is recomputed from
                // _Lyaw every step, so the decay was discarded next step, _Lyaw grew unbounded under sustained
                // torque, and ω pegged the MaxOmega clamp -- a covert kinematic fiat. As a REAL torque, τ_thrust
                // balances Cyaw·ω² at a drag-limited steady ω, so the clamp below never binds in a normal turn.
                tauYaw += -_Cyaw * _omegaY * Mathf.Abs(_omegaY);
                _Lyaw += tauYaw * Dt;
                _omegaY = _Lyaw / iYaw;
                _omegaY = Mathf.Clamp(_omegaY, -MaxOmega, MaxOmega);             // PURE numerical backstop (§7.2/§11.1); must not bind in a normal turn
                _orientation = Quaternion.Normalize(
                    Quaternion.AngleAxis(_omegaY * Dt * Mathf.Rad2Deg, Vector3.up) * _orientation);

                // ---- finite guard, each substep (§6.2): the persistent path has no Sanitize ----
                if (!IsFinite(_vCom)) _vCom = Vector3.zero;
                if (!IsFinite(_omegaY)) _omegaY = 0f;
                if (!IsFinite(_Lyaw)) _Lyaw = 0f;
                if (!IsFinite(_xCom)) _xCom = _lastGoodXCom; else _lastGoodXCom = _xCom;

                if (IsFinite(pWake) && IsFinite(pFin) && IsFinite(wDrag)) LiveWork += (pWake + pFin + wDrag) * Dt;   // live mechanical-work ledger (SP2 consumes this)
            }
        }

        /// THE PUBLIC ENTRY. Pure, deterministic: same BodyGenome -> bit-identical SwimPerf.
        /// Reconstructs the body, runs a fixed warmup (reach thrust=drag steady state) then a fixed
        /// measure window, and reports the top sustainable cruise speed, its cost-of-transport, and the
        /// reactive ratio (Gamma). cruiseSpeed is NET COM displacement on a warmup-frozen world axis,
        /// so a circling/thrashing gait cannot inflate it.
        public static SwimPerf Evaluate(BodyGenome g) => RunEpisode(g, out _);

        /// Diagnostic seam (litmus / instrumentation only): runs the IDENTICAL Evaluate episode and ALSO
        /// returns the measured-window energy/impulse accumulators, so a test can form the implied Froude
        /// efficiency (eta = P_useful/P_mech) and the SI cost-of-transport WITHOUT re-deriving the
        /// integrator. Pure + deterministic; the returned SwimPerf path is bit-identical to Evaluate.
        public static SwimDiag EvaluateDiag(BodyGenome g) { RunEpisode(g, out var d); return d; }

        // Shared episode core. Evaluate and EvaluateDiag both run THIS, so their numbers are bit-identical.
        static SwimPerf RunEpisode(BodyGenome g, out SwimDiag diag)
        {
            diag = default;
            var segs = Reconstruct(g, out int tail);
            Vector3 comRest = CenterOfMass(segs, out float mBody);
            if (segs.Count == 0 || mBody <= 1e-6f)
                return new SwimPerf { cruiseSpeed = 0f, costOfTransport = 0f, reactiveRatio = 0f };

            // Heading = head-ward = from the trailing edge toward the COM, projected to horizontal.
            // (The tail-ward traveling wave propels the body head-ward; the wake is shed tail-ward.)
            Vector3 fThrust = Horizontal(comRest - segs[tail].restPos);
            if (fThrust.sqrMagnitude < 1e-8f) fThrust = Vector3.back;   // degenerate (single segment): pick -z
            fThrust.Normalize();

            var sim = new Sim(segs, tail, mBody, g.swimFreq, fThrust, DragCoeff, Vector3.zero);

            Vector3 com0 = sim.ComNow();
            sim.Run(Mathf.RoundToInt(WarmupSeconds / Dt), measuring: false);   // discard transient
            Vector3 comWarm = sim.ComNow();

            // FREEZE the measurement axis here (warmup displacement); fall back to the heading if tiny.
            Vector3 axis = Horizontal(comWarm - com0);
            axis = axis.sqrMagnitude > 1e-8f ? axis.normalized : fThrust;

            Vector3 comMeasStart = comWarm;
            sim.Run(Mathf.RoundToInt(MeasureSeconds / Dt), measuring: true);
            Vector3 comMeasEnd = sim.ComNow();

            float measureTime = Mathf.RoundToInt(MeasureSeconds / Dt) * Dt;
            float dAxis = Vector3.Dot(comMeasEnd - comMeasStart, axis);   // signed NET displacement on frozen axis
            float cruise = dAxis / measureTime;
            float cot = sim.MechWork / Mathf.Max(mBody * Mathf.Abs(dAxis), 1e-6f);
            float gamma = sim.ReactiveImpulse / Mathf.Max(sim.ReactiveImpulse + sim.DragImpulse, 1e-9f);

            var perf = Sanitize(new SwimPerf { cruiseSpeed = cruise, costOfTransport = cot, reactiveRatio = gamma });
            diag = new SwimDiag
            {
                cruiseSpeed = perf.cruiseSpeed,
                costOfTransport = perf.costOfTransport,
                mechWork = sim.MechWork,
                dragImpulse = sim.DragImpulse,
                measureTime = measureTime,
            };
            return perf;
        }

        /// Reconstructed BODY MASS (in sim-mass units) -- the SAME mBody that sits in
        /// SwimPerf.costOfTransport's denominator, exposed so a caller can form the SI mechanical-work product
        /// COT·BodyMass WITHOUT duplicating the reconstruction math. COT is inflated ~250× by the abstract
        /// density gene and this mass is deflated ~250× by that SAME gene, so the two cancel inside the product
        /// (= genuine SI MechWork Joules). NEVER pair COT with c.mass instead -- Morpho.mass uses a FIXED
        /// density (4), not the gene, so the cancellation breaks. Pure/deterministic; draws NO RNG.
        public static float BodyMass(BodyGenome g)
        {
            var segs = Reconstruct(g, out _, withAddedMass: false);   // LambK not needed: mass = scx*scy*scz*density only
            CenterOfMass(segs, out float mBody);
            return mBody;
        }

        static Vector3 Horizontal(Vector3 v) { v.y = 0f; return v; }

        /// Replace any NaN/Inf with conservative finite defaults so a degenerate genome cannot leak a
        /// non-finite value out of the evaluator.
        static SwimPerf Sanitize(SwimPerf p)
        {
            if (!IsFinite(p.cruiseSpeed)) p.cruiseSpeed = 0f;
            if (!IsFinite(p.costOfTransport)) p.costOfTransport = 0f;
            if (!IsFinite(p.reactiveRatio)) p.reactiveRatio = 0f;
            return p;
        }

        static bool IsFinite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
        static bool IsFinite(Vector3 v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);

        /// Solve M * x = rhs for a symmetric positive-definite 3x3 M = [[m00,m01,m02],[m01,m11,m12],[m02,m12,m22]].
        static Vector3 SolveSym3(float m00, float m01, float m02, float m11, float m12, float m22, Vector3 rhs)
        {
            float c00 = m11 * m22 - m12 * m12;
            float c01 = m02 * m12 - m01 * m22;
            float c02 = m01 * m12 - m02 * m11;
            float det = m00 * c00 + m01 * c01 + m02 * c02;
            if (Mathf.Abs(det) < 1e-12f) return new Vector3(rhs.x / Mathf.Max(m00, 1e-6f), 0f, rhs.z / Mathf.Max(m22, 1e-6f));
            float c11 = m00 * m22 - m02 * m02;
            float c12 = m02 * m01 - m00 * m12;
            float c22 = m00 * m11 - m01 * m01;
            float inv = 1f / det;
            return new Vector3(
                (c00 * rhs.x + c01 * rhs.y + c02 * rhs.z) * inv,
                (c01 * rhs.x + c11 * rhs.y + c12 * rhs.z) * inv,
                (c02 * rhs.x + c12 * rhs.y + c22 * rhs.z) * inv);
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

        /// Momentum-conservation guard (L6): a NON-undulating body (swimFreq forced to 0) with drag
        /// disabled (Cd=0) and an initial forward drift must COAST -- it can neither gain nor lose forward
        /// momentum. Returns the final COM velocity after `steps` fixed steps; the test asserts it equals
        /// v0. This validates that the added-mass M_eff folding injects no spurious momentum.
        public static Vector3 CoastTest(BodyGenome g, Vector3 v0, int steps)
        {
            var segs = Reconstruct(g, out int tail);
            CenterOfMass(segs, out float mBody);
            Vector3 fThrust = v0.sqrMagnitude > 1e-8f ? v0.normalized : Vector3.back;
            var sim = new Sim(segs, tail, mBody, swimFreq: 0f, fThrust: fThrust, cd: 0f, v0: v0);
            sim.Run(steps, measuring: false);
            return sim.Velocity;
        }

        /// L6 momentum-ledger seam: runs an ACTIVELY UNDULATING body with form-drag disabled (Cd=0) FROM REST
        /// for `steps` fixed steps, and reports the integrator's streamwise momentum ledger:
        ///   vFinal               -- COM velocity after the run (started at zero),
        ///   fHat                 -- the frozen forward heading,
        ///   forwardThrustImpulse -- Sum(T_react*Dt): the streamwise impulse the trailing-edge thrust fed the COM
        ///                           (by Newton's third law, the forward momentum shed REARWARD into the wake).
        /// With Cd=0 the ONLY streamwise force is that reactive thrust, so the integrator obeys, every step,
        ///   M_eff * dv_com = T_react * fHat * Dt .
        /// For an ALL-SPHERE body (a=b=c) every segment's added-mass tensor is isotropic AND rotation-invariant,
        /// so M_eff = (M_body + Sum m_a) * I is CONSTANT and the summed identity collapses to the exact
        ///   (vFinal . fHat) * (M_body + Sum m_a) == forwardThrustImpulse .
        /// The L6 test computes (M_body + Sum m_a) INDEPENDENTLY from the reconstructed segments, so a corrupted
        /// M_eff folding (wrong tensor, lost/extra added mass, wrong sign or normalization) makes vFinal -- and
        /// thus this identity -- fail. (This validates the FOLDING, unlike a zero-force coast which holds for ANY M_eff.)
        public static void MomentumLedger(BodyGenome g, int steps, out Vector3 vFinal, out Vector3 fHat, out float forwardThrustImpulse)
        {
            var segs = Reconstruct(g, out int tail);
            Vector3 comRest = CenterOfMass(segs, out float mBody);
            Vector3 fThrust = Horizontal(comRest - segs[tail].restPos);
            if (fThrust.sqrMagnitude < 1e-8f) fThrust = Vector3.back;
            fThrust.Normalize();
            var sim = new Sim(segs, tail, mBody, g.swimFreq, fThrust, cd: 0f, v0: Vector3.zero);
            sim.Run(steps, measuring: true);
            vFinal = sim.Velocity;
            fHat = fThrust;
            forwardThrustImpulse = sim.ForwardThrustImpulse;
        }
    }
}
