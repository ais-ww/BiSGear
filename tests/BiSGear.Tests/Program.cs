using BiSGear.Core;

var failures = 0;

void Check(string name, bool ok)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}");
    if (!ok) failures++;
}

var sheet = SheetParser.Parse("""
    {"sets":[
      {"name":"== 2.5 ==","items":{},"isSeparator":true},
      {"name":"2.50","food":9,"items":{"Weapon":{"id":1,"materia":[{"id":5},{"id":-1}]},"Head":{"id":2,"materia":[]}}}
    ]}
    """);
Check("separators are kept apart from sets", sheet is [{ Separator: true }, { Separator: false, Food: 9 }]);
Check("items and materia are read", sheet[1].Items[Slot.Weapon] is { Id: 1, Materia: [5] } && sheet[1].Items.Count == 2);
Check("a single set is read as a sheet", SheetParser.Parse("""{"name":"2.43","items":{"Weapon":{"id":1}}}""") is [{ Name: "2.43" }]);
Check("a two handed weapon counts twice", SheetParser.ItemLevel(sheet[1], p => p.Id == 1 ? 795 : 780) == (795 * 2 + 780) / 12);
var melded = SheetParser.Parse("""
    {"name":"x","items":{"Head":{"id":1,"materia":[{"id":7},{"id":8}]},"Body":{"id":2,"materia":[{"id":8}]}}}
    """);
Check("materia are totalled, most used first", SheetParser.MateriaNeeded(melded[0]).SequenceEqual([(8u, 2), (7u, 1)]));
var synced = SheetParser.Parse("""
    {"customItems":[{"fakeId":10000000336024,"name":"Synced Head","ilvl":600}],
     "sets":[{"name":"TEA","items":{"Head":{"id":10000000336024,"materia":[]}}}]}
    """);
Check("placeholder pieces keep their name and level",
    synced[0].Items[Slot.Head] is { Id: 0, Custom: { Name: "Synced Head", Level: 600 } });

var relic = SheetParser.Parse("""
    {"name":"x","items":{"Weapon":{"id":1,"relicStats":{"tenacity":108,"crit":447,"dhit":0,"determination":447}}}}
    """);
Check("relic stats are listed highest first, without the empty ones",
    relic[0].Items[Slot.Weapon].Relic == "CRT 447   DET 447   TEN 108" && sheet[1].Items[Slot.Weapon].Relic == "");

var sheeted = SheetParser.Parse("""{"level":90,"ilvlSync":665,"partyBonus":0,"race":"Midlander","sets":[{"name":"x","items":{"Head":{"id":1}}}]}""");
Check("a sheet passes its level, sync, party bonus and race to its sets",
    sheeted[0] is { Level: 90, Sync: 665, Party: 0, Race: "Midlander" } && sheet[1] is { Level: 100, Sync: 0, Party: 5 });
var helm = new ItemStats(new Dictionary<string, int> { ["strength"] = 100, ["vitality"] = 100, ["crit"] = 200, ["determination"] = 150 },
    new Dictionary<string, int> { ["crit"] = 200, ["determination"] = 200 });
var lines = Stats.Total("WAR", 100, 5, new Body(105, 110),
    [new Melded(helm, [("crit", 54), ("determination", 54)])], [new Bonus("vitality", 10, 297)]);
int Value(string name) => lines.First(l => l.Name == name).Value;
Check("materia stop at the item's cap", Value("CRT") == 420 + 200 && Value("DET") == 440 + 200);
Check("main stat and vitality get the job, the food and the party bonus",
    Value("STR") == (462 + 100) * 105 / 100 && Value("VIT") == (484 + 100 + 58) * 105 / 100);
Check("a tank sees skill speed and tenacity", lines.Select(l => l.Name).SequenceEqual(["STR", "VIT", "CRT", "DET", "DH", "SKS", "TEN"]));
Check("base speed gives a 2.50 recast and base crit 5%", lines.First(l => l.Name == "SKS").Detail == "GCD 2.50" &&
    Stats.Total("PCT", 100, 0, new Body(115, 100), [], []).First(l => l.Name == "CRT").Detail == "5.0% x1.40");
Check("food says what it raises", Stats.Describe([new Bonus("crit", 10, 91)]) == "CRT +10% (max 91)");

