// The medic: the barrier shield, and the two heal beams that work like TF2's medi guns.
using System.Linq;
using TFVR.Server;
using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Net;

namespace TFVR.Tests
{
    internal static class MedicTests
    {
        private const int Beam = 0, Syringes = 1;
        private static readonly Vec3 Mesa = new Vec3(0, 1.6f, 0); // cp_mesa: the open platform in the middle

        [Test("The medic's shield is open while its button is held, and closed otherwise")]
        private static void ShieldIsHeld()
        {
            using var t = new TestServer("cp_mesa");
            var medic = t.Join("medic", "mender", Team.Red, "triage_beam");
            foreach (var (slot, button, says) in new[]
            {
                (Beam, StateButtons.Fire, "main trigger, Triage Beam out"), (Beam, StateButtons.Special, "Special, Triage Beam out"),
                (Syringes, StateButtons.Special, "Special, syringe gun out"),
            })
            {
                medic.Hold(slot);
                t.Skip(1);
                Check.That(!medic.P.ShieldUp, says + ": the shield is open before the button is pressed");
                medic.Hold(slot, button);
                Check.That(medic.P.ShieldUp, says + ": the shield doesn't open");
                t.Skip(3);
                Check.That(medic.P.ShieldUp, says + ": the shield closes while the button is held");
                medic.Hold(slot);
                Check.That(!medic.P.ShieldUp, says + ": the shield stays open after letting go");
            }
            medic.Hold(Syringes, StateButtons.Fire);
            Check.That(!medic.P.ShieldUp, "the syringe gun's trigger opens the shield");
        }

        [Test("A shield button still held when a new round starts holds the shield open")]
        private static void ShieldHeldIntoNewRound()
        {
            using var t = new TestServer("cp_mesa");
            var medic = t.Join("medic", "mender", Team.Red, "triage_beam");
            t.Join("enemy", "bulwark", Team.Blue);
            t.StartRound();
            medic.Hold(Beam, StateButtons.Fire);
            Check.That(medic.P.ShieldUp, "the shield doesn't open");
            t.Game.Rules.StartRound();
            t.Skip(0.5f);
            Check.That(medic.P.ShieldUp, "the shield stays shut in the new round until you let go and press again");
        }

        [Test("A broken shield needs a new press, so a held button doesn't make it flicker")]
        private static void BrokenShieldNeedsNewPress()
        {
            using var t = new TestServer("cp_mesa");
            var medic = t.Join("medic", "mender", Team.Red, "triage_beam");
            medic.Hold(Beam, StateButtons.Special);
            medic.P.ShieldHp = 1;
            t.Skip(0.5f);
            Check.That(medic.P.ShieldBroken && !medic.P.ShieldUp, "the shield didn't break when its energy ran out");
            t.Skip(medic.P.ShieldSpec.Cooldown + 2);
            Check.That(!medic.P.ShieldBroken && medic.P.ShieldHp > 0, "the shield doesn't recharge after the cooldown");
            Check.That(!medic.P.ShieldUp, "the shield opened again by itself");
            medic.Hold(Beam);
            medic.Hold(Beam, StateButtons.Special);
            Check.That(medic.P.ShieldUp, "the shield doesn't open on a new press");
        }

        [Test("Healing fills the Guardian Beam in 40 s and the Fury Beam in 32 s, slower on someone already topped up")]
        private static void ChargeTimes()
        {
            using var t = new TestServer("cp_mesa");
            Check.Equal(-1, t.Game.Defs.WeaponIndexOf("heal_beam"), "the old Heal Beam");
            foreach (var (pick, seconds) in new[] { ("guardian_beam", 40f), ("fury_beam", 32f) })
            {
                // The Guardian Beam is what you get without picking anything.
                var medic = pick == "guardian_beam" ? t.Join(pick, "mender", Team.Red) : t.Join(pick, "mender", Team.Red, pick);
                var patient = t.Join("patient of " + pick, "bulwark", Team.Red);
                Check.Equal(pick, medic.Weapon(Beam).Def.Id, "beam");
                Heal(medic, patient);

                float Fill(float health, float duration)
                {
                    medic.P.BeamCharge = 0;
                    var start = t.Game.Now;
                    while (t.Game.Now - start < duration) { patient.P.Health = patient.P.MaxHealth * health; t.Skip(0.01f); }
                    return medic.P.BeamCharge;
                }
                Check.Near(10 / seconds, Fill(0.5f, 10), 0.01f, pick + ": charge after 10 s on a hurt patient");
                Check.Near(10 / seconds / 2, Fill(1.5f, 10), 0.01f, pick + ": charge after 10 s on a fully overhealed patient");
                t.Game.Rules.State = RoundState.Setup;
                t.Game.Rules.StateEndsAt = float.PositiveInfinity;
                Check.Near(10 / seconds * 3, Fill(0.5f, 10), 0.02f, pick + ": charge after 10 s of setup time");
                t.Game.Rules.State = RoundState.WaitingForPlayers;

                Fill(0.5f, seconds + 1);
                Check.Equal(1f, medic.P.BeamCharge, pick + ": charge after " + seconds + " s");
                Check.Equal(1f, medic.Latest.Local.BeamCharge, pick + ": charge on the medic's HUD");
                medic.Hold(Beam);
                patient.ChooseClass("runner"); // out of the way of the next pair
                patient.Place(new Vec3(0, 0.05f, -58));
                medic.Place(new Vec3(2, 0.05f, -58));
            }
        }

