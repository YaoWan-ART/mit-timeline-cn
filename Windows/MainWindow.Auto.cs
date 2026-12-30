using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace MitTimelineCN.Windows;

public sealed partial class MainWindow
{
    private AutoPlanResult? autoRecommendation;
    private string autoRecommendationPlanId = string.Empty;
    private int autoMode = 1; // 0=基于当前方案，1=整场新建
    private bool autoAllowInvulnerability;
    private bool showAutoUncovered;

    private void DrawAutoRecommendationView(MitigationPlan plan)
    {
        ImGui.TextColored(OkColor, "自动推荐（本地规则，不联网、不使用模型）");
        WrappedColored(
            "团伤 → 团减；死刑命中自己 → 自身减伤；死刑只命中搭档 → 可对队友使用的支援减（团减不会当支援减）。冷却、充能、升级技能等级和目标归属都会参与过滤。",
            MutedColor);

        if (ImGui.RadioButton("整场新建（忽略已有条目）##auto-mode-new", autoMode == 1))
        {
            autoMode = 1;
            autoRecommendation = null;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("按当前方案的机制点重新排一整场，应用时会新建方案，不改动当前方案。");

        ImGui.SameLine();
        if (ImGui.RadioButton("基于当前方案（保留已有条目）##auto-mode-current", autoMode == 0))
        {
            autoMode = 0;
            autoRecommendation = null;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("已有导入/手动条目继续保留并视为已占用冷却；应用时只替换旧的自动条目。");

        var allowInvuln = autoAllowInvulnerability;
        if (ImGui.Checkbox("允许无敌技能##auto-allow-invuln", ref allowInvuln))
        {
            autoAllowInvulnerability = allowInvuln;
            autoRecommendation = null;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("默认不自动排死斗/行尸走肉/神圣领域/超火流星；勾选后才会作为自身减伤候选。");

        var planLevel = ResolvePlanLevel(plan, out var levelSource);
        ImGui.SameLine();
        ImGui.TextColored(MutedColor, $"方案等级：{levelSource}");

        if (ImGui.Button("生成推荐##auto-generate") && !IsBusy)
            GenerateAutoRecommendation(plan);

        if (IsBusy)
        {
            ImGui.SameLine();
            ImGui.TextColored(WarningColor, "请等待当前 FFLogs 请求完成。");
        }

        ImGui.SameLine();
        if (ImGui.Button("清除预览##auto-clear"))
            autoRecommendation = null;

        if (plan.JobId == 0)
        {
            ImGui.Spacing();
            WrappedColored("请先在方案设置里选择职业，再生成自动推荐。", WarningColor);
            return;
        }

        if (plan.Mechanics.Count == 0)
        {
            ImGui.Spacing();
            WrappedColored("当前方案没有机制点。请先在“机制点”视图导入/刷新机制。", WarningColor);
            return;
        }

        ImGui.Separator();

        if (autoRecommendation is not null
            && !string.Equals(autoRecommendationPlanId, plan.Id, StringComparison.Ordinal))
        {
            autoRecommendation = null;
        }

        if (autoRecommendation is null)
        {
            ImGui.TextColored(MutedColor, "点击“生成推荐”后会显示预览；确认后才应用。应用时会按当前方案重新计算一次。");
            return;
        }

        DrawAutoRecommendationResult(plan, autoRecommendation, planLevel);
    }

    private void GenerateAutoRecommendation(MitigationPlan plan)
    {
        if (plan.JobId == 0)
        {
            SetError("请先在方案设置里选择职业。");
            return;
        }

        if (plan.Mechanics.Count == 0)
        {
            SetError("当前方案没有机制点，请先导入或刷新机制。");
            return;
        }

        var planLevel = ResolvePlanLevel(plan);
        autoRecommendation = AutoPlanner.Build(
            plan,
            planLevel,
            autoAllowInvulnerability,
            ignoreExistingEntries: autoMode == 1);
        autoRecommendationPlanId = plan.Id;
        showAutoUncovered = false;
        errorMessage = string.Empty;

        if (!string.IsNullOrEmpty(autoRecommendation.ErrorMessage))
            SetError(autoRecommendation.ErrorMessage);
        else
            statusMessage = $"已生成 {autoRecommendation.Suggestions.Count} 条自动推荐（{autoRecommendation.Uncovered.Count} 个机制未覆盖）。";
    }

    private void DrawAutoRecommendationResult(MitigationPlan plan, AutoPlanResult result, int planLevel)
    {
        if (!string.IsNullOrEmpty(result.ErrorMessage))
        {
            WrappedColored(result.ErrorMessage, WarningColor);
            return;
        }

        ImGui.TextColored(
            OkColor,
            $"推荐 {result.Suggestions.Count} 条：团减 {result.PartySuggestionCount} / 自身 {result.SelfSuggestionCount} / 支援 {result.SupportSuggestionCount}；" +
            $"未覆盖 {result.Uncovered.Count} 个机制；方案等级 {planLevel}。");

        if (result.UnknownTargetTankbusterCount > 0)
        {
            WrappedColored(
                $"有 {result.UnknownTargetTankbusterCount} 个死刑目标未知（旧版机制数据没有目标信息）。请到“机制点”视图点“刷新机制”后再生成。",
                WarningColor);
        }

        if (result.Suggestions.Count == 0)
        {
            ImGui.TextColored(MutedColor, "没有生成可应用的推荐：可能已有条目占用了冷却，或当前机制没有合适的技能。");
        }
        else
        {
            if (!ImGui.BeginTable(
                    "##auto-suggestions",
                    5,
                    ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp,
                    new Vector2(0, Scaled(230))))
            {
                return;
            }

            ImGui.TableSetupColumn("时间", ImGuiTableColumnFlags.WidthFixed, Scaled(65));
            ImGui.TableSetupColumn("技能", ImGuiTableColumnFlags.WidthFixed, Scaled(160));
            ImGui.TableSetupColumn("分类", ImGuiTableColumnFlags.WidthFixed, Scaled(95));
            ImGui.TableSetupColumn("机制", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("目标", ImGuiTableColumnFlags.WidthFixed, Scaled(130));
            ImGui.TableHeadersRow();

            foreach (var suggestion in result.Suggestions)
            {
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(PlaybackService.FormatTime(suggestion.TimeSeconds));

                ImGui.TableNextColumn();
                DrawSkillIcon(suggestion.ActionId, 22);
                ImGui.SameLine();
                ImGui.TextUnformatted(suggestion.SkillName);

                ImGui.TableNextColumn();
                ImGui.TextColored(GetAutoCategoryColor(suggestion.Category), GetAutoCategoryLabel(suggestion.Category));

                ImGui.TableNextColumn();
                ImGui.TextWrapped(suggestion.MechanicName);

                ImGui.TableNextColumn();
                ImGui.TextColored(MutedColor, suggestion.TargetNote);
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();

        if (ImGui.Button(
                autoMode == 1 ? "新建自动推荐方案##auto-apply" : "应用到当前方案##auto-apply",
                new Vector2(Scaled(180), 0)) && !IsBusy)
        {
            ApplyAutoRecommendation(plan);
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                autoMode == 1
                    ? "复制当前方案的机制点、职业、副本绑定和参考玩家，新建一个自动方案；原方案保持不变。"
                    : "替换当前方案里旧的自动条目，保留导入/手动条目；导入/手动条目继续占用冷却。");
        }

        if (plan.Entries.Any(static entry => entry.Source == TimelineEntrySource.Auto))
        {
            ImGui.SameLine();
            if (ImGui.Button("清除当前方案的自动条目##auto-clear-current", new Vector2(Scaled(190), 0)))
            {
                var removed = plan.Entries.RemoveAll(static entry => entry.Source == TimelineEntrySource.Auto);
                if (editingEntry is not null && editingEntry.Source == TimelineEntrySource.Auto)
                    editingEntry = null;
                if (pendingDeleteEntry is not null && pendingDeleteEntry.Source == TimelineEntrySource.Auto)
                    pendingDeleteEntry = null;
                Config.Save();
                autoRecommendation = null;
                SetStatus($"已清除 {removed} 条自动条目。");
            }
        }

        ImGui.SameLine();
        if (ImGui.Button(
                showAutoUncovered
                    ? "收起未覆盖##auto-toggle-uncovered"
                    : $"显示未覆盖 ({result.Uncovered.Count})##auto-toggle-uncovered"))
            showAutoUncovered = !showAutoUncovered;

        if (!showAutoUncovered)
            return;

        if (result.Uncovered.Count == 0)
        {
            ImGui.TextColored(MutedColor, "所有识别到的团伤/死刑机制都有推荐。");
            return;
        }

        if (!ImGui.BeginTable(
                "##auto-uncovered",
                4,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp,
                new Vector2(0, Scaled(150))))
        {
            return;
        }

        ImGui.TableSetupColumn("时间", ImGuiTableColumnFlags.WidthFixed, Scaled(65));
        ImGui.TableSetupColumn("类型", ImGuiTableColumnFlags.WidthFixed, Scaled(55));
        ImGui.TableSetupColumn("机制", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("未覆盖原因", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableHeadersRow();

        foreach (var uncovered in result.Uncovered)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(PlaybackService.FormatTime(uncovered.TimeSeconds));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(uncovered.Kind.ToChinese());
            ImGui.TableNextColumn();
            ImGui.TextWrapped(uncovered.Name);
            ImGui.TableNextColumn();
            ImGui.TextWrapped(uncovered.Reason);
        }

        ImGui.EndTable();
    }

    private void ApplyAutoRecommendation(MitigationPlan plan)
    {
        var planLevel = ResolvePlanLevel(plan);
        var result = AutoPlanner.Build(
            plan,
            planLevel,
            autoAllowInvulnerability,
            ignoreExistingEntries: autoMode == 1);

        if (!string.IsNullOrEmpty(result.ErrorMessage))
        {
            SetError(result.ErrorMessage);
            return;
        }

        if (result.Suggestions.Count == 0)
        {
            SetError("重新计算后没有可应用的推荐。请减少已有条目占用，或检查机制点/目标信息。");
            return;
        }

        if (autoMode == 0)
        {
            var previousAutoCount = plan.Entries.Count(static entry => entry.Source == TimelineEntrySource.Auto);
            plan.Entries.RemoveAll(static entry => entry.Source == TimelineEntrySource.Auto);

            foreach (var suggestion in result.Suggestions)
                plan.Entries.Add(ToAutoEntry(suggestion));

            plan.SortEntries();
            editingEntry = null;
            pendingDeleteEntry = null;
            autoRecommendation = null;
            Config.Save();
            timelineView = 0;
            SetStatus(
                $"已写入 {result.Suggestions.Count} 条自动推荐（替换旧自动条目 {previousAutoCount} 条；导入/手动条目保留）。");
            return;
        }

        var source = plan;
        var created = new MitigationPlan
        {
            Name = EnsureUniquePlanName(source.Name + " - 自动推荐"),
            JobId = source.JobId,
            JobName = source.JobName,
            ReportCode = source.ReportCode,
            ReportTitle = source.ReportTitle,
            FightId = source.FightId,
            EncounterId = source.EncounterId,
            EncounterName = source.EncounterName,
            ReferenceActorId = source.ReferenceActorId,
            ReferencePlayerName = source.ReferencePlayerName,
            FightDurationSeconds = source.FightDurationSeconds,
            TerritoryTypeId = source.TerritoryTypeId,
            DutyName = source.DutyName,
            LastActivatedUtc = DateTime.UtcNow,
            TimeOffsetSeconds = source.TimeOffsetSeconds,
            ImportedAtUtc = DateTime.UtcNow,
            PhaseAnchorSyncEnabled = source.PhaseAnchorSyncEnabled,
            PhaseAnchors = source.PhaseAnchors.Select(static phase => phase.Clone()).ToList(),
            Mechanics = source.Mechanics.Select(static mechanic => mechanic.Clone()).ToList(),
            Entries = result.Suggestions.Select(ToAutoEntry).ToList(),
        };

        created.SortMechanics();
        created.SortEntries();
        Config.Plans.Add(created);
        Config.ActivePlanId = created.Id;
        Config.Save();

        Playback.StopPreview();
        ClearTimelineTransientState();
        timelineView = 0;
        activeTab = 1;
        SetStatus($"已新建自动推荐方案《{created.Name}》，共 {result.Suggestions.Count} 条推荐。");
    }

    private static TimelineEntry ToAutoEntry(AutoRecommendation suggestion)
    {
        var targetSuffix = suggestion.Category switch
        {
            AutoRecommendationCategory.Party => "团伤",
            AutoRecommendationCategory.Self => string.IsNullOrWhiteSpace(suggestion.TargetNote)
                ? "目标：自己"
                : suggestion.TargetNote,
            AutoRecommendationCategory.AllySupport => "支援搭档",
            _ => suggestion.TargetNote,
        };

        var target = suggestion.Category switch
        {
            AutoRecommendationCategory.Party => MitigationTarget.Party,
            AutoRecommendationCategory.Self => MitigationTarget.Self,
            AutoRecommendationCategory.AllySupport => MitigationTarget.CoTank,
            _ => MitigationTarget.None,
        };

        return new TimelineEntry
        {
            TimeSeconds = suggestion.TimeSeconds,
            ActionId = suggestion.ActionId,
            Name = suggestion.SkillName,
            Tags = suggestion.Tags,
            Target = target,
            Note = $"{suggestion.MechanicName}（{targetSuffix}）",
            Source = TimelineEntrySource.Auto,
        };
    }

    private static string GetAutoCategoryLabel(AutoRecommendationCategory category)
    {
        return category switch
        {
            AutoRecommendationCategory.Party => "团减",
            AutoRecommendationCategory.Self => "自身减伤",
            AutoRecommendationCategory.AllySupport => "支援搭档",
            _ => "-",
        };
    }

    private static Vector4 GetAutoCategoryColor(AutoRecommendationCategory category)
    {
        return category switch
        {
            AutoRecommendationCategory.Party => new Vector4(0.55f, 0.78f, 1f, 1f),
            AutoRecommendationCategory.Self => new Vector4(1f, 0.72f, 0.45f, 1f),
            AutoRecommendationCategory.AllySupport => new Vector4(0.68f, 0.9f, 0.62f, 1f),
            _ => MutedColor,
        };
    }

    private static int ResolvePlanLevel(MitigationPlan plan) => ResolvePlanLevel(plan, out _);

    private static int ResolvePlanLevel(MitigationPlan plan, out string source)
    {
        if (plan.TerritoryTypeId != 0)
        {
            var level = GameDutyData.GetDutyLevel(plan.TerritoryTypeId);
            if (level > 0)
            {
                source = $"Lv{level}（副本同步）";
                return level;
            }
        }

        source = $"Lv{TimelineRules.DefaultMaxLevel}（未绑定副本，按默认满级）";
        return TimelineRules.DefaultMaxLevel;
    }
}
