using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Dalamud.Interface.Utility;

namespace MitTimelineCN.Windows;

public sealed partial class MainWindow : Window, IDisposable
{
    private static readonly Vector4 ErrorColor = new(1f, 0.42f, 0.42f, 1f);
    private static readonly Vector4 OkColor = new(0.55f, 0.9f, 0.55f, 1f);
    private static readonly Vector4 WarningColor = new(1f, 0.8f, 0.35f, 1f);
    private static readonly Vector4 MutedColor = new(0.65f, 0.68f, 0.72f, 1f);

    private readonly Plugin plugin;

    private int activeTab;
    private string statusMessage = string.Empty;
    private string errorMessage = string.Empty;

    private PluginConfiguration Config => plugin.Configuration;

    private PlaybackService Playback => plugin.Playback;

    public MainWindow(Plugin plugin)
        : base("药丸减伤###YaoWanMitMainWindow")
    {
        this.plugin = plugin;

        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(760, 520),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        Size = new Vector2(1000, 760);

        reportInput = plugin.Configuration.LastReportInput ?? string.Empty;
        editBaseUrl = plugin.Configuration.FflogsBaseUrl;
        editClientId = plugin.Configuration.FflogsClientId;
        editClientSecret = plugin.Configuration.FflogsClientSecret;
    }

    public void Dispose()
    {
    }

    public override void Draw()
    {
        PollAsync();

        DrawTopStatus();
        DrawMessages();

        ImGui.Separator();

        if (ImGui.RadioButton("导入 FFLogs", activeTab == 0))
            activeTab = 0;
        ImGui.SameLine();
        if (ImGui.RadioButton("时间轴", activeTab == 1))
            activeTab = 1;
        ImGui.SameLine();
        if (ImGui.RadioButton("设置", activeTab == 2))
            activeTab = 2;

        ImGui.Separator();

        switch (activeTab)
        {
            case 0:
                DrawImportTab();
                break;
            case 1:
                DrawTimelineTab();
                break;
            default:
                DrawSettingsTab();
                break;
        }
    }

    private void DrawTopStatus()
    {
        ImGui.Text(
            $"状态：{Playback.StatusText}    战斗：{(Playback.IsInCombat ? "是" : "否")}    " +
            $"高亮：{(Config.HighlightEnabled ? "开" : "关")}    原生 Hook：{(plugin.Highlighter.IsHookActive ? "已启用" : "未启用")}");

        var activePlan = Config.GetActivePlan();
        if (activePlan is not null)
        {
            var binding = activePlan.TerritoryTypeId != 0
                ? activePlan.DutyName
                : "未绑定副本";
            ImGui.TextColored(MutedColor, $"当前方案：{activePlan.Name}  [{activePlan.JobName} / {binding}]");

            if (!Playback.IsPreviewActive && !Playback.IsActivePlanCompatible)
            {
                ImGui.TextColored(
                    WarningColor,
                    "当前方案未绑定副本或与当前副本/职业不匹配：自动战斗中不会高亮。进入绑定的副本并切到对应职业时会自动切换方案。");
            }
        }

        var highlighted = Playback.GetHighlightedActionsSnapshot();
        if (highlighted.Length > 0)
        {
            var names = new List<string>(highlighted.Length);
            foreach (var actionId in highlighted)
            {
                var skill = MitigationLibrary.FindById(actionId);
                names.Add(skill?.Name ?? $"#{actionId}");
            }

            ImGui.TextColored(OkColor, "当前高亮：" + string.Join("、", names));
        }
        else
        {
            ImGui.TextColored(MutedColor, "当前高亮：无");
        }
    }

    private void DrawMessages()
    {
        if (!string.IsNullOrEmpty(errorMessage))
            WrappedColored(errorMessage, ErrorColor);

        if (!string.IsNullOrEmpty(statusMessage))
            WrappedColored(statusMessage, OkColor);
    }

    private bool IsBusy => reportTask is not null || playersTask is not null || importTask is not null || mechanicsTask is not null;

    private void SetError(string message)
    {
        errorMessage = message;
        statusMessage = string.Empty;
    }

    private void SetStatus(string message)
    {
        statusMessage = message;
        errorMessage = string.Empty;
    }

    private static void WrappedColored(string text, Vector4 color)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    private static string FormatCooldown(float seconds)
    {
        if (seconds <= 0)
            return "-";
        if (seconds < 60)
            return $"{seconds:0.#}s";

        var minutes = (int)(seconds / 60);
        var remain = seconds - minutes * 60;
        return remain > 0.05f ? $"{minutes}m{remain:0.#}s" : $"{minutes}m";
    }

    private static float Scaled(float value) => value * ImGuiHelpers.GlobalScale;
}
