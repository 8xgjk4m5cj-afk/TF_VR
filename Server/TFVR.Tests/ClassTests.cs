using TFVR.Shared;
using TFVR.Shared.Game;
using TFVR.Shared.Net;

namespace TFVR.Tests
{
    /// <summary>Room for more classes than the six there are.</summary>
    internal static class ClassTests
    {
        [Test("With ten more classes, players can still join, get every weapon and play the last class")]
        private static void RoomForMoreClasses()
        {
            // Each new class is as big as the biggest there is: three slots with two weapons each, long texts.
            var classes = JsonValue.NewArray();
            var weapons = JsonValue.NewArray();
            var like = new GameDefs();
            Roster.AddAll(like);
            for (var c = 0; c < 10; c++)
            {
                var id = "extra" + c;
                var stock = JsonValue.NewArray();
                for (var slot = 0; slot < 3; slot++)
                for (var n = 0; n < 2; n++)
                {
                    var model = like.Weapon(like.SlotWeaponIndex(c % like.Classes.Count, slot)).ToJson();
                    weapons.Add(model.Set("id", id + "_" + slot + n).Set("class", id));
                    if (n == 0) stock.Add(JsonValue.From(id + "_" + slot + n));
                }
                classes.Add(like.Class(c % like.Classes.Count).ToJson().Set("id", id).Set("name", "Extra " + c).Set("weapons", stock));
            }
            using var t = new TestServer(JsonValue.NewObject().Set("classes", classes).Set("weapons", weapons), "cp_mesa");
            Check.Equal(like.Classes.Count + 10, t.Game.Defs.Classes.Count, "classes on the server");
            System.Console.WriteLine($"      class and weapon data: {GameDefs.CreateDefault().ToJson(false).Length / 1024} KB today, {t.Game.DefsJson.Length / 1024} KB with ten more classes");

            var p = t.Join("player", "extra9", Team.Red, "extra9_01");
            Check.Equal(t.Game.Defs.Classes.Count, p.Defs.Classes.Count, "classes the player knows");
            Check.Equal(t.Game.Defs.Weapons.Count, p.Defs.Weapons.Count, "weapons the player knows");
            Check.Equal("extra9", p.Defs.Class(p.P.ClassIndex).Id, "class played");
            Check.Equal("extra9_01", p.Weapon(0).Def.Id, "weapon carried");
            for (var i = 0; i < 11; i++) t.Game.AddBot(i % 2 == 0 ? Team.Blue : Team.Red); // bots pick from all classes
            t.StartRound();
            t.Skip(20);
        }
    }
}