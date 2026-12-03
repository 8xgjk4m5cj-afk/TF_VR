// Master server: the "Internet" tab of the server browser, modelled on Valve's master servers.
// Game servers heartbeat every 60s; the master verifies each one with an A2S_INFO query before listing it;
// clients request the list, then query every server directly for details and ping.
// Run one with:  TFVR_Server -master   (UDP 27010 by default)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using TFVR.Shared.Net;

namespace TFVR.Server.Net
{
    public sealed class MasterServer : IDisposable
    {
        private sealed class Entry
        {
            public IPEndPoint GameEndPoint;
            public DateTime LastHeartbeat;
            public bool Verified;
            public int PendingChallenge = -1;
            public string LastName = "";
        }

        public readonly int Port;
        public TimeSpan Expiry = TimeSpan.FromMinutes(5);
        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        private readonly object gate = new object();
        private Socket socket;
        private Thread thread;
        private volatile bool running;

        public MasterServer(int port = Protocol.DefaultMasterPort) { Port = port; }

        public int Count { get { lock (gate) return entries.Values.Count(e => e.Verified); } }

        public void Start()
        {
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Bind(new IPEndPoint(IPAddress.Any, Port));
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "TFVR Master" };
            thread.Start();
            ServerLog.Info($"Master server listening on UDP {Port}");
        }

        public void Dispose()
        {
            running = false;
            try { socket?.Close(); } catch { }
        }

        public List<string> Describe()
        {
            lock (gate)
                return entries.Values.OrderBy(e => e.GameEndPoint.ToString())
                    .Select(e => $"{e.GameEndPoint,-22} {(e.Verified ? "ok " : "...")} {e.LastName}  (heartbeat {(DateTime.UtcNow - e.LastHeartbeat).TotalSeconds:0}s ago)").ToList();
        }

        private void Loop()
        {
            var buffer = new byte[2048];
            EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
            var lastPrune = DateTime.UtcNow;
            socket.ReceiveTimeout = 1000;
            while (running)
            {
                int len;
                try { len = socket.ReceiveFrom(buffer, ref remote); }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.TimedOut || e.SocketErrorCode == SocketError.WouldBlock || e.SocketErrorCode == SocketError.ConnectionReset) { len = 0; }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { if (!running) break; len = 0; }

                if (len > 0)
                {
                    try { Handle(buffer, len, (IPEndPoint)remote); }
                    catch (NetFormatException) { }
                    catch (Exception e) { ServerLog.Debug("master: " + e.Message); }
                }
                if ((DateTime.UtcNow - lastPrune).TotalSeconds > 10) { Prune(); lastPrune = DateTime.UtcNow; }
            }
        }

        private void Send(byte[] data, IPEndPoint to)
        {
            try { socket.SendTo(data, to); } catch { }
        }

        private void Handle(byte[] buffer, int len, IPEndPoint from)
        {
            if (!ServerQuery.IsQueryPacket(buffer, len)) return;
            var r = new NetReader(buffer, 0, len);
            r.ReadUInt();
            var kind = r.ReadByte();
            switch (kind)
            {
                case ServerQuery.M_HEARTBEAT:
                {
                    r.ReadUShort(); // protocol version
                    var gamePort = r.ReadUShort();
                    var game = new IPEndPoint(from.Address, gamePort);
                    lock (gate)
                    {
                        var key = game.ToString();
                        if (!entries.TryGetValue(key, out var e))
                        {
                            if (entries.Count >= 5000) return;
                            entries[key] = e = new Entry { GameEndPoint = game };
                            ServerLog.Info($"master: new server {game}");
                        }
                        e.LastHeartbeat = DateTime.UtcNow;
                    }
                    var ack = new NetWriter(8);
                    ack.WriteUInt(ServerQuery.Header); ack.WriteByte(ServerQuery.M_HEARTBEAT_ACK);
                    Send(ack.ToArray(), from);
                    // Verify the server really answers queries on its game port before listing it.
                    Send(ServerQuery.BuildInfoRequest(), game);
                    break;
                }
                case ServerQuery.S2C_CHALLENGE:
                {
                    var challenge = r.ReadInt();
                    Send(ServerQuery.BuildInfoRequest(challenge), from);
                    break;
                }
                case ServerQuery.S2A_INFO:
                {
                    var info = ServerQuery.ParseInfoReply(buffer, len);
                    if (info == null || info.Folder != Protocol.GameFolder) return;
                    lock (gate)
                    {
                        if (entries.TryGetValue(from.ToString(), out var e))
                        {
                            if (!e.Verified) ServerLog.Info($"master: verified {from} \"{info.Name}\"");
                            e.Verified = true;
                            e.LastName = info.Name;
                        }
                    }
                    break;
                }
                case ServerQuery.M_LIST_REQUEST:
                {
                    List<IPEndPoint> list;
                    lock (gate) list = entries.Values.Where(e => e.Verified).Select(e => e.GameEndPoint).ToList();
                    foreach (var packet in ServerQuery.BuildListReplies(list)) Send(packet, from);
                    break;
                }
            }
        }

        private void Prune()
        {
            lock (gate)
            {
                var dead = entries.Where(kv => DateTime.UtcNow - kv.Value.LastHeartbeat > Expiry).Select(kv => kv.Key).ToList();
                foreach (var k in dead) { entries.Remove(k); ServerLog.Info($"master: server {k} timed out"); }
            }
        }
    }
}
