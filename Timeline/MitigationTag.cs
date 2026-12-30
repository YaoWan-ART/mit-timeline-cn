using System;
using System.Collections.Generic;

namespace MitTimelineCN;

[Flags]
public enum MitigationTag
{
    None = 0,
    PartyMitigation = 1 << 0,
    SingleMitigation = 1 << 1,
    SelfMitigation = 1 << 2,
    Shield = 1 << 3,
    Healing = 1 << 4,
    JobMitigation = 1 << 5,
    RoleMitigation = 1 << 6,
    Invulnerability = 1 << 7,
    Utility = 1 << 8,
}

public static class MitigationTagExtensions
{
    public static string ToChinese(this MitigationTag tag)
    {
        if (tag == MitigationTag.None)
            return "未分类";

        var parts = new List<string>(4);
        if (tag.HasFlag(MitigationTag.PartyMitigation)) parts.Add("团减");
        if (tag.HasFlag(MitigationTag.SingleMitigation)) parts.Add("单减");
        if (tag.HasFlag(MitigationTag.SelfMitigation)) parts.Add("自身减");
        if (tag.HasFlag(MitigationTag.Shield)) parts.Add("护盾");
        if (tag.HasFlag(MitigationTag.Healing)) parts.Add("治疗");
        if (tag.HasFlag(MitigationTag.JobMitigation)) parts.Add("职业减");
        if (tag.HasFlag(MitigationTag.RoleMitigation)) parts.Add("职能减");
        if (tag.HasFlag(MitigationTag.Invulnerability)) parts.Add("无敌");
        if (tag.HasFlag(MitigationTag.Utility)) parts.Add("功能");

        return string.Join("/", parts);
    }
}
