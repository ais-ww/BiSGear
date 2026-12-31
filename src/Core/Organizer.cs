using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BiSGear.Core;

public sealed record Section(string Name, IReadOnlyList<GearSet> Sets);

public static partial class Organizer
{
    [GeneratedRegex(@"(?i:(?<![a-z])(DMU|UMAD|Kefka)(?![a-z])|Dancing Mad)")]
    private static partial Regex Dmu();

    [GeneratedRegex(@"(?i:(?<![a-z])FRU(?![a-z])|Futures Rewritten)")]
    private static partial Regex Fru();

    [GeneratedRegex(@"(?<![A-Za-z])TOP(?![A-Za-z])|(?i:Omega Protocol)")]
    private static partial Regex Top();

    [GeneratedRegex(@"(?i:(?<![a-z])DSR(?![a-z])|Dragonsong)")]
    private static partial Regex Dsr();

    [GeneratedRegex(@"(?<![A-Za-z])TEA(?![A-Za-z])|(?i:Epic of Alexander)")]
    private static partial Regex Tea();

    [GeneratedRegex(@"(?i:(?<![a-z])UWU(?![a-z])|Weapon's Refrain)")]
    private static partial Regex Uwu();

    [GeneratedRegex(@"(?i:(?<![a-z])UCOB(?![a-z])|Unending Coil)")]
    private static partial Regex Ucob();

    [GeneratedRegex(@"(?i)week\s*1|(?<![a-z])(W1|prog)(?![a-z])")]
    private static partial Regex Early();

    public const string Merged = "Savage + Dancing Mad (DMU)";

    private static string Dancing => Catalog.Names[1];

    public static IReadOnlyList<Section> Arrange(IReadOnlyList<Section> sheets)
    {
        var sections = Catalog.Names.ToDictionary(name => name, _ => new List<GearSet>());
        var seen = new HashSet<(string, string)>();

        foreach (var sheet in sheets.Where(sheet => sections.ContainsKey(sheet.Name)).OrderBy(sheet => sheet.Name == Catalog.Savage))
        {
            GearSet? heading = null;
            var headed = new HashSet<string>();

            foreach (var set in sheet.Sets)
            {
                if (set.Separator)
                {
                    heading = set;
                    headed.Clear();
                    continue;
                }

                var targets = Mentioned(set.Name);
                if (targets.Count == 0 && heading != null)
                    targets = Mentioned(heading.Name);
                if (targets.Count == 0)
                {
                    if (sheet.Name == Catalog.Savage && (Early().IsMatch(set.Name) || heading != null && Early().IsMatch(heading.Name)))
                        continue;
                    targets = [sheet.Name];
                }
                else if (sheet.Name == Catalog.Savage)
                {
                    targets = targets.Select(target => target == Dancing ? Catalog.Savage : target).Distinct().ToList();
                }

                foreach (var target in targets)
                {
                    if (!seen.Add((target, Signature(set))))
                        continue;
                    if (heading != null && headed.Add(target))
                        sections[target].Add(heading);
                    sections[target].Add(set);
                }
            }
        }

        var others = Catalog.Names.Where(name => name != Catalog.Savage && name != Dancing)
            .Select(name => new Section(name, sections[name]));
        var extra = sheets.Where(sheet => !sections.ContainsKey(sheet.Name))
            .GroupBy(sheet => sheet.Name)
            .Select(group => new Section(group.Key, group.SelectMany(sheet => sheet.Sets).ToList()));
        return [new Section(Merged, Merge(sections[Catalog.Savage], sections[Dancing])), .. others, .. extra];
    }

    private static IReadOnlyList<GearSet> Merge(List<GearSet> savage, List<GearSet> dancing)
    {
        var listed = savage.Where(set => !set.Separator).Select(Signature).ToHashSet();
        var added = dancing.Where(set => set.Separator || !listed.Contains(Signature(set))).ToList();
        added = added.Where((set, i) => !set.Separator || i + 1 < added.Count && !added[i + 1].Separator).ToList();

        if (added.Count == 0)
            return savage;

        IReadOnlyList<GearSet> first = savage.Count == 0 ? [] : [Heading(Catalog.Savage), .. savage];
        return [.. first, Heading(Dancing), .. added];
    }

    private static GearSet Heading(string text) => new($"=== {text} ===", true, new Dictionary<Slot, Piece>(), 0);

    private static string Signature(GearSet set) => string.Join('|', set.Items.OrderBy(item => item.Key)
        .Select(item => $"{item.Key}:{item.Value.Id}:{string.Join(',', item.Value.Materia)}:{item.Value.Relic}")
        .Prepend($"{set.Name}:{set.Food}"));

    private static List<string> Mentioned(string text)
    {
        Regex[] ultimates = [Dmu(), Fru(), Top(), Dsr(), Tea(), Uwu(), Ucob()];
        return ultimates.Select((pattern, index) => (pattern, Name: Catalog.Names[index + 1]))
            .Where(ultimate => ultimate.pattern.IsMatch(text))
            .Select(ultimate => ultimate.Name)
            .ToList();
    }
}
