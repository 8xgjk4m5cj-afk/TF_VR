using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TFVR.Server.Net;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Maps;
using TFVR.Shared.Net;

namespace TFVR.Server
{
    public sealed partial class GameServer
    {
        private void ProcessNetEvents()
        {
            if (Net == null) return;
            var budget = 4096;
            while (budget-- > 0 && Net.Events.TryDequeue(out var ev))
            {
                try
                {
                    switch (ev.Kind)
                    {
                        case NetEventKind.ClientConnected: pendingConnections[ev.Conn] = Now; break;
                        case NetEventKind.ClientMessage: HandleMessage(ev.Conn, (C2S)ev.Type, ev.Payload); break;
                        case NetEventKind.ClientDisconnected: HandleDisconnect(ev.Conn, ev.Text); break;
                        case NetEventKind.UdpBind: HandleUdpBind(ev); break;
                        case NetEventKind.UdpState: HandleUdpState(ev); break;
                        case NetEventKind.RconAuth: HandleRconAuth(ev); break;
                        case NetEventKind.RconCommand: HandleRconCommand(ev); break;
                    }
                }
                catch (NetFormatException e)
                {
                    ServerLog.Warn($"Malformed message from {ev.Conn?.Address}: {e.Message}");
                    ev.Conn?.Close("Protocol error");
                }
            }
        }

        private ServerPlayer PlayerFor(ClientConnection conn) =>
            conn != null && conn.PlayerId > 0 && slots[conn.PlayerId] != null && slots[conn.PlayerId].Conn == conn ? slots[conn.PlayerId] : null;

        private void HandleMessage(ClientConnection conn, C2S type, byte[] payload)
        {
            var r = new NetReader(payload);
            if (type == C2S.Hello) { HandleHello(conn, HelloMsg.Read(r)); return; }
            var p = PlayerFor(conn);
            if (p == null) { conn.Close("Protocol error (no hello)"); return; }
            p.LastHeard = Now;
            switch (type)
            {
                case C2S.RequestMap: HandleRequestMap(p, r.ReadString(), r.ReadString()); break;
                case C2S.MapReady: HandleMapReady(p, r.ReadString(), r.ReadString()); break;
                case C2S.JoinTeam: HandleJoinTeam(p, r.ReadByte()); break;
                case C2S.JoinClass: HandleJoinClass(p, r.ReadByte(), new[] { r.ReadByte(), r.ReadByte(), r.ReadByte() }); break;
                case C2S.Chat: HandleChat(p, r.ReadString(512), r.ReadBool()); break;
                case C2S.Fire: if (p.InGame) HandleFire(p, FireMsg.Read(r)); break;
                case C2S.Melee: if (p.InGame) HandleMelee(p, MeleeMsg.Read(r)); break;
                case C2S.Reload: if (p.InGame) StartReload(p, r.ReadByte()); break;
                case C2S.Ping:
                {
                    var ping = PingMsg.Read(r);
                    if (ping.LastRttMs > 0) p.PingMs = p.PingMs <= 0 ? ping.LastRttMs : p.PingMs * 0.7f + ping.LastRttMs * 0.3f;
                    var w = Protocol.BeginFrame((byte)S2C.Pong);
                    new PongMsg { ClientTime = ping.ClientTime, ServerTime = Now }.Write(w);
                    p.Send(Protocol.EndFrame(w));
                    break;
                }
                case C2S.AdminCommand: HandleAdminCommand(p, r.ReadString(1024)); break;
                case C2S.State: if (p.InGame) ApplyState(p, ClientStateMsg.Read(r)); break;
                case C2S.Disconnect: conn.Close("Disconnect by user"); break;
                case C2S.ReloadInsert: if (p.InGame) HandleReloadInsert(p, r.ReadByte()); break;
                case C2S.Suicide: HandleSuicide(p); break;
                default: ServerLog.Debug($"Unknown message {type} from {p.DisplayName}"); break;
            }
        }

        // ------------------------------------------------------------------ handshake

