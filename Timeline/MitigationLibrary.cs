using System;
using System.Collections.Generic;
using System.Text;

namespace MitTimelineCN;

/// <summary>
/// v1 内置减伤技能库，仅覆盖四个坦克职业及其职能技能。
/// 冷却/持续时间用于界面展示，不参与高亮判定。
/// </summary>
public static class MitigationLibrary
{
    public const uint JobPaladin = 19;
    public const uint JobWarrior = 21;
    public const uint JobDarkKnight = 32;
    public const uint JobGunbreaker = 37;

    public static readonly (uint Id, string Name)[] TankJobs =
    {
        (JobPaladin, "骑士"),
        (JobWarrior, "战士"),
        (JobDarkKnight, "暗黑骑士"),
        (JobGunbreaker, "绝枪战士"),
    };

    /// <summary>动作 ID → 充能数、等级、共享冷却组、可对自身/可对队友使用。</summary>
    private sealed record SkillExtra(int Charges, int Level, int CooldownGroup, bool CanSelf, bool CanAlly);

    private static readonly Dictionary<uint, SkillExtra> Extras = new()
    {
        [7531] = new(1, 8, 0, true, false),       // 铁壁
        [7535] = new(1, 22, 0, false, false),     // 雪仇
        [7548] = new(1, 32, 0, false, false),     // 亲疏自行

        [17] = new(1, 38, 17, true, false),       // 预警
        [36920] = new(1, 92, 17, true, false),    // 极致防御
        [22] = new(1, 52, 0, true, false),        // 壁垒
        [30] = new(1, 50, 0, true, false),        // 神圣领域
        [3540] = new(1, 56, 0, false, false),     // 圣光幕帘
        [3541] = new(1, 58, 0, false, false),     // 深仁厚泽
        [3542] = new(1, 35, 3542, true, false),   // 盾阵
        [25746] = new(1, 82, 3542, true, false),  // 圣盾阵
        [7382] = new(1, 62, 0, false, true),      // 干预
        [7385] = new(1, 70, 0, false, false),     // 武装戍卫
        [27] = new(1, 45, 0, false, false),       // 保护（不自动当支援减推荐）

        [40] = new(1, 30, 0, true, false),        // 战栗
        [43] = new(1, 42, 0, true, false),        // 死斗
        [44] = new(1, 38, 44, true, false),       // 复仇
        [36923] = new(1, 92, 44, true, false),    // 戮罪
        [3551] = new(1, 56, 3551, true, false),   // 原初的直觉
        [25751] = new(1, 82, 3551, true, false),  // 原初的血气
        [3552] = new(1, 58, 0, false, false),     // 泰然自若（纯回复）
        [7388] = new(1, 68, 0, false, false),     // 摆脱
        [16464] = new(1, 76, 0, false, true),     // 原初的勇猛

        [3634] = new(1, 45, 0, true, false),      // 弃明投暗
        [3636] = new(1, 38, 3636, true, false),   // 暗影墙
        [36927] = new(1, 92, 3636, true, false),  // 暗影卫
        [3638] = new(1, 50, 0, true, false),      // 行尸走肉
        [7393] = new(1, 70, 0, true, true),       // 至黑之夜
        [16471] = new(1, 66, 0, false, false),    // 暗黑布道
        [25754] = new(2, 82, 0, true, true),      // 献奉

        [16140] = new(1, 6, 0, true, false),      // 伪装
        [16148] = new(1, 38, 16148, true, false), // 星云
        [36935] = new(1, 92, 16148, true, false), // 大星云
        [16161] = new(1, 68, 0, true, true),      // 石之心
        [25758] = new(1, 82, 0, true, true),      // 刚玉之心
        [16160] = new(1, 64, 0, false, false),    // 光之心
        [16151] = new(2, 45, 0, false, false),    // 极光（纯回复）
        [16152] = new(1, 50, 0, true, false),     // 超火流星
    };