GearSet Named(string name, bool separator = false) => new(name, separator, new Dictionary<Slot, Piece>(), 0);
var arranged = Organizer.Arrange(
[
    new Section("Savage",
    [
        Named("2.50 Savage"), Named("2.50 DMU"), Named("=== UMAD ===", true), Named("2.47"),
        Named("=== Week 1 ===", true), Named("2.44"), Named("=== Heavyweight ===", true), Named("W1 budget"), Named("top tier 2.45"), Named("UWU/UCoB 2.50"),
    ]),
    new Section("The Epic of Alexander (TEA)", [Named("2.46")]),
]);
string Sets(string section) => string.Join(", ", arranged.First(s => s.Name == section).Sets.Select(s => s.Name));
Check("sets go to the ultimate their name or heading mentions, and dancing mad ones stay with savage",
    Sets("Savage + Dancing Mad (DMU)") == "2.50 Savage, 2.50 DMU, === UMAD ===, 2.47, === Heavyweight ===, top tier 2.45");
Check("a set for two ultimates is in both, and ordinary words are not acronyms",
    Sets("The Weapon's Refrain (UWU)").EndsWith("UWU/UCoB 2.50") && Sets("The Unending Coil (UCoB)").EndsWith("UWU/UCoB 2.50") &&
    Sets("The Omega Protocol (TOP)") == "" && Sets("The Epic of Alexander (TEA)") == "2.46");

var shipped = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "bis-links.json"));
Check("every job has a chaotic set, and it sits after the ultimates", Catalog.Jobs.All(job =>
    Catalog.For(job, """{"children":[]}""", shipped)[Catalog.Names.Count - 1] is { Name: "The Cloud of Darkness Min. ilvl (CoD)", Sources.Count: > 0 }));

var merged = Organizer.Arrange(
[
    new Section("Savage", [Named("2.50"), Named("2.50 Kefka weapon")]),
    new Section("Dancing Mad (DMU)", [Named("2.50 Kefka weapon"), Named("MP set")]),
]);
Check("savage and dancing mad are one entry, each under its heading, without repeats",
    merged[0].Name == "Savage + Dancing Mad (DMU)" && merged.All(s => s.Name != "Savage" && s.Name != "Dancing Mad (DMU)") &&
    string.Join(", ", merged[0].Sets.Select(s => s.Name)) == "=== Savage ===, 2.50, 2.50 Kefka weapon, === Dancing Mad (DMU) ===, MP set");


var etro = Etro.Parse(
    """
    {"name":"DSR","level":90,"itemLevelSync":605,"partyBonus":1.05,"clanName":"Xaela","fingerL":10,"fingerR":10,
     "relics":{"weapon":"abc"},"materia":{"10R":{"2":22,"1":21}}}
    """,
    new Dictionary<string, string> { ["abc"] = """{"baseItemId":40935,"param0":22,"param0Value":306,"param1":44,"param1Value":72}""" },
    """{"item":44178}""");
Check("an etro set reads relic stats, food, ring materia and sync",
    etro is { Name: "DSR", Level: 90, Sync: 605, Party: 5, Race: "Xaela", Food: 44178 } &&
    etro.Items[Slot.Weapon] is { Id: 40935, Relic: "DH 306   DET 72" } &&
    etro.Items[Slot.RingLeft].Materia.Count == 0 && etro.Items[Slot.RingRight].Materia.SequenceEqual([21u, 22u]));
Check("an etro link points at etro", Catalog.For("DRG", """{"children":[]}""",
    """{"DRG":[{"name":"The Unending Coil (UCoB)","links":["etro:abc"]}]}""").Single(e => e.Name == "The Unending Coil (UCoB)").Sources[0] is
    { Url: "https://etro.gg/api/gearsets/abc/", Page: "https://etro.gg/gearset/abc" });

Check("an entry of its own, like criterion, comes last and keeps every set",
    Catalog.For("RPR", """{"children":[]}""", shipped).Last().Name == "Criterion: Merchant's Tale" &&
    Organizer.Arrange([new Section("Criterion: Merchant's Tale", [Named("2.49 TOP week 1")])]).Last() is { Name: "Criterion: Merchant's Tale", Sets.Count: 1 } &&
    Catalog.For("DRK", """{"children":[]}""", shipped).Last().Name == "The Cloud of Darkness Min. ilvl (CoD)");

Check("a sheet sharing its entry gets its own title as a heading",
    SheetParser.Titled("""{"name":"FRU Relic Sets","sets":[{"name":"2.17","items":{"Weapon":{"id":1}}}]}""") is
    [{ Name: "=== FRU Relic Sets ===", Separator: true }, { Name: "2.17", Separator: false }]);
