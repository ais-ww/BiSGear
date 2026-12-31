using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using BiSGear.Core;

namespace BiSGear;

internal sealed class BisLibrary : IDisposable
{
    private const string IndexUrl = "https://staticbis.xivgear.app/_index.json";
    private const string LinksUrl = "https://raw.githubusercontent.com/ais-ww/BiSGear/main/bis-links.json";

    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly Dictionary<string, Task<IReadOnlyList<Section>>> jobs = [];
    private readonly IPluginLog log;
    private Task<string>? index;
    private Task<string>? links;

    public BisLibrary(IPluginLog log)
    {
        this.log = log;
        http.DefaultRequestHeaders.UserAgent.ParseAdd("BiSGear");
    }

    public void Dispose() => http.Dispose();

    public Task<IReadOnlyList<Section>> Sections(string job)
    {
        if (!jobs.TryGetValue(job, out var task))
            jobs[job] = task = Watch(Load(job, Index(), Links()));
        return task;
    }

    public void Forget()
    {
        jobs.Clear();
        index = null;
        links = null;
    }

    private Task<string> Index() => index is { IsFaulted: false } ? index : index = http.GetStringAsync(IndexUrl);

    private Task<string> Links() => links ??= LoadLinks();

    private async Task<string> LoadLinks()
    {
        try
        {
            var text = await http.GetStringAsync(LinksUrl);
            using var document = JsonDocument.Parse(text);
            return text;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            log.Debug(exception, "Using the bundled link list");
            using var stream = typeof(BisLibrary).Assembly.GetManifestResourceStream("bis-links.json")!;
            using var reader = new StreamReader(stream);
            return await reader.ReadToEndAsync();
        }
    }

    private async Task<IReadOnlyList<Section>> Load(string job, Task<string> index, Task<string> links)
    {
        var entries = Catalog.For(job, await index, await links);
        var sheets = entries.SelectMany(entry => entry.Sources.Select(source => (entry.Name, Source: source))).ToList();
        var loads = sheets.Select(sheet =>
            LoadSheet(sheet.Name, sheet.Source, sheets.Count(other => other.Name == sheet.Name) > 1)).ToList();
        var loaded = (await Task.WhenAll(loads)).OfType<Section>().ToList();
        if (loaded.Count == 0 && sheets.Count > 0)
            throw new HttpRequestException($"No sheet for {job} could be loaded");
        var sections = Organizer.Arrange(loaded);
        var food = sections[0].Sets.FirstOrDefault(set => !set.Separator && set.Food != 0)?.Food ?? 0;
        return sections
            .Select(section => section.Sets.All(set => set.Separator) && Catalog.Filler(job, section.Name, food) is { } filler
                ? section with { Sets = [filler] }
                : section)
            .ToList();
    }

    private async Task<Section?> LoadSheet(string entry, Source source, bool titled)
    {
        try
        {
            var json = await http.GetStringAsync(source.Url);
            var sets = Etro.Owns(source.Url) ? [await LoadEtro(json)]
                : titled && source.Only.Length == 0 ? SheetParser.Titled(json) : SheetParser.Parse(json);
            return new Section(entry, source.Picked(sets).Select(set => set with { Page = source.Page }).ToList());
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            log.Warning(exception, "Could not load {Url}", source.Url);
            return null;
        }
    }

    private async Task<GearSet> LoadEtro(string gearset)
    {
        var relics = new Dictionary<string, string>();
        foreach (var id in Etro.Relics(gearset))
            relics[id] = await http.GetStringAsync(Etro.RelicUrl(id));

        var food = Etro.Food(gearset) is > 0 and var meal ? await http.GetStringAsync(Etro.FoodUrl(meal)) : null;
        return Etro.Parse(gearset, relics, food);
    }

    private Task<T> Watch<T>(Task<T> task)
    {
        task.ContinueWith(t => log.Warning(t.Exception!, "Could not load gear sets"), TaskContinuationOptions.OnlyOnFaulted);
        return task;
    }
}
