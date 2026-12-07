// The admin cheats (god, fly, infammo): they work, and only for those who may use them.
using System.Linq;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Net;

namespace TFVR.Tests
{
    internal static class CheatTests
    {
        [Test("Nobody gets cheats until the host allows them, not even admins")]
        private static void OnlyTheHostAllowsCheats()
        {
            using var t = new TestServer("cp_mesa");
            var host = t.Join("host", "marksman", Team.Red);
            var admin = t.Join("admin", "marksman", Team.Red);
            var player = t.Join("player", "marksman", Team.Blue);
            admin.P.IsHost = player.P.IsHost = player.P.IsAdmin = false; // everyone here connects from this PC

            Check.Equal("0", t.Game.SvCheats.String, "sv_cheats at the start");
            foreach (var who in new[] { host, admin, player })
            foreach (var cheat in new[] { "god", "fly", "infammo" })
            {
                who.Admin(cheat);
                who.Say("!" + cheat);
            }
            Check.That(t.Game.Players.All(p => p.Cheats == Cheats.None), "someone got a cheat while cheats are off");

            foreach (var who in new[] { admin, player })
            {
                who.Admin("sv_cheats 1");
                t.Skip(5); // chat has a speed limit
                who.Say("!sv_cheats 1");
                Check.That(!t.Game.CheatsAllowed, "someone who isn't the host turned cheats on");
            }

            host.Admin("sv_cheats 1");
            Check.That(t.Game.CheatsAllowed, "the host can't turn cheats on");
            Check.That(player.Chat.Any(c => c.Contains("sv_cheats")), "the others aren't told that cheats are on");
            player.Admin("god");
            t.Skip(5);
            player.Say("!god");
            player.Admin("god #" + player.P.Id);
            Check.That(player.P.Cheats == Cheats.None, "a normal player got god mode");
            admin.Admin("god");
            Check.That(admin.P.Cheats == Cheats.God, "an admin can't use god mode although cheats are on");
            Check.That(player.Chat.Any(c => c.Contains("admin") && c.Contains("god mode")), "the others aren't told who has god mode");

            t.Game.Commands.Execute("admin_remove #" + admin.P.Id, TFVR.Server.CommandContext.ServerConsole());
            Check.That(admin.P.Cheats == Cheats.None, "someone who is no longer an admin keeps god mode");
        }

        [Test("God mode: nothing hurts you, until cheats are turned off")]
        private static void God()
        {
            using var t = new TestServer("cp_mesa");
            var host = t.Join("host", "runner", Team.Red);
            var enemy = t.Join("enemy", "rocketeer", Team.Blue);
            t.StartRound();
            host.Admin("sv_cheats 1; god");
            void Hit() => t.Game.Damage(host.P, enemy.P, 50, 0, DamageFlags.None, host.P.Center);
            Hit();
            Check.Near(125, host.P.Health, 0.1f, "health after a hit in god mode");
            Check.That(host.Latest.Local.Cheats == (Cheats.God | Cheats.Allowed), "the game isn't told about god mode");
            t.Game.Kill(host.P, null, -1, DamageFlags.Environment);
            Check.That(!host.P.Alive, "a deadly pit doesn't kill in god mode, so you would be stuck in it");
            t.Until(() => host.P.Alive, "the host to respawn", 20);
            t.Skip(2);
            Hit();
            Check.Near(125, host.P.Health, 0.1f, "health after a hit in the next life");

            host.Admin("sv_cheats 0");
            Check.Equal(Cheats.None, host.P.Cheats, "cheats after turning them off");
            Hit();
            Check.Near(75, host.P.Health, 0.1f, "health after a hit without god mode");
        }

        [Test("Endless ammo: the gun never runs dry, and does again afterwards")]
        private static void InfiniteAmmo()
        {
            using var t = new TestServer("cp_mesa");
            var host = t.Join("host", "marksman", Team.Red);
            host.Hold(0);
            t.Skip(0.5f);
            host.Fire(0);
            Check.Equal(0, host.Weapon(0).Clip, "rounds in the rifle after a shot");
            host.Admin("sv_cheats 1; infammo");
            for (var i = 0; i < 3; i++) host.Fire(0);
            Check.Equal(1, host.Weapon(0).Clip, "rounds in the rifle after three shots with endless ammo");
            Check.Equal(24, host.Weapon(0).Reserve, "spare rounds after that");
            host.Admin("infammo");
            host.Fire(0);
            Check.Equal(0, host.Weapon(0).Clip, "rounds in the rifle after a shot without it");
        }

        [Test("Flight: the server lets you fly at full speed without pulling you back")]
        private static void Fly()
        {
            using var t = new TestServer("cp_mesa");
            var host = t.Join("host", "bulwark", Team.Red);
            host.Admin("sv_cheats 1; fly");
            Check.That((host.Latest.Local.Cheats & Cheats.Fly) != 0, "the game isn't told to fly");
            var from = new Vec3(0, 12, 0);
            host.Place(from);
            var teleports = host.P.TeleportId;
            const float gap = 0.5f; // s between messages: a bad connection
            for (var i = 1; i <= 6; i++)
            {
                t.Skip(gap);
                host.Hold(0, pose: PlayerPose.Standing(from + new Vec3(0, 0, GameConstants.CheatFlySpeed * gap * i), 0));
            }
            Check.Equal(teleports, host.P.TeleportId, "times the server moved the player");
            Check.Near(GameConstants.CheatFlySpeed * gap * 6, host.P.Feet.z, 0.1f, "metres flown");
        }
    }
}