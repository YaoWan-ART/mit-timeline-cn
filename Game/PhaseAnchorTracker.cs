using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace MitTimelineCN;

/// <summary>
/// 监听游戏收到的 ActionEffect 包和可选中角色的读条条，识别阶段锚点：
/// - 首次伤害锚点（ActionEffect）
/// - 可选技能 ID 触发（ActionEffect）
/// - 可选读条触发（Boss 读条条）
/// 任一触发命中时把播放时间轴对齐到该触发在参考日志中的时间。
/// </summary>
public sealed unsafe class PhaseAnchorTracker : IDisposable
{
    private readonly PluginConfiguration config;
    private readonly PlaybackService playback;
    private readonly IObjectTable objectTable;
    private readonly IPluginLog log;
    private Hook<ActionEffectReceiveDelegate>? hook;
    private readonly ConcurrentQueue<uint> receivedAbilityIds = new();
    private readonly HashSet<uint> suppressedCastAbilityIds = new();

    private volatile uint[] watchedAbilityIds = Array.Empty<uint>();
    private List<PhaseAnchor> validAnchors = new();
    private string activePlanId = string.Empty;
    private string anchorSignature = string.Empty;
    private int nextAnchorIndex;
    private bool watchingEnabled;
    private string lastTriggeredLabel = string.Empty;
    private string statusText = "阶段锚点：未播放";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ActionEffectReceiveDelegate(
        uint casterEntityId,
        Character* casterPtr,
        Vector3* targetPos,
        ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects,
        GameObjectId* targetEntityIds);

    public PhaseAnchorTracker(
        PluginConfiguration config,
        PlaybackService playback,
        IGameInteropProvider gameInterop,
        IObjectTable objectTable,
        IPluginLog log)
    {
        this.config = config;
        this.playback = playback;
        this.objectTable = objectTable;
        this.log = log;

        try
        {
            hook = gameInterop.HookFromAddress<ActionEffectReceiveDelegate>(
                ActionEffectHandler.MemberFunctionPointers.Receive,
                OnActionEffect);
            hook.Enable();
            log.Information("阶段锚点伤害监听 hook 已启用。");
        }
        catch (Exception ex)
        {
            log.Error(ex, "启用阶段锚点伤害监听 hook 失败。");
            hook?.Dispose();
            hook = null;
        }
    }

    public string StatusText => statusText;

    public bool IsHookActive => hook is not null;

    public void Update()
    {
        var plan = config.GetActivePlan();
        var playing = playback.IsPlaying && !playback.IsPreviewActive;

        if (!playing || plan is null)
        {
            ClearRuntimeState();
            return;
        }

        EnsureAnchorState(plan);

        if (!plan.PhaseAnchorSyncEnabled)
        {
            SetWatching(false);
            DrainQueue();
            statusText = "阶段锚点：自动校准已关闭（/mits p 可手动对齐）";
            return;
        }

        SetWatching(true);

        if (ProcessCastTriggers())
        {
            UpdateStatus(plan);
            return;
        }

        ProcessQueue();
        UpdateStatus(plan);
    }

    /// <summary>手动对齐下一 P（/mits p）。播放中可用，不要求自动校准开启。</summary>
    public bool TryAdvanceNextAnchor(out string message)
    {
        var plan = config.GetActivePlan();
        if (plan is null)
        {
            message = "没有当前方案。";
            return false;
        }

        if (!playback.IsPlaying || playback.IsPreviewActive)
        {
            message = "请先开始战斗计时或手动计时，测试预览不支持阶段锚点。";
            return false;
        }

        EnsureAnchorState(plan);
        if (nextAnchorIndex >= validAnchors.Count)
        {
            message = validAnchors.Count == 0
                ? "当前方案没有可用的阶段锚点（P2 起才会自动校准）。"
                : "已经没有后续阶段锚点。";
            return false;
        }

        var anchor = validAnchors[nextAnchorIndex];
        var referenceTime = GetManualReferenceTime(anchor);
        if (!ApplyAnchor(anchor, referenceTime, "手动", anchor.AnchorAbilityId != 0
                ? anchor.AnchorAbilityName
                : anchor.CastTriggerAbilityId != 0
                    ? anchor.CastTriggerAbilityName
                    : anchor.SkillIdTriggerAbilityName))
        {
            message = "当前无法校准时间轴。";
            return false;
        }

        message = $"已手动对齐 {anchor.Name}（锚点 {GetPrimaryAnchorName(anchor)}，参考 {PlaybackService.FormatTime(referenceTime)}）。";
        UpdateStatus(plan);
        return true;
    }

