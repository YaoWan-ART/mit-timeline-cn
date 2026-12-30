using System;
using System.Collections.Generic;
using System.Linq;

namespace MitTimelineCN;

/// <summary>阶段内可作为校准锚点的伤害技能（按该阶段内首次出现时间排序）。</summary>
[Serializable]
public sealed class PhaseAnchorCandidate
{
    public uint AbilityId { get; set; }

    public string AbilityName { get; set; } = string.Empty;

    /// <summary>该技能在该阶段内首次造成伤害的时间（相对战斗开始，秒）。</summary>
    public double FirstTimeSeconds { get; set; }

    /// <summary>该技能在该阶段内的伤害事件次数（用于观察是否常见）。</summary>
    public int HitCount { get; set; }

    public PhaseAnchorCandidate Clone() => new()
    {
        AbilityId = AbilityId,
        AbilityName = AbilityName,
        FirstTimeSeconds = FirstTimeSeconds,
        HitCount = HitCount,
    };
}

/// <summary>
/// 一个阶段的参考起点和可选校准锚点。
/// 自动锚点取该阶段内第一次玩家受伤事件的技能 ID；可在 UI 中手动改成该阶段的其他伤害技能。
/// </summary>
[Serializable]
public sealed class PhaseAnchor
{
    /// <summary>0 开始的阶段序号（P1 = 0）。</summary>
    public int Index { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>阶段参考起点（相对战斗开始，秒）。</summary>
    public double StartTimeSeconds { get; set; }

    public uint AnchorAbilityId { get; set; }

    public string AnchorAbilityName { get; set; } = string.Empty;

    /// <summary>锚点技能在参考轴中的时间（相对战斗开始，秒）。</summary>
    public double AnchorTimeSeconds { get; set; }

    public List<PhaseAnchorCandidate> Candidates { get; set; } = new();

    /// <summary>可选的读条触发：命中该技能读条时对齐到读条开始参考时间。</summary>
    public uint CastTriggerAbilityId { get; set; }

    public string CastTriggerAbilityName { get; set; } = string.Empty;

    public double CastTriggerStartTimeSeconds { get; set; }

    public List<PhaseAnchorCandidate> CastCandidates { get; set; } = new();

    /// <summary>可选的技能 ID 触发：命中该技能 ActionEffect 时对齐到参考时间。</summary>
    public uint SkillIdTriggerAbilityId { get; set; }

    public string SkillIdTriggerAbilityName { get; set; } = string.Empty;

    public double SkillIdTriggerTimeSeconds { get; set; }

    public List<PhaseAnchorCandidate> SkillIdCandidates { get; set; } = new();

    public bool HasAnyTrigger =>
        AnchorAbilityId != 0 || CastTriggerAbilityId != 0 || SkillIdTriggerAbilityId != 0;

    public PhaseAnchor Clone() => new()
    {
        Index = Index,
        Name = Name,
        StartTimeSeconds = StartTimeSeconds,
        AnchorAbilityId = AnchorAbilityId,
        AnchorAbilityName = AnchorAbilityName,
        AnchorTimeSeconds = AnchorTimeSeconds,
        Candidates = Candidates.Select(static c => c.Clone()).ToList(),
        CastTriggerAbilityId = CastTriggerAbilityId,
        CastTriggerAbilityName = CastTriggerAbilityName,
        CastTriggerStartTimeSeconds = CastTriggerStartTimeSeconds,
        CastCandidates = CastCandidates.Select(static c => c.Clone()).ToList(),
        SkillIdTriggerAbilityId = SkillIdTriggerAbilityId,
        SkillIdTriggerAbilityName = SkillIdTriggerAbilityName,
        SkillIdTriggerTimeSeconds = SkillIdTriggerTimeSeconds,
        SkillIdCandidates = SkillIdCandidates.Select(static c => c.Clone()).ToList(),
    };
}
