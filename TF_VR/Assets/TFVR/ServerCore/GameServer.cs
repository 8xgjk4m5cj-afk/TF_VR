// The authoritative game server. One instance runs inside the dedicated server program (TFVR_Server)
// or inside the game client as a listen server ("Create Server"). All game logic runs on one thread.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using TFVR.Server.Net;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Maps;
using TFVR.Shared.Net;

namespace TFVR.Server
{
    public sealed class ServerOptions
    {
        public string ContentRoot = "tfvr";
        public int Port = Protocol.DefaultPort;
        public int MaxPlayers = 24;
        public string StartMap = "";
        public bool IsListenServer;
        public int TickRate = 60;
        public int SnapshotRate = 30;
        public string ServerCfg = "server.cfg";
        public List<IMapSource> ExtraMapSources = new List<IMapSource>();
        public IEnumerable<string> DefaultMapCycle = Array.Empty<string>();
        /// <summary>Lines executed after server.cfg (e.g. "+hostname X" from the command line).</summary>
        public List<string> StartupCommands = new List<string>();
        public bool FileLogging = true;
    }

    public sealed partial class GameServer : IDisposable
    {
        public readonly ServerOptions Options;
        public readonly ServerContent Content;
        public readonly CommandSystem Commands = new CommandSystem();
        public readonly ServerEvents Events = new ServerEvents();
        public readonly GameRules Rules;
        public NetServer Net { get; private set; }
        public GameDefs Defs { get; private set; }
        public string DefsJson { get; private set; }
        public LoadedMap Map { get; private set; }
        /// <summary>Bot navigation graph for the current map (built on map load).</summary>
        public NavGrid Nav { get; private set; }
        public readonly List<ServerPlayer> Players = new List<ServerPlayer>();
        public int MaxPlayers { get; }
        public int Port => Options.Port;
        public bool IsListenServer => Options.IsListenServer;
        public float Now { get; private set; }
        public uint TickCount { get; private set; }
        public int TickRate { get; }
        public int SnapshotRate { get; }
        public bool ShutdownRequested { get; private set; }
        public string Motd { get; private set; } = "";
        public readonly List<IServerPlugin> Plugins = new List<IServerPlugin>();

        private readonly ServerPlayer[] slots;
        private readonly ConcurrentQueue<KeyValuePair<string, CommandContext>> pendingCommands = new ConcurrentQueue<KeyValuePair<string, CommandContext>>();
        private readonly Stopwatch clock = new Stopwatch();
        private long mapTicks;
        private List<string> mapCycle = new List<string>();
        private string forcedNextMap;
        private float nextSlowTick, nextInfoPublish, nextHeartbeat, nextBalanceCheck;
        private readonly System.Random random = new System.Random();
        private readonly Dictionary<ClientConnection, float> pendingConnections = new Dictionary<ClientConnection, float>();
        private readonly Dictionary<string, (int fails, DateTime until)> rconFailures = new Dictionary<string, (int, DateTime)>();
        private readonly HashSet<RconConnection> rconAuthed = new HashSet<RconConnection>();
        private string pendingLevelChange;

        public GameServer(ServerOptions options)
        {
            Options = options;
            MaxPlayers = MathUtil.Clamp(options.MaxPlayers, 2, Protocol.MaxPlayers);
            TickRate = MathUtil.Clamp(options.TickRate, 20, 128);
            SnapshotRate = MathUtil.Clamp(options.SnapshotRate, 10, TickRate);
            slots = new ServerPlayer[Protocol.MaxPlayers + 1];
            Content = new ServerContent(options.ContentRoot);
            foreach (var src in options.ExtraMapSources) Content.MapSources.Add(src);
            Commands.ConfigDirectory = Content.CfgDir;
            Rules = new GameRules(this);
            RegisterCvars();
            RegisterCommands();
        }

        // ------------------------------------------------------------------ lifecycle

