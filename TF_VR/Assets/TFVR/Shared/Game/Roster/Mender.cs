// Mender (medic): heal beam chain and speed match. The Guardian Beam (stock) and the Fury Beam work like TF2's two
// classic medi guns: healing fills a charge that protects medic and patient, or gives the patient crits. The Triage
// Beam is always on and auto-targets, speeds up your walk and carries the barrier shield (hold the main trigger while
// the beam is out; hold Special / off-hand trigger otherwise).
using System.Collections.Generic;

namespace TFVR.Shared.Game
{
    public static partial class Roster
    {
        private static ClassDef Mender() => new ClassDef
        {
            Id = "mender", Name = "Mender", Color = "#5fb49c",
            Description = "Heals and overheals teammates with the beam. Pick a beam that protects, one that gives crits, or a barrier shield. Regenerates.",
            Health = 150, Speed = 4.0f, Regen = 3,
            Weapons = { "guardian_beam", "syringe_gun", "bonesaw" },
        };

        private static IEnumerable<WeaponDef> MenderWeapons() => new[]
        {
            // ---------------------------------------------------------------- primary
            // Owner 2026-12-06: replicas of TF2's stock medi gun and the Kritzkrieg, built from scratch (the old Heal Beam is
            // gone). The numbers are TF2's: 24 hp/s, three times that on someone not hurt for 15 s, overheal to 150%, full
            // after 40 s (Kritzkrieg 32 s), 8 s of effect, and 8.6 m (450 units) to connect, a fifth more to keep hold.
            // Names, look and sounds are our own because the Steam release can't use Valve's. BeamChain (dragged along
            // when the patient is blasted) is the owner's own extra. The rules around them: ChargeTuning in
            // ServerCore/GameServer.Combat.cs.
            new WeaponDef
            {
                Id = "guardian_beam", Name = "Guardian Beam", Slot = 0, Kind = WeaponKind.Beam, Model = "guardian",
                Description = "Hold the trigger on a teammate to heal them. Healing fills a charge: use it with Special (off-hand trigger) and nothing can hurt you or your patient.",
                FireInterval = 0.1f, Automatic = true, Range = 8.6f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0,
                HealRate = 24, OverhealMax = 1.5f, BeamChain = 1f, BeamMatchSpeed = true,
                BeamCharge = BeamCharge.Protect, BeamChargeBuild = 40f, BeamChargeLasts = 8f,
            },
            new WeaponDef
            {
                Id = "fury_beam", Name = "Fury Beam", Slot = 0, Kind = WeaponKind.Beam, Model = "fury",
                Description = "Hold the trigger on a teammate to heal them. Charges faster than the Guardian: use it with Special (off-hand trigger) and every shot of your patient is a crit.",
                FireInterval = 0.1f, Automatic = true, Range = 8.6f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0,
                HealRate = 24, OverhealMax = 1.5f, BeamChain = 1f, BeamMatchSpeed = true,
                BeamCharge = BeamCharge.Crits, BeamChargeBuild = 32f, BeamChargeLasts = 8f,
            },
            new WeaponDef
            {
                Id = "triage_beam", Name = "Triage Beam", Slot = 0, Kind = WeaponKind.Beam, Model = "beam",
                Description = "Always on: heals the most injured teammate in range by itself. You walk 1.5x as fast while it is out. Hold the trigger to hold up a barrier shield.",
                FireInterval = 0.1f, Automatic = true, Range = 12, ClipSize = 0, MaxReserve = 0, ReloadTime = 0,
                HealRate = 45, OverhealMax = 1.15f, BeamChain = 1f, BeamMatchSpeed = true,
                BeamAutoTarget = true, ActiveMoveScale = 1.5f, // owner 2026-12-06: was 2
                BeamAlwaysOn = true, ShieldOnFire = true, // owner: no trigger needed to heal; hold the trigger = shield
                // The barrier shield: every number is explained in ShieldSpec.cs.
                Shield = new ShieldSpec
                {
                    Arc = 100f, Distance = 3.75f, MinDistance = 0.8f, Height = 3.2f, Lift = 0.2f,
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
