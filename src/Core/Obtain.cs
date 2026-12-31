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
    Gone,
}

public sealed record Step(StepKind Kind, uint Item, string Text, IReadOnlyList<Step> From, uint Icon = 0);

public sealed record Named(uint Item, string Name);

public interface IItemSources
{
    IReadOnlyList<Exchange> Exchanges(uint item);
    Crafter? Crafter(uint item);
    Vendor? VendorFor(uint shop);
    Duty? DropsIn(uint book);
    Duty Duty(string name);
    Named? Augmented(uint item);
    Origin Origin(uint item);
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

        if (sources.Origin(item) is { Gone: true } origin)
            return Gone(item, origin, sources);

        var steps = Steps(item, sources, Depth);
        return steps.Count > 0 ? steps : [new Step(StepKind.Drop, 0, "Duty drop or quest", [])];
    }

    private static IReadOnlyList<Step> Gone(uint item, Origin origin, IItemSources sources)
    {
        List<Step> steps = [new Step(StepKind.Gone, 0, "No longer obtainable", [])];
        if (origin.Note.Length > 0)
            steps.Add(Where(origin.Note));
        if (sources.Augmented(item) is { } better)
            steps.Add(new Step(StepKind.Item, better.Item, $"{better.Name} instead", Steps(better.Item, sources, Depth - 1)));
        return steps;
    }

    private static Step Where(string text) => new(StepKind.Where, 0, text, []);

    private static Exchange? Best(uint item, IItemSources sources) => sources.Exchanges(item)
        .Where(e => e.Costs.Any(c => c.Item != Gil) && !e.Costs.Any(c => sources.Origin(c.Item).Gone))
        .OrderBy(Rank)
        .FirstOrDefault();

    private static string Tomestone(string name) => name.Replace("Allagan Tomestone of ", "");

    private static IReadOnlyList<Step> Steps(uint item, IItemSources sources, int depth)
    {
        if (sources.Crafter(item) is { } crafter)
            return [new Step(StepKind.Crafted, item, $"Crafted ({crafter.Name})", [], crafter.Icon)];

        var origin = sources.Origin(item);
        var drops = origin.Duties.Select(name => Drop(sources.Duty(name))).ToList();
        var trade = Trade(item, sources, depth, drops);

        if (origin.Note.Length > 0 && !trade.Any(step => step.Kind == StepKind.Where))
            trade.Add(Where(origin.Note));

        if (drops.Count == 0 || trade.Count == 0)
            return [.. drops, .. trade];
        return trade.All(step => step.Kind == StepKind.Where)
            ? [.. drops, .. trade]
            : [.. drops, new Step(StepKind.Or, 0, "OR", []), .. trade];
    }

    private static Step Drop(Duty duty) => duty.Icon == 0
        ? new Step(StepKind.Drop, 0, $"Drop from {duty.Name}", [])
        : new Step(StepKind.SavageDrop, 0, $"Drop from {duty.Name}", [], duty.Icon);

    private static List<Step> Trade(uint item, IItemSources sources, int depth, List<Step> drops)
    {
        if (Best(item, sources) is not { } best)
            return [];

        var costs = best.Costs.Where(c => c.Item != Gil).ToList();
        var steps = costs.Select(cost => ToStep(cost, sources, depth - 1)).ToList();
        if (sources.VendorFor(best.Shop) is { } vendor)
        {
            var verb = costs.Count switch { 1 => "Trade", 2 => "Trade both", _ => "Trade them all" };
            steps.Add(Where($"{verb} at {vendor.Name} - {vendor.Place}"));
        }

        if (drops.Count == 0 && costs is [var only] && Floor(only.Name) != null && sources.DropsIn(only.Item) is { } duty)
            drops.Add(Drop(duty));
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
