// TF_VR network protocol (shared by client and server).
//
// Transport (same port number for both, default 27015 like Source):
//   TCP  reliable, ordered: handshake, map download, events, chat, fire commands. Also RCON (Source RCON protocol).
//   UDP  unreliable: client pose/state (client->server) and world snapshots (server->client).
//        UDP also answers Source-style A2S queries (packets starting with FF FF FF FF).
//   If UDP cannot be established the server falls back to sending snapshots over TCP.
//
// TCP framing: client first sends the 4-byte magic "TFVR" + u16 protocol version, then frames of
//   [u32 payloadLength][u8 messageType][payload...]   (payloadLength counts the type byte)
// UDP packets: [u8 UdpMsg][...]
using System;
using System.Collections.Generic;

namespace TFVR.Shared.Net
{
    public static class Protocol
    {
        public const ushort Version = 6; // 3: loadouts, barrier wall state. 4: crits, kritz, weapon shields, Special button. 5: beam charges, protection. 6: class data over 64 KB
        public const string GameVersion = "0.5.0";
        /// <summary>Loadout byte meaning "the class's stock weapon".</summary>
        public const byte StockWeapon = 255;
        public const int DefaultPort = 27015;
        public const int DefaultMasterPort = 27010;
        public const string GameFolder = "tfvr";
        public const string GameName = "TF_VR";
        public static readonly byte[] TcpMagic = { (byte)'T', (byte)'F', (byte)'V', (byte)'R' };
        public const int MaxServerFrame = 2 * 1024 * 1024;
        public const int MaxClientFrame = 64 * 1024;
        public const int MapChunkSize = 32 * 1024;
        public const int MaxMapBytes = 16 * 1024 * 1024;
        public const int MaxUdpPacket = 1200;
        public const int MaxPlayers = 32;
        public const byte NoClass = 255;
        public const byte NoPlayer = 0;

        public static NetWriter BeginFrame(byte type, int capacity = 64)
        {
            var w = new NetWriter(capacity + 5);
            w.WriteUInt(0);
            w.WriteByte(type);
            return w;
        }

        public static byte[] EndFrame(NetWriter w)
        {
            w.PatchUInt(0, (uint)(w.Length - 4));
            return w.ToArray();
        }

        public static NetWriter BeginUdp(UdpMsg type, int capacity = 256)
        {
            var w = new NetWriter(capacity);
            w.WriteByte((byte)type);
            return w;
        }
    }

    public enum Team : byte { Unassigned = 0, Red = 1, Blue = 2, Spectator = 3 }

    public static class Teams
    {
        public static bool IsPlaying(Team t) => t == Team.Red || t == Team.Blue;
        public static Team Enemy(Team t) => t == Team.Red ? Team.Blue : t == Team.Blue ? Team.Red : Team.Unassigned;
        public static string Name(Team t) => t == Team.Red ? "Red" : t == Team.Blue ? "Blue" : t == Team.Spectator ? "Spectator" : "Unassigned";

