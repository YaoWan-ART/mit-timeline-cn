using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.Textures;

namespace MitTimelineCN.Windows;

public sealed partial class MainWindow
{
    private TimelineEntry? editingEntry;
    private float editEntryTime;
    private uint editEntryActionId;
    private MitigationTarget editEntryTarget;
    private string editEntryNote = string.Empty;

    private TimelineEntry? pendingDeleteEntry;
    private string? pendingDeletePlanId;

    private float manualTime;
    private uint manualActionId;
    private MitigationTarget manualTarget;
    private string manualNote = string.Empty;
    private bool showManualEntryForm;

    private string lastImportWarnings = string.Empty;

    private bool showPlanSettings;
    private string? observedPlanId;
    private string entrySearch = string.Empty;
    private bool followPlayback;
    private TimelineEntry? lastFollowed;
    private float lastListHeight;

    private int timelineView;

    // 机制点
    private Task<MechanicsRefreshResult>? mechanicsTask;
    private string mechanicsTaskPlanId = string.Empty;
    private MechanicMarker? pendingDeleteMechanic;
    private int mechanicFilter;
    private string mechanicSearch = string.Empty;
    private float manualMechanicTime;
    private string manualMechanicName = string.Empty;
    private MechanicKind manualMechanicKind = MechanicKind.Other;
    private bool showManualMechanicForm;

    // 副本绑定
    private bool showDutyPicker;
    private string dutySearch = string.Empty;

