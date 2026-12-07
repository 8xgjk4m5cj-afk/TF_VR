// Console variables and commands, named after their Source-engine equivalents where one exists,
// so anyone who has run a TF2 server feels at home.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using TFVR.Shared;
using TFVR.Shared.Net;

namespace TFVR.Server
{
    public sealed partial class GameServer
    {
        public ConVar Hostname, SvPassword, RconPassword, SvLan, SvMaster, SvTags, SvTimeout, SvAllowDownload;
        public ConVar MpTimelimit, MpWinlimit, MpMaxrounds, MpRespawnWave, MpFriendlyFire, MpAutoTeamBalance, MpUnbalanceLimit;
        public ConVar MpWaitingTime, MpBonusRoundTime, MpSpawnProtect, MpIdleKick, MpRandomCrits;
        public ConVar KothTimer, KothUnlock, CtfCapLimit, BotQuota, BotDifficulty;

        private void RegisterCvars()
        {
            var c = Commands;
            Hostname = c.Register("hostname", "TF_VR Server", CvarFlags.ServerInfo | CvarFlags.Replicated, "Server name shown in the browser");
            SvPassword = c.Register("sv_password", "", CvarFlags.Protected | CvarFlags.ConsoleOnly, "Password required to join (empty = none)");
            RconPassword = c.Register("rcon_password", "", CvarFlags.Protected | CvarFlags.ConsoleOnly, "Remote console password (empty = RCON disabled)");
            SvLan = c.Register("sv_lan", "0", CvarFlags.ServerInfo, "1 = LAN only, no master server heartbeats", 0, 1);
            SvMaster = c.Register("sv_master_server", "", CvarFlags.ConsoleOnly, "Master server(s) host:port, comma separated");
            SvTags = c.Register("sv_tags", "", CvarFlags.ServerInfo, "Comma-separated tags for the server browser");
            SvTimeout = c.Register("sv_timeout", "30", CvarFlags.None, "Seconds before an unresponsive client is dropped", 5, 600);
            SvAllowDownload = c.Register("sv_allowdownload", "1", CvarFlags.ServerInfo, "Allow clients to download maps they don't have", 0, 1);
            MpTimelimit = c.Register("mp_timelimit", "30", CvarFlags.ServerInfo | CvarFlags.Notify | CvarFlags.Replicated, "Minutes per map (0 = no limit)", 0, 1440);
            MpWinlimit = c.Register("mp_winlimit", "0", CvarFlags.ServerInfo | CvarFlags.Notify, "Rounds a team must win to end the map (0 = off)", 0, 100);
            MpMaxrounds = c.Register("mp_maxrounds", "0", CvarFlags.ServerInfo | CvarFlags.Notify, "Rounds per map (0 = off)", 0, 100);
            MpRespawnWave = c.Register("mp_respawnwavetime", "8", CvarFlags.ServerInfo | CvarFlags.Notify, "Seconds between respawn waves", 1, 60);
            MpFriendlyFire = c.Register("mp_friendlyfire", "0", CvarFlags.ServerInfo | CvarFlags.Notify | CvarFlags.Replicated, "Allow damaging teammates", 0, 1);
            MpAutoTeamBalance = c.Register("mp_autoteambalance", "1", CvarFlags.ServerInfo, "Automatically balance teams", 0, 1);
            MpUnbalanceLimit = c.Register("mp_teams_unbalance_limit", "1", CvarFlags.ServerInfo, "Max player difference between teams (0 = off)", 0, 32);
            MpWaitingTime = c.Register("mp_waitingforplayers_time", "20", CvarFlags.None, "Warm-up seconds before the first round", 0, 300);
            MpBonusRoundTime = c.Register("mp_bonusroundtime", "10", CvarFlags.None, "Seconds of humiliation after a round", 3, 30);
            MpSpawnProtect = c.Register("mp_spawnprotection", "1.5", CvarFlags.None, "Seconds of damage immunity after spawning", 0, 10);
            MpRandomCrits = c.Register("tf_weapon_criticals", "1", CvarFlags.ServerInfo | CvarFlags.Notify, "Random critical hits (a charged Fury Beam's crits always work)", 0, 1);
            MpIdleKick = c.Register("mp_idle_kick_minutes", "0", CvarFlags.None, "Kick idle players after N minutes (0 = off)", 0, 120);
            KothTimer = c.Register("tfvr_koth_timer", "180", CvarFlags.ServerInfo, "King of the Hill: seconds a team must own the point", 10, 3600);
            KothUnlock = c.Register("tfvr_koth_unlock", "30", CvarFlags.ServerInfo, "King of the Hill: seconds before the point unlocks", 0, 600);
            CtfCapLimit = c.Register("tfvr_ctf_caplimit", "3", CvarFlags.ServerInfo, "Capture the Flag: captures to win a round", 1, 50);
            BotQuota = c.Register("tfvr_bot_quota", "0", CvarFlags.ServerInfo, "Fill the server with bots up to this many players", 0, Protocol.MaxPlayers);
            BotDifficulty = c.Register("tfvr_bot_difficulty", "1", CvarFlags.None, "Bot skill: 0 easy, 1 normal, 2 hard, 3 expert", 0, 3);
            RegisterCheats();
            c.Register("sv_debug", "0", CvarFlags.None, "Verbose debug logging", 0, 1).Changed += (cv, _) => ServerLog.DebugEnabled = cv.Bool;

            foreach (var cv in Commands.Cvars.Where(v => (v.Flags & CvarFlags.Notify) != 0))
                cv.Changed += (v, old) => { if (Net != null && Map != null && !suppressCvarNotify) Say($"Server cvar '{v.Name}' changed to {v.String}"); };
            Hostname.Changed += (v, _) => PublishInfo();
        }

