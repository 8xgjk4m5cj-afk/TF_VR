// Runner (scout): flanks, dodges, surgically removes enemies.
using System.Collections.Generic;

namespace TFVR.Shared.Game
{
    public static partial class Roster
    {
        private static ClassDef Runner() => new ClassDef
        {
            Id = "runner", Name = "Runner", Color = "#e8c547",
            Description = "Fastest class. Double jump. Close-range scattergun bursts.",
            Health = 125, Speed = 9.0f, Accel = ClassDef.InstantAccel, AirAccel = ClassDef.InstantAccel,
            Jumps = 2, JumpHeight = 2.2f, AirJumpHeight = 2.2f, // second jump = first (owner, 2026-12-05)
            AirSteerOnly = true,
            Weapons = { "scattergun", "pistol", "bat" },
        };

        private static IEnumerable<WeaponDef> RunnerWeapons() => new[]
        {
            // ---------------------------------------------------------------- primary
            new WeaponDef
            {
                Id = "scattergun", Name = "Scattergun", Slot = 0, Kind = WeaponKind.Hitscan, Model = "scattergun",
                Description = "Six quick shells. Devastating up close.",
                Damage = 6, Pellets = 10, Spread = 3f, FireInterval = 0.15f, Range = 0, FalloffStart = 10, FalloffEnd = 40, FalloffMin = 0.4f,
                Crosshair = true, CrosshairStyle = "ring", // open circle showing the pellet spread
                ClipSize = 6, MaxReserve = 32, ReloadTime = 1.4f, ReloadStyle = "single", InsertInterval = 0.3f,
            },
            new WeaponDef
            {
                Id = "twin_burst", Name = "Twin Burst", Slot = 0, Kind = WeaponKind.Hitscan, Model = "scattergun",
                Description = "Two huge blasts, then a fast full reload. Ambush, then run.",
                Damage = 6, Pellets = 18, Spread = 4f, /* owner 2026-12-08: 18 pellets, was 14 (25 was too much) */ FireInterval = 0.3f, Range = 0, FalloffStart = 8, FalloffEnd = 30, FalloffMin = 0.35f,
                Crosshair = true, CrosshairStyle = "ring",
                ClipSize = 2, MaxReserve = 32, ReloadTime = 1.2f, ReloadStyle = "magazine",
            },

            // ---------------------------------------------------------------- secondary
            new WeaponDef
            {
                Id = "pistol", Name = "Pistol", Slot = 1, Kind = WeaponKind.Hitscan, Model = "pistol",
                Description = "Fast, accurate backup.",
                Damage = 15, Spread = 0.8f, FireInterval = 0.17f, Range = 0, FalloffStart = 12, FalloffEnd = 40, FalloffMin = 0.5f,
                ClipSize = 12, MaxReserve = 36, ReloadTime = 1.25f,
            },
            new WeaponDef
            {
                Id = "tack_driver", Name = "Tack Driver", Slot = 1, Kind = WeaponKind.Hitscan, Model = "pistol",
                Description = "Slow, heavy, pinpoint revolver. Rewards headshots.",
                Damage = 26, Spread = 0.2f, FireInterval = 0.4f, Range = 0, FalloffStart = 20, FalloffEnd = 50, FalloffMin = 0.6f,
                HeadshotMultiplier = 1.5f, ClipSize = 6, MaxReserve = 24, ReloadTime = 1.5f,
            },

            // ---------------------------------------------------------------- melee
            new WeaponDef
            {
                Id = "bat", Name = "Bat", Slot = 2, Kind = WeaponKind.Melee, Model = "melee",
                Description = "Quick swings. Run faster while it's out.",
                Damage = 35, FireInterval = 0.5f, Range = 1.6f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, ActiveMoveScale = 1.5f,
            },
            new WeaponDef
            {
                Id = "skip_stick", Name = "Skip Stick", Slot = 2, Kind = WeaponKind.Melee, Model = "melee",
                Description = "Even faster sprinting while held, but a flimsier body.",
                Damage = 25, FireInterval = 0.45f, Range = 1.5f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, ActiveMoveScale = 1.8f,
                MaxHealthBonus = -15,
            },
        };
    }
}
