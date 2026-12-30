using System;
using System.Diagnostics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.DutyState;
using Dalamud.Plugin.Services;

namespace MitTimelineCN;

/// <summary>
/// 战斗计时：首次进入 InCombat 时起表；副本内掉出战斗不重置；
/// 团灭/通关/换区重置；副本外脱战一段时间后重置；手动启动不自动重置。
/// </summary>
public sealed class CombatTimer : IDisposable
{
    private readonly PluginConfiguration config;
    private readonly ICondition condition;
    private readonly IClientState clientState;
    private readonly IDutyState dutyState;
    private readonly IPluginLog log;

    private readonly Stopwatch stopwatch = new();

    private bool manual;
    private bool armed = true;
    private bool wasInCombat;
    private bool wasInDuty;
    private uint lastTerritory;
    private DateTime lastUpdateUtc = DateTime.UtcNow;
    private double outOfCombatSeconds;

    public CombatTimer(
        PluginConfiguration config,
        ICondition condition,
        IClientState clientState,
        IDutyState dutyState,
        IPluginLog log)
    {
        this.config = config;
        this.condition = condition;
        this.clientState = clientState;
        this.dutyState = dutyState;
        this.log = log;

        dutyState.DutyWiped += OnDutyReset;
        dutyState.DutyCompleted += OnDutyReset;
    }

    public bool IsRunning => stopwatch.IsRunning;

    public bool IsManual => manual;

    public double ElapsedSeconds => stopwatch.Elapsed.TotalSeconds;

    public bool InCombat { get; private set; }

    public bool InDuty { get; private set; }

    public void Update()
    {
        var now = DateTime.UtcNow;
        var deltaSeconds = Math.Clamp((now - lastUpdateUtc).TotalSeconds, 0, 1.0);
        lastUpdateUtc = now;

        var inCombat = condition[ConditionFlag.InCombat];
        var inDuty = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56];
        var territory = clientState.TerritoryType;

        InCombat = inCombat;
        InDuty = inDuty;

        if (manual)
        {
            lastTerritory = territory;
            wasInCombat = inCombat;
            wasInDuty = inDuty;
            return;
        }

        if (lastTerritory == 0)
            lastTerritory = territory;
        else if (territory != lastTerritory)
        {
            lastTerritory = territory;
            log.Debug("检测到换区，战斗计时重置。");
            ResetInternal(armed: !inCombat);
        }

        if (wasInDuty && !inDuty)
        {
            log.Debug("离开副本，战斗计时重置。");
            ResetInternal(armed: !inCombat);
        }

        // 重置后若仍在战斗，则等待 InCombat 落下，再允许下一次自动起表。
        if (!armed && !inCombat)
            armed = true;

        if (inCombat && !wasInCombat && armed && !stopwatch.IsRunning)
        {
            stopwatch.Restart();
            armed = false;
            outOfCombatSeconds = 0;
            log.Debug("检测到进入战斗，战斗计时开始。");
        }

        if (stopwatch.IsRunning)
        {
            if (inCombat)
            {
                outOfCombatSeconds = 0;
            }
            else
            {
                outOfCombatSeconds += deltaSeconds;
                if (!inDuty && outOfCombatSeconds >= Math.Max(5, config.OutOfCombatResetSeconds))
                {
                    log.Debug("副本外脱战超时，战斗计时重置。");
                    ResetInternal(armed: true);
                }
            }
        }

        wasInCombat = inCombat;
        wasInDuty = inDuty;
    }

    public void StartManual()
    {
        manual = true;
        armed = false;
        outOfCombatSeconds = 0;
        lastTerritory = clientState.TerritoryType;
        wasInCombat = condition[ConditionFlag.InCombat];
        wasInDuty = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56];
        lastUpdateUtc = DateTime.UtcNow;
        stopwatch.Restart();
    }

    public void Stop()
    {
        manual = false;
        stopwatch.Reset();
        outOfCombatSeconds = 0;

        var inCombat = condition[ConditionFlag.InCombat];
        armed = !inCombat;
        wasInCombat = inCombat;
        wasInDuty = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56];
        lastTerritory = clientState.TerritoryType;
        lastUpdateUtc = DateTime.UtcNow;
    }

    public void Reset()
    {
        manual = false;
        ResetInternal(armed: !condition[ConditionFlag.InCombat]);

        wasInCombat = condition[ConditionFlag.InCombat];
        wasInDuty = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56];
        lastTerritory = clientState.TerritoryType;
    }

    public void Dispose()
    {
        dutyState.DutyWiped -= OnDutyReset;
        dutyState.DutyCompleted -= OnDutyReset;
        stopwatch.Reset();
    }

    private void OnDutyReset(IDutyStateEventArgs args)
    {
        if (manual)
            return;

        ResetInternal(armed: !condition[ConditionFlag.InCombat]);
        wasInCombat = condition[ConditionFlag.InCombat];
        wasInDuty = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56];
        lastTerritory = clientState.TerritoryType;
    }

    private void ResetInternal(bool armed)
    {
        stopwatch.Reset();
        outOfCombatSeconds = 0;
        this.armed = armed;
        lastUpdateUtc = DateTime.UtcNow;
    }
}
