namespace MitTimelineCN;

public enum MitigationTarget
{
    None = 0,
    Self = 1,

    // 旧版本遗留值，仅用于读取旧配置；显示前会尽量迁移为具体职业。
    CoTank = 2,
    Party = 3,
    Other = 4,

    Paladin = 19,
    Warrior = 21,
    DarkKnight = 32,
    Gunbreaker = 37,
}

public static class MitigationTargetExtensions
{
    public static string ToChinese(this MitigationTarget target)
    {
        return target switch
        {
            MitigationTarget.Self => "自己",
            MitigationTarget.Party => "全队",
            MitigationTarget.Paladin => "骑士",
            MitigationTarget.Warrior => "战士",
            MitigationTarget.DarkKnight => "暗黑骑士",
            MitigationTarget.Gunbreaker => "绝枪战士",
            // 旧的“搭档/其他”不再显示为泛称。
            MitigationTarget.CoTank => "无",
            MitigationTarget.Other => "无",
            _ => "无",
        };
    }

    public static MitigationTarget FromJobId(uint jobId)
    {
        return jobId switch
        {
            19 => MitigationTarget.Paladin,
            21 => MitigationTarget.Warrior,
            32 => MitigationTarget.DarkKnight,
            37 => MitigationTarget.Gunbreaker,
            _ => MitigationTarget.None,
        };
    }

    public static uint ToJobId(this MitigationTarget target)
    {
        return target switch
        {
            MitigationTarget.Paladin => 19,
            MitigationTarget.Warrior => 21,
            MitigationTarget.DarkKnight => 32,
            MitigationTarget.Gunbreaker => 37,
            _ => 0,
        };
    }

    public static bool IsTankJobTarget(this MitigationTarget target) => target.ToJobId() != 0;

    /// <summary>把旧版本的泛称目标迁移为具体坦克职业；返回是否发生修改。</summary>
    public static bool NormalizeLegacyTargets(MitigationPlan plan)
    {
        var coTankTarget = FromJobId(plan.CoTankJobId);
        var changed = false;
        foreach (var entry in plan.Entries)
        {
            if (entry.Target == MitigationTarget.Other)
            {
                entry.Target = MitigationTarget.None;
                changed = true;
            }
            else if (entry.Target == MitigationTarget.CoTank && coTankTarget.IsTankJobTarget())
            {
                entry.Target = coTankTarget;
                changed = true;
            }
        }

        return changed;
    }
}
