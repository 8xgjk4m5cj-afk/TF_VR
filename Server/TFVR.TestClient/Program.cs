// Headless TF_VR client for testing and load-testing a server. Speaks the real protocol:
// TCP handshake, map download + hash check, UDP binding, pose/state stream, firing, chat, A2S + RCON checks.
//
//   TFVR_TestClient 127.0.0.1:27015 -n 4 -duration 30
//   TFVR_TestClient 127.0.0.1:27015 -query            (A2S_INFO / PLAYER / RULES only)
//   TFVR_TestClient 127.0.0.1:27015 -rcon <password> "status"
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Maps;
using TFVR.Shared.Net;

internal static class Program
{
    private static int Main(string[] args)
    {
        var list = args.ToList();
        var target = list.FirstOrDefault(a => !a.StartsWith("-") && a.Contains(':')) ?? "127.0.0.1:" + Protocol.DefaultPort;
        var parts = target.Split(':');
        var host = parts[0];
        var port = int.Parse(parts[1]);
        var addr = Dns.GetHostAddresses(host).First(a => a.AddressFamily == AddressFamily.InterNetwork);
        var ep = new IPEndPoint(addr, port);

        if (list.Contains("-query")) return QueryTest(ep) ? 0 : 1;
        var rconIdx = list.IndexOf("-rcon");
        if (rconIdx >= 0) return RconTest(ep, list[rconIdx + 1], list.Count > rconIdx + 2 ? list[rconIdx + 2] : "status") ? 0 : 1;

        var n = Get(list, "-n", 1);
        var duration = Get(list, "-duration", 20);
        var expectKills = list.Contains("-expect-combat");
        var clients = Enumerable.Range(0, n).Select(i => new TestClient(ep, $"tester{i + 1}", i)).ToList();
        var tasks = clients.Select(c => Task.Run(() => c.Run(TimeSpan.FromSeconds(duration)))).ToArray();
        Task.WaitAll(tasks);

        Console.WriteLine();
        Console.WriteLine("==== results ====");
        var ok = true;
        foreach (var c in clients)
        {
            Console.WriteLine($"{c.Name}: welcome={c.GotWelcome} map={c.MapLoaded}({c.MapName}, downloaded {c.MapBytes} B) udp={c.UdpActive} snapshots={c.Snapshots} spawns={c.Spawns} " +
                              $"shots={c.ShotsFired} dmgDealt={c.DamageDealt} dmgTaken={c.DamageTaken} kills={c.Kills} deaths={c.Deaths} killfeed={c.KillFeed} events={c.ObjectiveEvents}/{c.RoundEvents} chat={c.ChatLines} err={c.Error ?? "-"}");
            ok &= c.GotWelcome && c.MapLoaded && c.Snapshots > 10 && c.Spawns > 0 && c.Error == null;
        }
        if (expectKills) ok &= clients.Sum(c => c.DamageDealt + c.DamageTaken) > 0;
        Console.WriteLine(ok ? "PASS" : "FAIL");
        return ok ? 0 : 1;
    }

    private static int Get(List<string> args, string flag, int def)
    {
        var i = args.IndexOf(flag);
        return i >= 0 && i + 1 < args.Count && int.TryParse(args[i + 1], out var v) ? v : def;
    }

    private static bool QueryTest(IPEndPoint ep)
    {
        using var udp = new UdpClient(0);
        udp.Client.ReceiveTimeout = 2000;
        byte[] Ask(byte[] req)
        {
            udp.Send(req, req.Length, ep);
            IPEndPoint from = null!;
            return udp.Receive(ref from);
        }
        var reply = Ask(ServerQuery.BuildInfoRequest());
        if (reply[4] == ServerQuery.S2C_CHALLENGE) reply = Ask(ServerQuery.BuildInfoRequest(BitConverter.ToInt32(reply, 5)));
        var info = ServerQuery.ParseInfoReply(reply, reply.Length);
        Console.WriteLine($"A2S_INFO: \"{info.Name}\" map={info.Map} players={info.Players}/{info.MaxPlayers} bots={info.Bots} type={info.ServerType} env={info.Environment} pw={info.Password} port={info.GamePort} tags={info.Keywords}");
        var ch = Ask(ServerQuery.BuildChallengeRequest(ServerQuery.A2S_PLAYER));
        var challenge = BitConverter.ToInt32(ch, 5);
        var playerReply = Ask(ServerQuery.BuildChallengeRequest(ServerQuery.A2S_PLAYER, challenge));
        var players = ServerQuery.ParsePlayerReply(playerReply, playerReply.Length);
        Console.WriteLine($"A2S_PLAYER: {players.Count} players: {string.Join(", ", players.Select(p => $"{p.Name}({p.Score})"))}");
        var rulesReply = Ask(ServerQuery.BuildChallengeRequest(ServerQuery.A2S_RULES, challenge));
        var rules = ServerQuery.ParseRulesReply(rulesReply, rulesReply.Length);
        Console.WriteLine($"A2S_RULES: {rules.Count} rules, e.g. {string.Join(", ", rules.Take(5).Select(r => r.Key + "=" + r.Value))}");
        return info.Folder == Protocol.GameFolder;
    }

