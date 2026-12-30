using System;
using System.Collections.Generic;
using Lumina.Excel.Sheets;

namespace MitTimelineCN;

public readonly record struct DutyOption(uint TerritoryTypeId, string Name, int Level);

public static class GameDutyData
{
    private static List<DutyOption>? dutyOptions;
    private static Dictionary<uint, DutyOption>? dutyByTerritory;

    public static IReadOnlyList<DutyOption> GetDutyOptions()
    {
        EnsureBuilt();
        return dutyOptions!;
    }

    public static string GetDutyName(uint territoryTypeId)
    {
        if (territoryTypeId == 0)
            return string.Empty;

        EnsureBuilt();
        if (dutyByTerritory!.TryGetValue(territoryTypeId, out var option))
            return option.Name;

        return $"Territory {territoryTypeId}";
    }

    /// <summary>返回副本等级同步/需求等级；找不到时返回 0。</summary>
    public static int GetDutyLevel(uint territoryTypeId)
    {
        if (territoryTypeId == 0)
            return 0;

        EnsureBuilt();
        return dutyByTerritory!.TryGetValue(territoryTypeId, out var option) ? option.Level : 0;
    }

    public static DutyOption? GetDutyOption(uint territoryTypeId)
    {
        if (territoryTypeId == 0)
            return null;

        EnsureBuilt();
        return dutyByTerritory!.TryGetValue(territoryTypeId, out var option) ? option : null;
    }

    private static void EnsureBuilt()
    {
        if (dutyOptions is not null && dutyByTerritory is not null)
            return;

        var list = new List<DutyOption>();
        var map = new Dictionary<uint, DutyOption>();
        var seenTerritories = new HashSet<uint>();

        try
        {
            var sheet = Plugin.DataManager.GetExcelSheet<ContentFinderCondition>();
            foreach (var row in sheet)
            {
                var territoryTypeId = row.TerritoryType.RowId;
                if (territoryTypeId == 0)
                    continue;

                var name = row.Name.ToString().Trim();
                if (name.Length == 0)
                    continue;

                if (!seenTerritories.Add(territoryTypeId))
                    continue;

                var level = row.ClassJobLevelSync > 0
                    ? row.ClassJobLevelSync
                    : row.ClassJobLevelRequired;
                if (level == 0)
                    level = row.ClassJobLevelRequired;

                var option = new DutyOption(territoryTypeId, name, level);
                list.Add(option);
                map[territoryTypeId] = option;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "读取副本列表失败。");
        }

        list.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCulture));
        dutyOptions = list;
        dutyByTerritory = map;
    }
}
