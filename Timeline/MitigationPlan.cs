using System;
using System.Collections.Generic;

namespace MitTimelineCN;

[Serializable]
public sealed class MitigationPlan
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public uint JobId { get; set; }

    public string JobName { get; set; } = string.Empty;

    public string ReportCode { get; set; } = string.Empty;

    public string ReportTitle { get; set; } = string.Empty;

    public int FightId { get; set; }

    public int EncounterId { get; set; }

    public string EncounterName { get; set; } = string.Empty;

    public int ReferenceActorId { get; set; }

    public string ReferencePlayerName { get; set; } = string.Empty;

    public double FightDurationSeconds { get; set; }

    /// <summary>绑定副本的 TerritoryType；0 表示未绑定。</summary>
    public uint TerritoryTypeId { get; set; }

    public string DutyName { get; set; } = string.Empty;

    /// <summary>最近一次手动或自动设为当前方案的时间，用于同副本/同职业多方案时的优先级。</summary>
    public DateTime LastActivatedUtc { get; set; }

    /// <summary>方案级额外时间偏移，与全局偏移相加。</summary>
    public double TimeOffsetSeconds { get; set; }

    public DateTime ImportedAtUtc { get; set; } = DateTime.UtcNow;

    public List<TimelineEntry> Entries { get; set; } = new();

    public List<MechanicMarker> Mechanics { get; set; } = new();

    public double MaxEntryTimeSeconds
    {
        get
        {
            var max = 0d;
            foreach (var entry in Entries)
                if (entry.TimeSeconds > max)
                    max = entry.TimeSeconds;
            return max;
        }
    }

    public void SortEntries() => Entries.Sort(static (a, b) => a.TimeSeconds.CompareTo(b.TimeSeconds));

    public void SortMechanics() => Mechanics.Sort(static (a, b) => a.TimeSeconds.CompareTo(b.TimeSeconds));
}