        private void RegisterCommands()
        {
            var c = Commands;
            c.RegisterCommand("help", "help [command] - describe a command or cvar", (ctx, a) =>
            {
                if (a.Length == 0) { ctx.Reply("Type 'cmdlist' for commands and 'cvarlist' for variables. Common: status, changelevel <map>, maps, kick <name>, banid, bot_add, exec <cfg>, say <text>, quit"); return; }
                var cmd = c.FindCommand(a[0]);
                if (cmd != null) { ctx.Reply($"{cmd.Name}: {cmd.Help}"); return; }
                var cv = c.FindCvar(a[0]);
                ctx.Reply(cv != null ? cv.Describe() : $"No such command '{a[0]}'");
            }, false);
            c.RegisterCommand("cmdlist", "cmdlist [filter] - list commands", (ctx, a) =>
            {
                foreach (var cmd in c.Commands.Where(x => a.Length == 0 || x.Name.Contains(a[0]))) ctx.Reply($"{cmd.Name,-26} {cmd.Help}");
            }, false);
            c.RegisterCommand("cvarlist", "cvarlist [filter] - list console variables", (ctx, a) =>
            {
                foreach (var cv in c.Cvars.Where(x => a.Length == 0 || x.Name.Contains(a[0])))
                    ctx.Reply($"{cv.Name,-28} {((cv.Flags & CvarFlags.Protected) != 0 ? "<protected>" : "\"" + cv.String + "\""),-16} {cv.Help}");
            });
            c.RegisterCommand("echo", "echo <text>", (ctx, a) => ctx.Reply(string.Join(" ", a)));
            c.RegisterCommand("tfvr_stats", "tfvr_stats - print every class and weapon stat currently in use", (ctx, a) => ctx.Reply(Defs.ToMarkdown()));
            c.RegisterCommand("exec", "exec <file> - run a cfg file from the cfg folder", (ctx, a) => { if (a.Length > 0) c.Exec(a[0], ctx); });

            c.RegisterCommand("status", "status - server and player list", (ctx, a) =>
            {
                ctx.Reply($"hostname: {Hostname.String}");
                ctx.Reply($"version : {Protocol.GameVersion}/{Protocol.Version} {(IsListenServer ? "listen" : "dedicated")}");
                ctx.Reply($"udp/ip  : 0.0.0.0:{Port}  (TCP+UDP)");
                ctx.Reply($"map     : {Map?.Name} ({GameModes.Title(Map?.Data.ModeKind ?? GameModeKind.Tdm)}) round {Rules.RoundNumber} {Rules.State}, red {Rules.RedRoundWins} - blue {Rules.BlueRoundWins}");
                ctx.Reply($"players : {Players.Count(p => !p.IsBot)} humans, {Players.Count(p => p.IsBot)} bots ({MaxPlayers} max)");
                ctx.Reply("# id name                     team  class      score ping  state    id/guid                  address");
                foreach (var p in Players.OrderBy(p => p.Id))
                {
                    var cls = Defs.Class(p.ClassIndex)?.Name ?? "-";
                    var state = !p.InGame ? "loading" : p.Alive ? "alive" : "dead";
                    ctx.Reply($"# {p.Id,2} {Trunc(p.DisplayName, 24),-24} {Teams.Name(p.Team),-5} {cls,-10} {p.Score,5} {(p.IsBot ? "BOT" : ((int)p.PingMs).ToString()),4}  {state,-8} {(p.IsBot ? "BOT" : p.Guid),-24} {(p.IsBot ? "" : p.Address)}");
                }
            });
            c.RegisterCommand("net_stats", "net_stats - bandwidth totals", (ctx, a) => ctx.Reply($"in {Net?.BytesIn / 1024f:0} KB, out {Net?.BytesOut / 1024f:0} KB, tick {TickCount}"));