        private void Reject(ClientConnection conn, string reason)
        {
            var w = Protocol.BeginFrame((byte)S2C.Reject);
            w.WriteString(reason);
            conn.Send(Protocol.EndFrame(w));
            conn.Close(reason);
            ServerLog.Info($"Rejected {conn.Address}: {reason}");
        }

        private void HandleHello(ClientConnection conn, HelloMsg hello)
        {
            pendingConnections.Remove(conn);
            if (PlayerFor(conn) != null) return;
            if (hello.ProtocolVersion != Protocol.Version || conn.ProtocolVersion != Protocol.Version)
            {
                Reject(conn, $"Version mismatch: server runs protocol {Protocol.Version} (game {Protocol.GameVersion}). Please update.");
                return;
            }
            if (!string.IsNullOrEmpty(SvPassword.String) && hello.Password != SvPassword.String && !(IsListenServer && conn.RemoteAddress.Equals(System.Net.IPAddress.Loopback)))
            {
                Reject(conn, "Bad password");
                return;
            }
            var guid = SanitizeGuid(hello.PlayerGuid);
            var ban = IsBanned(guid, conn.Address);
            if (ban != null) { Reject(conn, ban); return; }
            if (Humans.Any(h => h.Guid == guid && h.Conn != null && !h.Conn.IsClosed))
            {
                // Same player reconnecting (e.g. crashed): drop the stale session first.
                foreach (var old in Humans.Where(h => h.Guid == guid).ToList()) KickInternal(old, "Reconnected from another session", true);
            }
            if (Players.Count >= MaxPlayers)
            {
                var bot = Players.LastOrDefault(b => b.IsBot);
                if (bot == null) { Reject(conn, "Server is full"); return; }
                RemovePlayer(bot, "Making room for a player");
            }
            var id = FreeSlot();
            if (id == 0) { Reject(conn, "Server is full"); return; }

            var p = new ServerPlayer
            {
                Id = (byte)id, Conn = conn, Name = UniqueName(SanitizeName(hello.Name)), Guid = guid, Platform = hello.Platform,
                Address = conn.Address, ConnectedAt = Now, LastHeard = Now, IdleSince = Now,
            };
            p.IsHost = IsListenServer && System.Net.IPAddress.IsLoopback(conn.RemoteAddress);
            p.IsAdmin = IsAdminGuid(guid) || p.IsHost;
            conn.PlayerId = p.Id;
            conn.UdpSecret = (uint)random.Next(1, int.MaxValue) ^ (uint)(random.Next() << 1);
            slots[id] = p;
            Players.Add(p);

            var welcome = new WelcomeMsg
            {
                ClientId = p.Id, UdpSecret = conn.UdpSecret, ServerName = Hostname.String, Motd = Motd, MapName = Map.Name, MapHash = Map.Hash,
                MapSize = Map.Bytes.Length, Mode = Map.Data.ModeKind, MaxPlayers = (byte)MaxPlayers, TickRate = (byte)TickRate,
                SnapshotRate = (byte)SnapshotRate, GameDefsJson = DefsJson, IsAdmin = p.IsAdmin, ServerTime = Now, IsListenServer = IsListenServer,
            };
            foreach (var cv in Commands.Cvars.Where(c => (c.Flags & CvarFlags.Replicated) != 0)) welcome.Cvars[cv.Name] = cv.String;
            var w = Protocol.BeginFrame((byte)S2C.Welcome, 4096);
            welcome.Write(w);
            p.Send(Protocol.EndFrame(w));

            // Full roster to the newcomer, the newcomer to everyone else.
            SendPlayerInfo(p, Players);
            p.InfoDirty = true;
            SendMapList(p);
            ServerLog.Info($"\"{p.DisplayName}<{p.Id}><{p.Guid}><{p.Platform}>\" connected, address \"{conn.Address}\"");
            Say($"{p.DisplayName} has joined the game");
            if (CheatsAllowed) SendMessage(p, MessageKind.Console, "Cheats are on (sv_cheats 1).");
            Events.RaisePlayerConnected(p);
        }

