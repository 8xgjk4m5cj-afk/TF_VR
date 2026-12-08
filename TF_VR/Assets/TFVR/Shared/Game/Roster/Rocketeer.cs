// Rocketeer (soldier): "goes apeshit". Free rocket jumps: no self-damage unless the blast also hits an enemy.
using System.Collections.Generic;

namespace TFVR.Shared.Game
{
    public static partial class Roster
    {
        private static ClassDef Rocketeer() => new ClassDef
        {
            Id = "rocketeer", Name = "Rocketeer", Color = "#c8553d",
            Description = "Splash damage soldier. Rocket-jump with your own blasts.",
            Health = 200, Speed = 3.4f,
            Weapons = { "rocket_launcher", "shotgun", "shovel" },
        };

        private static IEnumerable<WeaponDef> RocketeerWeapons() => new[]
        {
            // ---------------------------------------------------------------- primary
            new WeaponDef
            {
                Id = "rocket_launcher", Name = "Rocket Launcher", Slot = 0, Kind = WeaponKind.Projectile, Model = "rocket",
                Description = "Big splash, big jumps.",
                Damage = 90, FireInterval = 0.8f, Range = 200, ProjectileSpeed = 20, ProjectileRadius = 0.12f,
                SplashRadius = 3.0f, SelfDamageScale = 0.6f, Knockback = 8.5f, SelfDamageNeedsEnemyHit = true,
                AirKnockbackHorizontal = 2.5f, AirKnockbackVertical = 2f, Crosshair = true,
                ClipSize = 4, MaxReserve = 20, ReloadTime = 2.4f, ReloadStyle = "single", InsertInterval = 0.375f,
            },
            new WeaponDef
            {
                Id = "pinpoint_launcher", Name = "Pinpoint Launcher", Slot = 0, Kind = WeaponKind.Projectile, Model = "rocket",
                Description = "Fast rockets that hit hard but barely splash. Aim for bodies, not feet.",
                Damage = 110, FireInterval = 0.8f, Range = 200, ProjectileSpeed = 50, /* owner 2026-12-08: faster, was 34 */ ProjectileRadius = 0.1f,
                SplashRadius = 1.3f, DirectHitMultiplier = 1.2f, SelfDamageScale = 0.6f, Knockback = 9f, SelfDamageNeedsEnemyHit = true,
                AirKnockbackHorizontal = 2.5f, AirKnockbackVertical = 2f, Crosshair = true,
                ClipSize = 4, MaxReserve = 20, ReloadTime = 2.4f, ReloadStyle = "single", InsertInterval = 0.375f,
            },

            // ---------------------------------------------------------------- secondary
            new WeaponDef
            {
                Id = "shotgun", Name = "Shotgun", Slot = 1, Kind = WeaponKind.Hitscan, Model = "shotgun",
                Description = "Reliable close-range backup.",
                Damage = 6, Pellets = 10, Spread = 3.8f, FireInterval = 0.15f, Range = 0, FalloffStart = 10, FalloffEnd = 40, FalloffMin = 0.4f,
                ClipSize = 6, MaxReserve = 32, ReloadTime = 2.0f, ReloadStyle = "single", InsertInterval = 0.3f,
            },
            new WeaponDef
            {
                Id = "slug_gun", Name = "Slug Gun", Slot = 1, Kind = WeaponKind.Hitscan, Model = "shotgun",
                Description = "One solid slug instead of pellets: reaches much farther.",
                Damage = 50, Spread = 0.3f, FireInterval = 0.6f, Range = 0, FalloffStart = 20, FalloffEnd = 50, FalloffMin = 0.6f,
                ClipSize = 4, MaxReserve = 24, ReloadTime = 2.0f, ReloadStyle = "single", InsertInterval = 0.35f,
            },

            // ---------------------------------------------------------------- melee
            new WeaponDef
            {
                Id = "shovel", Name = "Shovel", Slot = 2, Kind = WeaponKind.Melee, Model = "melee",
                Description = "Heavy swing.",
                Damage = 65, FireInterval = 0.8f, Range = 1.7f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, ActiveMoveScale = 1.5f,
            },
            new WeaponDef
            {
                Id = "trench_spade", Name = "Trench Spade", Slot = 2, Kind = WeaponKind.Melee, Model = "melee",
                Description = "Lighter hits that patch you up: half the damage you deal heals you.",
                Damage = 50, FireInterval = 0.7f, Range = 1.7f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, ActiveMoveScale = 1.3f,
                LifeSteal = 0.5f,
            },
        };
    }
}
