using System;
using System.Collections.Generic;
using System.Linq;

namespace MitTimelineCN;

/// <summary>
/// 从 FFLogs 的 phaseTransitions 和 DamageTaken 提取每个阶段的伤害锚点：
/// 默认取该阶段内第一个“玩家受伤”事件的技能 ID，同时保留该阶段所有伤害技能供手动改选。
/// </summary>
public static class FflogsPhaseAnchorExtractor
{
    public static List<PhaseAnchor> Build(
        FflogsFight fight,
        IReadOnlyList<FflogsDamageEvent> events,
        IReadOnlySet<int> playerActorIds,
        IReadOnlyDictionary<uint, string> abilityNames)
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

        var orderedEvents = damageEvents.OrderBy(static ev => ev.Timestamp).ToList();

        for (var i = 0; i < starts.Count; i++)
        {
            var startRelative = starts[i];
            var endRelative = i + 1 < starts.Count ? starts[i + 1] : fightDuration;
            var startAbsolute = fight.StartTime + startRelative * 1000.0;
            var endAbsolute = fight.StartTime + endRelative * 1000.0;

            var candidateOrder = new List<uint>();
            var candidateMap = new Dictionary<uint, PhaseAnchorCandidate>();

            foreach (var ev in orderedEvents)
            {
                if (ev.Timestamp < startAbsolute || ev.Timestamp >= endAbsolute)
                    continue;

                if (!candidateMap.TryGetValue(ev.AbilityGameId, out var candidate))
                {
                    abilityNames.TryGetValue(ev.AbilityGameId, out var name);
                    candidate = new PhaseAnchorCandidate
                    {
                        AbilityId = ev.AbilityGameId,
                        AbilityName = string.IsNullOrWhiteSpace(name) ? $"Ability {ev.AbilityGameId}" : name,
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

            result.Add(phase);
        }

        return result;
    }
}