var filler = Catalog.Filler("AST", "Dragonsong's Reprise (DSR)")!;
Check("old ultimates without a sheet list a synced piece for every slot at the level that caps them",
    filler.Items.Count == 11 && filler.Items[Slot.Head].Custom is { Name: "Synced Head", Level: 725, Stats: null } &&
    Catalog.Filler("SGE", "The Unending Coil (UCoB)")!.Items[Slot.Ears].Custom!.Level == 470 &&
    Catalog.Filler("MCH", "The Epic of Alexander (TEA)", 44178) is { Food: 44178 } && Catalog.Filler("DRG", "The Epic of Alexander (TEA)") == null);
Check("bard's old ultimates mention the relic bow",
    Catalog.Note("BRD", "The Omega Protocol (TOP)") == "A tuned relic bow can be a gain." && Catalog.Note("AST", "The Omega Protocol (TOP)") == "");

var index = """
    {"type":"dir","children":[{"fileName":"war","type":"dir","children":[
      {"fileName":"archive","type":"dir","children":[{"fileName":"old.json","type":"file"}]},
      {"fileName":"ultimate","type":"dir","children":[{"fileName":"tea.json","type":"file"},{"fileName":"fru.json","type":"file"}]},
      {"fileName":"prog.json","type":"file"},
      {"fileName":"current.json","type":"file","contentName":"7.55 WAR BiS"}]}]}
    """;
var war = Catalog.For("WAR", index, "{}");
Check("every job has the same entries, newest ultimate first", war.Select(e => e.Name).SequenceEqual(
    ["Savage", "Dancing Mad (DMU)", "Futures Rewritten (FRU)", "The Omega Protocol (TOP)", "Dragonsong's Reprise (DSR)",
     "The Epic of Alexander (TEA)", "The Weapon's Refrain (UWU)", "The Unending Coil (UCoB)", "The Cloud of Darkness Min. ilvl (CoD)"]));
Check("static sets point at their files", war[2].Sources is
    [{ Url: "https://staticbis.xivgear.app/war/ultimate/fru.json", Page: "https://xivgear.app/?page=bis%7Cwar%7Cultimate%7Cfru" }]);
Check("an entry nobody has a set for is empty", war[1].Sources.Count == 0);

var listed = Catalog.For("WAR", index, """{"WAR":[{"name":"Savage","links":["abc","def"]}]}""");
Check("a listed link replaces the static sheet of the same name",
    listed[0].Sources.Count == 2 && listed[0].Sources[0].Url.EndsWith("/shortlink/abc"));
var whm = Catalog.For("WHM", index, """{"WHM":[{"name":"Savage","links":["abc"]}]}""");
Check("a job with only listed links works", whm[0].Sources.Count == 1 && whm.Skip(1).All(e => e.Sources.Count == 0));

var split = Catalog.For("GNB", """
    {"type":"dir","children":[{"fileName":"gnb","type":"dir","children":[
      {"fileName":"prog","type":"dir","children":[{"fileName":"budget.json","type":"file"},{"fileName":"penta.json","type":"file"}]},
      {"fileName":"criterion","type":"dir","children":[{"fileName":"ass.json","type":"file"}]},
      {"fileName":"unreal.json","type":"file"}]}]}
    """, "{}");
Check("prog and other sheets are left out", split.Sum(e => e.Sources.Count) == 0);
Check("classes map to their job", Catalog.JobFor("gla") == "PLD" && Catalog.JobFor("war") == "WAR" && Catalog.JobFor("CRP") == null);

static string Show(IReadOnlyList<Step> steps) =>
    string.Join(" + ", steps.Select(s => s.From.Count > 0 ? $"{s.Text} [{Show(s.From)}]" : s.Text));

static GearSet Marked(string name, uint weapon) =>
    new(name, false, new Dictionary<Slot, Piece> { [Slot.Weapon] = new Piece(weapon, []) }, 0);
