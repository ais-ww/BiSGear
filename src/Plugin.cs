using System.IO;
using System.Threading.Tasks;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Data.Files;
using BiSGear.Core;
using BiSGear.Game;
using BiSGear.Windows;

namespace BiSGear;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/bis";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commands;
    private readonly IPlayerState player;
    private readonly IChatGui chat;
    private readonly WindowSystem windows = new("BiSGear");
    private readonly BisLibrary library;
    private readonly BisWindow window;

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commands,
        IPlayerState player,
        IDataManager data,
        ITextureProvider textures,
        IPluginLog log,
        IChatGui chat,
        IGameInventory inventory)
    {
        this.pluginInterface = pluginInterface;
        this.commands = commands;
        this.player = player;
        this.chat = chat;

        library = new BisLibrary(log);
        var book = new ItemBook(data.Excel, data.GetFile<LgbFile>, Origins.Parse(Embedded("item-sources.json")));
        window = new BisWindow(library, book, Task.Run(book.Prepare), textures, Configuration.Load(pluginInterface),
            Sims.Parse(Embedded("sims.json")), new Wardrobe(inventory, book), CurrentJob);
        windows.AddWindow(window);

        commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Show the best in slot for your job.\n/bis job shows another job.",
        });
        pluginInterface.UiBuilder.Draw += windows.Draw;
        pluginInterface.UiBuilder.OpenMainUi += OpenMain;
    }

    public void Dispose()
    {
        commands.RemoveHandler(Command);
        pluginInterface.UiBuilder.Draw -= windows.Draw;
        pluginInterface.UiBuilder.OpenMainUi -= OpenMain;
        windows.RemoveAllWindows();
        library.Dispose();
    }

    private static string Embedded(string name)
    {
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private void OnCommand(string command, string arguments)
    {
        var wanted = arguments.Trim();
        if (wanted.Length == 0)
        {
            OpenMain();
            return;
        }

        if (Catalog.JobFor(wanted) is { } job)
            window.Show(job);
        else
            chat.PrintError($"[BiS Gear] There is no job called {wanted}.");
    }

    private void OpenMain() => window.Show(CurrentJob());

    private string? CurrentJob() =>
        player.IsLoaded && player.ClassJob.ValueNullable is { } current
            ? Catalog.JobFor(current.Abbreviation.ExtractText())
            : null;
}
