// Data-driven classes and weapons. The server loads cfg/gamedefs.json (admins can tune or add
// content without rebuilding the game) and sends the definitions to every client on connect.
// The roster is an original take on the class-based team shooter archetypes.
using System;
using System.Collections.Generic;

namespace TFVR.Shared.Game
{
    public enum WeaponKind { Hitscan, Projectile, Beam, Melee }

    public sealed class WeaponDef
    {
        public string Id = "weapon";
        public string Name = "Weapon";
        public WeaponKind Kind = WeaponKind.Hitscan;
        /// <summary>Client visual key: scattergun, pistol, shotgun, rocket, minigun, beam, syringe, grenade, rifle, smg, melee.</summary>
        public string Model = "pistol";
        public float Damage = 10;
        public int Pellets = 1;
        public float Spread;              // cone half-angle, degrees
        public float FireInterval = 0.5f;
        public bool Automatic;
        public int ClipSize = 6;
        public int MaxReserve = 32;       // 0 with ReloadTime 0 = fires straight from the clip, never reloads
        public float ReloadTime = 1.5f;
        public float Range = 60;
        public float FalloffStart = 15, FalloffEnd = 40, FalloffMin = 0.5f;
        public float ProjectileSpeed = 20;
        public float ProjectileGravity;   // multiplier of world gravity
        public float ProjectileRadius = 0.1f;
        public float SplashRadius;
        public float SelfDamageScale = 0.6f;
        public float Knockback;           // m/s at the centre of an explosion
        public float Fuse;                // seconds; 0 = explode on contact
        public bool Bounce;
        public float HeadshotMultiplier = 1;
        public float ChargeTime;          // seconds of not firing to reach full charge
        public float ChargeMultiplier = 1;// damage multiplier at full charge
        public float HealRate;            // beam: hp per second
        public float OverhealMax = 1.5f;  // beam: multiple of max health
        public float SpinUp;              // seconds before an automatic weapon starts firing
        public float FiringMoveScale = 1; // movement speed multiplier while firing
        public float ActiveMoveScale = 1; // movement speed multiplier while this weapon is out (melee: 1.5)
        public float DirectHitMultiplier = 1; // projectile damage multiplier on a direct (contact) hit
        public bool Sticky;               // projectile sticks to surfaces and waits for alt-fire to detonate
        public int MaxActive;             // sticky: most bombs out at once (oldest detonates); 0 = no limit
        public float ArmTime;             // sticky: seconds before a bomb can be detonated
        /// <summary>Hands-on VR reload: "single" = one round per insert (shells, rockets, grenades),
        /// "magazine" = one insert fills the clip. Ignored by weapons that don't reload.</summary>
        public string ReloadStyle = "magazine";
        public float InsertInterval = 0.3f; // fastest allowed hands-on insert rate (seconds)
        /// <summary>Explosions only hurt their owner when the same blast also hurts an enemy (free rocket jumps).</summary>
        public bool SelfDamageNeedsEnemyHit;
        /// <summary>Knockback multipliers applied to anyone already airborne when the blast hits them.</summary>
        public float AirKnockbackHorizontal = 1, AirKnockbackVertical = 1;
        /// <summary>VR aim reticle: a crosshair placed where the aim ray meets the world.</summary>
        public bool Crosshair;
        /// <summary>Beam: fraction of any blast shove on the patient that also pulls the healer along (1 = same).</summary>
        public float BeamChain;
        /// <summary>Beam: the healer can run as fast as a faster patient while the beam is attached.</summary>
        public bool BeamMatchSpeed;

        public bool UsesAmmo => Kind != WeaponKind.Melee && Kind != WeaponKind.Beam;
        public bool Reloads => UsesAmmo && ReloadTime > 0 && MaxReserve > 0;
        public bool SingleRoundReload => ReloadStyle == "single";
        /// <summary>Hitscan weapons with Range 0 (or less) have unlimited range; damage falloff still applies.</summary>
        public float EffectiveRange => Kind == WeaponKind.Hitscan && Range <= 0 ? 10000f : Range;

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

        public JsonValue ToJson() => JsonValue.NewObject()
            .Set("id", Id).Set("name", Name).Set("kind", Kind.ToString().ToLowerInvariant()).Set("model", Model)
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
            .Set("beamChain", BeamChain).Set("beamMatchSpeed", BeamMatchSpeed);