    private void EnsureAnchorState(MitigationPlan plan)
    {
        var signature = BuildSignature(plan);
        if (string.Equals(activePlanId, plan.Id, StringComparison.Ordinal)
            && string.Equals(anchorSignature, signature, StringComparison.Ordinal))
        {
            return;
        }

        activePlanId = plan.Id;
        anchorSignature = signature;
        nextAnchorIndex = 0;
        lastTriggeredLabel = string.Empty;
        validAnchors = plan.PhaseAnchors
            .Where(static phase => phase.Index > 0 && phase.HasAnyTrigger)
            .OrderBy(static phase => phase.Index)
            .ToList();
        receivedAbilityIds.Clear();
        suppressedCastAbilityIds.Clear();
        watchingEnabled = false;
        watchedAbilityIds = Array.Empty<uint>();
    }

    private void SetWatching(bool enabled)
    {
        if (enabled == watchingEnabled)
            return;

        watchingEnabled = enabled;
        UpdateWatchedIds();
    }

    private void UpdateWatchedIds()
    {
        if (!watchingEnabled || nextAnchorIndex >= validAnchors.Count)
        {
            watchedAbilityIds = Array.Empty<uint>();
            return;
        }

        var next = validAnchors[nextAnchorIndex];
        var ids = new List<uint>(2);
        if (next.AnchorAbilityId != 0)
            ids.Add(next.AnchorAbilityId);
        if (next.SkillIdTriggerAbilityId != 0 && next.SkillIdTriggerAbilityId != next.AnchorAbilityId)
            ids.Add(next.SkillIdTriggerAbilityId);

        watchedAbilityIds = ids.ToArray();
    }

    private bool ProcessCastTriggers()
    {
        // 清理已经结束的读条抑制（防止同一读条实例连续触发下一阶段相同技能）
        if (suppressedCastAbilityIds.Count > 0)
        {
            foreach (var id in suppressedCastAbilityIds.Where(id => !IsAbilityCasting(id)).ToList())
                suppressedCastAbilityIds.Remove(id);
        }

        if (nextAnchorIndex >= validAnchors.Count)
            return false;

        var anchor = validAnchors[nextAnchorIndex];
        if (anchor.CastTriggerAbilityId == 0)
            return false;

        var castId = anchor.CastTriggerAbilityId;
        if (suppressedCastAbilityIds.Contains(castId))
            return false;

        if (!IsAbilityCasting(castId))
            return false;

        if (!ApplyAnchor(
                anchor,
                anchor.CastTriggerStartTimeSeconds,
                "读条",
                anchor.CastTriggerAbilityName))
        {
            return false;
        }

        suppressedCastAbilityIds.Add(castId);
        return true;
    }

    private bool IsAbilityCasting(uint abilityId)
    {
        foreach (var gameObject in objectTable)
        {
            if (gameObject is IBattleChara battle
                && battle.IsCasting
                && battle.CastActionId == abilityId)
            {
                return true;
            }
        }

        return false;
    }

    private void ProcessQueue()
    {
        while (receivedAbilityIds.TryDequeue(out var abilityId))
        {
            if (nextAnchorIndex >= validAnchors.Count)
                continue;

            var anchor = validAnchors[nextAnchorIndex];
            if (anchor.AnchorAbilityId == abilityId)
            {
                if (ApplyAnchor(anchor, anchor.AnchorTimeSeconds, "首次伤害", anchor.AnchorAbilityName))
                    return;
            }
            else if (anchor.SkillIdTriggerAbilityId == abilityId)
            {
                if (ApplyAnchor(
                        anchor,
                        anchor.SkillIdTriggerTimeSeconds,
                        "技能ID",
                        anchor.SkillIdTriggerAbilityName))
                {
                    return;
                }
            }
            else
            {
                log.Debug(
                    $"阶段锚点监听：收到 {abilityId}，但不是 {anchor.Name} 当前等待的首次伤害/技能ID触发。");
            }
        }
    }

    private bool ApplyAnchor(
        PhaseAnchor anchor,
        double referenceTimeSeconds,
        string triggerType,
        string triggerAbilityName)
    {
        if (!playback.ApplyPhaseAnchor(referenceTimeSeconds, $"{anchor.Name} {triggerType}"))
            return false;

        nextAnchorIndex++;
        lastTriggeredLabel = $"{anchor.Name}（{triggerType}）";
        receivedAbilityIds.Clear();
        UpdateWatchedIds();

        log.Information(
            $"阶段锚点命中（{triggerType}）：{anchor.Name}（{triggerAbilityName}），时间轴对齐到 {PlaybackService.FormatTime(referenceTimeSeconds)}。");
        return true;
    }

