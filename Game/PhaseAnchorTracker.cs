using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace MitTimelineCN;

/// <summary>
/// 监听游戏收到的 ActionEffect 包，识别阶段锚点伤害技能 ID，并在命中时把播放时间轴对齐到该锚点。
/// 锚点来自参考日志：每个 P 的第一条玩家伤害（可在 UI 里手动改选）。
/// </summary>
public sealed unsafe class PhaseAnchorTracker : IDisposable
{
    private readonly PluginConfiguration config;
    private readonly PlaybackService playback;
    private readonly IPluginLog log;
    private Hook<ActionEffectReceiveDelegate>? hook;
    private readonly ConcurrentQueue<uint> receivedAbilityIds = new();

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
        IPluginLog log)
    {
        this.config = config;
        this.playback = playback;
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
        if (!playback.ApplyPhaseAnchor(anchor.AnchorTimeSeconds, anchor.Name))
        {
            message = "当前无法校准时间轴。";
            return false;
        }

        nextAnchorIndex++;
        lastTriggeredLabel = anchor.Name;
        receivedAbilityIds.Clear();
        message = $"已手动对齐 {anchor.Name}（锚点 {anchor.AnchorAbilityName}，参考 {PlaybackService.FormatTime(anchor.AnchorTimeSeconds)}）。";
        log.Information(message);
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
            .Where(static phase => phase.Index > 0 && phase.AnchorAbilityId != 0)
            .OrderBy(static phase => phase.Index)
            .ToList();
        receivedAbilityIds.Clear();
        watchingEnabled = false;
        watchedAbilityIds = Array.Empty<uint>();
    }

    private void SetWatching(bool enabled)
    {
        if (enabled == watchingEnabled)
            return;

        watchingEnabled = enabled;
        watchedAbilityIds = enabled
            ? validAnchors.Select(static anchor => anchor.AnchorAbilityId).Distinct().ToArray()
            : Array.Empty<uint>();
    }

    private void ProcessQueue()
    {
        while (receivedAbilityIds.TryDequeue(out var abilityId))
        {
            if (nextAnchorIndex >= validAnchors.Count)
                continue;

            var anchor = validAnchors[nextAnchorIndex];
            if (anchor.AnchorAbilityId != abilityId)
            {
                log.Debug($"阶段锚点监听：收到 {abilityId}，但当前等待 {anchor.Index + 1} P 的锚点 {anchor.AnchorAbilityId}，忽略。");
                continue;
            }

            if (!playback.ApplyPhaseAnchor(anchor.AnchorTimeSeconds, anchor.Name))
                continue;

            nextAnchorIndex++;
            lastTriggeredLabel = anchor.Name;
            var message =
                $"阶段锚点命中：{anchor.Name}（{anchor.AnchorAbilityName}），时间轴对齐到 {PlaybackService.FormatTime(anchor.AnchorTimeSeconds)}。";
            log.Information(message);
        }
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
            statusText =
                $"阶段锚点：等待 {next.Name} 锚点（{next.AnchorAbilityName}，参考 {PlaybackService.FormatTime(next.AnchorTimeSeconds)}）";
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
                     .Where(static phase => phase.Index > 0 && phase.AnchorAbilityId != 0)
                     .OrderBy(static phase => phase.Index))
        {
            builder.Append(anchor.Index)
                .Append(':')
                .Append(anchor.AnchorAbilityId)
                .Append(':')
                .Append(anchor.AnchorTimeSeconds.ToString("0.00", CultureInfo.InvariantCulture))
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
}