        [Test("A charged Guardian Beam: nothing hurts the medic and patient for 8 s, but blasts still shove them")]
        private static void GuardianProtects()
        {
            using var t = new TestServer("cp_mesa");
            var medic = t.Join("medic", "mender", Team.Red);
            var patient = t.Join("patient", "bulwark", Team.Red);
            var soldier = t.Join("soldier", "rocketeer", Team.Blue);
            t.StartRound();
            Heal(medic, patient);
            soldier.Place(patient.P.Feet + new Vec3(3, 0, 0), -90);
            soldier.Hold(0);

            medic.P.BeamCharge = 0.99f;
            medic.Hold(Beam, StateButtons.Fire | StateButtons.Special);
            Check.That(!medic.P.BeamChargeOn, "a charge that isn't full could be used");
            Check.That(medic.Messages.Contains("Charge 99%"), "no word about the missing charge");
            medic.Hold(Beam, StateButtons.Fire);

            medic.P.BeamCharge = 1;
            medic.Hold(Beam, StateButtons.Fire | StateButtons.Special);
            var start = t.Game.Now;
            medic.Hold(Beam, StateButtons.Fire);
            soldier.Fire(0);
            t.Game.Damage(medic.P, soldier.P, 1000, 0, DamageFlags.None, medic.P.Center);
            Check.Equal(0, patient.Damage.Count + medic.Damage.Count, "hits that did damage");
            Check.That(patient.Shoves.Count > 0, "the rocket didn't shove the patient");
            Check.That(soldier.Latest.Players.Count(p => p.Protected) == 2, "the enemy can't see who is protected");
            Check.That(medic.Latest.Local.Protected && medic.Latest.Local.BeamChargeOn, "the medic's HUD doesn't know");

            t.Skip(7.5f - (t.Game.Now - start));
            Check.That(medic.P.Protected(t.Game.Now) && patient.P.Protected(t.Game.Now), "protection ended before 8 s");
            Check.Near(0.06f, medic.P.BeamCharge, 0.03f, "charge left after 7.5 s");
            t.Skip(2);
            Check.That(!medic.P.BeamChargeOn && !medic.P.Protected(t.Game.Now) && !patient.P.Protected(t.Game.Now), "protection goes on after 9 s");
            t.Game.Damage(patient.P, soldier.P, 10, 0, DamageFlags.None, patient.P.Center);
            t.Skip(0.1f);
            Check.Equal(1, patient.Damage.Count, "hits that did damage afterwards");
        }

        [Test("The Guardian Beam only protects while it is out, and its charge keeps running down regardless")]
        private static void GuardianNeedsTheBeam()
        {
            using var t = new TestServer("cp_mesa");
            var medic = t.Join("medic", "mender", Team.Red);
            var patient = t.Join("patient", "bulwark", Team.Red);
            Heal(medic, patient);
            medic.P.BeamCharge = 1;
            medic.Hold(Syringes);
            medic.Hold(Syringes, StateButtons.Special);
            Check.That(!medic.P.BeamChargeOn, "the charge could be used with the syringe gun out");

            medic.Hold(Beam, StateButtons.Fire);
            medic.Hold(Beam, StateButtons.Fire | StateButtons.Special);
            t.Skip(0.2f);
            Check.That(patient.P.Protected(t.Game.Now), "the patient isn't protected");
            medic.Hold(Syringes);
            t.Skip(0.5f);
            Check.That(patient.P.Protected(t.Game.Now) && medic.P.Protected(t.Game.Now), "protection should wear off over a second");
            t.Skip(0.7f);
            Check.That(!patient.P.Protected(t.Game.Now) && !medic.P.Protected(t.Game.Now), "still protected with the beam put away");
            var charge = medic.P.BeamCharge;
            t.Skip(1);
            Check.Near(charge - 1 / 8f, medic.P.BeamCharge, 0.01f, "charge a second later");
        }

