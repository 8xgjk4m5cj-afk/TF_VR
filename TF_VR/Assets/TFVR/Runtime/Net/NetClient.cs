using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using TFVR.Shared.Net;
using UnityEngine;

namespace TFVR.Client
{
    /// <summary>
    /// Client transport. Everything is polled on Unity's main thread with non-blocking sockets (no worker threads),
    /// which keeps it simple and safe on Quest/Android as well as desktop.
    ///   TCP: handshake, reliable messages, map download.   UDP: state out, snapshots in (TCP fallback if blocked).
    /// </summary>
    public sealed class NetClient : IDisposable
    {
        public enum Status { Idle, Resolving, Connecting, Connected, Closed }

        public Status State { get; private set; } = Status.Idle;
        public string CloseReason { get; private set; } = "";
        public IPEndPoint ServerEndPoint { get; private set; }
        public bool UdpActive { get; private set; }
        public bool TcpFallback { get; private set; }
        public float RttMs { get; private set; }
        public long BytesIn { get; private set; }
        public long BytesOut { get; private set; }

        public event Action<S2C, NetReader> OnMessage;
        public event Action<Snapshot> OnSnapshot;
        public event Action<string> OnClosed;

        private Socket tcp;
        private Socket udp;
        private Task<IPAddress[]> resolveTask;
        private float connectStarted;
        private readonly byte[] recvBuffer = new byte[64 * 1024];
        private byte[] pending = new byte[256 * 1024];
        private int pendingLength;
        private readonly byte[] udpBuffer = new byte[2048];
        private byte clientId;
        private uint udpSecret;
        private bool welcomed;
        private float nextBind, nextPing;
        private string host;
        private int port;

        public void Connect(string hostName, int portNumber)
        {
            host = hostName;
            port = portNumber;
            State = Status.Resolving;
            connectStarted = Time.realtimeSinceStartup;
            if (IPAddress.TryParse(hostName, out var ip)) StartConnect(ip);
            else resolveTask = Dns.GetHostAddressesAsync(hostName);
        }

        private void StartConnect(IPAddress ip)
        {
            if (ip.AddressFamily != AddressFamily.InterNetwork && ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            ServerEndPoint = new IPEndPoint(ip, port);
            try
            {
                tcp = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true, Blocking = false };
                try { tcp.Connect(ServerEndPoint); }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.WouldBlock || e.SocketErrorCode == SocketError.InProgress || e.SocketErrorCode == SocketError.AlreadyInProgress) { }
                udp = new Socket(ip.AddressFamily, SocketType.Dgram, ProtocolType.Udp) { Blocking = false };
                udp.Bind(new IPEndPoint(ip.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0));
                State = Status.Connecting;
                connectStarted = Time.realtimeSinceStartup;
            }
            catch (Exception e) { Close("Could not connect: " + e.Message); }
        }

        /// <summary>Call once per frame.</summary>
        public void Poll()
        {
            switch (State)
            {
                case Status.Resolving:
                    if (resolveTask == null) break;
                    if (resolveTask.IsFaulted) { Close($"Could not find server '{host}'"); break; }
                    if (resolveTask.IsCompleted)
                    {
                        var addrs = resolveTask.Result;
                        var v4 = Array.Find(addrs, a => a.AddressFamily == AddressFamily.InterNetwork) ?? (addrs.Length > 0 ? addrs[0] : null);
                        resolveTask = null;
                        if (v4 == null) { Close($"Could not find server '{host}'"); break; }
                        StartConnect(v4);
                    }
                    break;
                case Status.Connecting:
                    if (Time.realtimeSinceStartup - connectStarted > 8f) { Close("Connection timed out. Is the server running and the port forwarded?"); break; }
                    try
                    {
                        if (tcp.Poll(0, SelectMode.SelectError)) { Close("Connection refused. Check the address and that the server is running."); break; }
                        if (tcp.Poll(0, SelectMode.SelectWrite))
                        {
                            State = Status.Connected;
                            var hello = new byte[6];
                            Buffer.BlockCopy(Protocol.TcpMagic, 0, hello, 0, 4);
                            hello[4] = (byte)Protocol.Version;
                            hello[5] = (byte)(Protocol.Version >> 8);
                            SendRaw(hello);
                        }
                    }
                    catch (Exception e) { Close("Connection failed: " + e.Message); }
                    break;
                case Status.Connected:
                    PollTcp();
                    PollUdp();
                    Tick();
                    break;
            }
        }

