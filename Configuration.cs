using System;
using System.Collections.Generic;
using Dalamud.Configuration;

namespace MitTimelineCN;

[Serializable]
public sealed class PluginConfiguration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    // FFLogs 国服设置
    public string FflogsBaseUrl { get; set; } = "https://cn.fflogs.com";
    public string FflogsClientId { get; set; } = string.Empty;
    public string FflogsClientSecret { get; set; } = string.Empty;
    public string LastReportInput { get; set; } = string.Empty;

    // 方案
    public List<MitigationPlan> Plans { get; set; } = new();
    public string? ActivePlanId { get; set; }

    // 高亮与自动匹配
    public bool AutoSwitchPlan { get; set; } = true;
    public bool HighlightEnabled { get; set; } = true;
    public bool HighlightOnlyInCombat { get; set; } = true;
    public float LeadSeconds { get; set; } = 5f;
    public float LingerSeconds { get; set; } = 3f;
    public float TimeOffsetSeconds { get; set; } = 0f;
    public float OutOfCombatResetSeconds { get; set; } = 60f;

    public MitigationPlan? GetActivePlan()
    {
        if (string.IsNullOrEmpty(ActivePlanId))
            return null;

        foreach (var plan in Plans)
        {
            if (string.Equals(plan.Id, ActivePlanId, StringComparison.Ordinal))
                return plan;
        }

        return null;
    }

    public void Save()
    {
        Plugin.PluginInterface.SavePluginConfig(this);
    }
}
