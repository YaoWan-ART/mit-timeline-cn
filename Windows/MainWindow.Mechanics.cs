using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;

namespace MitTimelineCN.Windows;

public sealed partial class MainWindow
{
    private sealed record MechanicsRefreshResult(
        List<MechanicMarker> Mechanics,
        List<PhaseAnchor> PhaseAnchors,
        uint CoTankJobId,
        string Warning);

    private void DrawMechanicsSection(MitigationPlan plan)
    {
        var raidwideCount = plan.Mechanics.Count(static m => m.Kind == MechanicKind.Raidwide);
        var tankbusterCount = plan.Mechanics.Count(static m => m.Kind == MechanicKind.Tankbuster);
        var otherCount = plan.Mechanics.Count(static m => m.Kind == MechanicKind.Other);

        ImGui.SetNextItemWidth(Scaled(210));
        ImGui.InputTextWithHint("##mechanic-search", "搜索机制名称", ref mechanicSearch, 128);
        ImGui.SameLine();
        Segment($"全部  {plan.Mechanics.Count}##mech-all", 0, ref mechanicFilter, 100);
        ImGui.SameLine();
        Segment($"团伤  {raidwideCount}##mech-party", 1, ref mechanicFilter, 100);
        ImGui.SameLine();
        Segment($"死刑  {tankbusterCount}##mech-tank", 2, ref mechanicFilter, 100);
        ImGui.SameLine();
        Segment($"其他  {otherCount}##mech-other", 3, ref mechanicFilter, 100);

        var filtered = new List<MechanicMarker>();
        var search = mechanicSearch.Trim();
        foreach (var mechanic in plan.Mechanics)
        {
            if (!MatchesMechanicFilter(mechanic))
                continue;
            if (search.Length > 0
                && !mechanic.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            filtered.Add(mechanic);
        }

        var staleTargetCount = plan.Mechanics.Count(
            static m => m.Kind == MechanicKind.Tankbuster && m.TargetActorIds.Count == 0);
        if (staleTargetCount > 0)
        {
            WrappedColored(
                $"有 {staleTargetCount} 个死刑没有受击目标数据（旧版机制）。请点“刷新机制”重新提取，自动推荐才能判断是自己还是另一名坦克。",
                WarningColor);
        }

        if (!string.IsNullOrEmpty(plan.ReportCode) && plan.FightId > 0)
        {
            DrawRefreshButton(plan, "刷新机制");

            if (IsBusy && mechanicsTask is not null)
            {
                ImGui.SameLine();
                ImGui.TextColored(WarningColor, "正在刷新...");
            }
        }
        else
        {
            ImGui.TextColored(MutedColor, "这个方案不是从 FFLogs 导入的，只能手动添加机制。");
        }

        ImGui.SameLine();
        if (ImGui.Button(
                showManualMechanicForm
                    ? "收起手动机制##toggle-manual-mechanic"
                    : "＋ 手动添加机制##toggle-manual-mechanic"))
        {
            showManualMechanicForm = !showManualMechanicForm;
        }

        DrawDeleteMechanicConfirm(plan);

        if (showManualMechanicForm)
            DrawManualMechanicAdd(plan);

        if (filtered.Count == 0)
        {
            ImGui.TextColored(
                MutedColor,
                plan.Mechanics.Count == 0
                    ? "还没有机制点。导入的 FFLogs 方案可以点“刷新机制”；也可以点“＋ 手动添加机制”。"
                    : "当前搜索/筛选条件下没有机制点。");
        }
        else
        {
            DrawMechanicsTable(plan, filtered);
        }
    }

    private bool MatchesMechanicFilter(MechanicMarker mechanic)
    {
        return mechanicFilter switch
        {
            1 => mechanic.Kind == MechanicKind.Raidwide,
            2 => mechanic.Kind == MechanicKind.Tankbuster,
            3 => mechanic.Kind == MechanicKind.Other,
            _ => true,
        };
    }

    private void DrawMechanicsTable(MitigationPlan plan, List<MechanicMarker> mechanics)
    {
        if (!ImGui.BeginTable(
                $"##mechanics-{plan.Id}",
                7,
                ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp,
                new Vector2(0, ListHeight())))
        {
            return;
        }

        ImGui.TableSetupColumn("时间", ImGuiTableColumnFlags.WidthFixed, Scaled(76));
        ImGui.TableSetupColumn("类型", ImGuiTableColumnFlags.WidthFixed, Scaled(50));
        ImGui.TableSetupColumn("目标", ImGuiTableColumnFlags.WidthFixed, Scaled(75));
        ImGui.TableSetupColumn("机制", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("添加减伤", ImGuiTableColumnFlags.WidthFixed, Scaled(90));
        ImGui.TableSetupColumn("删除", ImGuiTableColumnFlags.WidthFixed, Scaled(55));
        ImGui.TableSetupColumn("##pad", ImGuiTableColumnFlags.WidthFixed, Scaled(18));
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();

        for (var i = 0; i < mechanics.Count; i++)
        {
            var mechanic = mechanics[i];
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(PlaybackService.FormatTime(mechanic.TimeSeconds));

            ImGui.TableNextColumn();
            var kindColor = mechanic.Kind switch
            {
                MechanicKind.Raidwide => new Vector4(0.55f, 0.78f, 1f, 1f),
                MechanicKind.Tankbuster => new Vector4(1f, 0.58f, 0.45f, 1f),
                _ => MutedColor,
            };
            ImGui.TextColored(kindColor, mechanic.Kind.ToChinese());

            ImGui.TableNextColumn();
            var targetLabel = mechanic.Kind == MechanicKind.Tankbuster
                ? TimelineRules.DescribeTarget(plan, mechanic)
                : (mechanic.TargetCount > 0 ? $"{mechanic.TargetCount} 人" : "-");
            ImGui.TextColored(
                targetLabel == "目标未知" ? WarningColor : MutedColor,
                targetLabel);

            ImGui.TableNextColumn();
            if (mechanic.Source == MechanicMarkerSource.Manual)
                ImGui.TextColored(WarningColor, "[手动] " + mechanic.Name);
            else
                ImGui.TextUnformatted(mechanic.Name);

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"目标：{TimelineRules.DescribeTarget(plan, mechanic)}");

            ImGui.TableNextColumn();
            var popupId = $"mech-add-popup-{plan.Id}-{i}";
            if (ImGui.Button($"＋减伤##mech-add-{plan.Id}-{i}"))
                ImGui.OpenPopup(popupId);

            if (ImGui.BeginPopup(popupId))
            {
                var planLevel = ResolvePlanLevel(plan);
                ImGui.TextColored(
                    MutedColor,
                    $"{PlaybackService.FormatTime(mechanic.TimeSeconds)}  {mechanic.Name} · 目标：{TimelineRules.DescribeTarget(plan, mechanic)}");
                ImGui.Separator();

                var skills = TimelineRules.GetEffectiveSkills(plan.JobId, planLevel);
                if (skills.Count == 0)
                    ImGui.TextColored(MutedColor, "当前职业/等级没有可用技能。");

                foreach (var skill in skills)
                {
                    var available = TimelineRules.IsSkillAvailable(plan, skill, mechanic.TimeSeconds, planLevel);
                    var state = available ? string.Empty : "  [冷却中]";
                    var itemLabel =
                        $"{skill.Name}  [{skill.Tags.ToChinese()}]{state}##mech-add-item-{plan.Id}-{i}-{skill.ActionId}";
                    if (ImGui.Selectable(
                            itemLabel,
                            false,
                            available ? ImGuiSelectableFlags.None : ImGuiSelectableFlags.Disabled))
                    {
                        AddMitigationForMechanic(plan, mechanic, skill);
                        ImGui.CloseCurrentPopup();
                        break;
                    }
                }

                ImGui.EndPopup();
            }

            ImGui.TableNextColumn();
            if (ImGui.SmallButton($"删除##mech-del-{plan.Id}-{i}"))
                pendingDeleteMechanic = mechanic;
        }

        ImGui.EndTable();
    }

    private void AddMitigationForMechanic(MitigationPlan plan, MechanicMarker mechanic, MitigationSkill skill)
    {
        var time = Math.Round(mechanic.TimeSeconds, 2);
        var planLevel = ResolvePlanLevel(plan);

        if (plan.Entries.Any(e => e.ActionId == skill.ActionId && Math.Abs(e.TimeSeconds - time) < 0.05))
        {
            SetError($"在 {PlaybackService.FormatTime(time)} 已经存在同技能“{skill.Name}”的条目。");
            return;
        }

        if (!TimelineRules.IsSkillAvailable(plan, skill, time, planLevel, null))
        {
            SetError($"技能“{skill.Name}”在 {PlaybackService.FormatTime(time)} 处于冷却中或未达到等级要求，不能添加。");
            return;
        }

        plan.Entries.Add(new TimelineEntry
        {
            TimeSeconds = time,
            ActionId = skill.ActionId,
            Name = skill.Name,
            Tags = skill.Tags,
            Target = InferEntryTarget(plan, mechanic, skill),
            Note = mechanic.Name,
            Source = TimelineEntrySource.Manual,
        });
        plan.SortEntries();
        editingEntry = null;
        pendingDeleteEntry = null;
        autoRecommendation = null;
        Config.Save();
        SetStatus(
            $"已为机制“{mechanic.Name}”添加减伤：{skill.Name}（{PlaybackService.FormatTime(time)}）。可在“减伤时间轴”里查看。");
    }

    private static MitigationTarget InferEntryTarget(
        MitigationPlan plan,
        MechanicMarker mechanic,
        MitigationSkill skill)
    {
        if (skill.Tags.HasFlag(MitigationTag.PartyMitigation))
            return MitigationTarget.Party;

        if (mechanic.Kind == MechanicKind.Tankbuster)
        {
            var relation = TimelineRules.GetTankbusterRelation(plan, mechanic);
            return relation switch
            {
                TankbusterTargetRelation.Self => MitigationTarget.Self,
                TankbusterTargetRelation.Ally when skill.CanUseOnAlly =>
                    MitigationTargetExtensions.FromJobId(plan.CoTankJobId),
                _ => MitigationTarget.None,
            };
        }

        if (skill.CanUseOnSelf && !skill.CanUseOnAlly)
            return MitigationTarget.Self;
        if (skill.CanUseOnAlly && !skill.CanUseOnSelf)
            return MitigationTargetExtensions.FromJobId(plan.CoTankJobId);

        return MitigationTarget.None;
    }

    private void DrawDeleteMechanicConfirm(MitigationPlan plan)
    {
        if (pendingDeleteMechanic is null)
            return;

        if (!plan.Mechanics.Contains(pendingDeleteMechanic))
        {
            pendingDeleteMechanic = null;
            return;
        }

        WrappedColored(
            $"确认删除机制“{pendingDeleteMechanic.Name}” @ {PlaybackService.FormatTime(pendingDeleteMechanic.TimeSeconds)}？已添加的减伤条目不会被删除。",
            WarningColor);

        if (ImGui.Button("确认删除##confirm-mechanic-delete"))
        {
            plan.Mechanics.Remove(pendingDeleteMechanic);
            pendingDeleteMechanic = null;
            autoRecommendation = null;
            Config.Save();
            SetStatus("机制点已删除。");
        }

        ImGui.SameLine();
        if (ImGui.Button("取消##cancel-mechanic-delete"))
            pendingDeleteMechanic = null;

        ImGui.Separator();
    }

    private void DrawManualMechanicAdd(MitigationPlan plan)
    {
        ImGui.Separator();
        ImGui.TextColored(OkColor, "手动添加机制");

        ImGui.SetNextItemWidth(Scaled(130));
        ImGui.InputFloat("时间（秒）##manual-mech-time", ref manualMechanicTime, 0.1f, 1f, "%.2f");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Scaled(280));
        ImGui.InputText("名称##manual-mech-name", ref manualMechanicName, 128);

        ImGui.TextUnformatted("类型：");
        ImGui.SameLine();
        if (ImGui.RadioButton("团伤##manual-mech-raidwide", manualMechanicKind == MechanicKind.Raidwide))
            manualMechanicKind = MechanicKind.Raidwide;
        ImGui.SameLine();
        if (ImGui.RadioButton("死刑##manual-mech-tankbuster", manualMechanicKind == MechanicKind.Tankbuster))
            manualMechanicKind = MechanicKind.Tankbuster;
        ImGui.SameLine();
        if (ImGui.RadioButton("其他##manual-mech-other", manualMechanicKind == MechanicKind.Other))
            manualMechanicKind = MechanicKind.Other;

        ImGui.SameLine();
        if (ImGui.Button("添加机制##manual-mech-add"))
        {
            var name = manualMechanicName.Trim();
            if (name.Length == 0)
            {
                SetError("请填写机制名称。");
                return;
            }

            var time = float.IsNaN(manualMechanicTime) || float.IsInfinity(manualMechanicTime)
                ? 0f
                : Math.Max(0f, manualMechanicTime);

            plan.Mechanics.Add(new MechanicMarker
            {
                TimeSeconds = Math.Round(time, 2),
                Name = name,
                Kind = manualMechanicKind,
                Source = MechanicMarkerSource.Manual,
                AbilityGameId = 0,
            });
            plan.SortMechanics();
            pendingDeleteMechanic = null;
            autoRecommendation = null;
            Config.Save();
            manualMechanicName = string.Empty;
            SetStatus($"已手动添加机制：{name}（{PlaybackService.FormatTime(time)}）。");
        }

        ImGui.Separator();
    }

