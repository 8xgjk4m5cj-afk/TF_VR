// Socket layer for the game server. Runs I/O on background threads and hands everything to the
// game thread through a single concurrent queue, so game logic stays single-threaded.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using TFVR.Shared.Net;

namespace TFVR.Server.Net
{
    public enum NetEventKind { ClientConnected, ClientMessage, ClientDisconnected, UdpBind, UdpState, RconAuth, RconCommand }

    public sealed class NetEvent
    {
        public NetEventKind Kind;
        public ClientConnection Conn;
        public RconConnection Rcon;
        public byte Type;
        public byte[] Payload;
        public string Text;
        public int RequestId;
        public IPEndPoint EndPoint;
        public byte ClientId;
        public uint Secret;
        public ClientStateMsg State;
    }

    /// <summary>Snapshot of public server info, published by the game thread for the query responder.</summary>
    public sealed class PublishedInfo
    {
        public ServerInfo Info = new ServerInfo();
        public List<QueryPlayer> Players = new List<QueryPlayer>();
        public List<KeyValuePair<string, string>> Rules = new List<KeyValuePair<string, string>>();
    }

    public sealed class NetServer : IDisposable
    {
        public readonly int Port;
        public readonly ConcurrentQueue<NetEvent> Events = new ConcurrentQueue<NetEvent>();
        public volatile PublishedInfo Published = new PublishedInfo();
        public int MaxPendingPerAddress = 6;

        private TcpListener listener;
        private Socket udp;
        private Thread udpThread;
        private CancellationTokenSource cts;
        private int nextConnId;
        private readonly ConcurrentDictionary<string, int> perAddress = new ConcurrentDictionary<string, int>();
        private readonly byte[] challengeKey = new byte[16];
        private long bytesIn, bytesOut;

        public long BytesIn => Interlocked.Read(ref bytesIn);
        public long BytesOut => Interlocked.Read(ref bytesOut);
        public bool Running => cts != null && !cts.IsCancellationRequested;

        public NetServer(int port)
        {
            Port = port;
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(challengeKey);
        }

        public void Start(IPAddress bindAddress = null)
        {
            bindAddress ??= IPAddress.Any;
            cts = new CancellationTokenSource();

            listener = new TcpListener(bindAddress, Port);
            listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, false);
            listener.Start(64);

            udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            udp.ReceiveBufferSize = 1 << 20;
            udp.SendBufferSize = 1 << 20;
            DisableUdpConnReset(udp);
            udp.Bind(new IPEndPoint(bindAddress, Port));

            Task.Run(() => AcceptLoop(cts.Token));
            udpThread = new Thread(UdpLoop) { IsBackground = true, Name = "TFVR UDP" };
            udpThread.Start();
        }

        public void Stop()
        {
            if (cts == null || cts.IsCancellationRequested) return;
            cts.Cancel();
            try { listener?.Stop(); } catch { }
            // Closing a socket does not reliably wake a thread blocked in ReceiveFrom on macOS/Linux,
            // so the UDP loop polls with a timeout; wait for it to notice, then close.
            udpThread?.Join(1500);
            try { udp?.Close(); } catch { }
        }

        public void Dispose() => Stop();

