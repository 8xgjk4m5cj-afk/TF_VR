// The heavy's Blast Door: a shield in the hand that covers everything but the head.
using System.Linq;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Net;

namespace TFVR.Tests
{
    internal static class HeavyTests
    {
        private const int Melee = 2;
        private static readonly Vec3 Mesa = new Vec3(0, 1.6f, 0); // cp_mesa: the open platform in the middle
        private static readonly Vec3 Belly = new Vec3(0, 1.3f, 0), Shins = new Vec3(0, 0.45f, 0);

        /// <summary>The heavy on the platform looking along +Z, the shield in front of the belly, pointing ahead.</summary>
        private static PlayerPose Shielded(float yaw = 0f, float reach = 0.35f, bool leftHand = false)
        {
            var pose = PlayerPose.Standing(Mesa, yaw);
            var hand = new Vec3(0, 1.1f, 0) + Vec3.FromYaw(yaw) * reach;
            if (leftHand) pose.LeftPos = hand;
            else pose.RightPos = hand;
            pose.AimPos = hand;
            return pose;
        }

        private static (TestPlayer heavy, TestPlayer enemy) Setup(TestServer t, string enemyClass, params string[] enemyWeapons)
        {
            var heavy = t.Join("heavy", "bulwark", Team.Blue, "blast_door");
            var enemy = t.Join("enemy", enemyClass, Team.Red, enemyWeapons);
            t.StartRound();
            Carry(t, heavy, Shielded());
            return (heavy, enemy);
        }

        private static void Carry(TestServer t, TestPlayer heavy, PlayerPose pose, int slot = Melee, StateButtons buttons = StateButtons.None)
        {
            heavy.Place(pose.Position, 0);
            heavy.Hold(slot, buttons, pose);
            t.Skip(0.5f);
        }

        /// <summary>Health the heavy loses to one shot from <paramref name="from"/> at <paramref name="at"/> (relative to his feet).</summary>
        private static float Shoot(TestServer t, TestPlayer enemy, TestPlayer heavy, Vec3 from, Vec3 at)
        {
            enemy.Place(Mesa + from, Vec3.YawOf(-from));
            enemy.Hold(0);
            enemy.Weapon(0).Clip = 1;
            heavy.P.Health = heavy.P.MaxHealth;
            enemy.Fire(0, (Mesa + at - enemy.P.Pose.AimWorld).Normalized);
            t.Skip(0.5f); // a rocket has to get there
            return heavy.P.MaxHealth - heavy.P.Health;
        }

        private static readonly Vec3 Front = new Vec3(0, 0, 4), Back = new Vec3(0, 0, -4), Side = new Vec3(4, 0, 0);

        [Test("The Blast Door stops bullets from the front; the head, the back and the sides are open")]
        private static void StopsBullets()
        {
            using var t = new TestServer("cp_mesa");
            var (heavy, sniper) = Setup(t, "marksman");
            var head = heavy.P.HeadWorld - Mesa;
            Check.Equal(0f, Shoot(t, sniper, heavy, Front, Belly), "damage to the belly from the front");
            Check.Equal(0f, Shoot(t, sniper, heavy, Front, Shins), "damage to the shins from the front");
            Check.That(Shoot(t, sniper, heavy, Front, head) > 0, "a shot at the head from the front doesn't hurt");
            Check.That(Shoot(t, sniper, heavy, Back, Belly) > 0, "a shot in the back doesn't hurt");
            Check.That(Shoot(t, sniper, heavy, Side, Belly) > 0, "a shot from the side doesn't hurt");

            Carry(t, heavy, Shielded(reach: 0.1f));
            Check.Equal(0f, Shoot(t, sniper, heavy, Front, Belly), "damage with the shield held close to the body");
            Check.That(Shoot(t, sniper, heavy, Front, head) > 0, "held close, it covers the head");

            Carry(t, heavy, Shielded(), slot: 0);
            Check.That(Shoot(t, sniper, heavy, Front, Belly) > 0, "the shield works while the minigun is out");
        }

        [Test("Shots are stopped where the shooter saw the Blast Door")]
        private static void StopsWhatTheShooterSaw()
        {
            using var t = new TestServer("cp_mesa");
            var (heavy, sniper) = Setup(t, "marksman");
            sniper.Place(Mesa + Front, 180);
            sniper.Hold(0);
            float Damage(bool asSeenBefore)
            {
                Carry(t, heavy, Shielded());
                var before = t.Game.Now - 0.02f;
                heavy.Hold(Melee, StateButtons.None, Shielded(yaw: 180)); // turns round
                t.Skip(0.1f);
                heavy.P.Health = heavy.P.MaxHealth;
                sniper.Weapon(0).Clip = 1;
                var from = sniper.P.Pose.AimWorld;
                var msg = new FireMsg { Slot = 0, Origin = from, Direction = (Mesa + Belly - from).Normalized, RenderTime = asSeenBefore ? before : t.Game.Now };
                sniper.Send(C2S.Fire, w => msg.Write(w));
                sniper.Sync();
                t.Skip(2);
                return heavy.P.MaxHealth - heavy.P.Health;
            }
            Check.Equal(0f, Damage(asSeenBefore: true), "damage when the shooter still saw the shield in front");
            Check.That(Damage(asSeenBefore: false) > 0, "the shield still protects after turning away");
        }

