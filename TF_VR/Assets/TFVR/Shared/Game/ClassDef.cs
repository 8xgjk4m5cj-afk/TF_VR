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
        /// <summary>On the ground: how fast you reach your run speed and how fast you stop (m/s per second).
        /// At or above <see cref="InstantAccel"/> the stick sets your speed directly (no momentum at all).</summary>
        public float Accel = InstantAccel;
        public const float InstantAccel = 1000f;
        /// <summary>In the air (ordinary jumps, not blast jumps): m/s per second the stick can add, up to your run speed
        /// and never past it. 0 = the old gentle air control (or steer-only when <see cref="AirSteerOnly"/>).
        /// At or above <see cref="InstantAccel"/> a pushed stick sets your air speed directly (blast jumps still only steer).</summary>
        public float AirAccel;
        public int Jumps = 1;
        public float JumpHeight = 1.1f;
        public float AirJumpHeight;            // height of double/multi jumps; 0 = same as JumpHeight
        /// <summary>In the air the move stick only turns your momentum (and brakes); it never adds speed.</summary>
        public bool AirSteerOnly;

        private static string F(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Special properties in plain words (stats sheet).</summary>
        public List<string> Notes()
        {
            var cn = new List<string>();
            if (Scale != 1) cn.Add($"body size x{F(Scale)}");
            cn.Add(Accel >= InstantAccel ? "instant ground control (the stick sets your speed)" : $"accel {F(Accel)} m/s^2 ({F(Speed / Math.Max(1f, Accel))} s to full speed)");
            if (AirAccel >= InstantAccel) cn.Add("instant air control on ordinary jumps (the stick sets your speed, up to run speed)");
            else if (AirAccel > 0) cn.Add($"air accel {F(AirAccel)} m/s^2 up to run speed ({F(Speed / AirAccel)} s)");
            else if (AirSteerOnly) cn.Add("air control only turns momentum");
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
                .Set("jumps", Jumps).Set("jumpHeight", JumpHeight).Set("airJumpHeight", AirJumpHeight).Set("airSteerOnly", AirSteerOnly);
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
                Accel = MathUtil.Clamp(j["accel"].AsFloat(d.Accel), 5f, 5000f),
                AirAccel = MathUtil.Clamp(j["airAccel"].AsFloat(d.AirAccel), 0f, 5000f),
                Jumps = MathUtil.Clamp(j["jumps"].AsInt(d.Jumps), 0, 4), JumpHeight = MathUtil.Clamp(j["jumpHeight"].AsFloat(d.JumpHeight), 0f, 6f),
                AirJumpHeight = MathUtil.Clamp(j["airJumpHeight"].AsFloat(d.AirJumpHeight), 0f, 8f),
                AirSteerOnly = j["airSteerOnly"].AsBool(d.AirSteerOnly),
            };
        }
    }
}