        public static WeaponDef FromJson(JsonValue j, WeaponDef d = null)
        {
            d ??= new WeaponDef();
            return new WeaponDef
            {
                Id = j["id"].AsString(d.Id), Name = j["name"].AsString(d.Name), Kind = j.Has("kind") ? ParseKind(j["kind"].AsString()) : d.Kind,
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
            };
        }
    }

    public sealed class ClassDef
    {
        public string Id = "class";
        public string Name = "Class";
        public string Description = "";
        public int Health = 150;
        public float Speed = 3.5f;
        /// <summary>On the ground: how fast you reach your run speed and how fast you stop (m/s per second).
        /// Was 40 for every class before the 2026-12-05 playtest.</summary>
        public float Accel = 80f;
        /// <summary>In the air (ordinary jumps, not blast jumps): m/s per second the stick can add, up to your run speed
        /// and never past it. 0 = the old gentle air control (or steer-only when <see cref="AirSteerOnly"/>).
        /// When above 0 it replaces <see cref="AirSteerOnly"/> for ordinary jumps.</summary>
        public float AirAccel;
        public int Jumps = 1;
        public float JumpHeight = 1.1f;
        public float AirJumpHeight;          // height of double/multi jumps; 0 = same as JumpHeight
        public float Regen;
        /// <summary>Body size for hitboxes and how others see you (1 = normal). Your own view is unchanged.</summary>
        public float Scale = 1;
        /// <summary>In the air the move stick only turns your momentum (and brakes); it never adds speed.</summary>
        public bool AirSteerOnly;
        /// <summary>Barrier shield (see ShieldWall): a flat translucent wall ShieldDistance in front of the body that swings
        /// around you, steered by where the off hand points. ShieldArc = how wide it is, in degrees as seen from your
        /// body (0 = no shield). Rockets/grenades/stickies that hit its outer face explode on it.</summary>
        public float ShieldArc;
        public float ShieldDistance = 2.5f;    // m from the body's centre to the wall
        public float ShieldHeight = 2.4f;      // m, from the feet up
        public float ShieldBlastResist = 0.4f; // fraction of blast damage AND knockback removed when the wall is between you and the blast
        public float ShieldBulletResist = 0.5f;// fraction of bullet damage removed when the bullet passes through the wall
        public string Color = "#cccccc";
        public List<string> Weapons = new List<string>();

        public JsonValue ToJson()
        {
            var weapons = JsonValue.NewArray();
            foreach (var w in Weapons) weapons.Add(JsonValue.From(w));
            return JsonValue.NewObject()
                .Set("id", Id).Set("name", Name).Set("description", Description).Set("health", Health).Set("speed", Speed).Set("accel", Accel).Set("airAccel", AirAccel)
                .Set("jumps", Jumps).Set("jumpHeight", JumpHeight).Set("airJumpHeight", AirJumpHeight).Set("regen", Regen).Set("scale", Scale).Set("airSteerOnly", AirSteerOnly).Set("shieldArc", ShieldArc).Set("shieldDistance", ShieldDistance).Set("shieldHeight", ShieldHeight)
                .Set("shieldBlastResist", ShieldBlastResist).Set("shieldBulletResist", ShieldBulletResist)
                .Set("color", Color).Set("weapons", weapons);
        }

