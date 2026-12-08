using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using TFVR.Server;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Net;

namespace TFVR.Tests
{
    /// <summary>
    /// The real GameServer, set up like the game's own "Create Server", with two differences: its clock is stepped by
    /// the test (so half an hour of match passes in a moment) and its config folder is a throwaway one.
    /// Players are real clients over loopback, so messages take the same path as in the game.
    /// </summary>
    internal sealed class TestServer : IDisposable
    {
        public readonly GameServer Game;
        private readonly string root;
        private readonly Action<float> step;
        private readonly List<TestPlayer> clients = new List<TestPlayer>();

        public TestServer(string map, params string[] commands) : this(null, map, commands) { }

        /// <param name="gamedefs">The server's own class and weapon file (cfg/gamedefs.json), or null.</param>
        public TestServer(JsonValue gamedefs, string map, params string[] commands)
        {
            root = Path.Combine(Path.GetTempPath(), "tfvr-tests", Guid.NewGuid().ToString("N"));
            if (gamedefs != null)
            {
                var cfg = Directory.CreateDirectory(Path.Combine(root, "cfg")).FullName;
                File.WriteAllText(Path.Combine(cfg, "gamedefs.json"), gamedefs.Set("format", GameDefs.OverrideFormat).ToJson(false));
            }
            var options = new ServerOptions
            {
                ContentRoot = root, Port = FreePort(), StartMap = map, FileLogging = false, IsListenServer = true, MaxPlayers = 12,
            };
            options.ExtraMapSources.Add(new DirectoryMapSource(MapsFolder()));
            options.StartupCommands.Add("sv_lan 1");
            options.StartupCommands.Add("tf_weapon_criticals 0");       // no luck in tests
            options.StartupCommands.Add("mp_teams_unbalance_limit 0");  // tests choose the teams
            options.StartupCommands.AddRange(commands);
            Game = new GameServer(options);
            Game.Start();
            step = (Action<float>)typeof(GameServer).GetMethod("Step", BindingFlags.NonPublic | BindingFlags.Instance)
                .CreateDelegate(typeof(Action<float>), Game);
        }