var one = Marked("2.50", 1);
var two = Marked("2.50", 2);
var heading = new GearSet("=== Savage ===", true, new Dictionary<Slot, Piece>(), 0);
var tail = new GearSet("=== Dancing Mad (DMU) ===", true, new Dictionary<Slot, Piece>(), 0);
var three = Marked("MP set", 3);
GearSet[] listedSets = [heading, one, two, tail, three];
Check("sets with the same name are starred one by one", Favorites.Key("WAR", "Savage", one) != Favorites.Key("WAR", "Savage", two));
Check("a favorite comes first, and a heading left empty goes",
    Favorites.Order("WAR", "Savage", listedSets, [Favorites.Key("WAR", "Savage", three)]).SequenceEqual([three, heading, one, two]));
Check("with no favorite the order is kept", Favorites.Order("WAR", "Savage", listedSets, []).SequenceEqual(listedSets));

var simmed = Marked("2.50", 1) with { Food = 7 };
Check("a sim value belongs to one job and one gear", Sims.Key("WAR", simmed) == Sims.Key("WAR", simmed with { Name = "other name", Page = "x" }) &&
    Sims.Key("WAR", simmed) != Sims.Key("PLD", simmed) && Sims.Key("WAR", simmed) != Sims.Key("WAR", simmed with { Food = 8 }));
Check("a dmg per 100 potency value is told apart from dps", Sims.Unit("12402.73") == "DMG/100p" && Sims.Unit("24256") == "DPS" && Sims.Unit("") == "");
Check("sim values are read", Sims.Parse("{\"AB\": \"24256\"}")["AB"] == "24256");

var commented = SheetParser.Parse("""{"sets":[{"name":"2.50","description":" Meld order matters. ","items":{"Weapon":{"id":1}}},{"name":"2.45","items":{"Weapon":{"id":2}}}]}""");
Check("the comment under a set is read", commented[0].Comment == "Meld order matters." && commented[1].Comment == "");

var grouped = SheetParser.Parse("""{"sets":[{"name":"Tome rings","isSeparator":true,"description":"Augment one."},{"name":"a","items":{"Weapon":{"id":1}}},{"name":"b","description":"Slow.","items":{"Weapon":{"id":2}}},{"name":"Other","isSeparator":true},{"name":"c","items":{"Weapon":{"id":3}}}]}""");
Check("the comment of a heading goes with every set under it", SheetParser.Comments(grouped, grouped[1]) == "Augment one." &&
    SheetParser.Comments(grouped, grouped[2]) == "Augment one.\n\nSlow." && SheetParser.Comments(grouped, grouped[4]) == "");

Check("relic goes after the name, once", SheetParser.Relic("2.39") == "2.39 - Relic" && SheetParser.Relic("Max ilvl") == "Max ilvl - Relic" &&
    SheetParser.Relic("2.41 Relic SPS") == "2.41 Relic SPS" && SheetParser.Relic("=== FRU ===") == "=== FRU - Relic ===");

var both = Catalog.For("DRG", """{"children":[]}""", """{"DRG":[{"name":"Futures Rewritten (FRU)","links":["bis:drg/ultimate/fru","abc"]}]}""")
    .First(entry => entry.Name == "Futures Rewritten (FRU)").Sources;
Check("a published sheet can be listed next to a shared one", both.Count == 2 &&
    both[0] == new Source("https://staticbis.xivgear.app/drg/ultimate/fru.json", "https://xivgear.app/?page=bis%7Cdrg%7Cultimate%7Cfru") &&
    both[1].Url.EndsWith("/shortlink/abc"));

var one710 = Catalog.For("RPR", """{"children":[]}""", """{"RPR":[{"name":"Savage","links":["abc#710 - DT Relic=474 SKS - Relic"]}]}""")
    .First(entry => entry.Name == "Savage").Sources[0];
var chosenSets = one710.Picked(SheetParser.Parse("""{"sets":[{"name":"710 - DT Relic","items":{"Weapon":{"id":1}}},{"name":"2.49","items":{"Weapon":{"id":2}}}]}"""));
Check("one set can be taken from a sheet and renamed", one710.Url.EndsWith("/shortlink/abc") &&
    chosenSets.Count == 1 && chosenSets[0].Name == "474 SKS - Relic" && chosenSets[0].Items[Slot.Weapon].Id == 1);

var wantedRings = new GearSet("rings", false, new Dictionary<Slot, Piece>
{
    [Slot.RingLeft] = new Piece(9, [1u, 2u]),
    [Slot.RingRight] = new Piece(9, [3u, 3u]),
    [Slot.Head] = new Piece(5, [1u, 4u]),
    [Slot.Body] = new Piece(6, [1u]),
}, 0);
var marked = GearCheck.Compare(wantedRings,
    [new Owned(9, [3u, 3u], true), new Owned(9, [2u, 1u], true), new Owned(5, [4u, 7u], false)]);
