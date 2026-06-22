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

    [System.Serializable]
    public class BodyGenome
    {
        public PartGene root = new PartGene();
        public float swimFreq = 1f;   // body-level swimming frequency (Hz) -- one coherent rhythm for the whole body
        public float swimWave = 1f;   // phase lag per body segment (rad) -- sets the traveling wave's wavelength

        public BodyGenome Clone() => new BodyGenome { root = root.Clone(), swimFreq = swimFreq, swimWave = swimWave };

        static float F(System.Random r) => (float)r.NextDouble();
        static float J(System.Random r, float a) => (float)(r.NextDouble() - 0.5) * 2f * a;

        // ---- a random initial creature: a core segment + a few parts, kept small ----
        public static BodyGenome Random(System.Random r)
        {
            var g = new BodyGenome
            {
                swimFreq = 0.5f + 1.5f * F(r),   // born with a coherent wave -> random bodies actually swim, with variation
                swimWave = 0.4f + 1.6f * F(r),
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

        static void EnsureMouth(BodyGenome g, System.Random r)
        {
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

        // Mass without building any GameObjects -- mirrors CreatureBuilder.BuildSubtree exactly
        // (same scale clamps, SurfaceThickness, part/depth caps, mirroring). The data tier needs this.
        public float EstimateMass()
        {
            int parts = 0;
            return Mathf.Max(0.2f, MassWalk(root, 0, ref parts));
        }

        static float MassWalk(PartGene p, int depth, ref int parts)
        {
            if (parts >= 28 || depth > 6) return 0f;
            parts++;
            float ey = (p.type == PartType.Surface) ? 0.04f : Mathf.Max(0.08f, p.size.y);
            float m = Mathf.Max(0.08f, p.size.x) * ey * Mathf.Max(0.2f, p.size.z) * 4f;   // fixed density: mass tracks SIZE, so shrinking is visible
            foreach (var c in p.children)
            {
                m += MassWalk(c, depth + 1, ref parts);
                if (c.mirror) m += MassWalk(c, depth + 1, ref parts);
            }
            return m;
        }

        // Total feeding/photosynthetic SURFACE -- the area of the flat plates. Light and filter-feeding
        // scale with this (area, L^2), while mass/upkeep scales with volume (L^3): big-and-flat wins.
        public float SurfaceArea()
        {
            int parts = 0;
            return AreaWalk(root, 0, ref parts);
        }

        static float AreaWalk(PartGene p, int depth, ref int parts)
        {
            if (parts >= 28 || depth > 6) return 0f;
            parts++;
            float a = (p.type == PartType.Surface) ? Mathf.Max(0.2f, p.size.x) * Mathf.Max(0.2f, p.size.z) : 0f;
            foreach (var c in p.children)
            {
                a += AreaWalk(c, depth + 1, ref parts);
                if (c.mirror) a += AreaWalk(c, depth + 1, ref parts);
            }
            return a;
        }

        // Total mouth gape -- only parts flagged as Intake ports feed. An animal eats through mouths, not skin.
        public float IntakeCapacity()
        {
            int parts = 0;
            return IntakeWalk(root, 0, ref parts);
        }
        static float IntakeWalk(PartGene p, int depth, ref int parts)
        {
            if (parts >= 28 || depth > 6) return 0f;
            parts++;
            float m = (p.port == PortMode.Intake) ? Mathf.Max(0.1f, p.size.x) * Mathf.Max(0.1f, p.size.z) : 0f;
            foreach (var c in p.children) { m += IntakeWalk(c, depth + 1, ref parts); if (c.mirror) m += IntakeWalk(c, depth + 1, ref parts); }
            return m;
        }

        // Solid, armored bulk -- only thick Segment parts count (thin Surface plates give no protection), weighted
        // by density. This is what resists predation; a tissue-thin sheet has almost none.
        public float Bulk()
        {
            int parts = 0;
            return BulkWalk(root, 0, ref parts);
        }
        static float BulkWalk(PartGene p, int depth, ref int parts)
        {
            if (parts >= 28 || depth > 6) return 0f;
            parts++;
            float b = (p.type == PartType.Segment) ? Mathf.Max(0.08f, p.size.x) * Mathf.Max(0.08f, p.size.y) * Mathf.Max(0.2f, p.size.z) * p.density : 0f;
            foreach (var c in p.children) { b += BulkWalk(c, depth + 1, ref parts); if (c.mirror) b += BulkWalk(c, depth + 1, ref parts); }
            return b;
        }

        // Volume-weighted average density -- gas-filled bodies float and implode; solid ones sink and resist crush.
        public float AvgDensity()
        {
            int parts = 0; float vd = 0f, v = 0f;
            DensityWalk(root, 0, ref parts, ref vd, ref v);
            return v > 1e-4f ? vd / v : 4f;
        }

        static void DensityWalk(PartGene p, int depth, ref int parts, ref float vd, ref float v)
        {
            if (parts >= 28 || depth > 6) return;
            parts++;
            float ey = (p.type == PartType.Surface) ? 0.04f : Mathf.Max(0.08f, p.size.y);
            float vol = Mathf.Max(0.08f, p.size.x) * ey * Mathf.Max(0.2f, p.size.z);
            vd += vol * p.density; v += vol;
            foreach (var c in p.children) { DensityWalk(c, depth + 1, ref parts, ref vd, ref v); if (c.mirror) DensityWalk(c, depth + 1, ref parts, ref vd, ref v); }
        }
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

        class Ctx { public Transform root; public List<AeroSurface> surfaces; public int parts; }

        public static GameObject Develop(BodyGenome g, out List<AeroSurface> surfaces) => Develop(g, out surfaces, out _);

        public static GameObject Develop(BodyGenome g, out List<AeroSurface> surfaces, out int builtParts)
        {
            surfaces = new List<AeroSurface>();
            var root = new GameObject("Creature");
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var rb = root.AddComponent<Rigidbody>();
            rb.useGravity = true;
            rb.angularDamping = 2.5f;

            var ctx = new Ctx { root = root.transform, surfaces = surfaces, parts = 0 };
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
