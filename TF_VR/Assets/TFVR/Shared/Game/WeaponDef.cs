// What a weapon can be. Every field is tunable per weapon here, in the class files under Roster/, or per server in
// cfg/gamedefs.json. To add a weapon: add a `new WeaponDef { ... }` to its class file in Roster/ with the right Slot.
using System;
using System.Collections.Generic;

namespace TFVR.Shared.Game
{
    public enum WeaponKind { Hitscan, Projectile, Beam, Melee }

    /// <summary>What a heal beam's full charge does (<see cref="WeaponDef.BeamCharge"/>).</summary>
    public enum BeamCharge
    {
        None,
        /// <summary>You and your patient can't be hurt. Blasts still shove you, and you can't capture or carry a flag.</summary>
        Protect,
        /// <summary>Every shot of your patient is a critical hit (not yours).</summary>
        Crits,
    }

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
        /// <summary>Client visual key: scattergun, pistol, shotgun, rocket, minigun, beam, guardian, fury, syringe, grenade, sticky, rifle, smg, melee, hand_shield.</summary>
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
        /// <summary>Reticle look: "dot", or "ring" (an open circle the size of the pellet spread, for shotguns).</summary>
        public string CrosshairStyle = "dot";
        /// <summary>Chance per shot (or swing) of a random critical hit (x<see cref="GameConstants.CritMultiplier"/>
        /// damage, no distance falloff). -1 = the default for its kind: 2% guns, 15% melee, none for beams.</summary>
        public float CritChance = -1f;

        // ---------------------------------------------------------------- sniper rifles
        /// <summary>Magnifying scope on the gun (x zoom; 0 = none). VR: a real picture-in-picture scope you bring to
        /// your eye; desktop: hold alt-fire (right mouse) to zoom.</summary>
        public float ScopeZoom;
        /// <summary>Hitscan: extra bodies each bullet passes through (collaterals). 0 = stops at the first.</summary>
        public int Pierce;
        /// <summary>Hitscan: m/s the bullet shoves whoever it hits along its path, at full charge (a third of it
        /// uncharged).</summary>
        public float HitKnockback;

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
        public float SplashEdge = 0.5f;   // share of the blast damage left at the edge of SplashRadius (the middle gets all of it)
        /// <summary>Share of the blast damage that reaches someone this many meters from the explosion.</summary>
        public float SplashFalloff(float distance) => MathUtil.Lerp(1f, SplashEdge, MathUtil.Clamp01(distance / Math.Max(0.01f, SplashRadius)));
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
        /// <summary>Fling multiplier on your OWN blasts (blast jumps), on top of the built-in 1.25x self-knockback.</summary>
        public float SelfKnockback = 1;

        // ---------------------------------------------------------------- healing beam
        public float HealRate;            // beam: hp per second
        public float OverhealMax = 1.5f;  // beam: multiple of max health
        /// <summary>Beam: fraction of any blast shove on the patient that also pulls the healer along (1 = same).</summary>
        public float BeamChain;
        /// <summary>Beam: the healer can run as fast as a faster patient while the beam is attached.</summary>
        public bool BeamMatchSpeed;
        /// <summary>Beam: instead of aiming, it locks on to the most injured teammate (lowest health fraction) in range.</summary>
        public bool BeamAutoTarget;
        /// <summary>Beam: heals whenever it is held, without the trigger (frees the trigger for <see cref="ShieldOnFire"/>).</summary>
        public bool BeamAlwaysOn;
        /// <summary>While this weapon is held, holding the main trigger (Fire) keeps the barrier shield open. Special
        /// does the same, and is the shield button while another weapon is out.</summary>
        public bool ShieldOnFire;
        /// <summary>Beam: healing fills a charge; when it is full, Special (off-hand trigger) uses it up for this effect.</summary>
        public BeamCharge BeamCharge;
        public float BeamChargeBuild = 40f; // s of healing to fill it
        public float BeamChargeLasts = 8f;  // s it lasts

        // ---------------------------------------------------------------- barrier shield (ShieldSpec.cs)
        /// <summary>A barrier shield this weapon gives while it is in your loadout (null = none).</summary>
        public ShieldSpec Shield;

