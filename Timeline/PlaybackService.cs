using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;

namespace MitTimelineCN;

/// <summary>
/// 负责“当前播放时间 → 当前应高亮的技能集合”。
/// 高亮数组会被 hook 线程并发读取，因此每次整体替换引用。
/// </summary>
public sealed class PlaybackService : IDisposable
{
    private readonly PluginConfiguration config;
    private readonly CombatTimer timer;
    private readonly ICondition condition;
    private readonly IClientState clientState;
    private readonly IPlayerState playerState;
    private readonly IPluginLog log;
    private readonly Stopwatch previewStopwatch = new();

    private uint[] highlightedActions = Array.Empty<uint>();
    private bool previewActive;
    private double previewStartSeconds;
    private double phaseOffsetSeconds;
    private string phaseAnchorLabel = string.Empty;
    private string lastPlanId = string.Empty;

    public PlaybackService(
        PluginConfiguration config,
        CombatTimer timer,
        ICondition condition,
        IClientState clientState,
        IPlayerState playerState,
        IPluginLog log)
    {
        this.config = config;
        this.timer = timer;
        this.condition = condition;
        this.clientState = clientState;
        this.playerState = playerState;
        this.log = log;
    }

    public bool IsPreviewActive => previewActive;

    public bool IsPlaying => previewActive || timer.IsRunning;

    public bool IsManual => !previewActive && timer.IsRunning && timer.IsManual;

    public bool IsCombatAuto => !previewActive && timer.IsRunning && !timer.IsManual;

    public double CurrentTimeSeconds { get; private set; }

    /// <summary>最近一次命中的阶段锚点名称；用于 UI 显示，不影响播放。</summary>
    public string PhaseAnchorLabel => phaseAnchorLabel;

    public bool IsActivePlanCompatible { get; private set; } = true;

    public bool IsInCombat => condition[ConditionFlag.InCombat];

    public string StatusText
    {
        get
        {
            if (previewActive)
                return $"预览播放 {FormatTime(CurrentTimeSeconds)}";
            if (timer.IsRunning)
                return $"{(timer.IsManual ? "手动计时" : "战斗计时")} {FormatTime(timer.ElapsedSeconds)}";
            return "待机";
        }
    }

    public void Update()
    {
        timer.Update();

        var plan = config.GetActivePlan();
        if (!string.Equals(lastPlanId, plan?.Id ?? string.Empty, StringComparison.Ordinal))
        {
            lastPlanId = plan?.Id ?? string.Empty;
            ResetPhaseAlignment();
        }

        var currentJobId = playerState.IsLoaded
            ? MitigationLibrary.NormalizeJobId(playerState.ClassJob.RowId)
            : 0u;
        var inDuty = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56];
        var compatible = plan is null
                         || PlanMatcher.MatchesContext(
                             plan,
                             clientState.TerritoryType,
                             currentJobId,
                             inDuty,
                             config.AutoSwitchPlan);
        IsActivePlanCompatible = compatible;

        double elapsed;
        var active = false;

        if (previewActive)
        {
            elapsed = previewStartSeconds + previewStopwatch.Elapsed.TotalSeconds;
            var previewEnd = GetPreviewEndSeconds(plan);
            if (plan is null || elapsed > previewEnd)
            {
                previewStopwatch.Reset();
                previewActive = false;
                elapsed = 0;
            }
            else
            {
                active = true;
            }
        }
        else if (timer.IsRunning)
        {
            elapsed = timer.ElapsedSeconds;
            active = true;
        }
        else
        {
            elapsed = 0;
        }

        if (!active)
        {
            CurrentTimeSeconds = 0;
            ResetPhaseAlignment();
            SetHighlights(Array.Empty<uint>());
            return;
        }

        if (previewActive)
            ResetPhaseAlignment();

        CurrentTimeSeconds = elapsed;

        if (!config.HighlightEnabled || plan is null)
        {
            SetHighlights(Array.Empty<uint>());
            return;
        }

        // 预览模式不受“仅在战斗中”限制；其余模式按配置决定。
        if (!previewActive && config.HighlightOnlyInCombat && !condition[ConditionFlag.InCombat])
        {
            SetHighlights(Array.Empty<uint>());
            return;
        }

        // 自动战斗计时必须匹配当前副本/职业；手动 /mits start 属于明确操作，不拦。
        if (!previewActive && !timer.IsManual && !compatible)
        {
            SetHighlights(Array.Empty<uint>());
            return;
        }

        var effectiveTime = TimelineTime(plan);
        HashSet<uint>? set = null;

        foreach (var entry in plan.Entries)
        {
            if (effectiveTime >= entry.TimeSeconds - config.LeadSeconds
                && effectiveTime <= entry.TimeSeconds + config.LingerSeconds)
            {
                set ??= new HashSet<uint>();
                set.Add(entry.ActionId);
            }
        }

        if (set is null || set.Count == 0)
        {
            SetHighlights(Array.Empty<uint>());
            return;
        }

