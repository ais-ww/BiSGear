using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using BiSGear.Core;
using BiSGear.Game;

namespace BiSGear.Windows;

internal sealed class BisWindow : Window
{
    private const float Width = 840;

    private static readonly Vector4 Gold = new(0.87f, 0.74f, 0.48f, 1f);
    private static readonly Vector4 Green = new(0.36f, 0.82f, 0.4f, 1f);
    private static readonly Vector4 Yellow = new(0.95f, 0.82f, 0.22f, 1f);
    private static readonly Vector4 Red = new(0.92f, 0.3f, 0.3f, 1f);
    private static readonly Slot[] Left = [Slot.Head, Slot.Body, Slot.Hand, Slot.Legs, Slot.Feet];
    private static readonly Slot[] Right = [Slot.Ears, Slot.Neck, Slot.Wrist, Slot.RingLeft, Slot.RingRight];

    private readonly BisLibrary library;
    private readonly ItemBook book;
    private readonly Task prepared;
    private readonly ITextureProvider textures;
    private readonly Configuration configuration;
    private readonly IReadOnlyDictionary<string, string> sims;
    private string job = Catalog.Jobs[0];
    private int entry;
    private GearSet? chosen;
    private (string Job, GearSet Set) totalled;
    private IReadOnlyList<StatLine> totals = [];
    private string damage = "";
    private readonly Wardrobe wardrobe;
    private readonly Func<string?> currentJob;
    private bool checking;
    private IReadOnlyDictionary<Slot, Mark>? marks;

    public BisWindow(BisLibrary library, ItemBook book, Task prepared, ITextureProvider textures, Configuration configuration,
        IReadOnlyDictionary<string, string> sims, Wardrobe wardrobe, Func<string?> currentJob)
        : base("BiS Gear", ImGuiWindowFlags.AlwaysAutoResize)
    {
        this.library = library;
        this.book = book;
        this.prepared = prepared;
        this.textures = textures;
        this.configuration = configuration;
        this.sims = sims;
        this.wardrobe = wardrobe;
        this.currentJob = currentJob;
    }

    public void Show(string? newJob)
    {
        Select(newJob ?? job);
        IsOpen = true;
        BringToFront();
    }

    private void Select(string newJob)
    {
        job = newJob;
        entry = 0;
        chosen = null;
    }

    public override void Draw()
    {
        var scale = ImGuiHelpers.GlobalScale;

        if (!prepared.IsCompletedSuccessfully)
        {
            ImGui.TextDisabled(prepared.IsFaulted ? "Could not read the game data." : "Loading...");
            return;
        }

        var frame = ImGui.GetFrameHeight();
        Icon(book.JobIcon(job), frame / scale);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(70 * scale);
        using (var combo = ImRaii.Combo("##job", job, ImGuiComboFlags.HeightLargest))
        {
            if (combo)
            {
                foreach (var other in Catalog.Jobs)
                    JobRow(other);
            }
        }

        var sections = library.Sections(job);
        if (!sections.IsCompletedSuccessfully)
        {
            Waiting(sections.IsFaulted);
            return;
        }

        entry = Math.Clamp(entry, 0, sections.Result.Count - 1);
        var current = sections.Result[entry];
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Width * scale - frame - 70 * scale - ImGui.GetStyle().ItemSpacing.X * 2);
        using (var combo = ImRaii.Combo("##sheet", current.Name, ImGuiComboFlags.HeightLargest))
        {
            if (combo)
            {
                for (var i = 0; i < sections.Result.Count; i++)
                {
                    if (ImGui.Selectable($"{sections.Result[i].Name}##{i}", i == entry))
                    {
                        entry = i;
                        chosen = null;
                    }
                }
            }
        }

        if (current.Sets.All(gear => gear.Separator))
        {
            ImGui.TextDisabled("No set yet.");
            return;
        }

