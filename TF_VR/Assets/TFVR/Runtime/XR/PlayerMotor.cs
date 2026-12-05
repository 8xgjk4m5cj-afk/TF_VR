using TFVR.Shared.Game;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TFVR.Client
{
    /// <summary>
    /// Local movement (client-authoritative, server sanity-checked): smooth locomotion, snap/smooth turning,
    /// multi-jump, gravity, and knockback from explosions (rocket/grenade jumps). In VR the capsule follows the head
    /// so room-scale walking works; on desktop it's a classic FPS controller with mouse look.
    /// </summary>
    public sealed class PlayerMotor : MonoBehaviour
    {
        /// <summary>Air movement feel. Normal air control applies to every jump; "Blast" values apply from the moment
        /// an explosion launches you until you land, making rocket/sticky jumps steerable with the move stick.</summary>
        public static class Tuning
        {
            public const float AirAccel = GameConstants.AirControl * 6f; // x move speed, per second
            public const float BlastMinImpulse = 3f;   // m/s shove that counts as a blast jump
            public const float BlastTurnRate = 150f;   // degrees/second your flight path bends toward the stick (full tilt)
            public const float BlastAirAccel = AirAccel * 2f;
            public const float BlastBrake = 6f;        // m/s^2 slowdown when pulling the stick against your flight
        }

        public Vector3 Velocity;
        public bool Grounded { get; private set; }
        public float Speed = 3f;
        public float SpeedScale = 1f;
        public int MaxJumps = 1;
        public float JumpHeight = 1.1f;
        /// <summary>Height of mid-air jumps (double jump). 0 = same as <see cref="JumpHeight"/>.</summary>
        public float AirJumpHeight;
        /// <summary>
        /// Free flight (boot world now; jetpacks and other flight items later). Flight is steered by the off-hand
        /// controller in full 3D - point where you want to go. Walking on the floor stays head-directed and flat.
        /// </summary>
        public bool Flying;
        public float FlySpeed = 4f;
        public float FlyCeiling = 60f;
        public bool MovementEnabled = true;
        public bool LookEnabled = true;
        public bool MouseLookRequiresButton;

        private PlayerRig rig;
        private AppSettings settings;
        private int jumpsUsed;
        private bool turnReady = true;
        private float pitch;
        private float lastGroundedTime;
        private bool blastJumping;

        public void Init(PlayerRig r, AppSettings s)
        {
            rig = r;
            settings = s;
        }

        public void ResetLook()
        {
            pitch = 0;
            if (!rig.IsXR) rig.Head.localRotation = Quaternion.identity;
        }

        public void ApplyImpulse(Vector3 v)
        {
            Velocity += v;
            if (v.y > 0.5f) Grounded = false;
            if (v.magnitude >= Tuning.BlastMinImpulse) blastJumping = true;
        }

        private void Update()
        {
            var dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (rig.IsXR) SyncCapsuleToHead();
            Turn(dt);
            if (!rig.Body.enabled)
            {
                // Spectating / between lives: no gravity or movement until the next spawn re-enables the body.
                Velocity = Vector3.zero;
                Grounded = false;
                return;
            }

            var input = MovementEnabled ? rig.Input.MoveValue : Vector2.zero;
            if (Flying)
            {
                Fly(input, dt);
                return;
            }
            Vector3 fwd, right;
            if (rig.IsXR && settings.HeadRelativeMovement) { fwd = rig.Head.forward; right = rig.Head.right; }
            else if (rig.IsXR) { fwd = rig.OffHand.forward; right = rig.OffHand.right; }
            else { fwd = transform.forward; right = transform.right; }
            fwd.y = 0; right.y = 0;
            fwd.Normalize(); right.Normalize();
            var wish = (fwd * input.y + right * input.x) * (Speed * SpeedScale);

            var horizontal = new Vector3(Velocity.x, 0, Velocity.z);
            if (Grounded)
            {
                horizontal = Vector3.MoveTowards(horizontal, wish, 40f * dt);
            }
            else
            {
                // Air control: steer, but never gain speed beyond what you already have (keeps rocket jumps intact).
                var before = horizontal.magnitude;
                if (blastJumping && wish.sqrMagnitude > 0.01f && before > 0.5f)
                {
                    // Blast jump: bend the flight path toward the stick without losing speed; pull back to brake.
                    var tilt = Mathf.Clamp01(input.magnitude);
                    var wishDir = wish.normalized;
                    var along = Vector3.Dot(horizontal / before, wishDir);
                    horizontal = Vector3.RotateTowards(horizontal, wishDir * before, Tuning.BlastTurnRate * Mathf.Deg2Rad * tilt * dt, 0f);
                    if (along < -0.3f) horizontal = Vector3.MoveTowards(horizontal, Vector3.zero, Tuning.BlastBrake * tilt * dt);
                    before = horizontal.magnitude;
                }
                horizontal += wish * ((blastJumping ? Tuning.BlastAirAccel : Tuning.AirAccel) * dt);
                var cap = Mathf.Max(before, wish.magnitude);
                if (horizontal.magnitude > cap) horizontal = horizontal.normalized * cap;
            }

            var vy = Velocity.y;
            var canCoyote = Time.time - lastGroundedTime < 0.12f;
            if (MovementEnabled && rig.Input.Jump.WasPressedThisFrame() && (Grounded || canCoyote || jumpsUsed < MaxJumps))
            {
                if (Grounded || canCoyote) jumpsUsed = 0;
                if (jumpsUsed < MaxJumps)
                {
                    var height = jumpsUsed > 0 && AirJumpHeight > 0f ? AirJumpHeight : JumpHeight;
                    vy = Mathf.Sqrt(2f * GameConstants.Gravity * height);
                    jumpsUsed++;
                    Grounded = false;
                    lastGroundedTime = -1;
                    // Multi-jump redirects horizontal momentum like a double jump should.
                    if (jumpsUsed > 1 && wish.sqrMagnitude > 0.01f) horizontal = wish;
                }
            }
            vy = Mathf.Max(-GameConstants.MaxFallSpeed, vy - GameConstants.Gravity * dt);
            Velocity = new Vector3(horizontal.x, vy, horizontal.z);

            var flags = rig.Body.enabled ? rig.Body.Move(Velocity * dt) : CollisionFlags.None;
            Grounded = (flags & CollisionFlags.Below) != 0 || (rig.Body.enabled && rig.Body.isGrounded && Velocity.y <= 0);
            if (Grounded)
            {
                lastGroundedTime = Time.time;
                jumpsUsed = 0;
                blastJumping = false;
                if (Velocity.y < 0) Velocity.y = -1f;
            }
            if ((flags & CollisionFlags.Above) != 0 && Velocity.y > 0) Velocity.y = 0;
        }

        private void Fly(Vector2 input, float dt)
        {
            // Controller-directed: the off hand's pointer is the steering wheel (desktop: where the camera looks).
            var steer = rig.IsXR ? rig.OffAim : rig.Head;
            var wish = (steer.forward * input.y + steer.right * input.x) * (FlySpeed * SpeedScale);
            Velocity = Vector3.MoveTowards(Velocity, wish, 14f * dt);
            if (rig.FeetPosition.y > FlyCeiling && Velocity.y > 0) Velocity.y = 0;
            rig.Body.Move(Velocity * dt);
            Grounded = false;
            jumpsUsed = 0;
        }

        private void SyncCapsuleToHead()
        {
            var head = rig.Origin.CameraInOriginSpacePos;
            var height = Mathf.Clamp(head.y + 0.1f, 1.0f, 2.3f);
            rig.Body.height = height;
            rig.Body.center = new Vector3(head.x, height * 0.5f + rig.Body.skinWidth, head.z);
        }

        private void Turn(float dt)
        {
            if (!LookEnabled) return;
            if (rig.IsXR)
            {
                var x = rig.Input.TurnValue.x;
                if (settings.SnapTurn)
                {
                    if (Mathf.Abs(x) < 0.5f) { turnReady = true; return; }
                    if (!turnReady || Mathf.Abs(x) < 0.75f) return;
                    turnReady = false;
                    rig.Origin.RotateAroundCameraUsingOriginUp(Mathf.Sign(x) * settings.SnapAngle);
                }
                else if (Mathf.Abs(x) > 0.15f)
                {
                    rig.Origin.RotateAroundCameraUsingOriginUp(x * settings.SmoothTurnSpeed * dt);
                }
                return;
            }

            // Desktop mouse look (in menus only while holding the right mouse button).
            var mouse = Mouse.current;
            var looking = !MouseLookRequiresButton || (mouse != null && mouse.rightButton.isPressed);
            if (!looking) return;
            var d = rig.Input.LookDelta * (0.08f * settings.MouseSensitivity);
            transform.Rotate(0, d.x, 0, Space.Self);
            pitch = Mathf.Clamp(pitch - d.y, -88f, 88f);
            rig.Head.localRotation = Quaternion.Euler(pitch, 0, 0);
        }
    }
}
