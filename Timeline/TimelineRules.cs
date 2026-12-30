using System;
using System.Collections.Generic;
using System.Linq;

namespace MitTimelineCN;

public enum TankbusterTargetRelation
{
    Unknown = 0,
    Self = 1,
    Ally = 2,
}

/// <summary>
/// 减伤时间轴的通用约束：升级技能按等级只保留当前形态、冷却/充能冲突检查、目标归属判断。
/// </summary>
public static class TimelineRules
{
    public const int DefaultMaxLevel = 100;

    public static uint GetCooldownGroup(MitigationSkill skill)
        => skill.CooldownGroup > 0 ? (uint)skill.CooldownGroup : skill.ActionId;

    /// <summary>
    /// 返回指定职业/等级下实际可用的技能：
    /// 每个升级组只保留等级允许的最高形态（例如 90 级用预警，92 级后用极致防御）。
    /// </summary>
    public static List<MitigationSkill> GetEffectiveSkills(uint jobId, int level)
    {
        if (level <= 0)
            level = DefaultMaxLevel;

        var all = MitigationLibrary.GetSkillsForJob(jobId);
        var selected = new Dictionary<uint, MitigationSkill>();
        var firstIndex = new Dictionary<uint, int>();

        for (var i = 0; i < all.Count; i++)
        {
            var skill = all[i];
            if (skill.Level > level)
                continue;

            var group = GetCooldownGroup(skill);
            if (!firstIndex.ContainsKey(group))
                firstIndex[group] = i;

            if (!selected.TryGetValue(group, out var existing)
                || skill.Level > existing.Level
                || (skill.Level == existing.Level && skill.ActionId > existing.ActionId))
            {
                selected[group] = skill;
            }
        }

        return selected.Values
            .OrderBy(skill => firstIndex[GetCooldownGroup(skill)])
            .ToList();
    }

    /// <summary>
    /// 判断在指定时间点能否使用该技能。
    /// 会同时检查它前面和后面已有的同冷却组/同充能技能条目；编辑条目时用 ignoreEntry 排除自身。
    /// </summary>
    public static bool IsSkillAvailable(
        MitigationPlan plan,
        MitigationSkill skill,
        double timeSeconds,
        int planLevel,
        TimelineEntry? ignoreEntry = null)
    {
        if (planLevel <= 0)
            planLevel = DefaultMaxLevel;
        if (skill.Level > planLevel)
            return false;

        var cooldown = skill.CooldownSeconds;
        if (cooldown <= 0.01f)
            return true;

        var charges = Math.Max(1, skill.Charges);
        var group = GetCooldownGroup(skill);
        var times = new List<double>();

        foreach (var entry in plan.Entries)
        {
            if (ignoreEntry is not null && ReferenceEquals(entry, ignoreEntry))
                continue;

            var existingSkill = MitigationLibrary.FindById(entry.ActionId);
            if (existingSkill is null || GetCooldownGroup(existingSkill) != group)
                continue;

            times.Add(entry.TimeSeconds);
        }

        times.Add(timeSeconds);
        times.Sort();
        return HasCooldownCapacity(times, charges, cooldown);
    }

    /// <summary>
    /// 固定冷却 + 充能次数是否允许这组使用时间。times 必须按时间升序。
    /// 规则：任意长度为 cooldown 的半开区间 [t, t+cooldown) 内使用次数不能超过 charges。
    /// </summary>
    public static bool HasCooldownCapacity(IReadOnlyList<double> times, int charges, double cooldown)
    {
        if (times.Count == 0 || cooldown <= 0.01)
            return true;

        charges = Math.Max(1, charges);
        for (var i = 0; i < times.Count; i++)
        {
            var count = 0;
            for (var j = i; j < times.Count; j++)
            {
                if (times[j] - times[i] >= cooldown - 1e-4)
                    break;

                count++;
                if (count > charges)
                    return false;
            }
        }

        return true;
    }

    public static TankbusterTargetRelation GetTankbusterRelation(MitigationPlan plan, MechanicMarker mechanic)
    {
        if (plan.ReferenceActorId == 0 || mechanic.TargetActorIds.Count == 0)
            return TankbusterTargetRelation.Unknown;

        return mechanic.TargetActorIds.Contains(plan.ReferenceActorId)
            ? TankbusterTargetRelation.Self
            : TankbusterTargetRelation.Ally;
    }

    public static string DescribeTarget(MitigationPlan plan, MechanicMarker mechanic)
    {
        if (mechanic.Kind == MechanicKind.Raidwide)
            return mechanic.TargetCount > 0 ? $"{mechanic.TargetCount} 人" : "多人";

        var relation = GetTankbusterRelation(plan, mechanic);
        var coTankTarget = MitigationTargetExtensions.FromJobId(plan.CoTankJobId);
        var hasCoTankTarget = coTankTarget.IsTankJobTarget();
        var coTankName = hasCoTankTarget ? coTankTarget.ToChinese() : string.Empty;
        return relation switch
        {
            TankbusterTargetRelation.Self => mechanic.TargetCount > 1 && hasCoTankTarget
                ? $"自己 + {coTankName}"
                : "自己",
            TankbusterTargetRelation.Ally => hasCoTankTarget ? coTankName : "目标未知",
            _ => "目标未知",
        };
    }
}
