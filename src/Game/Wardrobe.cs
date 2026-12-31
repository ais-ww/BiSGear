using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Inventory;
using Dalamud.Plugin.Services;
using BiSGear.Core;

namespace BiSGear.Game;

internal sealed class Wardrobe(IGameInventory inventory, ItemBook book)
{
    private static readonly GameInventoryType[] Containers =
    [
        GameInventoryType.EquippedItems,
        GameInventoryType.ArmoryMainHand,
        GameInventoryType.ArmoryOffHand,
        GameInventoryType.ArmoryHead,
        GameInventoryType.ArmoryBody,
        GameInventoryType.ArmoryHands,
        GameInventoryType.ArmoryLegs,
        GameInventoryType.ArmoryFeets,
        GameInventoryType.ArmoryEar,
        GameInventoryType.ArmoryNeck,
        GameInventoryType.ArmoryWrist,
        GameInventoryType.ArmoryRings,
        GameInventoryType.Inventory1,
        GameInventoryType.Inventory2,
        GameInventoryType.Inventory3,
        GameInventoryType.Inventory4,
    ];

    public IReadOnlyList<Owned> Holding(GearSet set)
    {
        var wanted = set.Items.Values.Select(piece => piece.Id).ToHashSet();
        var owned = new List<Owned>();
        foreach (var container in Containers)
        {
            foreach (var item in inventory.GetInventoryItems(container))
            {
                if (item.IsEmpty || !wanted.Contains(item.BaseItemId))
                    continue;

                var materia = new List<uint>();
                var relic = new List<(string Stat, int Value)>();
                var types = item.Materia;
                var grades = item.MateriaGrade;
                for (var i = 0; i < types.Length && i < grades.Length; i++)
                {
                    if (types[i] == 0)
                        continue;

                    if (book.RelicStat(types[i], grades[i]) is { } stat)
                        relic.Add(stat);
                    else
                        materia.Add(book.MateriaItem(types[i], grades[i]));
                }

                owned.Add(new Owned(item.BaseItemId, materia, container == GameInventoryType.EquippedItems, relic));
            }
        }

        return owned;
    }
}
