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
        /// <summary>Air movement feel. Normal air control applies to ordinary jumps. "Blast" values apply from the moment
        /// an explosion launches you until you land (rocket/sticky jumps): the stick never adds speed then. Pushing it
        /// sideways bends your path left/right; pulling it back brakes, gently at first and harder the longer you hold
        /// (a mirrored log curve), reaching a full stop after BlastBrakeTime seconds of full pull.</summary>
        public static class Tuning
        {
            /// <summary>Holding the jump button jumps again on every landing (owner 2026-12-08, on trial). False = every
            /// jump takes its own press, as before.</summary>
            public static readonly bool HoldToJump = true;

            public const float AirAccel = GameConstants.AirControl * 6f; // x move speed, per second
            public const float BlastMinImpulse = 3f;   // m/s shove that counts as a blast jump
            public const float BlastTurnRate = 120f;   // degrees/second the path bends at full sideways stick
            public const float BlastBrakeTime = 1.5f;  // seconds of full back-stick to come to a stop
            public const float BlastBrakeCurve = 6f;   // higher = gentler start and a sharper finish
            public const float BlastBackThreshold = 0.3f; // how far back the stick must point (vs your flight) to brake
        }

        /// <summary>Fraction of speed left after braking for t seconds: ln(1 + k (T - t)) / ln(1 + k T).
        /// Barely slows at first, then brakes harder and harder until a full stop at T.</summary>
        private static float BrakeCurve(float t) =>
            Mathf.Clamp01(Mathf.Log(1f + Tuning.BlastBrakeCurve * Mathf.Max(0f, Tuning.BlastBrakeTime - t)) / Mathf.Log(1f + Tuning.BlastBrakeCurve * Tuning.BlastBrakeTime));

        public Vector3 Velocity;
        public bool Grounded { get; private set; }
        public float Speed = 3f;
        public float SpeedScale = 1f;
        public int MaxJumps = 1;
        public float JumpHeight = 1.1f;
        /// <summary>Height of mid-air jumps (double jump). 0 = same as <see cref="JumpHeight"/>.</summary>
        public float AirJumpHeight;
        /// <summary>Class setting (ClassDef.AirSteerOnly): every jump uses blast-jump air control - the stick turns
        /// your momentum and brakes, but never adds speed.</summary>
        public bool AirSteerOnly;
        /// <summary>Class setting (ClassDef.Accel): ground acceleration and stopping, m/s per second.</summary>
        public float GroundAccel = 80f;
        /// <summary>Class setting (ClassDef.AirAccel): m/s per second the stick adds in ordinary jumps, up to run speed
        /// and never past it. 0 = default air control. Blast jumps stay steer-only either way.</summary>
        public float ClassAirAccel;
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
        private float brakeTime;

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
            if (v.magnitude >= Tuning.BlastMinImpulse) { blastJumping = true; brakeTime = 0f; }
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

            var canMove = MovementEnabled && (rig.IsXR || !ScreenKeyboard.IsOpen); // desktop: typing isn't walking
            var input = canMove ? rig.Input.MoveValue : Vector2.zero;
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
                // ClassDef.InstantAccel and up: the stick sets your speed directly, no momentum.
                horizontal = GroundAccel >= ClassDef.InstantAccel ? wish : Vector3.MoveTowards(horizontal, wish, GroundAccel * dt);
            }
            else
            {
                // Air control: steer, but never gain speed beyond what you already have (keeps rocket jumps intact).
                var before = horizontal.magnitude;
                if (blastJumping || (AirSteerOnly && ClassAirAccel <= 0f))
                {
                    // Blast jump: the stick only steers (sideways) and brakes (back); it never adds momentum.
                    var braking = false;
                    if (wish.sqrMagnitude > 0.01f && before > 0.2f)
                    {
                        var flight = horizontal / before;
                        var side = Vector3.Cross(Vector3.up, flight);           // right of your flight path
                        var stick = wish / Mathf.Max(0.01f, Speed * SpeedScale); // stick in world space, length 0..1
                        var sideways = Vector3.Dot(stick, side);                 // -1 left .. +1 right
                        var back = -Vector3.Dot(stick, flight);                  // 0..1 pulling against the flight
                        horizontal = Quaternion.AngleAxis(Tuning.BlastTurnRate * sideways * dt, Vector3.up) * horizontal;
                        if (back > Tuning.BlastBackThreshold)
                        {
                            braking = true;
                            var f0 = BrakeCurve(brakeTime);
                            brakeTime += dt * back;
                            var f1 = BrakeCurve(brakeTime);
                            horizontal *= f0 > 1e-4f ? f1 / f0 : 0f;
                        }
                    }
                    if (!braking) brakeTime = 0f;
                }
                else if (ClassAirAccel >= ClassDef.InstantAccel)
                {
                    // Instant air control (Runner): a pushed stick sets your air speed outright; neutral keeps momentum.
                    if (wish.sqrMagnitude > 0.0001f) horizontal = wish;
                }
                else
                {
                    // Push toward the stick direction; the cap below means you can reach run speed but never exceed
                    // it (or whatever speed you already had). A neutral stick keeps your momentum.
                    var accel = ClassAirAccel > 0f ? ClassAirAccel : Tuning.AirAccel * wish.magnitude;
                    if (wish.sqrMagnitude > 0.0001f) horizontal += wish.normalized * (accel * dt);
                    var cap = Mathf.Max(before, wish.magnitude);
                    if (horizontal.magnitude > cap) horizontal = horizontal.normalized * cap;
                }
            }

            var vy = Velocity.y;
            var canCoyote = Time.time - lastGroundedTime < 0.12f;
            // Holding the button jumps again on every landing. A jump in mid-air always takes a new press.
            var jump = rig.Input.Jump.WasPressedThisFrame() || (Tuning.HoldToJump && Grounded && rig.Input.Jump.IsPressed());
            if (canMove && jump && (Grounded || canCoyote || jumpsUsed < MaxJumps))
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
