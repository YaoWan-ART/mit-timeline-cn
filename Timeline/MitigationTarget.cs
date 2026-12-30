namespace MitTimelineCN;

public enum MitigationTarget
{
    None = 0,
    Self = 1,
    CoTank = 2,
    Party = 3,
    Other = 4,
}

public static class MitigationTargetExtensions
{
    public static string ToChinese(this MitigationTarget target)
    {
        return target switch
        {
            MitigationTarget.Self => "自己",
            MitigationTarget.CoTank => "搭档",
            MitigationTarget.Party => "全队",
            MitigationTarget.Other => "其他",
            _ => "无",
        };
    }
}