        // ---------------------------------------------------------------- hand-held shield (HandShield.cs)
        /// <summary>Melee: this weapon is a solid shield in the weapon hand (null = it isn't).</summary>
        public HandShieldSpec HandShield;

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
        /// <summary>Random crit chance with the -1 default resolved.</summary>
        public float RandomCritChance => CritChance >= 0 ? CritChance : Kind == WeaponKind.Melee ? 0.15f : Kind == WeaponKind.Beam ? 0f : 0.02f;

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
            if (SplashRadius > 0) notes.Add($"splash {F(SplashRadius)} m ({F((float)Math.Round(Damage * SplashEdge))} damage at the edge)");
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
            if (SelfKnockback != 1) notes.Add($"blast jumps x{F(SelfKnockback)} fling");
            if (ScopeZoom > 0) notes.Add($"{F(ScopeZoom)}x scope");
            if (Pierce > 0) notes.Add($"bullets pierce {Pierce} bod{(Pierce == 1 ? "y" : "ies")} (collaterals)");
            if (HitKnockback > 0) notes.Add($"shoves targets up to {F(HitKnockback)} m/s");
            if (BeamAlwaysOn) notes.Add("beam always on while held");
            if (ShieldOnFire) notes.Add("hold the trigger to keep the shield open");
            if (SelfDamageNeedsEnemyHit) notes.Add("no self-damage unless the blast also hits an enemy");
            else if (SplashRadius > 0) notes.Add($"self-damage x{F(SelfDamageScale)}");
            if (Crosshair) notes.Add(CrosshairStyle == "ring" ? "VR spread-ring crosshair" : "VR crosshair");
            if (CritChance >= 0) notes.Add(CritChance > 0 ? $"{F(CritChance * 100)}% random crits" : "no random crits");
            if (BeamAutoTarget) notes.Add("auto-heals the most injured teammate in range");
            if (BeamCharge != BeamCharge.None)
                notes.Add($"charge: {F(BeamChargeBuild)} s of healing, then Special " +
                          (BeamCharge == BeamCharge.Protect ? "protects you and your patient from all damage" : "makes every shot of your patient a crit") + $" for {F(BeamChargeLasts)} s");
            if (Shield != null) notes.Add(Shield.Describe());
            if (HandShield != null) notes.Add(HandShield.Describe());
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
            .Set("splashRadius", SplashRadius).Set("splashEdge", SplashEdge).Set("selfDamageScale", SelfDamageScale).Set("knockback", Knockback)
            .Set("fuse", Fuse).Set("bounce", Bounce).Set("headshotMultiplier", HeadshotMultiplier)
            .Set("chargeTime", ChargeTime).Set("chargeMultiplier", ChargeMultiplier)
            .Set("healRate", HealRate).Set("overhealMax", OverhealMax).Set("spinUp", SpinUp).Set("firingMoveScale", FiringMoveScale)
            .Set("activeMoveScale", ActiveMoveScale).Set("directHitMultiplier", DirectHitMultiplier).Set("sticky", Sticky)
            .Set("maxActive", MaxActive).Set("armTime", ArmTime).Set("reloadStyle", ReloadStyle).Set("insertInterval", InsertInterval)
            .Set("selfDamageNeedsEnemyHit", SelfDamageNeedsEnemyHit).Set("airKnockbackHorizontal", AirKnockbackHorizontal)
            .Set("airKnockbackVertical", AirKnockbackVertical).Set("crosshair", Crosshair)
            .Set("beamChain", BeamChain).Set("beamMatchSpeed", BeamMatchSpeed)
            .Set("lifeSteal", LifeSteal).Set("maxHealthBonus", MaxHealthBonus).Set("activeDamageTaken", ActiveDamageTaken)
            .Set("crosshairStyle", CrosshairStyle).Set("critChance", CritChance).Set("beamAutoTarget", BeamAutoTarget)
            .Set("beamCharge", BeamCharge.ToString().ToLowerInvariant()).Set("beamChargeBuild", BeamChargeBuild).Set("beamChargeLasts", BeamChargeLasts)
            .Set("scopeZoom", ScopeZoom).Set("pierce", Pierce).Set("hitKnockback", HitKnockback).Set("selfKnockback", SelfKnockback)
            .Set("beamAlwaysOn", BeamAlwaysOn).Set("shieldOnFire", ShieldOnFire)
            .Set("shield", Shield != null ? Shield.ToJson() : JsonValue.Null)
            .Set("handShield", HandShield != null ? HandShield.ToJson() : JsonValue.Null);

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
                SplashRadius = j["splashRadius"].AsFloat(d.SplashRadius), SplashEdge = MathUtil.Clamp01(j["splashEdge"].AsFloat(d.SplashEdge)), SelfDamageScale = j["selfDamageScale"].AsFloat(d.SelfDamageScale),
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
                CrosshairStyle = j["crosshairStyle"].AsString(d.CrosshairStyle).Trim().ToLowerInvariant(),
                CritChance = MathUtil.Clamp(j["critChance"].AsFloat(d.CritChance), -1f, 1f),
                BeamAutoTarget = j["beamAutoTarget"].AsBool(d.BeamAutoTarget),
                BeamCharge = Enum.TryParse<BeamCharge>(j["beamCharge"].AsString(d.BeamCharge.ToString()), true, out var charge) ? charge : d.BeamCharge,
                BeamChargeBuild = Math.Max(0.1f, j["beamChargeBuild"].AsFloat(d.BeamChargeBuild)),
                BeamChargeLasts = Math.Max(0.1f, j["beamChargeLasts"].AsFloat(d.BeamChargeLasts)),
                ScopeZoom = MathUtil.Clamp(j["scopeZoom"].AsFloat(d.ScopeZoom), 0f, 20f),
                Pierce = MathUtil.Clamp(j["pierce"].AsInt(d.Pierce), 0, 16),
                HitKnockback = MathUtil.Clamp(j["hitKnockback"].AsFloat(d.HitKnockback), 0f, 40f),
                SelfKnockback = MathUtil.Clamp(j["selfKnockback"].AsFloat(d.SelfKnockback), 0f, 5f),
                BeamAlwaysOn = j["beamAlwaysOn"].AsBool(d.BeamAlwaysOn),
                ShieldOnFire = j["shieldOnFire"].AsBool(d.ShieldOnFire),
                // "shield": null removes it; an object overrides only the fields it lists.
                Shield = !j.Has("shield") ? d.Shield?.Clone() : j["shield"].IsObject ? ShieldSpec.FromJson(j["shield"], d.Shield) : null,
                HandShield = !j.Has("handShield") ? d.HandShield?.Clone() : j["handShield"].IsObject ? HandShieldSpec.FromJson(j["handShield"], d.HandShield) : null,
            };
        }
    }
}
