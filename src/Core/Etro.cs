using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace BiSGear.Core;

public static class Etro
{
    public const string Prefix = "etro:";

    private const string Site = "https://etro.gg/";

    private static readonly (string Name, Slot Slot, string Side)[] Slots =
    [
        ("weapon", Slot.Weapon, ""), ("offHand", Slot.OffHand, ""), ("head", Slot.Head, ""),
        ("body", Slot.Body, ""), ("hands", Slot.Hand, ""), ("legs", Slot.Legs, ""), ("feet", Slot.Feet, ""),
        ("ears", Slot.Ears, ""), ("neck", Slot.Neck, ""), ("wrists", Slot.Wrist, ""),
        ("fingerL", Slot.RingLeft, "L"), ("fingerR", Slot.RingRight, "R"),
    ];

    public static Source Source(string id) => new($"{Site}api/gearsets/{id}/", $"{Site}gearset/{id}");

    public static bool Owns(string url) => url.StartsWith(Site, StringComparison.Ordinal);

    public static string RelicUrl(string id) => $"{Site}api/relic/{id}/";

    public static string FoodUrl(long id) => $"{Site}api/food/{id}/";

    public static IReadOnlyList<string> Relics(string gearset)
    {
        using var document = JsonDocument.Parse(gearset);
        return document.RootElement.TryGetProperty("relics", out var relics) && relics.ValueKind == JsonValueKind.Object
            ? relics.EnumerateObject().Select(relic => relic.Value.GetString() ?? "").Where(id => id.Length > 0).ToList()
            : [];
    }

    public static long Food(string gearset)
    {
        using var document = JsonDocument.Parse(gearset);
        return Number(document.RootElement, "food");
    }

    public static GearSet Parse(string gearset, IReadOnlyDictionary<string, string> relics, string? food)
    {
        using var document = JsonDocument.Parse(gearset);
        var root = document.RootElement;
        var items = new Dictionary<Slot, Piece>();

        foreach (var (name, slot, side) in Slots)
        {
            if (root.TryGetProperty("relics", out var owned) && owned.ValueKind == JsonValueKind.Object &&
                owned.TryGetProperty(name, out var relic) && relics.TryGetValue(relic.GetString() ?? "", out var json))
                items[slot] = Relic(json);
            else if (Number(root, name) is > 0 and var id)
                items[slot] = new Piece((uint)id, Materia(root, $"{id}{side}"));
        }

        var meal = 0L;
        if (food != null)
        {
            using var described = JsonDocument.Parse(food);
            meal = Number(described.RootElement, "item");
        }

        var bonus = root.TryGetProperty("partyBonus", out var party) && party.ValueKind == JsonValueKind.Number
            ? (int)Math.Round((party.GetDouble() - 1) * 100)
            : 5;

        return new GearSet(Text(root, "name"), false, items, (uint)meal,
            Level: Number(root, "level") is > 0 and var level ? (int)level : 100,
            Sync: (int)Number(root, "itemLevelSync"),
            Party: bonus,
            Race: Text(root, "clanName"));
    }

    private static Piece Relic(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var stats = Enumerable.Range(0, 6)
            .Select(i => (Stat: Stats.Key((uint)Number(root, $"param{i}")), Value: (int)Number(root, $"param{i}Value")))
            .Where(stat => stat.Value > 0)
            .OrderByDescending(stat => stat.Value)
            .ToList();
        return new Piece((uint)Number(root, "baseItemId"), [], RelicStats: stats);
    }

    private static List<uint> Materia(JsonElement root, string key) =>
        root.TryGetProperty("materia", out var all) && all.ValueKind == JsonValueKind.Object &&
        all.TryGetProperty(key, out var melds) && melds.ValueKind == JsonValueKind.Object
            ? melds.EnumerateObject().OrderBy(meld => meld.Name, StringComparer.Ordinal)
                .Where(meld => meld.Value.ValueKind == JsonValueKind.Number)
                .Select(meld => meld.Value.GetUInt32())
                .ToList()
            : [];

    private static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!.Trim()
            : "";

    private static long Number(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt64(out var number) && number > 0
            ? number
            : 0;
}