        [Test("A charged Fury Beam: every shot of the patient is a crit, not the medic's, until the beam lets go")]
        private static void FuryCrits()
        {
            using var t = new TestServer("cp_mesa");
            var medic = t.Join("medic", "mender", Team.Red, "fury_beam");
            var patient = t.Join("patient", "marksman", Team.Red);
            var enemy = t.Join("enemy", "bulwark", Team.Blue);
            t.StartRound();
            Heal(medic, patient);
            enemy.Place(patient.P.Feet + new Vec3(0, 0, 4), 180);
            patient.Hold(1); // the marksman's secondary: a gun without headshots or charge

            DamageFlags Shoot()
            {
                enemy.P.Health = enemy.P.MaxHealth;
                patient.Damage.Clear();
                patient.Weapon(1).Fill();
                patient.Hold(1, patient.Weapon(1).Def.Automatic ? StateButtons.Fire : StateButtons.None);
                if (patient.Weapon(1).Def.Automatic) { t.Skip(0.3f); patient.Hold(1); }
                else patient.Fire(1);
                Check.That(patient.Damage.Count > 0, "the patient's shot missed");
                return patient.Damage[0].Flags;
            }
            Check.That((Shoot() & DamageFlags.Crit) == 0, "a crit before the charge was used");
            medic.P.BeamCharge = 1;
            medic.Hold(Beam, StateButtons.Fire | StateButtons.Special);
            t.Skip(0.1f);
            Check.That((Shoot() & DamageFlags.Crit) != 0, "the patient's shot wasn't a crit");
            Check.That(patient.Latest.Local.CritBoosted && !medic.Latest.Local.CritBoosted, "crits should be for the patient only");
            Check.That(!patient.P.Protected(t.Game.Now), "the Fury Beam protects");
            medic.Hold(Beam);
            t.Skip(0.1f);
            Check.That((Shoot() & DamageFlags.Crit) == 0, "still crits after the beam let go");
        }

        [Test("Protected players can't carry a flag, and a medic who carries one can't use the charge")]
        private static void ProtectedCantCarryFlag()
        {
            using var t = new TestServer("ctf_drydock");
            var medic = t.Join("medic", "mender", Team.Red);
            var patient = t.Join("patient", "bulwark", Team.Red);
            t.Join("enemy", "runner", Team.Blue);
            t.StartRound();
            var flag = new Vec3(0, 0.04f, 60);
            Heal(medic, patient, flag);
            t.Skip(0.2f);
            Check.That(patient.P.HasFlag, "the patient didn't pick up the flag");
            medic.P.BeamCharge = 1;
            medic.Hold(Beam, StateButtons.Fire | StateButtons.Special);
            t.Skip(1);
            Check.That(!patient.P.HasFlag, "the protected patient still has the flag");
            medic.Hold(Beam);
            t.Skip(1.5f);
            Check.That(patient.P.HasFlag, "the patient can't take the flag again after the protection ended");

            patient.P.Alive = false; // out of the way; the flag stays where they were
            t.Skip(0.2f);
            medic.Place(flag);
            medic.P.BeamCharge = 1;
            medic.P.BeamChargeOn = false;
            t.Skip(1.5f);
            Check.That(medic.P.HasFlag, "the medic didn't pick up the flag");
            medic.Hold(Beam, StateButtons.Special);
            Check.That(!medic.P.BeamChargeOn, "the medic used the charge while carrying the flag");
        }

