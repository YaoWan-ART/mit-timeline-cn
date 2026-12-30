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
            "每个阶段只能启用一种校准方式：首次伤害/伤害、读条、技能ID、Boss可选中，全部合并在同一个下拉栏里选择。P1 从战斗开始计时，不使用锚点；P2 起选中方式命中时会把时间轴跳到对应参考时间。",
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
            $"{plugin.AnchorTracker.StatusText} · 阶段监听：{(plugin.AnchorTracker.IsHookActive ? "已启用" : "未启用（请查看 /xllog）")}",
            MutedColor);

        if (plan.PhaseAnchors.Count == 0)
        {
            WrappedColored(
                "还没有阶段数据。导入或刷新 FFLogs 方案时会自动读取阶段起点，并生成伤害/读条/技能ID/Boss可选中候选。",
                WarningColor);
            return;
        }

        if (ImGui.Button($"全部恢复自动首次伤害##anchor-reset-all-{plan.Id}"))
        {
            foreach (var phase in plan.PhaseAnchors)
                SetPhaseAnchorToAuto(phase);
            Config.Save();
            SetStatus("已把所有阶段的锚点恢复为各阶段第一条伤害。");
        }

        var warnings = new List<string>();

        if (ImGui.BeginTable(
                $"##phase-anchors-{plan.Id}",
                6,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp,
                new Vector2(0, Scaled(330))))
        {
            ImGui.TableSetupColumn("阶段", ImGuiTableColumnFlags.WidthFixed, Scaled(70));
            ImGui.TableSetupColumn("阶段起点", ImGuiTableColumnFlags.WidthFixed, Scaled(75));
            ImGui.TableSetupColumn("校准锚点（同时只启用一种）", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("参考时间", ImGuiTableColumnFlags.WidthFixed, Scaled(75));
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
                ImGui.SetNextItemWidth(-1);
                if (ImGui.BeginCombo(
                        $"##phase-anchor-combo-{plan.Id}-{phase.Index}",
                        GetAnchorPreview(phase)))
                {
                    DrawAnchorOptions(plan, phase);
                    ImGui.EndCombo();
                }

                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(
                        "同一阶段只能启用一种校准方式。切换方式后，原来的首次伤害/读条/技能ID/Boss可选中不会同时生效。\n" +
                        "读条模式监视 Boss 读条条；技能ID/伤害模式监听技能结算；Boss可选中模式监视所选目标从不 true 变为 true，参考时间取该目标在该阶段最早事件时间。");

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(PlaybackService.FormatTime(GetAnchorReferenceTime(phase)));

                ImGui.TableNextColumn();
                if (ImGui.SmallButton($"自动##phase-anchor-auto-{plan.Id}-{phase.Index}") && phase.Candidates.Count > 0)
                {
                    SetPhaseAnchorToAuto(phase);
                    Config.Save();
                    SetStatus($"{phase.Name} 已恢复为首次伤害锚点 {phase.AnchorAbilityName}。");
                }

                CollectPhaseAnchorWarnings(plan, phase, warnings);
            }

            ImGui.EndTable();
        }

        foreach (var warning in warnings.Distinct().Take(5))
            WrappedColored(warning, WarningColor);
    }

    private void DrawAnchorOptions(MitigationPlan plan, PhaseAnchor phase)
    {
        ImGui.TextColored(MutedColor, "伤害命中（首次伤害）");
        if (phase.Candidates.Count == 0)
        {
            ImGui.TextColored(MutedColor, "  本阶段无伤害候选");
        }
        else
        {
            foreach (var candidate in phase.Candidates)
            {
                var label =
                    $"{PlaybackService.FormatTime(candidate.FirstTimeSeconds)}  {candidate.AbilityName}  (ID {candidate.AbilityId}, {candidate.HitCount} 次)##phase-anchor-damage-{plan.Id}-{phase.Index}-{candidate.AbilityId}";
                if (ImGui.Selectable(label, phase.Mode == PhaseAnchorMode.Damage && phase.AnchorAbilityId == candidate.AbilityId))
                {
                    phase.Mode = PhaseAnchorMode.Damage;
                    phase.AnchorAbilityId = candidate.AbilityId;
                    phase.AnchorAbilityName = candidate.AbilityName;
                    phase.AnchorTimeSeconds = candidate.FirstTimeSeconds;
                    SaveAnchorSelection(phase, "首次伤害", candidate.AbilityName, candidate.FirstTimeSeconds);
                    return;
                }
            }
        }

        ImGui.Separator();
        ImGui.TextColored(MutedColor, "读条");
        if (phase.CastCandidates.Count == 0)
        {
            ImGui.TextColored(MutedColor, "  本阶段无读条候选");
        }
        else
        {
            foreach (var candidate in phase.CastCandidates)
            {
                var label =
                    $"{PlaybackService.FormatTime(candidate.FirstTimeSeconds)}  {candidate.AbilityName}  (ID {candidate.AbilityId}, {candidate.HitCount} 条读条)##phase-anchor-cast-{plan.Id}-{phase.Index}-{candidate.AbilityId}";
                if (ImGui.Selectable(label, phase.Mode == PhaseAnchorMode.Cast && phase.CastTriggerAbilityId == candidate.AbilityId))
                {
                    phase.Mode = PhaseAnchorMode.Cast;
                    phase.CastTriggerAbilityId = candidate.AbilityId;
                    phase.CastTriggerAbilityName = candidate.AbilityName;
                    phase.CastTriggerStartTimeSeconds = candidate.FirstTimeSeconds;
                    SaveAnchorSelection(phase, "读条", candidate.AbilityName, candidate.FirstTimeSeconds);
                    return;
                }
            }
        }

        ImGui.Separator();
        ImGui.TextColored(MutedColor, "技能ID");
        if (phase.SkillIdCandidates.Count == 0)
        {
            ImGui.TextColored(MutedColor, "  本阶段无技能ID候选");
        }
        else
        {
            foreach (var candidate in phase.SkillIdCandidates)
            {
                var label =
                    $"{PlaybackService.FormatTime(candidate.FirstTimeSeconds)}  {candidate.AbilityName}  (ID {candidate.AbilityId}, {candidate.HitCount} 次施放)##phase-anchor-skillid-{plan.Id}-{phase.Index}-{candidate.AbilityId}";
                if (ImGui.Selectable(label, phase.Mode == PhaseAnchorMode.SkillId && phase.SkillIdTriggerAbilityId == candidate.AbilityId))
                {
                    phase.Mode = PhaseAnchorMode.SkillId;
                    phase.SkillIdTriggerAbilityId = candidate.AbilityId;
                    phase.SkillIdTriggerAbilityName = candidate.AbilityName;
                    phase.SkillIdTriggerTimeSeconds = candidate.FirstTimeSeconds;
                    SaveAnchorSelection(phase, "技能ID", candidate.AbilityName, candidate.FirstTimeSeconds);
                    return;
                }
            }
        }

        ImGui.Separator();
        ImGui.TextColored(MutedColor, "Boss可选中");
        if (phase.TargetableCandidates.Count == 0)
        {
            ImGui.TextColored(MutedColor, "  本阶段无可用目标（FFLogs 未返回 NPC 名称，或该阶段没有敌方事件）");
        }
        else
        {
            for (var i = 0; i < phase.TargetableCandidates.Count; i++)
            {
                var candidate = phase.TargetableCandidates[i];
                var label =
                    $"{PlaybackService.FormatTime(candidate.ReferenceTimeSeconds)}  {candidate.TargetName}  (actor {candidate.SourceActorId}, {candidate.HitCount} 个事件)##phase-anchor-targetable-{plan.Id}-{phase.Index}-{i}";
                var selected = phase.Mode == PhaseAnchorMode.BossTargetable
                    && string.Equals(phase.TargetableTargetName, candidate.TargetName, StringComparison.Ordinal);
                if (ImGui.Selectable(label, selected))
                {
                    phase.Mode = PhaseAnchorMode.BossTargetable;
                    phase.TargetableTargetName = candidate.TargetName;
                    phase.TargetableReferenceTimeSeconds = candidate.ReferenceTimeSeconds;
                    SaveAnchorSelection(phase, "Boss可选中", candidate.TargetName, candidate.ReferenceTimeSeconds);
                    return;
                }
            }
        }
    }

    private void SaveAnchorSelection(
        PhaseAnchor phase,
        string modeLabel,
        string selectionName,
        double referenceTimeSeconds)
    {
        Config.Save();
        SetStatus(
            $"{phase.Name} 已切换为{modeLabel}锚点：{selectionName}（{PlaybackService.FormatTime(referenceTimeSeconds)}）。");
        ImGui.CloseCurrentPopup();
    }

    private static void CollectPhaseAnchorWarnings(
        MitigationPlan plan,
        PhaseAnchor phase,
        List<string> warnings)
    {
        if (phase.Index <= 0)
            return;

        if (!phase.HasAnyTrigger)
        {
            warnings.Add($"{phase.Name} 当前校准方式没有可用锚点，进入该阶段后不会自动校准。");
            return;
        }

        if (phase.Mode == PhaseAnchorMode.BossTargetable)
        {
            var priorTargetHits = plan.PhaseAnchors
                .Where(prior => prior.Index < phase.Index)
                .SelectMany(prior => prior.TargetableCandidates)
                .Where(candidate => string.Equals(candidate.TargetName, phase.TargetableTargetName, StringComparison.Ordinal))
                .Sum(candidate => candidate.HitCount);
            if (priorTargetHits > 0)
            {
                warnings.Add(
                    $"{phase.Name} 的 Boss可选中目标“{phase.TargetableTargetName}”也在更早阶段出现过，可能会提前触发；建议换成本阶段独有的目标。");
            }

            return;
        }

        var abilityId = phase.Mode switch
        {
            PhaseAnchorMode.Cast => phase.CastTriggerAbilityId,
            PhaseAnchorMode.SkillId => phase.SkillIdTriggerAbilityId,
            _ => phase.AnchorAbilityId,
        };
        if (abilityId == 0)
            return;

        var priorHits = 0;
        foreach (var prior in plan.PhaseAnchors)
        {
            if (prior.Index >= phase.Index)
                continue;

            var priorCandidate = phase.Mode switch
            {
                PhaseAnchorMode.Cast => prior.CastCandidates.FirstOrDefault(c => c.AbilityId == abilityId),
                PhaseAnchorMode.SkillId => prior.SkillIdCandidates.FirstOrDefault(c => c.AbilityId == abilityId),
                _ => prior.Candidates.FirstOrDefault(c => c.AbilityId == abilityId),
            };
            if (priorCandidate is not null)
                priorHits += priorCandidate.HitCount;
        }

        if (priorHits > 0)
        {
            warnings.Add(
                $"{phase.Name} 当前校准方式的技能 ID 在更早阶段出现过 {priorHits} 次，可能会提前触发；建议换成本阶段独有的锚点。");
        }
    }

    private static string GetAnchorPreview(PhaseAnchor phase)
    {
        if (phase.Mode == PhaseAnchorMode.Cast)
        {
            return phase.CastTriggerAbilityId == 0
                ? "读条 · 未选择"
                : $"读条 · {phase.CastTriggerAbilityName} @ {PlaybackService.FormatTime(phase.CastTriggerStartTimeSeconds)}";
        }

        if (phase.Mode == PhaseAnchorMode.SkillId)
        {
            return phase.SkillIdTriggerAbilityId == 0
                ? "技能ID · 未选择"
                : $"技能ID · {phase.SkillIdTriggerAbilityName} @ {PlaybackService.FormatTime(phase.SkillIdTriggerTimeSeconds)}";
        }

        if (phase.Mode == PhaseAnchorMode.BossTargetable)
        {
            return string.IsNullOrWhiteSpace(phase.TargetableTargetName)
                ? "Boss可选中 · 未选择"
                : $"Boss可选中 · {phase.TargetableTargetName} @ {PlaybackService.FormatTime(phase.TargetableReferenceTimeSeconds)}";
        }

        if (phase.AnchorAbilityId == 0)
            return "首次伤害 · 未选择";

        var isFirst = phase.Candidates.Count > 0 && phase.Candidates[0].AbilityId == phase.AnchorAbilityId;
        return $"{(isFirst ? "首次伤害" : "伤害")} · {phase.AnchorAbilityName} @ {PlaybackService.FormatTime(phase.AnchorTimeSeconds)}";
    }

    private static double GetAnchorReferenceTime(PhaseAnchor phase)
    {
        return phase.Mode switch
        {
            PhaseAnchorMode.Cast => phase.CastTriggerStartTimeSeconds,
            PhaseAnchorMode.SkillId => phase.SkillIdTriggerTimeSeconds,
            PhaseAnchorMode.BossTargetable => phase.TargetableReferenceTimeSeconds,
            _ => phase.AnchorTimeSeconds,
        };
    }

    private static void SetPhaseAnchorToAuto(PhaseAnchor phase)
    {
        if (phase.Candidates.Count == 0)
            return;

        var first = phase.Candidates[0];
        phase.Mode = PhaseAnchorMode.Damage;
        phase.AnchorAbilityId = first.AbilityId;
        phase.AnchorAbilityName = first.AbilityName;
        phase.AnchorTimeSeconds = first.FirstTimeSeconds;
    }
}