        /// <summary>The maps built into the game (found by walking up from the test program to the repository).</summary>
        private static string MapsFolder()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                var maps = Path.Combine(d.FullName, "TF_VR", "Assets", "TFVR", "Resources", "Maps");
                if (Directory.Exists(maps)) return maps;
            }
            throw new TestFailed("Can't find TF_VR/Assets/TFVR/Resources/Maps above " + AppContext.BaseDirectory);
        }

        private static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            var port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        // ---------------------------------------------------------------- time

        public void Tick()
        {
            step(1f / Game.TickRate);
            foreach (var c in clients) c.Receive();
        }

        /// <summary>Plays <paramref name="seconds"/> of server time as fast as the PC can. Connected players count as
        /// still talking to the server (the real client pings every second).</summary>
        public void Skip(float seconds)
        {
            var ticks = (int)Math.Ceiling(seconds * Game.TickRate);
            for (var i = 0; i < ticks; i++)
            {
                foreach (var c in clients) if (!c.Silent && c.P != null) c.P.LastHeard = Game.Now;
                Tick();
            }
        }

        /// <summary>Ticks until something sent over the network has had its effect.</summary>
        public void Until(Func<bool> done, string what, double realSeconds = 5)
        {
            var clock = Stopwatch.StartNew();
            while (!done())
            {
                if (clock.Elapsed.TotalSeconds > realSeconds) throw new TestFailed("Timed out waiting for " + what);
                Tick();
                Thread.Sleep(1);
            }
        }

        // ---------------------------------------------------------------- players

        public TestPlayer Join(string name, string classId, Team team, params string[] weapons)
        {
            var c = new TestPlayer(this, name);
            clients.Add(c);
            c.Join(classId, team, weapons);
            return c;
        }

        /// <summary>Waits until the round has begun and everyone stands in their spawn room (needs both teams).</summary>
        public void StartRound()
        {
            for (var i = 0; i < 300 && Game.Rules.State != RoundState.Running; i++) Skip(1);
            Check.Equal(RoundState.Running, Game.Rules.State, "state of the round");
            Skip(Game.MpSpawnProtect.Float + 0.5f);
        }

        public void ChangeLevel(string map)
        {
            Game.ChangeLevel(map, "map rotation"); // the same call the map rotation makes
            Until(() => Game.Map.Name == map && Game.Humans.All(p => p.Alive), "everyone to spawn on " + map);
        }

        public void Dispose()
        {
            foreach (var c in clients) c.Dispose();
            Game.Dispose();
            try { Directory.Delete(root, true); } catch { /* a virus scanner may hold a file; it's in the temp folder */ }
        }
    }

    /// <summary>One connected client. Every action waits until the server has handled it.</summary>
    internal sealed class TestPlayer : IDisposable
    {
        private readonly TestServer server;
        private readonly string name;
        private readonly TcpClient tcp = new TcpClient { NoDelay = true };
        private readonly NetworkStream stream;
        private readonly ConcurrentQueue<byte[]> inbox = new ConcurrentQueue<byte[]>();
        private float pingId, lastPong = -1f;
        private uint sequence;
        private byte clientId;

        // What the client was told. Reading any of it first waits until everything sent so far is in: tests skip time
        // faster than messages travel, so "nothing arrived" could otherwise just mean "not yet".
        public List<string> Chat => Settled(chat);
        public List<string> Messages => Settled(messages);   // centre messages, hints, console text
        public List<DamageMsg> Damage => Settled(damage);
        public List<Vec3> Shoves => Settled(shoves);         // knockback
        /// <summary>What the client's HUD would show (from the latest snapshot).</summary>
        public Snapshot Latest { get { Settled(chat); return latest; } }

        private readonly List<string> chat = new List<string>(), messages = new List<string>();
        private readonly List<DamageMsg> damage = new List<DamageMsg>();
        private readonly List<Vec3> shoves = new List<Vec3>();
        private Snapshot latest;
        private uint settledAt;

        private T Settled<T>(T what)
        {
            if (!Silent && settledAt != server.Game.TickCount) Sync();
            return what;
        }

        /// <summary>Classes and weapons as the server sent them.</summary>
        public GameDefs Defs { get; private set; }

        /// <summary>The server's own record of this player.</summary>
        public ServerPlayer P => server.Game.PlayerById(clientId);

        public TestPlayer(TestServer server, string name)
        {
            this.server = server;
            this.name = name;
            tcp.Connect(IPAddress.Loopback, server.Game.Port);
            stream = tcp.GetStream();
            stream.Write(Protocol.TcpMagic, 0, 4);
            stream.Write(new[] { (byte)Protocol.Version, (byte)(Protocol.Version >> 8) }, 0, 2);
            new Thread(ReadLoop) { IsBackground = true }.Start();
        }

        public void Join(string classId, Team team, string[] weapons)
        {
            var guid = "test-" + Guid.NewGuid().ToString("N").Substring(0, 20);
            Send(C2S.Hello, w => new HelloMsg { Name = name, PlayerGuid = guid, Platform = ClientPlatform.PcVr }.Write(w));
            server.Until(() => clientId != 0, name + "'s welcome");
            P.Conn.UseTcpForSnapshots = true; // the test client doesn't open a UDP channel
            SendMapReady(server.Game.Map.Name, server.Game.Map.Hash);
            Send(C2S.JoinTeam, w => w.WriteByte((byte)team));
            ChooseClass(classId, weapons);
            server.Until(() => P.Alive, name + " to spawn");
            Sync();
        }

        /// <summary>Picks a class; <paramref name="weapons"/> are weapon ids to carry instead of stock.</summary>
        public void ChooseClass(string classId, params string[] weapons)
        {
            var defs = server.Game.Defs;
            var picks = new byte[] { Protocol.StockWeapon, Protocol.StockWeapon, Protocol.StockWeapon };
            foreach (var id in weapons)
            {
                var index = defs.WeaponIndexOf(id);
                Check.That(index >= 0, "No such weapon: " + id);
                picks[defs.Weapon(index).Slot] = (byte)index;
            }
            Send(C2S.JoinClass, w => { w.WriteByte((byte)defs.ClassIndexOf(classId)); foreach (var b in picks) w.WriteByte(b); });
        }

        private void SendMapReady(string map, string hash) => Send(C2S.MapReady, w => { w.WriteString(map); w.WriteString(hash); });

        // ---------------------------------------------------------------- actions

        public WeaponState Weapon(int slot) => P.Weapons[slot];

        /// <summary>Puts the player somewhere, facing <paramref name="yaw"/> (skips walking there).</summary>
        public void Place(Vec3 feet, float yaw = 0f)
        {
            P.Pose = PlayerPose.Standing(feet, yaw);
            P.LastValidPosition = feet;
            P.ClearHistory();
        }

        /// <summary>What the player holds and presses from now on (same message the game sends 45 times a second).</summary>
        /// <param name="byHand">Reloads by hand, as in VR. False: the gun reloads itself, as on desktop.</param>
        /// <param name="wait">False: only sends it.</param>
        public void Hold(int slot, StateButtons buttons = StateButtons.None, PlayerPose? pose = null, bool byHand = true, bool wait = true)
        {
            var msg = new ClientStateMsg
            {
                Sequence = ++sequence, RenderTime = server.Game.Now, Pose = pose ?? P.Pose, ActiveSlot = (byte)slot,
                Buttons = buttons | StateButtons.Grounded | (byHand ? StateButtons.ManualReload : StateButtons.None), TeleportId = P.TeleportId,
            };
            Send(C2S.State, w => msg.Write(w));
            if (wait) Sync();
        }

        public void Fire(int slot, Vec3? direction = null)
        {
            var msg = new FireMsg { Slot = (byte)slot, Origin = P.Pose.AimWorld, Direction = direction ?? P.Pose.AimDir, RenderTime = server.Game.Now };
            Send(C2S.Fire, w => msg.Write(w));
            Sync();
            server.Skip(Weapon(slot).Def.FireInterval + 0.05f);
        }

        /// <summary>The VR hands-on reload: a round from the ammo pouch goes into the gun.</summary>
        public void InsertRound(int slot)
        {
            Send(C2S.ReloadInsert, w => w.WriteByte((byte)slot));
            Sync();
        }

        public void Melee(int slot, TestPlayer target, Vec3 hand)
        {
            var msg = new MeleeMsg { Slot = (byte)slot, TargetId = target.clientId, HandPos = hand, HandVelocity = new Vec3(0, 0, 5), RenderTime = server.Game.Now };
            Send(C2S.Melee, w => msg.Write(w));
            Sync();
        }

        public void Say(string text) { Send(C2S.Chat, w => { w.WriteString(text); w.WriteBool(false); }); Sync(); }
        public void Admin(string command) { Send(C2S.AdminCommand, w => w.WriteString(command)); Sync(); }

        /// <summary>Stops talking to the server without saying goodbye (crash, pulled cable).</summary>
        public void GoSilent() => Silent = true;
        public bool Silent { get; private set; }

        // ---------------------------------------------------------------- plumbing

        public void Send(C2S type, Action<NetWriter> body)
        {
            if (Silent) return;
            var w = Protocol.BeginFrame((byte)type);
            body(w);
            var frame = Protocol.EndFrame(w);
            stream.Write(frame, 0, frame.Length);
        }

        /// <summary>Waits until the server has handled everything sent so far and the answers are in. Messages arrive in
        /// order, so a ping's answer means all before it are done; what the server says later in that same tick comes
        /// before the answer to a second ping.</summary>
        public void Sync()
        {
            for (var i = 0; i < 2; i++)
            {
                var id = ++pingId;
                Send(C2S.Ping, w => new PingMsg { ClientTime = id, LastRttMs = 1 }.Write(w));
                server.Until(() => lastPong >= id, name + "'s messages to be handled");
            }
            settledAt = server.Game.TickCount;
        }

        private void ReadLoop()
        {
            var head = new byte[4];
            try
            {
                while (true)
                {
                    stream.ReadExactly(head);
                    var body = new byte[BitConverter.ToInt32(head, 0)];
                    stream.ReadExactly(body);
                    inbox.Enqueue(body);
                }
            }
            catch { /* closed */ }
        }

        public void Receive()
        {
            while (inbox.TryDequeue(out var body))
            {
                var r = new NetReader(body, 1, body.Length - 1);
                switch ((S2C)body[0])
                {
                    case S2C.Welcome: var hello = WelcomeMsg.Read(r); Defs = GameDefs.FromJson(hello.GameDefsJson); clientId = hello.ClientId; break;
                    case S2C.MapChange: var m = MapChangeMsg.Read(r); SendMapReady(m.MapName, m.Hash); break;
                    case S2C.Pong: lastPong = PongMsg.Read(r).ClientTime; break;
                    case S2C.Chat: chat.Add(ChatMsg.Read(r).Text); break;
                    case S2C.ServerMessage: messages.Add(ServerMessageMsg.Read(r).Text); break;
                    case S2C.ConsoleOutput: messages.Add(r.ReadString()); break;
                    case S2C.Damage: damage.Add(DamageMsg.Read(r)); break;
                    case S2C.Impulse: shoves.Add(r.ReadVec3()); break;
                    case S2C.Snapshot: latest = Snapshot.Read(r); break;
                    case S2C.Kicked: if (Silent) break; throw new TestFailed(name + " was kicked: " + r.ReadString());
                    case S2C.Reject: throw new TestFailed(name + " was rejected: " + r.ReadString());
                }
            }
        }

        public void Dispose() => tcp.Close();
    }
}
