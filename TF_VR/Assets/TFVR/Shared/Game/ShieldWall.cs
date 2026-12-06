// The barrier shield's shape (see ShieldSpec): a curved, translucent wall, a slice of a vertical cylinder centred
// on the owner's body. It swings around the body toward the (smoothed) off-hand direction; pointing level pushes it
// out, pointing up or down pulls it in, and because it is a slice of a circle around you it curves more the closer
// it is. Client visuals and server hit tests both use this one definition, so what you see is what blocks.
using System;

namespace TFVR.Shared.Game
{
    public struct ShieldWall
    {
        public Vec3 Pivot;       // the body axis at foot height
        public Vec3 Normal;      // horizontal, from the body toward the middle of the wall
        public float Radius;     // m from the body axis
        public float HalfAngle;  // radians either side of Normal
        public float Bottom, Top; // world heights (m)

        public float Height => Top - Bottom;
        public Vec3 Center => Pivot + Normal * Radius + new Vec3(0, (Bottom + Top) * 0.5f - Pivot.y, 0);

        /// <summary>Wall for a body at <paramref name="feet"/> with its head (hitbox head, world space) at
        /// <paramref name="head"/>, aimed by <paramref name="aim"/>.</summary>
        public static ShieldWall For(ShieldSpec s, Vec3 feet, Vec3 head, ShieldAim aim)
        {
            var yaw = aim.Yaw * (float)(Math.PI / 180.0);
            return new ShieldWall
            {
                Pivot = new Vec3(head.x, feet.y, head.z), // follows room-scale walking
                Normal = new Vec3((float)Math.Sin(yaw), 0, (float)Math.Cos(yaw)),
                Radius = Math.Max(0.3f, aim.Distance),
                HalfAngle = s.Arc * 0.5f * (float)(Math.PI / 180.0),
                Bottom = feet.y + s.Lift,
                Top = feet.y + s.Lift + s.Height,
            };
        }

        /// <summary>The lean direction used when the hand points straight up or down (head offset from the feet).</summary>
        public static Vec3 Lean(Vec3 feet, Vec3 head) => new Vec3(head.x - feet.x, 0, head.z - feet.z);

        /// <summary>Does a ray hit the OUTER face? <paramref name="pad"/> grows the wall (projectile radius). Rays that
        /// start inside the circle (the owner's side) pass through.</summary>
        public bool Ray(Vec3 origin, Vec3 dir, float pad, out float t)
        {
            t = -1f;
            var r = Radius + pad;
            var ox = origin.x - Pivot.x;
            var oz = origin.z - Pivot.z;
            var a = dir.x * dir.x + dir.z * dir.z;
            if (a < 1e-6f) return false;                 // straight up/down: never crosses a vertical wall
            var c = ox * ox + oz * oz - r * r;
            if (c <= 0f) return false;                   // starts inside: shots out from behind the wall pass
            var b = ox * dir.x + oz * dir.z;
            if (b >= 0f) return false;                   // moving away from the circle
            var disc = b * b - a * c;
            if (disc < 0f) return false;
            var dist = (-b - (float)Math.Sqrt(disc)) / a; // first crossing, from outside to inside
            if (dist < 0f) return false;
            var p = origin + dir * dist;
            if (!Inside(p, pad)) return false;
            t = dist;
            return true;
        }

        /// <summary>True if the wall stands between an explosion at <paramref name="at"/> and <paramref name="target"/>
        /// (an explosion right on the wall counts as outside).</summary>
        public bool Blocks(Vec3 at, Vec3 target)
        {
            if (FlatDistance(target) >= Radius) return false; // the target is outside the wall
            var fa = FlatDistance(at);
            if (fa < Radius - 0.15f) return false;            // the blast is inside too
            if (fa < Radius + 0.05f)
            {
                // Right on the wall: push the blast point just outside so the crossing test below works.
                var flat = new Vec3(at.x - Pivot.x, 0, at.z - Pivot.z);
                if (flat.LengthSq < 1e-6f) return false;
                at = new Vec3(Pivot.x, at.y, Pivot.z) + flat.Normalized * (Radius + 0.05f);
            }
            var d = target - at;
            var len = d.Length;
            return len > 1e-4f && Ray(at, d / len, 0.1f, out var t) && t <= len;
        }

        private float FlatDistance(Vec3 p)
        {
            var x = p.x - Pivot.x;
            var z = p.z - Pivot.z;
            return (float)Math.Sqrt(x * x + z * z);
        }

        private bool Inside(Vec3 p, float pad)
        {
            if (p.y < Bottom - pad || p.y > Top + pad) return false;
            var x = p.x - Pivot.x;
            var z = p.z - Pivot.z;
            var len = (float)Math.Sqrt(x * x + z * z);
            if (len < 1e-4f) return false;
            var cos = (x * Normal.x + z * Normal.z) / len;
            var angle = (float)Math.Acos(MathUtil.Clamp(cos, -1f, 1f));
            return angle <= HalfAngle + pad / Math.Max(0.3f, Radius);
        }
    }
}