        private int FreeSlot()
        {
            for (var i = 1; i <= MaxPlayers; i++) if (slots[i] == null) return i;
            return 0;
        }

        private static string SanitizeGuid(string g)
        {
            var sb = new StringBuilder();
            foreach (var c in g ?? "") if (char.IsLetterOrDigit(c) || c == '-') sb.Append(char.ToLowerInvariant(c));
            if (sb.Length < 8) return "anon-" + Guid.NewGuid().ToString("N").Substring(0, 12);
            return sb.Length > 40 ? sb.ToString(0, 40) : sb.ToString();
        }

        private static string SanitizeName(string name)
        {
            var sb = new StringBuilder();
            foreach (var c in (name ?? "").Trim())
            {
                if (char.IsControl(c) || c == '"' || c == '\\' || c == ';') continue;
                sb.Append(c);
                if (sb.Length >= 32) break;
            }
            var s = sb.ToString().Trim();
            return s.Length == 0 ? "unnamed" : s;
        }

        private string UniqueName(string name, ServerPlayer except = null)
        {
            var candidate = name;
            for (var n = 1; Players.Any(p => p != except && string.Equals(p.DisplayName, candidate, StringComparison.OrdinalIgnoreCase)); n++)
                candidate = $"({n}){name}";
            return candidate;
        }

        private void HandleRequestMap(ServerPlayer p, string name, string hash)
        {
            if (Map == null || !string.Equals(name, Map.Name, StringComparison.OrdinalIgnoreCase)) return;
            if (!SvAllowDownload.Bool) { KickInternal(p, $"You are missing map {Map.Name} and this server does not allow downloads", true); return; }
            var bytes = Map.Bytes;
            for (var offset = 0; offset < bytes.Length; offset += Protocol.MapChunkSize)
            {
                var len = Math.Min(Protocol.MapChunkSize, bytes.Length - offset);
                var chunk = new byte[len];
                Buffer.BlockCopy(bytes, offset, chunk, 0, len);
                var w = Protocol.BeginFrame((byte)S2C.MapChunk, len + 128);
                new MapChunkMsg { MapName = Map.Name, Hash = Map.Hash, TotalSize = bytes.Length, Offset = offset, Data = chunk }.Write(w);
                p.Send(Protocol.EndFrame(w));
            }
            ServerLog.Info($"Sending map {Map.Name} ({bytes.Length / 1024f:0.#} KB) to {p.DisplayName}");
        }

        private void HandleMapReady(ServerPlayer p, string name, string hash)
        {
            if (Map == null || !string.Equals(name, Map.Name, StringComparison.OrdinalIgnoreCase)) return;
            if (hash != Map.Hash)
            {
                KickInternal(p, $"Your copy of {Map.Name} differs from the server's", true);
                return;
            }
            var wasInGame = p.InGame;
            p.InGame = true;
            p.LoadedMapHash = hash;
            p.LastStateTime = Now;
            if (p.Conn != null && p.Conn.UdpEndPoint == null && p.NoUdpSince < 0) p.NoUdpSince = Now;
            if (!wasInGame && Teams.IsPlaying(p.Team) && p.ClassIndex >= 0) p.RespawnAt = Now;
            p.InfoDirty = true;
            SendDroppedItemsTo(p);
            ServerLog.Debug($"{p.DisplayName} entered the game on {Map.Name}");
        }

        private void SendMapList(ServerPlayer p)
        {
            var w = Protocol.BeginFrame((byte)S2C.MapList, 1024);
            new MapListMsg { Maps = Content.ListMaps(), CurrentMap = Map?.Name ?? "", NextMap = NextMapName }.Write(w);
            p.Send(Protocol.EndFrame(w));
        }

        // ------------------------------------------------------------------ teams & classes