        [Test("The Blast Door stops rockets and their shove, also for a teammate behind it")]
        private static void StopsRockets()
        {
            using var t = new TestServer("cp_mesa");
            var (heavy, soldier) = Setup(t, "rocketeer");
            var friend = t.Join("friend", "marksman", Team.Blue);
            t.Skip(t.Game.MpSpawnProtect.Float + 0.5f);
            friend.Place(Mesa - new Vec3(0, 0, 0.9f), 0);
            friend.Hold(0);
            foreach (var reach in new[] { 0.35f, 0.1f })
            {
                Carry(t, heavy, Shielded(reach: reach));
                heavy.Shoves.Clear();
                var friendHealth = friend.P.Health;
                Check.Equal(0f, Shoot(t, soldier, heavy, Front, Belly), $"damage from a rocket, hand {reach} m out");
                Check.Equal(0, heavy.Shoves.Count(v => v.Length > 0.01f), $"shoves from a rocket, hand {reach} m out");
                Check.Equal(friendHealth, friend.P.Health, $"health of the teammate behind, hand {reach} m out");
                Check.That(heavy.Damage.Any(d => d.Flags == DamageFlags.Blocked), "the heavy isn't told that the shield stopped it");
                Check.That(soldier.Damage.Any(d => d.Flags == DamageFlags.Blocked), "the soldier isn't told that the shield stopped it");
            }
            friend.Place(Mesa + new Vec3(4, 0, 4), 0);
            Check.That(Shoot(t, soldier, heavy, Back, Belly) > 0, "a rocket in the back doesn't hurt");
            Check.That(heavy.Shoves.Count > 0, "a rocket in the back doesn't shove");
        }

        [Test("The Blast Door stops melee from the front, but not over the top or from behind")]
        private static void StopsMelee()
        {
            using var t = new TestServer("cp_mesa");
            var (heavy, scout) = Setup(t, "runner");
            float Swing(Vec3 from, Vec3 weapon)
            {
                scout.Place(Mesa + from, Vec3.YawOf(-from));
                scout.Hold(Melee);
                t.Skip(1);
                heavy.P.Health = heavy.P.MaxHealth;
                scout.Melee(Melee, heavy, Mesa + weapon);
                return heavy.P.MaxHealth - heavy.P.Health;
            }
            Check.Equal(0f, Swing(new Vec3(0, 0, 1.6f), new Vec3(0, 1.3f, 0.9f)), "damage from a swing at the shield");
            Check.Equal(0f, Swing(new Vec3(0, 0, 1.3f), new Vec3(0, 1.3f, 0.4f)), "damage from a swing that pokes through the shield");
            Check.That(Swing(new Vec3(0, 0, 1.2f), new Vec3(0, 2.5f, 0.5f)) > 0, "a swing over the top doesn't hurt");
            Check.That(Swing(new Vec3(0, 0, -1.2f), new Vec3(0, 1.3f, -0.6f)) > 0, "a swing from behind doesn't hurt");
        }

        [Test("The Blast Door gives no speed and no resistance, and still hits")]
        private static void NoBonusButABash()
        {
            using var t = new TestServer("cp_mesa");
            var (heavy, scout) = Setup(t, "runner");
            var def = heavy.Weapon(Melee).Def;
            Check.Equal("blast_door", def.Id, "melee weapon");
            Check.Equal(1f, def.ActiveMoveScale, "speed while it is out");
            Check.Equal(1f, def.ActiveDamageTaken, "damage taken while it is out");
            scout.Place(Mesa + new Vec3(0, 0, 1.2f), 180);
            scout.Hold(0);
            t.Skip(0.2f);
            var health = scout.P.Health;
            heavy.Melee(Melee, scout, Mesa + new Vec3(0, 1.1f, 0.8f));
            Check.Near(health - def.Damage, scout.P.Health, 0.5f, "health of the scout after a bash");
        }

        [Test("A left-handed heavy's Blast Door is in the left hand, for the server and for everyone who looks")]
        private static void LeftHanded()
        {
            using var t = new TestServer("cp_mesa");
            var (heavy, sniper) = Setup(t, "marksman");
            var pose = Shielded(leftHand: true);
            pose.RightPos = new Vec3(0.5f, 0.8f, -0.4f); // the empty hand, behind the back
            Carry(t, heavy, pose, buttons: StateButtons.LeftHanded);
            Check.Equal(0f, Shoot(t, sniper, heavy, Front, Belly), "damage from the front");
            var seen = sniper.Latest.Players.First(p => p.Id == heavy.P.Id).Pose;
            Check.Near(0f, Vec3.Distance(pose.LeftPos, seen.RightPos), 0.01f, "distance between the hand with the weapon and where others see the weapon");
            Check.Near(0f, Vec3.Distance(pose.RightPos, seen.LeftPos), 0.01f, "distance between the empty hand and where others see it");
        }
    }
}
