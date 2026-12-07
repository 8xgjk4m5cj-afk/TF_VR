// A barrier shield carried by a weapon (WeaponDef.Shield): a curved, translucent wall around the body, steered by
// the off hand and open while the Special button (off-hand trigger) is held. It runs on an energy bar: open, it
// drains by itself and from every hit it stops; closed, it refills after a short delay. Emptying the bar forces a
// cooldown before it can be opened again. Every number here can be overridden per server in gamedefs.json
// ("shield": { ... } inside the weapon).
using System;

namespace TFVR.Shared.Game
{
    public sealed class ShieldSpec
    {
        // ---------------------------------------------------------------- shape
        /// <summary>Width in degrees around the body. The wall is a slice of a circle centred on you, so it curves
        /// more the closer it is.</summary>
        public float Arc = 60f;
        public float Distance = 3.75f;     // m from the body axis when the off hand points level (farthest)
        public float MinDistance = 0.8f;   // m when the off hand points straight up or down (closest)
        public float Height = 3.2f;        // m tall (taller than the Bulwark)
        public float Lift = 0.2f;          // m the bottom edge floats above the feet

        // ---------------------------------------------------------------- feel
        /// <summary>The wall follows the hand like a heavy turret: it eases toward the hand (Smoothing = seconds to
        /// cover most of the gap) and never swings faster than TurnSpeed degrees per second.</summary>
        public float Smoothing = 0.15f;
        public float TurnSpeed = 220f;

        // ---------------------------------------------------------------- protection
        public float BlastResist = 1f;     // fraction of blast damage AND knockback stopped for teammates behind it
        public float BulletResist = 1f;    // fraction of bullet damage it stops (1 = bullets stop at it)

        // ---------------------------------------------------------------- energy bar
        public float Energy = 10000f;      // the full bar, in hit points of damage it can soak
        public float Drain = 400f;         // energy per second spent just by being open
        public float DamageScale = 1f;     // energy lost per point of damage it stops
        public float RegenDelay = 1.5f;    // s after closing before it refills
        public float RegenSlow = 250f;     // refill per second when nearly empty ...
        public float RegenFast = 750f;     // ... up to this when nearly full
        public float Cooldown = 6f;        // s locked (no refill, can't open) after the bar hits zero
        public float BreakResist = 0.5f;   // when it breaks, its owner alone takes this much less damage ...
        public float BreakResistTime = 3f; // ... for this many seconds, to retreat

        private static string F(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>One line for the stats sheet.</summary>
        public string Describe()
        {
            double Width(float d) => 2.0 * d * Math.Sin(Arc * 0.5 * Math.PI / 180.0);
            var openFor = Drain > 0 ? $", open {F(Energy / Drain)} s untouched" : "";
            return $"barrier shield (hold Special / off-hand trigger): {F(Arc)} degrees, curved, {F(MinDistance)}-{F(Distance)} m out " +
                   $"({F((float)Width(MinDistance))}-{F((float)Width(Distance))} m wide), {F(Height)} m tall; {F(Energy)} energy, " +
                   $"drains {F(Drain)}/s while open{openFor} and {F(DamageScale)} per damage stopped; refills {F(RegenSlow)}-{F(RegenFast)}/s " +
                   $"{F(RegenDelay)} s after closing; empty = {F(Cooldown)} s cooldown and {F(BreakResist * 100)}% less damage for {F(BreakResistTime)} s";
        }

        public JsonValue ToJson() => JsonValue.NewObject()
            .Set("arc", Arc).Set("distance", Distance).Set("minDistance", MinDistance).Set("height", Height).Set("lift", Lift)
            .Set("smoothing", Smoothing).Set("turnSpeed", TurnSpeed)
            .Set("blastResist", BlastResist).Set("bulletResist", BulletResist)
            .Set("energy", Energy).Set("drain", Drain).Set("damageScale", DamageScale).Set("regenDelay", RegenDelay)
            .Set("regenSlow", RegenSlow).Set("regenFast", RegenFast).Set("cooldown", Cooldown)
            .Set("breakResist", BreakResist).Set("breakResistTime", BreakResistTime);

        /// <summary>Reads a "shield" object; missing fields keep the values of <paramref name="d"/> (or the defaults).</summary>
        public static ShieldSpec FromJson(JsonValue j, ShieldSpec d = null)
        {
            d ??= new ShieldSpec();
            return new ShieldSpec
            {
                Arc = MathUtil.Clamp(j["arc"].AsFloat(d.Arc), 1f, 170f),
                Distance = Math.Max(0.3f, j["distance"].AsFloat(d.Distance)),
                MinDistance = Math.Max(0.3f, j["minDistance"].AsFloat(d.MinDistance)),
                Height = Math.Max(0.2f, j["height"].AsFloat(d.Height)),
                Lift = j["lift"].AsFloat(d.Lift),
                Smoothing = Math.Max(0, j["smoothing"].AsFloat(d.Smoothing)),
                TurnSpeed = Math.Max(1f, j["turnSpeed"].AsFloat(d.TurnSpeed)),
                BlastResist = MathUtil.Clamp01(j["blastResist"].AsFloat(d.BlastResist)),
                BulletResist = MathUtil.Clamp01(j["bulletResist"].AsFloat(d.BulletResist)),
                Energy = Math.Max(1f, j["energy"].AsFloat(d.Energy)),
                Drain = Math.Max(0, j["drain"].AsFloat(d.Drain)),
                DamageScale = Math.Max(0, j["damageScale"].AsFloat(d.DamageScale)),
                RegenDelay = Math.Max(0, j["regenDelay"].AsFloat(d.RegenDelay)),
                RegenSlow = Math.Max(0, j["regenSlow"].AsFloat(d.RegenSlow)),
                RegenFast = Math.Max(0, j["regenFast"].AsFloat(d.RegenFast)),
                Cooldown = Math.Max(0, j["cooldown"].AsFloat(d.Cooldown)),
                BreakResist = MathUtil.Clamp01(j["breakResist"].AsFloat(d.BreakResist)),
                BreakResistTime = Math.Max(0, j["breakResistTime"].AsFloat(d.BreakResistTime)),
            };
        }

        public ShieldSpec Clone() => (ShieldSpec)MemberwiseClone();
    }