        /// <summary>Reads a class; any field left out keeps the value from <paramref name="d"/> (the built-in class with the same id).</summary>
        public static ClassDef FromJson(JsonValue j, ClassDef d = null)
        {
            d ??= new ClassDef();
            return new ClassDef
            {
                Id = j["id"].AsString(d.Id), Name = j["name"].AsString(d.Name), Description = j["description"].AsString(d.Description),
                Health = Math.Max(1, j["health"].AsInt(d.Health)), Speed = MathUtil.Clamp(j["speed"].AsFloat(d.Speed), 0.5f, 15f),
                Accel = MathUtil.Clamp(j["accel"].AsFloat(d.Accel), 5f, 400f),
                AirAccel = MathUtil.Clamp(j["airAccel"].AsFloat(d.AirAccel), 0f, 400f),
                Jumps = MathUtil.Clamp(j["jumps"].AsInt(d.Jumps), 0, 4), JumpHeight = MathUtil.Clamp(j["jumpHeight"].AsFloat(d.JumpHeight), 0f, 6f),
                AirJumpHeight = MathUtil.Clamp(j["airJumpHeight"].AsFloat(d.AirJumpHeight), 0f, 8f),
                Regen = j["regen"].AsFloat(d.Regen), Color = j["color"].AsString(d.Color),
                Scale = MathUtil.Clamp(j["scale"].AsFloat(d.Scale), 0.5f, 2f),
                AirSteerOnly = j["airSteerOnly"].AsBool(d.AirSteerOnly),
                ShieldArc = MathUtil.Clamp(j["shieldArc"].AsFloat(d.ShieldArc), 0f, 180f),
                ShieldDistance = MathUtil.Clamp(j["shieldDistance"].AsFloat(d.ShieldDistance), 0.3f, 6f),
                ShieldHeight = MathUtil.Clamp(j["shieldHeight"].AsFloat(d.ShieldHeight), 0.3f, 5f),
                ShieldBlastResist = MathUtil.Clamp01(j["shieldBlastResist"].AsFloat(d.ShieldBlastResist)),
                ShieldBulletResist = MathUtil.Clamp01(j["shieldBulletResist"].AsFloat(d.ShieldBulletResist)),
                Weapons = j.Has("weapons") ? j["weapons"].AsStringList() : new List<string>(d.Weapons),
            };
        }
    }

    public sealed class GameDefs
    {
        public List<ClassDef> Classes = new List<ClassDef>();
        public List<WeaponDef> Weapons = new List<WeaponDef>();
        private Dictionary<string, int> weaponIndex;

        public int WeaponIndexOf(string id)
        {
            if (weaponIndex == null)
            {
                weaponIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < Weapons.Count; i++) weaponIndex[Weapons[i].Id] = i;
            }
            return id != null && weaponIndex.TryGetValue(id, out var idx) ? idx : -1;
        }

        public WeaponDef Weapon(int index) => index >= 0 && index < Weapons.Count ? Weapons[index] : null;
        public ClassDef Class(int index) => index >= 0 && index < Classes.Count ? Classes[index] : null;

        public int ClassIndexOf(string id)
        {
            for (var i = 0; i < Classes.Count; i++)
                if (string.Equals(Classes[i].Id, id, StringComparison.OrdinalIgnoreCase) || string.Equals(Classes[i].Name, id, StringComparison.OrdinalIgnoreCase))
                    return i;
            return -1;
        }

        /// <summary>Weapon definition in a class loadout slot (0 primary, 1 secondary, 2 melee).</summary>
        public WeaponDef SlotWeapon(int classIndex, int slot)
        {
            var c = Class(classIndex);
            if (c == null || slot < 0 || slot >= c.Weapons.Count) return null;
            return Weapon(WeaponIndexOf(c.Weapons[slot]));
        }

        public int SlotWeaponIndex(int classIndex, int slot)
        {
            var c = Class(classIndex);
            if (c == null || slot < 0 || slot >= c.Weapons.Count) return -1;
            return WeaponIndexOf(c.Weapons[slot]);
        }

        public string ToJson(bool pretty = true)
        {
            var root = JsonValue.NewObject();
            var classes = JsonValue.NewArray();
            foreach (var c in Classes) classes.Add(c.ToJson());
            var weapons = JsonValue.NewArray();
            foreach (var w in Weapons) weapons.Add(w.ToJson());
            root.Set("classes", classes).Set("weapons", weapons);
            return root.ToJson(pretty);
        }