        public static Team Parse(string s)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "red": case "1": return Team.Red;
                case "blue": case "blu": case "2": return Team.Blue;
                case "spec": case "spectator": case "3": return Team.Spectator;
                default: return Team.Unassigned;
            }
        }
    }

    public enum ClientPlatform : byte { Desktop = 0, PcVr = 1, QuestStandalone = 2, Bot = 3 }

    /// <summary>Client to server TCP message types.</summary>
    public enum C2S : byte
    {
        Hello = 1, MapReady = 2, RequestMap = 3, JoinTeam = 4, JoinClass = 5, Chat = 6,
        Fire = 7, Melee = 8, Reload = 9, Ping = 10, AdminCommand = 11, State = 12, Disconnect = 13,
        ReloadInsert = 14, Suicide = 15,
    }

    /// <summary>Server to client TCP message types.</summary>
    public enum S2C : byte
    {
        Welcome = 1, Reject = 2, MapChunk = 3, MapChange = 4, Transport = 5, PlayerInfo = 6, PlayerLeft = 7,
        Spawn = 8, Damage = 9, Death = 10, Impulse = 11, FireFx = 12, Explosion = 13, Chat = 14,
        ServerMessage = 15, ObjectiveEvent = 16, RoundEvent = 17, Pong = 18, Kicked = 19, Snapshot = 20,
        SetPosition = 21, ConsoleOutput = 22, PickupEvent = 23, MapList = 24, DroppedItem = 25,
    }

    public enum UdpMsg : byte { Bind = 1, State = 2, Snapshot = 3 }

    public enum RoundState : byte { WaitingForPlayers = 0, Pregame = 1, Setup = 2, Running = 3, RoundEnd = 4, GameOver = 5 }

    public enum GameModeKind : byte { Tdm = 0, Koth = 1, Cp = 2, Ctf = 3 }

    public static class GameModes
    {
        public static string Id(GameModeKind k) => k == GameModeKind.Koth ? "koth" : k == GameModeKind.Cp ? "cp" : k == GameModeKind.Ctf ? "ctf" : "tdm";
        public static string Title(GameModeKind k) => k == GameModeKind.Koth ? "King of the Hill" : k == GameModeKind.Cp ? "Control Points" : k == GameModeKind.Ctf ? "Capture the Flag" : "Team Deathmatch";

        public static GameModeKind Parse(string s, GameModeKind fallback = GameModeKind.Tdm)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "koth": return GameModeKind.Koth;
                case "cp": return GameModeKind.Cp;
                case "ctf": return GameModeKind.Ctf;
                case "tdm": return GameModeKind.Tdm;
                default: return fallback;
            }
        }

        /// <summary>Source-style prefix convention: koth_*, cp_*, ctf_*, tdm_*.</summary>
        public static GameModeKind FromMapName(string map, GameModeKind fallback = GameModeKind.Tdm)
        {
            var i = (map ?? "").IndexOf('_');
            return i > 0 ? Parse(map.Substring(0, i), fallback) : fallback;
        }
    }

    public enum ObjectiveEventKind : byte
    {
        PointCaptured = 0, PointUnlocked = 1, FlagPickedUp = 2, FlagDropped = 3, FlagReturned = 4, FlagCaptured = 5,
        SetupFinished = 6, Overtime = 7, PointBlocked = 8, CaptureStarted = 9,
    }

    public enum RoundEventKind : byte { RoundStart = 0, RoundWin = 1, Stalemate = 2, GameOver = 3, WaitingForPlayers = 4, MatchStarting = 5 }

    public enum MessageKind : byte { Console = 0, Center = 1, Hint = 2 }

    [Flags]
    public enum DamageFlags : byte
    {
        None = 0, Headshot = 1, Self = 2, Splash = 4, Melee = 8, Environment = 16, Heal = 32, Crit = 64,
        /// <summary>Nobody was hurt: the "victim" stopped it with a hand-held shield.</summary>
        Blocked = 128,
    }

    [Flags]
    public enum StateButtons : byte { None = 0, Fire = 1, AltFire = 2, Grounded = 4, Crouch = 8, LeftHanded = 16, ManualReload = 32, Special = 64 }

    /// <summary>Full tracked pose of a player: feet position, velocity, head and both hands plus the weapon aim ray.</summary>
    public struct PlayerPose
    {
        public Vec3 Position;     // feet, world space
        public Vec3 Velocity;
        public Vec3 HeadPos;      // relative to Position
        public Quat HeadRot;
        public Vec3 LeftPos;      // relative to Position
        public Quat LeftRot;
        public Vec3 RightPos;     // relative to Position
        public Quat RightRot;
        public Vec3 AimPos;       // relative to Position (weapon muzzle ray origin)
        public Quat AimRot;

        public static PlayerPose Standing(Vec3 feet, float yaw)
        {
            var rot = Quat.FromYaw(yaw);
            var fwd = Vec3.FromYaw(yaw);
            var right = Vec3.FromYaw(yaw + 90);
            return new PlayerPose
            {
                Position = feet,
                HeadPos = new Vec3(0, 1.65f, 0), HeadRot = rot,
                LeftPos = new Vec3(0, 1.1f, 0) - right * 0.25f + fwd * 0.3f, LeftRot = rot,
                RightPos = new Vec3(0, 1.1f, 0) + right * 0.25f + fwd * 0.3f, RightRot = rot,
                AimPos = new Vec3(0, 1.1f, 0) + right * 0.25f + fwd * 0.4f, AimRot = rot,
            };
        }

        public Vec3 HeadWorld => Position + HeadPos;
        public Vec3 AimWorld => Position + AimPos;
        public Vec3 AimDir => AimRot.Forward;
        public float BodyYaw => HeadRot.Yaw;

        public bool IsFinite =>
            Position.IsFinite && Velocity.IsFinite && HeadPos.IsFinite && HeadRot.IsFinite && LeftPos.IsFinite &&
            LeftRot.IsFinite && RightPos.IsFinite && RightRot.IsFinite && AimPos.IsFinite && AimRot.IsFinite;

        public static PlayerPose Lerp(PlayerPose a, PlayerPose b, float t) => new PlayerPose
        {
            Position = Vec3.LerpUnclamped(a.Position, b.Position, t),
            Velocity = Vec3.Lerp(a.Velocity, b.Velocity, t),
            HeadPos = Vec3.Lerp(a.HeadPos, b.HeadPos, t), HeadRot = Quat.Slerp(a.HeadRot, b.HeadRot, t),
            LeftPos = Vec3.Lerp(a.LeftPos, b.LeftPos, t), LeftRot = Quat.Slerp(a.LeftRot, b.LeftRot, t),
            RightPos = Vec3.Lerp(a.RightPos, b.RightPos, t), RightRot = Quat.Slerp(a.RightRot, b.RightRot, t),
            AimPos = Vec3.Lerp(a.AimPos, b.AimPos, t), AimRot = Quat.Slerp(a.AimRot, b.AimRot, t),
        };

        public void WriteFull(NetWriter w)
        {
            w.WriteVec3(Position);
            w.WriteVec3Cm(Velocity);
            w.WriteVec3Mm(HeadPos); w.WriteQuat(HeadRot);
            w.WriteVec3Mm(LeftPos); w.WriteQuat(LeftRot);
            w.WriteVec3Mm(RightPos); w.WriteQuat(RightRot);
            w.WriteVec3Mm(AimPos); w.WriteQuat(AimRot);
        }

        public static PlayerPose ReadFull(NetReader r) => new PlayerPose
        {
            Position = r.ReadVec3(), Velocity = r.ReadVec3Cm(),
            HeadPos = r.ReadVec3Mm(), HeadRot = r.ReadQuat(),
            LeftPos = r.ReadVec3Mm(), LeftRot = r.ReadQuat(),
            RightPos = r.ReadVec3Mm(), RightRot = r.ReadQuat(),
            AimPos = r.ReadVec3Mm(), AimRot = r.ReadQuat(),
        };

        /// <summary>The pose as sent to other players: they draw the weapon in the right hand, so a left-handed player's
        /// hands change places. That puts the weapon where that player really holds it.</summary>
        public PlayerPose SeenByOthers(bool leftHanded)
        {
            if (!leftHanded) return this;
            var p = this;
            p.LeftPos = RightPos; p.LeftRot = RightRot;
            p.RightPos = LeftPos; p.RightRot = LeftRot;
            return p;
        }

        /// <summary>Compact form for snapshots of other players (no aim ray).</summary>
        public void WriteRemote(NetWriter w)
        {
            w.WriteVec3(Position);
            w.WriteVec3Cm(Velocity);
            w.WriteVec3Mm(HeadPos); w.WriteQuat(HeadRot);
            w.WriteVec3Mm(LeftPos); w.WriteQuat(LeftRot);
            w.WriteVec3Mm(RightPos); w.WriteQuat(RightRot);
        }

        public static PlayerPose ReadRemote(NetReader r)
        {
            var p = new PlayerPose
            {
                Position = r.ReadVec3(), Velocity = r.ReadVec3Cm(),
                HeadPos = r.ReadVec3Mm(), HeadRot = r.ReadQuat(),
                LeftPos = r.ReadVec3Mm(), LeftRot = r.ReadQuat(),
                RightPos = r.ReadVec3Mm(), RightRot = r.ReadQuat(),
            };
            p.AimPos = p.RightPos;
            p.AimRot = p.RightRot;
            return p;
        }
    }

    // ------------------------------------------------------------------ handshake

    public sealed class HelloMsg
    {
        public ushort ProtocolVersion = Protocol.Version;
        public string Name = "";
        public string PlayerGuid = "";
        public string Password = "";
        public string ClientVersion = Protocol.GameVersion;
        public ClientPlatform Platform;

        public void Write(NetWriter w)
        {
            w.WriteUShort(ProtocolVersion); w.WriteString(Name, 64); w.WriteString(PlayerGuid, 64);
            w.WriteString(Password, 128); w.WriteString(ClientVersion, 32); w.WriteByte((byte)Platform);
        }

        public static HelloMsg Read(NetReader r) => new HelloMsg
        {
            ProtocolVersion = r.ReadUShort(), Name = r.ReadString(256), PlayerGuid = r.ReadString(128),
            Password = r.ReadString(256), ClientVersion = r.ReadString(64), Platform = (ClientPlatform)r.ReadByte(),
        };
    }

    public sealed class WelcomeMsg
    {
        public byte ClientId;
        public uint UdpSecret;
        public string ServerName = "";
        public string Motd = "";
        public string MapName = "";
        public string MapHash = "";
        public int MapSize;
        public GameModeKind Mode;
        public byte MaxPlayers;
        public byte TickRate;
        public byte SnapshotRate;
        public string GameDefsJson = "";
        public bool IsAdmin;
        public float ServerTime;
        public bool IsListenServer;
        public Dictionary<string, string> Cvars = new Dictionary<string, string>();

        public void Write(NetWriter w)
        {
            w.WriteByte(ClientId); w.WriteUInt(UdpSecret); w.WriteString(ServerName); w.WriteString(Motd, 8192);
            w.WriteString(MapName); w.WriteString(MapHash); w.WriteInt(MapSize); w.WriteByte((byte)Mode);
            w.WriteByte(MaxPlayers); w.WriteByte(TickRate); w.WriteByte(SnapshotRate);
            w.WriteBlob(System.Text.Encoding.UTF8.GetBytes(GameDefsJson)); w.WriteBool(IsAdmin); w.WriteFloat(ServerTime); w.WriteBool(IsListenServer);
            w.WriteUShort((ushort)Cvars.Count);
            foreach (var kv in Cvars) { w.WriteString(kv.Key); w.WriteString(kv.Value); }
        }

        public static WelcomeMsg Read(NetReader r)
        {
            var m = new WelcomeMsg
            {
                ClientId = r.ReadByte(), UdpSecret = r.ReadUInt(), ServerName = r.ReadString(), Motd = r.ReadString(),
                MapName = r.ReadString(), MapHash = r.ReadString(), MapSize = r.ReadInt(), Mode = (GameModeKind)r.ReadByte(),
                MaxPlayers = r.ReadByte(), TickRate = r.ReadByte(), SnapshotRate = r.ReadByte(),
                GameDefsJson = System.Text.Encoding.UTF8.GetString(r.ReadBlob(Protocol.MaxServerFrame)), IsAdmin = r.ReadBool(), ServerTime = r.ReadFloat(), IsListenServer = r.ReadBool(),
            };
            var n = r.ReadUShort();
            for (var i = 0; i < n; i++) m.Cvars[r.ReadString()] = r.ReadString();
            return m;
        }
    }

    public sealed class MapChunkMsg
    {
        public string MapName = "";
        public string Hash = "";
        public int TotalSize;
        public int Offset;
        public byte[] Data = Array.Empty<byte>();

        public void Write(NetWriter w)
        {
            w.WriteString(MapName); w.WriteString(Hash); w.WriteInt(TotalSize); w.WriteInt(Offset); w.WriteBlob(Data);
        }

        public static MapChunkMsg Read(NetReader r) => new MapChunkMsg
        {
            MapName = r.ReadString(), Hash = r.ReadString(), TotalSize = r.ReadInt(), Offset = r.ReadInt(),
            Data = r.ReadBlob(Protocol.MapChunkSize * 2),
        };
    }

    public sealed class MapChangeMsg
    {
        public string MapName = "";
        public string Hash = "";
        public int Size;
        public GameModeKind Mode;

        public void Write(NetWriter w) { w.WriteString(MapName); w.WriteString(Hash); w.WriteInt(Size); w.WriteByte((byte)Mode); }
        public static MapChangeMsg Read(NetReader r) => new MapChangeMsg { MapName = r.ReadString(), Hash = r.ReadString(), Size = r.ReadInt(), Mode = (GameModeKind)r.ReadByte() };
    }

    // ------------------------------------------------------------------ players

    public sealed class PlayerInfoEntry
    {
        public byte Id;
        public string Name = "";
        public Team Team;
        public byte ClassId = Protocol.NoClass;
        public bool IsBot;
        public bool IsAdmin;
        public ClientPlatform Platform;
        public ushort Ping;
        public short Score, Kills, Deaths, Assists, Captures;
        public bool Alive;

        public void Write(NetWriter w)
        {
            w.WriteByte(Id); w.WriteString(Name, 64); w.WriteByte((byte)Team); w.WriteByte(ClassId);
            byte flags = 0;
            if (IsBot) flags |= 1;
            if (IsAdmin) flags |= 2;
            if (Alive) flags |= 4;
            w.WriteByte(flags); w.WriteByte((byte)Platform); w.WriteUShort(Ping);
            w.WriteShort(Score); w.WriteShort(Kills); w.WriteShort(Deaths); w.WriteShort(Assists); w.WriteShort(Captures);
        }

        public static PlayerInfoEntry Read(NetReader r)
        {
            var e = new PlayerInfoEntry { Id = r.ReadByte(), Name = r.ReadString(256), Team = (Team)r.ReadByte(), ClassId = r.ReadByte() };
            var flags = r.ReadByte();
            e.IsBot = (flags & 1) != 0; e.IsAdmin = (flags & 2) != 0; e.Alive = (flags & 4) != 0;
            e.Platform = (ClientPlatform)r.ReadByte(); e.Ping = r.ReadUShort();
            e.Score = r.ReadShort(); e.Kills = r.ReadShort(); e.Deaths = r.ReadShort(); e.Assists = r.ReadShort(); e.Captures = r.ReadShort();
            return e;
        }

        public PlayerInfoEntry Clone() => (PlayerInfoEntry)MemberwiseClone();
    }

    /// <summary>
    /// Tells the local client to (re)spawn. TeleportId increments on every server-forced move; clients echo it in
    /// their state so the server can ignore stale poses that were in flight before the teleport.
    /// </summary>
    public sealed class SpawnMsg
    {
        public Vec3 Position;
        public float Yaw;
        public byte ClassId;
        public short Health;
        public byte TeleportId;
        /// <summary>The weapon index in each slot (the player's loadout as the server accepted it).</summary>
        public byte[] Weapons = { Protocol.StockWeapon, Protocol.StockWeapon, Protocol.StockWeapon };

        public void Write(NetWriter w)
        {
            w.WriteVec3(Position); w.WriteFloat(Yaw); w.WriteByte(ClassId); w.WriteShort(Health); w.WriteByte(TeleportId);
            for (var i = 0; i < 3; i++) w.WriteByte(Weapons[i]);
        }

        public static SpawnMsg Read(NetReader r)
        {
            var m = new SpawnMsg { Position = r.ReadVec3(), Yaw = r.ReadFloat(), ClassId = r.ReadByte(), Health = r.ReadShort(), TeleportId = r.ReadByte() };
            for (var i = 0; i < 3; i++) m.Weapons[i] = r.ReadByte();
            return m;
        }
    }

    /// <summary>Server correction: move the local player (anti-cheat rubber band, admin teleport).</summary>
    public sealed class SetPositionMsg
    {
        public Vec3 Position;
        public Vec3 Velocity;
        public byte TeleportId;

        public void Write(NetWriter w) { w.WriteVec3(Position); w.WriteVec3(Velocity); w.WriteByte(TeleportId); }
        public static SetPositionMsg Read(NetReader r) => new SetPositionMsg { Position = r.ReadVec3(), Velocity = r.ReadVec3(), TeleportId = r.ReadByte() };
    }

    public sealed class DamageMsg
    {
        public byte VictimId, AttackerId, WeaponIndex;
        public short Amount, VictimHealth;
        public Vec3 Position;
        public DamageFlags Flags;

        public void Write(NetWriter w)
        {
            w.WriteByte(VictimId); w.WriteByte(AttackerId); w.WriteByte(WeaponIndex); w.WriteShort(Amount);
            w.WriteShort(VictimHealth); w.WriteVec3(Position); w.WriteByte((byte)Flags);
        }

        public static DamageMsg Read(NetReader r) => new DamageMsg
        {
            VictimId = r.ReadByte(), AttackerId = r.ReadByte(), WeaponIndex = r.ReadByte(), Amount = r.ReadShort(),
            VictimHealth = r.ReadShort(), Position = r.ReadVec3(), Flags = (DamageFlags)r.ReadByte(),
        };
    }

    public sealed class DeathMsg
    {
        public byte VictimId, KillerId, AssisterId, WeaponIndex;
        public DamageFlags Flags;
        public float RespawnDelay;
        public Vec3 Position;

        public void Write(NetWriter w)
        {
            w.WriteByte(VictimId); w.WriteByte(KillerId); w.WriteByte(AssisterId); w.WriteByte(WeaponIndex);
            w.WriteByte((byte)Flags); w.WriteFloat(RespawnDelay); w.WriteVec3(Position);
        }

        public static DeathMsg Read(NetReader r) => new DeathMsg
        {
            VictimId = r.ReadByte(), KillerId = r.ReadByte(), AssisterId = r.ReadByte(), WeaponIndex = r.ReadByte(),
            Flags = (DamageFlags)r.ReadByte(), RespawnDelay = r.ReadFloat(), Position = r.ReadVec3(),
        };
    }

    public sealed class FireFxMsg
    {
        public byte ShooterId, WeaponIndex;
        public bool Crit;
        public Vec3 Origin;
        public List<Vec3> Ends = new List<Vec3>();

        public void Write(NetWriter w)
        {
            w.WriteByte(ShooterId); w.WriteByte(WeaponIndex); w.WriteBool(Crit); w.WriteVec3(Origin);
            var n = Math.Min(Ends.Count, 32);
            w.WriteByte((byte)n);
            for (var i = 0; i < n; i++) w.WriteVec3(Ends[i]);
        }

        public static FireFxMsg Read(NetReader r)
        {
            var m = new FireFxMsg { ShooterId = r.ReadByte(), WeaponIndex = r.ReadByte(), Crit = r.ReadBool(), Origin = r.ReadVec3() };
            var n = r.ReadByte();
            for (var i = 0; i < n; i++) m.Ends.Add(r.ReadVec3());
            return m;
        }
    }

    public sealed class ExplosionMsg
    {
        public Vec3 Position;
        public float Radius;
        public byte WeaponIndex, OwnerId;
        public bool Crit;

        public void Write(NetWriter w) { w.WriteVec3(Position); w.WriteFloat(Radius); w.WriteByte(WeaponIndex); w.WriteByte(OwnerId); w.WriteBool(Crit); }
        public static ExplosionMsg Read(NetReader r) => new ExplosionMsg { Position = r.ReadVec3(), Radius = r.ReadFloat(), WeaponIndex = r.ReadByte(), OwnerId = r.ReadByte(), Crit = r.ReadBool() };
    }

    public sealed class ChatMsg
    {
        public byte FromId;
        public Team Team;
        public bool TeamOnly;
        public string Text = "";

        public void Write(NetWriter w) { w.WriteByte(FromId); w.WriteByte((byte)Team); w.WriteBool(TeamOnly); w.WriteString(Text, 512); }
        public static ChatMsg Read(NetReader r) => new ChatMsg { FromId = r.ReadByte(), Team = (Team)r.ReadByte(), TeamOnly = r.ReadBool(), Text = r.ReadString(2048) };
    }

    public sealed class ServerMessageMsg
    {
        public MessageKind Kind;
        public string Text = "";
        public float Duration;

        public void Write(NetWriter w) { w.WriteByte((byte)Kind); w.WriteString(Text, 2048); w.WriteFloat(Duration); }
        public static ServerMessageMsg Read(NetReader r) => new ServerMessageMsg { Kind = (MessageKind)r.ReadByte(), Text = r.ReadString(8192), Duration = r.ReadFloat() };
    }

    public sealed class ObjectiveEventMsg
    {
        public ObjectiveEventKind Kind;
        public Team Team;
        public byte PlayerId;
        public byte Index;
        public string Text = "";

        public void Write(NetWriter w) { w.WriteByte((byte)Kind); w.WriteByte((byte)Team); w.WriteByte(PlayerId); w.WriteByte(Index); w.WriteString(Text, 256); }
        public static ObjectiveEventMsg Read(NetReader r) => new ObjectiveEventMsg { Kind = (ObjectiveEventKind)r.ReadByte(), Team = (Team)r.ReadByte(), PlayerId = r.ReadByte(), Index = r.ReadByte(), Text = r.ReadString(1024) };
    }

    public sealed class RoundEventMsg
    {
        public RoundEventKind Kind;
        public Team Winner;
        public string Text = "";
        public string NextMap = "";
        public float Duration;

        public void Write(NetWriter w) { w.WriteByte((byte)Kind); w.WriteByte((byte)Winner); w.WriteString(Text, 256); w.WriteString(NextMap, 128); w.WriteFloat(Duration); }
        public static RoundEventMsg Read(NetReader r) => new RoundEventMsg { Kind = (RoundEventKind)r.ReadByte(), Winner = (Team)r.ReadByte(), Text = r.ReadString(1024), NextMap = r.ReadString(256), Duration = r.ReadFloat() };
    }

    public sealed class PickupEventMsg
    {
        public byte PickupIndex;
        public bool Active;
        public byte PlayerId;

        public void Write(NetWriter w) { w.WriteByte(PickupIndex); w.WriteBool(Active); w.WriteByte(PlayerId); }
        public static PickupEventMsg Read(NetReader r) => new PickupEventMsg { PickupIndex = r.ReadByte(), Active = r.ReadBool(), PlayerId = r.ReadByte() };
    }

    /// <summary>A temporary world item (ammo dropped by a dead player). Active=false removes it.</summary>
    public sealed class DroppedItemMsg
    {
        public ushort Id;
        public bool Active;
        public byte Kind;        // 0 = ammo, 1 = health
        public Vec3 Position;
        public byte PlayerId;    // who picked it up (0 = expired / removed)

        public void Write(NetWriter w) { w.WriteUShort(Id); w.WriteBool(Active); w.WriteByte(Kind); w.WriteVec3(Position); w.WriteByte(PlayerId); }
        public static DroppedItemMsg Read(NetReader r) => new DroppedItemMsg { Id = r.ReadUShort(), Active = r.ReadBool(), Kind = r.ReadByte(), Position = r.ReadVec3(), PlayerId = r.ReadByte() };
    }

    public sealed class MapListMsg
    {
        public List<string> Maps = new List<string>();
        public string CurrentMap = "";
        public string NextMap = "";

        public void Write(NetWriter w)
        {
            w.WriteString(CurrentMap); w.WriteString(NextMap);
            w.WriteUShort((ushort)Math.Min(Maps.Count, 1000));
            for (var i = 0; i < Maps.Count && i < 1000; i++) w.WriteString(Maps[i], 128);
        }

        public static MapListMsg Read(NetReader r)
        {
            var m = new MapListMsg { CurrentMap = r.ReadString(), NextMap = r.ReadString() };
            var n = r.ReadUShort();
            for (var i = 0; i < n; i++) m.Maps.Add(r.ReadString());
            return m;
        }
    }

    // ------------------------------------------------------------------ client commands

    public sealed class FireMsg
    {
        public byte Slot;
        public Vec3 Origin;
        public Vec3 Direction;
        public float RenderTime;

        public void Write(NetWriter w) { w.WriteByte(Slot); w.WriteVec3(Origin); w.WriteVec3(Direction); w.WriteFloat(RenderTime); }
        public static FireMsg Read(NetReader r) => new FireMsg { Slot = r.ReadByte(), Origin = r.ReadVec3(), Direction = r.ReadVec3(), RenderTime = r.ReadFloat() };
    }

    public sealed class MeleeMsg
    {
        public byte Slot;
        public byte TargetId;
        public Vec3 HandPos;
        public Vec3 HandVelocity;
        public float RenderTime;

        public void Write(NetWriter w) { w.WriteByte(Slot); w.WriteByte(TargetId); w.WriteVec3(HandPos); w.WriteVec3(HandVelocity); w.WriteFloat(RenderTime); }
        public static MeleeMsg Read(NetReader r) => new MeleeMsg { Slot = r.ReadByte(), TargetId = r.ReadByte(), HandPos = r.ReadVec3(), HandVelocity = r.ReadVec3(), RenderTime = r.ReadFloat() };
    }

    /// <summary>Client pose + input state. Sent ~30-45 Hz over UDP (or TCP fallback).</summary>
    public sealed class ClientStateMsg
    {
        public uint Sequence;
        public float RenderTime;
        public PlayerPose Pose;
        public byte ActiveSlot;
        public StateButtons Buttons;
        public byte TeleportId;

        public void Write(NetWriter w)
        {
            w.WriteUInt(Sequence); w.WriteFloat(RenderTime); Pose.WriteFull(w); w.WriteByte(ActiveSlot); w.WriteByte((byte)Buttons); w.WriteByte(TeleportId);
        }

        public static ClientStateMsg Read(NetReader r) => new ClientStateMsg
        {
            Sequence = r.ReadUInt(), RenderTime = r.ReadFloat(), Pose = PlayerPose.ReadFull(r), ActiveSlot = r.ReadByte(), Buttons = (StateButtons)r.ReadByte(),
            TeleportId = r.ReadByte(),
        };
    }

    public sealed class PingMsg
    {
        public float ClientTime;
        public ushort LastRttMs;

        public void Write(NetWriter w) { w.WriteFloat(ClientTime); w.WriteUShort(LastRttMs); }
        public static PingMsg Read(NetReader r) => new PingMsg { ClientTime = r.ReadFloat(), LastRttMs = r.ReadUShort() };
    }

    public sealed class PongMsg
    {
        public float ClientTime;
        public float ServerTime;

        public void Write(NetWriter w) { w.WriteFloat(ClientTime); w.WriteFloat(ServerTime); }
        public static PongMsg Read(NetReader r) => new PongMsg { ClientTime = r.ReadFloat(), ServerTime = r.ReadFloat() };
    }

    // ------------------------------------------------------------------ snapshots

    public sealed class ControlPointState
    {
        public Team Owner;
        public Team CappingTeam;
        public float Progress;    // 0..1 toward CappingTeam
        public bool LockedForRed, LockedForBlue, Contested;
        public byte Cappers;
    }

    public enum FlagStatus : byte { Home = 0, Carried = 1, Dropped = 2 }

    public sealed class FlagState
    {
        public Team Team;
        public FlagStatus Status;
        public byte CarrierId;
        public Vec3 Position;
        public float ReturnIn;
    }

    public sealed class SnapshotPlayer
    {
        public byte Id;
        public Team Team;
        public bool Alive;
        public bool HasFlag;
        public bool Firing;
        public bool Grounded;
        public byte ClassId;
        public byte ActiveSlot;
        public byte WeaponIndex = Protocol.StockWeapon; // the weapon in their hand (loadouts differ per player)
        public bool ShieldUp;                           // barrier shield open
        public byte ShieldWeapon = Protocol.StockWeapon; // the weapon giving that shield (sent only while open)
        public bool CritBoosted;                        // glowing, every shot crits (a charged Fury Beam)
        public bool Protected;                          // glowing, can't be hurt (a charged Guardian Beam); top bit of the slot byte
        public short Health;
        public byte BeamTargetId;
        public PlayerPose Pose;
    }

    public sealed class SnapshotProjectile
    {
        public ushort Id;
        public byte WeaponIndex;
        public Team Team;
        public bool Crit;     // glowing crit projectile (sent in the top bit of the team byte)
        public Vec3 Position;
        public Vec3 Velocity;
    }

    public sealed class GameStateBlock
    {
        public GameModeKind Mode;
        public RoundState State;
        public float StateTimeLeft;
        public float MapTimeLeft = -1;
        public short RedScore, BlueScore;
        public Team Winner;
        public float RedTimer, BlueTimer;   // KOTH team clocks
        public List<ControlPointState> Points = new List<ControlPointState>();
        public List<FlagState> Flags = new List<FlagState>();
        public byte[] PickupBits = Array.Empty<byte>();
        public byte PickupCount;

        public bool IsPickupActive(int index) =>
            index >= 0 && index < PickupCount && (PickupBits[index >> 3] & (1 << (index & 7))) != 0;

        public void Write(NetWriter w)
        {
            w.WriteByte((byte)Mode); w.WriteByte((byte)State); w.WriteFloat(StateTimeLeft); w.WriteFloat(MapTimeLeft);
            w.WriteShort(RedScore); w.WriteShort(BlueScore); w.WriteByte((byte)Winner);
            if (Mode == GameModeKind.Koth) { w.WriteFloat(RedTimer); w.WriteFloat(BlueTimer); }
            w.WriteByte((byte)Points.Count);
            foreach (var p in Points)
            {
                w.WriteByte((byte)p.Owner); w.WriteByte((byte)p.CappingTeam);
                w.WriteByte((byte)MathUtil.Clamp((int)Math.Round(p.Progress * 255f), 0, 255));
                byte f = 0;
                if (p.LockedForRed) f |= 1;
                if (p.LockedForBlue) f |= 2;
                if (p.Contested) f |= 4;
                w.WriteByte(f); w.WriteByte(p.Cappers);
            }
            w.WriteByte((byte)Flags.Count);
            foreach (var f in Flags)
            {
                w.WriteByte((byte)f.Team); w.WriteByte((byte)f.Status); w.WriteByte(f.CarrierId); w.WriteVec3(f.Position);
                w.WriteUShort((ushort)MathUtil.Clamp((int)(f.ReturnIn * 10f), 0, ushort.MaxValue));
            }
            w.WriteByte(PickupCount);
            w.WriteBytes(PickupBits, 0, (PickupCount + 7) / 8);
        }

        public static GameStateBlock Read(NetReader r)
        {
            var g = new GameStateBlock
            {
                Mode = (GameModeKind)r.ReadByte(), State = (RoundState)r.ReadByte(), StateTimeLeft = r.ReadFloat(), MapTimeLeft = r.ReadFloat(),
                RedScore = r.ReadShort(), BlueScore = r.ReadShort(), Winner = (Team)r.ReadByte(),
            };
            if (g.Mode == GameModeKind.Koth) { g.RedTimer = r.ReadFloat(); g.BlueTimer = r.ReadFloat(); }
            var n = r.ReadByte();
            for (var i = 0; i < n; i++)
            {
                var p = new ControlPointState { Owner = (Team)r.ReadByte(), CappingTeam = (Team)r.ReadByte(), Progress = r.ReadByte() / 255f };
                var f = r.ReadByte();
                p.LockedForRed = (f & 1) != 0; p.LockedForBlue = (f & 2) != 0; p.Contested = (f & 4) != 0;
                p.Cappers = r.ReadByte();
                g.Points.Add(p);
            }
            n = r.ReadByte();
            for (var i = 0; i < n; i++)
                g.Flags.Add(new FlagState { Team = (Team)r.ReadByte(), Status = (FlagStatus)r.ReadByte(), CarrierId = r.ReadByte(), Position = r.ReadVec3(), ReturnIn = r.ReadUShort() / 10f });
            g.PickupCount = r.ReadByte();
            g.PickupBits = r.ReadBytes((g.PickupCount + 7) / 8);
            return g;
        }
    }

    /// <summary>Admin cheats a player has on (see GameServer.Cheats.cs). The server decides; this only tells the client.</summary>
    [Flags]
    public enum Cheats : byte
    {
        None = 0,
        God = 1,
        Fly = 2,
        InfiniteAmmo = 4,
        /// <summary>sv_cheats is on, so admins can use them.</summary>
        Allowed = 8,
    }

    public sealed class LocalStateBlock
    {
        public short Health, MaxHealth;
        public bool Alive;
        public float RespawnIn;
        public byte ActiveSlot;
        public short[] Clip = new short[3];
        public short[] Reserve = new short[3];
        public byte ReloadingMask;
        public uint LastStateSeq;
        public byte BeamTargetId;
        /// <summary>Barrier shield: energy as a fraction of full (0..1), and its state (Broken = forced cooldown).</summary>
        public float ShieldFraction;
        public bool ShieldUp, ShieldBroken, ShieldResist;
        /// <summary>Your heal beam's charge (0..1) and whether it is being used up right now.</summary>
        public float BeamCharge;
        public bool BeamChargeOn;
        /// <summary>What a charged beam (yours or a teammate's) is doing for you: every shot crits / nothing hurts.</summary>
        public bool CritBoosted, Protected;
        public Cheats Cheats;

        public void Write(NetWriter w)
        {
            w.WriteShort(Health); w.WriteShort(MaxHealth); w.WriteBool(Alive); w.WriteFloat(RespawnIn); w.WriteByte(ActiveSlot);
            for (var i = 0; i < 3; i++) { w.WriteShort(Clip[i]); w.WriteShort(Reserve[i]); }
            w.WriteByte(ReloadingMask); w.WriteUInt(LastStateSeq); w.WriteByte(BeamTargetId);
            w.WriteByte((byte)MathUtil.Clamp((int)Math.Round(ShieldFraction * 255f), 0, 255));
            w.WriteByte((byte)((ShieldUp ? 1 : 0) | (ShieldBroken ? 2 : 0) | (ShieldResist ? 4 : 0) | (CritBoosted ? 8 : 0) | (Protected ? 16 : 0) | (BeamChargeOn ? 32 : 0)));
            w.WriteByte((byte)MathUtil.Clamp((int)(BeamCharge * 255f), 0, 255)); // rounded down: 255 means really full
            w.WriteByte((byte)Cheats);
        }

        public static LocalStateBlock Read(NetReader r)
        {
            var l = new LocalStateBlock { Health = r.ReadShort(), MaxHealth = r.ReadShort(), Alive = r.ReadBool(), RespawnIn = r.ReadFloat(), ActiveSlot = r.ReadByte() };
            for (var i = 0; i < 3; i++) { l.Clip[i] = r.ReadShort(); l.Reserve[i] = r.ReadShort(); }
            l.ReloadingMask = r.ReadByte(); l.LastStateSeq = r.ReadUInt(); l.BeamTargetId = r.ReadByte();
            l.ShieldFraction = r.ReadByte() / 255f;
            var s = r.ReadByte();
            l.ShieldUp = (s & 1) != 0; l.ShieldBroken = (s & 2) != 0; l.ShieldResist = (s & 4) != 0; l.CritBoosted = (s & 8) != 0;
            l.Protected = (s & 16) != 0; l.BeamChargeOn = (s & 32) != 0;
            l.BeamCharge = r.ReadByte() / 255f;
            l.Cheats = (Cheats)r.ReadByte();
            return l;
        }
    }

    /// <summary>
    /// One world snapshot. Large snapshots are split into independent parts that each carry the
    /// game state + local block and a subset of players/projectiles, so losing one part never stalls the others.
    /// </summary>
    public sealed class Snapshot
    {
        public uint Tick;
        public float ServerTime;
        public byte Part, PartCount = 1;
        public GameStateBlock Game = new GameStateBlock();
        public LocalStateBlock Local = new LocalStateBlock();
        public List<SnapshotPlayer> Players = new List<SnapshotPlayer>();
        public List<SnapshotProjectile> Projectiles = new List<SnapshotProjectile>();

        public const int PlayerBytes = 1 + 1 + 1 + 1 + 1 + 2 + 1 + 1 + 12 + 6 + 3 * (6 + 4);
        public const int ProjectileBytes = 2 + 1 + 1 + 12 + 6;

        public static void WritePlayer(NetWriter w, SnapshotPlayer p)
        {
            w.WriteByte(p.Id);
            byte flags = (byte)(((byte)p.Team & 3) << 1);
            if (p.Alive) flags |= 1;
            if (p.HasFlag) flags |= 8;
            if (p.Firing) flags |= 16;
            if (p.Grounded) flags |= 32;
            if (p.ShieldUp) flags |= 64;
            if (p.CritBoosted) flags |= 128;
            w.WriteByte(flags); w.WriteByte(p.ClassId); w.WriteByte((byte)(p.ActiveSlot & 0x7f | (p.Protected ? 0x80 : 0))); w.WriteByte(p.WeaponIndex); w.WriteShort(p.Health); w.WriteByte(p.BeamTargetId);
            if (p.ShieldUp) w.WriteByte(p.ShieldWeapon);
            p.Pose.WriteRemote(w);
        }

        public static SnapshotPlayer ReadPlayer(NetReader r)
        {
            var p = new SnapshotPlayer { Id = r.ReadByte() };
            var flags = r.ReadByte();
            p.Alive = (flags & 1) != 0; p.Team = (Team)((flags >> 1) & 3); p.HasFlag = (flags & 8) != 0;
            p.Firing = (flags & 16) != 0; p.Grounded = (flags & 32) != 0; p.ShieldUp = (flags & 64) != 0; p.CritBoosted = (flags & 128) != 0;
            p.ClassId = r.ReadByte();
            var slot = r.ReadByte();
            p.ActiveSlot = (byte)(slot & 0x7f); p.Protected = (slot & 0x80) != 0; p.WeaponIndex = r.ReadByte(); p.Health = r.ReadShort(); p.BeamTargetId = r.ReadByte();
            if (p.ShieldUp) p.ShieldWeapon = r.ReadByte();
            p.Pose = PlayerPose.ReadRemote(r);
            return p;
        }

        public static void WriteProjectile(NetWriter w, SnapshotProjectile p)
        {
            w.WriteUShort(p.Id); w.WriteByte(p.WeaponIndex); w.WriteByte((byte)((byte)p.Team | (p.Crit ? 0x80 : 0))); w.WriteVec3(p.Position); w.WriteVec3Cm(p.Velocity);
        }

        public static SnapshotProjectile ReadProjectile(NetReader r)
        {
            var p = new SnapshotProjectile { Id = r.ReadUShort(), WeaponIndex = r.ReadByte() };
            var team = r.ReadByte();
            p.Team = (Team)(team & 0x7f); p.Crit = (team & 0x80) != 0;
            p.Position = r.ReadVec3(); p.Velocity = r.ReadVec3Cm();
            return p;
        }

        /// <summary>Writes the snapshot body (no message type byte) for the given part range.</summary>
        public void WriteHeaderAndState(NetWriter w, byte part, byte partCount)
        {
            w.WriteUInt(Tick); w.WriteFloat(ServerTime); w.WriteByte(part); w.WriteByte(partCount);
            Game.Write(w);
            Local.Write(w);
        }

        public static Snapshot Read(NetReader r)
        {
            var s = new Snapshot { Tick = r.ReadUInt(), ServerTime = r.ReadFloat(), Part = r.ReadByte(), PartCount = r.ReadByte() };
            s.Game = GameStateBlock.Read(r);
            s.Local = LocalStateBlock.Read(r);
            var np = r.ReadByte();
            for (var i = 0; i < np; i++) s.Players.Add(ReadPlayer(r));
            var nj = r.ReadByte();
            for (var i = 0; i < nj; i++) s.Projectiles.Add(ReadProjectile(r));
            return s;
        }

        /// <summary>
        /// Serializes into one or more payloads, each at most <paramref name="maxBytes"/> (best effort).
        /// Each payload starts with the snapshot header (caller prepends the message type).
        /// </summary>
        public List<byte[]> Serialize(int maxBytes, byte messageTypePrefix)
        {
            var head = new NetWriter(256);
            WriteHeaderAndState(head, 0, 1);
            var headerBytes = 1 + head.Length + 2;
            var budget = Math.Max(256, maxBytes - headerBytes);
            var parts = new List<(int p0, int p1, int j0, int j1)>();
            int pi = 0, ji = 0;
            while (pi < Players.Count || ji < Projectiles.Count || parts.Count == 0)
            {
                int used = 0, p0 = pi, j0 = ji;
                while (pi < Players.Count && pi - p0 < 255 && used + PlayerBytes <= budget) { used += PlayerBytes; pi++; }
                while (ji < Projectiles.Count && ji - j0 < 255 && used + ProjectileBytes <= budget) { used += ProjectileBytes; ji++; }
                if (pi == p0 && ji == j0 && (pi < Players.Count || ji < Projectiles.Count))
                {
                    // Budget too small for even one record; force progress.
                    if (pi < Players.Count) pi++; else ji++;
                }
                parts.Add((p0, pi, j0, ji));
                if (parts.Count >= 32) break;
            }
            var result = new List<byte[]>(parts.Count);
            for (var k = 0; k < parts.Count; k++)
            {
                var (p0, p1, j0, j1) = parts[k];
                var w = new NetWriter(maxBytes + 64);
                w.WriteByte(messageTypePrefix);
                WriteHeaderAndState(w, (byte)k, (byte)parts.Count);
                w.WriteByte((byte)(p1 - p0));
                for (var i = p0; i < p1; i++) WritePlayer(w, Players[i]);
                w.WriteByte((byte)(j1 - j0));
                for (var i = j0; i < j1; i++) WriteProjectile(w, Projectiles[i]);
                result.Add(w.ToArray());
            }
            return result;
        }
    }
}