    /// <summary>
    /// Where a shield points, smoothed like a turret so it trails the hand slightly instead of jittering. The server
    /// and every client run the same smoothing from the same hand pose, so they agree to within a frame.
    /// </summary>
    public struct ShieldAim
    {
        public bool Valid;
        public float Yaw;      // degrees, 0 = +Z, 90 = +X
        public float Distance; // m

        /// <summary>The raw target: the off hand's horizontal direction and pitch (level = far, up/down = near).</summary>
        public static void Target(ShieldSpec s, Vec3 pointing, Vec3 lean, out float yaw, out float distance)
        {
            var flatLen = (float)Math.Sqrt(pointing.x * pointing.x + pointing.z * pointing.z);
            var pitch = (float)(Math.Atan2(Math.Abs(pointing.y), Math.Max(1e-5f, flatLen)) * 180.0 / Math.PI);
            distance = MathUtil.Lerp(Math.Min(s.MinDistance, s.Distance), s.Distance, 1f - MathUtil.Clamp01(pitch / 90f));
            var x = pointing.x;
            var z = pointing.z;
            if (flatLen < 1e-2f)
            {
                // Pointing straight up or down: use the lean direction (head offset from the feet), else +Z.
                x = lean.x; z = lean.z;
                if (x * x + z * z < 1e-4f) { x = 0; z = 1; }
            }
            yaw = (float)(Math.Atan2(x, z) * 180.0 / Math.PI);
        }

        /// <summary>Moves this aim toward the hand. Call every frame/tick; <see cref="Valid"/> false snaps.</summary>
        public void Step(ShieldSpec s, Vec3 pointing, Vec3 lean, float dt)
        {
            Target(s, pointing, lean, out var yaw, out var distance);
            if (!Valid || dt <= 0) { Yaw = yaw; Distance = distance; Valid = true; return; }
            var k = s.Smoothing > 0 ? 1f - (float)Math.Exp(-dt / s.Smoothing) : 1f;
            var delta = DeltaAngle(Yaw, yaw) * k;
            var maxStep = s.TurnSpeed * dt;
            Yaw = Wrap(Yaw + MathUtil.Clamp(delta, -maxStep, maxStep));
            Distance += (distance - Distance) * k;
        }

        public static float DeltaAngle(float from, float to) => Wrap(to - from);

        private static float Wrap(float a)
        {
            a %= 360f;
            if (a > 180f) a -= 360f;
            if (a < -180f) a += 360f;
            return a;
        }
    }
}
