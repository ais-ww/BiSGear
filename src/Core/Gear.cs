using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace BiSGear.Core;

public enum Slot
{
    Weapon,
    OffHand,
    Head,
    Body,
    Hand,
    Legs,
    Feet,
    Ears,
    Neck,
    Wrist,
    RingLeft,
    RingRight,
}

public sealed record Custom(string Name, int Level, IReadOnlyDictionary<string, int>? Stats = null);

public sealed record Piece(uint Id, IReadOnlyList<uint> Materia, Custom? Custom = null,
    IReadOnlyList<(string Stat, int Value)>? RelicStats = null)
{
    public string Relic => string.Join("   ", (RelicStats ?? []).Select(stat => $"{Stats.Short(stat.Stat)} {stat.Value}"));
}

public sealed record GearSet(string Name, bool Separator, IReadOnlyDictionary<Slot, Piece> Items, uint Food,
    Custom? CustomFood = null, int Level = 100, int Sync = 0, int Party = 5, string Race = "", string Page = "", string Comment = "");

public static class SheetParser
{
    public static IReadOnlyList<GearSet> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var custom = new Dictionary<long, Custom>();
        Read(root, "customItems", custom);
        Read(root, "customFoods", custom);

        if (root.TryGetProperty("sets", out var sets))
            return sets.EnumerateArray().Select(set => Sheet(Set(set, custom), root)).ToList();
        return [Sheet(Set(root, custom), root)];
    }

    public static IReadOnlyList<GearSet> Titled(string json)
    {
        var sets = Parse(json);
        using var document = JsonDocument.Parse(json);
        var title = document.RootElement.TryGetProperty("name", out var name) ? name.GetString()?.Trim() : null;
        return string.IsNullOrEmpty(title) || !document.RootElement.TryGetProperty("sets", out _)
            ? sets
            : [new GearSet($"=== {title} ===", true, new Dictionary<Slot, Piece>(), 0), .. sets];
    }

    private static void Read(JsonElement root, string property, Dictionary<long, Custom> custom)
    {
        if (!root.TryGetProperty(property, out var list) || list.ValueKind != JsonValueKind.Array)
            return;

        foreach (var item in list.EnumerateArray())
        {
            var id = Number(item, "fakeId");
            if (id > 0 && item.TryGetProperty("name", out var name))
                custom[id] = new Custom(name.GetString() ?? "", (int)Number(item, "ilvl"),
                    item.TryGetProperty("stats", out var stats) ? Values(stats).ToDictionary(s => s.Stat, s => s.Value) : null);
        }
    }

    private static GearSet Set(JsonElement set, Dictionary<long, Custom> custom)
    {
        var items = new Dictionary<Slot, Piece>();
        if (set.TryGetProperty("items", out var slots))
        {
            foreach (var entry in slots.EnumerateObject())
            {
                var id = Number(entry.Value, "id");
                if (!Enum.TryParse<Slot>(entry.Name, out var slot) || id == 0)
                    continue;

                var materia = new List<uint>();
                if (entry.Value.TryGetProperty("materia", out var melds))
                    materia.AddRange(melds.EnumerateArray().Select(m => Id(Number(m, "id"))).Where(m => m > 0));
                items[slot] = new Piece(Id(id), materia, custom.GetValueOrDefault(id), entry.Value.TryGetProperty("relicStats", out var relic) ? Values(relic) : null);
            }
        }

        var name = set.TryGetProperty("name", out var text) ? text.GetString() ?? "" : "";
        var separator = set.TryGetProperty("isSeparator", out var flag) && flag.ValueKind == JsonValueKind.True;
        var food = Number(set, "food");
        var comment = set.TryGetProperty("description", out var about) && about.ValueKind == JsonValueKind.String ? about.GetString()! : "";
        return new GearSet(name.Trim(), separator || items.Count == 0, items, Id(food), custom.GetValueOrDefault(food),
            Comment: comment.Trim());
    }

    private static GearSet Sheet(GearSet set, JsonElement root) => set with
    {
        Level = Number(root, "level") is > 0 and var level ? (int)level : 100,
        Sync = (int)Number(root, "ilvlSync"),
        Party = root.TryGetProperty("partyBonus", out var party) && party.ValueKind == JsonValueKind.Number ? party.GetInt32() : 5,
        Race = root.TryGetProperty("race", out var race) && race.ValueKind == JsonValueKind.String ? race.GetString()! : "",
    };

    private static List<(string Stat, int Value)> Values(JsonElement stats) =>
        stats.ValueKind != JsonValueKind.Object
            ? []
            : stats.EnumerateObject()
                .Select(stat => (Stat: stat.Name, Value: (int)Number(stats, stat.Name)))
                .Where(stat => stat.Value > 0)
                .OrderByDescending(stat => stat.Value)
                .ToList();

    private static uint Id(long id) => id <= uint.MaxValue ? (uint)id : 0;

    private static long Number(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) && number > 0
            ? number
            : 0;

    public static IReadOnlyList<(uint Id, int Count)> MateriaNeeded(GearSet set) =>
        set.Items.Values.SelectMany(piece => piece.Materia)
            .GroupBy(id => id)
            .Select(group => (Id: group.Key, Count: group.Count()))
            .OrderByDescending(materia => materia.Count)
            .ThenBy(materia => materia.Id)
            .ToList();

    public static string Comments(IReadOnlyList<GearSet> sets, GearSet set)
    {
        var heading = "";
        foreach (var other in sets)
        {
            if (ReferenceEquals(other, set))
                break;
            if (other.Separator)
                heading = other.Comment;
        }

        return string.Join("\n\n", new[] { heading, set.Comment }.Where(comment => comment.Length > 0));
    }

    public static string Relic(string name) =>
        name.Contains("relic", StringComparison.OrdinalIgnoreCase) ? name
        : name.EndsWith(" ===", StringComparison.Ordinal) ? $"{name[..^4]} - Relic ==="
        : $"{name} - Relic";

    public static int ItemLevel(GearSet set, Func<Piece, int> level)
    {
        if (!set.Items.TryGetValue(Slot.Weapon, out var weapon))
            return 0;

        var total = set.Items.Values.Sum(level);
        if (!set.Items.ContainsKey(Slot.OffHand))
            total += level(weapon);
        return total / 12;
    }
}
