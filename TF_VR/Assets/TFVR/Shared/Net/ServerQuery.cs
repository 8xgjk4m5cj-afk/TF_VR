// Source-engine compatible server queries (A2S_INFO / A2S_PLAYER / A2S_RULES with challenge),
// plus the TF_VR master-server list protocol. Using the Source formats means generic tools
// (server trackers, qstat-style scanners) can also see TF_VR servers.
// Reference: https://developer.valvesoftware.com/wiki/Server_queries
using System;
using System.Collections.Generic;
using System.Net;

namespace TFVR.Shared.Net
{
    public sealed class ServerInfo
    {
        public byte ProtocolByte = 17;
        public string Name = "";
        public string Map = "";
        public string Folder = Protocol.GameFolder;
        public string Game = Protocol.GameName;
        public short AppId;
        public byte Players;
        public byte MaxPlayers;
        public byte Bots;
        public char ServerType = 'd';   // d = dedicated, l = listen
        public char Environment = 'w';  // w = windows, l = linux, m = mac
        public bool Password;
        public bool Vac;
        public string Version = Protocol.GameVersion;
        public ushort GamePort = Protocol.DefaultPort;
        public string Keywords = "";

        // Not on the wire: filled in by the browser.
        public IPEndPoint EndPoint;
        public int PingMs = -1;
        public string Mode => Tag("mode") ?? "";
        public int ProtocolVersion => int.TryParse(Tag("p"), out var p) ? p : 0;

        public string Tag(string key)
        {
            foreach (var part in (Keywords ?? "").Split(','))
            {
                var kv = part.Split(':');
                if (kv.Length == 2 && kv[0] == key) return kv[1];
            }
            return null;
        }
    }

    public sealed class QueryPlayer
    {
        public byte Index;
        public string Name = "";
        public int Score;
        public float Duration;
    }

    public static class ServerQuery
    {
        public const uint Header = 0xFFFFFFFF;
        public const byte A2S_INFO = 0x54;            // 'T'
        public const byte A2S_PLAYER = 0x55;          // 'U'
        public const byte A2S_RULES = 0x56;           // 'V'
        public const byte S2C_CHALLENGE = 0x41;       // 'A'
        public const byte S2A_INFO = 0x49;            // 'I'
        public const byte S2A_PLAYER = 0x44;          // 'D'
        public const byte S2A_RULES = 0x45;           // 'E'
        public const string InfoPayload = "Source Engine Query";

        // Master server protocol (TF_VR specific, Valve-like shape).
        public const byte M_HEARTBEAT = 0x71;         // 'q' server -> master
        public const byte M_LIST_REQUEST = 0x31;      // '1' client -> master
        public const byte M_LIST_REPLY = 0x66;        // 'f' master -> client
        public const byte M_HEARTBEAT_ACK = 0x6A;     // 'j'

        public static bool IsQueryPacket(byte[] data, int length) =>
            length >= 5 && data[0] == 0xFF && data[1] == 0xFF && data[2] == 0xFF && data[3] == 0xFF;

        public static byte[] BuildInfoRequest(int challenge = -1)
        {
            var w = new NetWriter(32);
            w.WriteUInt(Header); w.WriteByte(A2S_INFO); w.WriteCString(InfoPayload);
            if (challenge != -1) w.WriteInt(challenge);
            return w.ToArray();
        }

        public static byte[] BuildChallengeRequest(byte type, int challenge = -1)
        {
            var w = new NetWriter(16);
            w.WriteUInt(Header); w.WriteByte(type); w.WriteInt(challenge);
            return w.ToArray();
        }

        public static byte[] BuildChallengeReply(int challenge)
        {
            var w = new NetWriter(16);
            w.WriteUInt(Header); w.WriteByte(S2C_CHALLENGE); w.WriteInt(challenge);
            return w.ToArray();
        }

        public static byte[] BuildInfoReply(ServerInfo info)
        {
            var w = new NetWriter(256);
            w.WriteUInt(Header); w.WriteByte(S2A_INFO); w.WriteByte(info.ProtocolByte);
            w.WriteCString(info.Name); w.WriteCString(info.Map); w.WriteCString(info.Folder); w.WriteCString(info.Game);
            w.WriteShort(info.AppId); w.WriteByte(info.Players); w.WriteByte(info.MaxPlayers); w.WriteByte(info.Bots);
            w.WriteByte((byte)info.ServerType); w.WriteByte((byte)info.Environment);
            w.WriteBool(info.Password); w.WriteBool(info.Vac); w.WriteCString(info.Version);
            // Extra Data Flag: 0x80 = game port, 0x20 = keywords
            w.WriteByte(0x80 | 0x20);
            w.WriteUShort(info.GamePort);
            w.WriteCString(info.Keywords);
            return w.ToArray();
        }

