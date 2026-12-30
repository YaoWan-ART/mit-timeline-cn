using System;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;

namespace MitTimelineCN;

/// <summary>
/// 进入副本/切换职业时，按“当前副本 + 当前职业”自动切换当前方案。
/// 同一副本/职业下用户手动选择的方案不会被每帧覆盖，只在上下文变化时重新匹配。
/// </summary>
public sealed class PlanAutoSelector
{
    private readonly PluginConfiguration config;
    private readonly ICondition condition;
    private readonly IClientState clientState;
    private readonly IPlayerState playerState;
    private readonly IChatGui chatGui;
    private readonly IPluginLog log;

    private bool initialized;
    private bool lastInDuty;
    private uint lastTerritory;
    private uint lastJobId;

    public PlanAutoSelector(
        PluginConfiguration config,
        ICondition condition,
        IClientState clientState,
        IPlayerState playerState,
        IChatGui chatGui,
        IPluginLog log)
    {
        this.config = config;
        this.condition = condition;
        this.clientState = clientState;
        this.playerState = playerState;
        this.chatGui = chatGui;
        this.log = log;
    }

    public void Update()
    {
        if (!playerState.IsLoaded)
        {
            initialized = false;
            return;
        }

        var inDuty = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56];
        var territory = inDuty ? clientState.TerritoryType : 0u;
        var jobId = MitigationLibrary.NormalizeJobId(playerState.ClassJob.RowId);

        if (!initialized)
        {
            initialized = true;
            lastInDuty = inDuty;
            lastTerritory = territory;
            lastJobId = jobId;

            if (config.AutoSwitchPlan && inDuty)
                TryAutoSwitch(territory, jobId, announce: true);

            return;
        }

        var changed = inDuty != lastInDuty || territory != lastTerritory || jobId != lastJobId;
        lastInDuty = inDuty;
        lastTerritory = territory;
        lastJobId = jobId;

        if (!changed || !config.AutoSwitchPlan || !inDuty)
            return;

        TryAutoSwitch(territory, jobId, announce: true);
    }

    private void TryAutoSwitch(uint territoryTypeId, uint jobId, bool announce)
    {
        if (territoryTypeId == 0)
            return;

        var best = PlanMatcher.FindBestForContext(
            config.Plans,
            territoryTypeId,
            jobId,
            config.ActivePlanId,
            out var hasBoundPlanForDuty);

        if (best is null)
        {
            if (announce && hasBoundPlanForDuty)
            {
                var jobName = jobId == 0 ? "当前职业" : MitigationLibrary.GetJobName(jobId);
                Print($"当前副本有已绑定的方案，但没有匹配 {jobName} 的方案；本场不会高亮。");
            }

            return;
        }

        var active = config.GetActivePlan();
        if (active is not null && string.Equals(active.Id, best.Id, StringComparison.Ordinal))
            return;

        config.ActivePlanId = best.Id;
        best.LastActivatedUtc = DateTime.UtcNow;
        config.Save();

        log.Information($"自动切换方案：{best.Name}");
        if (announce)
            Print($"已自动切换方案：{best.Name}");
    }

    private void Print(string message)
    {
        chatGui.Print($"[药丸减伤] {message}");
    }
}
