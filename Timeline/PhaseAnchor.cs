using System;
using System.Collections.Generic;
using System.Linq;

namespace MitTimelineCN;

public enum PhaseAnchorMode
{
    Damage = 0,
    Cast = 1,
    SkillId = 2,
}

/// <summary>阶段里出现过的敌方 actor（旧版用于“Boss可选中”，现在只用来抽取 Boss 名）。</summary>
[Serializable]
public sealed class PhaseTargetableCandidate
{
    public int SourceActorId { get; set; }

    public string TargetName { get; set; } = string.Empty;

    public double ReferenceTimeSeconds { get; set; }

    public int HitCount { get; set; }

    public PhaseTargetableCandidate Clone() => new()
    {
        SourceActorId = SourceActorId,
        TargetName = TargetName,
        ReferenceTimeSeconds = ReferenceTimeSeconds,
        HitCount = HitCount,
    };
}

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

    /// <summary>参考日志里该阶段的主要敌方目标名称，用于在阶段列表里显示 Boss 名。</summary>
    public string BossName { get; set; } = string.Empty;

    /// <summary>是否参与自动校准（P1 始终不使用锚点）。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>阶段参考起点（相对战斗开始，秒）。</summary>
    public double StartTimeSeconds { get; set; }

    /// <summary>当前启用的校准方式；同一阶段同时只生效一种。</summary>
    public PhaseAnchorMode Mode { get; set; }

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

    /// <summary>旧版“Boss可选中”候选；现在只用于抽取 <see cref="BossName"/>。</summary>
    public List<PhaseTargetableCandidate> TargetableCandidates { get; set; } = new();

    public bool HasAnyTrigger => Mode switch
    {
        PhaseAnchorMode.Damage => AnchorAbilityId != 0,
        PhaseAnchorMode.Cast => CastTriggerAbilityId != 0,
        PhaseAnchorMode.SkillId => SkillIdTriggerAbilityId != 0,
        _ => false,
    };

    /// <summary>旧版 Boss可选中模式使用过的枚举值；加载旧配置时转换为首次伤害。</summary>
    private const int LegacyBossTargetableMode = 3;

    public static string PickBossName(IEnumerable<PhaseTargetableCandidate> candidates)
    {
        var list = candidates.ToList();
        if (list.Count == 0)
            return string.Empty;

        // 过滤 FFLogs 的占位目标；没有可用名称时再回退到原始候选。
        var usable = list.Where(static c => !IsGenericEnemyName(c.TargetName)).ToList();
        if (usable.Count == 0)
            usable = list;

        // 阶段里事件最多的敌方 actor 通常就是主目标；同数量时取更早出现的。
        var candidate = usable
            .OrderByDescending(static c => c.HitCount)
            .ThenBy(static c => c.ReferenceTimeSeconds)
            .FirstOrDefault();
        return candidate?.TargetName ?? string.Empty;
    }

    private static bool IsGenericEnemyName(string name)
    {
        return string.IsNullOrWhiteSpace(name)
            || string.Equals(name, "Environment", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Multiple Enemies", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>升级后补齐 Boss 名，并迁移旧版 Boss可选中模式。</summary>
    public bool NormalizeAfterUpgrade()
    {
        var changed = false;
        if ((int)Mode == LegacyBossTargetableMode)
        {
            Mode = PhaseAnchorMode.Damage;
            changed = true;
        }

        if (string.IsNullOrWhiteSpace(BossName) && TargetableCandidates.Count > 0)
        {
            BossName = PickBossName(TargetableCandidates);
            changed = true;
        }

        return changed;
    }

    public PhaseAnchor Clone() => new()
    {
        Index = Index,
        Name = Name,
        BossName = BossName,
        Enabled = Enabled,
        StartTimeSeconds = StartTimeSeconds,
        Mode = Mode,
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
        TargetableCandidates = TargetableCandidates.Select(static c => c.Clone()).ToList(),
    };
}
