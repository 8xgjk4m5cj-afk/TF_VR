// Mender (medic): heal beam chain and speed match, plus the barrier wall (an uber stand-in) on alt-fire.
using System.Collections.Generic;

namespace TFVR.Shared.Game
{
    public static partial class Roster
    {
        private static ClassDef Mender() => new ClassDef
        {
            Id = "mender", Name = "Mender", Color = "#5fb49c",
            Description = "Heals and overheals teammates with the beam. Alt-fire raises a barrier wall. Regenerates.",
            Health = 150, Speed = 4.0f, Regen = 3,
            Weapons = { "heal_beam", "syringe_gun", "bonesaw" },
            // Barrier wall: see ClassDef for what each number means.
            ShieldArc = 60f, ShieldDistance = 2.5f, ShieldMinDistance = 0.8f, ShieldHeight = 2.4f,
            ShieldBlastResist = 1f, ShieldBulletResist = 1f, ShieldHealth = 500f,
            ShieldDrain = 10f,                          // hp/s while up: 500 hp lasts 50 s if nobody shoots it
            ShieldRegenSlow = 8f, ShieldRegenFast = 30f, // recharge after breaking: about 30 s from empty to full
            ShieldBreakResist = 0.5f, ShieldBreakResistTime = 3f,
        };

        private static IEnumerable<WeaponDef> MenderWeapons() => new[]
        {
            // ---------------------------------------------------------------- primary
            new WeaponDef
            {
                Id = "heal_beam", Name = "Heal Beam", Slot = 0, Kind = WeaponKind.Beam, Model = "beam",
                Description = "Steady heals and big overheal. You're pulled along with your patient.",
                FireInterval = 0.1f, Automatic = true, Range = 12, ClipSize = 0, MaxReserve = 0, ReloadTime = 0,
                HealRate = 30, OverhealMax = 1.5f, BeamChain = 1f, BeamMatchSpeed = true,
            },
            new WeaponDef
            {
                Id = "triage_beam", Name = "Triage Beam", Slot = 0, Kind = WeaponKind.Beam, Model = "beam",
                Description = "Heals 50% faster but barely overheals. Keeps a push alive, can't stack buffs.",
                FireInterval = 0.1f, Automatic = true, Range = 12, ClipSize = 0, MaxReserve = 0, ReloadTime = 0,
                HealRate = 45, OverhealMax = 1.15f, BeamChain = 1f, BeamMatchSpeed = true,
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
