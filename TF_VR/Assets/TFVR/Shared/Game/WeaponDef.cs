// What a weapon can be. Every field is tunable per weapon here, in the class files under Roster/, or per server in
// cfg/gamedefs.json. To add a weapon: add a `new WeaponDef { ... }` to its class file in Roster/ with the right Slot.
using System;
using System.Collections.Generic;

namespace TFVR.Shared.Game
{
    public enum WeaponKind { Hitscan, Projectile, Beam, Melee }

    public sealed class WeaponDef
    {
        // ---------------------------------------------------------------- identity & loadout
        public string Id = "weapon";
        public string Name = "Weapon";
        /// <summary>One line for the loadout screen: what makes this weapon different.</summary>
        public string Description = "";
        /// <summary>Which class can pick it (ClassDef.Id), and in which slot (0 primary, 1 secondary, 2 melee).
        /// The roster files fill ClassId in automatically.</summary>
        public string ClassId = "";
        public int Slot;
        public WeaponKind Kind = WeaponKind.Hitscan;
        /// <summary>Client visual key: scattergun, pistol, shotgun, rocket, minigun, beam, syringe, grenade, sticky, rifle, smg, melee.</summary>
        public string Model = "pistol";

        // ---------------------------------------------------------------- shooting
        public float Damage = 10;
        public int Pellets = 1;
        public float Spread;              // cone half-angle, degrees
        public float FireInterval = 0.5f; // seconds between shots
        public bool Automatic;
        public float Range = 60;          // hitscan: 0 = unlimited (falloff still applies)
        public float FalloffStart = 15, FalloffEnd = 40, FalloffMin = 0.5f;
        public float HeadshotMultiplier = 1;
        public float ChargeTime;          // seconds of not firing to reach full charge
        public float ChargeMultiplier = 1;// damage multiplier at full charge
        public float SpinUp;              // seconds before an automatic weapon starts firing
        /// <summary>VR aim reticle: a crosshair placed where the aim ray meets the world.</summary>
        public bool Crosshair;

        // ---------------------------------------------------------------- ammo & reload
        public int ClipSize = 6;
        public int MaxReserve = 32;       // 0 with ReloadTime 0 = fires straight from the clip, never reloads
        public float ReloadTime = 1.5f;
        /// <summary>Hands-on VR reload: "single" = one round per insert (shells, rockets, grenades),
        /// "magazine" = one insert fills the clip. Ignored by weapons that don't reload.</summary>
        public string ReloadStyle = "magazine";
        public float InsertInterval = 0.3f; // fastest allowed hands-on insert rate (seconds)

        // ---------------------------------------------------------------- projectiles & explosions
        public float ProjectileSpeed = 20;
        public float ProjectileGravity;   // multiplier of world gravity
        public float ProjectileRadius = 0.1f;
        public float SplashRadius;
        public float SelfDamageScale = 0.6f;
        public float Knockback;           // m/s at the centre of an explosion
        public float Fuse;                // seconds; 0 = explode on contact
        public bool Bounce;
        public float DirectHitMultiplier = 1; // projectile damage multiplier on a direct (contact) hit
        public bool Sticky;               // projectile sticks to surfaces and waits for alt-fire to detonate
        public int MaxActive;             // sticky: most bombs out at once (oldest detonates); 0 = no limit
        public float ArmTime;             // sticky: seconds before a bomb can be detonated
        /// <summary>Explosions only hurt their owner when the same blast also hurts an enemy (free rocket jumps).</summary>
        public bool SelfDamageNeedsEnemyHit;
        /// <summary>Knockback multipliers applied to anyone already airborne when the blast hits them.</summary>
        public float AirKnockbackHorizontal = 1, AirKnockbackVertical = 1;

        // ---------------------------------------------------------------- healing beam
        public float HealRate;            // beam: hp per second
        public float OverhealMax = 1.5f;  // beam: multiple of max health
        /// <summary>Beam: fraction of any blast shove on the patient that also pulls the healer along (1 = same).</summary>
        public float BeamChain;
        /// <summary>Beam: the healer can run as fast as a faster patient while the beam is attached.</summary>
        public bool BeamMatchSpeed;