            // ---- maps
            c.RegisterCommand("maps", "maps [filter] - list available maps", (ctx, a) =>
            {
                foreach (var m in Content.ListMaps().Where(m => a.Length == 0 || a[0] == "*" || m.Contains(a[0]))) ctx.Reply(m);
            }, false);
            Action<CommandContext, string[]> changelevel = (ctx, a) =>
            {
                if (a.Length == 0) { ctx.Reply("usage: changelevel <map>"); return; }
                var name = Shared.Maps.MapData.SanitizeName(a[0]);
                if (!Content.MapExists(name)) { ctx.Reply($"changelevel: map '{name}' not found. Try 'maps'."); return; }
                ChangeLevel(name, ctx.Player != null ? "admin " + ctx.Player.DisplayName : "console");
            };
            c.RegisterCommand("changelevel", "changelevel <map> - switch to another map", changelevel);
            c.RegisterCommand("map", "map <map> - switch to another map", changelevel);
            c.RegisterCommand("nextlevel", "nextlevel <map> - set the map that follows this one", (ctx, a) =>
            {
                if (a.Length == 0) { ctx.Reply($"next map: {NextMapName}"); return; }
                var name = Shared.Maps.MapData.SanitizeName(a[0]);
                if (!Content.MapExists(name)) { ctx.Reply($"map '{name}' not found"); return; }
                SetNextMap(name);
                ctx.Reply($"next map set to {name}");
            });
            c.RegisterCommand("nextmap", "nextmap - show the next map", (ctx, a) => ctx.Reply($"next map: {NextMapName}"), false);
            c.RegisterCommand("timeleft", "timeleft - time left on this map", (ctx, a) => ctx.Reply(TimeLeftText()), false);
            c.RegisterCommand("mapcycle_reload", "reload cfg/mapcycle.txt", (ctx, a) => { mapCycle = Content.ReadMapCycle(); ctx.Reply($"mapcycle: {string.Join(", ", mapCycle)}"); });
            c.RegisterCommand("mp_restartgame", "mp_restartgame [seconds] - restart scores and the round", (ctx, a) =>
            {
                var delay = a.Length > 0 && float.TryParse(a[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 1f;
                Broadcast(MessageKind.Center, $"Game restarting in {delay:0} seconds", Math.Max(1, delay));
                Rules.RedRoundWins = Rules.BlueRoundWins = 0;
                foreach (var p in Players) { p.Kills = p.Deaths = p.Assists = p.Captures = p.Defenses = 0; p.HealingDone = 0; p.InfoDirty = true; }
                Rules.State = RoundState.Pregame;
                Rules.StateEndsAt = Now + Math.Max(0.1f, delay);
                Rules.RoundNumber = 0;
                Rules.MapStartTime = Now;
            });

            // ---- chat
            c.RegisterCommand("say", "say <text> - chat message from the console", (ctx, a) => Say((ctx.Player != null ? "(ADMIN) " + ctx.Player.DisplayName + ": " : "") + string.Join(" ", a)));
            c.RegisterCommand("csay", "csay <text> - big centered message to everyone", (ctx, a) => Broadcast(MessageKind.Center, string.Join(" ", a), 5f));

            // ---- players
            c.RegisterCommand("kick", "kick <name|#id> [reason]", (ctx, a) =>
            {
                var p = a.Length > 0 ? FindPlayer(a[0]) : null;
                if (p == null) { ctx.Reply("kick: player not found (use #id from 'status')"); return; }
                Kick(p, a.Length > 1 ? string.Join(" ", a.Skip(1)) : "Kicked by admin");
                ctx.Reply($"kicked {p.DisplayName}");
            });
            c.RegisterCommand("kickid", "kickid <id> [reason]", (ctx, a) => c.Execute("kick #" + string.Join(" ", a), ctx));
            c.RegisterCommand("kickall", "kickall [reason] - kick every human player", (ctx, a) =>
            {
                foreach (var p in Players.Where(p => !p.IsBot && !(ctx.Player == p)).ToList()) Kick(p, a.Length > 0 ? string.Join(" ", a) : "Kicked by admin");
            });
            c.RegisterCommand("slay", "slay <name|#id> - kill a player", (ctx, a) =>
            {
                var p = a.Length > 0 ? FindPlayer(a[0]) : null;
                if (p != null && p.Alive) Kill(p, null, -1, Shared.Net.DamageFlags.Environment);
            });
            c.RegisterCommand("changeteam", "changeteam <name|#id> <red|blue|spec>", (ctx, a) =>
            {
                var p = a.Length > 1 ? FindPlayer(a[0]) : null;
                if (p == null) { ctx.Reply("usage: changeteam <name|#id> <red|blue|spec>"); return; }
                var team = Teams.Parse(a[1]);
                if (team == Team.Unassigned) team = Team.Spectator;
                ChangeTeam(p, team, true);
            });
            c.RegisterCommand("banid", "banid <minutes> <guid|#id|name> [kick] - ban by player id (0 = permanent)", (ctx, a) =>
            {
                if (a.Length < 2 || !float.TryParse(a[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var minutes)) { ctx.Reply("usage: banid <minutes> <guid|#id|name> [kick]"); return; }
                var p = FindPlayer(a[1]);
                var guid = p?.Guid ?? a[1].ToLowerInvariant();
                AddBan(guid, minutes, p?.DisplayName ?? "", false);
                if (p != null) Kick(p, minutes > 0 ? $"Banned for {minutes:0} minutes" : "Banned permanently");
                ctx.Reply($"banned {guid}{(minutes > 0 ? $" for {minutes:0} minutes" : " permanently")}");
            });
            c.RegisterCommand("addip", "addip <minutes> <ip> - ban an IP address (0 = permanent)", (ctx, a) =>
            {
                if (a.Length < 2 || !float.TryParse(a[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var minutes)) { ctx.Reply("usage: addip <minutes> <ip>"); return; }
                AddBan(a[1], minutes, "", true);
                foreach (var p in Players.Where(p => p.Address == a[1]).ToList()) Kick(p, "Banned");
                ctx.Reply($"banned ip {a[1]}");
            });
            c.RegisterCommand("removeid", "removeid <guid> - lift a player ban", (ctx, a) => ctx.Reply(a.Length > 0 && RemoveBan(a[0], false) ? "ban removed" : "no such ban"));
            c.RegisterCommand("removeip", "removeip <ip> - lift an IP ban", (ctx, a) => ctx.Reply(a.Length > 0 && RemoveBan(a[0], true) ? "ban removed" : "no such ban"));
            c.RegisterCommand("listid", "listid - list player bans", (ctx, a) => { foreach (var b in bans.Where(b => !b.IsIp)) ctx.Reply(b.Describe()); });
            c.RegisterCommand("listip", "listip - list IP bans", (ctx, a) => { foreach (var b in bans.Where(b => b.IsIp)) ctx.Reply(b.Describe()); });
            c.RegisterCommand("writeid", "writeid - save player bans to cfg/banned_user.cfg", (ctx, a) => { SaveBans(); ctx.Reply("bans saved"); });
            c.RegisterCommand("writeip", "writeip - save IP bans to cfg/banned_ip.cfg", (ctx, a) => { SaveBans(); ctx.Reply("bans saved"); });
            c.RegisterCommand("admin_add", "admin_add <name|#id|guid> - make a player an in-game admin (saved to admins.cfg)", (ctx, a) =>
            {
                if (a.Length == 0) return;
                var p = FindPlayer(a[0]);
                var guid = p?.Guid ?? a[0].ToLowerInvariant();
                adminGuids.Add(guid);
                if (p != null) { p.IsAdmin = true; p.InfoDirty = true; SendMessage(p, MessageKind.Center, "You are now a server admin", 3f); }
                SaveAdmins();
                ctx.Reply($"admin added: {guid}");
            });
            c.RegisterCommand("admin_remove", "admin_remove <name|#id|guid>", (ctx, a) =>
            {
                if (a.Length == 0) return;
                var p = FindPlayer(a[0]);
                var guid = p?.Guid ?? a[0].ToLowerInvariant();
                adminGuids.Remove(guid);
                if (p != null) { p.IsAdmin = false; p.Cheats = Cheats.None; p.InfoDirty = true; }
                SaveAdmins();
                ctx.Reply($"admin removed: {guid}");
            });

            // ---- bots
            c.RegisterCommand("bot_add", "bot_add [count] [red|blue] [class] - add bots", (ctx, a) =>
            {
                var count = a.Length > 0 && int.TryParse(a[0], out var n) ? MathUtil.Clamp(n, 1, Protocol.MaxPlayers) : 1;
                var team = a.Length > 1 ? Teams.Parse(a[1]) : Team.Unassigned;
                var cls = a.Length > 2 ? Defs.ClassIndexOf(a[2]) : -1;
                var added = 0;
                for (var i = 0; i < count; i++) if (AddBot(team, cls) != null) added++;
                ctx.Reply($"added {added} bot(s)");
            });
            c.RegisterCommand("bot_kick", "bot_kick [name|all] - remove bots", (ctx, a) =>
            {
                var targets = a.Length == 0 || a[0] == "all" ? Players.Where(p => p.IsBot).ToList() : Players.Where(p => p.IsBot && p.DisplayName.IndexOf(a[0], StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                foreach (var b in targets) RemovePlayer(b, "Kicked by admin");
                ctx.Reply($"removed {targets.Count} bot(s)");
            });

            c.RegisterCommand("quit", "quit - shut the server down", (ctx, a) =>
            {
                if (IsListenServer && ctx.Source == CommandSource.Player) { ctx.Reply("Use the in-game menu to stop a listen server."); return; }
                RequestShutdown();
            });
            c.RegisterCommand("exit", "exit - shut the server down", (ctx, a) => c.Execute("quit", ctx));

            // Player chat commands (anyone can use these, prefixed with ! or /).
            RegisterChatCommand("help", (p, a) => SendMessage(p, MessageKind.Console, "Chat commands: !timeleft !nextmap !motd !maps" + (p.IsAdmin ? " | admin: !changelevel <map> !kick <name> !slay <name> !bot_add [n] !mp_restartgame" : "")));
            RegisterChatCommand("timeleft", (p, a) => Say(TimeLeftText()));
            RegisterChatCommand("nextmap", (p, a) => Say($"Next map: {NextMapName}"));
            RegisterChatCommand("motd", (p, a) => SendMessage(p, MessageKind.Console, Motd));
            RegisterChatCommand("maps", (p, a) => SendMessage(p, MessageKind.Console, "Maps: " + string.Join(", ", Content.ListMaps())));
        }

        private static string Trunc(string s, int n) => s.Length <= n ? s : s.Substring(0, n - 1) + "~";

        private string TimeLeftText()
        {
            var left = Rules.MapTimeLeft;
            if (left < 0) return "No time limit on this map.";
            var t = TimeSpan.FromSeconds(left);
            return $"Time left on map: {(int)t.TotalMinutes}:{t.Seconds:00}";
        }

        // ------------------------------------------------------------------ bans & admins

        private sealed class BanEntry
        {
            public string Key;
            public bool IsIp;
            public DateTime? Until;
            public string Note = "";
            public string Describe() => $"{Key,-40} {(Until.HasValue ? "until " + Until.Value.ToLocalTime().ToString("g", CultureInfo.InvariantCulture) : "permanent")} {Note}";
        }

        private readonly List<BanEntry> bans = new List<BanEntry>();
        private readonly HashSet<string> adminGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public bool IsAdminGuid(string guid) => adminGuids.Contains(guid);

        private void LoadAdminsAndBans()
        {
            adminGuids.Clear();
            foreach (var line in Content.ReadLines("admins.cfg"))
            {
                var tokens = CommandSystem.Tokenize(StripComment(line));
                if (tokens.Count > 0) adminGuids.Add(tokens[0].ToLowerInvariant());
            }
            bans.Clear();
            foreach (var (file, ip) in new[] { ("banned_user.cfg", false), ("banned_ip.cfg", true) })
            {
                foreach (var line in Content.ReadLines(file))
                {
                    // Source format: "banid 0 <guid>" / "addip 0 <ip>", optionally followed by a unix expiry we add.
                    var t = CommandSystem.Tokenize(StripComment(line));
                    if (t.Count < 3) continue;
                    DateTime? until = null;
                    if (t.Count >= 4 && long.TryParse(t[3], out var unix) && unix > 0) until = DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;
                    if (until.HasValue && until.Value < DateTime.UtcNow) continue;
                    bans.Add(new BanEntry { Key = t[2].ToLowerInvariant(), IsIp = ip, Until = until, Note = t.Count >= 5 ? t[4] : "" });
                }
            }
            if (adminGuids.Count > 0) ServerLog.Info($"Loaded {adminGuids.Count} admin(s), {bans.Count} ban(s)");
        }

        private static string StripComment(string line)
        {
            var i = line.IndexOf("//", StringComparison.Ordinal);
            return (i >= 0 ? line.Substring(0, i) : line).Trim();
        }

        private string IsBanned(string guid, string ip)
        {
            bans.RemoveAll(b => b.Until.HasValue && b.Until.Value < DateTime.UtcNow);
            var ban = bans.FirstOrDefault(b => (!b.IsIp && b.Key == guid) || (b.IsIp && b.Key == ip));
            if (ban == null) return null;
            return ban.Until.HasValue ? $"You are banned from this server until {ban.Until.Value.ToLocalTime():g}" : "You are permanently banned from this server";
        }

        public void AddBan(string key, float minutes, string note, bool ip)
        {
            key = key.ToLowerInvariant();
            bans.RemoveAll(b => b.Key == key && b.IsIp == ip);
            bans.Add(new BanEntry { Key = key, IsIp = ip, Until = minutes > 0 ? DateTime.UtcNow.AddMinutes(minutes) : (DateTime?)null, Note = note ?? "" });
            SaveBans();
        }

        private bool RemoveBan(string key, bool ip)
        {
            var removed = bans.RemoveAll(b => b.Key == key.ToLowerInvariant() && b.IsIp == ip) > 0;
            if (removed) SaveBans();
            return removed;
        }

        private void SaveBans()
        {
            string Line(BanEntry b) => $"{(b.IsIp ? "addip" : "banid")} 0 {b.Key} {(b.Until.HasValue ? new DateTimeOffset(b.Until.Value).ToUnixTimeSeconds() : 0)} \"{b.Note}\"";
            ServerContent.TryWrite(Path.Combine(Content.CfgDir, "banned_user.cfg"), string.Join("\n", bans.Where(b => !b.IsIp).Select(Line)) + "\n");
            ServerContent.TryWrite(Path.Combine(Content.CfgDir, "banned_ip.cfg"), string.Join("\n", bans.Where(b => b.IsIp).Select(Line)) + "\n");
        }

        private void SaveAdmins()
        {
            var sb = new StringBuilder("// In-game admins, one per line: \"<player id>\" \"note\"\n");
            foreach (var g in adminGuids) sb.Append('"').Append(g).Append("\"\n");
            ServerContent.TryWrite(Path.Combine(Content.CfgDir, "admins.cfg"), sb.ToString());
        }

        // ------------------------------------------------------------------ team balance

        private void AutoBalance()
        {
            if (!MpAutoTeamBalance.Bool || MpUnbalanceLimit.Int <= 0) return;
            if (Rules.State != RoundState.Running && !Rules.InFreePlay) return;
            var red = PlayersOnTeam(Team.Red).ToList();
            var blue = PlayersOnTeam(Team.Blue).ToList();
            var diff = red.Count - blue.Count;
            if (Math.Abs(diff) <= MpUnbalanceLimit.Int) return;
            var big = diff > 0 ? red : blue;
            // Prefer bots, then dead players, then the most recently connected.
            var pick = big.Where(p => !p.HasFlag).OrderByDescending(p => p.IsBot).ThenBy(p => p.Alive).ThenByDescending(p => p.ConnectedAt).FirstOrDefault();
            if (pick == null) return;
            ChangeTeam(pick, Teams.Enemy(pick.Team), true);
            Say($"Teams have been auto-balanced: {pick.DisplayName} moved to {Teams.Name(pick.Team)}");
        }
    }
}
