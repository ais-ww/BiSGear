using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace BiSGear.Core;

public sealed record Source(string Url, string Page, string Only = "", string Label = "")
{
    public IReadOnlyList<GearSet> Picked(IReadOnlyList<GearSet> sets) => Only.Length == 0
        ? sets
        : sets.Where(set => !set.Separator && set.Name == Only).Select(set => set with { Name = Label }).ToList();
}

public sealed record Entry(string Name, IReadOnlyList<Source> Sources);

public static class Catalog
{
    public static readonly IReadOnlyList<string> Jobs =
    [
        "PLD", "WAR", "DRK", "GNB",
        "WHM", "SCH", "AST", "SGE",
        "MNK", "DRG", "NIN", "SAM", "RPR", "VPR",
        "BRD", "MCH", "DNC",
        "BLM", "SMN", "RDM", "PCT",
    ];

    private static readonly (string File, string Name)[] Ultimates =
    [
        ("dmu", "Dancing Mad (DMU)"),
        ("fru", "Futures Rewritten (FRU)"),
        ("top", "The Omega Protocol (TOP)"),
        ("dsr", "Dragonsong's Reprise (DSR)"),
        ("tea", "The Epic of Alexander (TEA)"),
        ("uwu", "The Weapon's Refrain (UWU)"),
        ("ucob", "The Unending Coil (UCoB)"),
    ];

    public const string Savage = "Savage";
    private const string Chaotic = "The Cloud of Darkness Min. ilvl (CoD)";

    public static readonly IReadOnlyList<string> Names = [Savage, .. Ultimates.Select(u => u.Name), Chaotic];

    private const string Static = "https://staticbis.xivgear.app/";
    private const string Shortlink = "https://api.xivgear.app/shortlink/";
    private const string Website = "https://xivgear.app/?page=";

    public static string? JobFor(string abbreviation)
    {
        var job = abbreviation.ToUpperInvariant() switch
        {
            "GLA" => "PLD",
            "MRD" => "WAR",
            "CNJ" => "WHM",
            "PGL" => "MNK",
            "LNC" => "DRG",
            "ROG" => "NIN",
            "ARC" => "BRD",
            "THM" => "BLM",
            "ACN" => "SMN",
            var other => other,
        };
        return Jobs.Contains(job) ? job : null;
    }

    public static string MainStat(string job) => job switch
    {
        "PLD" or "WAR" or "DRK" or "GNB" or "MNK" or "DRG" or "SAM" or "RPR" => "Strength",
        "NIN" or "VPR" or "BRD" or "MCH" or "DNC" => "Dexterity",
        "WHM" or "SCH" or "AST" or "SGE" => "Mind",
        _ => "Intelligence",
    };

    private static readonly Dictionary<string, string[]> Synced = new()
    {
        ["WHM"] = ["tea", "uwu", "ucob"],
        ["SCH"] = ["tea", "uwu", "ucob"],
        ["AST"] = ["dsr", "tea", "uwu", "ucob"],
        ["SGE"] = ["ucob"],
        ["RPR"] = ["tea", "uwu", "ucob"],
        ["BRD"] = ["top", "dsr", "tea", "uwu", "ucob"],
        ["MCH"] = ["tea", "uwu", "ucob"],
    };

    private static readonly Dictionary<string, int> CapLevel = new()
    {
        ["top"] = 755, ["dsr"] = 725, ["tea"] = 595, ["uwu"] = 500, ["ucob"] = 470,
    };

    private static readonly (Slot Slot, string Name)[] Pieces =
    [
        (Slot.Weapon, "Weapon"), (Slot.Head, "Head"), (Slot.Body, "Body"), (Slot.Hand, "Hands"), (Slot.Legs, "Legs"),
        (Slot.Feet, "Feet"), (Slot.Ears, "Earring"), (Slot.Neck, "Necklace"), (Slot.Wrist, "Bracelet"),
        (Slot.RingLeft, "Ring"), (Slot.RingRight, "Ring"),
    ];