        // ---------------------------------------------------------------- how it changes the holder
        public float FiringMoveScale = 1; // movement speed multiplier while firing
        public float ActiveMoveScale = 1; // movement speed multiplier while this weapon is out (melee: 1.5)
        /// <summary>Fraction of the damage you deal with it that heals you (never above your max health).</summary>
        public float LifeSteal;
        /// <summary>Added to your max health while it's in your loadout (negative = a drawback).</summary>
        public int MaxHealthBonus;
        /// <summary>Multiplier on damage you TAKE while it's the weapon you hold (0.7 = 30% less, 1.2 = 20% more).</summary>
        public float ActiveDamageTaken = 1;

        // ---------------------------------------------------------------- helpers
        public bool UsesAmmo => Kind != WeaponKind.Melee && Kind != WeaponKind.Beam;
        public bool Reloads => UsesAmmo && ReloadTime > 0 && MaxReserve > 0;
        public bool SingleRoundReload => ReloadStyle == "single";
        /// <summary>Hitscan weapons with Range 0 (or less) have unlimited range; damage falloff still applies.</summary>
        public float EffectiveRange => Kind == WeaponKind.Hitscan && Range <= 0 ? 10000f : Range;
        public float Dps => Kind == WeaponKind.Beam ? 0f : Damage * Pellets / Math.Max(0.01f, FireInterval);

        public float FalloffMultiplier(float distance)
        {
            if (distance <= FalloffStart || FalloffEnd <= FalloffStart) return 1f;
            var t = MathUtil.InverseLerp(FalloffStart, FalloffEnd, distance);
            return MathUtil.Lerp(1f, FalloffMin, t);
        }