        private void HandleJoinTeam(ServerPlayer p, byte requested)
        {
            var team = requested == 4 ? AutoTeam(p) : (Team)Math.Min((int)requested, 3);
            if (team == Team.Unassigned) team = AutoTeam(p);
            if (team == p.Team) return;
            if (Teams.IsPlaying(team) && MpUnbalanceLimit.Int > 0)
            {
                var mine = PlayersOnTeam(team).Count(o => o != p);
                var other = PlayersOnTeam(Teams.Enemy(team)).Count(o => o != p);
                if (mine + 1 - other > MpUnbalanceLimit.Int)
                {
                    SendMessage(p, MessageKind.Center, $"{Teams.Name(team)} has too many players. Joining {Teams.Name(Teams.Enemy(team))}.", 3f);
                    team = Teams.Enemy(team);
                    if (team == p.Team) return;
                }
            }
            ChangeTeam(p, team, false);
        }

        public Team AutoTeam(ServerPlayer p)
        {
            var red = PlayersOnTeam(Team.Red).Count(o => o != p);
            var blue = PlayersOnTeam(Team.Blue).Count(o => o != p);
            if (red != blue) return red < blue ? Team.Red : Team.Blue;
            return random.Next(2) == 0 ? Team.Red : Team.Blue;
        }

        public void ChangeTeam(ServerPlayer p, Team team, bool forced)
        {
            if (p.Alive) KillSilently(p);
            var old = p.Team;
            p.Team = team;
            p.RespawnAt = Teams.IsPlaying(team) && p.ClassIndex >= 0 ? (Rules.InFreePlay || old == Team.Unassigned || old == Team.Spectator ? Now : Rules.RespawnTimeFor(p, Now)) : -1;
            p.InfoDirty = true;
            ServerLog.Game($"\"{p.DisplayName}<{p.Id}>\" joined team \"{Teams.Name(team)}\"{(forced ? " (autobalanced)" : "")}");
            if (forced) SendMessage(p, MessageKind.Center, $"You have been moved to {Teams.Name(team)} to balance the teams.", 4f);
            Events.RaisePlayerChangedTeam(p, team);
        }

        /// <summary>Class pick plus the weapon wanted in each slot (Protocol.StockWeapon = stock). The loadout is checked
        /// against the class's options at spawn. Same class with a new loadout: instant in the spawn room / warm-up,
        /// otherwise it applies at the next respawn.</summary>
        private void HandleJoinClass(ServerPlayer p, byte classId, byte[] loadout)
        {
            if (classId >= Defs.Classes.Count) return;
            var first = p.ClassIndex < 0;
            var loadoutChanged = false;
            for (var slot = 0; slot < 3; slot++)
            {
                var want = loadout[slot] == Protocol.StockWeapon ? -1 : loadout[slot];
                if (p.Loadout[slot] != want) loadoutChanged = true;
                p.Loadout[slot] = want;
            }
            p.DesiredClass = classId;
            p.InfoDirty = true;
            if (first || !p.Alive)
            {
                p.ClassIndex = classId;
                if (first && Teams.IsPlaying(p.Team)) p.RespawnAt = Now;
                return;
            }
            if (p.ClassIndex == classId && !loadoutChanged) return;
            // In your own spawn room (or during warm-up/setup) a class or loadout change is instant.
            if (Rules.InFreePlay || Rules.State == RoundState.Setup || InOwnSpawnRoom(p))
            {
                KillSilently(p);
                p.ClassIndex = classId;
                Spawn(p);
            }
            else if (p.ClassIndex == classId) SendMessage(p, MessageKind.Center, "New loadout when you respawn", 3f);
            else SendMessage(p, MessageKind.Center, $"You will respawn as {Defs.Class(classId).Name}", 3f);
        }

        // ------------------------------------------------------------------ chat & admin