    private static bool RconTest(IPEndPoint ep, string password, string command)
    {
        using var tcp = new TcpClient();
        tcp.Connect(ep);
        var s = tcp.GetStream();
        void Send(int id, int type, string body)
        {
            var b = Encoding.UTF8.GetBytes(body);
            var w = new NetWriter();
            w.WriteInt(10 + b.Length); w.WriteInt(id); w.WriteInt(type); w.WriteBytes(b, 0, b.Length); w.WriteByte(0); w.WriteByte(0);
            s.Write(w.Buffer, 0, w.Length);
        }
        (int id, int type, string body) Read()
        {
            var head = new byte[4];
            ReadExact(s, head);
            var body = new byte[BitConverter.ToInt32(head, 0)];
            ReadExact(s, body);
            var end = Array.IndexOf(body, (byte)0, 8);
            return (BitConverter.ToInt32(body, 0), BitConverter.ToInt32(body, 4), Encoding.UTF8.GetString(body, 8, Math.Max(0, end - 8)));
        }
        Send(1, 3, password);
        Read();
        var auth = Read();
        if (auth.id == -1) { Console.WriteLine("RCON: bad password"); return false; }
        Console.WriteLine("RCON: authenticated");
        Send(2, 2, command);
        var resp = Read();
        Console.WriteLine(resp.body);
        return true;
    }

    private static void ReadExact(Stream s, byte[] buf)
    {
        var read = 0;
        while (read < buf.Length)
        {
            var n = s.Read(buf, read, buf.Length - read);
            if (n <= 0) throw new IOException("closed");
            read += n;
        }
    }
}

internal sealed class TestClient
{
    public readonly string Name;
    private readonly IPEndPoint server;
    private readonly int index;
    private TcpClient tcp = null!;
    private NetworkStream stream = null!;
    private UdpClient udp = null!;
    private readonly ConcurrentQueue<(byte type, byte[] payload)> inbox = new ConcurrentQueue<(byte, byte[])>();
    private readonly object sendLock = new object();
    private readonly Random rng;

    public bool GotWelcome, MapLoaded, UdpActive;
    public string MapName = "";
    public int MapBytes, Snapshots, Spawns, ShotsFired, Kills, Deaths, ObjectiveEvents, RoundEvents, ChatLines, KillFeed;
    public float DamageDealt, DamageTaken;
    public string? Error;

    private WelcomeMsg welcome = null!;
    private GameDefs defs = GameDefs.CreateDefault();
    private MemoryStream mapBuffer = new MemoryStream();
    private CollisionWorld? world;
    private PlayerPose pose;
    private Vec3 velocity;
    private bool alive;
    private byte teleportId;
    private uint seq;
    private float serverTime;
    private int classIndex;
    private Snapshot? lastSnap;
    private readonly Stopwatch clock = Stopwatch.StartNew();

    public TestClient(IPEndPoint server, string name, int index)
    {
        this.server = server;
        Name = name;
        this.index = index;
        rng = new Random(1234 + index);
    }