        [Test("Protected players don't capture a point, but they do block the other team")]
        private static void ProtectedDontCapture()
        {
            using var t = new TestServer("cp_mesa");
            var medic = t.Join("medic", "mender", Team.Red);
            var patient = t.Join("patient", "bulwark", Team.Red);
            var enemy = t.Join("enemy", "bulwark", Team.Blue);
            t.StartRound();
            var point = t.Game.Rules.Mode.Points[1];
            Heal(medic, patient);
            t.Skip(1);
            Check.That(point.Progress > 0 && point.CappingTeam == Team.Red, "two people on the point don't capture it");
            medic.P.BeamCharge = 1;
            medic.Hold(Beam, StateButtons.Fire | StateButtons.Special);
            t.Skip(0.2f);
            var progress = point.Progress;
            t.Skip(2);
            Check.That(point.Progress <= progress, "protected players capture");
            enemy.Place(Mesa + new Vec3(3, 0, 0));
            t.Skip(0.2f);
            Check.That(point.Contested, "protected players don't block the enemy");
        }

        [Test("A medic bot uses its full charge when an enemy comes close")]
        private static void BotUsesCharge()
        {
            using var t = new TestServer("cp_mesa");
            var patient = t.Join("patient", "bulwark", Team.Red);
            var enemy = t.Join("enemy", "bulwark", Team.Blue);
            t.StartRound();
            patient.Place(Mesa);
            var bot = ChargedBot(t, Mesa + new Vec3(0, 0, -3));
            t.Skip(3);
            Check.That(!bot.BeamChargeOn, "the bot wasted its charge without an enemy around");
            enemy.Place(Mesa + new Vec3(3, 0, 3), 180);
            for (var i = 0; i < 30 && !bot.BeamChargeOn; i++) t.Skip(0.1f);
            Check.That(bot.BeamChargeOn, "the bot didn't use its charge");
        }

        [Test("A medic bot doesn't make a flag carrier drop the flag with its Guardian Beam")]
        private static void BotSparesFlagCarrier()
        {
            using var t = new TestServer("ctf_drydock");
            var carrier = t.Join("carrier", "bulwark", Team.Red);
            var enemy = t.Join("enemy", "bulwark", Team.Blue);
            t.StartRound();
            var flag = new Vec3(0, 0.04f, 60);
            carrier.Place(flag);
            t.Skip(0.2f);
            Check.That(carrier.P.HasFlag, "nobody picked up the flag");
            var bot = ChargedBot(t, flag + new Vec3(0, 0, -3));
            enemy.Place(flag + new Vec3(3, 0, -5), 0);
            var healed = false;
            for (var i = 0; i < 30; i++)
            {
                t.Skip(0.1f);
                healed |= bot.HealTarget == carrier.P;
                Check.That(carrier.P.HasFlag, "the carrier dropped the flag");
            }
            Check.That(healed, "the bot never healed the carrier, so this test shows nothing");
        }

        [Test("A medic bot with a full charge and nobody to heal defends itself")]
        private static void ChargedBotDefendsItself()
        {
            using var t = new TestServer("cp_mesa");
            var far = t.Join("teammate far away", "bulwark", Team.Red);
            var enemy = t.Join("enemy", "bulwark", Team.Blue);
            t.StartRound();
            far.P.Alive = false;
            var bot = ChargedBot(t, Mesa);
            enemy.Place(Mesa + new Vec3(0, 0, 6), 180);
            t.Skip(2);
            Check.That(bot.ActiveSlot != Beam, "the bot only holds its beam while an enemy stands in front of it");
        }

        /// <summary>A red medic bot with a full Guardian Beam.</summary>
        private static ServerPlayer ChargedBot(TestServer t, Vec3 at)
        {
            var bot = t.Game.AddBot(Team.Red, t.Game.Defs.ClassIndexOf("mender"));
            for (var i = 0; i < 60 && !bot.Alive; i++) t.Skip(1);
            var index = t.Game.Defs.WeaponIndexOf("guardian_beam"); // bots take a random loadout
            bot.Weapons[Beam].WeaponIndex = index;
            bot.Weapons[Beam].Def = t.Game.Defs.Weapon(index);
            bot.Pose = PlayerPose.Standing(at, 0);
            bot.BeamCharge = 1;
            return bot;
        }

        /// <summary>Puts the two next to each other on the Mesa (or somewhere else) with the beam on the patient.</summary>
        private static void Heal(TestPlayer medic, TestPlayer patient, Vec3? at = null)
        {
            var spot = at ?? Mesa;
            patient.Place(spot);
            medic.Place(spot + new Vec3(0, 0, -3), 0);
            medic.Hold(Beam, StateButtons.Fire);
            Check.That(medic.P.HealTarget == patient.P, "the beam doesn't connect");
        }
    }
}
