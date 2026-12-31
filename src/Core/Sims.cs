using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BiSGear.Core;

public static class Sims
{
    public static string Key(string job, GearSet set)
    {
        var pieces = set.Items.OrderBy(item => item.Key).Select(item =>
            $"{item.Key}:{item.Value.Id}:{string.Join('+', item.Value.Materia.Order())}:{item.Value.Relic}:{item.Value.Custom?.Name}");
        var text = $"{job}|{set.Level}|{set.Sync}|{set.Party}|{set.Race}|{set.Food}|{set.CustomFood?.Name}|{string.Join('|', pieces)}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }

    public static IReadOnlyDictionary<string, string> Parse(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];

    public static string Unit(string value) => value.Length == 0 ? "" : value.Contains('.') ? "DMG/100p" : "DPS";
}