    private void DrawTimelineTab()
    {
        if (Config.Plans.Count == 0)
        {
            if (ImGui.Button("新建空白方案##new-plan-empty"))
                CreateEmptyPlan();

            ImGui.SameLine();
            ImGui.TextColored(MutedColor, "或到“导入 FFLogs”页从报告生成方案");
            return;
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("方案");
        ImGui.SameLine();

        var active = Config.GetActivePlan();
        var preview = active is null ? "选择方案..." : active.Name;
        ImGui.SetNextItemWidth(Math.Max(Scaled(220), ImGui.GetContentRegionAvail().X - Scaled(240)));
        if (ImGui.BeginCombo("##plan-select", preview))
        {
            foreach (var candidate in Config.Plans)
            {
                var isActive = string.Equals(candidate.Id, Config.ActivePlanId, StringComparison.Ordinal);
                var label =
                    $"{candidate.Name}  [{candidate.JobName}]  {candidate.Entries.Count}条 · {candidate.Mechanics.Count}机制##plan-option-{candidate.Id}";
                if (ImGui.Selectable(label, isActive))
                {
                    if (!isActive)
                        SwitchActivePlan(candidate);
                    ImGui.CloseCurrentPopup();
                    break;
                }
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        if (ImGui.Button(showPlanSettings ? "收起设置" : "方案设置"))
            showPlanSettings = !showPlanSettings;
        ImGui.SameLine();
        if (ImGui.Button("新建##new-plan"))
            CreateEmptyPlan();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("新建空白方案；职业默认取当前职业。");

        var current = Config.GetActivePlan();
        if (current is not null)
        {
            ImGui.SameLine();
            if (ImGui.Button("删除##delete-plan"))
                pendingDeletePlanId = current.Id;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("删除当前方案（会要求确认）。");
        }

        DrawDeletePlanConfirm();

        var plan = Config.GetActivePlan();
        if (plan is null)
        {
            ImGui.TextColored(WarningColor, "请选择一个当前方案。");
            return;
        }

        WrappedColored($"{plan.JobName}    /    {(plan.TerritoryTypeId == 0 ? "未绑定副本" : plan.DutyName)}    /    偏移 {plan.TimeOffsetSeconds:+0.0;-0.0;0.0} 秒", MutedColor);
        if (showPlanSettings)
            DrawPlanSettings(plan);
        DrawActivePlan(plan);
    }

    private void DrawPlanSettings(MitigationPlan plan)
    {
        ImGui.Separator();

        // 紧凑的两行设置格：名称/职业、副本/偏移
        if (ImGui.BeginTable(
                "##plan-settings",
                4,
                ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("##label-name", ImGuiTableColumnFlags.WidthFixed, Scaled(46));
            ImGui.TableSetupColumn("##value-name", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("##label-job", ImGuiTableColumnFlags.WidthFixed, Scaled(46));
            ImGui.TableSetupColumn("##value-job", ImGuiTableColumnFlags.WidthFixed, Scaled(170));

            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("名称");
            ImGui.TableNextColumn();
            var planName = plan.Name;
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputText("##plan-name", ref planName, 128))
            {
                if (!string.IsNullOrWhiteSpace(planName))
                {
                    plan.Name = planName.Trim();
                    Config.Save();
                }
            }

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("职业");
            ImGui.TableNextColumn();
            DrawJobSelector(plan);

            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("副本");
            ImGui.TableNextColumn();
            DrawDutyControls(plan);

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("偏移");
            ImGui.TableNextColumn();
            var planOffset = (float)plan.TimeOffsetSeconds;
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputFloat("##plan-offset", ref planOffset, 0.1f, 1f, "%.1fs"))
            {
                plan.TimeOffsetSeconds = Math.Clamp(planOffset, -30f, 30f);
                Config.Save();
            }

            ImGui.EndTable();
        }

        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("另一T");
        ImGui.SameLine();
        DrawCoTankJobSelector(plan);
        ImGui.SameLine();
        ImGui.TextColored(MutedColor, "支援减目标的职业（FFLogs 导入/刷新会自动识别）");

        if (showDutyPicker)
            DrawDutyPicker(plan);

        var sourceLine = !string.IsNullOrWhiteSpace(plan.ReportTitle) || plan.FightId > 0
            ? $"来源  {plan.ReportTitle}  ·  #{plan.FightId} {plan.EncounterName}  ·  玩家 {plan.ReferencePlayerName}  ·  时长 {PlaybackService.FormatTime(plan.FightDurationSeconds)}"
            : $"手动方案  ·  创建于 {plan.ImportedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}";
        WrappedColored(sourceLine, MutedColor);
    }

    private void DrawActivePlan(MitigationPlan plan)
    {
        ImGui.Separator();
        DrawPlaybackBar();
        ImGui.SameLine();
        DrawNextEntry(plan);
        DrawOverview(plan);
        var width = (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X * 3) / 4;
        var units = width / Scaled(1);
        Segment($"减伤时间轴  {plan.Entries.Count}##entries", 0, ref timelineView, units);
        ImGui.SameLine();
        Segment($"机制点  {plan.Mechanics.Count}##mechanics", 1, ref timelineView, units);
        ImGui.SameLine();
        Segment("自动推荐", 2, ref timelineView, units);
        ImGui.SameLine();
        Segment($"阶段锚点  {plan.PhaseAnchors.Count}##anchors", 3, ref timelineView, units);
        ImGui.Spacing();

        if (timelineView == 0)
            DrawEntriesView(plan);
        else if (timelineView == 1)
            DrawMechanicsSection(plan);
        else if (timelineView == 2)
            DrawAutoRecommendationView(plan);
        else
            DrawPhaseAnchorsView(plan);
    }

    private void DrawCoTankJobSelector(MitigationPlan plan)
    {
        var currentJobName = plan.CoTankJobId == 0
            ? "未设置"
            : MitigationLibrary.GetJobName(plan.CoTankJobId);
        if (string.IsNullOrWhiteSpace(currentJobName))
            currentJobName = "未设置";

        ImGui.SetNextItemWidth(Scaled(140));
        if (!ImGui.BeginCombo("##cotank-job-select", currentJobName))
            return;

        if (ImGui.Selectable("未设置##cotank-job-option-0", plan.CoTankJobId == 0))
        {
            plan.CoTankJobId = 0;
            autoRecommendation = null;
            Config.Save();
            SetStatus("已清除另一名坦克的职业设置；已有条目的目标不会改变。");
            ImGui.CloseCurrentPopup();
        }

        foreach (var (jobId, jobName) in MitigationLibrary.TankJobs)
        {
            if (ImGui.Selectable($"{jobName}##cotank-job-option-{jobId}", plan.CoTankJobId == jobId))
            {
                plan.CoTankJobId = jobId;
                autoRecommendation = null;
                MitigationTargetExtensions.NormalizeLegacyTargets(plan);
                Config.Save();
                SetStatus($"已把支援减目标职业设为 {jobName}。");
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.EndCombo();
    }

    private void DrawJobSelector(MitigationPlan plan)
    {
        var currentJobName = plan.JobId == 0
            ? "通用"
            : MitigationLibrary.GetJobName(plan.JobId);
        if (string.IsNullOrWhiteSpace(currentJobName))
            currentJobName = "通用";

        ImGui.SetNextItemWidth(-1);
        if (!ImGui.BeginCombo("##job-select", currentJobName))
            return;

        var changed = false;
        if (ImGui.Selectable("通用##job-option-0", plan.JobId == 0))
        {
            changed = plan.JobId != 0;
            plan.JobId = 0;
            plan.JobName = "通用";
            ImGui.CloseCurrentPopup();
        }

        foreach (var (jobId, jobName) in MitigationLibrary.TankJobs)
        {
            if (ImGui.Selectable($"{jobName}##job-option-{jobId}", plan.JobId == jobId))
            {
                changed = plan.JobId != jobId;
                plan.JobId = jobId;
                plan.JobName = jobName;
                ImGui.CloseCurrentPopup();
            }
        }

        ImGui.EndCombo();

        if (changed)
        {
            var removedAuto = plan.Entries.RemoveAll(static entry => entry.Source == TimelineEntrySource.Auto);
            autoRecommendation = null;
            Config.Save();
            editingEntry = null;
            pendingDeleteEntry = null;
            manualActionId = 0;
            manualTarget = MitigationTarget.None;

            if (removedAuto > 0)
                SetStatus($"方案职业已更改，已清除 {removedAuto} 条自动推荐条目。");
        }
    }

    private void DrawPlaybackBar()
    {
        if (Playback.IsPreviewActive)
        {
            if (Primary("停止测试##preview-stop"))
            {
                Playback.StopPreview();
                SetStatus("测试播放已停止。");
            }
        }
        else
        {
            if (Primary("测试播放##preview-start"))
            {
                if (!Playback.StartPreview())
                    SetError("当前方案没有条目，无法测试播放。");
                else
                    SetStatus("测试播放已开始。");
            }
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                "测试播放当前方案，不受“仅在战斗中”和副本/职业匹配限制。\n技能必须直接放在热键栏上才会显示原生蚂蚁线。");
        }

        ImGui.SameLine();
        if (ImGui.Button("手动开始##manual-start"))
        {
            Playback.StartManual();
            SetStatus("手动计时已开始。");
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("等同于 /mits start；手动计时不会自动重置。");

        if (Playback.IsPreviewActive)
            return;

        ImGui.SameLine();
        ImGui.BeginDisabled(!Playback.IsPlaying);
        if (ImGui.Button("停止##stop-playback"))
        {
            Playback.Stop();
            SetStatus("已停止播放与计时。");
        }
        ImGui.EndDisabled();
    }

    private void DrawEntriesView(MitigationPlan plan)
    {
        if (editingEntry is not null && !plan.Entries.Contains(editingEntry))
            editingEntry = null;

        if (pendingDeleteEntry is not null && !plan.Entries.Contains(pendingDeleteEntry))
            pendingDeleteEntry = null;

        if (Primary(showManualEntryForm ? "收起添加" : "＋ 添加减伤"))
        {
            showManualEntryForm = !showManualEntryForm;
            editingEntry = pendingDeleteEntry = null;
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Scaled(235));
        ImGui.InputTextWithHint("##entry-search", "搜索技能、目标、备注或时间", ref entrySearch, 128);
        if (entrySearch.Length > 0)
        {
            ImGui.SameLine();
            if (ImGui.Button("清空##entry-search"))
                entrySearch = string.Empty;
        }
        ImGui.SameLine();
        if (ImGui.Checkbox("跟随播放", ref followPlayback))
            lastFollowed = null;

        if (showManualEntryForm)
            DrawManualAddPanel(plan);
        DrawEditEntryPanel(plan);
        DrawDeleteEntryConfirm(plan);
        if (!string.IsNullOrEmpty(lastImportWarnings))
            WrappedColored("导入提示：" + lastImportWarnings, WarningColor);
        if (plan.Entries.Count > 0)
            DrawEntriesTable(plan);
        else
        {
            WrappedColored("还没有减伤。可以手动添加，或根据机制生成推荐。", MutedColor);
            if (ImGui.Button("查看机制点"))
                timelineView = 1;
            ImGui.SameLine();
            if (ImGui.Button("前往自动推荐"))
                timelineView = 2;
        }
    }

    private void DrawEntriesTable(MitigationPlan plan)
    {
        var listHeight = ListHeight();
        if (lastListHeight != listHeight)
            lastFollowed = null;
        lastListHeight = listHeight;
        if (!ImGui.BeginTable(
                $"##entries-{plan.Id}",
                6,
                ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp,
                new Vector2(0, listHeight)))
        {
            return;
        }

        ImGui.TableSetupColumn("时间", ImGuiTableColumnFlags.WidthFixed, Scaled(76));
        ImGui.TableSetupColumn("技能", ImGuiTableColumnFlags.WidthFixed, Scaled(145));
        ImGui.TableSetupColumn("目标", ImGuiTableColumnFlags.WidthFixed, Scaled(80));
        ImGui.TableSetupColumn("类型", ImGuiTableColumnFlags.WidthFixed, Scaled(110));
        ImGui.TableSetupColumn("备注", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("操作", ImGuiTableColumnFlags.WidthFixed, Scaled(116));
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();

        var term = entrySearch.Trim();
        var now = Playback.TimelineTime(plan);
        var found = false;
        var located = false;

        for (var i = 0; i < plan.Entries.Count; i++)
        {
            var entry = plan.Entries[i];
            var time = PlaybackService.FormatTime(entry.TimeSeconds);
            if (term.Length > 0 && !entry.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                && !entry.Target.ToChinese().Contains(term) && !time.Contains(term)
                && !(entry.Note?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false))
                continue;

            found = true;
            ImGui.TableNextRow();
            var upcoming = Playback.IsPlaying && !located && entry.TimeSeconds >= now;
            if (upcoming)
            {
                located = true;
                ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(Selected));
            }

            ImGui.TableNextColumn();
            ImGui.TextColored(upcoming ? OkColor : MutedColor, time);
            if (upcoming && followPlayback && (lastFollowed != entry || !ImGui.IsItemVisible()))
            {
                ImGui.SetScrollY(Math.Max(0, ImGui.GetCursorPosY() - listHeight * 0.4f - ImGui.GetTextLineHeight()));
                lastFollowed = entry;
            }

            ImGui.TableNextColumn();
            DrawSkillIcon(entry.ActionId, 24);
            ImGui.SameLine();
            ImGui.TextUnformatted(entry.Name);

            ImGui.TableNextColumn();
            ImGui.TextColored(
                entry.Target == MitigationTarget.None ? MutedColor : new Vector4(0.75f, 0.85f, 1f, 1f),
                entry.Target.ToChinese());

            ImGui.TableNextColumn();
            ImGui.TextWrapped(entry.Tags.ToChinese());

            ImGui.TableNextColumn();
            var note = entry.Source switch
            {
                TimelineEntrySource.Manual => string.IsNullOrEmpty(entry.Note) ? "[手动]" : "[手动] " + entry.Note,
                TimelineEntrySource.Auto => string.IsNullOrEmpty(entry.Note) ? "[自动]" : "[自动] " + entry.Note,
                _ => entry.Note,
            };
            if (!string.IsNullOrEmpty(note))
                ImGui.TextWrapped(note);

            ImGui.TableNextColumn();
            if (ImGui.SmallButton($"编辑##entry-edit-{plan.Id}-{i}"))
            {
                showManualEntryForm = false;
                editingEntry = entry;
                editEntryTime = (float)entry.TimeSeconds;
                editEntryActionId = entry.ActionId;
                editEntryTarget = entry.Target;
                editEntryNote = entry.Note;
                pendingDeleteEntry = null;
                errorMessage = string.Empty;
            }

            ImGui.SameLine();
            if (ImGui.SmallButton($"删除##entry-del-{plan.Id}-{i}"))
            {
                showManualEntryForm = false;
                pendingDeleteEntry = entry;
                if (editingEntry == entry)
                    editingEntry = null;
            }
        }

        if (!found)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.TextColored(MutedColor, "没有匹配的减伤");
        }
        if (!located)
            lastFollowed = null;
        ImGui.EndTable();
    }

    private void DrawEditEntryPanel(MitigationPlan plan)
    {
        if (editingEntry is null)
            return;

        ImGui.Separator();
        ImGui.TextColored(OkColor, "编辑条目");

        var planLevel = ResolvePlanLevel(plan);

        ImGui.SetNextItemWidth(Scaled(140));
        ImGui.InputFloat("时间（秒）##edit-entry-time", ref editEntryTime, 0.1f, 1f, "%.2f");
        ImGui.SameLine();
        var selectorTime = float.IsNaN(editEntryTime) || float.IsInfinity(editEntryTime)
            ? 0d
            : Math.Max(0d, editEntryTime);
        ImGui.SetNextItemWidth(Scaled(210));
        DrawSkillSelector("技能", "edit-skill", ref editEntryActionId, plan, selectorTime, planLevel, editingEntry);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Scaled(115));
        DrawTargetSelector("目标", "edit-target", ref editEntryTarget);

        if (Primary("应用修改##edit-entry-apply"))
        {
            var skill = MitigationLibrary.FindById(editEntryActionId);
            var time = Math.Round((double)selectorTime, 2);
            if (skill is null)
            {
                SetError("请先选择要应用的技能。");
            }
            else if (!TimelineRules.IsSkillAvailable(plan, skill, time, planLevel, editingEntry))
            {
                SetError($"技能“{skill.Name}”在 {PlaybackService.FormatTime(time)} 处于冷却中或未达到等级要求，不能应用。");
            }
            else
            {
                editingEntry.TimeSeconds = time;
                editingEntry.ActionId = skill.ActionId;
                editingEntry.Name = skill.Name;
                editingEntry.Tags = skill.Tags;
                editingEntry.Target = editEntryTarget;
                editingEntry.Note = editEntryNote;
                if (string.IsNullOrEmpty(editingEntry.Source))
                    editingEntry.Source = TimelineEntrySource.Manual;

                plan.SortEntries();
                autoRecommendation = null;
                Config.Save();
                editingEntry = null;
                SetStatus("条目已更新。");
            }
        }

        ImGui.SameLine();
        if (ImGui.Button("取消##edit-entry-cancel"))
            editingEntry = null;

        ImGui.SetNextItemWidth(Scaled(520));
        ImGui.InputText("备注##edit-entry-note", ref editEntryNote, 256);
        ImGui.Separator();
    }

    private void DrawDeleteEntryConfirm(MitigationPlan plan)
    {
        if (pendingDeleteEntry is null)
            return;

        WrappedColored(
            $"确认删除条目 {PlaybackService.FormatTime(pendingDeleteEntry.TimeSeconds)}  {pendingDeleteEntry.Name}？",
            WarningColor);

        if (ImGui.Button("确认删除##confirm-entry-delete"))
        {
            plan.Entries.Remove(pendingDeleteEntry);
            if (editingEntry == pendingDeleteEntry)
                editingEntry = null;
            pendingDeleteEntry = null;
            autoRecommendation = null;
            Config.Save();
            SetStatus("条目已删除。");
        }

        ImGui.SameLine();
        if (ImGui.Button("取消##cancel-entry-delete"))
            pendingDeleteEntry = null;

        ImGui.Separator();
    }

    private void DrawManualAddPanel(MitigationPlan plan)
    {
        ImGui.Separator();
        ImGui.TextColored(OkColor, "手动添加条目");
        if (Playback.IsPlaying)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("取当前时间"))
                manualTime = (float)Math.Max(0, Playback.TimelineTime(plan));
        }

        var planLevel = ResolvePlanLevel(plan);

        ImGui.SetNextItemWidth(Scaled(140));
        ImGui.InputFloat("时间（秒）##manual-entry-time", ref manualTime, 0.1f, 1f, "%.2f");
        ImGui.SameLine();
        var selectorTime = float.IsNaN(manualTime) || float.IsInfinity(manualTime)
            ? 0d
            : Math.Max(0d, manualTime);
        ImGui.SetNextItemWidth(Scaled(210));
        DrawSkillSelector("技能", "manual-skill", ref manualActionId, plan, selectorTime, planLevel, null);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Scaled(115));
        DrawTargetSelector("目标", "manual-target", ref manualTarget);

        ImGui.SetNextItemWidth(Scaled(520));
        ImGui.InputText("备注##manual-entry-note", ref manualNote, 256);

        if (Primary("添加条目##manual-entry-add"))
        {
            var skill = MitigationLibrary.FindById(manualActionId);
            if (skill is null)
            {
                SetError("请先选择要添加的技能。");
            }
            else if (!TimelineRules.IsSkillAvailable(plan, skill, Math.Round((double)selectorTime, 2), planLevel, null))
            {
                SetError(
                    $"技能“{skill.Name}”在 {PlaybackService.FormatTime(selectorTime)} 处于冷却中或未达到等级要求，不能添加。");
            }
            else
            {
                var time = Math.Round((double)selectorTime, 2);
                plan.Entries.Add(new TimelineEntry
                {
                    TimeSeconds = time,
                    ActionId = skill.ActionId,
                    Name = skill.Name,
                    Tags = skill.Tags,
                    Target = manualTarget,
                    Note = manualNote.Trim(),
                    Source = TimelineEntrySource.Manual,
                });
                plan.SortEntries();
                autoRecommendation = null;
                Config.Save();
                manualNote = string.Empty;
                pendingDeleteEntry = null;
                SetStatus($"已添加条目：{skill.Name} @ {PlaybackService.FormatTime(time)}。");
            }
        }

        ImGui.SameLine();
        if (ImGui.Button("清空##manual-entry-clear"))
        {
            manualTime = 0f;
            manualActionId = 0;
            manualTarget = MitigationTarget.None;
            manualNote = string.Empty;
        }

        ImGui.Separator();
    }

