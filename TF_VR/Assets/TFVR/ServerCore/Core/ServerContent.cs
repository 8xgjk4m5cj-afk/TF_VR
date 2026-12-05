// Server content folder, laid out like a Source game directory:
//   <root>/cfg/server.cfg, mapcycle.txt, motd.txt, gamedefs.json, admins.cfg, banned_user.cfg, banned_ip.cfg
//   <root>/maps/*.json   (drop a map here and it is immediately available; clients download it on join)
//   <root>/addons/*.dll  (server plugins, dedicated server only)
//   <root>/logs/
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Maps;

namespace TFVR.Server
{
    public interface IMapSource
    {
        IEnumerable<string> ListMaps();
        byte[] TryLoad(string name);
    }

    public sealed class DirectoryMapSource : IMapSource
    {
        public readonly string Directory;
        public DirectoryMapSource(string directory) { Directory = directory; }

        public IEnumerable<string> ListMaps()
        {
            if (!System.IO.Directory.Exists(Directory)) return Enumerable.Empty<string>();
            return System.IO.Directory.GetFiles(Directory, "*.json").Select(Path.GetFileNameWithoutExtension);
        }

        public byte[] TryLoad(string name)
        {
            var path = Path.Combine(Directory, MapData.SanitizeName(name) + ".json");
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
    }

    /// <summary>In-memory maps (used by the Unity listen server for maps built into the game).</summary>
    public sealed class MemoryMapSource : IMapSource
    {
        private readonly Dictionary<string, byte[]> maps = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        public void Add(string name, byte[] bytes) => maps[MapData.SanitizeName(name)] = bytes;
        public IEnumerable<string> ListMaps() => maps.Keys;
        public byte[] TryLoad(string name) => maps.TryGetValue(MapData.SanitizeName(name), out var b) ? b : null;
    }

    public sealed class LoadedMap
    {
        public string Name;
        public byte[] Bytes;
        public string Hash;
        public MapData Data;
        public CollisionWorld World;
        public List<MapIssue> Issues = new List<MapIssue>();
    }

    public sealed class ServerContent
    {
        public readonly string Root;
        public readonly string CfgDir;
        public readonly string MapsDir;
        public readonly string LogsDir;
        public readonly string AddonsDir;
        public readonly List<IMapSource> MapSources = new List<IMapSource>();

        public ServerContent(string root)
        {
            Root = Path.GetFullPath(root);
            CfgDir = Path.Combine(Root, "cfg");
            MapsDir = Path.Combine(Root, "maps");
            LogsDir = Path.Combine(Root, "logs");
            AddonsDir = Path.Combine(Root, "addons");
            foreach (var d in new[] { Root, CfgDir, MapsDir, LogsDir, AddonsDir }) Directory.CreateDirectory(d);
            MapSources.Add(new DirectoryMapSource(MapsDir));
        }

        public List<string> ListMaps() =>
            MapSources.SelectMany(s => s.ListMaps()).Select(MapData.SanitizeName).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList();

        public bool MapExists(string name) => MapSources.Any(s => s.ListMaps().Any(m => string.Equals(m, name, StringComparison.OrdinalIgnoreCase)));

        /// <summary>Loads, parses, validates and builds collision for a map. Returns null and an error on failure.</summary>
        public LoadedMap LoadMap(string name, out string error)
        {
            error = null;
            name = MapData.SanitizeName(name);
            byte[] bytes = null;
            foreach (var src in MapSources)
            {
                bytes = src.TryLoad(name);
                if (bytes != null) break;
            }
            if (bytes == null) { error = $"Map '{name}' not found in {MapsDir}"; return null; }
            if (bytes.Length > Shared.Net.Protocol.MaxMapBytes) { error = $"Map '{name}' is too large ({bytes.Length} bytes)"; return null; }
            try
            {
                var data = MapData.FromJson(Encoding.UTF8.GetString(bytes));
                data.Name = name;
                var loaded = new LoadedMap { Name = name, Bytes = bytes, Hash = MapData.ComputeHash(bytes), Data = data, World = new CollisionWorld(data) };
                loaded.Issues = MapValidator.Validate(data);
                var fatal = loaded.Issues.FirstOrDefault(i => i.IsError);
                if (fatal != null) { error = $"Map '{name}' failed validation: {fatal.Message}"; return null; }
                return loaded;
            }
            catch (Exception e)
            {
                error = $"Map '{name}' could not be parsed: {e.Message}";
                return null;
            }
        }

        public List<string> ReadMapCycle()
        {
            var available = ListMaps();
            var path = Path.Combine(CfgDir, "mapcycle.txt");
            var cycle = new List<string>();
            if (File.Exists(path))
            {
                foreach (var raw in File.ReadAllLines(path))
                {
                    var line = raw.Trim();
                    var comment = line.IndexOf("//", StringComparison.Ordinal);
                    if (comment >= 0) line = line.Substring(0, comment).Trim();
                    if (line.Length == 0) continue;
                    var name = MapData.SanitizeName(line);
                    if (available.Contains(name, StringComparer.OrdinalIgnoreCase)) cycle.Add(name);
                    else ServerLog.Warn($"mapcycle.txt: map '{line}' not found, skipping");
                }
            }
            return cycle.Count > 0 ? cycle : available;
        }