        private void HandleChat(ServerPlayer p, string text, bool teamOnly)
        {
            text = (text ?? "").Replace("\n", " ").Replace("\r", " ").Trim();
            if (text.Length == 0) return;
            if (text.Length > 200) text = text.Substring(0, 200);
            p.ChatAllowance = Math.Min(4f, p.ChatAllowance + (Now - p.LastChatAt) * 0.5f);
            p.LastChatAt = Now;
            p.IdleSince = Now;
            if (p.ChatAllowance < 1f) { SendMessage(p, MessageKind.Hint, "You are sending messages too fast.", 2f); return; }
            p.ChatAllowance -= 1f;

            if (text[0] == '!' || text[0] == '/')
            {
                var silent = text[0] == '/';
                HandleChatCommand(p, text.Substring(1));
                if (silent) return;
            }
            var ev = new ChatEvent { Player = p, Text = text, TeamOnly = teamOnly };
            Events.RaiseChat(ev);
            if (ev.Block) return;
            var w = Protocol.BeginFrame((byte)S2C.Chat);
            new ChatMsg { FromId = p.Id, Team = p.Team, TeamOnly = teamOnly, Text = ev.Text }.Write(w);
            BroadcastFrame(Protocol.EndFrame(w), o => !teamOnly || o.Team == p.Team);
            ServerLog.Chat($"\"{p.DisplayName}<{p.Id}><{Teams.Name(p.Team)}>\" {(teamOnly ? "say_team" : "say")} \"{text}\"");
        }

        private readonly Dictionary<string, Action<ServerPlayer, string[]>> chatCommands = new Dictionary<string, Action<ServerPlayer, string[]>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Registers a chat command (!name). Plugins use this for player-facing commands.</summary>
        public void RegisterChatCommand(string name, Action<ServerPlayer, string[]> handler) => chatCommands[name] = handler;

        private void HandleChatCommand(ServerPlayer p, string line)
        {
            var args = CommandSystem.Tokenize(line);
            if (args.Count == 0) return;
            var name = args[0];
            var rest = args.Skip(1).ToArray();
            if (chatCommands.TryGetValue(name, out var handler))
            {
                try { handler(p, rest); }
                catch (Exception e) { ServerLog.Error($"Chat command {name} failed: {e.Message}"); }
                return;
            }
            // Admins can run any console command from chat: !changelevel koth_ridgeline, !kick name, !bot_add 4
            if (p.IsAdmin && (Commands.FindCommand(name) != null || Commands.FindCvar(name) != null))
            {
                RunAdminCommand(p, line);
                return;
            }
        }

        private void HandleAdminCommand(ServerPlayer p, string line)
        {
            if (!p.IsAdmin) { SendConsoleOutput(p, "You are not an admin on this server."); return; }
            RunAdminCommand(p, line);
        }

        private void RunAdminCommand(ServerPlayer p, string line)
        {
            var output = new StringBuilder();
            var ctx = new CommandContext { Source = CommandSource.Player, Player = p, Reply = s => output.AppendLine(s) };
            ServerLog.Info($"Admin \"{p.DisplayName}<{p.Id}><{p.Guid}>\" ran: {line}");
            Commands.Execute(line, ctx);
            SendConsoleOutput(p, output.Length > 0 ? output.ToString().TrimEnd() : "ok");
        }

        public void SendConsoleOutput(ServerPlayer p, string text)
        {
            var w = Protocol.BeginFrame((byte)S2C.ConsoleOutput, text.Length + 16);
            w.WriteString(text, 60000);
            p.Send(Protocol.EndFrame(w));
        }

        // ------------------------------------------------------------------ UDP

        private ServerPlayer ValidUdpPlayer(NetEvent ev)
        {
            var p = PlayerById(ev.ClientId);
            if (p?.Conn == null || p.Conn.UdpSecret != ev.Secret) return null;
            // The client's address must match its TCP connection (prevents hijacking with a leaked secret).
            if (!ev.EndPoint.Address.Equals(p.Conn.RemoteAddress) && !(System.Net.IPAddress.IsLoopback(ev.EndPoint.Address) && System.Net.IPAddress.IsLoopback(p.Conn.RemoteAddress)))
                return null;
            return p;
        }

        private void HandleUdpBind(NetEvent ev)
        {
            var p = ValidUdpPlayer(ev);
            if (p == null) return;
            var first = p.Conn.UdpEndPoint == null || p.Conn.UseTcpForSnapshots;
            p.Conn.UdpEndPoint = ev.EndPoint;
            p.Conn.UseTcpForSnapshots = false;
            p.NoUdpSince = -1;
            if (first)
            {
                var w = Protocol.BeginFrame((byte)S2C.Transport);
                w.WriteByte(0); // 0 = UDP active
                p.Send(Protocol.EndFrame(w));
            }
        }

