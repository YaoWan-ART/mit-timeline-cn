using System;
using System.Collections.Generic;
using System.Linq;

namespace MitTimelineCN;

public static class FflogsImporter
{
    public static FflogsImportResult BuildPlan(
        string reportCode,
        FflogsReport report,
        FflogsFight fight,
        FflogsPlayer player,
        IReadOnlyList<FflogsCastEvent> events,
        IReadOnlyDictionary<uint, string> abilityNames,
        IReadOnlyDictionary<int, uint>? actorJobIds = null,
        uint coTankJobId = 0)
    {
        var warnings = new List<string>();
        var warningSet = new HashSet<string>(StringComparer.Ordinal);
        var jobId = MitigationLibrary.JobIdFromFflogsType(player.Type);
        var jobName = MitigationLibrary.GetJobName(jobId);

        if (player.ActorId <= 0)
            AddWarning("未能确定参考玩家的 actor id，无法过滤该玩家的施放事件。");

        var playerEvents = events
            .Where(ev => ev.SourceId == player.ActorId)
            .OrderBy(ev => ev.Timestamp)
            .ToList();

        var castEvents = playerEvents
            .Where(ev => ev.Type.Equals("cast", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (castEvents.Count == 0 && playerEvents.Count > 0)
        {
            castEvents = playerEvents
                .Where(ev => !ev.Type.Equals("begincast", StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        if (castEvents.Count == 0 && playerEvents.Count > 0)
        {
            castEvents = playerEvents
                .Where(ev => ev.Type.Equals("begincast", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (castEvents.Count > 0)
                AddWarning("报告中只有读条开始（begincast）事件，已按读条开始时间导入。");
        }

        if (castEvents.Count == 0)
            AddWarning($"没有找到参考玩家（actor id={player.ActorId}）的施放事件，请确认玩家和战斗是否选择正确。");

        var entries = new List<TimelineEntry>();
        var lastTimeByAction = new Dictionary<uint, double>();

        foreach (var ev in castEvents)
        {
            var skill = MitigationLibrary.FindById(ev.AbilityGameId);
            string? matchedName = null;

            if (skill is null
                && abilityNames.TryGetValue(ev.AbilityGameId, out var abilityName)
                && !string.IsNullOrWhiteSpace(abilityName))
            {
                skill = MitigationLibrary.FindByName(abilityName);
                if (skill is not null)
                    matchedName = abilityName;
            }

            if (skill is null)
                continue;

            if (jobId != 0 && skill.JobId != 0 && skill.JobId != jobId)
                continue;

            var timeSeconds = (ev.Timestamp - fight.StartTime) / 1000.0;
            if (timeSeconds < -0.25)
                continue;

            timeSeconds = Math.Max(0, Math.Round(timeSeconds, 2));

            if (lastTimeByAction.TryGetValue(skill.ActionId, out var lastTime)
                && Math.Abs(timeSeconds - lastTime) <= 0.5)
            {
                continue;
            }

            lastTimeByAction[skill.ActionId] = timeSeconds;

            if (matchedName is not null)
            {
                var warning = $"报告技能 ID {ev.AbilityGameId}（{matchedName}）与本地库 ID 不一致，已按名称匹配为 {skill.Name}（本地 ID {skill.ActionId}）。";
                AddWarning(warning);
            }

            entries.Add(new TimelineEntry
            {
                TimeSeconds = timeSeconds,
                ActionId = skill.ActionId,
                Name = skill.Name,
                Tags = skill.Tags,
                Target = InferTarget(skill, ev.TargetId, player.ActorId, actorJobIds),
                Note = matchedName is null ? string.Empty : $"FFLogs 原始技能 ID：{ev.AbilityGameId}",
                Source = TimelineEntrySource.Import,
            });
        }

        entries.Sort(static (a, b) => a.TimeSeconds.CompareTo(b.TimeSeconds));

        var fightName = string.IsNullOrWhiteSpace(fight.Name) ? $"Fight {fight.Id}" : fight.Name;
        if (string.IsNullOrWhiteSpace(jobName) || jobName == "通用")
            jobName = player.Type.Length > 0 ? player.Type : "通用";

        var plan = new MitigationPlan
        {
            Name = $"{fightName} - {player.Name} ({jobName})",
            JobId = jobId,
            JobName = jobName,
            ReportCode = reportCode,
            ReportTitle = report.Title,
            FightId = fight.Id,
            EncounterId = fight.EncounterId,
            EncounterName = fightName,
            ReferenceActorId = player.ActorId,
            ReferencePlayerName = player.Name,
            CoTankJobId = coTankJobId,
            FightDurationSeconds = fight.DurationSeconds,
            TimeOffsetSeconds = 0,
            ImportedAtUtc = DateTime.UtcNow,
            Entries = entries,
        };

        return new FflogsImportResult
        {
            Plan = plan,
            TotalCastEvents = castEvents.Count,
            MatchedEntries = entries.Count,
            SkippedCasts = Math.Max(0, castEvents.Count - entries.Count),
            Warnings = warnings,
        };

        void AddWarning(string message)
        {
            if (warningSet.Add(message))
                warnings.Add(message);
        }
    }

    private static MitigationTarget InferTarget(
        MitigationSkill skill,
        int targetActorId,
        int referenceActorId,
        IReadOnlyDictionary<int, uint>? actorJobIds)
    {
        if (skill.Tags.HasFlag(MitigationTag.PartyMitigation))
            return MitigationTarget.Party;

        if (referenceActorId > 0 && targetActorId == referenceActorId)
            return MitigationTarget.Self;

        if (targetActorId > 0
            && actorJobIds is not null
            && actorJobIds.TryGetValue(targetActorId, out var targetJobId))
        {
            var jobTarget = MitigationTargetExtensions.FromJobId(targetJobId);
            if (jobTarget.IsTankJobTarget())
                return jobTarget;
        }

        if (skill.CanUseOnSelf && !skill.CanUseOnAlly)
            return MitigationTarget.Self;

        return MitigationTarget.None;
    }
}