    public void Run(TimeSpan duration)
    {
        try
        {
            tcp = new TcpClient { NoDelay = true };
            tcp.Connect(server);
            stream = tcp.GetStream();
            stream.Write(Protocol.TcpMagic, 0, 4);
            stream.Write(new[] { (byte)Protocol.Version, (byte)(Protocol.Version >> 8) }, 0, 2);
            udp = new UdpClient(0);
            Task.Run(ReadLoop);
            udpThread = new Thread(UdpLoop) { IsBackground = true };
            udpThread.Start();

            var hello = new HelloMsg { Name = Name, PlayerGuid = $"testclient-{index:D4}-{Guid.NewGuid():N}".Substring(0, 30), Platform = ClientPlatform.Desktop };
            Send(C2S.Hello, w => hello.Write(w));

            var end = clock.Elapsed + duration;
            var nextState = 0.0;
            var nextPing = 0.0;
            var nextBind = 0.0;
            var nextChat = 3.0 + index;
            var dt = 1.0 / 30;
            while (clock.Elapsed < end && tcp.Connected)
            {
                while (inbox.TryDequeue(out var m)) Handle((S2C)m.type, m.payload);
                var t = clock.Elapsed.TotalSeconds;
                if (GotWelcome && !UdpActive && t >= nextBind)
                {
                    nextBind = t + 0.25;
                    var w = Protocol.BeginUdp(UdpMsg.Bind, 16);
                    w.WriteByte(welcome.ClientId); w.WriteUInt(welcome.UdpSecret);
                    udp.Send(w.Buffer, w.Length, server);
                }
                if (MapLoaded && t >= nextState) { nextState = t + dt; Simulate((float)dt); SendState(); }
                if (GotWelcome && t >= nextPing)
                {
                    nextPing = t + 1;
                    Send(C2S.Ping, w => new PingMsg { ClientTime = (float)t, LastRttMs = 1 }.Write(w));
                }
                if (MapLoaded && t >= nextChat)
                {
                    nextChat = t + 1000;
                    Send(C2S.Chat, w => { w.WriteString($"hello from {Name}"); w.WriteBool(false); });
                }
                Thread.Sleep(5);
            }
            Send(C2S.Disconnect, w => { });
            Thread.Sleep(100);
        }
        catch (Exception e) { Error = e.GetType().Name + ": " + e.Message; }
        finally
        {
            stopping = true;
            udpThread?.Join(1000);
            try { tcp?.Close(); } catch { }
            try { udp?.Close(); } catch { }
        }
    }

    private Thread? udpThread;

    private void Send(C2S type, Action<NetWriter> body)
    {
        var w = Protocol.BeginFrame((byte)type);
        body(w);
        var frame = Protocol.EndFrame(w);
        lock (sendLock) stream.Write(frame, 0, frame.Length);
    }

    private async Task ReadLoop()
    {
        var head = new byte[4];
        try
        {
            while (true)
            {
                await ReadExactAsync(head);
                var len = BitConverter.ToInt32(head, 0);
                if (len < 1 || len > Protocol.MaxServerFrame) throw new IOException("bad frame " + len);
                var body = new byte[len];
                await ReadExactAsync(body);
                inbox.Enqueue((body[0], body.Skip(1).ToArray()));
            }
        }
        catch (Exception e) when (!(e is ObjectDisposedException)) { if (Error == null && clock.Elapsed.TotalSeconds < 1) Error = "read: " + e.Message; }
        catch { }
    }

    private async Task ReadExactAsync(byte[] buf)
    {
        var read = 0;
        while (read < buf.Length)
        {
            var n = await stream.ReadAsync(buf, read, buf.Length - read);
            if (n <= 0) throw new IOException("connection closed");
            read += n;
        }
    }

    private volatile bool stopping;