Check("materia count whatever their order, on either ring", marked[Slot.RingLeft].Item == Have.Equipped &&
    marked[Slot.RingLeft].Materia.All(hit => hit) && marked[Slot.RingRight].Materia.All(hit => hit));
Check("a piece in the armoury is told apart from a missing one", marked[Slot.Head].Item == Have.Stored &&
    marked[Slot.Head].Materia.SequenceEqual(new[] { false, true }) && marked[Slot.Body].Item == Have.Missing &&
    !marked[Slot.Body].Materia[0]);
var single = GearCheck.Compare(wantedRings, [new Owned(9, [3u, 3u], true)]);
Check("one ring does not fill both ring slots", single[Slot.RingRight].Item == Have.Equipped &&
    single[Slot.RingLeft].Item == Have.Missing);

var relicSet = new GearSet("relic", false, new Dictionary<Slot, Piece>
{
    [Slot.Weapon] = new Piece(7, [], RelicStats: [("crit", 306), ("determination", 72)]),
}, 0);
Check("relic stats count whatever their order",
    GearCheck.Compare(relicSet, [new Owned(7, [], true, [("determination", 72), ("crit", 306)])])[Slot.Weapon].Relic == true);
Check("wrong relic stats are flagged",
    GearCheck.Compare(relicSet, [new Owned(7, [], true, [("determination", 306), ("crit", 72)])])[Slot.Weapon].Relic == false &&
    GearCheck.Compare(relicSet, [])[Slot.Weapon].Relic == false);

var game = new FakeSources();
game.Add(10, new Cost(100, "AAC Illustrated: HW Edition II", 4, false));
game.Add(11, new Cost(20, "Old Coat", 1, false), new Cost(21, "Twine", 1, false));
game.Add(20, new Cost(101, "Allagan Tomestone of Mnemonics", 825, true));
game.Add(21, new Cost(102, "Sack of Nuts", 3000, false));
game.Add(21, new Cost(103, "AAC Illustrated: HW Edition III", 4, false));
game.Crafted[30] = new Crafter("Cooking", 15);

Check("savage gear shows the book and its floor", Show(Obtain.Steps(10, game)) == "4x AAC Illustrated: HW Edition II (savage floor 2)");
Check("augmented gear shows both parts and where they come from", Show(Obtain.Steps(11, game)) ==
    "Old Coat [825 Mnemonics tomestones] + Twine [4x AAC Illustrated: HW Edition III (savage floor 3)]");
Check("crafted items say who crafts them", Show(Obtain.Steps(30, game)) == "Crafted (Cooking)");
Check("an item with no source is a drop", Show(Obtain.Steps(40, game)) == "Duty drop or quest");
Check("each step says which icon it needs",
    Obtain.Steps(11, game) is [{ Kind: StepKind.Item, Item: 20, From: [{ Kind: StepKind.Tomestone, Item: 101 }] }, { From: [{ Kind: StepKind.Book }] }] &&
    Obtain.Steps(30, game) is [{ Kind: StepKind.Crafted, Icon: 15 }]);
game.Duties[100] = new Duty("Heavyweight M2", 5);
Check("a savage drop comes before its books", Obtain.Steps(10, game) is
    [{ Kind: StepKind.SavageDrop, Text: "Drop from Heavyweight M2", Icon: 5 }, { Kind: StepKind.Or }, { Kind: StepKind.Book }]);
game.Vendors[1] = new Vendor("Hhihwi", "Solution Nine");
game.Shop = 1;
game.Add(12, new Cost(100, "AAC Illustrated: HW Edition II", 4, false));
game.Add(13, new Cost(20, "Old Coat", 1, false), new Cost(21, "Twine", 1, false));
Check("the vendor follows the books it trades", Obtain.Steps(12, game) is
    [{ Kind: StepKind.SavageDrop }, { Kind: StepKind.Or }, { Kind: StepKind.Book }, { Kind: StepKind.Where, Text: "Trade at Hhihwi - Solution Nine" }]);
Check("a two part trade says both", Obtain.Steps(13, game) is
    [_, _, { Kind: StepKind.Where, Text: "Trade both at Hhihwi - Solution Nine" }]);
