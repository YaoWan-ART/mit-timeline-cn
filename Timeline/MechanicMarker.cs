using System;

namespace MitTimelineCN;

public enum MechanicKind
{
    Other = 0,
    Raidwide = 1,
    Tankbuster = 2,
}

public static class MechanicKindExtensions
{
    public static string ToChinese(this MechanicKind kind) => kind switch
    {
        MechanicKind.Raidwide => "团伤",
        MechanicKind.Tankbuster => "死刑",
        _ => "机制",
    };
}

public static class MechanicMarkerSource
{
    public const string Import = "import";
    public const string Manual = "manual";
}

public sealed class MechanicMarker
{
    /// <summary>伤害命中时间（相对战斗开始秒数）。</summary>
    public double TimeSeconds { get; set; }

    public string Name { get; set; } = string.Empty;

    public MechanicKind Kind { get; set; }

    /// <summary>"import" 或 "manual"。</summary>
    public string Source { get; set; } = MechanicMarkerSource.Import;

    public uint AbilityGameId { get; set; }

    /// <summary>该机制实际命中的玩家 actor id（来自 FFLogs，手动机制为空）。</summary>
    public List<int> TargetActorIds { get; set; } = new();

    public int TargetCount { get; set; }

    /// <summary>该机制里单次最高伤害（用于优先推荐与识别大伤害）。</summary>
    public double MaxDamage { get; set; }

    public double TotalDamage { get; set; }

    public MechanicMarker Clone() => new()
    {
        TimeSeconds = TimeSeconds,
        Name = Name,
        Kind = Kind,
        Source = Source,
        AbilityGameId = AbilityGameId,
        TargetActorIds = new List<int>(TargetActorIds),
        TargetCount = TargetCount,
        MaxDamage = MaxDamage,
        TotalDamage = TotalDamage,
    };
}