    private void DrawSkillSelector(
        string label,
        string id,
        ref uint actionId,
        MitigationPlan plan,
        double timeSeconds,
        int planLevel,
        TimelineEntry? ignoreEntry = null)
    {
        var current = MitigationLibrary.FindById(actionId);
        var preview = current?.Name ?? (actionId == 0 ? "选择技能" : $"未知技能 #{actionId}");

        if (!ImGui.BeginCombo($"{label}##{id}", preview))
            return;

        var skills = TimelineRules.GetEffectiveSkills(plan.JobId, planLevel);
        if (skills.Count == 0)
            ImGui.TextColored(MutedColor, "当前职业/等级没有可用技能。");

        foreach (var skill in skills)
        {
            var selected = skill.ActionId == actionId;
            var available = TimelineRules.IsSkillAvailable(plan, skill, timeSeconds, planLevel, ignoreEntry);
            var state = available ? string.Empty : "  [冷却中]";
            var itemLabel =
                $"{skill.Name}  [{skill.Tags.ToChinese()}]  CD {FormatCooldown(skill.CooldownSeconds)}{state}##{id}-{skill.ActionId}";
            if (ImGui.Selectable(
                    itemLabel,
                    selected,
                    available ? ImGuiSelectableFlags.None : ImGuiSelectableFlags.Disabled))
            {
                actionId = skill.ActionId;
                ImGui.CloseCurrentPopup();
                break;
            }
        }

        ImGui.EndCombo();
    }

