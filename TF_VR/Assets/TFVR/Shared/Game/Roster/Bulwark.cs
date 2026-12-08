// Bulwark (heavy): meat shield (1.5x body) that forces enemies out of his path.
using System.Collections.Generic;

namespace TFVR.Shared.Game
{
    public static partial class Roster
    {
        private static ClassDef Bulwark() => new ClassDef
        {
            Id = "bulwark", Name = "Bulwark", Color = "#7a5c3e",
            Description = "Huge health, huge body and a minigun. Slows down while firing.",
            Health = 300, Speed = 2.8f, JumpHeight = 0.9f, Scale = 1.5f,
            Weapons = { "minigun", "shotgun_bulwark", "fists" },
        };

        private static IEnumerable<WeaponDef> BulwarkWeapons() => new[]
        {
            // ---------------------------------------------------------------- primary
            new WeaponDef
            {
                Id = "minigun", Name = "Minigun", Slot = 0, Kind = WeaponKind.Hitscan, Model = "minigun",
                Description = "A wall of bullets once it spins up.",
                Damage = 9, Pellets = 4, Spread = 3f, FireInterval = 0.1f, Automatic = true, Range = 0, FalloffStart = 8, FalloffEnd = 30, FalloffMin = 0.5f,
                ClipSize = 200, MaxReserve = 0, ReloadTime = 0, SpinUp = 0.85f, FiringMoveScale = 0.45f,
            },
            new WeaponDef
            {
                Id = "quickspin", Name = "Quickspin", Slot = 0, Kind = WeaponKind.Hitscan, Model = "minigun",
                // Owner 2026-12-08: like TF2's Tomislav taken further. No spin-up, few hard bullets, tight spread: half the
                // minigun's damage per second up close and far more at range, but one bullet at a time is poor against a crowd.
                Description = "No spin-up: fires at once. Few, hard, accurate bullets for long range. Poor against a crowd.",
                Damage = 36, Pellets = 1, Spread = 0.6f, FireInterval = 0.2f, Automatic = true, Range = 0, FalloffStart = 25, FalloffEnd = 60, FalloffMin = 0.7f,
                ClipSize = 120, MaxReserve = 0, ReloadTime = 0, FiringMoveScale = 0.7f,
            },

            // ---------------------------------------------------------------- secondary
            new WeaponDef
            {
                Id = "shotgun_bulwark", Name = "Shotgun", Slot = 1, Kind = WeaponKind.Hitscan, Model = "shotgun",
                Description = "Reliable close-range backup.",
                Damage = 6, Pellets = 10, Spread = 3.8f, FireInterval = 0.15f, Range = 0, FalloffStart = 10, FalloffEnd = 40, FalloffMin = 0.4f,
                ClipSize = 6, MaxReserve = 32, ReloadTime = 2.0f, ReloadStyle = "single", InsertInterval = 0.3f,
            },
            new WeaponDef
            {
                Id = "riot_scatter", Name = "Riot Scatter", Slot = 1, Kind = WeaponKind.Hitscan, Model = "shotgun",
                Description = "Wide, dense spray with a bigger tube. Clears doorways.",
                Damage = 5, Pellets = 14, Spread = 5.3f, FireInterval = 0.2f, Range = 0, FalloffStart = 6, FalloffEnd = 25, FalloffMin = 0.3f,
                ClipSize = 8, MaxReserve = 32, ReloadTime = 2.4f, ReloadStyle = "single", InsertInterval = 0.3f,
            },

            // ---------------------------------------------------------------- melee
            new WeaponDef
            {
                Id = "fists", Name = "Fists", Slot = 2, Kind = WeaponKind.Melee, Model = "melee",
                Description = "Heavy punches.",
                Damage = 65, FireInterval = 0.8f, Range = 1.5f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, ActiveMoveScale = 1.5f,
            },
            new WeaponDef
            {
                Id = "blast_door", Name = "Blast Door", Slot = 2, Kind = WeaponKind.Melee, Model = "hand_shield",
                Description = "A door you carry. It stops everything that hits its front, but your head sticks out and it is heavy to move.",
                Damage = 45, FireInterval = 0.8f, Range = 1.5f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, // no speed bonus
                HandShield = new HandShieldSpec
                {
                    Width = 0.8f, Above = 0.3f, Below = 0.95f, Forward = 0.1f, BlastResist = 1f,
                    Strength = 14f, TurnStrength = 900f, BashSpeed = 1.3f,
                },
            },
        };
    }
}
