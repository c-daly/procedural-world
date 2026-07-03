using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace ProceduralWorld.Life.Tests
{
    // SP3 P2: the uniform-grid neighbour index is pure + deterministic -> EditMode-testable in isolation.
    public class SpatialHashTests
    {
        static Ent E(int id, Vector3 p) => new Ent { id = id, pos = p };

        [Test]
        public void Query_returns_only_points_within_radius()
        {
            var pop = new List<Ent> { E(0, Vector3.zero), E(1, new Vector3(5, 0, 0)), E(2, new Vector3(50, 0, 0)) };
            var hash = new SpatialHash(cellSize: 10f, expectedCount: pop.Count);
            hash.Build(pop);
            var buf = new int[8];
            int n = hash.Query(Vector3.zero, radius: 10f, buf);
            var got = new HashSet<int>(); for (int k = 0; k < n; k++) got.Add(pop[buf[k]].id);
            Assert.IsTrue(got.Contains(0) && got.Contains(1), "near points found");
            Assert.IsFalse(got.Contains(2), "far point excluded");
        }

        [Test]
        public void Query_is_order_independent_on_rebuild()
        {
            var a = new List<Ent> { E(0, Vector3.zero), E(1, new Vector3(3, 0, 0)) };
            var b = new List<Ent> { E(1, new Vector3(3, 0, 0)), E(0, Vector3.zero) };   // same set, different list order
            var h1 = new SpatialHash(10f, 2); h1.Build(a);
            var h2 = new SpatialHash(10f, 2); h2.Build(b);
            var buf1 = new int[8]; var buf2 = new int[8];
            int n1 = h1.Query(Vector3.zero, 10f, buf1);
            int n2 = h2.Query(Vector3.zero, 10f, buf2);
            var ids1 = new HashSet<int>(); for (int k = 0; k < n1; k++) ids1.Add(a[buf1[k]].id);
            var ids2 = new HashSet<int>(); for (int k = 0; k < n2; k++) ids2.Add(b[buf2[k]].id);
            Assert.That(ids1, Is.EquivalentTo(ids2), "same neighbour id-set regardless of list order");   // set-equivalence, NOT ordered AreEqual (HashSet enumeration order varies with insertion order)
        }
    }
}
