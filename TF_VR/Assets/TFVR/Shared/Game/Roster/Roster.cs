// The built-in roster. Each class has its own file in this folder (Runner.cs, Rocketeer.cs, ...) holding the class
// itself and every weapon it can pick, grouped by slot. To add a weapon: copy one in the class file, give it a new
// Id and Name, set Slot (0 primary, 1 secondary, 2 melee), change its numbers. It appears on the loadout screen.
// Class order here is the order on the class menu.
using System.Collections.Generic;

namespace TFVR.Shared.Game
{
    public static partial class Roster
    {
        public static void AddAll(GameDefs d)
        {
            Add(d, Runner(), RunnerWeapons());
            Add(d, Rocketeer(), RocketeerWeapons());
            Add(d, Bulwark(), BulwarkWeapons());
            Add(d, Mender(), MenderWeapons());
            Add(d, Bomber(), BomberWeapons());
            Add(d, Marksman(), MarksmanWeapons());
        }

        private static void Add(GameDefs d, ClassDef c, IEnumerable<WeaponDef> weapons)
        {
            d.Classes.Add(c);
            foreach (var w in weapons)
            {
                if (string.IsNullOrEmpty(w.ClassId)) w.ClassId = c.Id;
                d.Weapons.Add(w);
            }
        }
    }
}
