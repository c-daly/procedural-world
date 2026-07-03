using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Rung 4: ARTICULATED swimmers. The same BodyGenome, but developed as separate rigidbodies linked
    // by hinge joints that oscillate (evolvable freq/phase/amp per joint). Anisotropic hydro drag --
    // more resistance across a part than along it -- turns the undulation into net forward thrust, the
    // way a fish or eel swims. Form -> motion through real physics, no faked propulsion.
    public class Swimmer : MonoBehaviour
    {
        public struct Act { public HingeJoint joint; public float freq, phase, amp; }
        public struct Drag { public Rigidbody rb; public float area; }
        public readonly List<Act> acts = new List<Act>();
        public readonly List<Drag> drags = new List<Drag>();
        public readonly List<PartBuild> builds = new List<PartBuild>();   // parallel to the part walk; carries graph topology for the skinned loft
        public float perpDrag = 18f, alongDrag = 0.06f;   // strong lateral reaction (thrust), very low forward drag so thrust becomes glide
        public Vector3 desiredHeading;   // navigation feeds this in; the body steers toward it (the rudder)
        public float steerTorque = 0.8f;
        public Vector3 waterVel;   // the current at this body's position -- drag is relative to it, so the moving water CARRIES the body (drift)
        float t;

        void FixedUpdate() { Step(Time.fixedDeltaTime); SteerToward(); }   // self-propel, then aim the thrust at the food heading

        public void Step(float dt)
        {
            t += dt;
            for (int i = 0; i < acts.Count; i++)
            {
                var a = acts[i]; if (a.joint == null) continue;
                var sp = a.joint.spring;
                sp.spring = 600f; sp.damper = 28f;   // stiff enough for a clear, visible beat (the undulation is now just animation -- travel comes from the calculated move)
                sp.targetPosition = a.amp * Mathf.Sin(2f * Mathf.PI * a.freq * t + a.phase);
                a.joint.spring = sp; a.joint.useSpring = true;
            }
            for (int i = 0; i < drags.Count; i++)
            {
                var d = drags[i]; if (d.rb == null) continue;
                Vector3 v = d.rb.linearVelocity - waterVel;   // relative to the MOVING water: the current carries the body, the gait thrusts against the water
                Vector3 axis = d.rb.transform.forward;
                Vector3 along = Vector3.Project(v, axis);
                Vector3 perp = v - along;
                d.rb.AddForce(-(perpDrag * perp + alongDrag * along) * d.area);   // anisotropic: undulation -> thrust
            }
        }

        // The rudder: torque the body about vertical so its forward axis (the thrust direction) turns
        // toward the heading the colony's navigation chose. Propulsion stays the body's own physics.
        void SteerToward()
        {
            Vector3 want = desiredHeading; want.y = 0f;
            if (want.sqrMagnitude < 1e-4f) return; want.Normalize();
            Vector3 fwd = Vector3.zero;
            for (int i = 0; i < drags.Count; i++) if (drags[i].rb != null) fwd += drags[i].rb.transform.forward;
            fwd.y = 0f; if (fwd.sqrMagnitude < 1e-4f) return; fwd.Normalize();
            float ang = Vector3.SignedAngle(fwd, want, Vector3.up);   // degrees to turn about vertical
            float yaw = Mathf.Clamp(ang / 45f, -1f, 1f) * steerTorque;
            for (int i = 0; i < drags.Count; i++) if (drags[i].rb != null) drags[i].rb.AddTorque(0f, yaw * drags[i].rb.mass, 0f);
        }
    }

    // One per developed part, captured in lockstep with Swimmer.drags. Carries the graph topology the
    // skinned loft needs (drags flattens it away). parentIndex == -1 for the root part.
    public struct PartBuild
    {
        public PartGene gene; public Transform xf; public Rigidbody rb;
        public int parentIndex; public int depth; public float side;
    }

    public static class SwimmerBuilder
    {
        const int MaxParts = 16, MaxDepth = 5;
        const float SurfaceThickness = 0.1f;

        class Ctx { public int parts; public Swimmer sw; public Transform root; public float swimFreq, swimWave, bodyScale; }

        public static GameObject Develop(BodyGenome g, out Swimmer swimmer) => Develop(g, Vector3.zero, 1f, out swimmer);
        public static GameObject Develop(BodyGenome g, Vector3 at, out Swimmer swimmer) => Develop(g, at, 1f, out swimmer);

        // bodyScale uniformly scales the whole body at BUILD time (so masses, drag areas and joint anchors stay
        // consistent -- scaling the live rigidbody tree would stretch joints and jitter). Used to make a creature's
        // visible size track its evolved mass.
        public static GameObject Develop(BodyGenome g, Vector3 at, float bodyScale, out Swimmer swimmer)
        {
            var root = new GameObject("Swimmer");
            root.transform.SetPositionAndRotation(at, Quaternion.identity);
            swimmer = root.AddComponent<Swimmer>();
            var ctx = new Ctx { parts = 0, sw = swimmer, root = root.transform, swimFreq = g.swimFreq, swimWave = g.swimWave, bodyScale = Mathf.Max(0.1f, bodyScale) };
            BuildPart(g.root, null, -1, 1f, 0, ctx, at, Quaternion.identity);
            return root;
        }

        static void BuildPart(PartGene p, Rigidbody parentRb, int parentIndex, float side, int depth, Ctx ctx, Vector3 worldPos, Quaternion worldRot)
        {
            if (ctx.parts >= MaxParts || depth > MaxDepth) return;
            ctx.parts++;

            Quaternion localRot = Quaternion.Euler(p.orient.x, p.orient.y * side, p.orient.z * side);
            Vector3 localPos = new Vector3(p.attach.x * side, p.attach.y, p.attach.z) * ctx.bodyScale;
            Quaternion wr = worldRot * localRot;
            Vector3 wp = worldPos + worldRot * localPos;

            var go = CreatureMeshes.MakeSphereGO("Part");   // bare ellipsoid, no collider (scaled unit sphere = ellipsoid in the same box the cube filled)
            go.transform.SetParent(ctx.root, true);
            go.transform.SetPositionAndRotation(wp, wr);
            float ey = (p.type == PartType.Surface) ? SurfaceThickness : Mathf.Max(0.12f, p.size.y);
            go.transform.localScale = new Vector3(Mathf.Max(0.12f, p.size.x), ey, Mathf.Max(0.3f, p.size.z)) * ctx.bodyScale;
            Paint(go, p.type == PartType.Surface ? new Color(0.5f, 0.72f, 0.9f) : new Color(0.55f, 0.45f, 0.4f));

            var rb = go.AddComponent<Rigidbody>();
            rb.useGravity = false; rb.linearDamping = 0.3f; rb.angularDamping = 0.8f;
            rb.maxLinearVelocity = 8f;      // hard cap: an unstable gait can wobble but never launch off the map
            rb.detectCollisions = false;    // parts don't collide (thrust comes from the drag list) -> stable + cheap
            rb.solverIterations = 4;        // non-colliding visual bodies: high solver accuracy is pure waste (was 12 -> ~3x fewer constraint iters/step; the velocity cap above bounds any joint looseness)
            Vector3 sc = go.transform.localScale;
            rb.mass = Mathf.Max(0.1f, sc.x * sc.y * sc.z * p.density);
            ctx.sw.drags.Add(new Swimmer.Drag { rb = rb, area = Mathf.Max(0.1f, sc.x * sc.z) });
            int myIndex = ctx.sw.builds.Count;
            ctx.sw.builds.Add(new PartBuild { gene = p, xf = go.transform, rb = rb, parentIndex = parentIndex, depth = depth, side = side });

            if (parentRb != null)
            {
                var hj = go.AddComponent<HingeJoint>();
                hj.connectedBody = parentRb;
                hj.autoConfigureConnectedAnchor = false;
                hj.anchor = Vector3.zero;
                hj.connectedAnchor = parentRb.transform.InverseTransformPoint(wp);
                hj.axis = Vector3.up;                                   // vertical hinge -> side-to-side undulation
                hj.useLimits = true; hj.limits = new JointLimits { min = -65f, max = 65f };
                // One coherent body wave: shared frequency, phase lagging by depth -> a tail-ward traveling wave the
                // drag turns into thrust. Frequency, wavelength, and this joint's amplitude are all EVOLVED genes, so
                // random bodies swim (with variation) and selection discovers the optimal gait -- structure, not script.
                ctx.sw.acts.Add(new Swimmer.Act { joint = hj, freq = ctx.swimFreq, phase = -depth * ctx.swimWave, amp = Mathf.Clamp(p.jAmp, 0f, 58f) });   // MIRRORS SwimEval: amplitude floor removed 2026-07-02 -> jAmp maps directly to deg (gentle cruise .. thrash)
            }

            foreach (var c in p.children)
            {
                BuildPart(c, rb, myIndex, side, depth + 1, ctx, wp, wr);
                if (c.mirror) BuildPart(c, rb, myIndex, -side, depth + 1, ctx, wp, wr);
            }
        }

        static Material _creatureMat;
        static void Paint(GameObject go, Color _ignored)   // colour now comes from OceanColony.Tint via MPB (_GuildColor)
        {
            if (_creatureMat == null)
            {
                var sh = Shader.Find("ProceduralWorld/CreatureLit") ?? Shader.Find("Universal Render Pipeline/Lit");
                _creatureMat = new Material(sh) { enableInstancing = true };   // one shared mat -> GPU-instanced parts
            }
            go.GetComponent<Renderer>().sharedMaterial = _creatureMat;
        }
    }
}