    private void DrawRefreshButton(MitigationPlan plan, string label)
    {
        var popup = $"refresh-confirm-{plan.Id}";
        if (ImGui.Button($"{label}##refresh-{plan.Id}") && !IsBusy)
            ImGui.OpenPopup(popup);
        if (!ImGui.BeginPopup(popup))
            return;
        ImGui.TextColored(WarningColor, "重新读取 FFLogs 机制和阶段？");
        ImGui.TextUnformatted($"将覆盖阶段锚点，并清除 {plan.Entries.Count(e => e.Source == TimelineEntrySource.Auto)} 条自动减伤。");
        ImGui.TextUnformatted("保留手动机制、手动减伤和导入的减伤。");
        if (Primary("确认刷新", !IsBusy))
        {
            StartMechanicsRefresh(plan);
            ImGui.CloseCurrentPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("取消"))
            ImGui.CloseCurrentPopup();
        ImGui.EndPopup();
    }

    private void StartMechanicsRefresh(MitigationPlan plan)
    {
        if (IsBusy || string.IsNullOrEmpty(plan.ReportCode) || plan.FightId <= 0)
            return;

        mechanicsTaskPlanId = plan.Id;
        errorMessage = string.Empty;
        SetStatus("正在从 FFLogs 刷新机制点...");

        var code = plan.ReportCode;
        var fightId = plan.FightId;
        var referenceActorId = plan.ReferenceActorId;
        var client = plugin.FflogsClient;

        mechanicsTask = Task.Run(async () =>
        {
            var report = await client.GetReportAsync(code).ConfigureAwait(false);
            var fight = report.Fights.FirstOrDefault(f => f.Id == fightId)
                        ?? throw new FflogsException($"报告里找不到战斗 #{fightId}。");

            var players = await client.GetPlayersAsync(code, fightId).ConfigureAwait(false);
            var abilityNames = await client.GetAbilityNamesAsync(code).ConfigureAwait(false);
            var damageEvents = await client.GetDamageTakenAsync(code, fight).ConfigureAwait(false);

            var playerActorIds = players
                .Where(static p => p.ActorId > 0)
                .Select(static p => p.ActorId)
                .ToHashSet();
            var tankActorIds = players
                .Where(static p => p.Role == "tank" && p.ActorId > 0)
                .Select(static p => p.ActorId)
                .ToHashSet();

            var mechanics = FflogsMechanicsExtractor.Extract(
                fight,
                damageEvents,
                playerActorIds,
                tankActorIds,
                abilityNames);

            var warning = string.Empty;
            var enemyCasts = new List<FflogsCastEvent>();
            try
            {
                enemyCasts = await client.GetEnemyCastsAsync(code, fight).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                warning = "敌方读条拉取失败，阶段锚点只使用首次伤害：" + ex.Message;
                Plugin.Log.Warning(ex, "刷新阶段锚点时拉取敌方读条失败。");
            }

            var actorNames = new Dictionary<int, string>();
            try
            {
                actorNames = await client.GetActorNamesAsync(code).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                warning = (warning.Length > 0 ? warning + "\n" : string.Empty)
                    + "NPC 名称拉取失败，阶段 Boss 名称不可用：" + ex.Message;
                Plugin.Log.Warning(ex, "刷新阶段锚点时拉取 NPC 名称失败。");
            }

            var phaseAnchors = FflogsPhaseAnchorExtractor.Build(
                fight,
                damageEvents,
                playerActorIds,
                abilityNames,
                enemyCasts,
                actorNames);

            var coTankJobId = referenceActorId > 0
                ? players
                    .Where(p => p.Role == "tank" && p.ActorId > 0 && p.ActorId != referenceActorId)
                    .Select(p => MitigationLibrary.JobIdFromFflogsType(p.Type))
                    .FirstOrDefault(static id => id != 0)
                : 0;

            return new MechanicsRefreshResult(mechanics, phaseAnchors, coTankJobId, warning);
        });
    }