        /// <summary>Human-readable stat sheet (docs/STATS.md and the server's tfvr_stats command).</summary>
        public string ToMarkdown()
        {
            var sb = new System.Text.StringBuilder();
            string F(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            sb.AppendLine("## Classes\n");
            sb.AppendLine("| Class | Health | Speed (m/s) | Jumps | Jump / air jump height (m) | Regen (hp/s) | Weapons | Notes |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|");
            foreach (var c in Classes)
            {
                var cn = new List<string>();
                if (c.Scale != 1) cn.Add($"body size x{F(c.Scale)}");
                cn.Add($"accel {F(c.Accel)} m/s^2 ({F(c.Speed / Math.Max(1f, c.Accel))} s to full speed)");
                if (c.AirAccel > 0) cn.Add($"air accel {F(c.AirAccel)} m/s^2 up to run speed ({F(c.Speed / c.AirAccel)} s)");
                else if (c.AirSteerOnly) cn.Add("air control only turns momentum");
                if (c.ShieldArc > 0)
                {
                    var width = 2f * c.ShieldDistance * (float)Math.Tan(c.ShieldArc * 0.5 * Math.PI / 180.0);
                    cn.Add($"barrier wall {F(c.ShieldDistance)} m out, {F(width)} m wide ({F(c.ShieldArc)} degrees), {F(c.ShieldHeight)} m tall, steered by the off hand: blasts -{F(c.ShieldBlastResist * 100)}% damage and knockback, bullets through it -{F(c.ShieldBulletResist * 100)}%, stops rockets/grenades");
                }
                sb.AppendLine($"| {c.Name} | {c.Health} | {F(c.Speed)} | {c.Jumps} | {F(c.JumpHeight)}{(c.AirJumpHeight > 0 ? " / " + F(c.AirJumpHeight) : "")} | {F(c.Regen)} | {string.Join(", ", c.Weapons.ConvertAll(id => Weapon(WeaponIndexOf(id))?.Name ?? id))} | {string.Join("; ", cn)} |");
            }
            sb.AppendLine("\n## Weapons\n");
            sb.AppendLine("Damage is per bullet/pellet/projectile at close range. DPS = damage x pellets / fire interval (before falloff).\n");
            sb.AppendLine("| Weapon | Type | Damage | Pellets | Fire interval (s) | DPS | Clip / spare | Reload | Range | Falloff (start-end m, min) | Notes |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
            foreach (var w in Weapons)
            {
                var notes = new List<string>();
                if (w.SplashRadius > 0) notes.Add($"splash {F(w.SplashRadius)} m");
                if (w.DirectHitMultiplier != 1) notes.Add($"direct hit x{F(w.DirectHitMultiplier)}");
                if (w.Sticky) notes.Add($"sticky: max {w.MaxActive}, arms in {F(w.ArmTime)} s, grip detonates");
                if (w.Fuse > 0) notes.Add($"fuse {F(w.Fuse)} s");
                if (w.HeadshotMultiplier > 1) notes.Add($"headshot x{F(w.HeadshotMultiplier)}");
                if (w.ChargeMultiplier > 1) notes.Add($"charge x{F(w.ChargeMultiplier)} over {F(w.ChargeTime)} s");
                if (w.SpinUp > 0) notes.Add($"spin-up {F(w.SpinUp)} s");
                if (w.FiringMoveScale != 1) notes.Add($"move x{F(w.FiringMoveScale)} while firing");
                if (w.ActiveMoveScale != 1) notes.Add($"move x{F(w.ActiveMoveScale)} while held");
                if (w.HealRate > 0) notes.Add($"heals {F(w.HealRate)} hp/s (up to x3), overheal x{F(w.OverhealMax)}");
                if (w.Knockback > 0) notes.Add($"knockback {F(w.Knockback)}");
                if (w.AirKnockbackHorizontal != 1 || w.AirKnockbackVertical != 1) notes.Add($"vs airborne: knockback x{F(w.AirKnockbackHorizontal)} sideways, x{F(w.AirKnockbackVertical)} up");
                if (w.SelfDamageNeedsEnemyHit) notes.Add("no self-damage unless the blast also hits an enemy");
                else if (w.SplashRadius > 0) notes.Add($"self-damage x{F(w.SelfDamageScale)}");
                if (w.Crosshair) notes.Add("VR crosshair");
                if (w.BeamChain > 0) notes.Add("pulls the healer along when the patient is blasted");
                if (w.BeamMatchSpeed) notes.Add("healer matches a faster patient's speed");
                var dps = w.Kind == WeaponKind.Beam ? "-" : F(w.Damage * w.Pellets / Math.Max(0.01f, w.FireInterval));
                var ammo = !w.UsesAmmo ? "-" : $"{w.ClipSize} / {w.MaxReserve}";
                var reload = !w.Reloads ? "-" : $"{F(w.ReloadTime)} s, {(w.SingleRoundReload ? "one at a time" : "magazine")}";
                var range = w.Kind == WeaponKind.Hitscan && w.Range <= 0 ? "unlimited" : F(w.Range) + " m";
                var falloff = w.Kind == WeaponKind.Hitscan && w.FalloffEnd > w.FalloffStart && w.FalloffStart < 1000 ? $"{F(w.FalloffStart)}-{F(w.FalloffEnd)}, x{F(w.FalloffMin)}" : "-";
                sb.AppendLine($"| {w.Name} | {w.Kind.ToString().ToLowerInvariant()} | {F(w.Damage)} | {w.Pellets} | {F(w.FireInterval)} | {dps} | {ammo} | {reload} | {range} | {falloff} | {string.Join("; ", notes)} |");
            }
            return sb.ToString();
        }

        /// <summary>Version marker written into override files (see <see cref="FromJson"/>).</summary>
        public const int OverrideFormat = 2;

        /// <summary>
        /// Applies an OVERRIDE file on top of the built-in defaults. Only what the file lists changes: a weapon or
        /// class entry is matched by id and only the fields it contains are replaced; new ids are added; everything
        /// not mentioned keeps the built-in value, so game updates still reach servers that tweak a few numbers.
        /// </summary>
        public static GameDefs FromJson(string json)
        {
            var root = JsonValue.Parse(json);
            var defs = CreateDefault();
            foreach (var w in root["weapons"].Items)
            {
                var idx = defs.WeaponIndexOf(w["id"].AsString());
                if (idx >= 0) defs.Weapons[idx] = WeaponDef.FromJson(w, defs.Weapons[idx]);
                else defs.Weapons.Add(WeaponDef.FromJson(w));
                defs.weaponIndex = null;
            }
            foreach (var c in root["classes"].Items)
            {
                var idx = defs.ClassIndexOf(c["id"].AsString());
                if (idx >= 0) defs.Classes[idx] = ClassDef.FromJson(c, defs.Classes[idx]);
                else defs.Classes.Add(ClassDef.FromJson(c));
            }
            defs.Validate();
            return defs;
        }

        /// <summary>The starter override file a new server gets: changes nothing, explains how to use it.</summary>
        public static string OverrideTemplate() => JsonValue.NewObject()
            .Set("format", OverrideFormat)
            .Set("help", "Overrides only. List just the weapons/classes (by id) and fields you want to change, e.g. "
                + "\"weapons\": [ { \"id\": \"rocket_launcher\", \"damage\": 100 } ]. Everything else uses the game's built-in "
                + "numbers. gamedefs_reference.json (rewritten every start) shows every field and current default.")
            .Set("classes", JsonValue.NewArray()).Set("weapons", JsonValue.NewArray()).ToJson(true);

        /// <summary>Drops loadout entries that reference unknown weapons and caps loadouts at three slots.</summary>
        public void Validate()
        {
            weaponIndex = null;
            foreach (var c in Classes)
            {
                c.Weapons.RemoveAll(w => WeaponIndexOf(w) < 0);
                if (c.Weapons.Count > 3) c.Weapons.RemoveRange(3, c.Weapons.Count - 3);
            }
            if (Classes.Count > 16) Classes.RemoveRange(16, Classes.Count - 16);
        }

        public static GameDefs CreateDefault()
        {
            var d = new GameDefs();
            d.Weapons.AddRange(new[]
            {
                new WeaponDef { Id = "scattergun", Name = "Scattergun", Kind = WeaponKind.Hitscan, Model = "scattergun", Damage = 6, Pellets = 10, Spread = 3f, FireInterval = 0.15f, ClipSize = 6, MaxReserve = 32, ReloadTime = 1.4f, Range = 0, FalloffStart = 10, FalloffEnd = 40, FalloffMin = 0.4f, ReloadStyle = "single", InsertInterval = 0.3f },
                new WeaponDef { Id = "pistol", Name = "Pistol", Kind = WeaponKind.Hitscan, Model = "pistol", Damage = 15, Spread = 0.8f, FireInterval = 0.17f, ClipSize = 12, MaxReserve = 36, ReloadTime = 1.25f, Range = 0, FalloffStart = 12, FalloffEnd = 40, FalloffMin = 0.5f },
                new WeaponDef { Id = "bat", Name = "Bat", Kind = WeaponKind.Melee, Model = "melee", Damage = 35, FireInterval = 0.5f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, Range = 1.6f, ActiveMoveScale = 1.5f },
                new WeaponDef { Id = "rocket_launcher", Name = "Rocket Launcher", Kind = WeaponKind.Projectile, Model = "rocket", Damage = 90, FireInterval = 0.8f, ClipSize = 4, MaxReserve = 20, ReloadTime = 2.4f, ProjectileSpeed = 20, ProjectileRadius = 0.12f, SplashRadius = 3.0f, SelfDamageScale = 0.6f, Knockback = 8.5f, Range = 200, ReloadStyle = "single", InsertInterval = 0.375f, SelfDamageNeedsEnemyHit = true, AirKnockbackHorizontal = 2.5f, AirKnockbackVertical = 2f, Crosshair = true },
                new WeaponDef { Id = "shotgun", Name = "Shotgun", Kind = WeaponKind.Hitscan, Model = "shotgun", Damage = 6, Pellets = 10, Spread = 3.2f, FireInterval = 0.15f, ClipSize = 6, MaxReserve = 32, ReloadTime = 2.0f, Range = 0, FalloffStart = 10, FalloffEnd = 40, FalloffMin = 0.4f, ReloadStyle = "single", InsertInterval = 0.3f },
                new WeaponDef { Id = "shovel", Name = "Shovel", Kind = WeaponKind.Melee, Model = "melee", Damage = 65, FireInterval = 0.8f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, Range = 1.7f, ActiveMoveScale = 1.5f },
                new WeaponDef { Id = "minigun", Name = "Minigun", Kind = WeaponKind.Hitscan, Model = "minigun", Damage = 9, Pellets = 4, Spread = 3f, FireInterval = 0.1f, Automatic = true, ClipSize = 200, MaxReserve = 0, ReloadTime = 0, Range = 0, FalloffStart = 8, FalloffEnd = 30, FalloffMin = 0.5f, SpinUp = 0.85f, FiringMoveScale = 0.45f },
                new WeaponDef { Id = "fists", Name = "Fists", Kind = WeaponKind.Melee, Model = "melee", Damage = 65, FireInterval = 0.8f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, Range = 1.5f, ActiveMoveScale = 1.5f },
                new WeaponDef { Id = "heal_beam", Name = "Heal Beam", Kind = WeaponKind.Beam, Model = "beam", Damage = 0, FireInterval = 0.1f, Automatic = true, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, Range = 12, HealRate = 30, OverhealMax = 1.5f, BeamChain = 1f, BeamMatchSpeed = true },
                new WeaponDef { Id = "syringe_gun", Name = "Syringe Gun", Kind = WeaponKind.Projectile, Model = "syringe", Damage = 10, FireInterval = 0.105f, Automatic = true, ClipSize = 40, MaxReserve = 150, ReloadTime = 1.6f, ProjectileSpeed = 30, ProjectileGravity = 0.3f, ProjectileRadius = 0.05f, Range = 80, ReloadStyle = "magazine" },
                new WeaponDef { Id = "bonesaw", Name = "Bonesaw", Kind = WeaponKind.Melee, Model = "melee", Damage = 65, FireInterval = 0.8f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, Range = 1.6f, ActiveMoveScale = 1.5f },
                new WeaponDef { Id = "grenade_launcher", Name = "Grenade Launcher", Kind = WeaponKind.Projectile, Model = "grenade", Damage = 100, FireInterval = 0.6f, ClipSize = 4, MaxReserve = 16, ReloadTime = 2.4f, ProjectileSpeed = 22.5f, ProjectileGravity = 1f, ProjectileRadius = 0.11f, SplashRadius = 2.8f, SelfDamageScale = 0.6f, Knockback = 7f, Fuse = 2.3f, Bounce = true, Range = 200, DirectHitMultiplier = 1.2f, ReloadStyle = "single", InsertInterval = 0.45f },
                new WeaponDef { Id = "sticky_launcher", Name = "Sticky Launcher", Kind = WeaponKind.Projectile, Model = "sticky", Damage = 110, FireInterval = 0.6f, ClipSize = 8, MaxReserve = 24, ReloadTime = 2.7f, ProjectileSpeed = 19.2f, ProjectileGravity = 1f, ProjectileRadius = 0.1f, SplashRadius = 2.9f, SelfDamageScale = 0.5f, Knockback = 9f, Sticky = true, MaxActive = 8, ArmTime = 0.8f, Range = 200, ReloadStyle = "single", InsertInterval = 0.4f },
                new WeaponDef { Id = "mallet", Name = "Mallet", Kind = WeaponKind.Melee, Model = "melee", Damage = 65, FireInterval = 0.8f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, Range = 1.7f, ActiveMoveScale = 1.5f },
                new WeaponDef { Id = "rifle", Name = "Charge Rifle", Kind = WeaponKind.Hitscan, Model = "rifle", Damage = 50, FireInterval = 1.5f, ClipSize = 25, MaxReserve = 0, ReloadTime = 0, Range = 0, FalloffStart = 1000, FalloffEnd = 1000, HeadshotMultiplier = 3, ChargeTime = 3.3f, ChargeMultiplier = 3f },
                new WeaponDef { Id = "smg", Name = "SMG", Kind = WeaponKind.Hitscan, Model = "smg", Damage = 8, Spread = 2.5f, FireInterval = 0.105f, Automatic = true, ClipSize = 25, MaxReserve = 75, ReloadTime = 1.1f, Range = 0, FalloffStart = 10, FalloffEnd = 35, FalloffMin = 0.5f },
                new WeaponDef { Id = "machete", Name = "Machete", Kind = WeaponKind.Melee, Model = "melee", Damage = 65, FireInterval = 0.8f, ClipSize = 0, MaxReserve = 0, ReloadTime = 0, Range = 1.6f, ActiveMoveScale = 1.5f },
            });
            d.Classes.AddRange(new[]
            {
                new ClassDef { Id = "runner", Name = "Runner", Description = "Fastest class. Double jump. Close-range scattergun bursts.", Health = 125, Speed = 9.0f, Accel = 120f, AirAccel = 40f, Jumps = 2, JumpHeight = 2.2f, AirJumpHeight = 4.4f, AirSteerOnly = true, Color = "#e8c547", Weapons = { "scattergun", "pistol", "bat" } },
                new ClassDef { Id = "rocketeer", Name = "Rocketeer", Description = "Splash damage soldier. Rocket-jump with your own blasts.", Health = 200, Speed = 3.4f, Color = "#c8553d", Weapons = { "rocket_launcher", "shotgun", "shovel" } },
                new ClassDef { Id = "bulwark", Name = "Bulwark", Description = "Huge health, huge body, a minigun, and a barrier wall you swing around you with your off hand. Slows down while firing.", Health = 300, Speed = 2.8f, JumpHeight = 0.9f, Scale = 1.5f, ShieldArc = 20f, Color = "#7a5c3e", Weapons = { "minigun", "shotgun", "fists" } },
                new ClassDef { Id = "mender", Name = "Mender", Description = "Heals and overheals teammates with the beam. Regenerates.", Health = 150, Speed = 4.0f, Regen = 3, Color = "#5fb49c", Weapons = { "heal_beam", "syringe_gun", "bonesaw" } },
                new ClassDef { Id = "bomber", Name = "Bomber", Description = "Bouncing grenades, plus sticky bombs you detonate with grip.", Health = 175, Speed = 3.6f, Color = "#3f6c9e", Weapons = { "grenade_launcher", "sticky_launcher", "mallet" } },
                new ClassDef { Id = "marksman", Name = "Marksman", Description = "Long range. Patient shots charge up; headshots triple.", Health = 125, Speed = 3.8f, Color = "#6b8f3a", Weapons = { "rifle", "smg", "machete" } },
            });
            d.Validate();
            return d;
        }
    }

    /// <summary>Shared gameplay constants used by both client prediction and server simulation.</summary>
    public static class GameConstants
    {
        public const float Gravity = 15f;           // m/s^2 (a little floaty-snappy, arcade feel)
        public const float PlayerRadius = 0.3f;
        public const float HeadRadius = 0.16f;
        public const float StandHeight = 1.75f;
        public const float MaxStepHeight = 0.45f;
        public const float AirControl = 0.35f;
        public const float SpawnProtection = 1.5f;
        public const float SnapshotInterpDelay = 0.1f;
        public const float MaxLagCompensation = 0.5f;
        public const float SpeedTolerance = 1.35f;  // allowed slack over class speed before correction
        public const float MaxFallSpeed = 40f;
    }
}
