// What a class can be. The actual classes live one per file in Roster/.
using System;
using System.Collections.Generic;

namespace TFVR.Shared.Game
{
    public sealed class ClassDef
    {
        // ---------------------------------------------------------------- identity
        public string Id = "class";
        public string Name = "Class";
        public string Description = "";
        public string Color = "#cccccc";
        /// <summary>Stock loadout: weapon ids for slot 0 (primary), 1 (secondary), 2 (melee). Other weapons whose
        /// WeaponDef.ClassId/Slot match this class can be picked instead on the loadout screen.</summary>
        public List<string> Weapons = new List<string>();

        // ---------------------------------------------------------------- body & health
        public int Health = 150;
        public float Regen;                    // hp per second, after 2 s without damage
        /// <summary>Body size for hitboxes and how others see you (1 = normal). Your own view is unchanged.</summary>
        public float Scale = 1;

        // ---------------------------------------------------------------- movement
        public float Speed = 3.5f;
        /// <summary>On the ground: how fast you reach your run speed and how fast you stop (m/s per second).</summary>
        public float Accel = 80f;
        /// <summary>In the air (ordinary jumps, not blast jumps): m/s per second the stick can add, up to your run speed
        /// and never past it. 0 = the old gentle air control (or steer-only when <see cref="AirSteerOnly"/>).</summary>
        public float AirAccel;
        public int Jumps = 1;
        public float JumpHeight = 1.1f;
        public float AirJumpHeight;            // height of double/multi jumps; 0 = same as JumpHeight
        /// <summary>In the air the move stick only turns your momentum (and brakes); it never adds speed.</summary>
        public bool AirSteerOnly;

        // ---------------------------------------------------------------- barrier wall (ShieldWall.cs)
        /// <summary>A flat translucent wall you raise and lower with alt-fire. It swings around your body toward where the
        /// off hand points: point level to push it out to ShieldDistance, point up or down to pull it in to
        /// ShieldMinDistance. ShieldArc = how wide it is in degrees as seen from your body (0 = no wall).</summary>
        public float ShieldArc;
        public float ShieldDistance = 2.5f;    // m, farthest (off hand pointing level)
        public float ShieldMinDistance = 0.8f; // m, closest (off hand pointing straight up or down)
        public float ShieldHeight = 2.4f;      // m, from the feet up
        public float ShieldBlastResist = 1f;   // fraction of blast damage AND knockback stopped for players behind it
        public float ShieldBulletResist = 1f;  // fraction of bullet damage the wall soaks up (1 = bullets stop at it)
        /// <summary>The wall's own hit points: damage it stops comes off these. At 0 it breaks.</summary>
        public float ShieldHealth = 500f;
        /// <summary>Once raised it stays up until it breaks, losing this many hp per second on its own (0 = never wears out).</summary>
        public float ShieldDrain = 10f;
        /// <summary>After it breaks it recharges from ShieldRegenSlow (nearly empty) up to ShieldRegenFast (nearly full)
        /// hp per second, and can be raised again only when full.</summary>
        public float ShieldRegenSlow = 8f, ShieldRegenFast = 30f;
        /// <summary>When it breaks, the wall's owner alone takes this much less damage for ShieldBreakResistTime s, to retreat.</summary>
        public float ShieldBreakResist = 0.5f;
        public float ShieldBreakResistTime = 3f;