    public static GearSet? Filler(string job, string name, uint food = 0)
    {
        if (!Synced.TryGetValue(job, out var files) ||
            Ultimates.FirstOrDefault(u => u.Name == name && files.Contains(u.File)).File is not { } file)
            return null;

        var items = Pieces.ToDictionary(piece => piece.Slot,
            piece => new Piece(0, [], new Custom($"Synced {piece.Name}", CapLevel[file])));
        return new GearSet("Synced gear", false, items, food);
    }

    public static string Note(string job, string name) =>
        job == "BRD" && Filler(job, name) != null ? "A tuned relic bow can be a gain." : "";

    public static IReadOnlyList<Entry> For(string job, string index, string links)
    {
        var listed = new Dictionary<string, List<Source>>();
        var files = new Dictionary<string, List<Source>>();

        using (var document = JsonDocument.Parse(links))
        {
            if (document.RootElement.TryGetProperty(job, out var entries))
            {
                foreach (var entry in entries.EnumerateArray())
                {
                    Add(listed, entry.GetProperty("name").GetString()!, entry.GetProperty("links").EnumerateArray()
                        .Select(id => Listed(id.GetString()!)));
                }
            }
        }

        var folder = job.ToLowerInvariant();
        using (var document = JsonDocument.Parse(index))
        {
            foreach (var child in Children(document.RootElement))
            {
                if (Text(child, "fileName") != folder)
                    continue;

                foreach (var path in Files(child, ""))
                {
                    if (Name(path) is not { } name)
                        continue;

                    var page = $"{Website}bis%7C{folder}%7C{path[..^".json".Length].Replace("/", "%7C")}";
                    Add(files, name, [new Source($"{Static}{folder}/{path}", page)]);
                }
            }
        }

        return Names.Concat(listed.Keys.Except(Names)).Select(name => new Entry(name,
            listed.GetValueOrDefault(name) ?? files.GetValueOrDefault(name) ?? [])).ToList();
    }

    private const string Published = "bis:";

    private static Source Listed(string link)
    {
        var parts = link.Split('#', 2);
        if (parts.Length == 1)
            return Whole(link);

        var names = parts[1].Split('=', 2);
        return Whole(parts[0]) with { Only = names[0], Label = names[^1] };
    }

    private static Source Whole(string id) =>
        id.StartsWith(Etro.Prefix, StringComparison.Ordinal) ? Etro.Source(id[Etro.Prefix.Length..])
        : id.StartsWith(Published, StringComparison.Ordinal) ? Sheet(id[Published.Length..])
        : new Source(Shortlink + id, $"{Website}sl%7C{id}");

    private static Source Sheet(string path) => new($"{Static}{path}.json", $"{Website}bis%7C{path.Replace("/", "%7C")}");

    private static void Add(Dictionary<string, List<Source>> sheets, string name, IEnumerable<Source> sources)
    {
        if (!sheets.TryGetValue(name, out var list))
            sheets[name] = list = [];
        list.AddRange(sources);
    }

    private static string? Name(string path)
    {
        var stem = path[..^".json".Length];
        if (stem == "current")
            return Savage;

        var ultimate = Ultimates.FirstOrDefault(u => stem == "ultimate/" + u.File);
        return ultimate.Name;
    }

    private static IEnumerable<string> Files(JsonElement folder, string prefix)
    {
        foreach (var child in Children(folder))
        {
            var name = Text(child, "fileName");
            if (Text(child, "type") == "dir")
            {
                if (name == "archive")
                    continue;
                foreach (var file in Files(child, $"{prefix}{name}/"))
                    yield return file;
            }
            else if (name.EndsWith(".json", StringComparison.Ordinal))
                yield return prefix + name;
        }
    }

    private static IEnumerable<JsonElement> Children(JsonElement element) =>
        element.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array
            ? children.EnumerateArray()
            : [];

    private static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : "";
}
