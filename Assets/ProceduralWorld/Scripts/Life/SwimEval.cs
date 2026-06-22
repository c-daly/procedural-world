using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Measures how fast a genome's body ACTUALLY swims. It develops the genome as a real physics swimmer
    // in a far-off corner of the world, lets it swim straight for a couple of seconds under its own evolved
    // gait, and times how far it gets. That measured speed becomes the creature's locomotion in the data
    // tier -- so a body that uses its joints well reaches food sooner and out-reproduces the thrashers, and
    // good gaits get DISCOVERED by selection rather than imposed. Amortized: a small pool runs at a time,
    // a queue feeds it, offspring inherit the parent's score until they're re-measured.
    public class SwimEval : MonoBehaviour
    {
        public int poolSize = 6;
        public float window = 2.5f;          // seconds of swimming timed per genome
        public int maxQueue = 64;
        public float baseSpeed = 1.5f, speedScale = 1.2f, minSpeed = 1.5f, maxSpeed = 3f;   // GENTLE: poor swimmers keep the old stable speed (colony stays dense + watchable), good ones only edge ahead -> selection without suppression
        public Vector3 origin = new Vector3(300000f, -60f, 0f);   // far from the live ocean; eval bodies don't collide anyway

        struct Job { public BodyGenome g; public System.Action<float> cb; }
        class Slot { public Swimmer sw; public System.Action<float> cb; public Vector3 start; public float t; }
        readonly Queue<Job> queue = new Queue<Job>();
        readonly List<Slot> slots = new List<Slot>();

        // diagnostics
        int evalCount; float speedSum, speedMin = 999f, speedMax;

        public void Enqueue(BodyGenome g, System.Action<float> cb)
        {
            if (g == null || cb == null || queue.Count >= maxQueue) return;   // saturated -> this one keeps its inherited estimate
            queue.Enqueue(new Job { g = g, cb = cb });
        }

        void Update()
        {
            float dt = Time.deltaTime;
            for (int i = slots.Count - 1; i >= 0; i--)
            {
                var s = slots[i]; s.t += dt;
                if (s.t < window) continue;
                float raw = Horizontal(Center(s.sw) - s.start) / window;   // m/s the body actually covered
                s.cb(Mathf.Clamp(baseSpeed + raw * speedScale, minSpeed, maxSpeed));
                if (s.sw != null) Destroy(s.sw.gameObject);
                slots.RemoveAt(i);
                evalCount++; speedSum += raw; speedMin = Mathf.Min(speedMin, raw); speedMax = Mathf.Max(speedMax, raw);
                if (evalCount % 16 == 0) { Debug.Log($"[SWIMEVAL] {evalCount} measured | avg {speedSum / evalCount:F2}  min {speedMin:F2}  max {speedMax:F2} m/s"); speedSum = 0f; evalCount = 0; speedMin = 999f; speedMax = 0f; }
            }
            while (slots.Count < poolSize && queue.Count > 0)
            {
                var job = queue.Dequeue();
                var go = SwimmerBuilder.Develop(job.g, origin + new Vector3(slots.Count * 40f, 0f, 0f), out var sw);
                go.name = "SwimEval~";
                var rends = go.GetComponentsInChildren<Renderer>(); for (int r = 0; r < rends.Length; r++) rends[r].enabled = false;   // hidden eval body
                sw.desiredHeading = Vector3.forward;   // swim straight; we time how far it gets
                slots.Add(new Slot { sw = sw, cb = job.cb, start = Center(sw), t = 0f });
            }
        }

        static Vector3 Center(Swimmer sw)
        {
            if (sw == null) return Vector3.zero;
            Vector3 c = Vector3.zero; int n = 0;
            for (int i = 0; i < sw.drags.Count; i++) if (sw.drags[i].rb != null) { c += sw.drags[i].rb.position; n++; }
            return n > 0 ? c / n : sw.transform.position;
        }
        static float Horizontal(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    }
}
