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
        public float moveSpeed   = 10f;
        public float sprintSpeed = 22f;
        public float jumpHeight  = 1.5f;
        public float gravity     = -20f;
        public float lookSpeed   = 0.08f;
        public float pitchLimit  = 89f;
        public float eyeHeight   = 2.6f;
        public Transform cam;

        [Header("View")]
        public Transform playerModel;     // visible character; shown in third person, hidden in first
        public bool thirdPerson = false;
        public float tpDistance = 5f;     // how far the camera sits behind the player in third person
        public float tpPivotHeight = 1.5f; // chest-height pivot the third-person camera frames

        [Header("Terraforming")]
        public float digRadius = 3f;
        public float digSpeed  = 14f;
        public float digReach  = 10f;

        public float flyVerticalSpeed = 12f;
        public float flyBoost = 2.4f;    // flight is this much faster than walking (Shift boosts it more)
        public float swimSpeed = 6f;     // vertical dive/rise speed underwater

        CharacterController cc;
        InfiniteWorld world;
        Animator modelAnim;
        float yaw, pitch;
        float verticalVelocity;
        bool flying;
        float lastSpaceTime = -1f;

        public float slopeLimit = 55f;   // steeper terrain than this is an unclimbable wall (mountains)

        void Start()
        {
            cc = GetComponent<CharacterController>();
            cc.slopeLimit = slopeLimit;  // the capsule now rests on / is blocked by the terrain collider
            cc.stepOffset = 0.4f;
            yaw = transform.eulerAngles.y;
            if (cam == null && Camera.main != null) cam = Camera.main.transform;
            if (cam != null) cam.localPosition = new Vector3(0f, eyeHeight, 0f);
            world = FindFirstObjectByType<InfiniteWorld>();
            if (playerModel != null)
            {
                modelAnim = playerModel.GetComponentInChildren<Animator>();
                foreach (var r in playerModel.GetComponentsInChildren<Renderer>()) r.enabled = thirdPerson;
            }
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        void Update()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (kb == null) return;

            // Look — the mouse drives the camera yaw/pitch; the body is turned separately below.
            if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
            {
                Vector2 d = mouse.delta.ReadValue() * lookSpeed;
                yaw += d.x;
                pitch = Mathf.Clamp(pitch - d.y, -pitchLimit, pitchLimit);
            }

            // Move input — camera-relative (W = away from camera, etc.)
            float ix = (kb.aKey.isPressed ? -1f : 0f) + (kb.dKey.isPressed ? 1f : 0f);
            float iz = (kb.sKey.isPressed ? -1f : 0f) + (kb.wKey.isPressed ? 1f : 0f);
            Quaternion camYaw = Quaternion.Euler(0f, yaw, 0f);
            Vector3 move = camYaw * new Vector3(ix, 0f, iz);
            if (move.sqrMagnitude > 1f) move.Normalize();
            float speed = kb.leftShiftKey.isPressed ? sprintSpeed : moveSpeed;

            // Facing: first person locks the body to the camera; third person turns the character
            // toward the way it's moving, so you actually turn instead of strafing.
            if (thirdPerson)
            {
                if (move.sqrMagnitude > 0.01f)
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(move), 720f * Time.deltaTime);
            }
            else
            {
                transform.rotation = camYaw;
            }

            // Double-tap Space toggles flight.
            if (kb.spaceKey.wasPressedThisFrame)
            {
                if (Time.time - lastSpaceTime < 0.3f) { flying = !flying; verticalVelocity = 0f; lastSpaceTime = -1f; }
                else lastSpaceTime = Time.time;
            }

            if (flying)
            {
                // Free flight: WASD horizontal, Space up, Ctrl down, no gravity. Faster than walking,
                // Shift makes it faster still. Still collides with terrain, so fly up and over peaks.
                float climb = (kb.spaceKey.isPressed ? 1f : 0f) - (kb.leftCtrlKey.isPressed ? 1f : 0f);
                float vBoost = kb.leftShiftKey.isPressed ? 2f : 1f;
                cc.Move((move * speed * flyBoost + Vector3.up * (climb * flyVerticalSpeed * vBoost)) * Time.deltaTime);
            }
            else
            {
                float waterLine = world != null ? world.seaLevelY : 0f;
                bool inWater = world != null && transform.position.y < waterLine + 0.4f
                               && world.Sampler.Sample(transform.position.x, transform.position.z).isWater;

                if (inWater)
                {
                    // Swim: free 3D movement. You sink slowly at rest (so you submerge), Ctrl dives, Space rises.
                    float climb = (kb.spaceKey.isPressed ? 1f : 0f) - (kb.leftCtrlKey.isPressed ? 1f : 0f);
                    if (Mathf.Abs(climb) < 0.01f) climb = -0.3f;   // gently sink unless you swim up
                    verticalVelocity = climb * swimSpeed;
                    Vector3 swim = move * (speed * 0.6f); swim.y = verticalVelocity;   // water drag slows you
                    cc.Move(swim * Time.deltaTime);
                }
                else
                {
                    // Walk: the capsule rests on / is blocked by the terrain collider, so steep mountain
                    // faces are real walls (slopeLimit). Gravity + jump from the ground.
                    if (cc.isGrounded)
                    {
                        if (verticalVelocity < 0f) verticalVelocity = -2f;
                        if (kb.spaceKey.wasPressedThisFrame)
                            verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
                    }
                    verticalVelocity += gravity * Time.deltaTime;
                    Vector3 velocity = move * speed; velocity.y = verticalVelocity;
                    cc.Move(velocity * Time.deltaTime);
                }

                // Safety net: never fall through the actual seafloor/terrain (no water-line clamp now,
                // so you CAN descend below the surface and swim).
                float ground = world != null ? world.Sampler.HeightAt(transform.position.x, transform.position.z) : 0f;
                if (transform.position.y < ground - 1.5f)
                {
                    Vector3 p = transform.position; p.y = ground + 0.1f; transform.position = p;
                    verticalVelocity = 0f;
                }
            }

            // Drive the character animation (idle/walk/run blend) from movement.
            if (modelAnim != null)
            {
                modelAnim.SetFloat("Speed", new Vector2(cc.velocity.x, cc.velocity.z).magnitude);
                modelAnim.SetFloat("MotionSpeed", 1f);
                modelAnim.SetBool("Grounded", true);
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

            // First / third person (press V to toggle)
            if (kb.vKey.wasPressedThisFrame)
            {
                thirdPerson = !thirdPerson;
                if (playerModel != null)
                    foreach (var r in playerModel.GetComponentsInChildren<Renderer>()) r.enabled = thirdPerson;
            }
            if (cam != null)
            {
                cam.rotation = Quaternion.Euler(pitch, yaw, 0f);
                if (thirdPerson)
                {
                    Vector3 pivotW = transform.position + Vector3.up * tpPivotHeight;  // chest height
                    Vector3 dir = cam.rotation * Vector3.back;           // behind the look direction
                    float dist = tpDistance;
                    if (Physics.Raycast(pivotW, dir, out var camHit, tpDistance) && !camHit.transform.IsChildOf(transform))
                        dist = Mathf.Max(0.6f, camHit.distance - 0.3f);  // pull in if terrain/objects block
                    cam.position = pivotW + dir * dist;
                }
                else
                {
                    cam.position = transform.position + Vector3.up * eyeHeight;
                }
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