    private void HandleMechanicsTask(Task<MechanicsRefreshResult> task)
    {
        var planId = mechanicsTaskPlanId;
        mechanicsTaskPlanId = string.Empty;

        try
        {
            var refresh = task.GetAwaiter().GetResult();
            var mechanics = refresh.Mechanics;
            var phaseAnchors = refresh.PhaseAnchors;
            var warning = refresh.Warning;
            var plan = Config.Plans.FirstOrDefault(p => string.Equals(p.Id, planId, StringComparison.Ordinal));
            if (plan is null)
                return;

            LocalizeMechanics(mechanics);
            LocalizePhaseAnchors(phaseAnchors);

            if (refresh.CoTankJobId != 0)
                plan.CoTankJobId = refresh.CoTankJobId;
            MitigationTargetExtensions.NormalizeLegacyTargets(plan);

            // 刷新阶段数据时保留每段开关；若本次没拿到 Boss 名，也保留旧名称。
            var previousPhases = plan.PhaseAnchors
                .GroupBy(static phase => phase.Index)
                .ToDictionary(static group => group.Key, static group => group.First());
            foreach (var anchor in phaseAnchors)
            {
                if (!previousPhases.TryGetValue(anchor.Index, out var previous))
                    continue;

                anchor.Enabled = previous.Enabled;
                if (string.IsNullOrWhiteSpace(anchor.BossName))
                    anchor.BossName = previous.BossName;
            }

            var manual = plan.Mechanics
                .Where(static m => m.Source == MechanicMarkerSource.Manual)
                .ToList();
            mechanics.AddRange(manual);
            mechanics.Sort(static (a, b) => a.TimeSeconds.CompareTo(b.TimeSeconds));

            plan.Mechanics = mechanics;
            plan.PhaseAnchors = phaseAnchors;
            pendingDeleteMechanic = null;
            var removedAuto = plan.Entries.RemoveAll(static e => e.Source == TimelineEntrySource.Auto);
            if (editingEntry is not null && editingEntry.Source == TimelineEntrySource.Auto)
                editingEntry = null;
            pendingDeleteEntry = null;
            autoRecommendation = null;
            Config.Save();

            var importedCount = mechanics.Count(static m => m.Source == MechanicMarkerSource.Import);
            SetStatus(
                $"已刷新方案《{plan.Name}》：{importedCount} 个自动机制、{phaseAnchors.Count} 个阶段锚点。" +
                (removedAuto > 0 ? $"已清除 {removedAuto} 条旧的自动推荐条目。" : string.Empty) +
                (warning.Length > 0 ? $"\n{warning}" : string.Empty));
        }
        catch (Exception ex)
        {
            HandleAsyncError(ex, "刷新机制");
        }
    }

