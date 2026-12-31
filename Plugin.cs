using System;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using MitTimelineCN.Windows;
using LuminaAction = Lumina.Excel.Sheets.Action;

namespace MitTimelineCN;

public sealed class Plugin : IDalamudPlugin
{
    public const string CommandName = "/mits";

    [PluginService]
    public static IDalamudPluginInterface PluginInterface { get; private set; } = null!;

    [PluginService]
    public static ITextureProvider TextureProvider { get; private set; } = null!;

    [PluginService]
    public static ICommandManager CommandManager { get; private set; } = null!;

    [PluginService]
    public static IClientState ClientState { get; private set; } = null!;

    [PluginService]
    public static ICondition Condition { get; private set; } = null!;

    [PluginService]
    public static IObjectTable ObjectTable { get; private set; } = null!;

    [PluginService]
    public static IPlayerState PlayerState { get; private set; } = null!;

    [PluginService]
    public static IDataManager DataManager { get; private set; } = null!;

    [PluginService]
    public static IDutyState DutyState { get; private set; } = null!;

    [PluginService]
    public static IChatGui ChatGui { get; private set; } = null!;

    [PluginService]
    public static IPluginLog Log { get; private set; } = null!;

    [PluginService]
    public static IFramework Framework { get; private set; } = null!;

    [PluginService]
    public static IGameInteropProvider GameInterop { get; private set; } = null!;

    public PluginConfiguration Configuration { get; }

    public FflogsClient FflogsClient { get; }

    public CombatTimer CombatTimer { get; }

    public PlanAutoSelector PlanAutoSelector { get; }

    public PlaybackService Playback { get; }

    public PhaseAnchorTracker AnchorTracker { get; }

    public AntsHighlighter Highlighter { get; }

    public WindowSystem WindowSystem { get; } = new("药丸减伤");

    public MainWindow MainWindow { get; }

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as PluginConfiguration ?? new PluginConfiguration();
        Configuration.Plans ??= new();
        var configurationMigrated = false;
        foreach (var plan in Configuration.Plans)
        {
            plan.Entries ??= new();
            plan.Mechanics ??= new();
            plan.PhaseAnchors ??= new();
            configurationMigrated |= MitigationTargetExtensions.NormalizeLegacyTargets(plan);
            foreach (var phase in plan.PhaseAnchors)
                configurationMigrated |= phase.NormalizeAfterUpgrade();
        }

        if (configurationMigrated)
            Configuration.Save();

        FflogsClient = new FflogsClient(Log);
        ConfigureFflogs();

        CombatTimer = new CombatTimer(Configuration, Condition, ClientState, DutyState, Log);
        PlanAutoSelector = new PlanAutoSelector(Configuration, Condition, ClientState, PlayerState, ChatGui, Log);
        Playback = new PlaybackService(Configuration, CombatTimer, Condition, ClientState, PlayerState, Log);
        AnchorTracker = new PhaseAnchorTracker(Configuration, Playback, GameInterop, ObjectTable, Log);
        Highlighter = new AntsHighlighter(GameInterop, Playback, Log);

        MainWindow = new MainWindow(this);
        WindowSystem.AddWindow(MainWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "药丸减伤：/mits 打开窗口；/mits start | stop | reset | preview | p | toggle | window",
        });

        PluginInterface.UiBuilder.Draw += WindowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleMainUi;
        Framework.Update += OnFrameworkUpdate;

        Log.Information("药丸减伤已加载。");
    }

    public void Dispose()
    {
        Framework.Update -= OnFrameworkUpdate;
        PluginInterface.UiBuilder.Draw -= WindowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleMainUi;

        AnchorTracker.Dispose();
        Highlighter.Dispose();
        Playback.Dispose();
        CombatTimer.Dispose();

        WindowSystem.RemoveAllWindows();
        MainWindow.Dispose();
        CommandManager.RemoveHandler(CommandName);

        Configuration.Save();
        Log.Information("药丸减伤已卸载。");
    }

    public void ConfigureFflogs()
    {
        FflogsClient.Configure(
            Configuration.FflogsBaseUrl,
            Configuration.FflogsClientId,
            Configuration.FflogsClientSecret);
    }

    public void ToggleMainUi() => MainWindow.Toggle();

    /// <summary>用游戏内 Action 表把 FFLogs 的技能 ID 尽量本地化成中文名，失败时返回 fallback。</summary>
    public static string ResolveActionName(uint actionId, string fallback)
    {
        if (actionId == 0)
            return fallback;

        try
        {
            var sheet = DataManager.GetExcelSheet<LuminaAction>();
            var row = sheet.GetRow(actionId);
            if (row.RowId != 0)
            {
                var name = row.Name.ToString();
                if (!string.IsNullOrWhiteSpace(name)
                    && !name.StartsWith("_rsv_", StringComparison.Ordinal))
                {
                    return name;
                }
            }
        }
        catch
        {
            // 读表失败时保留 FFLogs 返回的名字
        }

        return fallback;
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        PlanAutoSelector.Update();
        Playback.Update();
        AnchorTracker.Update();
    }

    private void OnCommand(string command, string args)
    {
        var argument = args.Trim().ToLowerInvariant();
        if (argument.Length == 0)
        {
            ToggleMainUi();
            return;
        }

        switch (argument)
        {
            case "start":
                Playback.StartManual();
                Print("手动计时开始。");
                break;
            case "stop":
                Playback.Stop();
                Print("已停止播放与计时。");
                break;
            case "reset":
                Playback.Reset();
                Print("计时已重置；下一次进入战斗时会自动重新开始。");
                break;
            case "preview":
                if (Playback.StartPreview())
                    Print("开始测试播放。");
                else
                    Print("没有可预览的时间轴，请先导入或创建方案并添加条目。");
                break;
            case "p":
            case "phase":
                AnchorTracker.TryAdvanceNextAnchor(out var anchorMessage);
                Print(anchorMessage);
                break;
            case "toggle":
                Configuration.HighlightEnabled = !Configuration.HighlightEnabled;
                Configuration.Save();
                Print($"高亮已{(Configuration.HighlightEnabled ? "开启" : "关闭")}。");
                break;
            case "window":
                ToggleMainUi();
                break;
            case "status":
            {
                var activePlan = Configuration.GetActivePlan();
                var planText = activePlan is null
                    ? "无当前方案"
                    : $"{activePlan.Name}（{activePlan.JobName}，{(activePlan.TerritoryTypeId != 0 ? activePlan.DutyName : "未绑定副本")}）";
                var mismatch = Playback.IsActivePlanCompatible ? string.Empty : "；当前方案与副本/职业不匹配";
                Print(
                    $"当前状态：{Playback.StatusText}；{(Playback.IsInCombat ? "战斗中" : "非战斗")}；当前方案：{planText}{mismatch}；{AnchorTracker.StatusText}。");
                break;
            }
            default:
                Print("用法：/mits [start|stop|reset|preview|p|toggle|window|status]");
                break;
        }
    }

    private static void Print(string message)
    {
        ChatGui.Print($"[药丸减伤] {message}");
    }
}