        private void PollTcp()
        {
            try
            {
                while (State == Status.Connected && tcp.Available > 0)
                {
                    var n = tcp.Receive(recvBuffer, 0, Math.Min(recvBuffer.Length, tcp.Available), SocketFlags.None);
                    if (n <= 0) { Close("Server closed the connection"); return; }
                    BytesIn += n;
                    Append(recvBuffer, n);
                    ParseFrames();
                }
                // Detect orderly shutdown (readable with 0 bytes available).
                if (State == Status.Connected && tcp.Poll(0, SelectMode.SelectRead) && tcp.Available == 0)
                {
                    var n = tcp.Receive(recvBuffer, 0, 1, SocketFlags.Peek);
                    if (n == 0) Close(string.IsNullOrEmpty(CloseReason) ? "Server closed the connection" : CloseReason);
                }
            }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.WouldBlock) { }
            catch (Exception e) { Close("Connection lost: " + e.Message); }
        }

        private void Append(byte[] data, int n)
        {
            if (pendingLength + n > pending.Length)
            {
                var size = pending.Length;
                while (size < pendingLength + n) size *= 2;
                Array.Resize(ref pending, size);
            }
            Buffer.BlockCopy(data, 0, pending, pendingLength, n);
            pendingLength += n;
        }

        private void ParseFrames()
        {
            var offset = 0;
            while (State == Status.Connected && pendingLength - offset >= 4)
            {
                var len = BitConverter.ToInt32(pending, offset);
                if (len < 1 || len > Protocol.MaxServerFrame) { Close("Protocol error from server"); return; }
                if (pendingLength - offset - 4 < len) break;
                var type = (S2C)pending[offset + 4];
                var reader = new NetReader(pending, offset + 5, len - 1);
                offset += 4 + len;
                Dispatch(type, reader);
            }
            if (offset > 0)
            {
                Buffer.BlockCopy(pending, offset, pending, 0, pendingLength - offset);
                pendingLength -= offset;
            }
        }

        private void Dispatch(S2C type, NetReader reader)
        {
            try
            {
                switch (type)
                {
                    case S2C.Welcome:
                    {
                        // Peek the ids we need for UDP; the session parses the whole message.
                        var copy = reader.Fork();
                        clientId = copy.ReadByte();
                        udpSecret = copy.ReadUInt();
                        welcomed = true;
                        nextBind = 0;
                        break;
                    }
                    case S2C.Transport:
                    {
                        var mode = reader.Fork().ReadByte();
                        UdpActive = mode == 0;
                        TcpFallback = mode == 1;
                        break;
                    }
                    case S2C.Pong:
                    {
                        var pong = PongMsg.Read(reader.Fork());
                        var rtt = (Time.realtimeSinceStartup - pong.ClientTime) * 1000f;
                        RttMs = RttMs <= 0 ? rtt : Mathf.Lerp(RttMs, rtt, 0.3f);
                        break;
                    }
                    case S2C.Snapshot:
                        OnSnapshot?.Invoke(Snapshot.Read(reader));
                        return;
                    case S2C.Kicked:
                    {
                        var why = reader.Fork().ReadString();
                        CloseReason = "Kicked: " + why;
                        break;
                    }
                    case S2C.Reject:
                    {
                        var why = reader.Fork().ReadString();
                        CloseReason = why;
                        break;
                    }
                }
                OnMessage?.Invoke(type, reader);
            }
            catch (NetFormatException e) { Debug.LogWarning($"TF_VR: bad {type} message: {e.Message}"); }
        }

        private void PollUdp()
        {
            if (udp == null) return;
            try
            {
                while (udp.Available > 0)
                {
                    EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                    var n = udp.ReceiveFrom(udpBuffer, ref from);
                    BytesIn += n;
                    if (n < 2 || !((IPEndPoint)from).Address.Equals(ServerEndPoint.Address)) continue;
                    if (udpBuffer[0] != (byte)UdpMsg.Snapshot) continue;
                    if (!UdpActive) UdpActive = true;
                    try { OnSnapshot?.Invoke(Snapshot.Read(new NetReader(udpBuffer, 1, n - 1))); }
                    catch (NetFormatException) { }
                }
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        private void Tick()
        {
            var now = Time.realtimeSinceStartup;
            if (welcomed && !UdpActive && !TcpFallback && now >= nextBind)
            {
                nextBind = now + 0.25f;
                var w = Protocol.BeginUdp(UdpMsg.Bind, 8);
                w.WriteByte(clientId);
                w.WriteUInt(udpSecret);
                SendUdpRaw(w);
            }
            if (welcomed && now >= nextPing)
            {
                nextPing = now + 1f;
                Send(C2S.Ping, w => new PingMsg { ClientTime = now, LastRttMs = (ushort)Mathf.Clamp(RttMs, 0, 9999) }.Write(w));
            }
        }

        // ------------------------------------------------------------------ sending

        public void Send(C2S type, Action<NetWriter> body)
        {
            if (State != Status.Connected) return;
            var w = Protocol.BeginFrame((byte)type);
            body?.Invoke(w);
            SendRaw(Protocol.EndFrame(w));
        }

        private void SendRaw(byte[] data)
        {
            try
            {
                var sent = 0;
                var spins = 0;
                while (sent < data.Length)
                {
                    try { sent += tcp.Send(data, sent, data.Length - sent, SocketFlags.None); }
                    catch (SocketException e) when (e.SocketErrorCode == SocketError.WouldBlock)
                    {
                        if (++spins > 2000) { Close("Send buffer full"); return; }
                        System.Threading.Thread.Sleep(0);
                    }
                }
                BytesOut += data.Length;
            }
            catch (Exception e) { Close("Connection lost: " + e.Message); }
        }

        /// <summary>Client pose/state: UDP normally, TCP when the server told us UDP isn't getting through.</summary>
        public void SendState(ClientStateMsg msg)
        {
            if (State != Status.Connected || !welcomed) return;
            if (UdpActive && !TcpFallback)
            {
                var w = Protocol.BeginUdp(UdpMsg.State, 128);
                w.WriteByte(clientId);
                w.WriteUInt(udpSecret);
                msg.Write(w);
                SendUdpRaw(w);
            }
            else if (TcpFallback) Send(C2S.State, w => msg.Write(w));
        }

        private void SendUdpRaw(NetWriter w)
        {
            try
            {
                udp.SendTo(w.Buffer, 0, w.Length, SocketFlags.None, ServerEndPoint);
                BytesOut += w.Length;
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        public void Disconnect(string reason = "Disconnect by user")
        {
            if (State == Status.Connected) Send(C2S.Disconnect, null);
            Close(reason, false);
        }

        private void Close(string reason, bool notify = true)
        {
            if (State == Status.Closed) return;
            State = Status.Closed;
            if (string.IsNullOrEmpty(CloseReason) || !notify) CloseReason = reason;
            try { tcp?.Shutdown(SocketShutdown.Both); } catch { }
            try { tcp?.Close(); } catch { }
            try { udp?.Close(); } catch { }
            tcp = null;
            udp = null;
            if (notify) OnClosed?.Invoke(CloseReason);
        }

        public void Dispose() => Close("Disposed", false);
    }
}