    private static readonly List<MitigationSkill> Skills = new()
    {
        // ---------- 坦克职能 ----------
        S(7531, "铁壁", 801, 0, MitigationTag.SelfMitigation | MitigationTag.RoleMitigation, 90, 20,
            "自身减伤 20%", "Rampart"),
        S(7535, "雪仇", 806, 0, MitigationTag.PartyMitigation | MitigationTag.RoleMitigation, 60, 15,
            "目标所受伤害提高 10%", "Reprisal"),
        S(7548, "亲疏自行", 822, 0, MitigationTag.RoleMitigation | MitigationTag.Utility, 120, 6,
            "减速 + 防击退", "Arm's Length", "Arms Length"),

        // ---------- 骑士 ----------
        S(17, "预警", 151, JobPaladin, MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 120, 15,
            "自身减伤 30%（92 级前）", "Sentinel"),
        S(36920, "极致防御", 2524, JobPaladin, MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 120, 15,
            "预警升级版，自身减伤 40%", "Guardian"),
        S(22, "壁垒", 167, JobPaladin, MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 90, 10,
            "格挡率 100%", "Bulwark"),
        S(30, "神圣领域", 2502, JobPaladin, MitigationTag.SelfMitigation | MitigationTag.JobMitigation | MitigationTag.Invulnerability, 420, 10,
            "无敌", "Hallowed Ground"),
        S(3540, "圣光幕帘", 2508, JobPaladin, MitigationTag.PartyMitigation | MitigationTag.Shield | MitigationTag.JobMitigation, 90, 30,
            "群体护盾（10% 最大生命）", "Divine Veil"),
        S(3541, "深仁厚泽", 2509, JobPaladin, MitigationTag.Healing | MitigationTag.JobMitigation, 2.5f, 0,
            "单体治疗（读条 1.5 秒）", "Clemency"),
        S(3542, "盾阵", 2510, JobPaladin, MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 5, 6,
            "忠义值 50，自身减伤 15%", "Sheltron"),
        S(25746, "圣盾阵", 2950, JobPaladin, MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 5, 8,
            "忠义值 50，盾阵升级版", "Holy Sheltron"),
        S(7382, "干预", 2512, JobPaladin, MitigationTag.SingleMitigation | MitigationTag.JobMitigation, 10, 8,
            "单体减伤 10%（目标有铁壁/极致防御时额外 10%）", "Intervention"),
        S(7385, "武装戍卫", 2515, JobPaladin, MitigationTag.PartyMitigation | MitigationTag.JobMitigation, 120, 18,
            "引导期间身后队友减伤 15%", "Passage of Arms"),
        S(27, "保护", 2501, JobPaladin, MitigationTag.SingleMitigation | MitigationTag.JobMitigation, 120, 12,
            "替队友承伤", "Cover"),

        // ---------- 战士 ----------
        S(40, "战栗", 263, JobWarrior, MitigationTag.SelfMitigation | MitigationTag.Healing | MitigationTag.JobMitigation, 90, 10,
            "最大生命 +20% 并回复", "Thrill of Battle"),
        S(43, "死斗", 266, JobWarrior, MitigationTag.SelfMitigation | MitigationTag.JobMitigation | MitigationTag.Invulnerability, 240, 10,
            "不死 10 秒", "Holmgang"),
        S(44, "复仇", 267, JobWarrior, MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 120, 15,
            "自身减伤 30%", "Vengeance"),
        S(36923, "戮罪", 2573, JobWarrior, MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 120, 15,
            "复仇升级版，自身减伤 40%", "Damnation"),
        S(3551, "原初的直觉", 2559, JobWarrior, MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 25, 6,
            "减伤并回复生命", "Raw Intuition"),
        S(25751, "原初的血气", 2569, JobWarrior, MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 25, 8,
            "原初的直觉升级版", "Bloodwhetting"),
        S(3552, "泰然自若", 2560, JobWarrior, MitigationTag.Healing | MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 60, 15,
            "自身回复", "Equilibrium"),
        S(7388, "摆脱", 2563, JobWarrior, MitigationTag.PartyMitigation | MitigationTag.Shield | MitigationTag.JobMitigation, 90, 30,
            "群体护盾并回复", "Shake It Off"),
        S(16464, "原初的勇猛", 2567, JobWarrior, MitigationTag.SingleMitigation | MitigationTag.Healing | MitigationTag.JobMitigation, 25, 8,
            "对队友使用，目标获得减伤与回复", "Nascent Flash"),

        // ---------- 暗黑骑士 ----------
        S(3634, "弃明投暗", 3076, JobDarkKnight, MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 60, 10,
            "仅魔法伤害减伤", "Dark Mind"),
        S(3636, "暗影墙", 3075, JobDarkKnight, MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 120, 15,
            "自身减伤 30%", "Shadow Wall"),
        S(36927, "暗影卫", 3094, JobDarkKnight, MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 120, 15,
            "暗影墙升级版，自身减伤 40%", "Shadowed Vigil"),
        S(3638, "行尸走肉", 3077, JobDarkKnight, MitigationTag.SelfMitigation | MitigationTag.JobMitigation | MitigationTag.Invulnerability, 300, 10,
            "无敌（需触发死而不僵）", "Living Dead"),
        S(7393, "至黑之夜", 3081, JobDarkKnight, MitigationTag.SingleMitigation | MitigationTag.Shield | MitigationTag.JobMitigation, 15, 7,
            "单体护盾", "The Blackest Night"),
        S(16471, "暗黑布道", 3087, JobDarkKnight, MitigationTag.PartyMitigation | MitigationTag.JobMitigation, 90, 15,
            "仅魔法伤害团减 10%", "Dark Missionary"),
        S(25754, "献奉", 3089, JobDarkKnight, MitigationTag.SingleMitigation | MitigationTag.JobMitigation, 60, 10,
            "单体减伤 10%（2 充能）", "Oblation"),

        // ---------- 绝枪战士 ----------
        S(16140, "伪装", 3404, JobGunbreaker, MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 90, 20,
            "招架率提升并减伤", "Camouflage"),
        S(16148, "星云", 3412, JobGunbreaker, MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 120, 15,
            "自身减伤 30%", "Nebula"),
        S(36935, "大星云", 3435, JobGunbreaker, MitigationTag.SelfMitigation | MitigationTag.JobMitigation, 120, 15,
            "星云升级版，自身减伤 40%", "Great Nebula"),
        S(16161, "石之心", 3425, JobGunbreaker, MitigationTag.SingleMitigation | MitigationTag.JobMitigation, 25, 7,
            "单体减伤 10%", "Heart of Stone"),
        S(25758, "刚玉之心", 3430, JobGunbreaker, MitigationTag.SingleMitigation | MitigationTag.JobMitigation, 25, 8,
            "单体减伤 15%（目标低血量时 30%）", "Heart of Corundum"),
        S(16160, "光之心", 3424, JobGunbreaker, MitigationTag.PartyMitigation | MitigationTag.JobMitigation, 90, 15,
            "仅魔法伤害团减 10%", "Heart of Light"),
        S(16151, "极光", 3415, JobGunbreaker, MitigationTag.Healing | MitigationTag.SingleMitigation | MitigationTag.JobMitigation, 60, 18,
            "单体持续回复（2 充能）", "Aurora"),
        S(16152, "超火流星", 3416, JobGunbreaker, MitigationTag.SelfMitigation | MitigationTag.JobMitigation | MitigationTag.Invulnerability, 360, 10,
            "无敌 10 秒，之后生命变为 1", "Superbolide"),
    };

