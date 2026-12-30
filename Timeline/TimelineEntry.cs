namespace MitTimelineCN;

public sealed class TimelineEntry
{
    /// <summary>相对战斗开始的秒数。</summary>
    public double TimeSeconds { get; set; }

    public uint ActionId { get; set; }

    public string Name { get; set; } = string.Empty;

    public MitigationTag Tags { get; set; }

    /// <summary>技能目标（支援减/团减在减伤轴里显示给谁）。</summary>
    public MitigationTarget Target { get; set; }

    public string Note { get; set; } = string.Empty;

    /// <summary>"import" 或 "manual"。</summary>
    public string Source { get; set; } = TimelineEntrySource.Import;

    public TimelineEntry Clone() => new()
    {
        TimeSeconds = TimeSeconds,
        ActionId = ActionId,
        Name = Name,
        Tags = Tags,
        Target = Target,
        Note = Note,
        Source = Source,
    };
}

public static class TimelineEntrySource
{
    public const string Import = "import";
    public const string Manual = "manual";
    public const string Auto = "auto";
}
