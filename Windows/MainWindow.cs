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
    private static readonly Vector4 OkColor = new(0.40f, 0.91f, 0.81f, 1f);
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
        activeTab = Config.Plans.Count > 0 ? 1 : 0;

        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(800, 540),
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
        if (observedPlanId != Config.ActivePlanId)
            ClearTimelineTransientState();
        PollAsync();

        using var theme = new WindowTheme();
        if (ImGui.BeginChild("##workspace", Vector2.Zero, false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            DrawNavigation();
            ImGui.Separator();
            var content = new Vector2(0, -ImGui.GetFrameHeightWithSpacing());
            if (ImGui.BeginChild($"##page-{activeTab}", content))
            {
                switch (activeTab)
                {
                    case 0: DrawImportTab(); break;
                    case 1: DrawTimelineTab(); break;
                    default: DrawSettingsTab(); break;
                }
            }
            ImGui.EndChild();
            DrawMessages();
        }
        ImGui.EndChild();
    }

    private void DrawNavigation()
    {
        Segment("时间轴", 1, ref activeTab, 100);
        ImGui.SameLine();
        Segment("导入 FFLogs", 0, ref activeTab, 124);
        ImGui.SameLine();
        Segment("设置", 2, ref activeTab, 78);
        ImGui.SameLine();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + Math.Max(0, ImGui.GetContentRegionAvail().X - Scaled(260)));
        ImGui.TextColored(Playback.IsPlaying ? OkColor : MutedColor, Playback.StatusText);
        ImGui.SameLine();
        ImGui.TextColored(MutedColor, Playback.IsInCombat ? "战斗中" : "脱战");
        ImGui.SameLine();
        bool ready = plugin.Highlighter.IsHookActive && Config.HighlightEnabled;
        ImGui.TextColored(ready ? OkColor : WarningColor,
            !Config.HighlightEnabled ? "高亮已关闭" : ready ? "高亮已启用" : "高亮未就绪");

        if (!Playback.IsPreviewActive && !Playback.IsManual && !Playback.IsActivePlanCompatible)
            WrappedColored("副本或职业不匹配，自动高亮暂停。请检查方案设置中的职业与副本绑定。", WarningColor);

    }

    private void DrawFooter()
    {
        var highlighted = Playback.GetHighlightedActionsSnapshot();
        if (highlighted.Length > 0)
        {
            var names = new List<string>(highlighted.Length);
            foreach (var id in highlighted)
                names.Add(MitigationLibrary.FindById(id)?.Name ?? $"#{id}");
            FooterLine("当前高亮    " + string.Join("  /  ", names), OkColor);
        }
        else
        {
            var plan = Config.GetActivePlan();
            FooterLine(plan is null ? "药丸减伤    /    支持骑士、战士、暗黑骑士、绝枪战士"
                : $"当前方案    {plan.Name}    /    {plan.JobName}    ·    提前 {Config.LeadSeconds:0.#} 秒高亮    ·    保留 {Config.LingerSeconds:0.#} 秒", MutedColor);
        }
    }

    private static void FooterLine(string text, Vector4 color)
    {
        var line = text.Replace('\n', ' ').Replace('\r', ' ');
        var max = ImGui.GetContentRegionAvail().X;
        if (ImGui.CalcTextSize(line).X > max)
        {
            var low = 0;
            var high = line.Length;
            while (low + 1 < high)
            {
                var mid = (low + high) / 2;
                if (ImGui.CalcTextSize(line[..mid]).X + Scaled(28) < max)
                    low = mid;
                else
                    high = mid;
            }
            if (low > 0 && char.IsHighSurrogate(line[low - 1]))
                low--;
            line = line[..low] + "…";
        }
        ImGui.TextColored(color, line);
        if (ImGui.IsItemHovered())
        {
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(Scaled(520));
            ImGui.TextUnformatted(text);
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }
    }

    private long statusUntil;

    private void DrawMessages()
    {
        bool error = errorMessage.Length > 0;
        if (!error && (statusMessage.Length == 0 || (!IsBusy && Environment.TickCount64 > statusUntil)))
        {
            DrawFooter();
            return;
        }
        if (ImGui.SmallButton("关闭##notice"))
            errorMessage = statusMessage = string.Empty;
        ImGui.SameLine();
        FooterLine(error ? errorMessage : statusMessage, error ? ErrorColor : OkColor);
    }

    private bool IsBusy => reportTask is not null || playersTask is not null || importTask is not null || mechanicsTask is not null;

    private void SetError(string message)
    {
        errorMessage = message;
        statusMessage = string.Empty;
    }

    private void SetStatus(string message)
    {
        statusUntil = Environment.TickCount64 + 6000;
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
