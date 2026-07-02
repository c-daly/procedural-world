using NUnit.Framework;
using UnityEngine;

namespace ProceduralWorld.Life.Tests
{
    // SP1 Wave 1 (embodiment foundation): config knobs + embody-everyone coverage + always-on analytics toggle.
    // EditMode-only, no play mode. The smallWorld tuple is applied in OceanColony.Start (not exercised here) so
    // these read defaults; the flag-off golden safety is a USER-RUN step in the plan.
    public class Sp1FoundationTests
    {
        [Test]
        public void SmallWorld_DefaultsOff_FieldRes256()
        {
            var go = new GameObject("colony");
            var c = go.AddComponent<OceanColony>();
            Assert.IsFalse(c.smallWorld, "smallWorld must default OFF so the legacy golden stays valid");
            Assert.AreEqual(256, c.fieldRes, "fieldRes must default to the legacy 256 grid");
            Object.DestroyImmediate(go);
        }
    }
}