        if (Catalog.Note(job, current.Name) is { Length: > 0 } note)
            ImGui.TextDisabled(note);

        var drawn = DrawSet(current);
        ImGui.Separator();
        DrawFooter(drawn.Page);
    }

    private void DrawFooter(string page)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorPosX();
        if (page.Length > 0)
        {
            if (ImGui.SmallButton(Etro.Owns(page) ? "Open in etro.gg" : "Open in xivgear.app"))
                Util.OpenLink(page);
            ImGui.SameLine();
        }

        var right = currentJob() == job;
        var label = !right ? $"Switch to {job} to check your gear" : checking ? "Hide gear check" : "Check your gear";
        ImGui.SetCursorPosX(start + Width * scale - ImGui.CalcTextSize(label).X - ImGui.GetStyle().FramePadding.X * 2);
        using (ImRaii.Disabled(!right))
        {
            if (ImGui.SmallButton($"{label}##check"))
                checking = !checking;
        }

        if (right && ImGui.IsItemHovered())
            ImGui.SetTooltip("Green: equipped\nYellow: in your armoury or bags\nRed: missing");
    }

    private void Outline(Vector4 color)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var edge = new Vector2(scale);
        ImGui.GetWindowDrawList().AddRect(ImGui.GetItemRectMin() - edge, ImGui.GetItemRectMax() + edge,
            ImGui.GetColorU32(color), 4 * scale, ImDrawFlags.None, 2 * scale);
    }

    private void JobRow(string other)
    {
        const float Size = 22;
        var area = Size * ImGuiHelpers.GlobalScale;
        var start = ImGui.GetCursorPos();
        if (ImGui.Selectable($"##{other}", other == job, ImGuiSelectableFlags.None, new Vector2(0, area)))
            Select(other);

        ImGui.SetCursorPos(start);
        Icon(book.JobIcon(other), Size);
        ImGui.SameLine();
        ImGui.SetCursorPosY(start.Y + (area - ImGui.GetTextLineHeight()) / 2);
        ImGui.TextUnformatted(other);
    }

    private GearSet DrawSet(Section section)
    {
        var sets = Favorites.Order(job, section.Name, section.Sets, configuration.Favorites);
        var shown = chosen is { } picked && sets.Contains(picked) ? picked : sets.First(gear => !gear.Separator);
        chosen = shown;

        ImGui.SetNextItemWidth(Width * ImGuiHelpers.GlobalScale);
        using (var combo = ImRaii.Combo("##set", Label(shown)))
        {
            if (combo)
            {
                for (var i = 0; i < sets.Count; i++)
                {
                    if (sets[i].Separator)
                    {
                        ImGui.TextDisabled(Heading(sets, i));
                        continue;
                    }

                    if (configuration.Favorites.Contains(Favorites.Key(job, section.Name, sets[i])))
                    {
                        using (ImRaii.PushFont(UiBuilder.IconFont))
                            ImGui.TextColored(Gold, FontAwesomeIcon.Star.ToIconString());
                        ImGui.SameLine();
                    }

                    if (ImGui.Selectable($"{Label(sets[i])}##{i}", sets[i] == shown))
                        chosen = sets[i];
                }
            }
        }

        DrawComments(SheetParser.Comments(section.Sets, shown));
        marks = checking && currentJob() == job ? GearCheck.Compare(shown, wardrobe.Holding(shown)) : null;

        var row = ImGui.GetCursorPos();
        var frame = ImGui.GetFrameHeight();
        ImGui.SetCursorPosX(row.X + Width * ImGuiHelpers.GlobalScale - frame);
        Star(Favorites.Key(job, section.Name, shown), frame);
        if (SheetParser.MateriaNeeded(shown).Count > 0)
            ImGui.SetCursorPos(row);

        DrawMateria(shown);
        DrawStats(shown);

        DrawGear(shown);
        return shown;
    }

    private static void DrawComments(string comments)
    {
        if (comments.Length == 0)
            return;

        ImGui.TextUnformatted("Set description:");
        using (ImRaii.TextWrapPos(ImGui.GetCursorPosX() + Width * ImGuiHelpers.GlobalScale))
        using (ImRaii.PushColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled)))
            ImGui.TextUnformatted(comments);
        ImGui.Separator();
    }

    private void Star(string key, float size)
    {
        var starred = configuration.Favorites.Contains(key);
        using (ImRaii.PushFont(UiBuilder.IconFont))
        using (ImRaii.PushColor(ImGuiCol.Text, starred ? ImGui.GetColorU32(Gold) : ImGui.GetColorU32(ImGuiCol.TextDisabled)))
        {
            if (ImGui.Button($"{FontAwesomeIcon.Star.ToIconString()}##favorite", new Vector2(size, size)))
            {
                if (!configuration.Favorites.Remove(key))
                    configuration.Favorites.Add(key);
                configuration.Save();
            }
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(starred ? "Remove from favorites" : "Add to favorites");
    }

    private void DrawMateria(GearSet shown)
    {
        var needed = SheetParser.MateriaNeeded(shown);
        if (needed.Count == 0)
            return;

        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled("Materia needed:");
        foreach (var (id, count) in needed)
            Materia(id, $"{book.Materia(id)?.Short} x{count}", 26);
    }

    private void DrawStats(GearSet shown)
    {
        var key = (job, shown);
        if (totalled != key)
        {
            totalled = key;
            totals = Totals(shown);
            damage = sims.GetValueOrDefault(Sims.Key(job, shown), "");
        }

        if (totals.Count == 0 || shown.Items.Values.All(piece => piece.Custom is { Stats: null }))
            return;

        using var table = ImRaii.Table("##stats", totals.Count + 1,
            ImGuiTableFlags.Borders | ImGuiTableFlags.SizingStretchSame, TableSize());
        if (!table)
            return;

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        Middle("SIM", ImGui.GetColorU32(ImGuiCol.TextDisabled));
        Middle(damage.Length > 0 ? damage : " ", ImGui.GetColorU32(Gold));
        Middle(damage.Length > 0 ? Sims.Unit(damage) : " ", ImGui.GetColorU32(ImGuiCol.TextDisabled));
        foreach (var line in totals)
        {
            ImGui.TableNextColumn();
            Middle(line.Name, ImGui.GetColorU32(ImGuiCol.TextDisabled));
            Middle($"{line.Value}", ImGui.GetColorU32(Gold));
            Middle(line.Detail.Length > 0 ? line.Detail : " ", ImGui.GetColorU32(ImGuiCol.TextDisabled));
        }
    }

    private static void Middle(string text, uint color)
    {
        var free = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0, free / 2));
        using var pushed = ImRaii.PushColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
    }

    private IReadOnlyList<StatLine> Totals(GearSet shown)
    {
        var items = shown.Items.Values.Select(piece => new Melded(
            StatsOf(piece, shown.Sync),
            piece.Materia.Select(id => book.Materia(id)).OfType<MateriaInfo>()
                .Select(materia => (materia.Key, materia.Value)).ToList()));
        var food = shown.CustomFood == null ? book.Food(shown.Food) : [];
        return Core.Stats.Total(job, shown.Level, shown.Party, book.Body(job, shown.Race), items.ToList(), food);
    }

    private ItemStats StatsOf(Piece piece, int sync)
    {
        if (piece.Custom != null)
        {
            var custom = piece.Custom.Stats ?? new Dictionary<string, int>();
            var major = custom.Where(s => s.Key is "crit" or "determination" or "dhit" or "skillspeed" or "spellspeed" or "tenacity" or "piety")
                .Select(s => s.Value).DefaultIfEmpty(0).Max();
            var limits = new[] { "crit", "determination", "dhit", "skillspeed", "spellspeed", "tenacity", "piety" }
                .ToDictionary(stat => stat, _ => major);
            return new ItemStats(custom, limits);
        }

        var item = book.Gear(piece.Id, sync);
        if (piece.RelicStats == null)
            return item;

        var values = item.Values.ToDictionary(pair => pair.Key, pair => pair.Value);
        foreach (var (stat, value) in piece.RelicStats)
            values[stat] = values.GetValueOrDefault(stat) + value;
        return item with { Values = values };
    }

    private static Vector2 TableSize() => new(Width * ImGuiHelpers.GlobalScale, 0);

    private void DrawWeapon(GearSet shown)
    {
        ImGui.Dummy(new Vector2(0, 10 * ImGuiHelpers.GlobalScale));
        if (!shown.Items.ContainsKey(Slot.OffHand))
        {
            Centered(shown, Slot.Weapon, Width * ImGuiHelpers.GlobalScale);
            return;
        }

        using var table = ImRaii.Table("##weapon", 2,
            ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX, TableSize());
        if (!table)
            return;

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        Centered(shown, Slot.Weapon, ImGui.GetContentRegionAvail().X);
        ImGui.TableNextColumn();
        Centered(shown, Slot.OffHand, ImGui.GetContentRegionAvail().X);
    }

    private void Centered(GearSet shown, Slot slot, float area)
    {
        if (!shown.Items.TryGetValue(slot, out var piece))
            return;

        using var id = ImRaii.PushId((int)slot);
        var item = Info(piece.Id, piece.Custom);
        var free = area - CardWidth(item, piece);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0, free / 2));
        Card(item, piece.Materia, piece.Relic, marks?.GetValueOrDefault(slot));
    }

    private float CardWidth(ItemInfo item, Piece piece)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var title = ImGui.CalcTextSize(item.Name).X;
        if (item.Level > 1)
            title += style.ItemSpacing.X + ImGui.CalcTextSize($"i{item.Level}").X;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            title += style.ItemSpacing.X + ImGui.CalcTextSize(FontAwesomeIcon.InfoCircle.ToIconString()).X;

        var row = -style.ItemSpacing.X;
        foreach (var meld in piece.Materia)
        {
            if (book.Materia(meld) is { } materia)
                row += style.ItemSpacing.X + 20 * scale + style.ItemInnerSpacing.X +
                       ImGui.CalcTextSize($"{materia.Short} +{materia.Value}").X;
        }

        if (piece.Relic.Length > 0)
            title = MathF.Max(title, ImGui.CalcTextSize(RelicLine(piece.Relic)).X);

        return 40 * scale + style.ItemSpacing.X + MathF.Max(title, row);
    }

    private void DrawGear(GearSet shown)
    {
        DrawWeapon(shown);
        ImGui.Separator();
        DrawSlots(shown);
        DrawExtras(shown);
    }

    private void DrawSlots(GearSet shown)
    {
        using var table = ImRaii.Table("##slots", 2,
            ImGuiTableFlags.BordersInner | ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX, TableSize());
        if (!table)
            return;

        for (var i = 0; i < Left.Length; i++)
        {
            ImGui.TableNextRow();
            Cell(shown, Left[i]);
            Cell(shown, Right[i]);
        }
    }

    private void DrawExtras(GearSet shown)
    {
        var food = shown.Food != 0 || shown.CustomFood != null;
        var potion = book.Potion(Catalog.MainStat(job));
        if (!food && potion == 0)
            return;

        ImGui.Dummy(new Vector2(0, 8 * ImGuiHelpers.GlobalScale));
        ImGui.Separator();

        using var table = ImRaii.Table("##extras", 2,
            ImGuiTableFlags.BordersInner | ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX, TableSize());
        if (!table)
            return;

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        if (food)
        {
            using var id = ImRaii.PushId("food");
            Card(Info(shown.Food, shown.CustomFood), []);
        }

        ImGui.TableNextColumn();
        if (potion != 0)
        {
            using var id = ImRaii.PushId("potion");
            Card(book.Item(potion), []);
        }
    }

    private void Cell(GearSet shown, Slot slot)
    {
        ImGui.TableNextColumn();
        if (!shown.Items.TryGetValue(slot, out var piece))
            return;

        using var id = ImRaii.PushId((int)slot);
        Card(Info(piece.Id, piece.Custom), piece.Materia, piece.Relic, marks?.GetValueOrDefault(slot));
    }

    private ItemInfo Info(uint id, Custom? custom) => custom == null
        ? book.Item(id)
        : new ItemInfo(custom.Name, 0, custom.Level, []);

    private static string RelicLine(string stats) => $"Relic stats:   {stats}";

    private void Card(ItemInfo item, IReadOnlyList<uint> melds, string relic = "", Mark? mark = null)
    {
        Icon(item.Icon, 40);
        if (mark != null)
            Outline(mark.Item switch { Have.Equipped => Green, Have.Stored => Yellow, _ => Red });
        ImGui.SameLine();

        using var group = ImRaii.Group();
        ImGui.TextColored(Gold, item.Name);
        if (item.Level > 1)
        {
            var level = $"i{item.Level}";
            Beside(ImGui.CalcTextSize(level).X);
            ImGui.TextDisabled(level);
        }

        Source(item);

        if (item.Bonus.Length > 0)
            ImGui.TextUnformatted(item.Bonus);

        if (relic.Length > 0)
        {
            ImGui.TextUnformatted(RelicLine(relic));
            if (mark?.Relic is { } right)
                Outline(right ? Green : Red);
        }

        var first = true;
        for (var i = 0; i < melds.Count; i++)
        {
            if (book.Materia(melds[i]) is not { } materia)
                continue;

            Materia(melds[i], $"{materia.Short} +{materia.Value}", 20, !first,
                mark == null ? null : mark.Materia[i] ? Green : Red);
            first = false;
        }
    }

    private void Source(ItemInfo item)
    {
        if (item.Obtain.Count == 0)
            return;

        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var mark = FontAwesomeIcon.InfoCircle.ToIconString();
            Beside(ImGui.CalcTextSize(mark).X);
            ImGui.TextDisabled(mark);
        }

        if (ImGui.IsItemHovered())
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        if (ImGui.IsItemClicked())
            ImGui.OpenPopup("##source");

        using var popup = ImRaii.Popup("##source");
        if (!popup)
            return;

        ImGui.TextColored(Gold, "How to get??");
        DrawSteps(item.Obtain);
    }

    private void DrawSteps(IReadOnlyList<Step> steps)
    {
        var needed = steps.Count(Required);
        if (needed > 1)
            ImGui.TextDisabled(needed == 2 ? "You need both:" : "You need all of these:");

        var drawn = 0;
        foreach (var step in steps)
        {
            if (Required(step) && drawn++ > 0)
                Divider("+");
            if (needed > 1 && step.Kind == StepKind.Where)
                FaintLine();
            DrawStep(step);
        }
    }

    private static bool Required(Step step) => step.Kind is StepKind.Tomestone or StepKind.Book or StepKind.Item;

    private void DrawStep(Step step)
    {
        const float Size = 24;
        var scale = ImGuiHelpers.GlobalScale;
        if (step.Kind == StepKind.Or)
        {
            Divider(step.Text);
            return;
        }

        switch (step.Kind)
        {
            case StepKind.Crafted:
            case StepKind.SavageDrop:
                Icon(step.Icon, Size);
                ImGui.SameLine();
                break;
            case StepKind.Drop:
                Symbol(FontAwesomeIcon.Dungeon);
                break;
            case StepKind.Where:
                Symbol(FontAwesomeIcon.MapMarkerAlt);
                break;
            case StepKind.Gone:
                Symbol(FontAwesomeIcon.Ban);
                break;
            case StepKind.Relic:
                Symbol(FontAwesomeIcon.Scroll);
                break;
            default:
                Icon(book.Icon(step.Item), Size);
                ImGui.SameLine();
                break;
        }

        if (step.Kind is not (StepKind.Drop or StepKind.Where or StepKind.Relic or StepKind.Gone))
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (Size * scale - ImGui.GetTextLineHeight()) / 2);
        ImGui.TextUnformatted(step.Text);

        if (step.From.Count == 0)
            return;

        using var indent = ImRaii.PushIndent(Size * scale);
        DrawSteps(step.From);
    }

    private static void FaintLine()
    {
        var space = new Vector2(0, 3 * ImGuiHelpers.GlobalScale);
        using var color = ImRaii.PushColor(ImGuiCol.Separator, new Vector4(1f, 1f, 1f, 0.15f));
        ImGui.Dummy(space);
        ImGui.Separator();
        ImGui.Dummy(space);
    }

    private static void Divider(string text)
    {
        var middle = (ImGui.GetWindowWidth() - ImGui.CalcTextSize(text).X) / 2;
        ImGui.SetCursorPosX(MathF.Max(ImGui.GetCursorPosX(), middle));
        ImGui.TextColored(Gold, text);
    }

    private static void Symbol(FontAwesomeIcon icon)
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
            ImGui.TextDisabled(icon.ToIconString());
        ImGui.SameLine();
    }

    private static void Beside(float width)
    {
        ImGui.SameLine();
        if (ImGui.GetContentRegionAvail().X < width)
            ImGui.NewLine();
    }

    private void Materia(uint id, string text, float size, bool sameLine = true, Vector4? outline = null)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        if (sameLine)
        {
            var width = size * scale + style.ItemInnerSpacing.X + ImGui.CalcTextSize(text).X;
            ImGui.SameLine();
            if (ImGui.GetContentRegionAvail().X < width)
                ImGui.NewLine();
        }

        var item = book.Item(id);
        using (ImRaii.Group())
        {
            Icon(item.Icon, size);
            if (outline is { } color)
                Outline(color);
            ImGui.SameLine(0, style.ItemInnerSpacing.X);
            ImGui.TextUnformatted(text);
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(item.Name);
    }

    private void Icon(uint id, float size)
    {
        var area = new Vector2(size * ImGuiHelpers.GlobalScale);
        if (id != 0 && textures.TryGetFromGameIcon(new GameIconLookup(id), out var icon))
            ImGui.Image(icon.GetWrapOrEmpty().Handle, area);
        else
            ImGui.Dummy(area);
    }

    private string Label(GearSet gear)
    {
        var level = SheetParser.ItemLevel(gear, piece => Info(piece.Id, piece.Custom).Level);
        var name = UsesRelic(gear) ? SheetParser.Relic(gear.Name) : gear.Name;
        return level > 0 ? $"{name}  (i{level})" : name;
    }

    private bool UsesRelic(GearSet gear) =>
        gear.Items.TryGetValue(Slot.Weapon, out var weapon) &&
        (weapon.RelicStats is { Count: > 0 } || Info(weapon.Id, weapon.Custom).Obtain.Any(step => step.Kind == StepKind.Relic));

    private string Heading(IReadOnlyList<GearSet> sets, int index)
    {
        var under = sets.Skip(index + 1).TakeWhile(gear => !gear.Separator).ToList();
        return under.Count > 0 && under.All(UsesRelic) ? SheetParser.Relic(sets[index].Name) : sets[index].Name;
    }

    private void Waiting(bool failed)
    {
        if (!failed)
        {
            ImGui.TextDisabled("Loading...");
            return;
        }

        ImGui.TextUnformatted("Could not reach XivGear.");
        if (ImGui.Button("Retry"))
            library.Forget();
    }
}