        private void HandleUdpState(NetEvent ev)
        {
            var p = ValidUdpPlayer(ev);
            if (p == null) return;
            if (p.Conn.UdpEndPoint == null || !p.Conn.UdpEndPoint.Equals(ev.EndPoint)) p.Conn.UdpEndPoint = ev.EndPoint; // NAT rebinding
            p.LastHeard = Now;
            if (p.InGame) ApplyState(p, ev.State);
        }

        // ------------------------------------------------------------------ client state (movement)

        private void ApplyState(ServerPlayer p, ClientStateMsg s)
        {
            if (s.Sequence <= p.LastStateSeq && p.LastStateSeq - s.Sequence < 1_000_000) return;
            p.LastStateSeq = s.Sequence;
            p.RenderTime = MathUtil.Clamp(s.RenderTime, Now - 1f, Now);
            if (s.Buttons != p.Buttons) p.IdleSince = Now;
            p.Buttons = s.Buttons;
            var slot = (byte)Math.Min((int)s.ActiveSlot, 2);
            if (slot != p.ActiveSlot)
            {
                var old = p.Active;
                if (old != null) { old.SpinUp = 0; old.ReloadEnd = 0; }
                p.ActiveSlot = slot;
                p.HealTarget = null;
                var now = p.Active;
                if (now != null) now.NextFire = Math.Max(now.NextFire, Now + 0.2f); // weapon switch delay; the game waits 0.25 s (LocalWeapons.SwitchDelay), and we hear of the switch a little late
            }
            if (!p.Alive || s.TeleportId != p.TeleportId) return;

            var pose = s.Pose;
            if (!pose.IsFinite) return;
            pose.HeadPos = Vec3.ClampLength(pose.HeadPos, 2.6f);
            pose.LeftPos = Vec3.ClampLength(pose.LeftPos, 2.6f);
            pose.RightPos = Vec3.ClampLength(pose.RightPos, 2.6f);
            pose.AimPos = Vec3.ClampLength(pose.AimPos, 2.6f);
            pose.HeadRot = pose.HeadRot.Normalized;
            pose.AimRot = pose.AimRot.Normalized;

            var world = Map.World;
            var outOfBounds = pose.Position.x < world.Min.x - 100 || pose.Position.x > world.Max.x + 100 ||
                              pose.Position.z < world.Min.z - 100 || pose.Position.z > world.Max.z + 100 || pose.Position.y > world.Max.y + 100;
            var cls = Defs.Class(p.ClassIndex);
            var dt = Math.Max(0.1f, Now - p.LastAcceptedPoseAt);
            var moved = (pose.Position - p.LastValidPosition).HorizontalLength;
            // Weapons that speed you up while held (melee) raise the limit; take the fastest in the loadout so a
            // weapon switch mid-sprint isn't flagged.
            var weaponScale = 1f;
            foreach (var ws in p.Weapons) if (ws.Def != null) weaponScale = Math.Max(weaponScale, ws.Def.ActiveMoveScale);
            var baseSpeed = (cls?.Speed ?? 4f) * weaponScale;
            if (Now < p.MatchedSpeedUntil) baseSpeed = Math.Max(baseSpeed, p.MatchedSpeed);
            if (Has(p, Cheats.Fly)) baseSpeed = Math.Max(baseSpeed, GameConstants.CheatFlySpeed * weaponScale);
            var allowed = (baseSpeed * GameConstants.SpeedTolerance + 1.5f) * dt + 0.75f;
            if (Now < p.ImpulseAllowanceUntil) allowed += Math.Max(30f, p.ImpulseSpeedAllowance) * dt;
            var inSolid = world.PointInSolid(pose.Position + new Vec3(0, 1.0f, 0), 0.05f, TraceMask.Movement, p.Team);

            if (outOfBounds || moved > allowed || inSolid)
            {
                if (++p.SpeedViolations >= 3)
                {
                    p.SpeedViolations = 0;
                    ForceSetPosition(p, p.LastValidPosition, Vec3.Zero);
                    // In the log for "I suddenly couldn't move" reports: the 1st, 2nd, 4th, 8th ... time, so it can't flood.
                    var n = ++p.Corrections;
                    if ((n & (n - 1)) == 0) ServerLog.Info($"Put {p.DisplayName} back (time {n}): moved {moved:0.00} m, allowed {allowed:0.00} m{(inSolid ? ", inside a wall" : "")}{(outOfBounds ? ", outside the map" : "")}");
                }
                return;
            }
            p.SpeedViolations = Math.Max(0, p.SpeedViolations - 1);
            p.Pose = pose;
            p.LastValidPosition = pose.Position;
            p.LastAcceptedPoseAt = Now;
            p.LastStateTime = Now;
        }