    // Polls with a timeout: closing a socket does not reliably wake a blocked Receive on macOS/Linux.
    private void UdpLoop()
    {
        udp.Client.ReceiveTimeout = 250;
        while (!stopping)
        {
            try
            {
                IPEndPoint from = null!;
                var data = udp.Receive(ref from);
                if (data.Length > 0 && data[0] == (byte)UdpMsg.Snapshot)
                    inbox.Enqueue(((byte)S2C.Snapshot, data.Skip(1).ToArray()));
            }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.TimedOut || e.SocketErrorCode == SocketError.WouldBlock || e.SocketErrorCode == SocketError.ConnectionReset) { }
            catch { break; }
        }
    }

    private void Handle(S2C type, byte[] payload)
    {
        var r = new NetReader(payload);
        switch (type)
        {
            case S2C.Welcome:
                welcome = WelcomeMsg.Read(r);
                GotWelcome = true;
                defs = GameDefs.FromJson(welcome.GameDefsJson);
                MapName = welcome.MapName;
                Log($"welcome id={welcome.ClientId} server=\"{welcome.ServerName}\" map={welcome.MapName} mode={welcome.Mode} classes={defs.Classes.Count} admin={welcome.IsAdmin}");
                // Always download in tests to exercise the map transfer path.
                Send(C2S.RequestMap, w => { w.WriteString(welcome.MapName); w.WriteString(welcome.MapHash); });
                break;
            case S2C.Reject: Error = "rejected: " + r.ReadString(); break;
            case S2C.Kicked: Error = "kicked: " + r.ReadString(); break;
            case S2C.MapChunk:
            {
                var c = MapChunkMsg.Read(r);
                mapBuffer.Write(c.Data, 0, c.Data.Length);
                if (mapBuffer.Length >= c.TotalSize)
                {
                    var bytes = mapBuffer.ToArray();
                    MapBytes = bytes.Length;
                    var hash = MapData.ComputeHash(bytes);
                    if (hash != c.Hash) { Error = "map hash mismatch"; break; }
                    var map = MapData.FromJson(Encoding.UTF8.GetString(bytes));
                    world = new CollisionWorld(map);
                    objective = map.EntitiesOfType(EntityTypes.ControlPoint).Select(e => e.Pos).DefaultIfEmpty(Vec3.Zero).First();
                    MapLoaded = true;
                    Send(C2S.MapReady, w => { w.WriteString(c.MapName); w.WriteString(hash); });
                    Send(C2S.JoinTeam, w => w.WriteByte(4));
                    classIndex = index % defs.Classes.Count;
                    Send(C2S.JoinClass, w => { w.WriteByte((byte)classIndex); for (var s = 0; s < 3; s++) w.WriteByte(Protocol.StockWeapon); });
                    Log($"map {c.MapName} loaded ({bytes.Length} bytes, {map.Brushes.Count} brushes), joining as {defs.Classes[classIndex].Name}");
                    mapBuffer = new MemoryStream();
                }
                break;
            }
            case S2C.MapChange:
            {
                var mc = MapChangeMsg.Read(r);
                MapLoaded = false;
                alive = false;
                MapName = mc.MapName;
                Log($"map change -> {mc.MapName}");
                Send(C2S.RequestMap, w => { w.WriteString(mc.MapName); w.WriteString(mc.Hash); });
                break;
            }
            case S2C.Transport: UdpActive = r.ReadByte() == 0; Log(UdpActive ? "UDP active" : "using TCP fallback"); break;
            case S2C.Spawn:
            {
                var s = SpawnMsg.Read(r);
                pose = PlayerPose.Standing(s.Position, s.Yaw);
                velocity = Vec3.Zero;
                teleportId = s.TeleportId;
                alive = true;
                Spawns++;
                break;
            }
            case S2C.SetPosition:
            {
                var s = SetPositionMsg.Read(r);
                pose.Position = s.Position;
                velocity = s.Velocity;
                teleportId = s.TeleportId;
                break;
            }
            case S2C.Impulse: velocity = velocity + r.ReadVec3(); break;
            case S2C.Damage:
            {
                var d = DamageMsg.Read(r);
                if (d.VictimId == welcome.ClientId) DamageTaken += d.Amount;
                if (d.AttackerId == welcome.ClientId && d.VictimId != welcome.ClientId) DamageDealt += d.Amount;
                break;
            }
            case S2C.Death:
            {
                var d = DeathMsg.Read(r);
                KillFeed++;
                if (d.VictimId == welcome.ClientId) { Deaths++; alive = false; }
                if (d.KillerId == welcome.ClientId && d.VictimId != welcome.ClientId) Kills++;
                break;
            }
            case S2C.PlayerInfo:
            {
                var count = r.ReadByte();
                for (var i = 0; i < count; i++)
                {
                    var info = PlayerInfoEntry.Read(r);
                    if (info.Id == welcome.ClientId) myTeam = info.Team;
                }
                break;
            }
            case S2C.ObjectiveEvent: ObjectiveEvents++; Log("objective: " + ObjectiveEventMsg.Read(r).Text); break;
            case S2C.RoundEvent: RoundEvents++; Log("round: " + RoundEventMsg.Read(r).Text); break;
            case S2C.Chat: ChatLines++; break;
            case S2C.Snapshot:
            {
                var snap = Snapshot.Read(r);
                Snapshots++;
                serverTime = snap.ServerTime;
                lastSnap = snap;
                if (!snap.Local.Alive) alive = false;
                break;
            }
        }
    }

    private void Simulate(float dt)
    {
        if (!alive || world == null) return;
        // Walk toward the objective (sliding along walls so we find doorways); shoot enemies we can actually see.
        var eye = pose.Position + new Vec3(0, 1.5f, 0);
        var target = lastSnap?.Players.Where(p => p.Alive && p.Team != myTeam && p.Team != Team.Unassigned)
            .Where(p => world.LineOfSight(eye, p.Pose.Position + new Vec3(0, 1.1f, 0)))
            .OrderBy(p => Vec3.Distance(p.Pose.Position, pose.Position)).FirstOrDefault();
        var goal = target != null && Vec3.Distance(target.Pose.Position, pose.Position) > 6f ? target.Pose.Position : objective;
        var wish = (goal - pose.Position).Horizontal;
        wish = wish.LengthSq > 1f ? wish.Normalized : Vec3.FromYaw((float)clock.Elapsed.TotalSeconds * 60f + index * 90f);
        var speed = defs.Classes[classIndex].Speed * 0.8f;
        var chest = pose.Position + new Vec3(0, 1f, 0);
        foreach (var dir in new[] { wish, new Vec3(wish.x, 0, 0), new Vec3(0, 0, wish.z) })
        {
            if (dir.LengthSq < 0.01f) continue;
            var move = dir.Normalized * speed * dt;
            if (!world.Trace(chest, move.Normalized, move.Length + 0.35f, out _, 0.1f, TraceMask.Movement, myTeam))
            {
                pose.Position = pose.Position + move;
                break;
            }
        }
        velocity = new Vec3(velocity.x * 0.9f, velocity.y - GameConstants.Gravity * dt, velocity.z * 0.9f);
        var next = pose.Position + velocity * dt;
        var ground = world.GroundHeight(next + new Vec3(0, 0.5f, 0), 0.6f + Math.Max(0, -velocity.y * dt));
        if (!float.IsNegativeInfinity(ground) && next.y <= ground + 0.01f) { next = new Vec3(next.x, ground, next.z); velocity = new Vec3(velocity.x, 0, velocity.z); }
        pose.Position = next;
        var aimTarget = target != null ? target.Pose.Position + new Vec3(0, 1.1f, 0) : pose.Position + new Vec3(0, 1.4f, 0) + wish * 5f;
        var yaw = Vec3.YawOf(aimTarget - pose.Position);
        // Keep the weapon in front of the body like a real player holds it.
        pose.AimPos = new Vec3(0, 1.35f, 0) + Vec3.FromYaw(yaw + 90) * 0.2f + Vec3.FromYaw(yaw) * 0.4f;
        pose.RightPos = pose.AimPos;
        var aimDir = (aimTarget - (pose.Position + pose.AimPos)).Normalized;
        pose.AimRot = Quat.Euler(-(float)Math.Asin(MathUtil.Clamp(aimDir.y, -1, 1)) * MathUtil.Rad2Deg, Vec3.YawOf(aimDir), 0);
        pose.HeadRot = pose.AimRot;
        pose.Velocity = velocity;
        seesEnemy = target != null && Vec3.Distance(target.Pose.Position, pose.Position) < 35f;

        var weapon = defs.SlotWeapon(classIndex, 0);
        if (seesEnemy && weapon != null && !weapon.Automatic && weapon.Kind != WeaponKind.Beam && clock.Elapsed.TotalSeconds >= nextShot)
        {
            nextShot = clock.Elapsed.TotalSeconds + weapon.FireInterval + 0.05;
            ShotsFired++;
            var origin = pose.Position + pose.AimPos;
            Send(C2S.Fire, w => new FireMsg { Slot = 0, Origin = origin, Direction = aimDir, RenderTime = serverTime - 0.1f }.Write(w));
        }
    }

    private bool seesEnemy;
    private double nextShot;
    private Team myTeam = Team.Unassigned;
    private Vec3 objective;

    private void SendState()
    {
        var buttons = StateButtons.Grounded;
        var weapon = defs.SlotWeapon(classIndex, 0);
        if (alive && weapon != null && (weapon.Automatic || weapon.Kind == WeaponKind.Beam) && seesEnemy) buttons |= StateButtons.Fire;
        var msg = new ClientStateMsg { Sequence = ++seq, RenderTime = serverTime - 0.1f, Pose = pose, ActiveSlot = 0, Buttons = buttons, TeleportId = teleportId };
        if (UdpActive)
        {
            var w = Protocol.BeginUdp(UdpMsg.State, 128);
            w.WriteByte(welcome.ClientId); w.WriteUInt(welcome.UdpSecret);
            msg.Write(w);
            udp.Send(w.Buffer, w.Length, server);
        }
        else Send(C2S.State, w => msg.Write(w));
    }

    private void Log(string s) => Console.WriteLine($"[{Name}] {s}");
}
