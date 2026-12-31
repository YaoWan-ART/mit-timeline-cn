using System;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;

namespace MitTimelineCN.Windows;

public sealed partial class MainWindow
{
    /// <summary>方案设置格子里的一行：当前副本绑定 + 几个紧凑按钮。</summary>
    private void DrawDutyControls(MitigationPlan plan)
    {
        var inDuty = Plugin.Condition[ConditionFlag.BoundByDuty] || Plugin.Condition[ConditionFlag.BoundByDuty56];

        if (plan.TerritoryTypeId != 0)
        {
            ImGui.TextColored(OkColor, plan.DutyName);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("进入该副本并切到匹配职业时会自动切换到本方案。");

            ImGui.SameLine();
            if (ImGui.SmallButton($"更改##duty-change-{plan.Id}"))
                showDutyPicker = !showDutyPicker;

            ImGui.SameLine();
            if (ImGui.SmallButton($"解绑##duty-unbind-{plan.Id}"))
                UnbindDuty(plan);
        }
        else
        {
            ImGui.TextColored(WarningColor, "未绑定");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("开启自动切换时，未绑定副本的方案不会在副本中自动触发。");

            ImGui.SameLine();
            if (ImGui.SmallButton($"选择##duty-pick-{plan.Id}"))
                showDutyPicker = !showDutyPicker;

            if (inDuty)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton($"绑定当前##duty-bind-current-{plan.Id}"))
                    BindCurrentDuty(plan);
            }
        }
    }

    private void DrawDutyPicker(MitigationPlan plan)
    {
        ImGui.Separator();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##duty-search", "输入副本名或区域编号，如龙诗", ref dutySearch, 128);

        var search = dutySearch.Trim();
        var options = GameDutyData.GetDutyOptions();
        var matches = new List<DutyOption>();
        const int maxShown = 30;

        foreach (var option in options)
        {
            if (search.Length > 0
                && !option.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !option.TerritoryTypeId.ToString().Contains(search, StringComparison.Ordinal))
            {
                continue;
            }

            matches.Add(option);
            if (matches.Count >= maxShown)
                break;
        }

        ImGui.TextColored(
            MutedColor,
            matches.Count >= maxShown
                ? $"显示前 {maxShown} 个匹配（共 {options.Count} 个副本），请继续输入关键字缩小范围。"
                : $"匹配到 {matches.Count} 个副本（共 {options.Count} 个副本）。");

        if (ImGui.BeginChild("##duty-options", new System.Numerics.Vector2(0, Scaled(166)), true))
        {
            foreach (var option in matches)
            {
                var levelPart = option.Level > 0 ? $"Lv{option.Level} · " : string.Empty;
                var label = $"{option.Name}  ({levelPart}Territory {option.TerritoryTypeId})##duty-option-{plan.Id}-{option.TerritoryTypeId}";
                if (ImGui.Selectable(label, plan.TerritoryTypeId == option.TerritoryTypeId))
                {
                    BindPlanToDuty(plan, option);
                    break;
                }
            }
        }
        ImGui.EndChild();

        if (ImGui.Button($"关闭副本选择##close-duty-{plan.Id}"))
        {
            showDutyPicker = false;
            dutySearch = string.Empty;
        }

        ImGui.Separator();
    }

    private void BindCurrentDuty(MitigationPlan plan)
    {
        var inDuty = Plugin.Condition[ConditionFlag.BoundByDuty] || Plugin.Condition[ConditionFlag.BoundByDuty56];
        if (!inDuty)
        {
            SetError("当前不在副本内，无法绑定当前副本。");
            return;
        }

        var territoryTypeId = Plugin.ClientState.TerritoryType;
        if (territoryTypeId == 0)
        {
            SetError("无法读取当前副本 ID。");
            return;
        }

        BindPlanToDuty(
            plan,
            new DutyOption(
                territoryTypeId,
                GameDutyData.GetDutyName(territoryTypeId),
                GameDutyData.GetDutyLevel(territoryTypeId)));
    }

    private void BindPlanToDuty(MitigationPlan plan, DutyOption option)
    {
        plan.TerritoryTypeId = option.TerritoryTypeId;
        plan.DutyName = option.Name;
        autoRecommendation = null;
        Config.Save();
        showDutyPicker = false;
        dutySearch = string.Empty;
        SetStatus($"方案《{plan.Name}》已绑定副本：{option.Name}。");
    }

    private void UnbindDuty(MitigationPlan plan)
    {
        plan.TerritoryTypeId = 0;
        plan.DutyName = string.Empty;
        autoRecommendation = null;
        Config.Save();
        SetStatus($"方案《{plan.Name}》已解除副本绑定。");
    }
}