        public void ForceSetPosition(ServerPlayer p, Vec3 position, Vec3 velocity)
        {
            p.TeleportId++;
            p.Pose.Position = position;
            p.LastValidPosition = position;
            p.LastAcceptedPoseAt = Now;
            if (p.Bot != null) p.Bot.Velocity = velocity;
            var w = Protocol.BeginFrame((byte)S2C.SetPosition);
            new SetPositionMsg { Position = position, Velocity = velocity, TeleportId = p.TeleportId }.Write(w);
            p.Send(Protocol.EndFrame(w));
        }

        // ------------------------------------------------------------------ disconnects & timeouts

        private void HandleDisconnect(ClientConnection conn, string reason)
        {
            pendingConnections.Remove(conn);
            var p = PlayerFor(conn);
            if (p != null) RemovePlayer(p, reason);
        }

        public void RemovePlayer(ServerPlayer p, string reason)
        {
            if (!Players.Contains(p)) return;
            if (p.Alive) KillSilently(p);
            Rules.Mode?.OnPlayerRemoved(p);
            foreach (var o in Players) if (o.HealTarget == p) o.HealTarget = null;
            Players.Remove(p);
            if (slots[p.Id] == p) slots[p.Id] = null;
            var w = Protocol.BeginFrame((byte)S2C.PlayerLeft);
            w.WriteByte(p.Id);
            w.WriteString(reason ?? "");
            BroadcastFrame(Protocol.EndFrame(w));
            if (!p.IsBot)
            {
                ServerLog.Info($"\"{p.DisplayName}<{p.Id}><{p.Guid}>\" disconnected (reason \"{reason}\")");
                Say($"{p.DisplayName} left the game ({reason})");
            }
            Events.RaisePlayerDisconnected(p, reason);
        }

        public void Kick(ServerPlayer p, string reason) => KickInternal(p, reason, true);

        private void KickInternal(ServerPlayer p, string reason, bool announce)
        {
            if (p.IsBot) { RemovePlayer(p, reason); return; }
            if (p.Conn != null)
            {
                var w = Protocol.BeginFrame((byte)S2C.Kicked);
                w.WriteString(reason ?? "Kicked");
                p.Conn.Send(Protocol.EndFrame(w));
                p.Conn.Close("Kicked: " + reason);
            }
            if (announce) ServerLog.Info($"Kicked {p.DisplayName}: {reason}");
            RemovePlayer(p, "Kicked: " + reason);
        }