        public string ReadMotd()
        {
            var path = Path.Combine(CfgDir, "motd.txt");
            return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
        }

        /// <summary>
        /// cfg/gamedefs.json holds OVERRIDES only (see GameDefs.FromJson); cfg/gamedefs_reference.json is rewritten
        /// on every start with the full built-in numbers so admins can see every field. Older versions wrote a full
        /// copy of the defaults as gamedefs.json, which froze every server on that version's numbers; such a file
        /// (no "format" marker) is renamed to gamedefs.old.json and replaced with an empty override file.
        /// </summary>
        public GameDefs LoadGameDefs()
        {
            var path = Path.Combine(CfgDir, "gamedefs.json");
            TryWrite(Path.Combine(CfgDir, "gamedefs_reference.json"), GameDefs.CreateDefault().ToJson());
            if (File.Exists(path))
            {
                try
                {
                    var text = File.ReadAllText(path);
                    if (JsonValue.Parse(text)["format"].AsInt(0) < GameDefs.OverrideFormat)
                    {
                        var old = Path.Combine(CfgDir, "gamedefs.old.json");
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(path, old);
                        ServerLog.Warn("gamedefs.json was a full copy from an older version; moved it to gamedefs.old.json and using the built-in numbers");
                    }
                    else
                    {
                        var defs = GameDefs.FromJson(text);
                        ServerLog.Info($"Loaded gamedefs.json overrides: {defs.Classes.Count} classes, {defs.Weapons.Count} weapons");
                        return defs;
                    }
                }
                catch (Exception e)
                {
                    ServerLog.Error($"gamedefs.json is invalid ({e.Message}); using built-in defaults");
                    return GameDefs.CreateDefault();
                }
            }
            if (!File.Exists(path)) TryWrite(path, GameDefs.OverrideTemplate());
            return GameDefs.CreateDefault();
        }

        public string ReadText(string file) { var p = Path.Combine(CfgDir, file); return File.Exists(p) ? File.ReadAllText(p) : null; }
        public string[] ReadLines(string file) { var p = Path.Combine(CfgDir, file); return File.Exists(p) ? File.ReadAllLines(p) : Array.Empty<string>(); }

        public static bool TryWrite(string path, string text)
        {
            try { File.WriteAllText(path, text, new UTF8Encoding(false)); return true; }
            catch (Exception e) { ServerLog.Warn($"Could not write {path}: {e.Message}"); return false; }
        }

        /// <summary>Writes starter config files if they do not exist yet. Never overwrites admin edits.</summary>
        public void EnsureDefaultConfigs(IEnumerable<string> defaultMapCycle)
        {
            WriteIfMissing("server.cfg", DefaultServerCfg);
            WriteIfMissing("motd.txt", "Welcome to a TF_VR server!\nBe excellent to each other. Type !help in chat for commands.");
            WriteIfMissing("mapcycle.txt", "// One map per line. The server rotates through these in order.\n" + string.Join("\n", defaultMapCycle) + "\n");
            WriteIfMissing("admins.cfg", "// In-game admins, one per line: \"<player id>\" \"note\"\n// Players can see their id in Settings > Account, and admins can run 'status' to list ids.\n");
            WriteIfMissing("banned_user.cfg", "");
            WriteIfMissing("banned_ip.cfg", "");
        }

        private void WriteIfMissing(string file, string text)
        {
            var path = Path.Combine(CfgDir, file);
            if (!File.Exists(path)) TryWrite(path, text);
        }

        public const string DefaultServerCfg =
@"// TF_VR server configuration. Executed at startup and on every map change, like Source's server.cfg.
// Any console command or cvar can go here. Type 'cvarlist' in the server console to see everything.

hostname ""TF_VR Server""
sv_password """"                    // require a password to join (empty = public)
rcon_password """"                  // enables remote console (Source RCON protocol on the game port, TCP)
sv_lan 0                          // 1 = LAN only: no master-server heartbeats
sv_master_server """"               // master list server(s), e.g. ""203.0.113.5:27010"" (comma separated)
sv_tags """"                        // extra tags shown in the server browser

mp_timelimit 30                   // minutes per map, 0 = no limit
mp_winlimit 0                     // map ends when a team wins this many rounds (0 = off)
mp_maxrounds 0                    // map ends after this many rounds (0 = off)
mp_respawnwavetime 8              // seconds between respawn waves
mp_friendlyfire 0
mp_autoteambalance 1
mp_teams_unbalance_limit 1
mp_waitingforplayers_time 20      // warm-up before the first round

tfvr_bot_quota 0                  // keep the server filled with bots up to this many players
tfvr_koth_timer 180               // King of the Hill: seconds a team must hold the point
tfvr_koth_unlock 30               // King of the Hill: seconds before the point unlocks
tfvr_ctf_caplimit 3               // Capture the Flag: captures to win
";
    }
}