        /// <summary>On Windows an ICMP "port unreachable" makes the next ReceiveFrom throw; turn that off.</summary>
        private static void DisableUdpConnReset(Socket s)
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
            try
            {
                const int SIO_UDP_CONNRESET = -1744830452;
                s.IOControl(SIO_UDP_CONNRESET, new byte[] { 0 }, null);
            }
            catch { /* not fatal */ }
        }

        public void SendUdp(byte[] data, IPEndPoint to)
        {
            if (to == null || udp == null) return;
            try
            {
                udp.SendTo(data, to);
                Interlocked.Add(ref bytesOut, data.Length);
            }
            catch (ObjectDisposedException) { }
            catch (SocketException) { }
        }

        private async Task AcceptLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync().ConfigureAwait(false); }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { if (token.IsCancellationRequested) break; continue; }
                catch (InvalidOperationException) { break; }

                var address = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";
                var count = perAddress.AddOrUpdate(address, 1, (_, c) => c + 1);
                if (count > MaxPendingPerAddress)
                {
                    perAddress.AddOrUpdate(address, 0, (_, c) => Math.Max(0, c - 1));
                    try { client.Close(); } catch { }
                    continue;
                }
                client.NoDelay = true;
                _ = Task.Run(() => HandleTcpClient(client, address, token));
            }
        }

        private async Task HandleTcpClient(TcpClient client, string address, CancellationToken token)
        {
            try
            {
                var stream = client.GetStream();
                var head = new byte[4];
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(8));
                    if (!await ReadExactAsync(stream, head, 4, timeout.Token).ConfigureAwait(false)) { client.Close(); return; }
                }

                if (head[0] == Protocol.TcpMagic[0] && head[1] == Protocol.TcpMagic[1] && head[2] == Protocol.TcpMagic[2] && head[3] == Protocol.TcpMagic[3])
                {
                    var conn = new ClientConnection(this, Interlocked.Increment(ref nextConnId), client, address);
                    await conn.Run(token).ConfigureAwait(false);
                }
                else
                {
                    // Not our magic: treat as a Source RCON client (first 4 bytes are the packet size).
                    var rcon = new RconConnection(this, client, address);
                    await rcon.Run(BitConverter.ToInt32(head, 0), token).ConfigureAwait(false);
                }
            }
            catch (Exception e) when (e is System.IO.IOException || e is SocketException || e is ObjectDisposedException || e is OperationCanceledException) { }
            catch (Exception e) { ServerLog.Warn($"Connection from {address} failed: {e.Message}"); }
            finally
            {
                perAddress.AddOrUpdate(address, 0, (_, c) => Math.Max(0, c - 1));
                try { client.Close(); } catch { }
            }
        }

        internal static async Task<bool> ReadExactAsync(NetworkStream stream, byte[] buffer, int count, CancellationToken token)
        {
            var read = 0;
            while (read < count)
            {
                var n = await stream.ReadAsync(buffer, read, count - read, token).ConfigureAwait(false);
                if (n <= 0) return false;
                read += n;
            }
            return true;
        }

        internal void CountIn(int n) => Interlocked.Add(ref bytesIn, n);
        internal void CountOut(int n) => Interlocked.Add(ref bytesOut, n);

        // ------------------------------------------------------------------ UDP

        private void UdpLoop()
        {
            var buffer = new byte[2048];
            EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
            udp.ReceiveTimeout = 250;
            while (cts != null && !cts.IsCancellationRequested)
            {
                int len;
                try { len = udp.ReceiveFrom(buffer, ref remote); }
                catch (ObjectDisposedException) { break; }
                catch (SocketException e)
                {
                    if (cts.IsCancellationRequested) break;
                    if (e.SocketErrorCode == SocketError.TimedOut || e.SocketErrorCode == SocketError.WouldBlock) continue;
                    if (e.SocketErrorCode == SocketError.ConnectionReset || e.SocketErrorCode == SocketError.MessageSize) continue;
                    if (e.SocketErrorCode == SocketError.Interrupted || e.SocketErrorCode == SocketError.OperationAborted) break;
                    continue;
                }
                if (len <= 0) continue;
                Interlocked.Add(ref bytesIn, len);
                var from = (IPEndPoint)remote;
                try
                {
                    if (ServerQuery.IsQueryPacket(buffer, len)) HandleQuery(buffer, len, from);
                    else HandleGameUdp(buffer, len, from);
                }
                catch (NetFormatException) { /* malformed packet: drop */ }
                catch (Exception e) { ServerLog.Debug("UDP packet error: " + e.Message); }
            }
        }

        private void HandleGameUdp(byte[] buffer, int len, IPEndPoint from)
        {
            var r = new NetReader(buffer, 0, len);
            var type = (UdpMsg)r.ReadByte();
            var clientId = r.ReadByte();
            var secret = r.ReadUInt();
            var endpoint = new IPEndPoint(from.Address, from.Port);
            switch (type)
            {
                case UdpMsg.Bind:
                    Events.Enqueue(new NetEvent { Kind = NetEventKind.UdpBind, ClientId = clientId, Secret = secret, EndPoint = endpoint });
                    break;
                case UdpMsg.State:
                    var state = ClientStateMsg.Read(r);
                    Events.Enqueue(new NetEvent { Kind = NetEventKind.UdpState, ClientId = clientId, Secret = secret, EndPoint = endpoint, State = state });
                    break;
            }
        }

        private int Challenge(IPEndPoint from, long window)
        {
            using (var h = new HMACSHA256(challengeKey))
            {
                var data = System.Text.Encoding.ASCII.GetBytes(from.Address + "|" + window);
                var mac = h.ComputeHash(data);
                return BitConverter.ToInt32(mac, 0) & 0x7FFFFFFF;
            }
        }

        private bool ValidChallenge(IPEndPoint from, int challenge)
        {
            var window = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute;
            return challenge == Challenge(from, window) || challenge == Challenge(from, window - 1);
        }

        private int CurrentChallenge(IPEndPoint from) => Challenge(from, DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute);

        private void HandleQuery(byte[] buffer, int len, IPEndPoint from)
        {
            var r = new NetReader(buffer, 0, len);
            r.ReadUInt();
            var kind = r.ReadByte();
            var published = Published;
            switch (kind)
            {
                case ServerQuery.A2S_INFO:
                {
                    var payload = r.ReadCString();
                    if (payload != ServerQuery.InfoPayload) return;
                    var challenge = r.Remaining >= 4 ? r.ReadInt() : -1;
                    // Answer with a challenge first (anti-reflection, same as modern Source servers).
                    if (challenge == -1 || !ValidChallenge(from, challenge)) { SendUdp(ServerQuery.BuildChallengeReply(CurrentChallenge(from)), from); return; }
                    SendUdp(ServerQuery.BuildInfoReply(published.Info), from);
                    break;
                }
                case ServerQuery.A2S_PLAYER:
                case ServerQuery.A2S_RULES:
                {
                    var challenge = r.Remaining >= 4 ? r.ReadInt() : -1;
                    if (challenge == -1 || !ValidChallenge(from, challenge)) { SendUdp(ServerQuery.BuildChallengeReply(CurrentChallenge(from)), from); return; }
                    SendUdp(kind == ServerQuery.A2S_PLAYER ? ServerQuery.BuildPlayerReply(published.Players) : ServerQuery.BuildRulesReply(published.Rules), from);
                    break;
                }
                case ServerQuery.M_HEARTBEAT_ACK:
                    ServerLog.Debug($"Master server {from} acknowledged heartbeat");
                    break;
            }
        }
    }

    /// <summary>One game client's TCP connection. Reading/writing happen on pool threads.</summary>
    public sealed class ClientConnection
    {
        public readonly int ConnId;
        public readonly string Address;
        public readonly IPAddress RemoteAddress;
        public byte PlayerId;
        public uint UdpSecret;
        public IPEndPoint UdpEndPoint;
        public bool UseTcpForSnapshots;
        public ushort ProtocolVersion;

        private readonly NetServer server;
        private readonly TcpClient client;
        private NetworkStream stream;
        private readonly ConcurrentQueue<byte[]> sendQueue = new ConcurrentQueue<byte[]>();
        private readonly SemaphoreSlim sendSignal = new SemaphoreSlim(0);
        private long queuedBytes;
        private int closed;
        private string closeReason = "Disconnected";

        public bool IsClosed => Volatile.Read(ref closed) != 0;
        public long QueuedBytes => Interlocked.Read(ref queuedBytes);

        public ClientConnection(NetServer server, int id, TcpClient client, string address)
        {
            this.server = server;
            ConnId = id;
            this.client = client;
            Address = address;
            RemoteAddress = (client.Client.RemoteEndPoint as IPEndPoint)?.Address ?? IPAddress.None;
        }

        public async Task Run(CancellationToken token)
        {
            stream = client.GetStream();
            var ver = new byte[2];
            if (!await NetServer.ReadExactAsync(stream, ver, 2, token).ConfigureAwait(false)) return;
            ProtocolVersion = (ushort)(ver[0] | (ver[1] << 8));
            server.Events.Enqueue(new NetEvent { Kind = NetEventKind.ClientConnected, Conn = this });
            var writer = Task.Run(() => WriteLoop(token));
            try
            {
                var header = new byte[4];
                while (!IsClosed && !token.IsCancellationRequested)
                {
                    if (!await NetServer.ReadExactAsync(stream, header, 4, token).ConfigureAwait(false)) break;
                    var len = BitConverter.ToInt32(header, 0);
                    if (len < 1 || len > Protocol.MaxClientFrame) { Close("Protocol error (bad frame size)"); break; }
                    var body = new byte[len];
                    if (!await NetServer.ReadExactAsync(stream, body, len, token).ConfigureAwait(false)) break;
                    server.CountIn(len + 4);
                    var payload = new byte[len - 1];
                    Buffer.BlockCopy(body, 1, payload, 0, len - 1);
                    server.Events.Enqueue(new NetEvent { Kind = NetEventKind.ClientMessage, Conn = this, Type = body[0], Payload = payload });
                }
            }
            catch (Exception e) when (e is System.IO.IOException || e is SocketException || e is ObjectDisposedException || e is OperationCanceledException)
            {
                if (!IsClosed) closeReason = "Connection lost";
            }
            finally
            {
                Close(closeReason);
                sendSignal.Release();
                await writer.ConfigureAwait(false);
                server.Events.Enqueue(new NetEvent { Kind = NetEventKind.ClientDisconnected, Conn = this, Text = closeReason });
            }
        }

        public void Send(byte[] frame)
        {
            if (IsClosed || frame == null) return;
            if (Interlocked.Add(ref queuedBytes, frame.Length) > 8 * 1024 * 1024)
            {
                Close("Send buffer overflow (client not reading)");
                return;
            }
            sendQueue.Enqueue(frame);
            sendSignal.Release();
        }

        // The only code that writes to the stream. On close it flushes what is queued (e.g. a kick reason) and shuts down.
        private async Task WriteLoop(CancellationToken token)
        {
            try
            {
                while (true)
                {
                    await sendSignal.WaitAsync(token).ConfigureAwait(false);
                    while (sendQueue.TryDequeue(out var frame))
                    {
                        await stream.WriteAsync(frame, 0, frame.Length, token).ConfigureAwait(false);
                        Interlocked.Add(ref queuedBytes, -frame.Length);
                        server.CountOut(frame.Length);
                    }
                    if (IsClosed) break;
                }
                await stream.FlushAsync(token).ConfigureAwait(false);
            }
            catch (Exception) { Close("Connection lost"); }
            finally
            {
                try { client.Client.Shutdown(SocketShutdown.Both); } catch { }
                try { client.Close(); } catch { }
            }
        }

        /// <summary>Marks the connection closed. The writer flushes queued frames first (best effort, 2s max).</summary>
        public void Close(string reason)
        {
            if (Interlocked.Exchange(ref closed, 1) != 0) return;
            closeReason = reason ?? "Disconnected";
            sendSignal.Release();
            _ = Task.Delay(2000).ContinueWith(_ => { try { client.Close(); } catch { } });
        }
    }

    /// <summary>
    /// Source RCON protocol (https://developer.valvesoftware.com/wiki/Source_RCON_Protocol) on the game TCP port,
    /// so standard RCON tools work with TF_VR servers.
    /// </summary>
    public sealed class RconConnection
    {
        public const int SERVERDATA_AUTH = 3;
        public const int SERVERDATA_AUTH_RESPONSE = 2;
        public const int SERVERDATA_EXECCOMMAND = 2;
        public const int SERVERDATA_RESPONSE_VALUE = 0;

        public readonly string Address;
        public readonly IPAddress RemoteAddress;
        public bool Authenticated;
        private readonly NetServer server;
        private readonly TcpClient client;
        private NetworkStream stream;
        private readonly object writeLock = new object();
        private volatile bool closed;

        public RconConnection(NetServer server, TcpClient client, string address)
        {
            this.server = server;
            this.client = client;
            Address = address;
            RemoteAddress = (client.Client.RemoteEndPoint as IPEndPoint)?.Address ?? IPAddress.None;
        }

        public async Task Run(int firstSize, CancellationToken token)
        {
            stream = client.GetStream();
            var size = firstSize;
            var header = new byte[4];
            while (!closed && !token.IsCancellationRequested)
            {
                if (size < 10 || size > 4096) break;
                var body = new byte[size];
                if (!await NetServer.ReadExactAsync(stream, body, size, token).ConfigureAwait(false)) break;
                server.CountIn(size + 4);
                var id = BitConverter.ToInt32(body, 0);
                var type = BitConverter.ToInt32(body, 4);
                var end = Array.IndexOf(body, (byte)0, 8);
                var text = end > 8 ? System.Text.Encoding.UTF8.GetString(body, 8, end - 8) : "";
                if (type == SERVERDATA_AUTH)
                    server.Events.Enqueue(new NetEvent { Kind = NetEventKind.RconAuth, Rcon = this, RequestId = id, Text = text });
                else if (type == SERVERDATA_EXECCOMMAND)
                    server.Events.Enqueue(new NetEvent { Kind = NetEventKind.RconCommand, Rcon = this, RequestId = id, Text = text });
                else if (type == SERVERDATA_RESPONSE_VALUE)
                    SendPacket(id, SERVERDATA_RESPONSE_VALUE, ""); // multi-packet terminator probe: echo empty
                if (!await NetServer.ReadExactAsync(stream, header, 4, token).ConfigureAwait(false)) break;
                size = BitConverter.ToInt32(header, 0);
            }
            Close();
        }

        public void SendPacket(int id, int type, string body)
        {
            if (closed) return;
            var bytes = System.Text.Encoding.UTF8.GetBytes(body ?? "");
            var w = new NetWriter(bytes.Length + 16);
            w.WriteInt(4 + 4 + bytes.Length + 2);
            w.WriteInt(id);
            w.WriteInt(type);
            w.WriteBytes(bytes, 0, bytes.Length);
            w.WriteByte(0);
            w.WriteByte(0);
            lock (writeLock)
            {
                try { stream.Write(w.Buffer, 0, w.Length); server.CountOut(w.Length); }
                catch { Close(); }
            }
        }

        /// <summary>Sends command output, split into 4KB packets like srcds.</summary>
        public void SendResponse(int id, string text)
        {
            text ??= "";
            const int chunk = 4000;
            if (text.Length == 0) { SendPacket(id, SERVERDATA_RESPONSE_VALUE, ""); return; }
            for (var i = 0; i < text.Length; i += chunk)
                SendPacket(id, SERVERDATA_RESPONSE_VALUE, text.Substring(i, Math.Min(chunk, text.Length - i)));
        }

        public void Close()
        {
            if (closed) return;
            closed = true;
            try { client.Close(); } catch { }
        }
    }
}
