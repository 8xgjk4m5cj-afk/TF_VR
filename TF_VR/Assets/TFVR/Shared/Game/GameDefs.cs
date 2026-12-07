// Data-driven classes and weapons. The built-in roster lives in Roster/ (one file per class, with every weapon that
// class can pick). The server applies cfg/gamedefs.json overrides on top and sends the result to every client on
// connect. Field meanings: WeaponDef.cs and ClassDef.cs.
using System;
using System.Collections.Generic;

namespace TFVR.Shared.Game
{
    public sealed class GameDefs
    {
        public List<ClassDef> Classes = new List<ClassDef>();
        public List<WeaponDef> Weapons = new List<WeaponDef>();
        private Dictionary<string, int> weaponIndex;

        public static readonly string[] SlotNames = { "Primary", "Secondary", "Melee" };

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

        // ---------------------------------------------------------------- loadouts

        /// <summary>Stock weapon definition in a class slot (0 primary, 1 secondary, 2 melee).</summary>
        public WeaponDef SlotWeapon(int classIndex, int slot) => Weapon(SlotWeaponIndex(classIndex, slot));

        /// <summary>Stock weapon index in a class slot.</summary>
        public int SlotWeaponIndex(int classIndex, int slot)
        {
            var c = Class(classIndex);
            if (c == null || slot < 0 || slot >= c.Weapons.Count) return -1;
            return WeaponIndexOf(c.Weapons[slot]);
        }

        /// <summary>Every weapon a class may carry in a slot: the stock weapon first, then the alternatives
        /// (weapons whose ClassId and Slot match), in roster order.</summary>
        public List<int> SlotOptions(int classIndex, int slot)
        {
            var list = new List<int>();
            var c = Class(classIndex);
            if (c == null) return list;
            var stock = SlotWeaponIndex(classIndex, slot);
            if (stock >= 0) list.Add(stock);
            for (var i = 0; i < Weapons.Count; i++)
                if (i != stock && Weapons[i].Slot == slot && string.Equals(Weapons[i].ClassId, c.Id, StringComparison.OrdinalIgnoreCase))
                    list.Add(i);
            return list;
        }

        /// <summary>The weapon a player actually carries: their choice if the class may use it there, else the stock one.</summary>
        public int LoadoutWeaponIndex(int classIndex, int slot, int choice)
        {
            if (choice >= 0 && SlotOptions(classIndex, slot).Contains(choice)) return choice;
            return SlotWeaponIndex(classIndex, slot);
        }

        // ---------------------------------------------------------------- serialisation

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
            string Name(string id) => Weapon(WeaponIndexOf(id))?.Name ?? id;
            sb.AppendLine("## Classes\n");
            sb.AppendLine("| Class | Health | Speed (m/s) | Jumps | Jump / air jump height (m) | Regen (hp/s) | Stock weapons | Notes |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|");
            foreach (var c in Classes)
                sb.AppendLine($"| {c.Name} | {c.Health} | {F(c.Speed)} | {c.Jumps} | {F(c.JumpHeight)}{(c.AirJumpHeight > 0 ? " / " + F(c.AirJumpHeight) : "")} | {F(c.Regen)} | {string.Join(", ", c.Weapons.ConvertAll(Name))} | {string.Join("; ", c.Notes())} |");

            sb.AppendLine("\n## Weapons\n");
            sb.AppendLine("Grouped by class. Each slot lists the stock weapon first, then the alternatives you can pick on the loadout screen.");
            sb.AppendLine("Damage is per bullet/pellet/projectile at close range. DPS = damage x pellets / fire interval (before falloff).");
            var listed = new HashSet<int>();
            for (var ci = 0; ci <= Classes.Count; ci++)
            {
                var rows = new List<int>();
                if (ci < Classes.Count)
                {
                    for (var slot = 0; slot < 3; slot++) rows.AddRange(SlotOptions(ci, slot));
                }
                else
                {
                    for (var i = 0; i < Weapons.Count; i++) if (!listed.Contains(i)) rows.Add(i);
                    if (rows.Count == 0) break;
                }
                sb.AppendLine($"\n### {(ci < Classes.Count ? Classes[ci].Name : "Other")}\n");
                sb.AppendLine("| Slot | Weapon | Type | Damage | Pellets | Fire interval (s) | DPS | Clip / spare | Reload | Range | Falloff (start-end m, min) | Notes |");
                sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|");
                foreach (var i in rows)
                {
                    listed.Add(i);
                    var w = Weapons[i];
                    var stock = ci < Classes.Count && SlotWeaponIndex(ci, w.Slot) == i;
                    var dps = w.Kind == WeaponKind.Beam ? "-" : F(w.Dps);
                    var ammo = !w.UsesAmmo ? "-" : $"{w.ClipSize} / {w.MaxReserve}";
                    var reload = !w.Reloads ? "-" : $"{F(w.ReloadTime)} s, {(w.SingleRoundReload ? "one at a time" : "magazine")}";
                    var range = w.Kind == WeaponKind.Hitscan && w.Range <= 0 ? "unlimited" : F(w.Range) + " m";
                    var falloff = w.Kind == WeaponKind.Hitscan && w.FalloffEnd > w.FalloffStart && w.FalloffStart < 1000 ? $"{F(w.FalloffStart)}-{F(w.FalloffEnd)}, x{F(w.FalloffMin)}" : "-";
                    var notes = w.Notes();
                    if (!string.IsNullOrEmpty(w.Description)) notes.Insert(0, $"*{w.Description}*");
                    sb.AppendLine($"| {SlotNames[MathUtil.Clamp(w.Slot, 0, 2)]}{(stock ? " (stock)" : "")} | {w.Name} | {w.Kind.ToString().ToLowerInvariant()} | {F(w.Damage)} | {w.Pellets} | {F(w.FireInterval)} | {dps} | {ammo} | {reload} | {range} | {falloff} | {string.Join("; ", notes)} |");
                }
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
                + "numbers. A new weapon id with \"class\" and \"slot\" becomes a loadout choice for that class. "
                + "gamedefs_reference.json (rewritten every start) shows every field and current default.")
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
            // Weapon indices travel as one byte (255 = "stock").
            if (Weapons.Count > 250) Weapons.RemoveRange(250, Weapons.Count - 250);
        }

        public static GameDefs CreateDefault()
        {
            var d = new GameDefs();
            Roster.AddAll(d);
            d.Validate();
            return d;
        }
    }

    /// <summary>Shared gameplay constants used by both client prediction and server simulation.</summary>
    public static class GameConstants
    {
        public const float Gravity = 15f;           // m/s^2 (a little floaty-snappy, arcade feel)
        public const float CritMultiplier = 3f;     // critical hits: x3 damage and no distance falloff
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
        /// <summary>False leaves sv_cheats, god, fly and infammo out of the game entirely. FALSE FOR A PUBLIC RELEASE
        /// (docs/RELEASE_CHECKLIST.md).</summary>
        public static readonly bool CheatsInThisBuild = true;
        public const float CheatFlySpeed = 9f;      // m/s
    }
}
