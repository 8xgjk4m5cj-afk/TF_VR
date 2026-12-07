// What weapons do: ammo, reloading, damage.
using System.Threading;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Net;

namespace TFVR.Tests
{
    internal static class WeaponTests
    {
        [Test("Sniper rifles hold one round and shoot again only after a reload")]
        private static void RiflesHoldOneRound()
        {
            using var t = new TestServer("cp_mesa");
            foreach (var id in new[] { "rifle", "snap_rifle" })
            {
                var sniper = t.Join("sniper with " + id, "marksman", Team.Red, id);
                sniper.Hold(0);
                t.Skip(0.5f);
                Check.Equal(1, sniper.Weapon(0).Clip, id + ": rounds in the gun at spawn");
                sniper.Fire(0);
                Check.Equal(0, sniper.Weapon(0).Clip, id + ": rounds in the gun after a shot");
                sniper.Fire(0);
                Check.Equal(24, sniper.Weapon(0).Reserve, id + ": spare rounds after trying to shoot an empty gun");

                // By hand (VR): one round from the pouch, and it is ready again.
                sniper.InsertRound(0);
                Check.Equal(1, sniper.Weapon(0).Clip, id + ": rounds in the gun after loading one by hand");
                Check.Equal(23, sniper.Weapon(0).Reserve, id + ": spare rounds after that");
                sniper.InsertRound(0);
                Check.Equal(23, sniper.Weapon(0).Reserve, id + ": spare rounds after trying to load a second one");
                sniper.Fire(0);
                Check.Equal(0, sniper.Weapon(0).Clip, id + ": rounds in the gun after the second shot");
            }
        }

        [Test("On desktop a sniper rifle reloads itself in time for the next shot")]
        private static void RifleReloadsByTimer()
        {
            using var t = new TestServer("cp_mesa");
            foreach (var id in new[] { "rifle", "snap_rifle" })
            {
                var sniper = t.Join("sniper with " + id, "marksman", Team.Red, id);
                sniper.Hold(0, byHand: false);
                t.Skip(0.5f);
                for (var shot = 1; shot <= 5; shot++)
                {
                    sniper.Fire(0); // and waits as long as the gun needs between shots
                    Check.Equal(1, sniper.Weapon(0).Clip, $"{id}: rounds in the gun when shot {shot + 1} is due");
                    Check.Equal(24 - shot, sniper.Weapon(0).Reserve, $"{id}: spare rounds after shot {shot}");
                }
            }
        }

        [Test("On desktop an empty gun reloads when you take it out again, and when you pick up ammo")]
        private static void EmptyGunReloadsLater()
        {
            using var t = new TestServer("cp_mesa");
            var sniper = t.Join("sniper", "marksman", Team.Red);
            sniper.Hold(0, byHand: false);
            t.Skip(0.5f);
            sniper.Weapon(0).NextFire = 0;
            sniper.Send(C2S.Fire, w => new FireMsg { Slot = 0, Origin = sniper.P.Pose.AimWorld, Direction = sniper.P.Pose.AimDir, RenderTime = t.Game.Now }.Write(w));
            sniper.Hold(1, byHand: false); // in the middle of the reload
            Check.Equal(0, sniper.Weapon(0).Clip, "rounds in the rifle after the shot");
            t.Skip(3);
            sniper.Hold(0, byHand: false);
            t.Skip(2);
            Check.Equal(1, sniper.Weapon(0).Clip, "rounds in the rifle some time after taking it out again");

            sniper.Weapon(0).Clip = sniper.Weapon(0).Reserve = 0;
            t.Skip(2);
            sniper.Weapon(0).Reserve = 5; // what an ammo box does
            t.Skip(2);
            Check.Equal(1, sniper.Weapon(0).Clip, "rounds in the rifle after picking up ammo");

            sniper.Hold(0); // by hand, as in VR: nothing loads itself
            sniper.Weapon(0).Clip = 0;
            t.Skip(3);
            Check.Equal(0, sniper.Weapon(0).Clip, "rounds in the rifle when you load by hand and haven't");
        }

        [Test("The first shot after switching weapons counts")]
        private static void ShotAfterSwitch()
        {
            using var t = new TestServer("cp_mesa");
            var p = t.Join("player", "rocketeer", Team.Red);
            p.Hold(1);
            t.Skip(1);
            var before = p.Weapon(0).Clip;
            p.Hold(0, wait: false);
            t.Until(() => p.P.ActiveSlot == 0, "the switch");
            // The game shoots 0.25 s after the switch, and the server hears of the switch up to 1/45 s late.
            t.Skip(12.5f / t.Game.TickRate);
            p.Send(C2S.Fire, w => new FireMsg { Slot = 0, Origin = p.P.Pose.AimWorld, Direction = p.P.Pose.AimDir, RenderTime = t.Game.Now }.Write(w));
            Thread.Sleep(100); // let it arrive, so that it counts in the very next tick
            t.Tick();
            p.Sync();
            Check.Equal(before - 1, p.Weapon(0).Clip, "rockets left after shooting right after the switch");
        }
    }
}
