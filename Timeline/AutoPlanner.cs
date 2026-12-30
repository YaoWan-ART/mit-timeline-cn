using System;
using System.Collections.Generic;
using System.Linq;

namespace MitTimelineCN;

public enum AutoRecommendationCategory
{
    Party = 0,
    Self = 1,
    AllySupport = 2,
}

public sealed class AutoRecommendation
{
    public double TimeSeconds { get; init; }
    public uint ActionId { get; init; }
    public string SkillName { get; init; } = string.Empty;
    public MitigationTag Tags { get; init; }
    public AutoRecommendationCategory Category { get; init; }
    public MitigationTarget Target { get; init; }
    public string MechanicName { get; init; } = string.Empty;
    public string TargetNote { get; init; } = string.Empty;
}

public sealed class AutoUncoveredMechanic
{
    public double TimeSeconds { get; init; }
    public string Name { get; init; } = string.Empty;
    public MechanicKind Kind { get; init; }
    public string Reason { get; init; } = string.Empty;
}

public sealed class AutoPlanResult
{
    public List<AutoRecommendation> Suggestions { get; init; } = new();
    public List<AutoUncoveredMechanic> Uncovered { get; init; } = new();
    public int RaidwideMechanicCount { get; init; }
    public int TankbusterMechanicCount { get; init; }
    public int PartySuggestionCount { get; init; }
    public int SelfSuggestionCount { get; init; }
    public int SupportSuggestionCount { get; init; }
    public int UnknownTargetTankbusterCount { get; init; }
    public int PlanLevel { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
}

/// <summary>
/// 本地确定性自动推荐：不使用模型、不联网。
/// - 团伤 → 团队减伤（雪仇/幕帘/摆脱/暗布/光之心等）
/// - 死刑命中自己 → 自身减伤
/// - 死刑只命中搭档 → 可对队友使用的支援减（不把团减当支援减）
/// 冷却、充能、等级升级形态、目标归属全部参与过滤。
/// </summary>
public static class AutoPlanner
{
    private const string TargetUnknownReason = "目标未知（请刷新机制获取受击目标）";

