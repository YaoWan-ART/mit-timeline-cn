using System;
using System.Collections.Generic;

namespace MitTimelineCN;

/// <summary>
/// 纯逻辑的副本/职业匹配：供自动切换和单元测试使用。
/// </summary>
public static class PlanMatcher
{
    /// <summary>
    /// 在当前副本的绑定方案中，优先找与当前职业完全匹配的方案；
    /// 如果当前已选方案属于候选者，则保留当前选择；否则选最近激活/导入的方案。
    /// </summary>
    public static MitigationPlan? FindBestForContext(
        IReadOnlyList<MitigationPlan> plans,
        uint territoryTypeId,
        uint jobId,
        string? activePlanId,
        out bool hasBoundPlanForDuty)
    {
        hasBoundPlanForDuty = false;
        if (territoryTypeId == 0)
            return null;

        List<MitigationPlan> exactJob = new();
        List<MitigationPlan> genericJob = new();

        foreach (var plan in plans)
        {
            if (plan.TerritoryTypeId != territoryTypeId)
                continue;

            hasBoundPlanForDuty = true;

            if (jobId != 0 && plan.JobId == jobId)
                exactJob.Add(plan);
            else if (plan.JobId == 0)
                genericJob.Add(plan);
        }

        var candidates = exactJob.Count > 0 ? exactJob : genericJob;
        if (candidates.Count == 0)
            return null;

        if (!string.IsNullOrEmpty(activePlanId))
        {
            foreach (var candidate in candidates)
            {
                if (string.Equals(candidate.Id, activePlanId, StringComparison.Ordinal))
                    return candidate;
            }
        }

        MitigationPlan? best = null;
        var bestTimestamp = DateTime.MinValue;

        foreach (var candidate in candidates)
        {
            var timestamp = candidate.LastActivatedUtc > DateTime.MinValue
                ? candidate.LastActivatedUtc
                : candidate.ImportedAtUtc;

            if (best is null || timestamp > bestTimestamp)
            {
                best = candidate;
                bestTimestamp = timestamp;
            }
        }

        return best;
    }

    /// <summary>
    /// 方案绑定副本时只在对应副本触发；方案指定职业时只在对应职业触发。
    /// 开启自动切换时，副本内必须使用绑定了当前副本的方案，避免未绑定方案误触发。
    /// </summary>
    public static bool MatchesContext(
        MitigationPlan plan,
        uint territoryTypeId,
        uint jobId,
        bool inDuty = false,
        bool requireDutyBindingInDuty = false)
    {
        if (inDuty && requireDutyBindingInDuty && plan.TerritoryTypeId == 0)
            return false;

        if (plan.TerritoryTypeId != 0 && plan.TerritoryTypeId != territoryTypeId)
            return false;

        if (plan.JobId != 0 && plan.JobId != jobId)
            return false;

        return true;
    }
}