        /// <summary>Loads content, binds sockets and loads the first map. Throws if the port is in use.</summary>
        public void Start()
        {
            if (Options.FileLogging) ServerLog.EnableFileLog(Content.LogsDir);
            Content.EnsureDefaultConfigs(Options.DefaultMapCycle.Any() ? Options.DefaultMapCycle : Content.ListMaps());
            Defs = Content.LoadGameDefs();
            DefsJson = Defs.ToJson(false);
            Motd = Content.ReadMotd();
            LoadAdminsAndBans();
            mapCycle = Content.ReadMapCycle();
            ExecConfigs(null);

            Net = new NetServer(Port);
            Net.Start();
            clock.Start();
            ServerLog.Info($"{Protocol.GameName} {(IsListenServer ? "listen" : "dedicated")} server v{Protocol.GameVersion} (protocol {Protocol.Version})");
            ServerLog.Info($"Listening on TCP+UDP port {Port} | maxplayers {MaxPlayers} | tickrate {TickRate} | content {Content.Root}");

            var first = !string.IsNullOrEmpty(Options.StartMap) ? Options.StartMap : mapCycle.FirstOrDefault();
            if (string.IsNullOrEmpty(first)) throw new InvalidOperationException($"No maps found. Put map .json files in {Content.MapsDir}");
            if (!LoadLevel(first, out var error))
            {
                ServerLog.Error(error);
                var fallback = mapCycle.FirstOrDefault(m => m != first);
                if (fallback == null || !LoadLevel(fallback, out error)) throw new InvalidOperationException(error);
            }
            if (!SvLan.Bool && !string.IsNullOrWhiteSpace(SvMaster.String)) nextHeartbeat = 2f;
        }

        /// <summary>Blocking main loop at the configured tick rate. Returns after Shutdown() or cancellation.</summary>
        public void Run(CancellationToken token)
        {
            var dt = 1.0 / TickRate;
            var next = clock.Elapsed.TotalSeconds;
            while (!token.IsCancellationRequested && !ShutdownRequested)
            {
                var now = clock.Elapsed.TotalSeconds;
                if (now < next)
                {
                    var waitMs = (next - now) * 1000.0;
                    if (waitMs > 1.5) Thread.Sleep(Math.Max(1, (int)(waitMs - 1)));
                    else Thread.Yield();
                    continue;
                }
                try { Step((float)dt); }
                catch (Exception e) { ServerLog.Error("Tick error: " + e); }
                next += dt;
                if (now - next > 0.5) next = now; // massively behind (debugger, sleep): don't spiral
            }
            StopNetworking("Server shutting down");
        }

        public void RequestShutdown() => ShutdownRequested = true;

        /// <summary>Queues a console command from any thread (stdin, UI). Executed on the next tick.</summary>
        public void EnqueueCommand(string line, CommandContext ctx = null) =>
            pendingCommands.Enqueue(new KeyValuePair<string, CommandContext>(line, ctx ?? CommandContext.ServerConsole()));

        public void Dispose()
        {
            StopNetworking("Server shutting down");
            foreach (var p in Plugins)
            {
                try { p.OnUnload(); } catch { }
            }
        }

        private void StopNetworking(string reason)
        {
            if (Net == null) return;
            foreach (var p in Players.Where(p => p.Conn != null).ToList()) KickInternal(p, reason, false);
            Thread.Sleep(100);
            Net.Stop();
            Net = null;
            ServerLog.Info("Server stopped.");
        }

        // ------------------------------------------------------------------ main tick

