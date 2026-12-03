// Example TF_VR server plugin (the SourceMod-style way to add game logic without touching the server).
//
// What it shows:
//   * hooking game events (connect, kill, round end)
//   * player chat commands (!hp, !stats)
//   * an admin console command with a cvar (announcer_streaks)
//   * modifying damage (optional "headshot bonus" game rule)
//
// Build:   dotnet build -c Release      then copy bin/Release/net10.0/ExamplePlugin.dll to <server>/tfvr/addons/
using System.Collections.Generic;
using System.Linq;
using TFVR.Server;
using TFVR.Shared.Net;

namespace TFVR.Plugins
{
    public sealed class AnnouncerPlugin : IServerPlugin
    {
        public string Name => "Announcer";
        public string Author => "TF_VR";
        public string Version => "1.0.0";

        private GameServer server = null!;
        private ConVar streaksEnabled = null!;
        private ConVar headshotBonus = null!;
        private readonly Dictionary<byte, int> streaks = new Dictionary<byte, int>();

        public void OnLoad(GameServer s)
        {
            server = s;
            streaksEnabled = s.Commands.Register("announcer_streaks", "1", CvarFlags.None, "Announce kill streaks in chat", 0, 1);
            headshotBonus = s.Commands.Register("announcer_headshot_bonus", "0", CvarFlags.ServerInfo, "Extra damage multiplier for headshots (0 = off)", 0, 3);

            s.Events.PlayerConnected += p =>
            {
                if (!p.IsBot) s.SendMessage(p, MessageKind.Center, $"Welcome to {s.Hostname.String}, {p.DisplayName}!", 4f);
            };
            s.Events.PlayerKilled += OnKilled;
            s.Events.RoundEnded += winner =>
            {
                var mvp = s.Players.Where(p => p.Team == winner).OrderByDescending(p => p.Score).FirstOrDefault();
                if (mvp != null) s.Say($"Round MVP: {mvp.DisplayName} ({mvp.Score} points)");
            };
            s.Events.PlayerDamaged += e =>
            {
                if (headshotBonus.Float > 0 && (e.Flags & DamageFlags.Headshot) != 0) e.Amount *= 1f + headshotBonus.Float;
            };

            s.RegisterChatCommand("hp", (p, args) =>
                s.SendMessage(p, MessageKind.Hint, p.Alive ? $"Health: {(int)p.Health}/{p.MaxHealth}" : "You are dead.", 3f));
            s.RegisterChatCommand("stats", (p, args) =>
                s.SendMessage(p, MessageKind.Console, $"{p.DisplayName}: {p.Kills} kills, {p.Deaths} deaths, {p.Assists} assists, {p.Captures} captures, {(int)p.HealingDone} healing"));

            s.Commands.RegisterCommand("announce", "announce <text> - big centered announcement", (ctx, args) =>
                s.Broadcast(MessageKind.Center, string.Join(" ", args), 5f));
        }

        private void OnKilled(ServerPlayer victim, ServerPlayer? killer, int weaponIndex)
        {
            if (streaks.TryGetValue(victim.Id, out var ended) && ended >= 5 && killer != null && killer != victim && streaksEnabled.Bool)
                server.Say($"{killer.DisplayName} ended {victim.DisplayName}'s {ended}-kill streak!");
            streaks[victim.Id] = 0;
            if (killer == null || killer == victim || killer.Team == victim.Team) return;
            streaks.TryGetValue(killer.Id, out var n);
            streaks[killer.Id] = ++n;
            if (!streaksEnabled.Bool) return;
            if (n == 3) server.Say($"{killer.DisplayName} is on a killing spree! (3)");
            else if (n == 5) server.Say($"{killer.DisplayName} is unstoppable! (5)");
            else if (n == 10) server.Say($"{killer.DisplayName} is GODLIKE! (10)");
        }

        public void OnUnload() => streaks.Clear();
    }
}
