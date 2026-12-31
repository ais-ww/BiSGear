using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumina.Data;
using Lumina.Data.Files;
using Lumina.Data.Parsing.Layer;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using BiSGear.Core;

namespace BiSGear.Game;

internal sealed record ItemInfo(string Name, uint Icon, int Level, IReadOnlyList<Step> Obtain, string Bonus = "");

internal sealed record MateriaInfo(string Stat, string Short, int Value, string Key);

internal sealed class ItemBook(ExcelModule excel, Func<string, LgbFile?> level, IReadOnlyDictionary<uint, Origin> origins)
    : IItemSources
{
    private const uint FirstCrafter = 8;
    private const uint JobIcons = 62000;
    private const uint FramedJobIcons = 62100;

    private readonly Dictionary<uint, ItemInfo> items = [];
    private Dictionary<uint, List<Exchange>>? exchanges;
    private Dictionary<uint, Crafter>? crafters;
    private Dictionary<uint, Duty>? drops;
    private Dictionary<uint, MateriaInfo>? materia;
    private Dictionary<string, Duty>? duties;
    private Dictionary<string, uint>? augmented;
    private Dictionary<uint, List<uint>>? sellers;
    private Dictionary<uint, string>? places;
    private readonly Dictionary<string, uint> potions = [];
    private Dictionary<string, uint>? jobs;

    public void Prepare()
    {
        Materia(0);
        Crafter(0);
        Duty("");
        Augmented(0);
        DropsIn(0);
        Exchanges(0);
        foreach (var job in Catalog.Jobs)
        {
            JobIcon(job);
            Potion(Catalog.MainStat(job));
        }

        sellers ??= ReadSellers();
        places ??= ReadPlaces(sellers.Values.SelectMany(ids => ids).ToHashSet());
    }

    public ItemInfo Item(uint id)
    {
        if (items.TryGetValue(id, out var known))
            return known;

        var row = Sheet<Item>().GetRowOrDefault(id);
        return items[id] = row is { } item
            ? new ItemInfo(item.Name.ExtractText(), item.Icon, (int)item.LevelItem.RowId, Obtain.Steps(id, this),
                Core.Stats.Describe(Food(id)))
            : new ItemInfo($"Unknown item {id}", 0, 0, []);
    }

    public uint Icon(uint id) => Sheet<Item>().GetRowOrDefault(id)?.Icon ?? 0;

    public string? Relic(uint id)
    {
        if (Sheet<Item>().GetRowOrDefault(id) is not { Rarity: 4 } item || item.EquipSlotCategory.RowId is not (1 or 2 or 13))
            return null;

        return item.LevelEquip switch
        {
            50 => "A Realm Reborn relic (Zodiac Weapons)",
            60 => "Heavensward relic (Anima Weapons)",
            70 => "Stormblood relic (Eureka Weapons)",
            80 => "Shadowbringers relic (Resistance Weapons)",
            90 => "Endwalker relic (Manderville Weapons)",
            100 => "Dawntrail relic (Phantom Weapons)",
            _ => null,
        };
    }

    public IReadOnlyList<Bonus> Food(uint id)
    {
        if (Sheet<Item>().GetRowOrDefault(id) is not { } item || item.ItemUICategory.RowId is not (44 or 46) ||
            item.ItemAction.ValueNullable is not { } action ||
            Sheet<ItemFood>().GetRowOrDefault(action.Data[1]) is not { } food)
            return [];

        return food.Params
            .Where(p => p.BaseParam.RowId != 0 && p.IsRelative)
            .Select(p => new Bonus(Core.Stats.Key(p.BaseParam.RowId), p.ValueHQ, p.MaxHQ))
            .ToList();
    }

    public ItemStats Gear(uint id, int sync)
    {
        var values = new Dictionary<string, int>();
        var caps = new Dictionary<string, int>();
        if (Sheet<Item>().GetRowOrDefault(id) is not { } item)
            return new ItemStats(values, caps);

        void Add(uint param, int value)
        {
            if (param != 0)
                values[Core.Stats.Key(param)] = values.GetValueOrDefault(Core.Stats.Key(param)) + value;
        }

        for (var i = 0; i < item.BaseParam.Count; i++)
            Add(item.BaseParam[i].RowId, item.BaseParamValue[i]);
        if (item.CanBeHq)
        {
            for (var i = 0; i < item.BaseParamSpecial.Count; i++)
                Add(item.BaseParamSpecial[i].RowId, item.BaseParamValueSpecial[i]);
        }

        var own = item.LevelItem.RowId;
        var synced = sync > 0 && sync < own;
        if (Sheet<ItemLevel>().GetRowOrDefault(synced ? (uint)sync : own) is not { } level)
            return new ItemStats(values, caps);

        int[] totals =
        [
            level.Strength, level.Dexterity, level.Vitality, level.Intelligence, level.Mind, level.Piety,
            level.Tenacity, level.DirectHitRate, level.CriticalHit, level.Determination, level.SkillSpeed, level.SpellSpeed,
        ];
        uint[] parameters = [1, 2, 3, 4, 5, 6, 19, 22, 27, 44, 45, 46];
        for (var i = 0; i < parameters.Length; i++)
        {
            var percent = Percent(Sheet<BaseParam>().GetRow(parameters[i]), item.EquipSlotCategory.RowId);
            caps[Core.Stats.Key(parameters[i])] = (int)Math.Round(totals[i] * percent / 1000.0, MidpointRounding.AwayFromZero);
        }

        if (synced)
        {
            foreach (var stat in values.Keys.ToList())
            {
                if (caps.TryGetValue(stat, out var cap))
                    values[stat] = Math.Min(values[stat], cap);
            }
        }

        return new ItemStats(values, caps);
    }

    public Body Body(string job, string race)
    {
        var strength = Catalog.MainStat(job);
        var row = Sheet<ClassJob>().Cast<ClassJob?>().FirstOrDefault(c => c!.Value.Abbreviation.ExtractText() == job);
        var tribe = Sheet<Tribe>().Cast<Tribe?>()
            .FirstOrDefault(t => t!.Value.RowId != 0 && t.Value.Masculine.ExtractText() == race);
        if (row is not { } jobRow)
            return new Body(100, 100);

        var (modifier, bonus) = strength switch
        {
            "Strength" => (jobRow.ModifierStrength, tribe?.STR ?? 0),
            "Dexterity" => (jobRow.ModifierDexterity, tribe?.DEX ?? 0),
            "Mind" => (jobRow.ModifierMind, tribe?.MND ?? 0),
            _ => (jobRow.ModifierIntelligence, tribe?.INT ?? 0),
        };
        return new Body(modifier, jobRow.ModifierVitality, bonus, tribe?.VIT ?? 0);
    }

    public uint JobIcon(string job)
    {
        jobs ??= Sheet<ClassJob>()
            .Where(row => Catalog.Jobs.Contains(row.Abbreviation.ExtractText()))
            .ToDictionary(row => row.Abbreviation.ExtractText(), row => FramedJobIcons + row.RowId);
        return jobs.GetValueOrDefault(job);
    }

    public uint Potion(string stat)
    {
        if (potions.TryGetValue(stat, out var known))
            return known;

        var kind = $" Gemdraught of {stat}";
        return potions[stat] = Sheet<Item>()
            .Where(item => StartsWith(item.Name.ExtractText(), "Grade ") && item.Name.ExtractText().EndsWith(kind, StringComparison.Ordinal))
            .OrderByDescending(item => item.LevelItem.RowId)
            .Select(item => item.RowId)
            .FirstOrDefault();
    }

    public uint MateriaItem(uint type, int grade) =>
        Sheet<Materia>().GetRowOrDefault(type) is { } row && grade < row.Item.Count ? row.Item[grade].RowId : 0;

    public (string Stat, int Value)? RelicStat(uint type, int grade) =>
        Sheet<Materia>().GetRowOrDefault(type) is { } row && grade < row.Value.Count && row.Value[grade] > 0 &&
        MateriaItem(type, grade) == 0
            ? (Core.Stats.Key(row.BaseParam.RowId), row.Value[grade])
            : null;

    public MateriaInfo? Materia(uint id)
    {
        if (materia == null)
        {
            materia = [];
            foreach (var row in Sheet<Materia>())
            {
                var stat = row.BaseParam.ValueNullable?.Name.ExtractText() ?? "";
                for (var i = 0; i < row.Item.Count; i++)
                {
                    if (row.Item[i].RowId != 0)
                        materia[row.Item[i].RowId] = new MateriaInfo(stat, Short(stat), row.Value[i], Core.Stats.Key(row.BaseParam.RowId));
                }
            }
        }

        return materia.GetValueOrDefault(id);
    }

    public IReadOnlyList<Exchange> Exchanges(uint item)
    {
        exchanges ??= ReadExchanges();
        return exchanges.TryGetValue(item, out var found) ? found : [];
    }

    public Crafter? Crafter(uint item)
    {
        if (crafters == null)
        {
            crafters = [];
            foreach (var recipe in Sheet<Recipe>())
            {
                if (recipe.ItemResult.RowId != 0 && recipe.CraftType.ValueNullable is { } craft)
                    crafters.TryAdd(recipe.ItemResult.RowId, new Crafter(craft.Name.ExtractText(), JobIcons + FirstCrafter + recipe.CraftType.RowId));
            }
        }

        return crafters.GetValueOrDefault(item);
    }

    public Duty? DropsIn(uint book)
    {
        if (drops == null)
        {
            var books = Sheet<Item>()
                .Where(item => StartsWith(item.Name.ExtractText(), "AAC Illustrated:") && Obtain.Floor(item.Name.ExtractText()) != null)
                .Select(item => item.RowId);
            var duties = Sheet<ContentFinderCondition>()
                .Where(duty => StartsWith(duty.Name.ExtractText(), "AAC ") && duty.Name.ExtractText().EndsWith("(Savage)"))
                .Select(duty => new Duty(duty.Name.ExtractText(), duty.ContentType.ValueNullable?.Icon ?? 0));
            drops = books.Zip(duties).ToDictionary(pair => pair.First, pair => pair.Second);
        }

        return drops.GetValueOrDefault(book);
    }

    private static bool StartsWith(string name, string start) => name.StartsWith(start, StringComparison.Ordinal);

    public Origin Origin(uint item) => origins.GetValueOrDefault(item) ?? Core.Origin.None;

    public Duty Duty(string name)
    {
        if (duties == null)
        {
            duties = new Dictionary<string, Duty>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in Sheet<ContentFinderCondition>())
            {
                var title = row.Name.ExtractText();
                if (title.Length > 0)
                    duties.TryAdd(title, new Duty(title, row.ContentType.ValueNullable?.Icon ?? 0));
            }
        }

        return duties.TryGetValue(name, out var duty) ? duty with { Name = name } : new Duty(name, 0);
    }

    public Named? Augmented(uint item)
    {
        augmented ??= Sheet<Item>()
            .Where(row => StartsWith(row.Name.ExtractText(), "Augmented "))
            .GroupBy(row => row.Name.ExtractText())
            .ToDictionary(group => group.Key, group => group.First().RowId);
        if (Sheet<Item>().GetRowOrDefault(item) is not { } plain)
            return null;

        var name = $"Augmented {plain.Name.ExtractText()}";
        return augmented.TryGetValue(name, out var better) ? new Named(better, name) : null;
    }

    public Vendor? VendorFor(uint shop)
    {
        sellers ??= ReadSellers();
        if (!sellers.TryGetValue(shop, out var npcs))
            return null;

        places ??= ReadPlaces(sellers.Values.SelectMany(ids => ids).ToHashSet());
        foreach (var npc in npcs)
        {
            if (places.TryGetValue(npc, out var place) &&
                Sheet<ENpcResident>().GetRowOrDefault(npc)?.Singular.ExtractText() is { Length: > 0 } name)
                return new Vendor(name, place);
        }

        return null;
    }

    private Dictionary<uint, List<uint>> ReadSellers()
    {
        var topics = excel.GetSheet<TopicSelect>(Language.English);
        var handlers = excel.GetSheet<PreHandler>(Language.English);
        var shops = Sheet<SpecialShop>();
        var gilShops = Sheet<GilShop>();
        var result = new Dictionary<uint, List<uint>>();

        void Add(uint id, uint npc, int depth)
        {
            if (shops.HasRow(id) || gilShops.HasRow(id))
            {
                if (!result.TryGetValue(id, out var list))
                    result[id] = list = [];
                list.Add(npc);
            }

            if (depth > 2)
                return;
            if (topics.GetRowOrDefault(id) is { } topic)
            {
                foreach (var entry in topic.Shop)
                    Add(entry.RowId, npc, depth + 1);
            }

            if (handlers.GetRowOrDefault(id) is { } handler)
                Add(handler.Target.RowId, npc, depth + 1);
        }

        foreach (var npc in excel.GetSheet<ENpcBase>(Language.None))
        {
            foreach (var data in npc.ENpcData)
                Add(data.RowId, npc.RowId, 0);
        }

        return result;
    }

    private Dictionary<uint, string> ReadPlaces(HashSet<uint> npcs)
    {
        var result = new Dictionary<uint, string>();
        foreach (var spot in excel.GetSheet<Level>(Language.None))
        {
            if (npcs.Contains(spot.Object.RowId) && spot.Territory.ValueNullable is { } territory)
                result.TryAdd(spot.Object.RowId, Place(territory, spot.X, spot.Z));
        }

        foreach (var territory in Sheet<TerritoryType>())
        {
            var background = territory.Bg.ExtractText();
            var folder = background.IndexOf("/level/", StringComparison.Ordinal);
            if (folder < 0 || territory.TerritoryIntendedUse.RowId is not (0 or 1))
                continue;

            var file = level($"bg/{background[..folder]}/level/planevent.lgb");
            if (file == null)
                continue;

            foreach (var placed in file.Layers.SelectMany(layer => layer.InstanceObjects))
            {
                if (placed.Object is LayerCommon.ENPCInstanceObject npc &&
                    npcs.Contains(npc.ParentData.ParentData.BaseId))
                    result.TryAdd(npc.ParentData.ParentData.BaseId,
                        Place(territory, placed.Transform.Translation.X, placed.Transform.Translation.Z));
            }
        }

        return result;
    }

    private string Place(TerritoryType territory, float x, float z)
    {
        var zone = Sheet<PlaceName>().GetRowOrDefault(territory.PlaceName.RowId)?.Name.ExtractText() ?? "?";
        if (territory.Map.ValueNullable is not { } map)
            return zone;

        var scale = map.SizeFactor / 100f;
        float Coordinate(float value, short offset) => 41f / scale * (((value + offset) * scale + 1024f) / 2048f) + 1f;
        return string.Create(CultureInfo.InvariantCulture,
            $"{zone} (X {Coordinate(x, map.OffsetX):0.0}, Y {Coordinate(z, map.OffsetY):0.0})");
    }

    private Dictionary<uint, List<Exchange>> ReadExchanges()
    {
        var tomestones = new Dictionary<uint, uint>();
        foreach (var tomestone in excel.GetSheet<TomestonesItem>(Language.None))
        {
            if (tomestone.Tomestones.RowId != 0)
                tomestones[tomestone.Tomestones.RowId] = tomestone.Item.RowId;
        }

        var names = Sheet<Item>();
        var result = new Dictionary<uint, List<Exchange>>();
        foreach (var shop in Sheet<SpecialShop>())
        {
            var indexed = shop.UseCurrencyType is 2 or 4 or 16;
            foreach (var entry in shop.Item)
            {
                var costs = new List<Cost>();
                foreach (var cost in entry.ItemCosts)
                {
                    var id = cost.ItemCost.RowId;
                    if (id == 0)
                        continue;

                    var tomestone = indexed && tomestones.ContainsKey(id);
                    if (tomestone)
                        id = tomestones[id];
                    var name = names.GetRowOrDefault(id)?.Name.ExtractText() ?? "?";
                    costs.Add(new Cost(id, name, cost.CurrencyCost, tomestone));
                }

                foreach (var received in entry.ReceiveItems)
                {
                    if (received.Item.RowId == 0 || costs.Count == 0)
                        continue;
                    if (!result.TryGetValue(received.Item.RowId, out var list))
                        result[received.Item.RowId] = list = [];
                    list.Add(new Exchange(costs, shop.RowId));
                }
            }
        }

        return result;
    }

    private ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T> => excel.GetSheet<T>(Language.English);

    private static int Percent(BaseParam parameter, uint slot) => slot switch
    {
        1 => parameter.OneHandWeaponPercent,
        2 => parameter.OffHandPercent,
        3 => parameter.HeadPercent,
        4 => parameter.ChestPercent,
        5 => parameter.HandsPercent,
        7 => parameter.LegsPercent,
        8 => parameter.FeetPercent,
        9 => parameter.EarringPercent,
        10 => parameter.NecklacePercent,
        11 => parameter.BraceletPercent,
        12 => parameter.RingPercent,
        13 => parameter.TwoHandWeaponPercent,
        _ => 0,
    };

    private static string Short(string stat) => stat switch
    {
        "Critical Hit" => "CRT",
        "Determination" => "DET",
        "Direct Hit Rate" => "DH",
        "Skill Speed" => "SKS",
        "Spell Speed" => "SPS",
        "Tenacity" => "TEN",
        "Piety" => "PIE",
        _ => stat,
    };
}