        private void Step(float dt)
        {
            TickCount++;
            mapTicks++;
            Now = (float)(mapTicks * (1.0 / TickRate));

            ProcessNetEvents();
            ProcessPendingCommands();
            if (pendingLevelChange != null)
            {
                var map = pendingLevelChange;
                pendingLevelChange = null;
                if (!LoadLevel(map, out var error)) Broadcast(MessageKind.Console, "changelevel failed: " + error, 0);
                return;
            }
            if (Map == null) return;

            UpdatePlayers(dt);
            UpdateProjectiles(dt);
            UpdatePickupsAndTriggers(dt);
            Rules.Tick(dt);
            foreach (var p in Players) p.RecordHistory(Now);

            if (mapTicks % Math.Max(1, TickRate / SnapshotRate) == 0) SendSnapshots();
            if (Now >= nextSlowTick) { nextSlowTick = Now + 0.5f; SlowTick(); }
            Events.RaiseTick(dt);
        }

        private void SlowTick()
        {
            SendDirtyPlayerInfo();
            CheckTimeouts();
            MaintainBotQuota();
            if (Now >= nextBalanceCheck) { nextBalanceCheck = Now + 5f; AutoBalance(); }
            if (Now >= nextInfoPublish) { nextInfoPublish = Now + 1f; PublishInfo(); }
            if (Now >= nextHeartbeat && !SvLan.Bool && !string.IsNullOrWhiteSpace(SvMaster.String))
            {
                nextHeartbeat = Now + 60f;
                SendHeartbeats();
            }
        }

        private void ProcessPendingCommands()
        {
            var n = 0;
            while (n++ < 64 && pendingCommands.TryDequeue(out var cmd)) Commands.Execute(cmd.Key, cmd.Value);
        }

        // ------------------------------------------------------------------ queries

        public IEnumerable<ServerPlayer> InGamePlayers => Players.Where(p => p.InGame);
        public IEnumerable<ServerPlayer> PlayersOnTeam(Team t) => Players.Where(p => p.InGame && p.Team == t);
        public IEnumerable<ServerPlayer> Humans => Players.Where(p => !p.IsBot);
        public ServerPlayer PlayerById(int id) => id > 0 && id < slots.Length ? slots[id] : null;