        private static string F(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Special properties in plain words (stats sheet).</summary>
        public List<string> Notes()
        {
            var cn = new List<string>();
            if (Scale != 1) cn.Add($"body size x{F(Scale)}");
            cn.Add($"accel {F(Accel)} m/s^2 ({F(Speed / Math.Max(1f, Accel))} s to full speed)");
            if (AirAccel > 0) cn.Add($"air accel {F(AirAccel)} m/s^2 up to run speed ({F(Speed / AirAccel)} s)");
            else if (AirSteerOnly) cn.Add("air control only turns momentum");
            if (ShieldArc > 0)
            {
                double Width(float d) => 2.0 * d * Math.Tan(ShieldArc * 0.5 * Math.PI / 180.0);
                var drain = ShieldDrain > 0 ? $", wears down {F(ShieldDrain)} hp/s (lasts {F(ShieldHealth / ShieldDrain)} s untouched)" : "";
                var recharge = ShieldRegenFast > ShieldRegenSlow && ShieldRegenSlow > 0
                    ? ShieldHealth / (ShieldRegenFast - ShieldRegenSlow) * (float)Math.Log(ShieldRegenFast / ShieldRegenSlow)
                    : ShieldHealth / Math.Max(0.1f, ShieldRegenSlow);
                cn.Add($"barrier wall (alt-fire to raise; stays up until it breaks): {F(ShieldArc)} degrees wide, {F(ShieldMinDistance)}-{F(ShieldDistance)} m out " +
                       $"({F((float)Width(ShieldMinDistance))}-{F((float)Width(ShieldDistance))} m wide), {F(ShieldHealth)} hp{drain}, stops {F(ShieldBulletResist * 100)}% of bullets and " +
                       $"{F(ShieldBlastResist * 100)}% of blasts; when it breaks you take {F(ShieldBreakResist * 100)}% less damage for {F(ShieldBreakResistTime)} s, " +
                       $"then it recharges {F(ShieldRegenSlow)}-{F(ShieldRegenFast)} hp/s (about {F(recharge)} s) before it can be raised again");
            }
            return cn;
        }

        public JsonValue ToJson()
        {
            var weapons = JsonValue.NewArray();
            foreach (var w in Weapons) weapons.Add(JsonValue.From(w));
            return JsonValue.NewObject()
                .Set("id", Id).Set("name", Name).Set("description", Description).Set("color", Color).Set("weapons", weapons)
                .Set("health", Health).Set("regen", Regen).Set("scale", Scale)
                .Set("speed", Speed).Set("accel", Accel).Set("airAccel", AirAccel)
                .Set("jumps", Jumps).Set("jumpHeight", JumpHeight).Set("airJumpHeight", AirJumpHeight).Set("airSteerOnly", AirSteerOnly)
                .Set("shieldArc", ShieldArc).Set("shieldDistance", ShieldDistance).Set("shieldMinDistance", ShieldMinDistance).Set("shieldHeight", ShieldHeight)
                .Set("shieldBlastResist", ShieldBlastResist).Set("shieldBulletResist", ShieldBulletResist).Set("shieldHealth", ShieldHealth)
                .Set("shieldRegenSlow", ShieldRegenSlow).Set("shieldRegenFast", ShieldRegenFast).Set("shieldDrain", ShieldDrain)
                .Set("shieldBreakResist", ShieldBreakResist).Set("shieldBreakResistTime", ShieldBreakResistTime);
        }

        /// <summary>Reads a class; any field left out keeps the value from <paramref name="d"/> (the built-in class with the same id).</summary>
        public static ClassDef FromJson(JsonValue j, ClassDef d = null)
        {
            d ??= new ClassDef();
            return new ClassDef
            {
                Id = j["id"].AsString(d.Id), Name = j["name"].AsString(d.Name), Description = j["description"].AsString(d.Description),
                Color = j["color"].AsString(d.Color),
                Weapons = j.Has("weapons") ? j["weapons"].AsStringList() : new List<string>(d.Weapons),
                Health = Math.Max(1, j["health"].AsInt(d.Health)), Regen = j["regen"].AsFloat(d.Regen),
                Scale = MathUtil.Clamp(j["scale"].AsFloat(d.Scale), 0.5f, 2f),
                Speed = MathUtil.Clamp(j["speed"].AsFloat(d.Speed), 0.5f, 15f),
                Accel = MathUtil.Clamp(j["accel"].AsFloat(d.Accel), 5f, 400f),
                AirAccel = MathUtil.Clamp(j["airAccel"].AsFloat(d.AirAccel), 0f, 400f),
                Jumps = MathUtil.Clamp(j["jumps"].AsInt(d.Jumps), 0, 4), JumpHeight = MathUtil.Clamp(j["jumpHeight"].AsFloat(d.JumpHeight), 0f, 6f),
                AirJumpHeight = MathUtil.Clamp(j["airJumpHeight"].AsFloat(d.AirJumpHeight), 0f, 8f),
                AirSteerOnly = j["airSteerOnly"].AsBool(d.AirSteerOnly),
                ShieldArc = MathUtil.Clamp(j["shieldArc"].AsFloat(d.ShieldArc), 0f, 170f),
                ShieldDistance = MathUtil.Clamp(j["shieldDistance"].AsFloat(d.ShieldDistance), 0.3f, 6f),
                ShieldMinDistance = MathUtil.Clamp(j["shieldMinDistance"].AsFloat(d.ShieldMinDistance), 0.3f, 6f),
                ShieldHeight = MathUtil.Clamp(j["shieldHeight"].AsFloat(d.ShieldHeight), 0.3f, 5f),
                ShieldBlastResist = MathUtil.Clamp01(j["shieldBlastResist"].AsFloat(d.ShieldBlastResist)),
                ShieldBulletResist = MathUtil.Clamp01(j["shieldBulletResist"].AsFloat(d.ShieldBulletResist)),
                ShieldHealth = MathUtil.Clamp(j["shieldHealth"].AsFloat(d.ShieldHealth), 1f, 10000f),
                ShieldRegenSlow = Math.Max(0, j["shieldRegenSlow"].AsFloat(d.ShieldRegenSlow)),
                ShieldRegenFast = Math.Max(0, j["shieldRegenFast"].AsFloat(d.ShieldRegenFast)),
                ShieldDrain = Math.Max(0, j["shieldDrain"].AsFloat(d.ShieldDrain)),
                ShieldBreakResist = MathUtil.Clamp01(j["shieldBreakResist"].AsFloat(d.ShieldBreakResist)),
                ShieldBreakResistTime = Math.Max(0, j["shieldBreakResistTime"].AsFloat(d.ShieldBreakResistTime)),
            };
        }
    }
}