        public static WeaponKind ParseKind(string s)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "projectile": return WeaponKind.Projectile;
                case "beam": return WeaponKind.Beam;
                case "melee": return WeaponKind.Melee;
                default: return WeaponKind.Hitscan;
            }
        }

        private static string F(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Special properties in plain words (stats sheet and loadout screen).</summary>
        public List<string> Notes()
        {
            var notes = new List<string>();
            if (SplashRadius > 0) notes.Add($"splash {F(SplashRadius)} m");
            if (DirectHitMultiplier != 1) notes.Add($"direct hit x{F(DirectHitMultiplier)}");
            if (Sticky) notes.Add($"sticky: max {MaxActive}, arms in {F(ArmTime)} s, grip detonates");
            if (Fuse > 0) notes.Add($"fuse {F(Fuse)} s");
            if (Kind == WeaponKind.Projectile && SplashRadius > 0 && Fuse <= 0 && ProjectileGravity > 0) notes.Add("explodes on contact");
            if (HeadshotMultiplier > 1) notes.Add($"headshot x{F(HeadshotMultiplier)}");
            if (ChargeMultiplier > 1) notes.Add($"charge x{F(ChargeMultiplier)} over {F(ChargeTime)} s");
            if (SpinUp > 0) notes.Add($"spin-up {F(SpinUp)} s");
            if (FiringMoveScale != 1) notes.Add($"move x{F(FiringMoveScale)} while firing");
            if (ActiveMoveScale != 1) notes.Add($"move x{F(ActiveMoveScale)} while held");
            if (HealRate > 0) notes.Add($"heals {F(HealRate)} hp/s (up to x3), overheal x{F(OverhealMax)}");
            if (Knockback > 0) notes.Add($"knockback {F(Knockback)}");
            if (AirKnockbackHorizontal != 1 || AirKnockbackVertical != 1) notes.Add($"vs airborne: knockback x{F(AirKnockbackHorizontal)} sideways, x{F(AirKnockbackVertical)} up");
            if (SelfDamageNeedsEnemyHit) notes.Add("no self-damage unless the blast also hits an enemy");
            else if (SplashRadius > 0) notes.Add($"self-damage x{F(SelfDamageScale)}");
            if (Crosshair) notes.Add("VR crosshair");
            if (BeamChain > 0) notes.Add("pulls the healer along when the patient is blasted");
            if (BeamMatchSpeed) notes.Add("healer matches a faster patient's speed");
            if (LifeSteal > 0) notes.Add($"heals you {F(LifeSteal * 100)}% of damage dealt");
            if (MaxHealthBonus != 0) notes.Add($"{(MaxHealthBonus > 0 ? "+" : "")}{MaxHealthBonus} max health");
            if (ActiveDamageTaken != 1) notes.Add($"{(ActiveDamageTaken < 1 ? "-" : "+")}{F(Math.Abs(1 - ActiveDamageTaken) * 100)}% damage taken while held");
            return notes;
        }

        /// <summary>One-line stat summary for the loadout screen.</summary>
        public string Summary()
        {
            var parts = new List<string>();
            if (Kind == WeaponKind.Beam) parts.Add($"{F(HealRate)} heal/s");
            else parts.Add($"{F(Damage)}{(Pellets > 1 ? " x" + Pellets : "")} dmg, {F(FireInterval)} s, {F(Dps)} DPS");
            if (UsesAmmo) parts.Add(MaxReserve > 0 ? $"clip {ClipSize}/{MaxReserve}" : $"{ClipSize} rounds");
            parts.AddRange(Notes());
            return string.Join(" · ", parts);
        }

        public JsonValue ToJson() => JsonValue.NewObject()
            .Set("id", Id).Set("name", Name).Set("description", Description).Set("class", ClassId).Set("slot", Slot)
            .Set("kind", Kind.ToString().ToLowerInvariant()).Set("model", Model)
            .Set("damage", Damage).Set("pellets", Pellets).Set("spread", Spread).Set("fireInterval", FireInterval)
            .Set("automatic", Automatic).Set("clipSize", ClipSize).Set("maxReserve", MaxReserve).Set("reloadTime", ReloadTime)
            .Set("range", Range).Set("falloffStart", FalloffStart).Set("falloffEnd", FalloffEnd).Set("falloffMin", FalloffMin)
            .Set("projectileSpeed", ProjectileSpeed).Set("projectileGravity", ProjectileGravity).Set("projectileRadius", ProjectileRadius)
            .Set("splashRadius", SplashRadius).Set("selfDamageScale", SelfDamageScale).Set("knockback", Knockback)
            .Set("fuse", Fuse).Set("bounce", Bounce).Set("headshotMultiplier", HeadshotMultiplier)
            .Set("chargeTime", ChargeTime).Set("chargeMultiplier", ChargeMultiplier)
            .Set("healRate", HealRate).Set("overhealMax", OverhealMax).Set("spinUp", SpinUp).Set("firingMoveScale", FiringMoveScale)
            .Set("activeMoveScale", ActiveMoveScale).Set("directHitMultiplier", DirectHitMultiplier).Set("sticky", Sticky)
            .Set("maxActive", MaxActive).Set("armTime", ArmTime).Set("reloadStyle", ReloadStyle).Set("insertInterval", InsertInterval)
            .Set("selfDamageNeedsEnemyHit", SelfDamageNeedsEnemyHit).Set("airKnockbackHorizontal", AirKnockbackHorizontal)
            .Set("airKnockbackVertical", AirKnockbackVertical).Set("crosshair", Crosshair)
            .Set("beamChain", BeamChain).Set("beamMatchSpeed", BeamMatchSpeed)
            .Set("lifeSteal", LifeSteal).Set("maxHealthBonus", MaxHealthBonus).Set("activeDamageTaken", ActiveDamageTaken);

        /// <summary>Reads a weapon; any field left out keeps the value from <paramref name="d"/> (the built-in weapon with the same id).</summary>
        public static WeaponDef FromJson(JsonValue j, WeaponDef d = null)
        {
            d ??= new WeaponDef();
            return new WeaponDef
            {
                Id = j["id"].AsString(d.Id), Name = j["name"].AsString(d.Name), Description = j["description"].AsString(d.Description),
                ClassId = j["class"].AsString(d.ClassId), Slot = MathUtil.Clamp(j["slot"].AsInt(d.Slot), 0, 2),
                Kind = j.Has("kind") ? ParseKind(j["kind"].AsString()) : d.Kind,
                Model = j["model"].AsString(d.Model), Damage = j["damage"].AsFloat(d.Damage), Pellets = Math.Max(1, j["pellets"].AsInt(d.Pellets)),
                Spread = j["spread"].AsFloat(d.Spread), FireInterval = Math.Max(0.02f, j["fireInterval"].AsFloat(d.FireInterval)),
                Automatic = j["automatic"].AsBool(d.Automatic), ClipSize = Math.Max(0, j["clipSize"].AsInt(d.ClipSize)),
                MaxReserve = Math.Max(0, j["maxReserve"].AsInt(d.MaxReserve)), ReloadTime = Math.Max(0, j["reloadTime"].AsFloat(d.ReloadTime)),
                Range = j["range"].AsFloat(d.Range), FalloffStart = j["falloffStart"].AsFloat(d.FalloffStart), FalloffEnd = j["falloffEnd"].AsFloat(d.FalloffEnd),
                FalloffMin = j["falloffMin"].AsFloat(d.FalloffMin), ProjectileSpeed = j["projectileSpeed"].AsFloat(d.ProjectileSpeed),
                ProjectileGravity = j["projectileGravity"].AsFloat(d.ProjectileGravity), ProjectileRadius = j["projectileRadius"].AsFloat(d.ProjectileRadius),
                SplashRadius = j["splashRadius"].AsFloat(d.SplashRadius), SelfDamageScale = j["selfDamageScale"].AsFloat(d.SelfDamageScale),
                Knockback = j["knockback"].AsFloat(d.Knockback), Fuse = j["fuse"].AsFloat(d.Fuse), Bounce = j["bounce"].AsBool(d.Bounce),
                HeadshotMultiplier = j["headshotMultiplier"].AsFloat(d.HeadshotMultiplier), ChargeTime = j["chargeTime"].AsFloat(d.ChargeTime),
                ChargeMultiplier = j["chargeMultiplier"].AsFloat(d.ChargeMultiplier), HealRate = j["healRate"].AsFloat(d.HealRate),
                OverhealMax = j["overhealMax"].AsFloat(d.OverhealMax), SpinUp = j["spinUp"].AsFloat(d.SpinUp),
                FiringMoveScale = j["firingMoveScale"].AsFloat(d.FiringMoveScale),
                ActiveMoveScale = MathUtil.Clamp(j["activeMoveScale"].AsFloat(d.ActiveMoveScale), 0.1f, 3f),
                DirectHitMultiplier = j["directHitMultiplier"].AsFloat(d.DirectHitMultiplier), Sticky = j["sticky"].AsBool(d.Sticky),
                MaxActive = Math.Max(0, j["maxActive"].AsInt(d.MaxActive)), ArmTime = Math.Max(0, j["armTime"].AsFloat(d.ArmTime)),
                ReloadStyle = j["reloadStyle"].AsString(d.ReloadStyle).Trim().ToLowerInvariant(),
                InsertInterval = Math.Max(0.05f, j["insertInterval"].AsFloat(d.InsertInterval)),
                SelfDamageNeedsEnemyHit = j["selfDamageNeedsEnemyHit"].AsBool(d.SelfDamageNeedsEnemyHit),
                AirKnockbackHorizontal = MathUtil.Clamp(j["airKnockbackHorizontal"].AsFloat(d.AirKnockbackHorizontal), 0f, 10f),
                AirKnockbackVertical = MathUtil.Clamp(j["airKnockbackVertical"].AsFloat(d.AirKnockbackVertical), 0f, 10f),
                Crosshair = j["crosshair"].AsBool(d.Crosshair),
                BeamChain = MathUtil.Clamp(j["beamChain"].AsFloat(d.BeamChain), 0f, 2f),
                BeamMatchSpeed = j["beamMatchSpeed"].AsBool(d.BeamMatchSpeed),
                LifeSteal = MathUtil.Clamp(j["lifeSteal"].AsFloat(d.LifeSteal), 0f, 2f),
                MaxHealthBonus = MathUtil.Clamp(j["maxHealthBonus"].AsInt(d.MaxHealthBonus), -500, 500),
                ActiveDamageTaken = MathUtil.Clamp(j["activeDamageTaken"].AsFloat(d.ActiveDamageTaken), 0.1f, 3f),
            };
        }
    }
}
