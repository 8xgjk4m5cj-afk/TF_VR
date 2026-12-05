// TF_VR dedicated server host - the srcds.exe equivalent.
//
//   TFVR_Server.exe                                   start with tfvr/cfg/server.cfg and the first map in mapcycle.txt
//   TFVR_Server.exe +map koth_ridgeline +maxplayers 24 -port 27015
//   TFVR_Server.exe +hostname "Friday Night VR" +sv_password secret +tfvr_bot_quota 8
//   TFVR_Server.exe -master                           run a master (server list) server on UDP 27010
//
// Type commands into the console while it runs: status, changelevel <map>, kick <name>, bot_add 4, say hi, quit ...
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using TFVR.Server;
using TFVR.Server.Net;
using TFVR.Shared.Net;

internal static class Program
{
    private static readonly object ConsoleLock = new object();
    private static bool useColor = true;

    private static int Main(string[] args)
    {
        var argList = args.ToList();
        if (Has(argList, "-help") || Has(argList, "--help") || Has(argList, "/?")) { PrintHelp(); return 0; }
        useColor = !Has(argList, "-nocolor") && !Console.IsOutputRedirected;
        ServerLog.AddSink(WriteConsole);
        if (OperatingSystem.IsWindows()) TimerResolution.Begin();

        try
        {
            if (Has(argList, "-master")) return RunMaster(argList);
            return RunGameServer(argList);
        }
        finally
        {
            if (OperatingSystem.IsWindows()) TimerResolution.End();
        }
    }

    private static int RunGameServer(List<string> args)
    {
        var baseDir = AppContext.BaseDirectory;
        var options = new ServerOptions
        {
            ContentRoot = Value(args, "-content") ?? Path.Combine(baseDir, Protocol.GameFolder),
            Port = int.TryParse(Value(args, "-port"), out var port) ? port : Protocol.DefaultPort,
            MaxPlayers = int.TryParse(Value(args, "-maxplayers") ?? Value(args, "+maxplayers"), out var mp) ? mp : 24,
            TickRate = int.TryParse(Value(args, "-tickrate"), out var tr) ? tr : 60,
            StartMap = Value(args, "+map") ?? "",
        };

        // Every other "+cvar value" / "+command args" on the command line runs after server.cfg (Source behaviour).
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (!a.StartsWith("+") || a == "+map" || a == "+maxplayers") continue;
            var parts = new List<string> { a.Substring(1) };
            while (i + 1 < args.Count && !args[i + 1].StartsWith("+") && !args[i + 1].StartsWith("-")) parts.Add(Quote(args[++i]));
            options.StartupCommands.Add(string.Join(" ", parts));
        }

        SeedDefaultMaps(options.ContentRoot, Path.Combine(baseDir, Protocol.GameFolder, "maps"));

        GameServer server;
        try
        {
            server = new GameServer(options);
            server.Start();
        }
        catch (System.Net.Sockets.SocketException e)
        {
            ServerLog.Error($"Could not open port {options.Port}: {e.Message}. Is another server already running? Use -port to pick another.");
            return 2;
        }
        catch (Exception e)
        {
            ServerLog.Error("Startup failed: " + e.Message);
            return 1;
        }

