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

            // Landing slide (owner 2026-12-08, playtest pending): press jump just as you land and you slide on with the speed
            // you landed with, instead of the stick taking over at once. Jumping out of the slide keeps its speed.
            public static readonly bool LandingSlide = true;
            public const float SlideEarly = 0.2f;        // s before touching down that a press still counts
            public const float SlideLate = 0.1f;         // s after touching down that a press still counts
            public const float SlideOverAirJump = 0.12f; // s before touching down that a press slides instead of using a mid-air jump
            public const float SlideMinAirTime = 0.3f;   // s in the air before a landing counts (not every stair)
            public const float SlideMinSpeed = 1.5f;     // m/s over the ground; slower landings just jump
            public const float SlideBoost = 1.4f;        // x the speed you land with, up to this x run speed; faster landings (blast jumps) just keep their speed
            public const float SlideTime = 0.9f;         // s until a slide has slowed down to run speed
            public const float SlideTurnRate = 120f;     // degrees/second at full sideways stick
            public const float SlideBackStick = 0.5f;    // pulling back this far ends the slide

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
        private float airTime;                  // s since the feet last touched the ground
        private float slidePressedAt = -10f;    // a jump press in the air that didn't jump
        private float landedAt = -10f;          // the last landing that can become a slide, and the speed it had
        private Vector3 landingVelocity;
        private float slideStart, slideSpeed;
        private bool pressUsed;                 // this press made a slide: holding it on doesn't also jump

        /// <summary>Sliding after a well-timed jump press (see Tuning.LandingSlide).</summary>
        public bool Sliding { get; private set; }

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
            Sliding = false;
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
                ForgetSlide();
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
            if (Grounded && Sliding) horizontal = Slide(horizontal, wish);
            if (Grounded && Sliding)
            {
                // Slide() set the speed.
            }
            else if (Grounded)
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
            var pressed = canMove && rig.Input.Jump.WasPressedThisFrame();
            if (pressed || !rig.Input.Jump.IsPressed()) pressUsed = false;
            if (pressed && PressForSlide(canCoyote, ref horizontal)) pressed = false;
            // Holding the button jumps again on every landing. A jump in mid-air always takes a new press.
            var jump = pressed || (Tuning.HoldToJump && Grounded && !pressUsed && rig.Input.Jump.IsPressed());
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
                    // Out of a slide: keep its speed and steer it like a blast jump.
                    if (Sliding) { Sliding = false; blastJumping = true; brakeTime = 0f; }
                    // Multi-jump redirects horizontal momentum like a double jump should.
                    if (jumpsUsed > 1 && wish.sqrMagnitude > 0.01f) horizontal = wish;
                }
            }
            vy = Mathf.Max(-GameConstants.MaxFallSpeed, vy - GameConstants.Gravity * dt);
            Velocity = new Vector3(horizontal.x, vy, horizontal.z);

            var from = rig.Body.transform.position;
            var flags = rig.Body.enabled ? rig.Body.Move(Velocity * dt) : CollisionFlags.None;
            if (Sliding)
            {
                // A wall ends the slide.
                var went = rig.Body.transform.position - from;
                went.y = 0f;
                if (went.magnitude < horizontal.magnitude * dt * 0.4f) Sliding = false;
            }
            Grounded = (flags & CollisionFlags.Below) != 0 || (rig.Body.enabled && rig.Body.isGrounded && Velocity.y <= 0);
            if (!Grounded)
            {
                airTime += dt;
                // Over an edge: fly on with the slide's speed. A bump of a few frames doesn't end it.
                if (Sliding) { blastJumping = true; if (airTime > 0.15f) Sliding = false; }
            }
            else
            {
                if (airTime > 0f) Land();
                airTime = 0f;
                lastGroundedTime = Time.time;
                jumpsUsed = 0;
                blastJumping = false;
                if (Velocity.y < 0) Velocity.y = -1f;
            }
            if ((flags & CollisionFlags.Above) != 0 && Velocity.y > 0) Velocity.y = 0;
        }

        // ------------------------------------------------------------------ landing slide

        private void ForgetSlide()
        {
            Sliding = false;
            airTime = 0f;
            slidePressedAt = landedAt = -10f;
        }

        /// <summary>A jump press: true if it was timed for a slide, so it must not jump as well.</summary>
        private bool PressForSlide(bool canCoyote, ref Vector3 horizontal)
        {
            if (!Tuning.LandingSlide || Sliding) return false;
            if (Grounded)
            {
                if (Time.time - landedAt > Tuning.SlideLate) return false;
                horizontal = StartSlide(landingVelocity);
                return true;
            }
            if (canCoyote) return false;
            if (jumpsUsed < MaxJumps && !AboutToLand(horizontal)) return false; // a mid-air jump
            slidePressedAt = Time.time;
            return true;
        }

        private bool AboutToLand(Vector3 horizontal) =>
            Velocity.y < -1f && airTime >= Tuning.SlideMinAirTime && horizontal.magnitude >= Tuning.SlideMinSpeed &&
            Physics.Raycast(rig.FeetPosition + Vector3.up * 0.3f, Vector3.down, 0.3f - Velocity.y * Tuning.SlideOverAirJump, ~(1 << 2), QueryTriggerInteraction.Ignore);

        /// <summary>The feet touch the ground: slide if jump was pressed just before, else remember the speed for a press just after.</summary>
        private void Land()
        {
            var v = new Vector3(Velocity.x, 0f, Velocity.z);
            if (!Tuning.LandingSlide || Sliding || airTime < Tuning.SlideMinAirTime || v.magnitude < Tuning.SlideMinSpeed) return;
            landedAt = Time.time;
            landingVelocity = v;
            if (Time.time - slidePressedAt > Tuning.SlideEarly) return;
            v = StartSlide(v);
            Velocity = new Vector3(v.x, Velocity.y, v.z);
        }

        private Vector3 StartSlide(Vector3 v)
        {
            Sliding = true;
            pressUsed = true;
            slideStart = Time.time;
            slidePressedAt = landedAt = -10f;
            slideSpeed = Mathf.Max(v.magnitude, Mathf.Min(v.magnitude, Speed * SpeedScale) * Tuning.SlideBoost);
            var app = GameApp.I;
            if (app != null)
            {
                app.Sounds.Play("slide", rig.FeetPosition, 0.6f);
                app.Haptic(0.35f, 0.15f, true);
            }
            return v.normalized * slideSpeed;
        }

        /// <summary>One frame of sliding: slows down evenly to run speed (to a stop with the stick let go); sideways stick bends it.</summary>
        private Vector3 Slide(Vector3 v, Vector3 wish)
        {
            var run = Speed * SpeedScale;
            var t = (Time.time - slideStart) / Tuning.SlideTime;
            var stick = wish / Mathf.Max(0.01f, run);
            var heading = v.normalized;
            if (t >= 1f || v.magnitude < 0.2f || Vector3.Dot(stick, heading) < -Tuning.SlideBackStick) { Sliding = false; return v; }
            var turn = Vector3.Dot(stick, Vector3.Cross(Vector3.up, heading)) * Tuning.SlideTurnRate * Mathf.Min(Time.deltaTime, 0.05f);
            return Quaternion.AngleAxis(turn, Vector3.up) * heading * Mathf.Lerp(slideSpeed, wish.magnitude, t);
        }

        private void Fly(Vector2 input, float dt)
        {
            ForgetSlide();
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
