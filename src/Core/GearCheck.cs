using System.Collections.Generic;
using System.Linq;

namespace BiSGear.Core;

public sealed record Owned(uint Id, IReadOnlyList<uint> Materia, bool Equipped,
    IReadOnlyList<(string Stat, int Value)>? RelicStats = null);

public enum Have
{
    Missing,
    Stored,
    Equipped,
}

public sealed record Mark(Have Item, IReadOnlyList<bool> Materia, bool? Relic = null);

public static class GearCheck
{
    public static IReadOnlyDictionary<Slot, Mark> Compare(GearSet set, IReadOnlyList<Owned> owned)
    {
        var marks = set.Items.ToDictionary(item => item.Key,
            item => new Mark(Have.Missing, new bool[item.Value.Materia.Count], Same(item.Value.RelicStats, null)));
        var pairs = from item in set.Items
                    from index in Enumerable.Range(0, owned.Count)
                    where owned[index].Id == item.Value.Id
                    let found = Found(item.Value.Materia, owned[index].Materia)
                    let relic = Same(item.Value.RelicStats, owned[index].RelicStats)
                    orderby owned[index].Equipped descending, found.Count(hit => hit) descending, relic == true descending, item.Key
                    select (Slot: item.Key, Index: index, Found: found, Relic: relic);

        var taken = new HashSet<int>();
        foreach (var (slot, index, found, relic) in pairs)
        {
            if (marks[slot].Item == Have.Missing && taken.Add(index))
                marks[slot] = new Mark(owned[index].Equipped ? Have.Equipped : Have.Stored, found, relic);
        }

        return marks;
    }

    private static bool? Same(IReadOnlyList<(string Stat, int Value)>? wanted, IReadOnlyList<(string Stat, int Value)>? held) =>
        wanted is { Count: > 0 }
            ? held != null && wanted.OrderBy(stat => stat).SequenceEqual(held.OrderBy(stat => stat))
            : null;

    private static bool[] Found(IReadOnlyList<uint> wanted, IReadOnlyList<uint> melded)
    {
        var left = melded.ToList();
        return wanted.Select(materia => left.Remove(materia)).ToArray();
    }
}
