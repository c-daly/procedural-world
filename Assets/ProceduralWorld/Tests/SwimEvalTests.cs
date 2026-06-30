using NUnit.Framework;
using UnityEngine;

namespace ProceduralWorld.Life.Tests
{
    // EditMode litmus for the standalone EBT swim-evaluation module (SwimEval). Pure functions, no
    // GameObjects, no scene -- the same fakes-only precedent as ColonyAvatarsSyncTests. The physics
    // reference is docs/superpowers/plans/2026-06-29-form-is-function-movement-design.md (v2/EBT).
    public class SwimEvalTests
    {
        // ---------- genome builders ----------

        static PartGene Seg(Vector3 size, float density, Vector3 attach, float jAmp = 0f)
            => new PartGene { type = PartType.Segment, size = size, density = density, attach = attach, orient = Vector3.zero, mirror = false, jAmp = jAmp };

        // A straight 3-segment axial chain along +z: root -> child -> grandchild. No rotation, no mirror,
        // so the body-frame positions are exact sums along z -- easy to verify against BuildPart by hand.
        static BodyGenome AxialChain(float swimFreq = 1f, float swimWave = 1f)
        {
            var g = new BodyGenome { swimFreq = swimFreq, swimWave = swimWave };
            g.root = Seg(new Vector3(0.4f, 0.3f, 0.6f), 4f, Vector3.zero);
            var child = Seg(new Vector3(0.3f, 0.25f, 0.5f), 4f, new Vector3(0f, 0f, 0.5f), jAmp: 10f);
            var grand = Seg(new Vector3(0.2f, 0.2f, 0.4f), 4f, new Vector3(0f, 0f, 0.5f), jAmp: 0f);
            child.children.Add(grand);
            g.root.children.Add(child);
            return g;
        }

        // =====================================================================================
        // TASK 1 -- geometry reconstruction, clamps, tail identification, determinism, Lamb tensor
        // =====================================================================================

        [Test]
        public void Reconstruct_axial_chain_matches_BuildPart_placement_and_clamps()
        {
            var segs = SwimEval.ReconstructForTest(AxialChain(), out int tail);

            Assert.AreEqual(3, segs.Length, "DFS over root->child->grandchild yields 3 segments");

            // positions: identity rotations, attach summed along +z (== BuildPart wp at bodyScale=1).
            Assert.That(segs[0].restPos, Is.EqualTo(new Vector3(0f, 0f, 0f)).Using(Vec()));
            Assert.That(segs[1].restPos, Is.EqualTo(new Vector3(0f, 0f, 0.5f)).Using(Vec()));
            Assert.That(segs[2].restPos, Is.EqualTo(new Vector3(0f, 0f, 1.0f)).Using(Vec()));
            foreach (var s in segs)
                Assert.That(Quaternion.Angle(s.restRot, Quaternion.identity), Is.LessThan(1e-3f), "axial chain stays unrotated");

            // semi-axes = clamped(sc)/2. root sc=(0.4,0.3,0.6); none clamp here.
            Assert.That(segs[0].a, Is.EqualTo(0.20f).Within(1e-5f));
            Assert.That(segs[0].b, Is.EqualTo(0.15f).Within(1e-5f));
            Assert.That(segs[0].c, Is.EqualTo(0.30f).Within(1e-5f));
            // box inertial mass matches live rb.mass = max(0.1, sc.x*sc.y*sc.z*density).
            Assert.That(segs[0].mass, Is.EqualTo(0.4f * 0.3f * 0.6f * 4f).Within(1e-5f));

            // joints: root has none (amp 0); children carry a hinge with amp = clamp(jAmp+20,32,58).
            Assert.IsFalse(segs[0].hasJoint);
            Assert.AreEqual(0f, segs[0].ampDeg);
            Assert.IsTrue(segs[1].hasJoint);
            Assert.That(segs[1].ampDeg, Is.EqualTo(Mathf.Clamp(10f + 20f, 32f, 58f)).Within(1e-5f)); // = 32
            Assert.That(segs[2].ampDeg, Is.EqualTo(Mathf.Clamp(0f + 20f, 32f, 58f)).Within(1e-5f));  // = 32
            // phase lags tail-ward: phase = -depth * swimWave (swimWave = 1).
            Assert.That(segs[1].phase, Is.EqualTo(-1f).Within(1e-5f));
            Assert.That(segs[2].phase, Is.EqualTo(-2f).Within(1e-5f));

            // trailing edge = posterior-most segment (largest +z) = the grandchild, index 2.
            Assert.AreEqual(2, tail);
            Assert.IsTrue(segs[2].isTail);
            Assert.IsFalse(segs[0].isTail);
            Assert.IsFalse(segs[1].isTail);
        }

        [Test]
        public void Reconstruct_applies_physics_clamps_to_tiny_and_surface_parts()
        {
            var g = new BodyGenome { swimFreq = 1f, swimWave = 1f };
            // tiny segment: x,y below 0.12 and z below 0.3 -> all clamp up.
            g.root = Seg(new Vector3(0.05f, 0.05f, 0.1f), 4f, Vector3.zero);
            // a thin Surface child: y is forced to SurfaceThickness 0.1 regardless of size.y.
            var surf = new PartGene { type = PartType.Surface, size = new Vector3(0.05f, 0.5f, 0.05f), density = 2f, attach = new Vector3(0f, 0f, 0.4f) };
            g.root.children.Add(surf);
            var segs = SwimEval.ReconstructForTest(g, out _);

            // root clamps: scx=0.12, scy=0.12, scz=0.3 -> a=0.06,b=0.06,c=0.15
            Assert.That(segs[0].a, Is.EqualTo(0.06f).Within(1e-5f));
            Assert.That(segs[0].b, Is.EqualTo(0.06f).Within(1e-5f));
            Assert.That(segs[0].c, Is.EqualTo(0.15f).Within(1e-5f));
            // surface: ey = SurfaceThickness 0.1 -> b = 0.05; x clamps to 0.12 -> a=0.06; z clamps to 0.3 -> c=0.15
            Assert.That(segs[1].b, Is.EqualTo(0.05f).Within(1e-5f));
            Assert.That(segs[1].a, Is.EqualTo(0.06f).Within(1e-5f));
            Assert.That(segs[1].c, Is.EqualTo(0.15f).Within(1e-5f));
        }

