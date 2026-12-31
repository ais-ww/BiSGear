using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BiSGear.Core;

public sealed record Cost(uint Item, string Name, uint Count, bool Tomestone);

public sealed record Exchange(IReadOnlyList<Cost> Costs, uint Shop = 0);

public sealed record Vendor(string Name, string Place);

public sealed record Crafter(string Name, uint Icon);

public sealed record Duty(string Name, uint Icon);

public enum StepKind
{
    Tomestone,
    Book,
    Item,
    Crafted,
    Vendor,
    Where,
    Drop,
    SavageDrop,
    Or,
    Relic,
}

public sealed record Step(StepKind Kind, uint Item, string Text, IReadOnlyList<Step> From, uint Icon = 0);

public interface IItemSources
{
    IReadOnlyList<Exchange> Exchanges(uint item);
    Crafter? Crafter(uint item);
    uint? GilShop(uint item);
    Vendor? VendorFor(uint shop);
    Duty? DropsIn(uint book);
    string? Relic(uint item);
}

public static partial class Obtain
{
    private const int Depth = 2;
    private const uint Gil = 1;

    [GeneratedRegex(@"Edition (IV|III|II|I)$")]
    private static partial Regex Book();

    public static IReadOnlyList<Step> Steps(uint item, IItemSources sources)
    {
        if (sources.Relic(item) is { } relic)
            return [new Step(StepKind.Relic, 0, relic, [])];

        var steps = Steps(item, sources, Depth);
        return steps.Count > 0 ? steps : [new Step(StepKind.Drop, 0, "Duty drop or quest", [])];
    }

    private static Exchange? Best(uint item, IItemSources sources) =>
        sources.Exchanges(item).Where(e => e.Costs.Count > 0).OrderBy(Rank).FirstOrDefault();

    private static string Tomestone(string name) => name.Replace("Allagan Tomestone of ", "");

    private static IReadOnlyList<Step> Steps(uint item, IItemSources sources, int depth)
    {
        if (sources.Crafter(item) is { } crafter)
            return [new Step(StepKind.Crafted, item, $"Crafted ({crafter.Name})", [], crafter.Icon)];

        var best = Best(item, sources);
        if ((best == null || Rank(best) == 3) && sources.GilShop(item) is { } shop)
        {
            var from = sources.VendorFor(shop) is { } seller ? $" from {seller.Name} - {seller.Place}" : " from a vendor";
            return [new Step(StepKind.Vendor, Gil, $"Buy for gil{from}", [])];
        }

        if (best == null)
            return [];

        var steps = best.Costs.Select(cost => ToStep(cost, sources, depth - 1)).ToList();
        if (sources.VendorFor(best.Shop) is { } vendor)
        {
            var trade = best.Costs.Count switch { 1 => "Trade", 2 => "Trade both", _ => "Trade them all" };
            steps.Add(new Step(StepKind.Where, 0, $"{trade} at {vendor.Name} - {vendor.Place}", []));
        }

        if (best.Costs is [var only] && Floor(only.Name) != null && sources.DropsIn(only.Item) is { } duty)
            steps.InsertRange(0,
            [
                new Step(StepKind.SavageDrop, 0, $"Drop from {duty.Name}", [], duty.Icon),
                new Step(StepKind.Or, 0, "OR", []),
            ]);
        return steps;
    }

    private static Step ToStep(Cost cost, IItemSources sources, int depth)
    {
        if (cost.Tomestone)
            return new Step(StepKind.Tomestone, cost.Item, $"{cost.Count} {Tomestone(cost.Name)} tomestones", []);

        var text = cost.Count > 1 ? $"{cost.Count}x {cost.Name}" : cost.Name;
        if (Floor(cost.Name) is { } floor)
            return new Step(StepKind.Book, cost.Item, $"{text} (savage floor {floor})", []);

        return new Step(StepKind.Item, cost.Item, text, depth > 0 ? Steps(cost.Item, sources, depth) : []);
    }

    public static int? Floor(string name) => Book().Match(name) is { Success: true } match
        ? Array.IndexOf(["I", "II", "III", "IV"], match.Groups[1].Value) + 1
        : null;

    private static int Rank(Exchange exchange)
    {
        if (exchange.Costs.Any(c => c.Tomestone))
            return 0;
        if (exchange.Costs.Any(c => Floor(c.Name) != null))
            return 1;
        if (exchange.Costs.Count > 1 || exchange.Costs[0].Count == 1)
            return 2;
        return 3;
    }
}
