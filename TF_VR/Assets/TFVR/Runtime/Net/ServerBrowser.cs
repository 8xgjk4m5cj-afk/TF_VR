using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using TFVR.Shared.Net;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>
    /// Finds servers the way the Source server browser does: LAN broadcast of A2S_INFO on ports 27015-27020,
    /// a master-server list for the Internet tab, and direct A2S queries for favorites/history.
    /// Non-blocking, polled each frame.
    /// </summary>
    public sealed class ServerBrowser : IDisposable
    {
        public enum Source { Lan, Internet, Favorites, History }

        public readonly List<ServerInfo> Results = new List<ServerInfo>();
        public bool Busy => Time.realtimeSinceStartup < busyUntil;
        public string Status = "";
        public Source Current { get; private set; }

        private Socket socket;
        private readonly Dictionary<string, float> sentAt = new Dictionary<string, float>();
        private float busyUntil;
        private readonly byte[] buffer = new byte[2048];

        private void EnsureSocket()
        {
            if (socket != null) return;
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { Blocking = false, EnableBroadcast = true };
            socket.Bind(new IPEndPoint(IPAddress.Any, 0));
        }

        public void Refresh(Source source, AppSettings settings)
        {
            Current = source;
            Results.Clear();
            sentAt.Clear();
            try
            {
                EnsureSocket();
                busyUntil = Time.realtimeSinceStartup + 2.5f;
                switch (source)
                {
                    case Source.Lan:
                        Status = "Searching your local network...";
                        for (var port = Protocol.DefaultPort; port <= Protocol.DefaultPort + 5; port++)
                            Query(new IPEndPoint(IPAddress.Broadcast, port));
                        Query(new IPEndPoint(IPAddress.Loopback, Protocol.DefaultPort));
                        break;
                    case Source.Internet:
                        var masters = (settings.MasterServers ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        if (masters.Length == 0) { Status = "No master server set. Add one in Settings > Network (see docs/SERVER.md)."; busyUntil = 0; return; }
                        Status = "Asking the master server...";
                        foreach (var m in masters)
                            if (ClientPaths.TryParseAddress(m, out var h, out var p))
                            {
                                var ep = Resolve(h, p == Protocol.DefaultPort ? Protocol.DefaultMasterPort : p);
                                if (ep != null) Send(ServerQuery.BuildListRequest(""), ep);
                            }
                        break;
                    case Source.Favorites:
                    case Source.History:
                        var list = source == Source.Favorites ? settings.Favorites : settings.History;
                        Status = list.Count == 0 ? (source == Source.Favorites ? "No favorites yet." : "No recent servers yet.") : "Querying...";
                        foreach (var a in list)
                            if (ClientPaths.TryParseAddress(a, out var h, out var p))
                            {
                                var ep = Resolve(h, p);
                                if (ep != null) Query(ep);
                            }
                        break;
                }
            }
            catch (Exception e)
            {
                Status = "Network error: " + e.Message;
                busyUntil = 0;
            }
        }

        private static IPEndPoint Resolve(string host, int port)
        {
            try
            {
                if (IPAddress.TryParse(host, out var ip)) return new IPEndPoint(ip, port);
                var addr = Dns.GetHostAddresses(host).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                return addr != null ? new IPEndPoint(addr, port) : null;
            }
            catch { return null; }
        }

        private void Query(IPEndPoint ep, int challenge = -1)
        {
            if (challenge == -1) sentAt[ep.Port + "|" + ep.Address] = Time.realtimeSinceStartup;
            Send(ServerQuery.BuildInfoRequest(challenge), ep);
        }

        private void Send(byte[] data, IPEndPoint ep)
        {
            try { socket.SendTo(data, ep); } catch (SocketException) { }
        }

        public void Update()
        {
            if (socket == null) return;
            try
            {
                while (socket.Available > 0)
                {
                    EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    var n = socket.ReceiveFrom(buffer, ref remote);
                    var from = (IPEndPoint)remote;
                    if (!ServerQuery.IsQueryPacket(buffer, n)) continue;
                    switch (buffer[4])
                    {
                        case ServerQuery.S2C_CHALLENGE:
                            Query(from, BitConverter.ToInt32(buffer, 5));
                            break;
                        case ServerQuery.S2A_INFO:
                            var info = ServerQuery.ParseInfoReply(buffer, n);
                            if (info == null || info.Folder != Protocol.GameFolder) break;
                            var key = from.Port + "|" + from.Address;
                            var sent = sentAt.TryGetValue(key, out var t) ? t : -1;
                            if (sent < 0)
                            {
                                // Broadcast replies come from the real address; use the broadcast send time.
                                var bkey = from.Port + "|" + IPAddress.Broadcast;
                                sent = sentAt.TryGetValue(bkey, out var bt) ? bt : Time.realtimeSinceStartup;
                            }
                            info.EndPoint = new IPEndPoint(from.Address, info.GamePort);
                            info.PingMs = Mathf.RoundToInt((Time.realtimeSinceStartup - sent) * 1000f);
                            Results.RemoveAll(r => r.EndPoint.Equals(info.EndPoint));
                            Results.Add(info);
                            Status = $"{Results.Count} server(s)";
                            break;
                        case ServerQuery.M_LIST_REPLY:
                            foreach (var ep in ServerQuery.ParseListReply(buffer, n)) Query(ep);
                            busyUntil = Time.realtimeSinceStartup + 2f;
                            break;
                    }
                }
            }
            catch (SocketException) { }
            catch (NetFormatException) { }
            if (!Busy && Results.Count == 0 && Status.EndsWith("...")) Status = Current == Source.Lan ? "No servers found on your network." : "No servers responded.";
        }

        public void Dispose()
        {
            try { socket?.Close(); } catch { }
            socket = null;
        }
    }
}
