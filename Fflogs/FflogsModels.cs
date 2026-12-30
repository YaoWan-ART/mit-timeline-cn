using System;
using System.Collections.Generic;

namespace MitTimelineCN;

public sealed class FflogsReport
{
    public string Title { get; set; } = string.Empty;
    public List<FflogsFight> Fights { get; set; } = new();
}

public sealed class FflogsFight
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int EncounterId { get; set; }
    public double StartTime { get; set; }
    public double EndTime { get; set; }
    public bool Kill { get; set; }
    public double FightPercentage { get; set; }

    /// <summary>FFLogs 返回的阶段切换点（同一时间的重复切换会在锚点提取时合并）。</summary>
    public List<FflogsPhaseTransition> PhaseTransitions { get; set; } = new();

    public double DurationSeconds => Math.Max(0, EndTime - StartTime) / 1000.0;
}

public sealed class FflogsPhaseTransition
{
    public int Id { get; set; }
    public double StartTime { get; set; }
}

public sealed class FflogsPlayer
{
    public int ActorId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;

    public string DisplayLabel
    {
        get
        {
            var role = Role switch
            {
                "tank" => "坦克",
                "healer" => "治疗",
                "dps" => "输出",
                _ => Role,
            };
            var type = MitigationLibrary.GetJobName(MitigationLibrary.JobIdFromFflogsType(Type));
            if (type == "通用")
                type = Type;
            return $"[{role}] {Name} - {type}";
        }
    }
}

public sealed class FflogsCastEvent
{
    public double Timestamp { get; set; }
    public string Type { get; set; } = string.Empty;
    public int SourceId { get; set; }
    public int TargetId { get; set; }
    public uint AbilityGameId { get; set; }
}

public sealed class FflogsDamageEvent
{
    public double Timestamp { get; set; }
    public string Type { get; set; } = string.Empty;
    public int SourceId { get; set; }
    public int TargetId { get; set; }
    public uint AbilityGameId { get; set; }
    public double Amount { get; set; }
    public double UnmitigatedAmount { get; set; }
    public double Absorbed { get; set; }
}

public sealed class FflogsImportResult
{
    public MitigationPlan Plan { get; init; } = null!;
    public int TotalCastEvents { get; init; }
    public int MatchedEntries { get; init; }
    public int SkippedCasts { get; init; }
    public List<string> Warnings { get; init; } = new();
}

public sealed class FflogsException : Exception
{
    public FflogsException(string message) : base(message)
    {
    }

    public FflogsException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public readonly record struct FflogsReportInput(string Code, int? FightId, bool FightIsLast);

public static class FflogsInputParser
{
    public static bool TryParse(string? input, out FflogsReportInput result, out string error)
    {
        result = default;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(input))
        {
            error = "请输入 FFLogs 报告链接或报告代码。";
            return false;
        }

        var text = input.Trim();
        var code = string.Empty;

        var reportsIndex = text.IndexOf("/reports/", StringComparison.OrdinalIgnoreCase);
        if (reportsIndex >= 0)
        {
            var rest = text[(reportsIndex + "/reports/".Length)..];
            var end = 0;
            while (end < rest.Length && (char.IsLetterOrDigit(rest[end]) || rest[end] == '-'))
                end++;
            code = rest[..end];
        }
        else if (!text.Contains("://", StringComparison.Ordinal))
        {
            var end = 0;
            while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '-'))
                end++;
            if (end >= 4)
                code = text[..end];
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            error = "无法从输入中识别报告代码。请粘贴形如 https://cn.fflogs.com/reports/xxxx 的链接，或直接填报告代码。";
            return false;
        }

        int? fightId = null;
        var fightIsLast = false;
        var match = System.Text.RegularExpressions.Regex.Match(
            text, @"[#?&]fight=([^&#]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (match.Success)
        {
            var raw = match.Groups[1].Value.Trim();
            if (raw.Equals("last", StringComparison.OrdinalIgnoreCase))
            {
                fightIsLast = true;
            }
            else if (int.TryParse(raw, out var parsed) && parsed > 0)
            {
                fightId = parsed;
            }
            else
            {
                error = $"无法识别战斗编号：{raw}";
                return false;
            }
        }

        result = new FflogsReportInput(code, fightId, fightIsLast);
        return true;
    }
}
