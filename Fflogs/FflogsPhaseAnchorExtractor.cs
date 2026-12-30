using System;
using System.Collections.Generic;
using System.Linq;

namespace MitTimelineCN;

/// <summary>
/// 从 FFLogs 的阶段切换点和伤害/敌方施放事件提取阶段锚点：
/// - 首次伤害锚点：该阶段内第一个玩家受伤事件的技能 ID（运行时监听 ActionEffect）
/// - 读条触发：该阶段内最早一次敌方读条（begincast），运行时监听 Boss 读条条
/// - 技能 ID 触发：该阶段内最早一次敌方施放（cast），运行时监听 ActionEffect
/// 读条/技能 ID 触发是附加触发，任何触发命中都能校准当前阶段。
/// </summary>
public static class FflogsPhaseAnchorExtractor
{
    public static List<PhaseAnchor> Build(
        FflogsFight fight,
        IReadOnlyList<FflogsDamageEvent> events,
        IReadOnlySet<int> playerActorIds,
        IReadOnlyDictionary<uint, string> abilityNames,
        IReadOnlyList<FflogsCastEvent>? enemyCasts = null)
    {
        var result = new List<PhaseAnchor>();
        if (playerActorIds.Count == 0)
            return result;

        var fightDuration = Math.Max(0, fight.EndTime - fight.StartTime) / 1000.0;

        // 合并同一时间点的重复 phase transition（FFLogs 有时会返回两条起点相同的记录）
        var starts = new List<double>();
        foreach (var transition in fight.PhaseTransitions.OrderBy(static t => t.StartTime))
        {
            var relative = (transition.StartTime - fight.StartTime) / 1000.0;
            if (relative < 0)
                relative = 0;

            if (starts.Count == 0 || Math.Abs(relative - starts[^1]) > 0.05)
                starts.Add(relative);
        }

        if (starts.Count == 0)
            starts.Add(0);
        else if (starts[0] > 0.05)
            starts.Insert(0, 0);

        var damageEvents = new List<FflogsDamageEvent>();
        foreach (var ev in events)
        {
            if (!string.Equals(ev.Type, "damage", StringComparison.OrdinalIgnoreCase))
                continue;
            if (ev.AbilityGameId == 0 || ev.TargetId <= 0)
                continue;
            if (!playerActorIds.Contains(ev.TargetId))
                continue;

            // 玩家自身技能造成的伤害不算 Boss 机制
            if (ev.SourceId > 0 && playerActorIds.Contains(ev.SourceId))
                continue;

            damageEvents.Add(ev);
        }

        var orderedDamageEvents = damageEvents.OrderBy(static ev => ev.Timestamp).ToList();
        var enemyCastEvents = new List<FflogsCastEvent>();
        if (enemyCasts is not null)
        {
            foreach (var ev in enemyCasts)
            {
                if (ev.AbilityGameId == 0)
                    continue;
                if (ev.SourceId > 0 && playerActorIds.Contains(ev.SourceId))
                    continue;
                if (!string.Equals(ev.Type, "begincast", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(ev.Type, "cast", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                enemyCastEvents.Add(ev);
            }

            enemyCastEvents = enemyCastEvents.OrderBy(static ev => ev.Timestamp).ToList();
        }

        for (var i = 0; i < starts.Count; i++)
        {
            var startRelative = starts[i];
            var endRelative = i + 1 < starts.Count ? starts[i + 1] : fightDuration;
            var startAbsolute = fight.StartTime + startRelative * 1000.0;
            var endAbsolute = fight.StartTime + endRelative * 1000.0;

            var candidateOrder = new List<uint>();
            var candidateMap = new Dictionary<uint, PhaseAnchorCandidate>();

            foreach (var ev in orderedDamageEvents)
            {
                if (ev.Timestamp < startAbsolute || ev.Timestamp >= endAbsolute)
                    continue;

                if (!candidateMap.TryGetValue(ev.AbilityGameId, out var candidate))
                {
                    candidate = new PhaseAnchorCandidate
                    {
                        AbilityId = ev.AbilityGameId,
                        AbilityName = GetAbilityName(ev.AbilityGameId, abilityNames),
                        FirstTimeSeconds = Math.Round((ev.Timestamp - fight.StartTime) / 1000.0, 2),
                    };
                    candidateMap[ev.AbilityGameId] = candidate;
                    candidateOrder.Add(ev.AbilityGameId);
                }

                candidate.HitCount++;
            }

            // OrderBy 是稳定排序：同一时间命中的多个技能保持日志中的先后顺序
            var candidates = candidateOrder
                .Select(id => candidateMap[id])
                .OrderBy(static candidate => candidate.FirstTimeSeconds)
                .ToList();

            var phase = new PhaseAnchor
            {
                Index = i,
                Name = $"P{i + 1}",
                StartTimeSeconds = Math.Round(startRelative, 2),
                Candidates = candidates,
                CastCandidates = BuildCastCandidates(
                    enemyCastEvents, startAbsolute, endAbsolute, fight.StartTime, "begincast", abilityNames),
                SkillIdCandidates = BuildCastCandidates(
                    enemyCastEvents, startAbsolute, endAbsolute, fight.StartTime, "cast", abilityNames),
            };

            if (candidates.Count > 0)
            {
                var first = candidates[0];
                phase.AnchorAbilityId = first.AbilityId;
                phase.AnchorAbilityName = first.AbilityName;
                phase.AnchorTimeSeconds = first.FirstTimeSeconds;
            }
            else
            {
                phase.AnchorTimeSeconds = phase.StartTimeSeconds;
            }

            // 读条触发：如果最早的读条比首次伤害更早，则自动启用。
            if (phase.CastCandidates.Count > 0
                && (phase.AnchorAbilityId == 0
                    || phase.CastCandidates[0].FirstTimeSeconds < phase.AnchorTimeSeconds - 0.05))
            {
                var cast = phase.CastCandidates[0];
                phase.CastTriggerAbilityId = cast.AbilityId;
                phase.CastTriggerAbilityName = cast.AbilityName;
                phase.CastTriggerStartTimeSeconds = cast.FirstTimeSeconds;
            }

            // 技能 ID 触发：如果最早的敌方施放比首次伤害更早，并且不是同一个技能 ID，则自动启用
            // （同一个 ID 优先使用首次伤害的命中时间，避免读条/施放完成时间与伤害时间的细微差异）。
            if (phase.SkillIdCandidates.Count > 0
                && phase.SkillIdCandidates[0].AbilityId != phase.AnchorAbilityId
                && (phase.AnchorAbilityId == 0
                    || phase.SkillIdCandidates[0].FirstTimeSeconds < phase.AnchorTimeSeconds - 0.05))
            {
                var skill = phase.SkillIdCandidates[0];
                phase.SkillIdTriggerAbilityId = skill.AbilityId;
                phase.SkillIdTriggerAbilityName = skill.AbilityName;
                phase.SkillIdTriggerTimeSeconds = skill.FirstTimeSeconds;
            }

            result.Add(phase);
        }

        return result;
    }

    private static List<PhaseAnchorCandidate> BuildCastCandidates(
        IReadOnlyList<FflogsCastEvent> orderedEvents,
        double startAbsolute,
        double endAbsolute,
        double fightStart,
        string castType,
        IReadOnlyDictionary<uint, string> abilityNames)
    {
        var order = new List<uint>();
        var map = new Dictionary<uint, PhaseAnchorCandidate>();

        foreach (var ev in orderedEvents)
        {
            if (ev.Timestamp < startAbsolute || ev.Timestamp >= endAbsolute)
                continue;
            if (!string.Equals(ev.Type, castType, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!map.TryGetValue(ev.AbilityGameId, out var candidate))
            {
                candidate = new PhaseAnchorCandidate
                {
                    AbilityId = ev.AbilityGameId,
                    AbilityName = GetAbilityName(ev.AbilityGameId, abilityNames),
                    FirstTimeSeconds = Math.Round((ev.Timestamp - fightStart) / 1000.0, 2),
                };
                map[ev.AbilityGameId] = candidate;
                order.Add(ev.AbilityGameId);
            }

            candidate.HitCount++;
        }

        return order
            .Select(id => map[id])
            .OrderBy(static candidate => candidate.FirstTimeSeconds)
            .ToList();
    }

    private static string GetAbilityName(
        uint abilityId,
        IReadOnlyDictionary<uint, string> abilityNames)
    {
        return abilityNames.TryGetValue(abilityId, out var name) && !string.IsNullOrWhiteSpace(name)
            ? name
            : $"Ability {abilityId}";
    }
}