    private void UpdateStatus(MitigationPlan plan)
    {
        if (validAnchors.Count == 0)
        {
            statusText = plan.PhaseAnchors.Count == 0
                ? "阶段锚点：当前方案还没有阶段数据"
                : "阶段锚点：当前方案没有可用的后续锚点";
            return;
        }

        if (nextAnchorIndex < validAnchors.Count)
        {
            var next = validAnchors[nextAnchorIndex];
            var triggers = new List<string>();
            if (next.AnchorAbilityId != 0)
                triggers.Add("首次伤害");
            if (next.CastTriggerAbilityId != 0)
                triggers.Add("读条");
            if (next.SkillIdTriggerAbilityId != 0)
                triggers.Add("技能ID");

            statusText = triggers.Count == 0
                ? $"阶段锚点：等待 {next.Name} 锚点"
                : $"阶段锚点：等待 {next.Name} 锚点（{string.Join(" / ", triggers)}）";
            return;
        }

        statusText = string.IsNullOrEmpty(lastTriggeredLabel)
            ? "阶段锚点：已全部校准"
            : $"阶段锚点：已全部校准（最后 {lastTriggeredLabel}）";
    }

    private void ClearRuntimeState()
    {
        if (activePlanId.Length > 0 || validAnchors.Count > 0 || nextAnchorIndex > 0)
            log.Debug("阶段锚点状态已重置（播放停止/方案切换）。");

        activePlanId = string.Empty;
        anchorSignature = string.Empty;
        nextAnchorIndex = 0;
        lastTriggeredLabel = string.Empty;
        validAnchors.Clear();
        receivedAbilityIds.Clear();
        suppressedCastAbilityIds.Clear();
        watchingEnabled = false;
        watchedAbilityIds = Array.Empty<uint>();
        statusText = "阶段锚点：未播放";
    }

    private void OnActionEffect(
        uint casterEntityId,
        Character* casterPtr,
        Vector3* targetPos,
        ActionEffectHandler.Header* header,
        ActionEffectHandler.TargetEffects* effects,
        GameObjectId* targetEntityIds)
    {
        var current = hook;
        if (current is null)
            return;

        uint actionId = 0;
        uint spellId = 0;
        if (header is not null)
        {
            actionId = header->ActionId;
            spellId = header->SpellId;
        }

        current.Original(casterEntityId, casterPtr, targetPos, header, effects, targetEntityIds);

        try
        {
            var watched = watchedAbilityIds;
            if (watched.Length == 0)
                return;

            if (Array.IndexOf(watched, actionId) >= 0)
                receivedAbilityIds.Enqueue(actionId);
            else if (spellId != 0 && Array.IndexOf(watched, spellId) >= 0)
                receivedAbilityIds.Enqueue(spellId);
        }
        catch (Exception ex)
        {
            log.Error(ex, "处理阶段锚点伤害事件时出错。");
        }
    }

    private static string BuildSignature(MitigationPlan plan)
    {
        var builder = new StringBuilder();
        foreach (var anchor in plan.PhaseAnchors
                     .Where(static phase => phase.Index > 0 && phase.HasAnyTrigger)
                     .OrderBy(static phase => phase.Index))
        {
            builder.Append(anchor.Index)
                .Append(':')
                .Append(anchor.AnchorAbilityId)
                .Append(':')
                .Append(anchor.AnchorTimeSeconds.ToString("0.00", CultureInfo.InvariantCulture))
                .Append(':')
                .Append(anchor.CastTriggerAbilityId)
                .Append(':')
                .Append(anchor.CastTriggerStartTimeSeconds.ToString("0.00", CultureInfo.InvariantCulture))
                .Append(':')
                .Append(anchor.SkillIdTriggerAbilityId)
                .Append(':')
                .Append(anchor.SkillIdTriggerTimeSeconds.ToString("0.00", CultureInfo.InvariantCulture))
                .Append('|');
        }

        return builder.ToString();
    }

    private void DrainQueue()
    {
        while (receivedAbilityIds.TryDequeue(out _))
        {
        }
    }

    public void Dispose()
    {
        var current = hook;
        hook = null;

        if (current is null)
            return;

        try
        {
            current.Disable();
            current.Dispose();
            log.Information("阶段锚点伤害监听 hook 已释放。");
        }
        catch (Exception ex)
        {
            log.Error(ex, "释放阶段锚点伤害监听 hook 时出错。");
        }
    }

    private static double GetManualReferenceTime(PhaseAnchor anchor)
    {
        if (anchor.AnchorAbilityId != 0)
            return anchor.AnchorTimeSeconds;
        if (anchor.CastTriggerAbilityId != 0)
            return anchor.CastTriggerStartTimeSeconds;
        return anchor.SkillIdTriggerTimeSeconds;
    }

    private static string GetPrimaryAnchorName(PhaseAnchor anchor)
    {
        if (anchor.AnchorAbilityId != 0)
            return anchor.AnchorAbilityName;
        if (anchor.CastTriggerAbilityId != 0)
            return anchor.CastTriggerAbilityName;
        return anchor.SkillIdTriggerAbilityName;
    }
}
