// Marksman (sniper): CoD-style quickscoping / pure gunplay. Not fully designed yet.
using System.Collections.Generic;

namespace TFVR.Shared.Game
{
    public static partial class Roster
    {
        private static ClassDef Marksman() => new ClassDef
        {
            Id = "marksman", Name = "Marksman", Color = "#6b8f3a",
            Description = "Long range. Patient shots charge up; headshots triple.",
            Health = 125, Speed = 3.8f,
            Weapons = { "rifle", "smg", "machete" },
        };

        private static IEnumerable<WeaponDef> MarksmanWeapons() => new[]
        {
            // ---------------------------------------------------------------- primary
            new WeaponDef
            {
                Id = "rifle", Name = "Charge Rifle", Slot = 0, Kind = WeaponKind.Hitscan, Model = "rifle",
                Description = "Wait between shots to charge up to triple damage.",
                Damage = 50, FireInterval = 1.5f, Range = 0, FalloffStart = 1000, FalloffEnd = 1000,
                HeadshotMultiplier = 3, ChargeTime = 3.3f, ChargeMultiplier = 3f,
                ClipSize = 25, MaxReserve = 0, ReloadTime = 0,
            },
            new WeaponDef
            {
                Id = "snap_rifle", Name = "Snap Rifle", Slot = 0, Kind = WeaponKind.Hitscan, Model = "rifle",
                Description = "No charge, fast follow-ups. Quickscope: flick and click for the head.",
                Damage = 45, FireInterval = 0.85f, Range = 0, FalloffStart = 1000, FalloffEnd = 1000,
                HeadshotMultiplier = 2.5f, ClipSize = 25, MaxReserve = 0, ReloadTime = 0,
            },

            // ---------------------------------------------------------------- secondary
            new WeaponDef
            {
                Id = "smg", Name = "SMG", Slot = 1, Kind = WeaponKind.Hitscan, Model = "smg",
                Description = "Spray for when they get close.",
                Damage = 8, Spread = 2.5f, FireInterval = 0.105f, Automatic = true, Range = 0, FalloffStart = 10, FalloffEnd = 35, FalloffMin = 0.5f,
                ClipSize = 25, MaxReserve = 75, ReloadTime = 1.1f,
            },
            new WeaponDef
            {
                Id = "sidearm_magnum", Name = "Sidearm Magnum", Slot = 1, Kind = WeaponKind.Hitscan, Model = "pistol",
                Description = "Accurate hand cannon; headshots count.",
                Damage = 30, Spread = 0.3f, FireInterval = 0.45f, Range = 0, FalloffStart = 20, FalloffEnd = 50, FalloffMin = 0.6f,
                HeadshotMultiplier = 1.5f, ClipSize = 8, MaxReserve = 32, ReloadTime = 1.4f,
            },

            // ---------------------------------------------------------------- melee
            new WeaponDef
            {
                Id = "machete", Name = "Machete", Slot = 2, Kind = WeaponKind.Melee, Model = "melee",
                Description = "Heavy swing.",
                Damage = 65, FireInterval = 0.8f, Range = 1.6f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, ActiveMoveScale = 1.5f,
            },
            new WeaponDef
            {
                Id = "survival_knife", Name = "Survival Knife", Slot = 2, Kind = WeaponKind.Melee, Model = "melee",
                Description = "Fast stabs and fast feet for getting back to your perch.",
                Damage = 40, FireInterval = 0.45f, Range = 1.4f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, ActiveMoveScale = 1.7f,
            },
        };
    }
}
