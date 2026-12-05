// The Bulwark's barrier: a flat, translucent wall standing ClassDef.ShieldDistance in front of the body. It swings
// around a vertical axis through the body and faces wherever the off hand points (only the horizontal direction
// counts). Client visuals and server hit tests both use this one definition, so what you see is what blocks.
using System;

namespace TFVR.Shared.Game
{
    public struct ShieldWall
    {
        public Vec3 Center;     // middle of the wall at mid-height
        public Vec3 Normal;     // horizontal, pointing away from the body (the outer face)
        public Vec3 Right;      // horizontal, along the wall
        public float HalfWidth; // m
        public float Bottom, Top; // world heights (m)

        public float Width => HalfWidth * 2f;
        public float Height => Top - Bottom;

        /// <summary>Wall for a player of class <paramref name="c"/> standing at <paramref name="feet"/>, with the head
        /// (hitbox head, world space) at <paramref name="head"/> and the off hand pointing along <paramref name="pointing"/>.
        /// Returns false when the class has no shield.</summary>
        public static bool For(ClassDef c, Vec3 feet, Vec3 head, Vec3 pointing, out ShieldWall wall)
        {
            wall = default;
            if (c == null || c.ShieldArc <= 0 || c.ShieldDistance <= 0) return false;
            var flat = new Vec3(pointing.x, 0, pointing.z);
            if (flat.LengthSq < 1e-4f)
            {
                // Pointing straight up or down: use the lean direction (head offset from the feet), else +Z.
                flat = new Vec3(head.x - feet.x, 0, head.z - feet.z);
                if (flat.LengthSq < 1e-4f) flat = new Vec3(0, 0, 1);
            }
            var n = flat.Normalized;
            var pivot = new Vec3(head.x, feet.y, head.z); // the body's vertical axis (follows room-scale walking)
            wall.Normal = n;
            wall.Right = new Vec3(n.z, 0, -n.x);
            wall.HalfWidth = c.ShieldDistance * (float)Math.Tan(c.ShieldArc * 0.5 * Math.PI / 180.0);
            wall.Bottom = feet.y - 0.1f;
            wall.Top = feet.y + c.ShieldHeight;
            wall.Center = pivot + n * c.ShieldDistance + new Vec3(0, (wall.Bottom + wall.Top) * 0.5f - feet.y, 0);
            return true;
        }

        /// <summary>Does a ray hit the OUTER face? <paramref name="pad"/> grows the wall (projectile radius).
        /// Shots from the inside (the Bulwark's own side) pass through.</summary>
        public bool Ray(Vec3 origin, Vec3 dir, float pad, out float t)
        {
            t = -1f;
            var denom = Vec3.Dot(dir, Normal);
            if (denom > -1e-4f) return false;
            var dist = Vec3.Dot(Center - origin, Normal) / denom;
            if (dist < 0) return false;
            var p = origin + dir * dist;
            if (!Inside(p, pad)) return false;
            t = dist;
            return true;
        }

        /// <summary>True if the wall stands between an explosion at <paramref name="at"/> and <paramref name="target"/>
        /// (an explosion right on the wall counts as outside).</summary>
        public bool Blocks(Vec3 at, Vec3 target)
        {
            var sa = Vec3.Dot(at - Center, Normal);
            var st = Vec3.Dot(target - Center, Normal);
            if (sa < -0.1f || st >= 0f) return false; // blast behind the wall, or the target is outside it
            var p = sa <= 0f ? at : at + (target - at) * (sa / (sa - st));
            return Inside(p, 0.1f);
        }

        private bool Inside(Vec3 p, float pad)
        {
            var lateral = Vec3.Dot(p - Center, Right);
            return Math.Abs(lateral) <= HalfWidth + pad && p.y >= Bottom - pad && p.y <= Top + pad;
        }
    }
}
