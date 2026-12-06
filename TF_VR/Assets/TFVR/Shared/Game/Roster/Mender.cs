// Mender (medic): heal beam chain and speed match. The stock Heal Beam builds a kritz charge; the Triage Beam
// is always on and auto-targets, doubles your walk speed and carries the barrier shield (main trigger while the
// beam is out; Special / off-hand trigger otherwise).
using System.Collections.Generic;

namespace TFVR.Shared.Game
{
    public static partial class Roster
    {
        private static ClassDef Mender() => new ClassDef
        {
            Id = "mender", Name = "Mender", Color = "#5fb49c",
            Description = "Heals and overheals teammates with the beam, and charges kritz or a barrier shield. Regenerates.",
            Health = 150, Speed = 4.0f, Regen = 3,
            Weapons = { "heal_beam", "syringe_gun", "bonesaw" },
        };

        private static IEnumerable<WeaponDef> MenderWeapons() => new[]
        {
            // ---------------------------------------------------------------- primary
            new WeaponDef
            {
                Id = "heal_beam", Name = "Heal Beam", Slot = 0, Kind = WeaponKind.Beam, Model = "beam",
                Description = "Steady heals and big overheal. Healing charges KRITZ: Special (off-hand trigger) gives you and your patient crits.",
                FireInterval = 0.1f, Automatic = true, Range = 12, ClipSize = 0, MaxReserve = 0, ReloadTime = 0,
                HealRate = 30, OverhealMax = 1.5f, BeamChain = 1f, BeamMatchSpeed = true,
                KritzBuildTime = 40f, KritzDuration = 8f, // 40 s of healing fills it; 8 s of crits
            },
            new WeaponDef
            {
                Id = "triage_beam", Name = "Triage Beam", Slot = 0, Kind = WeaponKind.Beam, Model = "beam",
                Description = "Always on: heals the most injured teammate in range by itself. Doubles your walk speed while out. Your trigger raises and lowers a barrier shield.",
                FireInterval = 0.1f, Automatic = true, Range = 12, ClipSize = 0, MaxReserve = 0, ReloadTime = 0,
                HealRate = 45, OverhealMax = 1.15f, BeamChain = 1f, BeamMatchSpeed = true,
                BeamAutoTarget = true, ActiveMoveScale = 2f,
                BeamAlwaysOn = true, ShieldOnFire = true, // owner 2026-12-05: no trigger needed to heal; trigger = shield
                // The barrier shield: every number is explained in ShieldSpec.cs.
                Shield = new ShieldSpec
                {
                    Arc = 60f, Distance = 3.75f, MinDistance = 0.8f, Height = 3.2f, Lift = 0.2f,
                    Smoothing = 0.15f, TurnSpeed = 220f,
                    BlastResist = 1f, BulletResist = 1f,
                    Energy = 10000f, Drain = 400f, DamageScale = 1f, // open 25 s if untouched
                    RegenDelay = 1.5f, RegenSlow = 250f, RegenFast = 750f, // empty to full in about 22 s
                    Cooldown = 6f, BreakResist = 0.5f, BreakResistTime = 3f,
                },
            },

            // ---------------------------------------------------------------- secondary
            new WeaponDef
            {
                Id = "syringe_gun", Name = "Syringe Gun", Slot = 1, Kind = WeaponKind.Projectile, Model = "syringe",
                Description = "Stream of arcing needles.",
                Damage = 10, FireInterval = 0.105f, Automatic = true, Range = 80, ProjectileSpeed = 30, ProjectileGravity = 0.3f, ProjectileRadius = 0.05f,
                ClipSize = 40, MaxReserve = 150, ReloadTime = 1.6f, ReloadStyle = "magazine",
            },
            new WeaponDef
            {
                Id = "leech_darts", Name = "Leech Darts", Slot = 1, Kind = WeaponKind.Projectile, Model = "syringe",
                Description = "Slower, harder darts that heal you for half the damage they deal.",
                Damage = 22, FireInterval = 0.35f, Range = 80, ProjectileSpeed = 42, ProjectileGravity = 0.15f, ProjectileRadius = 0.05f,
                ClipSize = 10, MaxReserve = 60, ReloadTime = 1.6f, ReloadStyle = "magazine", LifeSteal = 0.5f,
            },

            // ---------------------------------------------------------------- melee
            new WeaponDef
            {
                Id = "bonesaw", Name = "Bonesaw", Slot = 2, Kind = WeaponKind.Melee, Model = "melee",
                Description = "Heavy swing.",
                Damage = 65, FireInterval = 0.8f, Range = 1.6f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, ActiveMoveScale = 1.5f,
            },
            new WeaponDef
            {
                Id = "vital_scalpel", Name = "Vital Scalpel", Slot = 2, Kind = WeaponKind.Melee, Model = "melee",
                Description = "Quick cuts; every point of damage heals you.",
                Damage = 35, FireInterval = 0.5f, Range = 1.5f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, ActiveMoveScale = 1.4f,
                LifeSteal = 1f,
            },
        };
    }
}
