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
/// 监听游戏事件，按阶段启用一种校准方式：
/// - 首次伤害/伤害（ActionEffect 技能 ID）
/// - 读条（Boss 读条条）
/// - 技能 ID（ActionEffect 技能 ID）
/// - Boss 可选中（目标可选中状态从不 true 变 true）
/// 任一阶段同时只生效选中的那一种。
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

    private string targetableWatchName = string.Empty;
    private bool targetableWasTargetable;
    private bool targetableWatchInitialized;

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
            ResetTargetableWatchState();
            statusText = "阶段锚点：自动校准已关闭（/mits p 可手动对齐）";
            return;
        }

        SetWatching(true);

        if (ProcessTargetableTrigger())
        {
            UpdateStatus(plan);
            return;
        }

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
        var referenceTime = GetReferenceTime(anchor);
        if (!ApplyAnchor(anchor, referenceTime, GetModeLabel(anchor.Mode), GetPrimaryAnchorName(anchor)))
        {
            message = "当前无法校准时间轴。";
            return false;
        }

        message = $"已手动对齐 {anchor.Name}（{GetModeLabel(anchor.Mode)}：{GetPrimaryAnchorName(anchor)}，参考 {PlaybackService.FormatTime(referenceTime)}）。";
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
        ResetTargetableWatchState();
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
        switch (next.Mode)
        {
            case PhaseAnchorMode.Damage when next.AnchorAbilityId != 0:
                watchedAbilityIds = new[] { next.AnchorAbilityId };
                break;
            case PhaseAnchorMode.SkillId when next.SkillIdTriggerAbilityId != 0:
                watchedAbilityIds = new[] { next.SkillIdTriggerAbilityId };
                break;
            default:
                watchedAbilityIds = Array.Empty<uint>();
                break;
        }
    }

    private bool ProcessTargetableTrigger()
    {
        if (nextAnchorIndex >= validAnchors.Count)
            return false;

        var anchor = validAnchors[nextAnchorIndex];
        if (anchor.Mode != PhaseAnchorMode.BossTargetable
            || string.IsNullOrWhiteSpace(anchor.TargetableTargetName))
        {
            return false;
        }

        var targetName = anchor.TargetableTargetName;
        var currentlyTargetable = IsTargetable(targetName);

        if (!targetableWatchInitialized
            || !string.Equals(targetableWatchName, targetName, StringComparison.Ordinal))
        {
            targetableWatchName = targetName;
            targetableWasTargetable = currentlyTargetable;
            targetableWatchInitialized = true;
            return false;
        }

        var becameTargetable = currentlyTargetable && !targetableWasTargetable;
        targetableWasTargetable = currentlyTargetable;

        if (!becameTargetable)
            return false;

        if (!ApplyAnchor(anchor, anchor.TargetableReferenceTimeSeconds, "Boss可选中", targetName))
            return false;

        ResetTargetableWatchState();
        return true;
    }

    private bool IsTargetable(string targetName)
    {
        foreach (var gameObject in objectTable)
        {
            if (!gameObject.IsTargetable)
                continue;

            if (string.Equals(gameObject.Name.ToString().Trim(), targetName.Trim(), StringComparison.Ordinal))
                return true;
        }

        return false;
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
        if (anchor.Mode != PhaseAnchorMode.Cast || anchor.CastTriggerAbilityId == 0)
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
            if (anchor.Mode == PhaseAnchorMode.Damage && anchor.AnchorAbilityId == abilityId)
            {
                if (ApplyAnchor(anchor, anchor.AnchorTimeSeconds, "首次伤害", anchor.AnchorAbilityName))
                    return;
            }
            else if (anchor.Mode == PhaseAnchorMode.SkillId && anchor.SkillIdTriggerAbilityId == abilityId)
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
                    $"阶段锚点监听：收到 {abilityId}，但不是 {anchor.Name} 当前启用的锚点。");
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
        ResetTargetableWatchState();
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
            statusText = next.Mode == PhaseAnchorMode.BossTargetable
                ? $"阶段锚点：等待 {next.Name}（Boss可选中：{next.TargetableTargetName}）"
                : $"阶段锚点：等待 {next.Name}（{GetModeLabel(next.Mode)}）";
            return;
        }

        statusText = string.IsNullOrEmpty(lastTriggeredLabel)
            ? "阶段锚点：已全部校准"
            : $"阶段锚点：已全部校准（最后 {lastTriggeredLabel}）";
    }

    private void ResetTargetableWatchState()
    {
        targetableWatchName = string.Empty;
        targetableWasTargetable = false;
        targetableWatchInitialized = false;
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
        ResetTargetableWatchState();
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
                .Append((int)anchor.Mode)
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
                .Append(':')
                .Append(anchor.TargetableTargetName)
                .Append(':')
                .Append(anchor.TargetableReferenceTimeSeconds.ToString("0.00", CultureInfo.InvariantCulture))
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

    private static double GetReferenceTime(PhaseAnchor anchor)
    {
        return anchor.Mode switch
        {
            PhaseAnchorMode.Damage => anchor.AnchorTimeSeconds,
            PhaseAnchorMode.Cast => anchor.CastTriggerStartTimeSeconds,
            PhaseAnchorMode.SkillId => anchor.SkillIdTriggerTimeSeconds,
            PhaseAnchorMode.BossTargetable => anchor.TargetableReferenceTimeSeconds,
            _ => anchor.AnchorTimeSeconds,
        };
    }

    private static string GetModeLabel(PhaseAnchorMode mode)
    {
        return mode switch
        {
            PhaseAnchorMode.Cast => "读条",
            PhaseAnchorMode.SkillId => "技能ID",
            PhaseAnchorMode.BossTargetable => "Boss可选中",
            _ => "首次伤害",
        };
    }

    private static string GetPrimaryAnchorName(PhaseAnchor anchor)
    {
        return anchor.Mode switch
        {
            PhaseAnchorMode.Cast => anchor.CastTriggerAbilityName,
            PhaseAnchorMode.SkillId => anchor.SkillIdTriggerAbilityName,
            PhaseAnchorMode.BossTargetable => anchor.TargetableTargetName,
            _ => anchor.AnchorAbilityName,
        };
    }
}
