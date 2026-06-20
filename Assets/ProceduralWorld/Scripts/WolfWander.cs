using UnityEngine;

namespace ProceduralWorld
{
    /// <summary>
    /// Simple terrain-aware wander: pick a nearby point, walk to it, pause/idle, repeat.
    /// Drives a "Speed" float on the Animator (0 = idle, 1 = walk) and keeps feet on the
    /// procedural ground by sampling the world height each frame.
    /// </summary>
    public class WolfWander : MonoBehaviour
    {
        public float speed = 2.0f;
        public float turnSpeed = 130f;
        public float wanderRadius = 26f;

        WorldSampler sampler;
        Animator anim;
        Vector3 target;
        float timer;
        bool walking;
        float footOffset;

        void Start()
        {
            sampler = new WorldSampler(new WorldSettings());
            anim = GetComponentInChildren<Animator>();

            // Offset so the model's feet (not its pivot) rest on the ground.
            var rends = GetComponentsInChildren<Renderer>();
            if (rends.Length > 0)
            {
                Bounds b = rends[0].bounds;
                for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
                footOffset = transform.position.y - b.min.y;
            }
            Repick();
        }

        void Repick()
        {
            walking = Random.value > 0.35f;
            timer = walking ? Random.Range(3f, 7f) : Random.Range(2f, 5f);
            if (walking)
            {
                Vector2 r = Random.insideUnitCircle.normalized * Random.Range(8f, wanderRadius);
                target = new Vector3(transform.position.x + r.x, 0f, transform.position.z + r.y);
            }
            if (anim) anim.SetFloat("Speed", walking ? 1f : 0f);
        }

        void Update()
        {
            timer -= Time.deltaTime;
            if (walking)
            {
                Vector3 dir = target - transform.position; dir.y = 0f;
                if (dir.sqrMagnitude > 1.2f)
                {
                    var look = Quaternion.LookRotation(dir.normalized);
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, look, turnSpeed * Time.deltaTime);
                    transform.position += transform.forward * speed * Time.deltaTime;
                }
                else timer = 0f;
            }
            if (timer <= 0f) Repick();

            if (sampler == null) { var iw = FindFirstObjectByType<InfiniteWorld>(); if (iw != null) sampler = iw.Sampler; if (sampler == null) return; }
            var p = transform.position;
            p.y = sampler.HeightAt(p.x, p.z) + footOffset;
            transform.position = p;
        }
    }
}