        var next = new uint[set.Count];
        set.CopyTo(next);

        if (!ArraysEqual(next, Volatile.Read(ref highlightedActions)))
            Volatile.Write(ref highlightedActions, next);
    }

    /// <summary>播放游标与高亮使用相同的全局、方案和阶段偏移。</summary>
    public double TimelineTime(MitigationPlan plan)
        => IsPlaying ? CurrentTimeSeconds + config.TimeOffsetSeconds + plan.TimeOffsetSeconds + phaseOffsetSeconds : 0;

    public void SeekPreview(double timelineSeconds)
    {
        var plan = config.GetActivePlan();
        if (!previewActive || plan is null || !double.IsFinite(timelineSeconds))
            return;

        previewStartSeconds = Math.Clamp(timelineSeconds - config.TimeOffsetSeconds - plan.TimeOffsetSeconds,
            0, GetPreviewEndSeconds(plan));
        previewStopwatch.Restart();
        CurrentTimeSeconds = previewStartSeconds;
    }

    public bool StartPreview()
    {
        var plan = config.GetActivePlan();
        if (plan is null || plan.Entries.Count == 0)
            return false;

        previewStartSeconds = 0;
        previewStopwatch.Restart();
        previewActive = true;
        timer.Stop();
        CurrentTimeSeconds = 0;
        ResetPhaseAlignment();
        SetHighlights(Array.Empty<uint>());
        log.Debug("开始时间轴测试播放。");
        return true;
    }

    public void StopPreview()
    {
        previewStopwatch.Reset();
        previewActive = false;
        CurrentTimeSeconds = 0;
        ResetPhaseAlignment();
        SetHighlights(Array.Empty<uint>());
    }

    public void StartManual()
    {
        StopPreview();
        ResetPhaseAlignment();
        timer.StartManual();
    }

    public void Stop()
    {
        StopPreview();
        timer.Stop();
        CurrentTimeSeconds = 0;
        ResetPhaseAlignment();
        SetHighlights(Array.Empty<uint>());
    }

    public void Reset()
    {
        StopPreview();
        timer.Reset();
        CurrentTimeSeconds = 0;
        ResetPhaseAlignment();
        SetHighlights(Array.Empty<uint>());
    }

    /// <summary>
    /// 命中阶段伤害锚点时，把当前时间轴对齐到该锚点在参考日志中的时间。
    /// 只影响本次战斗的播放偏移，不改变方案数据。
    /// </summary>
    public bool ApplyPhaseAnchor(double referenceTimeSeconds, string label)
    {
        if (previewActive || !timer.IsRunning)
            return false;

        var plan = config.GetActivePlan();
        var offsets = config.TimeOffsetSeconds + (plan?.TimeOffsetSeconds ?? 0);
        phaseOffsetSeconds = referenceTimeSeconds - (timer.ElapsedSeconds + offsets);
        phaseAnchorLabel = label;
        log.Debug(
            $"阶段锚点校准：{label} → {FormatTime(referenceTimeSeconds)}，偏移 {phaseOffsetSeconds:0.00}s。");
        return true;
    }

    public void ResetPhaseAlignment()
    {
        phaseOffsetSeconds = 0;
        phaseAnchorLabel = string.Empty;
    }

    /// <summary>供原生高亮 hook 调用：只读、无锁。</summary>
    public bool IsActionHighlighted(uint actionId)
        => Array.IndexOf(Volatile.Read(ref highlightedActions), actionId) >= 0;

    public uint[] GetHighlightedActionsSnapshot()
        => Volatile.Read(ref highlightedActions);

    public void Dispose()
    {
        StopPreview();
        SetHighlights(Array.Empty<uint>());
        previewStopwatch.Reset();
    }

    private double GetPreviewEndSeconds(MitigationPlan? plan)
    {
        if (plan is null)
            return 0;

        return TimelineDuration(plan) + Math.Max(0, -config.TimeOffsetSeconds - plan.TimeOffsetSeconds) + config.LingerSeconds + 2;
    }

    public static double TimelineDuration(MitigationPlan plan)
    {
        var end = Math.Max(plan.FightDurationSeconds, plan.MaxEntryTimeSeconds);
        foreach (var mechanic in plan.Mechanics)
            end = Math.Max(end, mechanic.TimeSeconds);
        return end;
    }

    private void SetHighlights(uint[] next)
    {
        if (!ArraysEqual(next, Volatile.Read(ref highlightedActions)))
            Volatile.Write(ref highlightedActions, next);
    }

    private static bool ArraysEqual(uint[] a, uint[] b)
    {
        if (ReferenceEquals(a, b))
            return true;
        if (a.Length != b.Length)
            return false;

        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i])
                return false;
        }

        return true;
    }

    public static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
            seconds = 0;

        var span = TimeSpan.FromSeconds(seconds);
        return $"{(int)span.TotalMinutes}:{span.Seconds:00}.{span.Milliseconds / 100}";
    }
}
