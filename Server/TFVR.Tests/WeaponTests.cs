// What weapons do: ammo, reloading, damage.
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
    }
}
