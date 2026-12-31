using System;
using Dalamud.Bindings.ImGui;

namespace MitTimelineCN.Windows;

public sealed partial class MainWindow
{
    private string editBaseUrl = "https://cn.fflogs.com";
    private string editClientId = string.Empty;
    private string editClientSecret = string.Empty;

    private void DrawSettingsTab()
    {
        ImGui.TextColored(OkColor, "FFLogs API（国服）");
        WrappedColored(
            "在 cn.fflogs.com/api/clients/ 创建 API Client：Client ID 是页面生成的 ID（不是 Client Name），Client Secret 只显示一次；不要勾选 Public Client（仅 PKCE）。凭据只保存在本机，不会上传到 GitHub。",
            MutedColor);

        if (ImGui.BeginTable(
                "##api-settings",
                2,
                ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("##api-label", ImGuiTableColumnFlags.WidthFixed, Scaled(110));
            ImGui.TableSetupColumn("##api-value", ImGuiTableColumnFlags.WidthStretch);

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("API 域名");
            ImGui.TableNextColumn();
            ImGui.SetNextItemWidth(-1);
            ImGui.InputText("##api-base", ref editBaseUrl, 256);

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Client ID");
            ImGui.TableNextColumn();
            ImGui.SetNextItemWidth(-1);
            ImGui.InputText("##api-id", ref editClientId, 256);

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Client Secret");
            ImGui.TableNextColumn();
            ImGui.SetNextItemWidth(-1);
            ImGui.InputText("##api-secret", ref editClientSecret, 256, ImGuiInputTextFlags.Password);

            ImGui.EndTable();
        }

        if (Primary("保存 API 设置##save-api", !IsBusy))
        {
            SaveApiSettings();
            SetStatus("API 设置已保存。");
        }

        ImGui.SameLine();
        if (ImGui.Button("保存并前往导入") && !IsBusy)
        {
            SaveApiSettings();
            activeTab = 0;
            SetStatus("API 设置已保存。");
        }
        if (IsBusy)
        {
            ImGui.SameLine();
            ImGui.TextColored(WarningColor, "请等待当前请求完成后再保存凭据。");
        }

        ImGui.Separator();
        ImGui.TextColored(OkColor, "自动切换与高亮");

        var autoSwitchPlan = Config.AutoSwitchPlan;
        if (ImGui.Checkbox("按副本+职业自动切换##auto-switch", ref autoSwitchPlan))
        {
            Config.AutoSwitchPlan = autoSwitchPlan;
            Config.Save();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                "进入副本/切换职业时自动选择绑定了当前副本且职业匹配的方案。\n开启后，未绑定副本或职业不匹配的方案不会在副本中自动触发。");
        }

        ImGui.SameLine();
        var highlightEnabled = Config.HighlightEnabled;
        if (ImGui.Checkbox("启用高亮##highlight-enabled", ref highlightEnabled))
        {
            Config.HighlightEnabled = highlightEnabled;
            Config.Save();
        }

        ImGui.SameLine();
        var onlyInCombat = Config.HighlightOnlyInCombat;
        if (ImGui.Checkbox("仅战斗内高亮##only-in-combat", ref onlyInCombat))
        {
            Config.HighlightOnlyInCombat = onlyInCombat;
            Config.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("测试播放不受此限制。");

        if (ImGui.BeginTable(
                "##highlight-values",
                4,
                ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("##hl-label-1", ImGuiTableColumnFlags.WidthFixed, Scaled(130));
            ImGui.TableSetupColumn("##hl-value-1", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("##hl-label-2", ImGuiTableColumnFlags.WidthFixed, Scaled(130));
            ImGui.TableSetupColumn("##hl-value-2", ImGuiTableColumnFlags.WidthStretch);

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("高亮提前量（秒）");
            ImGui.TableNextColumn();
            DrawConfigFloat(
                "set-lead",
                Config.LeadSeconds,
                0f,
                60f,
                0.5f,
                v => Config.LeadSeconds = v);

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("到点后保留（秒）");
            ImGui.TableNextColumn();
            DrawConfigFloat(
                "set-linger",
                Config.LingerSeconds,
                0f,
                60f,
                0.5f,
                v => Config.LingerSeconds = v);

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("全局偏移（秒）");
            ImGui.TableNextColumn();
            DrawConfigFloat(
                "set-offset",
                Config.TimeOffsetSeconds,
                -30f,
                30f,
                0.1f,
                v => Config.TimeOffsetSeconds = v);

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("副本外脱战重置（秒）");
            ImGui.TableNextColumn();
            DrawConfigFloat(
                "set-reset-delay",
                Config.OutOfCombatResetSeconds,
                5f,
                600f,
                5f,
                v => Config.OutOfCombatResetSeconds = v);

            ImGui.EndTable();
        }

        if (ImGui.Button("恢复默认高亮设置##reset-highlight"))
        {
            Config.LeadSeconds = 5f;
            Config.LingerSeconds = 3f;
            Config.TimeOffsetSeconds = 0f;
            Config.OutOfCombatResetSeconds = 60f;
            Config.HighlightEnabled = true;
            Config.HighlightOnlyInCombat = true;
            Config.Save();
            SetStatus("已恢复默认高亮设置。");
        }

        ImGui.SameLine();
        ImGui.TextColored(MutedColor, "正偏移 = 时间轴整体提前");

        ImGui.Separator();
        ImGui.TextColored(
            MutedColor,
            $"原生高亮 Hook：{(plugin.Highlighter.IsHookActive ? "已启用" : "未启用（请查看 /xllog）")}    " +
            "提示：技能必须直接放在热键栏上才会显示原生蚂蚁线。");
    }

    private void DrawConfigFloat(
        string id,
        float value,
        float min,
        float max,
        float step,
        Action<float> apply)
    {
        var local = value;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputFloat($"##{id}", ref local, step, step * 10f, "%.1f"))
        {
            local = Math.Clamp(local, min, max);
            apply(local);
            Config.Save();
        }
    }

    private void SaveApiSettings()
    {
        var normalizedUrl = FflogsClient.NormalizeBaseUrl(editBaseUrl);
        var clientId = editClientId?.Trim() ?? string.Empty;
        var clientSecret = editClientSecret?.Trim() ?? string.Empty;

        Config.FflogsBaseUrl = normalizedUrl;
        Config.FflogsClientId = clientId;
        Config.FflogsClientSecret = clientSecret;

        editBaseUrl = normalizedUrl;
        editClientId = clientId;
        editClientSecret = clientSecret;

        plugin.ConfigureFflogs();

        Config.Save();
    }
}
