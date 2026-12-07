// Marksman (sniper): CoD-style quickscoping / pure gunplay. Rifles reworked 2026-12-05 (scope, pierce, shove, style
// callouts); the class itself (health, speed, secondary) is still open.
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
            // Owner 2026-12-05: "as realistic, as fun, as crazy as possible". Both rifles have a real magnifying scope
            // (bring it to your eye), a bolt that racks after every shot, bullets that punch through bodies
            // (collaterals) and shove whoever they hit, and style callouts on kills (HEADSHOT, NO SCOPE, QUICKSCOPE,
            // COLLATERAL, MIDAIR, distance). Scope look/feel: SniperRifle.Tuning; callouts: MultiKill.Tuning.
            // Owner 2026-12-06: they hold a single round and are reloaded after every shot. 1 + 24 rounds is the same total
            // as before, and the timed reload (desktop, bots) ends just before FireInterval allows the next shot.
            new WeaponDef
            {
                Id = "rifle", Name = "Charge Rifle", Slot = 0, Kind = WeaponKind.Hitscan, Model = "rifle",
                Description = "6x scope, one round at a time. Wait between shots to charge up to triple damage; a charged bullet punches through two bodies and knocks people flying.",
                Damage = 50, FireInterval = 1.5f, Range = 0, FalloffStart = 1000, FalloffEnd = 1000,
                HeadshotMultiplier = 3, ChargeTime = 3.3f, ChargeMultiplier = 3f,
                ScopeZoom = 6f, Pierce = 2, HitKnockback = 11f,
                ClipSize = 1, MaxReserve = 24, ReloadTime = 1.4f, ReloadStyle = "single", InsertInterval = 0.3f,
            },
            new WeaponDef
            {
                Id = "snap_rifle", Name = "Snap Rifle", Slot = 0, Kind = WeaponKind.Hitscan, Model = "rifle",
                Description = "3x scope, one round at a time, no charge, fast follow-ups. Quickscope: raise, flick and click for the head.",
                Damage = 45, FireInterval = 0.85f, Range = 0, FalloffStart = 1000, FalloffEnd = 1000,
                HeadshotMultiplier = 2.5f, ScopeZoom = 3f, Pierce = 1, HitKnockback = 6f,
                ClipSize = 1, MaxReserve = 24, ReloadTime = 0.75f, ReloadStyle = "single", InsertInterval = 0.3f,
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
