using UnityEngine;
using UnityEngine.InputSystem;

namespace ProceduralWorld
{
    /// <summary>
    /// Minimal first-person controller built on the new Input System (direct device polling,
    /// so it needs no .inputactions asset). WASD to move, mouse to look, Shift to sprint,
    /// Space to jump, Esc to toggle the cursor lock.
    ///
    /// The vertical floor is clamped directly to the terrain height function, so the player
    /// can never fall through chunks that haven't finished building their colliders yet.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class FirstPersonController : MonoBehaviour
    {
        public float moveSpeed   = 7f;
        public float sprintSpeed = 14f;
        public float jumpHeight  = 1.5f;
        public float gravity     = -20f;
        public float lookSpeed   = 0.08f;
        public float pitchLimit  = 89f;
        public float eyeHeight   = 2.6f;
        public Transform cam;

        [Header("Terraforming")]
        public float digRadius = 3f;
        public float digSpeed  = 14f;
        public float digReach  = 10f;

        CharacterController cc;
        InfiniteWorld world;
        float pitch;
        float verticalVelocity;

        void Start()
        {
            cc = GetComponent<CharacterController>();
            if (cam == null && Camera.main != null) cam = Camera.main.transform;
            if (cam != null) cam.localPosition = new Vector3(0f, eyeHeight, 0f);
            world = FindFirstObjectByType<InfiniteWorld>();
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        void Update()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (kb == null) return;

            // Look
            if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
            {
                Vector2 d = mouse.delta.ReadValue() * lookSpeed;
                transform.Rotate(0f, d.x, 0f);
                pitch = Mathf.Clamp(pitch - d.y, -pitchLimit, pitchLimit);
                if (cam != null) cam.localEulerAngles = new Vector3(pitch, 0f, 0f);
            }

            // Ground height from the terrain function (always available, instantly).
            float waterLine = world != null ? world.seaLevelY : 0f;
            float ground = world != null ? world.Sampler.HeightAt(transform.position.x, transform.position.z) : 0f;
            ground = Mathf.Max(ground, waterLine - 0.4f); // don't sink below the water surface
            bool grounded = transform.position.y <= ground + 0.15f;

            // Move (relative to body yaw only)
            float ix = (kb.aKey.isPressed ? -1f : 0f) + (kb.dKey.isPressed ? 1f : 0f);
            float iz = (kb.sKey.isPressed ? -1f : 0f) + (kb.wKey.isPressed ? 1f : 0f);
            Vector3 move = transform.right * ix + transform.forward * iz;
            if (move.sqrMagnitude > 1f) move.Normalize();

            float speed = kb.leftShiftKey.isPressed ? sprintSpeed : moveSpeed;

            if (grounded)
            {
                if (verticalVelocity < 0f) verticalVelocity = 0f;
                if (kb.spaceKey.wasPressedThisFrame)
                    verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
            }
            verticalVelocity += gravity * Time.deltaTime;

            Vector3 velocity = move * speed;
            velocity.y = verticalVelocity;
            cc.Move(velocity * Time.deltaTime);

            // Hard floor: never sink below the terrain surface (or the water surface).
            ground = world != null ? world.Sampler.HeightAt(transform.position.x, transform.position.z) : 0f;
            ground = Mathf.Max(ground, waterLine - 0.4f);
            if (transform.position.y < ground)
            {
                Vector3 p = transform.position;
                p.y = ground;
                transform.position = p;
                if (verticalVelocity < 0f) verticalVelocity = 0f;
            }

            // Dig / raise terrain (left = dig, right = raise)
            if (world != null && cam != null && mouse != null && Cursor.lockState == CursorLockMode.Locked)
            {
                bool dig = mouse.leftButton.isPressed;
                bool raise = mouse.rightButton.isPressed;
                if (dig ^ raise && RaycastGround(cam.position, cam.forward, digReach, out Vector3 hit)
                    && !world.Sampler.Sample(hit.x, hit.z).isWater)   // don't terraform water
                {
                    float amt = (dig ? -1f : 1f) * digSpeed * Time.deltaTime;
                    world.ModifyTerrain(hit.x, hit.z, digRadius, amt);
                }
            }

            // Toggle cursor
            if (kb.escapeKey.wasPressedThisFrame)
            {
                bool locked = Cursor.lockState == CursorLockMode.Locked;
                Cursor.lockState = locked ? CursorLockMode.None : CursorLockMode.Locked;
                Cursor.visible = locked;
            }
        }

        // March along the view ray until it passes below the terrain height function.
        bool RaycastGround(Vector3 origin, Vector3 dir, float maxDist, out Vector3 hit)
        {
            hit = origin;
            for (float t = 0.5f; t < maxDist; t += 0.4f)
            {
                Vector3 pt = origin + dir * t;
                if (pt.y <= world.Sampler.HeightAt(pt.x, pt.z)) { hit = pt; return true; }
            }
            return false;
        }
    }
}