    public static AutoPlanResult Build(
        MitigationPlan plan,
        int planLevel,
        bool allowInvulnerability,
        bool ignoreExistingEntries)
    {
        if (planLevel <= 0)
            planLevel = TimelineRules.DefaultMaxLevel;

        if (plan.JobId == 0)
        {
            return new AutoPlanResult
            {
                PlanLevel = planLevel,
                ErrorMessage = "方案没有设置职业，无法自动推荐。",
            };
        }

        if (plan.Mechanics.Count == 0)
        {
            return new AutoPlanResult
            {
                PlanLevel = planLevel,
                ErrorMessage = "方案没有机制点，请先导入或刷新机制。",
            };
        }

        var effectiveSkills = TimelineRules.GetEffectiveSkills(plan.JobId, planLevel);
        var partySkills = effectiveSkills
            .Where(skill => skill.Tags.HasFlag(MitigationTag.PartyMitigation))
            .OrderBy(skill => skill.CooldownSeconds)
            .ThenBy(skill => skill.ActionId)
            .ToList();

        var selfSkills = effectiveSkills
            .Where(skill => skill.CanUseOnSelf
                            && !skill.Tags.HasFlag(MitigationTag.PartyMitigation)
                            && (allowInvulnerability || !skill.Tags.HasFlag(MitigationTag.Invulnerability)))
            .OrderBy(skill => skill.CooldownSeconds)
            .ThenBy(skill => skill.ActionId)
            .ToList();

        var supportSkills = effectiveSkills
            .Where(skill => skill.CanUseOnAlly && !skill.Tags.HasFlag(MitigationTag.PartyMitigation))
            .OrderBy(skill => skill.CooldownSeconds)
            .ThenBy(skill => skill.ActionId)
            .ToList();

        var tracker = new UsageTracker();
        if (!ignoreExistingEntries)
        {
            foreach (var entry in plan.Entries)
            {
                if (entry.Source == TimelineEntrySource.Auto)
                    continue;

                var existingSkill = MitigationLibrary.FindById(entry.ActionId);
                if (existingSkill is not null)
                    tracker.Add(existingSkill, entry.TimeSeconds);
            }
        }

        var raidwides = new List<MechanicMarker>();
        var tankbusters = new List<MechanicMarker>();
        foreach (var mechanic in plan.Mechanics)
        {
            if (mechanic.Kind == MechanicKind.Raidwide)
                raidwides.Add(mechanic);
            else if (mechanic.Kind == MechanicKind.Tankbuster)
                tankbusters.Add(mechanic);
        }

        // 先处理伤害更高/更关键的机制，把稀缺冷却留给它们
        raidwides.Sort(static (a, b) =>
        {
            var compare = b.TotalDamage.CompareTo(a.TotalDamage);
            return compare != 0 ? compare : a.TimeSeconds.CompareTo(b.TimeSeconds);
        });
        tankbusters.Sort(static (a, b) =>
        {
            var compare = b.MaxDamage.CompareTo(a.MaxDamage);
            return compare != 0 ? compare : a.TimeSeconds.CompareTo(b.TimeSeconds);
        });

        var suggestions = new List<AutoRecommendation>();
        var uncovered = new List<AutoUncoveredMechanic>();
        var unknownTargetCount = 0;

        foreach (var mechanic in raidwides)
        {
            var chosen = partySkills.FirstOrDefault(skill => tracker.CanUse(skill, mechanic.TimeSeconds));
            if (chosen is null)
            {
                uncovered.Add(new AutoUncoveredMechanic
                {
                    TimeSeconds = mechanic.TimeSeconds,
                    Name = mechanic.Name,
                    Kind = mechanic.Kind,
                    Reason = partySkills.Count == 0 ? "当前职业没有可用的团减技能" : "团减技能都在冷却/等级不够",
                });
                continue;
            }

            tracker.Add(chosen, mechanic.TimeSeconds);
            suggestions.Add(new AutoRecommendation
            {
                TimeSeconds = mechanic.TimeSeconds,
                ActionId = chosen.ActionId,
                SkillName = chosen.Name,
                Tags = chosen.Tags,
                Category = AutoRecommendationCategory.Party,
                Target = MitigationTarget.Party,
                MechanicName = mechanic.Name,
                TargetNote = "全队",
            });
        }

        foreach (var mechanic in tankbusters)
        {
            var relation = TimelineRules.GetTankbusterRelation(plan, mechanic);
            if (relation == TankbusterTargetRelation.Unknown)
            {
                unknownTargetCount++;
                uncovered.Add(new AutoUncoveredMechanic
                {
                    TimeSeconds = mechanic.TimeSeconds,
                    Name = mechanic.Name,
                    Kind = mechanic.Kind,
                    Reason = TargetUnknownReason,
                });
                continue;
            }

            var isSelf = relation == TankbusterTargetRelation.Self;
            var candidates = isSelf ? selfSkills : supportSkills;
            var chosen = candidates.FirstOrDefault(skill => tracker.CanUse(skill, mechanic.TimeSeconds));
            if (chosen is null)
            {
                string reason;
                if (isSelf)
                {
                    reason = selfSkills.Count == 0
                        ? "当前职业没有可用的自身减伤"
                        : "自身减伤都在冷却/等级不够";
                }
                else
                {
                    reason = supportSkills.Count == 0
                        ? "当前职业没有可对队友使用的支援减"
                        : "支援减都在冷却/等级不够";
                }

                uncovered.Add(new AutoUncoveredMechanic
                {
                    TimeSeconds = mechanic.TimeSeconds,
                    Name = mechanic.Name,
                    Kind = mechanic.Kind,
                    Reason = reason,
                });
                continue;
            }

            tracker.Add(chosen, mechanic.TimeSeconds);

            var coTankTarget = MitigationTargetExtensions.FromJobId(plan.CoTankJobId);
            var hasCoTankTarget = coTankTarget.IsTankJobTarget();
            var coTankName = hasCoTankTarget ? coTankTarget.ToChinese() : "无";
            var targetNote = isSelf
                ? (mechanic.TargetCount > 1 && hasCoTankTarget ? $"自己 + {coTankName}" : "自己")
                : coTankName;

            suggestions.Add(new AutoRecommendation
            {
                TimeSeconds = mechanic.TimeSeconds,
                ActionId = chosen.ActionId,
                SkillName = chosen.Name,
                Tags = chosen.Tags,
                Category = isSelf ? AutoRecommendationCategory.Self : AutoRecommendationCategory.AllySupport,
                Target = isSelf ? MitigationTarget.Self : coTankTarget,
                MechanicName = mechanic.Name,
                TargetNote = targetNote,
            });
        }

        suggestions.Sort(static (a, b) =>
        {
            var compare = a.TimeSeconds.CompareTo(b.TimeSeconds);
            if (compare != 0)
                return compare;
            compare = a.Category.CompareTo(b.Category);
            return compare != 0 ? compare : a.ActionId.CompareTo(b.ActionId);
        });
        uncovered.Sort(static (a, b) => a.TimeSeconds.CompareTo(b.TimeSeconds));

        return new AutoPlanResult
        {
            Suggestions = suggestions,
            Uncovered = uncovered,
            RaidwideMechanicCount = raidwides.Count,
            TankbusterMechanicCount = tankbusters.Count,
            PartySuggestionCount = suggestions.Count(s => s.Category == AutoRecommendationCategory.Party),
            SelfSuggestionCount = suggestions.Count(s => s.Category == AutoRecommendationCategory.Self),
            SupportSuggestionCount = suggestions.Count(s => s.Category == AutoRecommendationCategory.AllySupport),
            UnknownTargetTankbusterCount = unknownTargetCount,
            PlanLevel = planLevel,
        };
    }

    private sealed class UsageTracker
    {
        private readonly Dictionary<uint, List<double>> usageByGroup = new();

        public void Add(MitigationSkill skill, double timeSeconds)
        {
            var group = TimelineRules.GetCooldownGroup(skill);
            if (!usageByGroup.TryGetValue(group, out var list))
            {
                list = new List<double>();
                usageByGroup[group] = list;
            }

            list.Add(timeSeconds);
            list.Sort();
        }

        public bool CanUse(MitigationSkill skill, double timeSeconds)
        {
            var group = TimelineRules.GetCooldownGroup(skill);
            if (!usageByGroup.TryGetValue(group, out var existing))
                return true;

            var times = new List<double>(existing) { timeSeconds };
            times.Sort();
            return TimelineRules.HasCooldownCapacity(
                times,
                Math.Max(1, skill.Charges),
                skill.CooldownSeconds);
        }
    }
}