game.Add(50, new Cost(1, "Gil", 100, false));
game.Add(51, new Cost(1, "Gil", 100, false), new Cost(20, "Old Coat", 1, false));
Check("gil is never shown", Show(Obtain.Steps(50, game)) == "Duty drop or quest" && !Show(Obtain.Steps(51, game)).Contains("Gil"));
game.Known[70] = new Origin(["Lapis Manalis"]);
Check("a dungeon piece names its dungeon", Show(Obtain.Steps(70, game)) == "Drop from Lapis Manalis");
game.Known[104] = new Origin(["Abyssos: The Eighth Circle (Savage)"]);
game.Add(71, new Cost(104, "Abyssos Mythos IV", 8, false));
Check("a book says which raid drops it", Obtain.Steps(71, game) is
    [{ Kind: StepKind.Item, From: [{ Text: "Drop from Abyssos: The Eighth Circle (Savage)" }] }, { Kind: StepKind.Where }]);
game.Known[72] = new Origin([], Gone: true);
game.Better[72] = new Named(73, "Augmented Ring");
game.Add(73, new Cost(101, "Allagan Tomestone of Poetics", 375, true));
game.Add(73, new Cost(72, "Ring", 1, false), new Cost(102, "Sack of Nuts", 1, false));
Check("a piece that is gone points at its augmented version, bought without it", Obtain.Steps(72, game) is
    [{ Kind: StepKind.Gone }, { Kind: StepKind.Item, Text: "Augmented Ring instead", From: [{ Kind: StepKind.Tomestone }, { Kind: StepKind.Where }] }]);
game.Known[74] = new Origin([], "Reward of the quest Enter the Viper");
Check("a note stands in when there is no vendor or duty", Show(Obtain.Steps(74, game)) == "Reward of the quest Enter the Viper");
Check("the sources file is read", Origins.Parse("""{"5":{"duty":["A"],"note":"B","gone":true},"6":{}}""") is var parsed &&
    parsed[5] is { Note: "B", Gone: true, Duties: ["A"] } && parsed[6] is { Gone: false, Duties: [] });
Check("every job has the main stat its potion raises",
    Catalog.MainStat("PLD") == "Strength" && Catalog.MainStat("VPR") == "Dexterity" &&
    Catalog.MainStat("SGE") == "Mind" && Catalog.MainStat("PCT") == "Intelligence");
game.Relics[60] = "Dawntrail relic (Phantom Weapons)";
game.Add(60, new Cost(104, "Ecliptic Arcanite", 3, false));
Check("a relic names its quest line, not the last step's items",
    Obtain.Steps(60, game) is [{ Kind: StepKind.Relic, Text: "Dawntrail relic (Phantom Weapons)", From: [] }]);
Check("book numbers map to floors", Obtain.Floor("X Edition IV") == 4 && Obtain.Floor("Edition of Nothing") == null);

Console.WriteLine(failures == 0 ? "All tests passed" : $"{failures} failed");
return failures;

internal sealed class FakeSources : IItemSources
{
    private readonly Dictionary<uint, List<Exchange>> exchanges = [];

    public Dictionary<uint, Crafter> Crafted { get; } = [];

    public uint Shop { get; set; }

    public void Add(uint item, params Cost[] costs)
    {
        if (!exchanges.TryGetValue(item, out var list))
            exchanges[item] = list = [];
        list.Add(new Exchange(costs, Shop));
    }

    public IReadOnlyList<Exchange> Exchanges(uint item) => exchanges.TryGetValue(item, out var list) ? list : [];

    public Crafter? Crafter(uint item) => Crafted.GetValueOrDefault(item);

    public Dictionary<uint, Origin> Known { get; } = [];

    public Dictionary<uint, Named> Better { get; } = [];

    public Origin Origin(uint item) => Known.GetValueOrDefault(item) ?? BiSGear.Core.Origin.None;

    public Named? Augmented(uint item) => Better.GetValueOrDefault(item);

    public Duty Duty(string name) => new(name, 0);

    public Dictionary<uint, Vendor> Vendors { get; } = [];


    public Vendor? VendorFor(uint shop) => Vendors.GetValueOrDefault(shop);

    public Dictionary<uint, Duty> Duties { get; } = [];

    public Duty? DropsIn(uint book) => Duties.GetValueOrDefault(book);

    public Dictionary<uint, string> Relics { get; } = [];

    public string? Relic(uint item) => Relics.GetValueOrDefault(item);
}