    private static readonly Dictionary<uint, MitigationSkill> ById = new();
    private static readonly Dictionary<string, MitigationSkill> ByName = new(StringComparer.Ordinal);

    static MitigationLibrary()
    {
        foreach (var skill in Skills)
        {
            ById[skill.ActionId] = skill;
            AddName(skill.Name, skill);
            foreach (var alias in skill.Aliases)
                AddName(alias, skill);
        }
    }

    public static IReadOnlyList<MitigationSkill> All => Skills;

    public static MitigationSkill? FindById(uint actionId)
        => ById.GetValueOrDefault(actionId);

    public static MitigationSkill? FindByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        return ByName.GetValueOrDefault(NormalizeName(name));
    }

    public static IReadOnlyList<MitigationSkill> GetSkillsForJob(uint jobId)
    {
        jobId = NormalizeJobId(jobId);
        if (jobId == 0)
            return Skills;

        var result = new List<MitigationSkill>();
        foreach (var skill in Skills)
        {
            if (skill.JobId == 0 || skill.JobId == jobId)
                result.Add(skill);
        }

        return result;
    }

    public static string GetJobName(uint jobId)
    {
        jobId = NormalizeJobId(jobId);
        return jobId switch
        {
            JobPaladin => "骑士",
            JobWarrior => "战士",
            JobDarkKnight => "暗黑骑士",
            JobGunbreaker => "绝枪战士",
            _ => "通用",
        };
    }

    /// <summary>把基础职业 ID 归一到坦克职业 ID。</summary>
    public static uint NormalizeJobId(uint jobId) => jobId switch
    {
        1 or 19 => JobPaladin,
        3 or 21 => JobWarrior,
        32 => JobDarkKnight,
        37 => JobGunbreaker,
        _ => 0,
    };

    public static uint JobIdFromFflogsType(string? type)
    {
        if (string.IsNullOrWhiteSpace(type))
            return 0;

        var key = NormalizeName(type);
        return key switch
        {
            "paladin" or "gladiator" or "pld" or "gla" or "骑士" or "剑术师" => JobPaladin,
            "warrior" or "marauder" or "war" or "mrd" or "战士" or "斧术师" => JobWarrior,
            "darkknight" or "drk" or "暗黑骑士" => JobDarkKnight,
            "gunbreaker" or "gnb" or "绝枪战士" => JobGunbreaker,
            _ => 0,
        };
    }

    public static string NormalizeName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
                sb.Append(ch);
        }

        return sb.ToString();
    }

    private static void AddName(string name, MitigationSkill skill)
    {
        var key = NormalizeName(name);
        if (key.Length > 0)
            ByName.TryAdd(key, skill);
    }

    private static MitigationSkill S(
        uint actionId,
        string name,
        uint iconId,
        uint jobId,
        MitigationTag tags,
        float cooldownSeconds,
        float durationSeconds,
        string note,
        params string[] aliases)
    {
        if (!Extras.TryGetValue(actionId, out var extra))
            extra = new SkillExtra(1, 1, 0, false, false);

        return new MitigationSkill(
            actionId,
            name,
            iconId,
            jobId,
            tags,
            cooldownSeconds,
            durationSeconds,
            note,
            aliases,
            extra.Charges,
            extra.Level,
            extra.CooldownGroup,
            extra.CanSelf,
            extra.CanAlly);
    }
}
