using TFVR.Shared.Game;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>
    /// The hand-held shield in your own hand (WeaponDef.HandShield). It is heavy: your hand pulls it along with limited
    /// strength, so it starts slowly, needs time to stop, and big moves take longer than small ones. The server and other
    /// players get the place of the shield, not of the controller, so what you see is what protects you. Walking and
    /// turning with the stick carry it along; only your real hand has to drag it.
    /// </summary>
    public sealed class HeldShield
    {
        /// <summary>Feel that isn't about its weight (that is HandShieldSpec.Strength / TurnStrength, per weapon).</summary>
        public static class Tuning
        {
            public const float Stiffness = 10f;     // how eagerly it closes the last bit (1/s)
            public const float Damping = 0.9f;      // 1 = glides to a stop, lower = swings past a little
            public const float BashDepth = 0.15f;   // m in front of and behind the shield where it hits someone
            // Without a headset it is carried in front of the belly, tilting a little with the view.
            public static readonly Vector3 DesktopHold = new Vector3(0.05f, 1.1f, 0.4f);
            public const float DesktopTilt = 30f;
        }

        private readonly PlayerRig rig;
        private readonly WeaponModels.Built model;
        private Vector3 position, velocity; // relative to the rig
        private Quaternion facing;
        private Vector3 spin;               // radians/s

        public HandShieldSpec Spec { get; }

        public HeldShield(PlayerRig rig, HandShieldSpec spec, WeaponModels.Built model)
        {
            this.rig = rig;
            this.model = model;
            Spec = spec;
            var t = model.Root.transform;
            t.SetParent(rig.transform, false);
            t.localScale = Vector3.one;
            Target(out position, out facing);
            Apply();
            rig.HeavyHold = t;
            rig.SetGlovesVisible(!rig.LeftHanded, rig.LeftHanded); // the shield has its own hand on the grip
        }

        public void Dispose()
        {
            rig.HeavyHold = null;
            rig.SetGlovesVisible(true, true);
        }

        /// <summary>Turning with the mouse has to drag the shield too; turning with the stick in VR must not.</summary>
        private Quaternion Frame => rig.IsXR ? rig.transform.rotation : Quaternion.identity;

        private void Target(out Vector3 at, out Quaternion look)
        {
            Vector3 world;
            Quaternion rotation;
            if (rig.IsXR)
            {
                world = rig.WeaponHand.position;
                rotation = rig.WeaponAim.rotation;
            }
            else
            {
                var yaw = Quaternion.Euler(0, rig.HeadYaw, 0);
                var pitch = Mathf.Clamp(Mathf.DeltaAngle(0, rig.Head.eulerAngles.x), -Tuning.DesktopTilt, Tuning.DesktopTilt);
                world = rig.transform.position + yaw * Tuning.DesktopHold;
                rotation = yaw * Quaternion.Euler(pitch, 0, 0);
            }
            var back = Quaternion.Inverse(Frame);
            at = back * (world - rig.transform.position);
            look = back * rotation;
        }

        private void Apply() =>
            model.Root.transform.SetPositionAndRotation(rig.transform.position + Frame * position, Frame * facing);

        public void Update(float dt)
        {
            Target(out var at, out var look);
            // Small steps, so a slow frame doesn't make it overshoot.
            var steps = Mathf.Clamp(Mathf.CeilToInt(dt / 0.01f), 1, 10);
            var h = Mathf.Min(dt, 0.1f) / steps;
            for (var i = 0; i < steps; i++) Step(at, look, h);
            Apply();
        }

        private void Step(Vector3 at, Quaternion look, float dt)
        {
            const float k = Tuning.Stiffness * Tuning.Stiffness, c = 2f * Tuning.Damping * Tuning.Stiffness;
            velocity += Vector3.ClampMagnitude((at - position) * k - velocity * c, Spec.Strength) * dt;
            position += velocity * dt;

            var turn = look * Quaternion.Inverse(facing);
            if (turn.w < 0) turn = new Quaternion(-turn.x, -turn.y, -turn.z, -turn.w); // the short way round
            var axis = new Vector3(turn.x, turn.y, turn.z);
            var sin = axis.magnitude;
            var left = sin > 1e-6f ? axis / sin * (2f * Mathf.Atan2(sin, turn.w)) : Vector3.zero; // radians still to turn
            spin += Vector3.ClampMagnitude(left * k - spin * c, Spec.TurnStrength * Mathf.Deg2Rad) * dt;
            facing = Quaternion.AngleAxis(spin.magnitude * Mathf.Rad2Deg * dt, spin) * facing;
            facing.Normalize();
        }

        /// <summary>Everyone the shield touches right now (hit shapes of other players).</summary>
        public Collider[] Touching() => Physics.OverlapBox(model.Muzzle.position,
            new Vector3(Spec.Width * 0.5f, (Spec.Above + Spec.Below) * 0.5f, Tuning.BashDepth), model.Root.transform.rotation, 1 << 2, QueryTriggerInteraction.Collide);
    }
}
