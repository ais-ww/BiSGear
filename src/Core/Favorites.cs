using System.Collections.Generic;
using System.Linq;

namespace BiSGear.Core;

public static class Favorites
{
    public static string Key(string job, string section, GearSet set) =>
        $"{job}|{section}|{set.Name}|{string.Join(',', set.Items.OrderBy(item => item.Key).Select(item => item.Value.Id))}";

    public static IReadOnlyList<GearSet> Order(string job, string section, IReadOnlyList<GearSet> sets, ICollection<string> starred)
    {
        var first = sets.Where(set => !set.Separator && starred.Contains(Key(job, section, set))).ToList();
        if (first.Count == 0)
            return sets;

        var rest = sets.Where(set => !first.Contains(set)).ToList();
        rest = rest.Where((set, i) => !set.Separator || i + 1 < rest.Count && !rest[i + 1].Separator).ToList();
        return [.. first, .. rest];
    }
}
