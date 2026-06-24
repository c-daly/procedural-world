using UnityEngine;

namespace ProceduralWorld.Life
{
    // A brief "kill" pop at a NEAR-FIELD predation event: a sphere that scales 0 -> max -> 0 over its
    // lifetime then deactivates. Pooled + round-robined by OceanColony; self-animating, and does zero
    // per-frame work while idle (inactive GameObjects don't tick Update).
    public class HuntFlash : MonoBehaviour
    {
        public float life = 0.35f, maxScale = 1.2f;
        float age = -1f;   // <0 == idle
        Transform xf;

        void Awake() { xf = transform; }

        public void Pop(Vector3 pos)
        {
            if (xf == null) xf = transform;
            xf.position = pos;
            xf.localScale = Vector3.zero;
            age = 0f;
            gameObject.SetActive(true);
        }

        void Update()
        {
            if (age < 0f) return;
            age += Time.deltaTime;
            if (age >= life) { age = -1f; gameObject.SetActive(false); return; }
            float s = Mathf.Sin(age / life * Mathf.PI) * maxScale;   // 0 -> max -> 0 (a quick pop)
            xf.localScale = new Vector3(s, s, s);
        }
    }
}
