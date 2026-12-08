// Bomber (demo): lays walls of damage behind the heavy, or lands high-damage direct hits.
using System.Collections.Generic;

namespace TFVR.Shared.Game
{
    public static partial class Roster
    {
        private static ClassDef Bomber() => new ClassDef
        {
            Id = "bomber", Name = "Bomber", Color = "#3f6c9e",
            Description = "Bouncing grenades, plus sticky bombs you detonate with grip.",
            Health = 175, Speed = 3.6f,
            Weapons = { "grenade_launcher", "sticky_launcher", "mallet" },
        };

        private static IEnumerable<WeaponDef> BomberWeapons() => new[]
        {
            // ---------------------------------------------------------------- primary
            new WeaponDef
            {
                Id = "grenade_launcher", Name = "Grenade Launcher", Slot = 0, Kind = WeaponKind.Projectile, Model = "grenade",
                Description = "Bouncing grenades on a fuse; direct hits hit harder.",
                // Owner 2026-12-08: splash 120 in the middle, 50 at the edge (was 100 and 50), 3.2 m (was 2.8). SelfDamageScale went from 0.6 to
                // 0.5 and the direct hit from x1.2 to x1.1, so grenade jumps cost the same and direct hits grow only a little.
                Damage = 120, FireInterval = 0.6f, Range = 200, ProjectileSpeed = 22.5f, ProjectileGravity = 1f, ProjectileRadius = 0.11f,
                SplashRadius = 3.2f, SplashEdge = 50f / 120f, SelfDamageScale = 0.5f, Knockback = 7f, Fuse = 2.3f, Bounce = true, DirectHitMultiplier = 1.1f,
                SelfKnockback = 1.25f, AirKnockbackHorizontal = 2.5f, AirKnockbackVertical = 2f, // grenade jumps fling like rocket jumps
                ClipSize = 4, MaxReserve = 16, ReloadTime = 2.4f, ReloadStyle = "single", InsertInterval = 0.45f,
            },
            new WeaponDef
            {
                Id = "impact_mortar", Name = "Impact Mortar", Slot = 0, Kind = WeaponKind.Projectile, Model = "grenade",
                Description = "No bounce, no fuse: shells burst the moment they touch anything.",
                Damage = 90, FireInterval = 0.6f, Range = 200, ProjectileSpeed = 26f, ProjectileGravity = 1f, ProjectileRadius = 0.11f,
                SplashRadius = 2.5f, SelfDamageScale = 0.6f, Knockback = 7f,
                SelfKnockback = 1.25f, AirKnockbackHorizontal = 2.5f, AirKnockbackVertical = 2f,
                ClipSize = 4, MaxReserve = 16, ReloadTime = 2.4f, ReloadStyle = "single", InsertInterval = 0.45f,
            },

            // ---------------------------------------------------------------- secondary
            new WeaponDef
            {
                Id = "sticky_launcher", Name = "Sticky Launcher", Slot = 1, Kind = WeaponKind.Projectile, Model = "sticky",
                Description = "Lay up to eight traps; grip detonates them.",
                Damage = 110, FireInterval = 0.6f, Range = 200, ProjectileSpeed = 19.2f, ProjectileGravity = 1f, ProjectileRadius = 0.1f,
                SplashRadius = 2.9f, SelfDamageScale = 0.5f, Knockback = 9f, Sticky = true, MaxActive = 8, ArmTime = 0.8f,
                SelfKnockback = 1.2f, AirKnockbackHorizontal = 2.5f, AirKnockbackVertical = 2f, // sticky jumps: a bit bigger than a rocket jump
                ClipSize = 8, MaxReserve = 24, ReloadTime = 2.7f, ReloadStyle = "single", InsertInterval = 0.4f,
            },
            new WeaponDef
            {
                Id = "siege_mines", Name = "Siege Mines", Slot = 1, Kind = WeaponKind.Projectile, Model = "sticky",
                Description = "Only three mines, slow to arm, but each one is a room-clearer.",
                Damage = 150, FireInterval = 0.9f, Range = 200, ProjectileSpeed = 15f, ProjectileGravity = 1f, ProjectileRadius = 0.12f,
                SplashRadius = 3.5f, SelfDamageScale = 0.5f, Knockback = 10f, Sticky = true, MaxActive = 3, ArmTime = 1.4f,
                SelfKnockback = 1.1f, AirKnockbackHorizontal = 2.5f, AirKnockbackVertical = 2f,
                ClipSize = 3, MaxReserve = 15, ReloadTime = 2.7f, ReloadStyle = "single", InsertInterval = 0.5f,
            },

            // ---------------------------------------------------------------- melee
            new WeaponDef
            {
                Id = "mallet", Name = "Mallet", Slot = 2, Kind = WeaponKind.Melee, Model = "melee",
                Description = "Heavy swing.",
                Damage = 65, FireInterval = 0.8f, Range = 1.7f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, ActiveMoveScale = 1.5f,
            },
            new WeaponDef
            {
                Id = "longcleaver", Name = "Longcleaver", Slot = 2, Kind = WeaponKind.Melee, Model = "melee",
                Description = "Long reach and big hits, but you start with less health.",
                Damage = 75, FireInterval = 0.9f, Range = 2.2f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, ActiveMoveScale = 1.3f,
                MaxHealthBonus = -25,
            },
        };
    }
}