        LoadPlugins(server);
        server.Commands.RegisterCommand("plugins", "plugins - list loaded server plugins", (ctx, a) =>
        {
            if (server.Plugins.Count == 0) ctx.Reply($"No plugins loaded. Put plugin DLLs in {server.Content.AddonsDir}");
            foreach (var p in server.Plugins) ctx.Reply($"{p.Name} {p.Version} by {p.Author}");
        });

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            ServerLog.Info("Ctrl+C received, shutting down...");
            server.RequestShutdown();
        };
        StartConsoleInput(line => server.EnqueueCommand(line));
        StartTitleUpdates(server, cts.Token);

        ServerLog.Info("Type 'help' for commands. Connect from the game with the server browser or Direct Connect.");
        PrintAddresses(options.Port);
        server.Run(cts.Token);
        cts.Cancel();
        server.Dispose();
        return 0;
    }

    private static int RunMaster(List<string> args)
    {
        var port = int.TryParse(Value(args, "-masterport") ?? Value(args, "-port"), out var p) ? p : Protocol.DefaultMasterPort;
        using var master = new MasterServer(port);
        try { master.Start(); }
        catch (Exception e) { ServerLog.Error($"Could not start master server on UDP {port}: {e.Message}"); return 2; }
        var quit = new ManualResetEventSlim();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.Set(); };
        StartConsoleInput(line =>
        {
            switch (line.Trim().ToLowerInvariant())
            {
                case "list": case "status":
                    var lines = master.Describe();
                    ServerLog.Info($"{lines.Count} server(s):");
                    foreach (var l in lines) ServerLog.Info("  " + l);
                    break;
                case "quit": case "exit": quit.Set(); break;
                default: ServerLog.Info("Master server commands: list, quit"); break;
            }
        });
        ServerLog.Info($"Master server running. Game servers: set sv_master_server \"<this machine's public IP>:{port}\". Players: set the same address in Settings > Network.");
        quit.Wait();
        return 0;
    }

    // ------------------------------------------------------------------ plugins

    private static void LoadPlugins(GameServer server)
    {
        var dir = server.Content.AddonsDir;
        foreach (var dll in Directory.GetFiles(dir, "*.dll"))
        {
            try
            {
                var asm = Assembly.LoadFrom(dll);
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray()!; }
                var found = false;
                foreach (var t in types.Where(t => typeof(IServerPlugin).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface))
                {
                    var plugin = (IServerPlugin)Activator.CreateInstance(t)!;
                    plugin.OnLoad(server);
                    server.Plugins.Add(plugin);
                    ServerLog.Info($"Plugin loaded: {plugin.Name} {plugin.Version} by {plugin.Author} ({Path.GetFileName(dll)})");
                    found = true;
                }
                if (!found) ServerLog.Debug($"{Path.GetFileName(dll)}: no IServerPlugin types (library dependency?)");
            }
            catch (Exception e)
            {
                ServerLog.Error($"Failed to load plugin {Path.GetFileName(dll)}: {e.Message}");
            }
        }
    }

    // ------------------------------------------------------------------ console

    private static void StartConsoleInput(Action<string> onLine)
    {
        // No Peek() check here: on a pipe it blocks until input arrives, which stalled scripted/service startups.
        // The reader thread simply ends at end-of-input.
        var t = new Thread(() =>
        {
            while (true)
            {
                string? line;
                try { line = Console.ReadLine(); }
                catch { break; }
                if (line == null) break;
                if (line.Trim().Length > 0) onLine(line);
            }
        }) { IsBackground = true, Name = "Console input" };
        t.Start();
    }

    private static void WriteConsole(LogLevel level, string msg)
    {
        if (level == LogLevel.Debug && !ServerLog.DebugEnabled) return;
        lock (ConsoleLock)
        {
            if (useColor)
            {
                Console.ForegroundColor = level switch
                {
                    LogLevel.Warning => ConsoleColor.Yellow,
                    LogLevel.Error => ConsoleColor.Red,
                    LogLevel.Chat => ConsoleColor.Cyan,
                    LogLevel.Game => ConsoleColor.Green,
                    LogLevel.Debug => ConsoleColor.DarkGray,
                    _ => ConsoleColor.Gray,
                };
            }
            Console.WriteLine(msg);
            if (useColor) Console.ResetColor();
        }
    }

    private static void StartTitleUpdates(GameServer server, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows() || Console.IsOutputRedirected) return;
        var t = new Thread(() =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var humans = server.Players.Count(p => !p.IsBot);
                    var bots = server.Players.Count - humans;
                    Console.Title = $"TFVR_Server - {server.Hostname.String} - {server.Map?.Name} - {humans} players, {bots} bots / {server.MaxPlayers}";
                }
                catch { }
                Thread.Sleep(2000);
            }
        }) { IsBackground = true };
        t.Start();
    }

    private static void PrintAddresses(int port)
    {
        try
        {
            var addrs = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !System.Net.IPAddress.IsLoopback(a.Address))
                .Select(a => a.Address.ToString()).Distinct().ToList();
            foreach (var a in addrs) ServerLog.Info($"LAN address: {a}:{port}   (players on your network use this in Direct Connect)");
            ServerLog.Info($"For players over the internet, forward TCP and UDP port {port} on your router to this PC.");
        }
        catch { }
    }

    // ------------------------------------------------------------------ helpers

    private static void SeedDefaultMaps(string contentRoot, string shippedMaps)
    {
        try
        {
            var target = Path.Combine(Path.GetFullPath(contentRoot), "maps");
            if (!Directory.Exists(shippedMaps) || Path.GetFullPath(shippedMaps) == target) return;
            Directory.CreateDirectory(target);
            foreach (var f in Directory.GetFiles(shippedMaps, "*.json"))
            {
                var dest = Path.Combine(target, Path.GetFileName(f));
                if (!File.Exists(dest)) File.Copy(f, dest);
            }
        }
        catch (Exception e) { ServerLog.Warn("Could not copy default maps: " + e.Message); }
    }

    private static bool Has(List<string> args, string flag) => args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

    private static string? Value(List<string> args, string flag)
    {
        var i = args.FindIndex(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Count ? args[i + 1] : null;
    }

    private static string Quote(string s) => s.Contains(' ') ? "\"" + s + "\"" : s;

    private static void PrintHelp()
    {
        Console.WriteLine($@"{Protocol.GameName} dedicated server {Protocol.GameVersion}

Usage: TFVR_Server [options] [+command args ...]

  -port <n>          game port, TCP and UDP (default {Protocol.DefaultPort})
  -maxplayers <n>    player slots, 2-{Protocol.MaxPlayers} (default 24)
  -tickrate <n>      simulation ticks per second (default 60)
  -content <dir>     content folder with cfg/, maps/, addons/, logs/ (default ./{Protocol.GameFolder})
  -nocolor           plain console output
  -master            run a master server (server list) instead of a game server
  -masterport <n>    master server UDP port (default {Protocol.DefaultMasterPort})
  +map <name>        first map (default: first entry of cfg/mapcycle.txt)
  +<cvar> <value>    set any cvar after server.cfg runs, e.g. +hostname ""My Server"" +tfvr_bot_quota 8

Console commands: help, status, maps, changelevel <map>, kick <name>, banid, bot_add, say, exec, quit");
    }

    /// <summary>1 ms Windows timer resolution so the 60 Hz tick loop sleeps accurately (srcds does the same).</summary>
    private static class TimerResolution
    {
        [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")] private static extern uint TimeBeginPeriod(uint ms);
        [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")] private static extern uint TimeEndPeriod(uint ms);
        public static void Begin() { try { TimeBeginPeriod(1); } catch { } }
        public static void End() { try { TimeEndPeriod(1); } catch { } }
    }
}
