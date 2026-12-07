// A shield you hold in your weapon hand (WeaponDef.HandShield, the Bulwark's Blast Door): a flat board that faces where
// the hand points and stops whatever hits its front: bullets, rockets, blasts and melee. It never breaks. Everything it
// doesn't cover can be hit, and it is so heavy that it trails the hand. The server's hit tests and the models use this
// one shape. Every number can be overridden per server in gamedefs.json ("handShield": { ... } inside the weapon).
using System;

namespace TFVR.Shared.Game
{
    public sealed class HandShieldSpec
    {
        // ---------------------------------------------------------------- size, in metres as its holder sees it
        // (a class with a 1.5x body carries one that is 1.5x as big for everyone else, like the body itself)
        public float Width = 0.8f;
        public float Above = 0.3f;         // from the hand up: ends below the chin, so the head stays open
        public float Below = 0.95f;        // from the hand down: ends at the shins
        public float Forward = 0.1f;       // how far in front of the hand

        // ---------------------------------------------------------------- protection
        public float BlastResist = 1f;     // fraction of blast damage AND knockback it stops

        // ---------------------------------------------------------------- weight: how it trails the hand
        /// <summary>The most your arm can speed it up or slow it down (m/s²). Lower = heavier.</summary>
        public float Strength = 14f;
        /// <summary>The same for turning it (degrees/s²).</summary>
        public float TurnStrength = 900f;
        /// <summary>VR: how fast it has to move to hit someone (m/s). Lower than a light weapon's, it can't be swung.</summary>
        public float BashSpeed = 1.3f;

        private static string F(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>One line for the stats sheet.</summary>
        public string Describe() =>
            $"hand-held shield: {F(Width)} x {F(Above + Below)} m, stops bullets, projectiles and melee from the front" +
            (BlastResist > 0 ? $" and {F(BlastResist * 100)}% of blasts" : "") + ", never breaks, your head stays open, heavy to move";

        public JsonValue ToJson() => JsonValue.NewObject()
            .Set("width", Width).Set("above", Above).Set("below", Below).Set("forward", Forward).Set("blastResist", BlastResist)
            .Set("strength", Strength).Set("turnStrength", TurnStrength).Set("bashSpeed", BashSpeed);

        /// <summary>Reads a "handShield" object; missing fields keep the values of <paramref name="d"/> (or the defaults).</summary>
        public static HandShieldSpec FromJson(JsonValue j, HandShieldSpec d = null)
        {
            d ??= new HandShieldSpec();
            return new HandShieldSpec
            {
                Width = MathUtil.Clamp(j["width"].AsFloat(d.Width), 0.1f, 5f),
                Above = MathUtil.Clamp(j["above"].AsFloat(d.Above), 0.05f, 5f),
                Below = MathUtil.Clamp(j["below"].AsFloat(d.Below), 0.05f, 5f),
                Forward = MathUtil.Clamp(j["forward"].AsFloat(d.Forward), 0f, 2f),
                BlastResist = MathUtil.Clamp01(j["blastResist"].AsFloat(d.BlastResist)),
                Strength = Math.Max(0.5f, j["strength"].AsFloat(d.Strength)),
                TurnStrength = Math.Max(10f, j["turnStrength"].AsFloat(d.TurnStrength)),
                BashSpeed = Math.Max(0f, j["bashSpeed"].AsFloat(d.BashSpeed)),
            };
        }

        public HandShieldSpec Clone() => (HandShieldSpec)MemberwiseClone();
    }

    /// <summary>Where a hand-held shield is right now, in the world.</summary>
    public struct HandShield
    {
        /// <summary>Something this far behind the front still counts as hitting it (m, for a normal-sized holder): between
        /// two server ticks the shield moves too, and would otherwise step over a rocket.</summary>
        private const float Depth = 0.12f;

        public Vec3 Center, Right, Up, Normal; // Normal: the way it faces
        public float HalfWidth, HalfHeight, Thickness;

        /// <param name="hand">The hand that holds it, in the world.</param>
        /// <param name="facing">Where that hand points.</param>
        /// <param name="scale">The holder's body size.</param>
        public static HandShield For(HandShieldSpec s, Vec3 hand, Quat facing, float scale) => new HandShield
        {
            Center = hand + facing * new Vec3(0, (s.Above - s.Below) * 0.5f, s.Forward) * scale,
            Right = facing.RightDir, Up = facing.Up, Normal = facing.Forward,
            HalfWidth = s.Width * 0.5f * scale, HalfHeight = (s.Above + s.Below) * 0.5f * scale, Thickness = Depth * scale,
        };

        /// <summary>Does a ray hit the front? <paramref name="pad"/> grows it (projectile radius). From behind it is open.</summary>
        public bool Ray(Vec3 origin, Vec3 dir, float pad, out float t)
        {
            t = -1f;
            var toward = -Vec3.Dot(dir, Normal);
            if (toward < 1e-4f) return false;              // moving away from the front, or along it
            var inFront = Vec3.Dot(origin - Center, Normal);
            if (inFront < -Thickness) return false;        // already past it
            var dist = Math.Max(0f, inFront - pad) / toward;
            var p = origin + dir * dist - Center;
            if (Math.Abs(Vec3.Dot(p, Right)) > HalfWidth + pad || Math.Abs(Vec3.Dot(p, Up)) > HalfHeight + pad) return false;
            t = dist;
            return true;
        }

        /// <summary>True if it stands between <paramref name="from"/> (a blast, a swing) and <paramref name="target"/>.</summary>
        public bool Blocks(Vec3 from, Vec3 target)
        {
            if (Vec3.Dot(target - Center, Normal) >= 0f) return false; // the target is in front of it
            var d = target - from;
            var len = d.Length;
            return len > 1e-4f && Ray(from, d / len, 0f, out var t) && t <= len;
        }
    }
}
