using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace MitTimelineCN.Windows;

public sealed partial class MainWindow
{
    private void DrawPhaseAnchorsView(MitigationPlan plan)
    {
        ImGui.TextColored(OkColor, "阶段锚点（按 P 校准时间轴）");
        WrappedColored(
            "自动锚点取该阶段内第一个玩家受伤的技能 ID；P2 起在该技能命中时自动把时间轴跳到它的参考时间。P1 从战斗开始计时，不使用锚点。可手动改选该阶段的其他伤害技能。",
            MutedColor);

        var syncEnabled = plan.PhaseAnchorSyncEnabled;
        if (ImGui.Checkbox("启用阶段锚点自动校准##phase-anchor-sync", ref syncEnabled))
        {
            plan.PhaseAnchorSyncEnabled = syncEnabled;
            Config.Save();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("关闭后不自动校准，仍可用 /mits p 手动对齐下一 P；锚点数据保留。");

        if (!string.IsNullOrEmpty(plan.ReportCode) && plan.FightId > 0)
        {
            if (ImGui.Button($"刷新阶段与机制##refresh-phase-anchors-{plan.Id}") && !IsBusy)
                StartMechanicsRefresh(plan);

            if (IsBusy && mechanicsTask is not null)
            {
                ImGui.SameLine();
                ImGui.TextColored(WarningColor, "正在刷新...");
            }
        }
        else
        {
            ImGui.TextColored(MutedColor, "这个方案不是从 FFLogs 导入的，没有阶段数据。");
        }

        ImGui.SameLine();
        if (ImGui.Button("手动对齐下一P##phase-anchor-next"))
        {
            if (plugin.AnchorTracker.TryAdvanceNextAnchor(out var resultMessage))
                SetStatus(resultMessage);
            else
                SetError(resultMessage);
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("等同于 /mits p；播放时如果自动锚点没触发，可手动跳到下一阶段锚点。");

        WrappedColored(
            $"{plugin.AnchorTracker.StatusText} · 伤害监听：{(plugin.AnchorTracker.IsHookActive ? "已启用" : "未启用（请查看 /xllog）")}",
            MutedColor);

        if (plan.PhaseAnchors.Count == 0)
        {
            WrappedColored(
                "还没有阶段数据。导入或刷新 FFLogs 方案时会自动读取阶段起点并选择每个 P 的第一条伤害作为锚点。",
                WarningColor);
            return;
        }

        if (ImGui.Button($"全部恢复自动锚点##anchor-reset-all-{plan.Id}"))
        {
            foreach (var phase in plan.PhaseAnchors)
                SetPhaseAnchorToAuto(phase);
            Config.Save();
            SetStatus("已把所有阶段锚点恢复为各阶段第一条伤害。");
        }

        var warnings = new List<string>();

        if (ImGui.BeginTable(
                $"##phase-anchors-{plan.Id}",
                6,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp,
                new Vector2(0, Scaled(300))))
        {
            ImGui.TableSetupColumn("阶段", ImGuiTableColumnFlags.WidthFixed, Scaled(70));
            ImGui.TableSetupColumn("阶段起点", ImGuiTableColumnFlags.WidthFixed, Scaled(75));
            ImGui.TableSetupColumn("锚点伤害", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("锚点时间", ImGuiTableColumnFlags.WidthFixed, Scaled(75));
            ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, Scaled(65));
            ImGui.TableSetupColumn("##pad", ImGuiTableColumnFlags.WidthFixed, Scaled(18));
            ImGui.TableHeadersRow();

            foreach (var phase in plan.PhaseAnchors)
            {
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(phase.Index == 0 ? "P1（基准）" : phase.Name);

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(PlaybackService.FormatTime(phase.StartTimeSeconds));

                ImGui.TableNextColumn();
                var preview = phase.AnchorAbilityId == 0
                    ? "未选择"
                    : $"{phase.AnchorAbilityName}  (ID {phase.AnchorAbilityId})";
                ImGui.SetNextItemWidth(-1);
                if (ImGui.BeginCombo($"##phase-anchor-combo-{plan.Id}-{phase.Index}", preview))
                {
                    if (phase.Candidates.Count == 0)
                        ImGui.TextColored(MutedColor, "本阶段没有伤害事件");

                    foreach (var candidate in phase.Candidates)
                    {
                        var label =
                            $"{PlaybackService.FormatTime(candidate.FirstTimeSeconds)}  {candidate.AbilityName}  (ID {candidate.AbilityId}, {candidate.HitCount} 次)##phase-anchor-option-{plan.Id}-{phase.Index}-{candidate.AbilityId}";
                        var selected = candidate.AbilityId == phase.AnchorAbilityId;
                        if (ImGui.Selectable(label, selected))
                        {
                            phase.AnchorAbilityId = candidate.AbilityId;
                            phase.AnchorAbilityName = candidate.AbilityName;
                            phase.AnchorTimeSeconds = candidate.FirstTimeSeconds;
                            Config.Save();
                            SetStatus(
                                $"{phase.Name} 锚点已改为 {candidate.AbilityName}（{PlaybackService.FormatTime(candidate.FirstTimeSeconds)}）。");
                            ImGui.CloseCurrentPopup();
                            break;
                        }
                    }

                    ImGui.EndCombo();
                }

                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("选择该阶段内第一个造成伤害的技能作为锚点；显示的时间是它在参考日志中首次出现的时间。");

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(PlaybackService.FormatTime(phase.AnchorTimeSeconds));

                ImGui.TableNextColumn();
                if (ImGui.SmallButton($"自动##phase-anchor-auto-{plan.Id}-{phase.Index}") && phase.Candidates.Count > 0)
                {
                    SetPhaseAnchorToAuto(phase);
                    Config.Save();
                    SetStatus($"{phase.Name} 锚点已恢复为 {phase.AnchorAbilityName}。");
                }

                if (phase.Index > 0 && phase.AnchorAbilityId == 0)
                    warnings.Add($"{phase.Name} 没有可用锚点，进入该阶段后不会自动校准。");

                if (phase.Index > 0 && phase.AnchorAbilityId != 0)
                {
                    var priorHits = 0;
                    foreach (var prior in plan.PhaseAnchors)
                    {
                        if (prior.Index >= phase.Index)
                            continue;

                        var priorCandidate = prior.Candidates.FirstOrDefault(c => c.AbilityId == phase.AnchorAbilityId);
                        if (priorCandidate is not null)
                            priorHits += priorCandidate.HitCount;
                    }

                    if (priorHits > 0)
                    {
                        warnings.Add(
                            $"{phase.Name} 的锚点 ID 在更早阶段出现过 {priorHits} 次，可能会提前触发；建议手动换成本阶段独有的伤害。");
                    }
                }
            }

            ImGui.EndTable();
        }

        foreach (var warning in warnings.Distinct().Take(5))
            WrappedColored(warning, WarningColor);
    }

    private static void SetPhaseAnchorToAuto(PhaseAnchor phase)
    {
        if (phase.Candidates.Count == 0)
            return;

        var first = phase.Candidates[0];
        phase.AnchorAbilityId = first.AbilityId;
        phase.AnchorAbilityName = first.AbilityName;
        phase.AnchorTimeSeconds = first.FirstTimeSeconds;
    }
}