    private void LocalizePhaseAnchors(List<PhaseAnchor> anchors)
    {
        foreach (var anchor in anchors)
        {
            LocalizeCandidates(anchor.Candidates);
            LocalizeCandidates(anchor.CastCandidates);
            LocalizeCandidates(anchor.SkillIdCandidates);

            if (anchor.AnchorAbilityId != 0)
            {
                var localized = Plugin.ResolveActionName(anchor.AnchorAbilityId, anchor.AnchorAbilityName);
                if (!string.IsNullOrWhiteSpace(localized))
                    anchor.AnchorAbilityName = localized;
            }

            if (anchor.CastTriggerAbilityId != 0)
            {
                var localized = Plugin.ResolveActionName(anchor.CastTriggerAbilityId, anchor.CastTriggerAbilityName);
                if (!string.IsNullOrWhiteSpace(localized))
                    anchor.CastTriggerAbilityName = localized;
            }

            if (anchor.SkillIdTriggerAbilityId != 0)
            {
                var localized = Plugin.ResolveActionName(anchor.SkillIdTriggerAbilityId, anchor.SkillIdTriggerAbilityName);
                if (!string.IsNullOrWhiteSpace(localized))
                    anchor.SkillIdTriggerAbilityName = localized;
            }
        }
    }

    private static void LocalizeCandidates(IEnumerable<PhaseAnchorCandidate> candidates)
    {
        foreach (var candidate in candidates)
        {
            var localized = Plugin.ResolveActionName(candidate.AbilityId, candidate.AbilityName);
            if (!string.IsNullOrWhiteSpace(localized))
                candidate.AbilityName = localized;
        }
    }

    private static void LocalizeMechanics(IEnumerable<MechanicMarker> mechanics)
    {
        foreach (var mechanic in mechanics)
        {
            if (mechanic.AbilityGameId == 0)
                continue;

            var localized = Plugin.ResolveActionName(mechanic.AbilityGameId, mechanic.Name);
            if (!string.IsNullOrWhiteSpace(localized))
                mechanic.Name = localized;
        }
    }
}