    private static readonly MitigationTarget[] EntryTargetOptions =
    {
        MitigationTarget.None,
        MitigationTarget.Self,
        MitigationTarget.Party,
        MitigationTarget.Paladin,
        MitigationTarget.Warrior,
        MitigationTarget.DarkKnight,
        MitigationTarget.Gunbreaker,
    };

    private static void DrawTargetSelector(string label, string id, ref MitigationTarget target)
    {
        if (!ImGui.BeginCombo($"{label}##{id}", target.ToChinese()))
            return;

        foreach (var option in EntryTargetOptions)
        {
            var selected = option == target;
            if (ImGui.Selectable($"{option.ToChinese()}##{id}-{option}", selected))
            {
                target = option;
                ImGui.CloseCurrentPopup();
                break;
            }
        }

        ImGui.EndCombo();
    }

    private void DrawSkillIcon(uint actionId, float size)
    {
        var skill = MitigationLibrary.FindById(actionId);
        var dimensions = new Vector2(Scaled(size));
        if (skill is not null)
        {
            var texture = Plugin.TextureProvider
                .GetFromGameIcon(new GameIconLookup(skill.IconId))
                .GetWrapOrDefault();
            if (texture is not null)
            {
                ImGui.Image(texture.Handle, dimensions);
                return;
            }
        }

        // 贴图异步加载期间仍占据同样的空间，避免技能名称移到上一列。
        var origin = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + dimensions, ImGui.GetColorU32(Surface), Scaled(4));
        var color = skill?.Tags.HasFlag(MitigationTag.PartyMitigation) == true ? Blue : OkColor;
        draw.AddCircle(origin + dimensions / 2, Scaled(size * 0.3f), ImGui.GetColorU32(color), 4, Scaled(2));
        ImGui.Dummy(dimensions);
    }

    private void DrawDeletePlanConfirm()
    {
        if (pendingDeletePlanId is null)
            return;

        var plan = Config.Plans.FirstOrDefault(p => string.Equals(p.Id, pendingDeletePlanId, StringComparison.Ordinal));
        if (plan is null)
        {
            pendingDeletePlanId = null;
            return;
        }

        ImGui.Spacing();
        WrappedColored(
            $"确认删除方案《{plan.Name}》？方案下的 {plan.Entries.Count} 个条目和 {plan.Mechanics.Count} 个机制点也会一起删除，此操作不可恢复。",
            WarningColor);

        if (ImGui.Button("确认删除##confirm-plan-delete"))
        {
            Config.Plans.Remove(plan);
            if (string.Equals(Config.ActivePlanId, plan.Id, StringComparison.Ordinal))
            {
                Config.ActivePlanId = Config.Plans.Count > 0 ? Config.Plans[0].Id : null;
                Playback.StopPreview();
            }

            Config.Save();
            pendingDeletePlanId = null;
            ClearTimelineTransientState();
            SetStatus($"已删除方案《{plan.Name}》。");
        }

        ImGui.SameLine();
        if (ImGui.Button("取消##cancel-plan-delete"))
            pendingDeletePlanId = null;

        ImGui.Separator();
    }

    private void SwitchActivePlan(MitigationPlan plan)
    {
        if (string.Equals(Config.ActivePlanId, plan.Id, StringComparison.Ordinal))
            return;

        Config.ActivePlanId = plan.Id;
        plan.LastActivatedUtc = DateTime.UtcNow;
        Config.Save();
        Playback.StopPreview();
        ClearTimelineTransientState();
        SetStatus($"已切换到方案《{plan.Name}》。");
    }

    private void CreateEmptyPlan()
    {
        var jobId = 0u;
        try
        {
            if (Plugin.PlayerState.IsLoaded)
                jobId = MitigationLibrary.NormalizeJobId(Plugin.PlayerState.ClassJob.RowId);
        }
        catch
        {
            jobId = 0;
        }

        var plan = new MitigationPlan
        {
            Name = EnsureUniquePlanName("新方案"),
            JobId = jobId,
            JobName = MitigationLibrary.GetJobName(jobId),
            ImportedAtUtc = DateTime.UtcNow,
            LastActivatedUtc = DateTime.UtcNow,
        };

        Config.Plans.Add(plan);
        Config.ActivePlanId = plan.Id;
        Config.Save();
        Playback.StopPreview();
        timelineView = 0;
        ClearTimelineTransientState();
        showPlanSettings = true;
        SetStatus($"已新建空白方案《{plan.Name}》。");
    }

    private void ClearTimelineTransientState()
    {
        observedPlanId = Config.ActivePlanId;
        entrySearch = string.Empty;
        lastFollowed = null;
        showPlanSettings = false;
        editingEntry = null;
        pendingDeleteEntry = null;
        pendingDeletePlanId = null;
        pendingDeleteMechanic = null;

        manualTime = 0f;
        manualActionId = 0;
        manualTarget = MitigationTarget.None;
        manualNote = string.Empty;
        showManualEntryForm = false;
        editEntryTarget = MitigationTarget.None;

        manualMechanicTime = 0f;
        manualMechanicName = string.Empty;
        manualMechanicKind = MechanicKind.Other;
        showManualMechanicForm = false;
        mechanicSearch = string.Empty;
        mechanicFilter = 0;

        showDutyPicker = false;
        dutySearch = string.Empty;
        lastImportWarnings = string.Empty;
        autoRecommendation = null;
        autoRecommendationPlanId = string.Empty;
        showAutoUncovered = false;
    }
}
