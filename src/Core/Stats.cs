using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BiSGear.Core;

public sealed record Bonus(string Stat, int Percent, int Max);

public sealed record ItemStats(IReadOnlyDictionary<string, int> Values, IReadOnlyDictionary<string, int> Caps);

public sealed record Melded(ItemStats Item, IReadOnlyList<(string Stat, int Value)> Materia);

public sealed record Body(int MainModifier, int VitalityModifier, int MainRace = 0, int VitalityRace = 0);

public sealed record StatLine(string Name, int Value, string Detail);

public static class Stats
{
    public static string Key(uint parameter) => parameter switch
    {
        1 => "strength",
        2 => "dexterity",
        3 => "vitality",
        4 => "intelligence",
        5 => "mind",
        6 => "piety",
        12 => "wdPhys",
        13 => "wdMag",
        19 => "tenacity",
        22 => "dhit",
        27 => "crit",
        44 => "determination",
        45 => "skillspeed",
        46 => "spellspeed",
        _ => $"{parameter}",
    };

    public static string Short(string stat) => stat switch
    {
        "strength" => "STR",
        "dexterity" => "DEX",
        "vitality" => "VIT",
        "intelligence" => "INT",
        "mind" => "MND",
        "crit" => "CRT",
        "determination" => "DET",
        "dhit" => "DH",
        "skillspeed" => "SKS",
        "spellspeed" => "SPS",
        "tenacity" => "TEN",
        "piety" => "PIE",
        "wdPhys" or "wdMag" => "WD",
        _ => stat,
    };

    public static string Describe(IEnumerable<Bonus> bonuses) =>
        string.Join("\n", bonuses.Select(b => $"{Short(b.Stat)} +{b.Percent}% (max {b.Max})"));

    public static IReadOnlyList<StatLine> Total(string job, int level, int party, Body body,
        IEnumerable<Melded> items, IReadOnlyList<Bonus> food)
    {
        (int Main, int Sub, int Divisor) at = level switch
        {
            70 => (292, 364, 900),
            80 => (340, 380, 1300),
            90 => (390, 400, 1900),
            100 => (440, 420, 2780),
            _ => default,
        };
        if (at.Divisor == 0)
            return [];

        var main = Catalog.MainStat(job).ToLowerInvariant();
        var healer = main == "mind";
        var magic = healer || main == "intelligence";
        var speed = magic ? "spellspeed" : "skillspeed";
        var damage = magic ? "wdMag" : "wdPhys";

        var shown = new List<string> { damage, main, "vitality", "crit", "determination", "dhit", speed };
        if (job is "PLD" or "WAR" or "DRK" or "GNB")
            shown.Add("tenacity");
        if (healer)
            shown.Add("piety");

        var totals = shown.ToDictionary(stat => stat, _ => 0);
        totals[main] = at.Main * body.MainModifier / 100 + body.MainRace;
        totals["vitality"] = at.Main * body.VitalityModifier / 100 + body.VitalityRace;
        foreach (var stat in shown.Skip(3))
            totals[stat] = stat is "determination" or "piety" ? at.Main : at.Sub;

        foreach (var item in items)
        {
            var values = item.Item.Values.ToDictionary(pair => pair.Key, pair => pair.Value);
            foreach (var (stat, value) in item.Materia)
            {
                var before = values.GetValueOrDefault(stat);
                var cap = item.Item.Caps.TryGetValue(stat, out var limit) ? limit : int.MaxValue;
                values[stat] = Math.Max(before, Math.Min(before + value, cap));
            }

            foreach (var stat in shown.Where(values.ContainsKey))
                totals[stat] += values[stat];
        }

        foreach (var bonus in food)
        {
            if (totals.TryGetValue(bonus.Stat, out var value))
                totals[bonus.Stat] = value + Math.Min(value * bonus.Percent / 100, bonus.Max);
        }

        totals[main] = totals[main] * (100 + party) / 100;
        totals["vitality"] = totals["vitality"] * (100 + party) / 100;

        return shown.Select(stat => new StatLine(Short(stat), totals[stat], Detail(stat, totals[stat], at))).ToList();
    }

    private static string Detail(string stat, int value, (int Main, int Sub, int Divisor) at)
    {
        int Scale(int factor, int from) => (int)Math.Floor(factor * (double)(value - from) / at.Divisor);
        string Number(double number, string format) => number.ToString(format, CultureInfo.InvariantCulture);

        return stat switch
        {
            "crit" => $"{Number((Scale(200, at.Sub) + 50) / 10.0, "0.0")}% x{Number((Scale(200, at.Sub) + 1400) / 1000.0, "0.00")}",
            "dhit" => $"{Number(Scale(550, at.Sub) / 10.0, "0.0")}%",
            "determination" => $"+{Number(Scale(140, at.Main) / 10.0, "0.0")}%",
            "tenacity" => $"+{Number(Scale(112, at.Sub) / 10.0, "0.0")}%",
            "piety" => $"{Scale(150, at.Main) + 200} MP",
            "skillspeed" or "spellspeed" => $"GCD {Number((1000 - Scale(130, at.Sub)) * 2500 / 1000 / 10 / 100.0, "0.00")}",
            _ => "",
        };
    }
}