        public static ServerInfo ParseInfoReply(byte[] data, int length)
        {
            var r = new NetReader(data, 0, length);
            if (r.ReadUInt() != Header || r.ReadByte() != S2A_INFO) return null;
            var info = new ServerInfo
            {
                ProtocolByte = r.ReadByte(), Name = r.ReadCString(), Map = r.ReadCString(), Folder = r.ReadCString(), Game = r.ReadCString(),
                AppId = r.ReadShort(), Players = r.ReadByte(), MaxPlayers = r.ReadByte(), Bots = r.ReadByte(),
                ServerType = (char)r.ReadByte(), Environment = (char)r.ReadByte(), Password = r.ReadBool(), Vac = r.ReadBool(),
                Version = r.ReadCString(),
            };
            if (!r.AtEnd)
            {
                var edf = r.ReadByte();
                if ((edf & 0x80) != 0) info.GamePort = r.ReadUShort();
                if ((edf & 0x10) != 0) r.ReadULong();
                if ((edf & 0x40) != 0) { r.ReadUShort(); r.ReadCString(); }
                if ((edf & 0x20) != 0) info.Keywords = r.ReadCString();
            }
            return info;
        }

        public static byte[] BuildPlayerReply(IList<QueryPlayer> players)
        {
            var w = new NetWriter(64 + players.Count * 32);
            w.WriteUInt(Header); w.WriteByte(S2A_PLAYER); w.WriteByte((byte)Math.Min(players.Count, 255));
            for (var i = 0; i < players.Count && i < 255; i++)
            {
                w.WriteByte(players[i].Index); w.WriteCString(players[i].Name); w.WriteInt(players[i].Score); w.WriteFloat(players[i].Duration);
            }
            return w.ToArray();
        }

        public static List<QueryPlayer> ParsePlayerReply(byte[] data, int length)
        {
            var r = new NetReader(data, 0, length);
            var list = new List<QueryPlayer>();
            if (r.ReadUInt() != Header || r.ReadByte() != S2A_PLAYER) return list;
            var n = r.ReadByte();
            for (var i = 0; i < n; i++)
                list.Add(new QueryPlayer { Index = r.ReadByte(), Name = r.ReadCString(), Score = r.ReadInt(), Duration = r.ReadFloat() });
            return list;
        }

        public static byte[] BuildRulesReply(IList<KeyValuePair<string, string>> rules)
        {
            var w = new NetWriter(256);
            w.WriteUInt(Header); w.WriteByte(S2A_RULES); w.WriteShort((short)rules.Count);
            foreach (var kv in rules) { w.WriteCString(kv.Key); w.WriteCString(kv.Value); }
            return w.ToArray();
        }

        public static List<KeyValuePair<string, string>> ParseRulesReply(byte[] data, int length)
        {
            var r = new NetReader(data, 0, length);
            var list = new List<KeyValuePair<string, string>>();
            if (r.ReadUInt() != Header || r.ReadByte() != S2A_RULES) return list;
            var n = r.ReadShort();
            for (var i = 0; i < n && !r.AtEnd; i++) list.Add(new KeyValuePair<string, string>(r.ReadCString(), r.ReadCString()));
            return list;
        }

        // ---- master server

        public static byte[] BuildHeartbeat(ushort gamePort, string serverToken)
        {
            var w = new NetWriter(64);
            w.WriteUInt(Header); w.WriteByte(M_HEARTBEAT); w.WriteUShort(Protocol.Version); w.WriteUShort(gamePort); w.WriteCString(serverToken ?? "");
            return w.ToArray();
        }

        public static byte[] BuildListRequest(string filter)
        {
            var w = new NetWriter(64);
            w.WriteUInt(Header); w.WriteByte(M_LIST_REQUEST); w.WriteUShort(Protocol.Version); w.WriteCString(filter ?? "");
            return w.ToArray();
        }

        public static List<byte[]> BuildListReplies(IList<IPEndPoint> servers)
        {
            const int perPacket = 180; // 6 bytes each -> ~1.1KB per packet
            var packets = new List<byte[]>();
            for (var start = 0; start < servers.Count || packets.Count == 0; start += perPacket)
            {
                var count = Math.Max(0, Math.Min(perPacket, servers.Count - start));
                var w = new NetWriter(16 + count * 6);
                w.WriteUInt(Header); w.WriteByte(M_LIST_REPLY); w.WriteUShort((ushort)count);
                for (var i = 0; i < count; i++)
                {
                    var ep = servers[start + i];
                    var bytes = ep.Address.MapToIPv4().GetAddressBytes();
                    w.WriteBytes(bytes, 0, 4);
                    w.WriteByte((byte)(ep.Port >> 8)); w.WriteByte((byte)ep.Port); // network order like Valve
                }
                packets.Add(w.ToArray());
                if (count == 0) break;
            }
            return packets;
        }

        public static List<IPEndPoint> ParseListReply(byte[] data, int length)
        {
            var r = new NetReader(data, 0, length);
            var list = new List<IPEndPoint>();
            if (r.ReadUInt() != Header || r.ReadByte() != M_LIST_REPLY) return list;
            var n = r.ReadUShort();
            for (var i = 0; i < n; i++)
            {
                var ip = new IPAddress(r.ReadBytes(4));
                var port = (r.ReadByte() << 8) | r.ReadByte();
                list.Add(new IPEndPoint(ip, port));
            }
            return list;
        }
    }
}
