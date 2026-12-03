using System;
using System.IO;
using System.Threading;
using TFVR.Server;
using TFVR.Shared.Net;
using UnityEngine;

namespace TFVR.Client
{
    public sealed class HostConfig
    {
        public string Name = "TF_VR listen server";
        public string Map = "koth_ridgeline";
        public int MaxPlayers = 12;
        public int Bots = 4;
        public string Password = "";
        public bool LanOnly = true;
        public int Port = Protocol.DefaultPort;
        public string MasterServer = "";
    }

    /// <summary>
    /// "Create Server": runs the exact same server code as the dedicated TFVR_Server, on a background thread inside
    /// the game (a listen server). The local player connects to it over loopback like any other client.
    /// </summary>
    public sealed class ListenServerHost : IDisposable
    {
        public GameServer Server { get; private set; }
        public string Error { get; private set; }
        public bool Running => thread != null && thread.IsAlive;
        public int Port { get; private set; }

        private Thread thread;
        private CancellationTokenSource cts;
        private volatile bool started;
        private Action<LogLevel, string> sink;

        public bool Start(HostConfig cfg, out string error)
        {
            error = null;
            var maps = new MemoryMapSource();
            foreach (var kv in MapCatalog.BuiltInMaps()) maps.Add(kv.Key, kv.Value);
            var options = new ServerOptions
            {
                ContentRoot = ClientPaths.ListenServerDir,
                Port = cfg.Port,
                MaxPlayers = cfg.MaxPlayers,
                StartMap = cfg.Map,
                IsListenServer = true,
                FileLogging = false,
                DefaultMapCycle = MapCatalog.BuiltInNames,
            };
            options.ExtraMapSources.Add(maps);
            options.ExtraMapSources.Add(new DirectoryMapSource(ClientPaths.MapsDir));
            options.StartupCommands.Add($"hostname \"{Escape(cfg.Name)}\"");
            options.StartupCommands.Add($"sv_password \"{Escape(cfg.Password)}\"");
            // Quota counts humans too: "6 bots" means six bots plus the host.
            options.StartupCommands.Add($"tfvr_bot_quota {(cfg.Bots > 0 ? Mathf.Clamp(cfg.Bots + 1, 0, cfg.MaxPlayers) : 0)}");
            options.StartupCommands.Add($"sv_lan {(cfg.LanOnly ? 1 : 0)}");
            options.StartupCommands.Add("mp_waitingforplayers_time 5");
            if (!cfg.LanOnly && !string.IsNullOrWhiteSpace(cfg.MasterServer)) options.StartupCommands.Add($"sv_master_server \"{Escape(cfg.MasterServer)}\"");

            sink = (level, msg) =>
            {
                if (level == LogLevel.Error) Debug.LogError("[server] " + msg);
                else if (level == LogLevel.Warning) Debug.LogWarning("[server] " + msg);
                else if (level != LogLevel.Debug) Debug.Log("[server] " + msg);
            };
            ServerLog.AddSink(sink);

            try
            {
                Server = new GameServer(options);
                Server.Start();
            }
            catch (Exception e)
            {
                error = e is System.Net.Sockets.SocketException
                    ? $"Port {cfg.Port} is already in use (is a dedicated server running on this machine?)."
                    : e.Message;
                Error = error;
                Stop();
                return false;
            }
            Port = cfg.Port;
            cts = new CancellationTokenSource();
            var server = Server;
            thread = new Thread(() =>
            {
                try { server.Run(cts.Token); }
                catch (Exception e) { Error = e.Message; Debug.LogException(e); }
            }) { IsBackground = true, Name = "TF_VR listen server" };
            thread.Start();
            started = true;
            return true;
        }

        private static string Escape(string s) => (s ?? "").Replace("\"", "'");

        /// <summary>Queue a console command on the server thread.</summary>
        public void Command(string line) => Server?.EnqueueCommand(line);

        public void Stop()
        {
            if (Server != null)
            {
                Server.RequestShutdown();
                cts?.Cancel();
                if (thread != null && !thread.Join(3000)) Debug.LogWarning("TF_VR: listen server thread did not stop in time");
                if (!started) Server.Dispose();
            }
            if (sink != null) ServerLog.RemoveSink(sink);
            sink = null;
            Server = null;
            thread = null;
            started = false;
        }

        public void Dispose() => Stop();
    }

    /// <summary>Maps that ship inside the game (Resources/Maps) plus the player's own maps folder.</summary>
    public static class MapCatalog
    {
        private static System.Collections.Generic.Dictionary<string, byte[]> builtIn;

        public static System.Collections.Generic.Dictionary<string, byte[]> BuiltInMaps()
        {
            if (builtIn != null) return builtIn;
            builtIn = new System.Collections.Generic.Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in Resources.LoadAll<TextAsset>("Maps")) builtIn[t.name] = t.bytes;
            return builtIn;
        }

        public static string[] BuiltInNames
        {
            get
            {
                var names = new System.Collections.Generic.List<string>(BuiltInMaps().Keys);
                names.Sort((a, b) => string.Compare(a, b, StringComparison.Ordinal));
                // Flagship first.
                if (names.Remove("koth_ridgeline")) names.Insert(0, "koth_ridgeline");
                return names.ToArray();
            }
        }

        public static System.Collections.Generic.List<string> AllLocalMaps()
        {
            var list = new System.Collections.Generic.List<string>(BuiltInNames);
            try
            {
                foreach (var f in Directory.GetFiles(ClientPaths.MapsDir, "*.json"))
                {
                    var n = Path.GetFileNameWithoutExtension(f);
                    if (!list.Contains(n)) list.Add(n);
                }
            }
            catch { }
            return list;
        }

        /// <summary>Local copy of a map whose content hash matches, or null (then it gets downloaded from the server).</summary>
        public static byte[] FindLocal(string name, string hash)
        {
            if (BuiltInMaps().TryGetValue(name, out var b) && Shared.Maps.MapData.ComputeHash(b) == hash) return b;
            foreach (var path in new[] { Path.Combine(ClientPaths.MapsDir, name + ".json"), Path.Combine(ClientPaths.DownloadCacheDir, name + "_" + hash + ".json") })
            {
                try
                {
                    if (!File.Exists(path)) continue;
                    var bytes = File.ReadAllBytes(path);
                    if (Shared.Maps.MapData.ComputeHash(bytes) == hash) return bytes;
                }
                catch { }
            }
            return null;
        }

        public static void CacheDownloaded(string name, string hash, byte[] bytes)
        {
            try { File.WriteAllBytes(Path.Combine(ClientPaths.DownloadCacheDir, name + "_" + hash + ".json"), bytes); }
            catch (Exception e) { Debug.LogWarning("TF_VR: could not cache map: " + e.Message); }
        }

        public static byte[] LoadAny(string name)
        {
            if (BuiltInMaps().TryGetValue(name, out var b)) return b;
            var path = Path.Combine(ClientPaths.MapsDir, name + ".json");
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
    }
}
