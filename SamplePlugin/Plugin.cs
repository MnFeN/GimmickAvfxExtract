using Dalamud.Game.Command;
using Dalamud.IoC;
using Dalamud.Plugin;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using SamplePlugin.Windows;

namespace SamplePlugin;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private const string CommandName = "/pmycommand";
    private const string ExportGimmickCommandName = "/exportgimmick";

    public Configuration Configuration { get; init; }

    public readonly WindowSystem WindowSystem = new("SamplePlugin");
    private ConfigWindow ConfigWindow { get; init; }
    private MainWindow MainWindow { get; init; }

    private static readonly Regex AvfxRegex = new Regex(@"(?<=\0)[a-zA-Z\d/_]+\.avfx", RegexOptions.Compiled);

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

        // You might normally want to embed resources and load them from the manifest stream
        var goatImagePath = Path.Combine(PluginInterface.AssemblyLocation.Directory?.FullName!, "goat.png");

        ConfigWindow = new ConfigWindow(this);
        MainWindow = new MainWindow(this, goatImagePath);

        WindowSystem.AddWindow(ConfigWindow);
        WindowSystem.AddWindow(MainWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "A useful message to display in /xlhelp"
        });

        CommandManager.AddHandler(ExportGimmickCommandName, new CommandInfo(OnGimmickExportCsv)
        {
            HelpMessage = "将 gimmick 时间轴 - avfx[] 映射导出为 csv，置于桌面"
        });

        // Tell the UI system that we want our windows to be drawn through the window system
        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;

        // This adds a button to the plugin installer entry of this plugin which allows
        // toggling the display status of the configuration ui
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;

        // Adds another button doing the same but for the main ui of the plugin
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;

        // Add a simple message to the log with level set to information
        // Use /xllog to open the log window in-game
        // Example Output: 00:57:54.959 | INF | [SamplePlugin] ===A cool log message from Sample Plugin===
        Log.Information($"===A cool log message from {PluginInterface.Manifest.Name}===");
    }

    public void Dispose()
    {
        // Unregister all actions to not leak anything during disposal of plugin
        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;

        WindowSystem.RemoveAllWindows();

        ConfigWindow.Dispose();
        MainWindow.Dispose();

        CommandManager.RemoveHandler(CommandName);
        CommandManager.RemoveHandler(ExportGimmickCommandName);
    }

    private void OnCommand(string command, string args)
    {
        // In response to the slash command, toggle the display status of our main ui
        MainWindow.Toggle();
    }

    private void OnGimmickExportCsv(string command, string args)
    {
        System.Threading.Tasks.Task.Run(ExportGimmickAvfxCsvToDesktop);
    }

    private void ExportGimmickAvfxCsvToDesktop()
    {
        var sheet = DataManager.GetExcelSheet<ActionTimeline>();
        if (sheet == null)
        {
            Log.Error("ActionTimeline sheet is null.");
            return;
        }

        // timelineKey -> avfx paths
        var dict = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in sheet)
        {
            var key = row.Key.ToString();
            if (key.IndexOf("gimmick", StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            var tmbPath = $"chara/action/{key}.tmb";
            if (!DataManager.FileExists(tmbPath))
                continue;

            try
            {
                var file = DataManager.GetFile(tmbPath);
                if (file == null)
                    continue;

                var text = Encoding.Latin1.GetString(file.Data);

                var set = new HashSet<string>(
                    AvfxRegex.Matches(text).Select(m => m.Value),
                    StringComparer.OrdinalIgnoreCase);

                dict[key] = set.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (Exception ex)
            {
                Log.Warning($"Failed to process timeline {key}: {ex.Message}");
            }
        }

        if (dict.Count == 0)
        {
            Log.Warning("No gimmick timelines collected.");
            return;
        }

        // 统一列数：最大 avfx 数
        var maxCols = dict.Values.Max(x => x.Count);

        var sb = new StringBuilder(1024 * 256);

        // header
        sb.Append("timeline");
        for (var i = 1; i <= maxCols; i++)
            sb.Append(",avfx").Append(i);
        sb.AppendLine();

        foreach (var kvp in dict.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append(kvp.Key);

            var avfxs = kvp.Value;
            for (var i = 0; i < maxCols; i++)
            {
                sb.Append(',');
                if (i < avfxs.Count)
                    sb.Append(avfxs[i]);
            }

            sb.AppendLine();
        }

        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var outPath = Path.Combine(desktop, "gimmick_avfx.csv");
        File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);

        Log.Information($"CSV exported: {outPath} (timelines={dict.Count}, maxAvfxPerTimeline={maxCols})");
    }

    public void ToggleConfigUi() => ConfigWindow.Toggle();
    public void ToggleMainUi() => MainWindow.Toggle();
}
