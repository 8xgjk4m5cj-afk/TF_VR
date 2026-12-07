// Admin cheats: god mode, flight and endless ammo, for testing.
//
// Why a hacked game can't just switch them on:
//  - they live only here on the server; the client is told about them and can't set them
//  - nothing works until sv_cheats is 1, and only the server's own console (or RCON, or a cfg file), or the person hosting
//    from inside the game, can change that. Being an admin is not enough
//  - then only admins can use the commands
//  - every use is announced to everyone in chat and written to the server log; turning sv_cheats off ends all of them
//  - GameConstants.CheatsInThisBuild = false leaves all of it out
using System;
using System.Linq;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Net;

namespace TFVR.Server
{
    public sealed partial class GameServer
    {
        public ConVar SvCheats; // null when cheats aren't in this build
        public bool CheatsAllowed => SvCheats != null && SvCheats.Bool;

        private void RegisterCheats()
        {
            if (!GameConstants.CheatsInThisBuild) return;
            SvCheats = Commands.Register("sv_cheats", "0", CvarFlags.ServerInfo | CvarFlags.Notify | CvarFlags.ConsoleOnly | CvarFlags.HostToo,
                "1 = admins may use god, fly and infammo", 0, 1);
            SvCheats.Changed += (cv, _) => { if (!cv.Bool) foreach (var p in Players) p.Cheats = Cheats.None; };
            RegisterCheat("god", Cheats.God, "god mode", "nothing hurts you (deadly pits still do)");
            RegisterCheat("fly", Cheats.Fly, "flight", "fly where the off hand points (desktop: where you look)");
            RegisterCheat("infammo", Cheats.InfiniteAmmo, "endless ammo", "shots use no ammo");
        }

        private void RegisterCheat(string name, Cheats cheat, string title, string help) =>
            Commands.RegisterCommand(name, $"{name} [name|#id] - {help}; again to turn it off (needs sv_cheats 1)", (ctx, a) =>
            {
                if (!CheatsAllowed) { ctx.Reply("Cheats are off. The host or the server console can turn them on: sv_cheats 1"); return; }
                var p = a.Length > 0 ? FindPlayer(a[0]) : ctx.Player;
                if (p == null) { ctx.Reply(a.Length > 0 ? $"No player '{a[0]}'" : $"usage: {name} <name|#id>"); return; }
                if (p.IsBot && cheat == Cheats.Fly) { ctx.Reply("Bots can't fly."); return; }
                p.Cheats ^= cheat;
                var on = (p.Cheats & cheat) != 0;
                if (cheat == Cheats.InfiniteAmmo && on) foreach (var ws in p.Weapons) ws.Fill();
                if (cheat == Cheats.Fly && !on) p.ImpulseAllowanceUntil = Math.Max(p.ImpulseAllowanceUntil, Now + 1.5f); // still fast for a moment
                Say($"Cheat: {p.DisplayName} {(on ? "now has" : "no longer has")} {title}");
                ctx.Reply($"{title} {(on ? "on" : "off")} for {p.DisplayName}");
            });

        private bool Has(ServerPlayer p, Cheats cheat) => CheatsAllowed && (p.Cheats & cheat) != 0;
    }
}