        /// <summary>Finds a player by "#id", exact name, or unique partial name (case-insensitive).</summary>
        public ServerPlayer FindPlayer(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return null;
            if (query.StartsWith("#") && int.TryParse(query.Substring(1), out var id)) return PlayerById(id);
            var exact = Players.FirstOrDefault(p => string.Equals(p.DisplayName, query, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
            var partial = Players.Where(p => p.DisplayName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            return partial.Count == 1 ? partial[0] : null;
        }

        public string NextMapName
        {
            get
            {
                if (!string.IsNullOrEmpty(forcedNextMap)) return forcedNextMap;
                if (mapCycle.Count == 0) return Map?.Name ?? "";
                var idx = Map == null ? -1 : mapCycle.FindIndex(m => string.Equals(m, Map.Name, StringComparison.OrdinalIgnoreCase));
                return mapCycle[(idx + 1) % mapCycle.Count];
            }
        }

        public void SetNextMap(string name) => forcedNextMap = name;
        public IReadOnlyList<string> MapCycle => mapCycle;

        // ------------------------------------------------------------------ level changes

        /// <summary>Changes map at the start of the next tick (safe to call from anywhere on the game thread).</summary>
        public void ChangeLevel(string map, string reason)
        {
            ServerLog.Info($"Changing level to {map} ({reason})");
            pendingLevelChange = map;
        }

        private bool LoadLevel(string name, out string error)
        {
            var loaded = Content.LoadMap(name, out error);
            if (loaded == null) return false;
            foreach (var issue in loaded.Issues) ServerLog.Warn($"[{loaded.Name}] {issue}");

            Map = loaded;
            forcedNextMap = null;
            // The clock restarts with the map (it would lose precision over days), and with it every stored time.
            var oldNow = Now;
            mapTicks = 0;
            Now = 0;
            nextSlowTick = nextInfoPublish = nextBalanceCheck = nextPingRefresh = 0;
            foreach (var conn in pendingConnections.Keys.ToList()) pendingConnections[conn] = 0;
            foreach (var p in Players) p.RestartClock(oldNow);
            projectiles.Clear();
            BuildPickupsAndZones();
            var navClock = Stopwatch.StartNew();
            Nav = NavGrid.Build(loaded.World, hurtZones.Select(h => h.zone).ToList());
            ServerLog.Debug($"Bot nav grid: {Nav.NodeCount} nodes in {navClock.ElapsedMilliseconds} ms");
            mapCycle = Content.ReadMapCycle();
            Motd = Content.ReadMotd();
            ExecConfigs(loaded.Name);

            foreach (var p in Players)
            {
                p.Alive = false;
                p.CarriedFlag = null;
                p.HealTarget = null;
                p.Kills = p.Deaths = p.Assists = p.Captures = p.Defenses = 0;
                p.HealingDone = 0;
                p.InfoDirty = true;
                if (p.IsBot) { p.InGame = true; p.RespawnAt = 0; }
                else p.InGame = false;
            }
            Rules.OnMapStart(loaded);

            var change = new MapChangeMsg { MapName = loaded.Name, Hash = loaded.Hash, Size = loaded.Bytes.Length, Mode = loaded.Data.ModeKind };
            var w2 = Protocol.BeginFrame((byte)S2C.MapChange);
            change.Write(w2);
            BroadcastFrame(Protocol.EndFrame(w2), p => !p.IsBot);
            ServerLog.Info($"Map: {loaded.Name} \"{loaded.Data.DisplayTitle}\" ({loaded.Data.Brushes.Count} brushes, {loaded.Data.Entities.Count} entities, {GameModes.Title(loaded.Data.ModeKind)})");
            Events.RaiseMapStarted(loaded.Name);
            PublishInfo();
            if (!SvLan.Bool) nextHeartbeat = Math.Min(nextHeartbeat, 1f);
            return true;
        }

        /// <summary>
        /// server.cfg, then the optional per-map cfg/&lt;map&gt;.cfg (like Source), then command-line "+cvar value"
        /// overrides, so settings given on the command line always win.
        /// </summary>
        private void ExecConfigs(string mapName)
        {
            var ctx = new CommandContext { Source = CommandSource.Config };
            suppressCvarNotify = true;
            try
            {
                Commands.Exec(Options.ServerCfg, ctx);
                if (mapName != null && System.IO.File.Exists(System.IO.Path.Combine(Content.CfgDir, mapName + ".cfg")))
                    Commands.Exec(mapName + ".cfg", ctx);
                foreach (var cmd in Options.StartupCommands) Commands.Execute(cmd, ctx);
            }
            finally { suppressCvarNotify = false; }
        }

        private bool suppressCvarNotify;

        // ------------------------------------------------------------------ spawning

        public void Spawn(ServerPlayer p)
        {
            if (Map == null || !Teams.IsPlaying(p.Team)) return;
            if (p.DesiredClass >= 0) p.ClassIndex = p.DesiredClass;
            var cls = Defs.Class(p.ClassIndex);
            if (cls == null) return;

            var point = PickSpawnPoint(p.Team);
            p.Alive = true;
            p.BodyScale = cls.Scale;
            if (p.IsBot)
            {
                // Bots roll a random loadout each life, so every weapon shows up in play.
                for (var slot = 0; slot < 3; slot++)
                {
                    var options = Defs.SlotOptions(p.ClassIndex, slot);
                    p.Loadout[slot] = options.Count > 0 ? options[random.Next(options.Count)] : -1;
                }
            }
            var healthBonus = 0;
            p.ShieldSpec = null;
            p.ShieldWeapon = -1;
            for (var slot = 0; slot < p.Weapons.Length; slot++)
            {
                var ws = p.Weapons[slot];
                ws.WeaponIndex = Defs.LoadoutWeaponIndex(p.ClassIndex, slot, slot < p.Loadout.Length ? p.Loadout[slot] : -1);
                ws.Def = Defs.Weapon(ws.WeaponIndex);
                healthBonus += ws.Def?.MaxHealthBonus ?? 0;
                if (p.ShieldSpec == null && ws.Def?.Shield != null) { p.ShieldSpec = ws.Def.Shield; p.ShieldWeapon = ws.WeaponIndex; }
                ws.Fill();
                ws.NextFire = 0;
                ws.SpinUp = 0;
                ws.LastFire = Now - 10f;
            }
            p.MaxHealth = Math.Max(1, cls.Health + healthBonus);
            p.Health = p.MaxHealth;
            p.ShieldHp = p.ShieldSpec?.Energy ?? 0f;
            p.ShieldUp = p.ShieldBroken = p.ShieldWasHeld = false; // a button still held opens it again
            p.ShieldCooldownUntil = p.ShieldRegenAt = p.ShieldResistUntil = -1;
            p.ShieldAim.Valid = false;
            p.BeamCharge = 0f;
            p.BeamChargeOn = false;
            p.ProtectedUntil = -1;
            p.ProtectedBy = null;
            p.ActiveSlot = 0;
            p.SpawnedAt = Now;
            p.RespawnAt = -1;
            p.HealTarget = null;
            p.RecentDamagers.Clear();
            p.CarriedFlag = null;
            p.Pose = PlayerPose.Standing(point.Pos, point.Yaw);
            p.LastValidPosition = point.Pos;
            p.LastAcceptedPoseAt = Now;
            p.SpeedViolations = 0;
            p.TeleportId++;
            p.ClearHistory();
            p.InfoDirty = true;
            p.Bot?.OnSpawn();

            var msg = new SpawnMsg { Position = point.Pos, Yaw = point.Yaw, ClassId = (byte)p.ClassIndex, Health = (short)p.Health, TeleportId = p.TeleportId };
            for (var slot = 0; slot < 3; slot++) msg.Weapons[slot] = p.Weapons[slot].WeaponIndex >= 0 ? (byte)p.Weapons[slot].WeaponIndex : Protocol.StockWeapon;
            var w = Protocol.BeginFrame((byte)S2C.Spawn);
            msg.Write(w);
            p.Send(Protocol.EndFrame(w));
            Events.RaisePlayerSpawned(p);
        }

        private MapEntity PickSpawnPoint(Team team)
        {
            var spawns = Map.Data.EntitiesOfType(EntityTypes.Spawn).Where(s => s.Team == team).ToList();
            if (spawns.Count == 0) spawns = Map.Data.EntitiesOfType(EntityTypes.Spawn).Where(s => s.Team == Team.Unassigned).ToList();
            if (spawns.Count == 0) spawns = Map.Data.EntitiesOfType(EntityTypes.Spawn).ToList();
            if (spawns.Count == 0) return new MapEntity { Pos = new Vec3(0, 1, 0) };
            var free = spawns.Where(s => !Players.Any(o => o.Alive && Vec3.DistanceSq(o.Feet, s.Pos) < 1.2f)).ToList();
            var pool = free.Count > 0 ? free : spawns;
            return pool[random.Next(pool.Count)];
        }

        // ------------------------------------------------------------------ messaging helpers

        public void BroadcastFrame(byte[] frame, Func<ServerPlayer, bool> filter = null)
        {
            foreach (var p in Players)
                if (p.Conn != null && (filter == null || filter(p))) p.Conn.Send(frame);
        }

        public void Broadcast(MessageKind kind, string text, float duration, Team onlyTeam = Team.Unassigned)
        {
            var w = Protocol.BeginFrame((byte)S2C.ServerMessage);
            new ServerMessageMsg { Kind = kind, Text = text, Duration = duration }.Write(w);
            BroadcastFrame(Protocol.EndFrame(w), p => onlyTeam == Team.Unassigned || p.Team == onlyTeam);
        }

        public void SendMessage(ServerPlayer p, MessageKind kind, string text, float duration = 3f)
        {
            if (p?.Conn == null) return;
            var w = Protocol.BeginFrame((byte)S2C.ServerMessage);
            new ServerMessageMsg { Kind = kind, Text = text, Duration = duration }.Write(w);
            p.Send(Protocol.EndFrame(w));
        }

        /// <summary>Server chat line ("Console: ..."), shown in every client's chat feed.</summary>
        public void Say(string text, Team onlyTeam = Team.Unassigned)
        {
            var w = Protocol.BeginFrame((byte)S2C.Chat);
            new ChatMsg { FromId = 0, Team = Team.Unassigned, TeamOnly = onlyTeam != Team.Unassigned, Text = text }.Write(w);
            BroadcastFrame(Protocol.EndFrame(w), p => onlyTeam == Team.Unassigned || p.Team == onlyTeam);
            ServerLog.Chat("Console: " + text);
        }

        public void SendObjectiveEvent(ObjectiveEventKind kind, Team team, byte playerId, byte index, string text)
        {
            var w = Protocol.BeginFrame((byte)S2C.ObjectiveEvent);
            new ObjectiveEventMsg { Kind = kind, Team = team, PlayerId = playerId, Index = index, Text = text }.Write(w);
            BroadcastFrame(Protocol.EndFrame(w));
        }

        public void SendRoundEvent(RoundEventKind kind, Team winner, string text, float duration)
        {
            var w = Protocol.BeginFrame((byte)S2C.RoundEvent);
            new RoundEventMsg { Kind = kind, Winner = winner, Text = text, NextMap = NextMapName, Duration = duration }.Write(w);
            BroadcastFrame(Protocol.EndFrame(w));
        }

        // ------------------------------------------------------------------ info / master

        private void PublishInfo()
        {
            if (Net == null) return;
            var info = new ServerInfo
            {
                Name = Hostname.String, Map = Map?.Name ?? "", Players = (byte)Players.Count, MaxPlayers = (byte)MaxPlayers,
                Bots = (byte)Players.Count(p => p.IsBot), ServerType = IsListenServer ? 'l' : 'd',
                Environment = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? 'w' : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? 'm' : 'l',
                Password = !string.IsNullOrEmpty(SvPassword.String), GamePort = (ushort)Port,
                Keywords = $"mode:{(Map != null ? GameModes.Id(Map.Data.ModeKind) : "tdm")},p:{Protocol.Version}" + (string.IsNullOrWhiteSpace(SvTags.String) ? "" : "," + SvTags.String.Replace(" ", "")),
            };
            var published = new PublishedInfo { Info = info };
            foreach (var p in Players)
                published.Players.Add(new QueryPlayer { Index = p.Id, Name = p.DisplayName, Score = p.Score, Duration = Math.Max(0, Now - p.ConnectedAt) });
            foreach (var cv in Commands.Cvars.Where(c => (c.Flags & CvarFlags.ServerInfo) != 0 && (c.Flags & CvarFlags.Protected) == 0))
                published.Rules.Add(new KeyValuePair<string, string>(cv.Name, cv.String));
            Net.Published = published;
        }

        private void SendHeartbeats()
        {
            var targets = SvMaster.String.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var packet = ServerQuery.BuildHeartbeat((ushort)Port, Hostname.String);
            var net = Net;
            System.Threading.Tasks.Task.Run(() =>
            {
                foreach (var t in targets)
                {
                    try
                    {
                        var host = t;
                        var port = Protocol.DefaultMasterPort;
                        var colon = t.LastIndexOf(':');
                        if (colon > 0 && int.TryParse(t.Substring(colon + 1), out var parsed)) { host = t.Substring(0, colon); port = parsed; }
                        var addr = System.Net.Dns.GetHostAddresses(host).FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
                        if (addr != null) net?.SendUdp(packet, new System.Net.IPEndPoint(addr, port));
                    }
                    catch (Exception e) { ServerLog.Warn($"Master heartbeat to {t} failed: {e.Message}"); }
                }
            });
        }
    }
}
