using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // ---- GENOME (extensible) ---------------------------------------------------------------
    // A wing is a flat plate attached to the body. The genome is a structure that can grow new
    // fields/part-types later without breaking anyone downstream.
    [System.Serializable]
    public class WingGene
    {
        public Vector3 attach = new Vector3(0.5f, 0f, 0.3f); // local position on the body (x mirrored)
        public Vector2 size = new Vector2(1.4f, 0.5f);       // span (x) by chord (z)
        public float dihedral = 5f;   // deg, tilt up/down (mirrored)
        public float sweep = 0f;      // deg, swept back (mirrored)
        public float incidence = 4f;  // deg, angle of attack baked into the wing
        public bool mirror = true;    // bilateral pair

        public WingGene Clone() => new WingGene { attach = attach, size = size, dihedral = dihedral, sweep = sweep, incidence = incidence, mirror = mirror };
    }

    [System.Serializable]
    public class GliderGenome
    {
        public Vector3 bodySize = new Vector3(0.4f, 0.3f, 1.4f);
        public float density = 4f;
        public List<WingGene> wings = new List<WingGene>();
        // later: legs, more surface types, joints, control... none of which break this.

        public GliderGenome Clone()
        {
            var g = new GliderGenome { bodySize = bodySize, density = density, wings = new List<WingGene>() };
            foreach (var w in wings) g.wings.Add(w.Clone());
            return g;
        }

        static float F(System.Random r) => (float)r.NextDouble();
        static float J(System.Random r, float a) => (float)(r.NextDouble() - 0.5) * 2f * a;

        public static GliderGenome Random(System.Random r)
        {
            var g = new GliderGenome
            {
                bodySize = new Vector3(0.3f + 0.3f * F(r), 0.2f + 0.2f * F(r), 0.9f + 1.1f * F(r)),
                density = 3f + 4f * F(r),
                wings = new List<WingGene>()
            };
            int n = 1 + r.Next(3);
            for (int i = 0; i < n; i++) g.wings.Add(RandomWing(r));
            return g;
        }

        static WingGene RandomWing(System.Random r) => new WingGene
        {
            attach = new Vector3(0.3f + 0.5f * F(r), -0.1f + 0.3f * F(r), -0.8f + 1.6f * F(r)),
            size = new Vector2(0.6f + 1.4f * F(r), 0.3f + 0.5f * F(r)),
            dihedral = -5f + 15f * F(r), sweep = -12f + 24f * F(r), incidence = -2f + 8f * F(r), mirror = true
        };

        public GliderGenome Mutate(System.Random r, float rate)
        {
            var g = Clone();
            g.bodySize = new Vector3(
                Mathf.Clamp(g.bodySize.x + J(r, rate), 0.2f, 0.8f),
                Mathf.Clamp(g.bodySize.y + J(r, rate), 0.15f, 0.5f),
                Mathf.Clamp(g.bodySize.z + J(r, rate * 1.5f), 0.6f, 2.2f));
            g.density = Mathf.Clamp(g.density + J(r, rate * 4f), 1.5f, 9f);
            foreach (var w in g.wings)
            {
                w.attach += new Vector3(J(r, rate), J(r, rate * 0.6f), J(r, rate * 1.5f));
                w.attach = new Vector3(Mathf.Clamp(w.attach.x, 0.15f, 1.0f), Mathf.Clamp(w.attach.y, -0.3f, 0.4f), Mathf.Clamp(w.attach.z, -1.1f, 1.1f));
                w.size = new Vector2(Mathf.Clamp(w.size.x + J(r, rate * 1.5f), 0.3f, 2.4f), Mathf.Clamp(w.size.y + J(r, rate), 0.2f, 1.0f));
                w.dihedral = Mathf.Clamp(w.dihedral + J(r, rate * 20f), -25f, 35f);
                w.sweep = Mathf.Clamp(w.sweep + J(r, rate * 20f), -35f, 35f);
                w.incidence = Mathf.Clamp(w.incidence + J(r, rate * 12f), -8f, 12f);
            }
            if (r.NextDouble() < 0.12 && g.wings.Count < 5) g.wings.Add(RandomWing(r));     // structural: gain a surface
            if (r.NextDouble() < 0.08 && g.wings.Count > 1) g.wings.RemoveAt(r.Next(g.wings.Count)); // or lose one
            return g;
        }
    }

    // A flat aero surface, stored in BODY-LOCAL space (constant while the body is rigid).
    public struct AeroSurface { public Vector3 localPos, localNormal; public float area; }

    // ---- DEVELOPMENT: genome -> physical body ---------------------------------------------
    public static class GliderBuilder
    {
        public static GameObject Develop(GliderGenome g, out List<AeroSurface> surfaces)
        {
            surfaces = new List<AeroSurface>();
            var root = new GameObject("Glider");

            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body"; body.transform.SetParent(root.transform, false);
            body.transform.localScale = g.bodySize;
            Paint(body, new Color(0.55f, 0.4f, 0.3f));

            foreach (var w in g.wings)
            {
                AddWing(root.transform, w, +1f, surfaces);
                if (w.mirror) AddWing(root.transform, w, -1f, surfaces);
            }

            var rb = root.AddComponent<Rigidbody>();
            rb.useGravity = true;
            rb.mass = Mathf.Max(0.2f, g.bodySize.x * g.bodySize.y * g.bodySize.z * g.density);
            rb.angularDamping = 2.5f;   // pitch damping — keeps it from tumbling into a loop
            return root;
        }

        static void AddWing(Transform root, WingGene w, float side, List<AeroSurface> surfaces)
        {
            var wing = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wing.name = "Wing"; wing.transform.SetParent(root, false);
            Vector3 pos = new Vector3(w.attach.x * side, w.attach.y, w.attach.z);
            wing.transform.localPosition = pos;
            wing.transform.localRotation = Quaternion.Euler(w.incidence, w.sweep * side, w.dihedral * side);
            wing.transform.localScale = new Vector3(w.size.x, 0.04f, w.size.y);
            Paint(wing, new Color(0.72f, 0.74f, 0.82f));

            Vector3 localNormal = (wing.transform.localRotation * Vector3.up).normalized;
            surfaces.Add(new AeroSurface { localPos = pos, localNormal = localNormal, area = w.size.x * w.size.y });
        }

        static readonly Dictionary<Color, Material> _matCache = new Dictionary<Color, Material>();
        static void Paint(GameObject go, Color c)
        {
            if (!_matCache.TryGetValue(c, out var m))
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = c };
                _matCache[c] = m;
            }
            go.GetComponent<Renderer>().sharedMaterial = m;
        }
    }

    // ---- AERO: a force provider. PhysX has no air, so we add lift + drag per surface. ------
    public class AeroForce : MonoBehaviour
    {
        public List<AeroSurface> surfaces;
        public float airDensity = 1.0f, liftCoef = 0.5f, dragCoef = 0.02f;
        Rigidbody rb;
        void Awake() { rb = GetComponent<Rigidbody>(); }
        void FixedUpdate() { Step(); }   // interactive mode

        // Called once per physics step. In batch evaluation we drive this manually (Physics.Simulate),
        // since FixedUpdate doesn't fire under SimulationMode.Script.
        public void Step()
        {
            if (rb == null) rb = GetComponent<Rigidbody>();
            if (rb == null || surfaces == null) return;
            foreach (var s in surfaces)
            {
                Vector3 wp = transform.TransformPoint(s.localPos);
                Vector3 n  = transform.TransformDirection(s.localNormal);
                Vector3 v  = rb.GetPointVelocity(wp);
                float speed = v.magnitude;
                if (speed < 0.05f) continue;
                float vn = Vector3.Dot(v, n);                                   // air hitting the face
                Vector3 lift = -airDensity * s.area * liftCoef * vn * speed * n; // ~ q*A*sin(aoa), normal to plate
                Vector3 drag = -airDensity * s.area * dragCoef * speed * v;      // opposes motion
                rb.AddForceAtPosition(lift + drag, wp);
            }
        }
    }

    // ---- HARNESS: drop one creature, see if its FORM makes it glide. ------------------------
    public class GliderLab : MonoBehaviour
    {
        public float dropHeight = 60f, launchSpeed = 11f;
        GameObject glider; Vector3 startPos; float t0, logT; bool landed;

        void Start()
        {
            Bootstrap();
            var genome = LoadGenome();
            glider = GliderBuilder.Develop(genome, out var surfaces);
            glider.transform.position = new Vector3(0f, dropHeight, 0f);
            var aero = glider.AddComponent<AeroForce>(); aero.surfaces = surfaces;
            var rb = glider.GetComponent<Rigidbody>();
            rb.linearVelocity = new Vector3(0f, 0f, launchSpeed);
            startPos = glider.transform.position; t0 = Time.time; landed = false;
            Debug.Log($"[GLIDE] launched: mass={rb.mass:F2} surfaces={surfaces.Count} from y={dropHeight}");
        }

        void FixedUpdate()
        {
            if (glider == null || landed) return;
            var rbb = glider.GetComponent<Rigidbody>();
            if (Time.time - logT >= 0.5f)
            {
                logT = Time.time;
                Vector3 vv = rbb.linearVelocity;
                Debug.Log($"[GLIDET] t={Time.time - t0:F1} y={glider.transform.position.y:F1} vFwd={vv.z:F1} vUp={vv.y:F1} pitch={Mathf.DeltaAngle(0, glider.transform.eulerAngles.x):F0}");
            }
            float y = glider.transform.position.y;
            if (y <= 1.2f || Time.time - t0 > 25f)
            {
                landed = true;
                Vector3 d = glider.transform.position - startPos;
                float horiz = new Vector2(d.x, d.z).magnitude;
                float airtime = Time.time - t0;
                Debug.Log($"[GLIDE] landed: horizontal={horiz:F1}m airtime={airtime:F1}s glideRatio={horiz / Mathf.Max(1f, dropHeight):F2}");
            }
        }

        // Prefer the evolved champion if the GA has saved one; otherwise the hand-built default.
        GliderGenome LoadGenome()
        {
            string p = Path.Combine(Application.dataPath, "..", "Temp", "best_glider.json");
            if (File.Exists(p))
            {
                var g = JsonUtility.FromJson<GliderGenome>(File.ReadAllText(p));
                if (g != null && g.wings != null && g.wings.Count > 0) { Debug.Log($"[GLIDE] loaded evolved champion ({g.wings.Count} wings)"); return g; }
            }
            return DefaultGlider();
        }

        GliderGenome DefaultGlider() => new GliderGenome
        {
            bodySize = new Vector3(0.4f, 0.3f, 1.4f),
            density = 4f,
            wings = new List<WingGene>
            {
                new WingGene { attach = new Vector3(0.6f, 0.05f, 0.05f), size = new Vector2(1.7f, 0.6f), dihedral = 6f, incidence = 2f },  // main wings (near CoM for pitch stability)
                new WingGene { attach = new Vector3(0.35f, 0.12f, -0.7f), size = new Vector2(0.7f, 0.4f), dihedral = 0f, incidence = 5f }, // tail stabilizer (nose-down trim)
            }
        };

        void Bootstrap()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground"; ground.transform.localScale = new Vector3(40, 1, 40);
            var gm = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.35f, 0.5f, 0.3f) };
            ground.GetComponent<Renderer>().sharedMaterial = gm;

            if (FindFirstObjectByType<Light>() == null)
            {
                var l = new GameObject("Sun").AddComponent<Light>();
                l.type = LightType.Directional; l.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            }
            if (Camera.main == null)
            {
                var c = new GameObject("Cam") { tag = "MainCamera" }.AddComponent<Camera>();
                c.transform.position = new Vector3(-16f, 9f, 12f);
                c.transform.rotation = Quaternion.Euler(14f, 55f, 0f);
            }
        }
    }
}
