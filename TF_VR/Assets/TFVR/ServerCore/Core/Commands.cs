// Source-engine style console: cvars ("mp_timelimit 30"), commands ("changelevel koth_ridgeline"),
// ';'-separated lines, quoted arguments, // comments and cfg files executed with "exec".
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace TFVR.Server
{
    [Flags]
    public enum CvarFlags
    {
        None = 0,
        /// <summary>Announce changes to players in chat.</summary>
        Notify = 1,
        /// <summary>Never reveal the value (passwords).</summary>
        Protected = 2,
        /// <summary>Sent to clients on connect and when changed.</summary>
        Replicated = 4,
        /// <summary>Listed in A2S_RULES query replies.</summary>
        ServerInfo = 8,
        /// <summary>Only changeable from the server console / RCON, not by in-game admins.</summary>
        ConsoleOnly = 16,
        /// <summary>With ConsoleOnly: the person hosting from inside the game may change it too.</summary>
        HostToo = 32,
    }

    public sealed class ConVar
    {
        public string Name { get; }
        public string DefaultValue { get; }
        public string Help { get; }
        public CvarFlags Flags { get; }
        public float? Min { get; }
        public float? Max { get; }
        private string value;

        public event Action<ConVar, string> Changed;

        public ConVar(string name, string defaultValue, CvarFlags flags, string help, float? min = null, float? max = null)
        {
            Name = name; DefaultValue = defaultValue; value = defaultValue; Flags = flags; Help = help; Min = min; Max = max;
        }

        public string String => value;
        public float Float => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 0f;
        public int Int => (int)Math.Round(Float);
        public bool Bool => Float != 0f;

        public void Set(string v)
        {
            v ??= "";
            if (Min.HasValue || Max.HasValue)
            {
                if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f))
                {
                    if (Min.HasValue && f < Min.Value) f = Min.Value;
                    if (Max.HasValue && f > Max.Value) f = Max.Value;
                    v = f.ToString(CultureInfo.InvariantCulture);
                }
                else return;
            }
            if (v == value) return;
            var old = value;
            value = v;
            Changed?.Invoke(this, old);
        }

        public void Set(float f) => Set(f.ToString(CultureInfo.InvariantCulture));
        public string Describe() => (Flags & CvarFlags.Protected) != 0 ? $"\"{Name}\" is protected" : $"\"{Name}\" = \"{value}\" ( def. \"{DefaultValue}\" ) - {Help}";
    }

    public enum CommandSource { Console, Rcon, Player, Plugin, Config }

    public sealed class CommandContext
    {
        public CommandSource Source;
        public ServerPlayer Player;
        public Action<string> Reply = s => ServerLog.Info(s);
        public bool IsPrivileged => Source == CommandSource.Console || Source == CommandSource.Rcon || Source == CommandSource.Config || Source == CommandSource.Plugin;
        public bool IsAdmin => IsPrivileged || (Player != null && Player.IsAdmin);
        public bool IsHost => Player != null && Player.IsHost;

        public static CommandContext ServerConsole() => new CommandContext { Source = CommandSource.Console };
    }

    public sealed class ConCommand
    {
        public string Name;
        public string Help;
        public bool AdminOnly = true;
        public Action<CommandContext, string[]> Handler;
    }

    public sealed class CommandSystem
    {
        private readonly Dictionary<string, ConVar> cvars = new Dictionary<string, ConVar>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ConCommand> commands = new Dictionary<string, ConCommand>(StringComparer.OrdinalIgnoreCase);
        private int execDepth;
        public string ConfigDirectory;

        public IEnumerable<ConVar> Cvars => cvars.Values.OrderBy(c => c.Name);
        public IEnumerable<ConCommand> Commands => commands.Values.OrderBy(c => c.Name);

        public ConVar Register(string name, string defaultValue, CvarFlags flags, string help, float? min = null, float? max = null)
        {
            if (cvars.TryGetValue(name, out var existing)) return existing;
            var cv = new ConVar(name, defaultValue, flags, help, min, max);
            cvars[name] = cv;
            return cv;
        }

        public void RegisterCommand(string name, string help, Action<CommandContext, string[]> handler, bool adminOnly = true)
        {
            commands[name] = new ConCommand { Name = name, Help = help, Handler = handler, AdminOnly = adminOnly };
        }

        public bool UnregisterCommand(string name) => commands.Remove(name);
        public ConVar FindCvar(string name) => name != null && cvars.TryGetValue(name, out var c) ? c : null;
        public ConCommand FindCommand(string name) => name != null && commands.TryGetValue(name, out var c) ? c : null;

        /// <summary>Executes one console line (may contain several ';'-separated statements).</summary>
        public void Execute(string line, CommandContext ctx)
        {
            foreach (var statement in SplitStatements(line))
            {
                var args = Tokenize(statement);
                if (args.Count == 0) continue;
                ExecuteTokens(args, ctx);
            }
        }

        private void ExecuteTokens(List<string> args, CommandContext ctx)
        {
            var name = args[0];
            var rest = args.Skip(1).ToArray();
            if (commands.TryGetValue(name, out var cmd))
            {
                if (cmd.AdminOnly && !ctx.IsAdmin) { ctx.Reply("You do not have access to that command."); return; }
                try { cmd.Handler(ctx, rest); }
                catch (Exception e) { ctx.Reply($"Command '{name}' failed: {e.Message}"); ServerLog.Error(e.ToString()); }
                return;
            }
            if (cvars.TryGetValue(name, out var cv))
            {
                if (rest.Length == 0) { ctx.Reply(cv.Describe()); return; }
                if (!ctx.IsAdmin) { ctx.Reply("You do not have access to change cvars."); return; }
                if ((cv.Flags & CvarFlags.ConsoleOnly) != 0 && !ctx.IsPrivileged && !((cv.Flags & CvarFlags.HostToo) != 0 && ctx.IsHost)) { ctx.Reply($"{cv.Name} can only be changed from the server console or RCON."); return; }
                cv.Set(string.Join(" ", rest));
                if ((cv.Flags & CvarFlags.Protected) == 0 && ctx.Source != CommandSource.Config) ctx.Reply($"{cv.Name} = \"{cv.String}\"");
                return;
            }
            ctx.Reply($"Unknown command \"{name}\"");
        }

        /// <summary>Runs a cfg file from the cfg directory (Source "exec").</summary>
        public bool Exec(string file, CommandContext ctx)
        {
            if (ConfigDirectory == null) return false;
            if (!file.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase)) file += ".cfg";
            var safe = Path.GetFileName(file);
            var path = Path.Combine(ConfigDirectory, safe);
            if (!File.Exists(path)) { ctx.Reply($"exec: couldn't exec {safe}"); return false; }
            if (execDepth > 8) { ctx.Reply("exec: recursion limit reached"); return false; }
            execDepth++;
            try
            {
                var cfgCtx = new CommandContext { Source = ctx.IsPrivileged ? CommandSource.Config : ctx.Source, Player = ctx.Player, Reply = ctx.Reply };
                foreach (var raw in File.ReadAllLines(path)) Execute(raw, cfgCtx);
                ServerLog.Info($"Executed {safe}");
            }
            finally { execDepth--; }
            return true;
        }

        public static IEnumerable<string> SplitStatements(string line)
        {
            if (string.IsNullOrEmpty(line)) yield break;
            var sb = new StringBuilder();
            var quoted = false;
            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (c == '"') quoted = !quoted;
                if (!quoted && c == '/' && i + 1 < line.Length && line[i + 1] == '/') break;
                if (!quoted && (c == ';' || c == '\n'))
                {
                    if (sb.Length > 0) yield return sb.ToString();
                    sb.Clear();
                    continue;
                }
                sb.Append(c);
            }
            if (sb.Length > 0) yield return sb.ToString();
        }

        public static List<string> Tokenize(string statement)
        {
            var tokens = new List<string>();
            var sb = new StringBuilder();
            var quoted = false;
            var has = false;
            foreach (var c in statement)
            {
                if (c == '"') { quoted = !quoted; has = true; continue; }
                if (!quoted && char.IsWhiteSpace(c))
                {
                    if (has) { tokens.Add(sb.ToString()); sb.Clear(); has = false; }
                    continue;
                }
                sb.Append(c);
                has = true;
            }
            if (has) tokens.Add(sb.ToString());
            return tokens;
        }
    }
}