        [Test]
        public void Tail_is_chosen_by_max_z_not_by_dfs_order()
        {
            // root with two children: childA reaches far +z, childB (built later) is near. Tail must be A.
            var g = new BodyGenome { swimFreq = 1f, swimWave = 1f };
            g.root = Seg(new Vector3(0.4f, 0.3f, 0.6f), 4f, Vector3.zero);
            var childA = Seg(new Vector3(0.3f, 0.25f, 0.5f), 4f, new Vector3(0f, 0f, 1.0f));
            var childB = Seg(new Vector3(0.3f, 0.25f, 0.5f), 4f, new Vector3(0f, 0f, 0.2f));
            g.root.children.Add(childA);   // DFS index 1, z = 1.0
            g.root.children.Add(childB);   // DFS index 2, z = 0.2
            var segs = SwimEval.ReconstructForTest(g, out int tail);
            Assert.AreEqual(3, segs.Length);
            Assert.AreEqual(1, tail, "trailing edge is the posterior-most (max +z) segment, not the last DFS node");
        }

        [Test]
        public void Mirror_doubles_the_mirrored_subtree()
        {
            var g = new BodyGenome { swimFreq = 1f, swimWave = 1f };
            g.root = Seg(new Vector3(0.4f, 0.3f, 0.6f), 4f, Vector3.zero);
            var fin = new PartGene { type = PartType.Surface, size = new Vector3(0.6f, 0.04f, 0.4f), density = 2f, attach = new Vector3(0.3f, 0f, 0.3f), mirror = true };
            g.root.children.Add(fin);
            var segs = SwimEval.ReconstructForTest(g, out _);
            // root + fin(side +1) + fin(side -1) = 3, and the mirror flips attach.x sign.
            Assert.AreEqual(3, segs.Length);
            Assert.That(segs[1].restPos.x, Is.GreaterThan(0f));
            Assert.That(segs[2].restPos.x, Is.LessThan(0f));
            Assert.That(segs[1].restPos.x, Is.EqualTo(-segs[2].restPos.x).Within(1e-5f));
        }

        [Test]
        public void Reconstruction_is_bit_identical_across_runs()
        {
            var g = AxialChain(1.3f, 0.9f);
            var a = SwimEval.ReconstructForTest(g, out int ta);
            var b = SwimEval.ReconstructForTest(g, out int tb);
            Assert.AreEqual(ta, tb);
            Assert.AreEqual(a.Length, b.Length);
            for (int i = 0; i < a.Length; i++)
            {
                Assert.AreEqual(a[i].restPos, b[i].restPos);     // exact (bit-identical) float equality
                Assert.AreEqual(a[i].restRot, b[i].restRot);
                Assert.AreEqual(a[i].maX, b[i].maX);
                Assert.AreEqual(a[i].maY, b[i].maY);
                Assert.AreEqual(a[i].maZ, b[i].maZ);
                Assert.AreEqual(a[i].volume, b[i].volume);
                Assert.AreEqual(a[i].mass, b[i].mass);
            }
        }

        [Test]
        public void LambK_sphere_is_half_on_every_axis()
        {
            SwimEval.LambKForTest(1f, 1f, 1f, out float kx, out float ky, out float kz);
            Assert.That(kx, Is.EqualTo(0.5f).Within(1e-3f));
            Assert.That(ky, Is.EqualTo(0.5f).Within(1e-3f));
            Assert.That(kz, Is.EqualTo(0.5f).Within(1e-3f));
        }

        [Test]
        public void LambK_prolate_matches_lamb_table_and_slender_limit()
        {
            // 2:1 prolate spheroid (a=b=1, c=2): Lamb's table -> transverse ~0.70, axial ~0.21.
            SwimEval.LambKForTest(1f, 1f, 2f, out float kx2, out float ky2, out float kz2);
            Assert.That(kx2, Is.EqualTo(0.704f).Within(0.02f));
            Assert.That(ky2, Is.EqualTo(0.704f).Within(0.02f));
            Assert.That(kz2, Is.EqualTo(0.210f).Within(0.02f));
            Assert.That(kz2, Is.LessThan(kx2), "axial added mass is far smaller than transverse for a slender body");

            // more slender (c=10): transverse -> ~1, axial -> ~0.
            SwimEval.LambKForTest(1f, 1f, 10f, out float kx10, out float ky10, out float kz10);
            Assert.That(kx10, Is.GreaterThan(0.9f));
            Assert.That(kz10, Is.LessThan(0.1f));
            Assert.That(kx10, Is.GreaterThan(kx2), "transverse k grows toward 1 as the body slims");
        }

        // ---------- comparers ----------
        static System.Collections.Generic.IEqualityComparer<Vector3> Vec() => new VecCmp();
        sealed class VecCmp : System.Collections.Generic.IEqualityComparer<Vector3>
        {
            public bool Equals(Vector3 x, Vector3 y) => (x - y).sqrMagnitude < 1e-8f;
            public int GetHashCode(Vector3 v) => 0;
        }
    }
}
