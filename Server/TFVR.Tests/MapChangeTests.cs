// The server's clock starts again at 0 on every map. Anything that remembers a time from the old map and isn't reset
// then waits for a moment that is the whole length of the last map away.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TFVR.Server;
using TFVR.Shared;
using TFVR.Shared.Net;

namespace TFVR.Tests
{
    internal static class MapChangeTests
    {
        private const float Match = 30 * 60; // seconds: one full map

        [Test("Reloading by hand still works after the match moves on to the next map")]
        private static void HandReloadAfterMapChange()
        {
            using var t = new TestServer("cp_mesa");
            var scout = t.Join("scout", "runner", Team.Red);
            const int pistol = 1;
            scout.Hold(pistol);
            t.Skip(Match);

            // Near the end of cp_mesa: shoot, reload by hand. This has always worked.
            t.Skip(0.5f);
            for (var i = 0; i < 4; i++) scout.Fire(pistol);
            Check.Equal(8, scout.Weapon(pistol).Clip, "pistol clip after 4 shots on cp_mesa");
            scout.InsertRound(pistol);
            Check.Equal(12, scout.Weapon(pistol).Clip, "pistol clip after a hand reload on cp_mesa");

            t.ChangeLevel("ctf_drydock");
            scout.Hold(pistol);
            t.Skip(0.5f);
            Check.Equal(36, scout.Weapon(pistol).Reserve, "spare pistol ammo at spawn on ctf_drydock");
            for (var i = 0; i < 12; i++) scout.Fire(pistol);
            Check.Equal(0, scout.Weapon(pistol).Clip, "pistol clip after emptying it on ctf_drydock");
            scout.InsertRound(pistol);
            Check.Equal(12, scout.Weapon(pistol).Clip, "pistol clip after a hand reload on ctf_drydock");
            Check.Equal(24, scout.Weapon(pistol).Reserve, "spare pistol ammo after that reload");
        }

        [Test("Chat (and !commands) still work after the match moves on to the next map")]
        private static void ChatAfterMapChange()
        {
            using var t = new TestServer("cp_mesa");
            var scout = t.Join("scout", "runner", Team.Red);
            t.Skip(Match);
            scout.Say("last words on mesa");
            Check.That(scout.Chat.Contains("last words on mesa"), "chat didn't come through on cp_mesa");
            t.ChangeLevel("ctf_drydock");
            t.Skip(3);
            scout.Say("hello drydock");
            Check.That(scout.Chat.Contains("hello drydock"), "chat didn't come through on ctf_drydock; the server said: " + string.Join(" / ", scout.Messages.TakeLast(2)));
        }

        [Test("Someone whose game crashed as the map changed is dropped, not left standing around for half an hour")]
        private static void CrashedPlayerTimesOutAfterMapChange()
        {
            using var t = new TestServer("cp_mesa");
            var scout = t.Join("scout", "runner", Team.Red);
            var crashed = t.Join("crashed", "runner", Team.Blue);
            t.Skip(Match);
            crashed.GoSilent();
            t.Game.ChangeLevel("ctf_drydock", "map rotation");
            t.Until(() => t.Game.Map.Name == "ctf_drydock" && scout.P.Alive, "the scout to spawn on ctf_drydock");
            t.Skip(t.Game.SvTimeout.Float + 5);
            Check.Equal(1, t.Game.Humans.Count(), "players left on the server");
        }

        /// <summary>
        /// The general rule, so the next forgotten timer is caught too: stamp EVERY number in a player, their weapons
        /// and their bot brain with a time from late in the old map, change map, and see what is still stuck there.
        /// A new field that fails this either needs a line in RestartClock (it's a time) or a line below (it isn't).
        /// </summary>
        [Test("No timer from the old map is left running on the new one")]
        private static void NoTimeSurvivesMapChange()
        {
            var notTimes = new HashSet<string>
            {
                "ServerPlayer.Health", "ServerPlayer.BodyScale", "ServerPlayer.PingMs", "ServerPlayer.ShieldHp", "ServerPlayer.KritzCharge",
                "ServerPlayer.MatchedSpeed", "ServerPlayer.ImpulseSpeedAllowance", "ServerPlayer.HealingDone", "ServerPlayer.ChatAllowance",
                "BotBrain.Yaw", "BotBrain.StrafeSign", "BotBrain.JumpsUsed", "BotBrain.StuckTimer", "WeaponState.SpinUp",
                "GameServer.nextHeartbeat", // internet server list only; LoadLevel brings it forward when that is in use
            };
            using var t = new TestServer("cp_mesa");
            t.Join("scout", "runner", Team.Red);
            t.Game.AddBot(Team.Blue);
            t.Skip(Match);

            var before = t.Game.Now;
            foreach (var (owner, field) in Floats(t.Game)) if (!notTimes.Contains(Name(field))) field.SetValue(owner, before);
            t.Game.ChangeLevel("ctf_drydock", "map rotation");
            t.Tick();
            Check.Equal("ctf_drydock", t.Game.Map.Name, "map");
            var stuck = Floats(t.Game).Where(x => !notTimes.Contains(Name(x.field)) && (float)x.field.GetValue(x.owner) > 60f)
                .Select(x => Name(x.field)).Distinct().ToList();
            Check.That(stuck.Count == 0, "still set to a time from the old map: " + string.Join(", ", stuck));
        }

        private static string Name(FieldInfo f) => f.DeclaringType.Name + "." + f.Name;

        private static IEnumerable<(object owner, FieldInfo field)> Floats(GameServer game)
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var f in typeof(GameServer).GetFields(any)) if (f.FieldType == typeof(float) && !f.Name.StartsWith("<")) yield return (game, f);
            foreach (var p in game.Players)
                foreach (var owner in new object[] { p, p.Bot }.Concat(p.Weapons).Where(o => o != null))
                    foreach (var f in owner.GetType().GetFields(any)) if (f.FieldType == typeof(float)) yield return (owner, f);
        }
    }
}