        private void CheckTimeouts()
        {
            var timeout = Math.Max(5f, SvTimeout.Float);
            foreach (var p in Players.Where(p => !p.IsBot && Now - p.LastHeard > timeout).ToList())
                KickInternal(p, "Timed out", true);
            foreach (var kv in pendingConnections.Where(kv => Now - kv.Value > 10f).ToList())
            {
                kv.Key.Close("Handshake timeout");
                pendingConnections.Remove(kv.Key);
            }
            // No UDP after 4 seconds in game: fall back to TCP snapshots (strict firewalls, some VPNs).
            foreach (var p in Players.Where(p => p.Conn != null && p.InGame && p.Conn.UdpEndPoint == null && !p.Conn.UseTcpForSnapshots && p.NoUdpSince >= 0 && Now - p.NoUdpSince > 4f))
            {
                p.Conn.UseTcpForSnapshots = true;
                var w = Protocol.BeginFrame((byte)S2C.Transport);
                w.WriteByte(1); // 1 = TCP fallback
                p.Send(Protocol.EndFrame(w));
                ServerLog.Info($"{p.DisplayName}: no UDP from client, using TCP fallback for snapshots");
            }
            var idle = MpIdleKick.Float;
            if (idle > 0)
                foreach (var p in Players.Where(p => !p.IsBot && !p.IsAdmin && p.InGame && Now - p.IdleSince > idle * 60f).ToList())
                    KickInternal(p, "Idle for too long", true);
        }

        // ------------------------------------------------------------------ player info

        private void SendPlayerInfo(ServerPlayer to, IEnumerable<ServerPlayer> about)
        {
            var list = about.ToList();
            var w = Protocol.BeginFrame((byte)S2C.PlayerInfo, 64 * list.Count + 8);
            w.WriteByte((byte)list.Count);
            foreach (var p in list) p.ToInfo().Write(w);
            to.Send(Protocol.EndFrame(w));
        }

        private float nextPingRefresh;

        private void SendDirtyPlayerInfo()
        {
            if (Now >= nextPingRefresh)
            {
                nextPingRefresh = Now + 3f;
                foreach (var p in Players) p.InfoDirty = true;
            }
            var dirty = Players.Where(p => p.InfoDirty).ToList();
            if (dirty.Count == 0) return;
            foreach (var p in dirty) p.InfoDirty = false;
            var w = Protocol.BeginFrame((byte)S2C.PlayerInfo, 64 * dirty.Count + 8);
            w.WriteByte((byte)dirty.Count);
            foreach (var p in dirty) p.ToInfo().Write(w);
            BroadcastFrame(Protocol.EndFrame(w));
        }

        // ------------------------------------------------------------------ RCON

        private void HandleRconAuth(NetEvent ev)
        {
            var addr = ev.Rcon.Address;
            if (rconFailures.TryGetValue(addr, out var f) && f.until > DateTime.UtcNow)
            {
                ev.Rcon.Close();
                return;
            }
            var ok = !string.IsNullOrEmpty(RconPassword.String) && ev.Text == RconPassword.String;
            ev.Rcon.SendPacket(ev.RequestId, RconConnection.SERVERDATA_RESPONSE_VALUE, "");
            ev.Rcon.SendPacket(ok ? ev.RequestId : -1, RconConnection.SERVERDATA_AUTH_RESPONSE, "");
            if (ok)
            {
                ev.Rcon.Authenticated = true;
                rconFailures.Remove(addr);
                ServerLog.Info($"RCON authenticated from {addr}");
            }
            else
            {
                var fails = (rconFailures.TryGetValue(addr, out var prev) ? prev.fails : 0) + 1;
                var until = fails >= 5 ? DateTime.UtcNow.AddMinutes(10) : DateTime.MinValue;
                rconFailures[addr] = (fails >= 5 ? 0 : fails, until);
                ServerLog.Warn($"Bad RCON password from {addr}{(fails >= 5 ? " - banned from RCON for 10 minutes" : "")}");
                if (fails >= 5) ev.Rcon.Close();
            }
        }

        private void HandleRconCommand(NetEvent ev)
        {
            if (!ev.Rcon.Authenticated) { ev.Rcon.Close(); return; }
            var output = new StringBuilder();
            var ctx = new CommandContext { Source = CommandSource.Rcon, Reply = s => output.AppendLine(s) };
            ServerLog.Info($"rcon from \"{ev.Rcon.Address}\": command \"{ev.Text}\"");
            Commands.Execute(ev.Text, ctx);
            ev.Rcon.SendResponse(ev.RequestId, output.ToString());
        }
    }
}
