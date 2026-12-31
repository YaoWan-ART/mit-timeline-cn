using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;

namespace MitTimelineCN.Windows;

public sealed partial class MainWindow
{
    private string reportInput = string.Empty;

    private Task<FflogsReport>? reportTask;
    private Task<List<FflogsPlayer>>? playersTask;
    private Task<FflogsImportResult>? importTask;

    private FflogsReport? report;
    private FflogsFight? selectedFight;
    private List<FflogsPlayer> players = new();
    private FflogsPlayer? selectedPlayer;
    private int playersFightId;
    private readonly Dictionary<int, List<FflogsPlayer>> playerCache = new();

    private string currentReportCode = string.Empty;
    private int? pendingReportFightId;
    private bool pendingReportFightLast;

    private void PollAsync()
    {
        if (reportTask is { IsCompleted: true })
        {
            var task = reportTask;
            reportTask = null;
            HandleReportTask(task);
        }

        if (playersTask is { IsCompleted: true })
        {
            var task = playersTask;
            playersTask = null;
            HandlePlayersTask(task);
        }

        if (importTask is { IsCompleted: true })
        {
            var task = importTask;
            importTask = null;
            HandleImportTask(task);
        }

        if (mechanicsTask is { IsCompleted: true })
        {
            var task = mechanicsTask;
            mechanicsTask = null;
            HandleMechanicsTask(task);
        }
    }

    private bool killsOnly;
    private string fightSearch = string.Empty;
    private bool scrollToFight;

    private void DrawImportTab()
    {
        var busy = IsBusy;
        ImGui.TextColored(OkColor, "01    读取国服 FFLogs 报告");
        if (string.IsNullOrWhiteSpace(Config.FflogsClientId) || string.IsNullOrWhiteSpace(Config.FflogsClientSecret))
        {
            WrappedColored("首次导入需要填写 Client ID 和 Client Secret。也可以先新建空白方案。", WarningColor);
            if (Primary("配置 FFLogs"))
                activeTab = 2;
            ImGui.SameLine();
            if (ImGui.Button("新建空白方案"))
            {
                CreateEmptyPlan();
                activeTab = 1;
            }
            return;
        }

        ImGui.BeginDisabled(busy);
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - Scaled(110));
        ImGui.InputTextWithHint("##report-input", "粘贴报告链接或代码，支持 #fight=5 和 #fight=last", ref reportInput, 512);
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (Primary("解析报告", !busy && !string.IsNullOrWhiteSpace(reportInput)))
            StartReportLoad();

        if (report is null)
        {
            WrappedColored("读取报告后，选择一场战斗和一名坦克，即可生成独立方案。", MutedColor);
            return;
        }
        if (reportInput.Trim() != Config.LastReportInput)
        {
            WrappedColored("输入已更改，请重新解析报告。", WarningColor);
            return;
        }

        WrappedColored($"{report.Title}    /    {currentReportCode}", MutedColor);
        var height = Math.Max(Scaled(185), ImGui.GetContentRegionAvail().Y - Scaled(74));
        var width = ImGui.GetContentRegionAvail().X * 0.56f;
        var visible = false;
        if (ImGui.BeginChild("##fight-panel", new System.Numerics.Vector2(width, height), true))
        {
            ImGui.TextColored(OkColor, "02    选择战斗");
            ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - Scaled(115));
            ImGui.InputTextWithHint("##fight-filter", "搜索首领或编号", ref fightSearch, 90);
            ImGui.SameLine();
            ImGui.Checkbox("仅击杀", ref killsOnly);
            if (ImGui.BeginChild("##fight-results", System.Numerics.Vector2.Zero))
            {
                var count = 0;
                foreach (var fight in report.Fights)
                {
                    if (fight.EncounterId == 0 || (killsOnly && !fight.Kill)
                        || (!fight.Name.Contains(fightSearch, StringComparison.OrdinalIgnoreCase)
                            && !($"#{fight.Id}").Contains(fightSearch)))
                        continue;
                    count++;
                    var selected = selectedFight?.Id == fight.Id;
                    var label = $"#{fight.Id}   {(fight.Kill ? "击杀" : "未过")}   {PlaybackService.FormatTime(fight.DurationSeconds)}   {fight.Name}";
                    if (ImGui.Selectable(label, selected) && !busy)
                        SelectFight(fight);
                    if (selected && scrollToFight)
                        ImGui.SetScrollHereY(0.4f);
                    visible |= selectedFight?.Id == fight.Id;
                }
                scrollToFight = false;
                if (count == 0)
                    WrappedColored("没有匹配的战斗，请调整筛选条件。", MutedColor);
            }
            ImGui.EndChild();
        }
        ImGui.EndChild();

        ImGui.SameLine();
        if (ImGui.BeginChild("##player-panel", new System.Numerics.Vector2(0, height), true))
        {
            ImGui.TextColored(OkColor, "03    选择参考玩家");
            if (!visible || selectedFight is null)
                WrappedColored("请从左侧选择战斗。", MutedColor);
            else
            {
                WrappedColored($"#{selectedFight.Id}   {selectedFight.Name}", MutedColor);
                if (players.Count == 0)
                    WrappedColored(busy ? "正在读取玩家…" : "没有玩家数据，点击左侧战斗重试。", MutedColor);
                foreach (var player in players.OrderByDescending(p => p.Role == "tank"))
                {
                    var label = $"{player.DisplayLabel}##actor-{player.ActorId}";
                    if (ImGui.Selectable(label, selectedPlayer == player) && !busy)
                    {
                        selectedPlayer = player;
                        errorMessage = string.Empty;
                    }
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip($"Actor ID  {player.ActorId}");
                }
            }
        }
        ImGui.EndChild();
        if (!visible || selectedPlayer is null || selectedFight is null)
            return;
        if (selectedPlayer.Role != "tank" || MitigationLibrary.JobIdFromFflogsType(selectedPlayer.Type) == 0)
            WrappedColored("技能库仅覆盖四坦，此玩家可能没有可导入的减伤。", WarningColor);

        if (Primary("导入为时间轴", !busy))
            StartImport();
        ImGui.SameLine();
        WrappedColored($"#{selectedFight.Id}   {selectedFight.Name}    /    {selectedPlayer.DisplayLabel}", MutedColor);
    }

    private void StartReportLoad()
    {
        if (IsBusy)
            return;

        errorMessage = string.Empty;
        statusMessage = string.Empty;

        if (!FflogsInputParser.TryParse(reportInput, out var parsed, out var parseError))
        {
            SetError(parseError);
            return;
        }

        if (string.IsNullOrWhiteSpace(Config.FflogsClientId) || string.IsNullOrWhiteSpace(Config.FflogsClientSecret))
        {
            SetError("请先到“设置”页填写 FFLogs Client ID 和 Client Secret。");
            activeTab = 2;
            return;
        }

        Config.LastReportInput = reportInput.Trim();
        Config.Save();

        currentReportCode = parsed.Code;
        pendingReportFightId = parsed.FightId;
        pendingReportFightLast = parsed.FightIsLast;

        report = null;
        selectedFight = null;
        selectedPlayer = null;
        players.Clear();
        playerCache.Clear();

        var code = parsed.Code;
        var client = plugin.FflogsClient;
        reportTask = Task.Run(() => client.GetReportAsync(code));
        SetStatus("正在读取报告信息...");
        errorMessage = string.Empty;
    }

    private void HandleReportTask(Task<FflogsReport> task)
    {
        try
        {
            var result = task.GetAwaiter().GetResult();
            report = result;
            killsOnly = false;
            fightSearch = string.Empty;
            scrollToFight = true;
            selectedFight = null;
            selectedPlayer = null;
            players.Clear();
            playerCache.Clear();

            var supported = result.Fights.Where(f => f.EncounterId != 0).ToList();
            if (supported.Count == 0)
            {
                pendingReportFightId = null;
                pendingReportFightLast = false;
                SetError("报告里没有可用的副本战斗记录（encounterID=0 的杂兵战不支持）。");
                return;
            }

            FflogsFight? chosen = null;
            if (pendingReportFightId is int requestedId)
            {
                var requested = result.Fights.FirstOrDefault(f => f.Id == requestedId);
                if (requested is null)
                {
                    pendingReportFightId = null;
                    pendingReportFightLast = false;
                    SetError($"报告里没有战斗 #{requestedId}，请从下方列表选择一场战斗，或检查链接里的战斗编号。");
                    return;
                }

                if (requested.EncounterId == 0)
                {
                    pendingReportFightId = null;
                    pendingReportFightLast = false;
                    SetError($"战斗 #{requestedId} 是杂兵战，v1 暂不支持。请从下方列表选择一场副本战斗。");
                    return;
                }

                chosen = requested;
            }
            else if (pendingReportFightLast)
            {
                chosen = supported[^1];
            }
            else
            {
                chosen = supported[0];
            }

            pendingReportFightId = null;
            pendingReportFightLast = false;

            SetStatus($"已读取报告《{result.Title}》，共 {supported.Count} 场可用战斗。");
            SelectFight(chosen);
        }
        catch (Exception ex)
        {
            pendingReportFightId = null;
            pendingReportFightLast = false;
            HandleAsyncError(ex, "读取报告");
        }
    }

    private void SelectFight(FflogsFight fight)
    {
        selectedFight = fight;
        selectedPlayer = null;
        errorMessage = string.Empty;
        lastImportWarnings = string.Empty;

        if (playerCache.TryGetValue(fight.Id, out var cached))
        {
            players = new List<FflogsPlayer>(cached);
            playersFightId = fight.Id;
            SelectDefaultPlayer();
            SetStatus($"已选择战斗 #{fight.Id}：{fight.Name}。");
            return;
        }

        players = new List<FflogsPlayer>();
        StartPlayersLoad(fight);
    }

    private void StartPlayersLoad(FflogsFight fight)
    {
        var code = currentReportCode;
        if (string.IsNullOrEmpty(code))
        {
            SetError("报告代码为空，请重新解析报告。");
            return;
        }

        playersFightId = fight.Id;
        players.Clear();
        selectedPlayer = null;
        var client = plugin.FflogsClient;
        playersTask = Task.Run(() => client.GetPlayersAsync(code, fight.Id));
        SetStatus($"正在读取战斗 #{fight.Id} 的玩家列表...");
        errorMessage = string.Empty;
    }

    private void HandlePlayersTask(Task<List<FflogsPlayer>> task)
    {
        try
        {
            var result = task.GetAwaiter().GetResult();
            var fightId = playersFightId;
            playerCache[fightId] = result;

            if (selectedFight is null || selectedFight.Id != fightId)
                return;

            players = new List<FflogsPlayer>(result);
            SelectDefaultPlayer();
            SetStatus($"已读取战斗 #{fightId} 的 {players.Count} 名玩家，请选择参考玩家。");
        }
        catch (Exception ex)
        {
            HandleAsyncError(ex, "读取玩家列表");
        }
    }

    private void SelectDefaultPlayer()
    {
        selectedPlayer = players.FirstOrDefault(static p => p.Role == "tank") ?? players.FirstOrDefault();
    }

    private void StartImport()
    {
        if (IsBusy || report is null || selectedFight is null || selectedPlayer is null)
            return;

        if (selectedPlayer.ActorId <= 0)
        {
            SetError("FFLogs 没有返回该玩家的 actor id，无法过滤施放事件。请换一场战斗或换一名玩家。");
            return;
        }

        var code = currentReportCode;
        var fight = selectedFight;
        var player = selectedPlayer;
        var currentReport = report;
        var fightPlayers = players.ToList();
        var playerActorIds = fightPlayers
            .Where(static p => p.ActorId > 0)
            .Select(static p => p.ActorId)
            .ToHashSet();
        var tankActorIds = fightPlayers
            .Where(static p => p.Role == "tank" && p.ActorId > 0)
            .Select(static p => p.ActorId)
            .ToHashSet();
        var actorJobIds = new Dictionary<int, uint>();
        foreach (var fightPlayer in fightPlayers)
        {
            if (fightPlayer.ActorId <= 0)
                continue;

            var jobId = MitigationLibrary.JobIdFromFflogsType(fightPlayer.Type);
            if (jobId != 0)
                actorJobIds[fightPlayer.ActorId] = jobId;
        }

        var coTankJobId = fightPlayers
            .Where(p => p.Role == "tank" && p.ActorId > 0 && p.ActorId != player.ActorId)
            .Select(p => MitigationLibrary.JobIdFromFflogsType(p.Type))
            .FirstOrDefault(static id => id != 0);
        var client = plugin.FflogsClient;

        errorMessage = string.Empty;
        SetStatus("正在导入减伤记录与机制点...");

        importTask = Task.Run(async () =>
        {
            var casts = await client.GetCastsAsync(code, fight).ConfigureAwait(false);

            var abilityNames = new Dictionary<uint, string>();
            try
            {
                abilityNames = await client.GetAbilityNamesAsync(code).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Plugin.Log.Debug("获取 masterData 失败，按技能 ID 继续导入：" + ex.Message);
            }

            var result = FflogsImporter.BuildPlan(
                code,
                currentReport,
                fight,
                player,
                casts,
                abilityNames,
                actorJobIds,
                coTankJobId);

            try
            {
                var damageEvents = await client.GetDamageTakenAsync(code, fight).ConfigureAwait(false);
                var mechanics = FflogsMechanicsExtractor.Extract(
                    fight,
                    damageEvents,
                    playerActorIds,
                    tankActorIds,
                    abilityNames);
                result.Plan.Mechanics = mechanics;

                var enemyCasts = new List<FflogsCastEvent>();
                try
                {
                    enemyCasts = await client.GetEnemyCastsAsync(code, fight).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    result.Warnings.Add("敌方读条拉取失败，阶段锚点只使用首次伤害：" + ex.Message);
                }

                var actorNames = new Dictionary<int, string>();
                try
                {
                    actorNames = await client.GetActorNamesAsync(code).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    result.Warnings.Add("NPC 名称拉取失败，Boss可选中校准候选不可用：" + ex.Message);
                }

                result.Plan.PhaseAnchors = FflogsPhaseAnchorExtractor.Build(
                    fight,
                    damageEvents,
                    playerActorIds,
                    abilityNames,
                    enemyCasts,
                    actorNames);
            }
            catch (Exception ex)
            {
                result.Warnings.Add("机制点拉取失败，可在时间轴页点“刷新机制”重试：" + ex.Message);
            }

            return result;
        });
    }

    private void HandleImportTask(Task<FflogsImportResult> task)
    {
        try
        {
            var result = task.GetAwaiter().GetResult();

            if (result.MatchedEntries == 0)
            {
                var message = "没有匹配到任何减伤施放记录。请确认：参考玩家是否选对、职业是否属于四坦、报告是否包含该玩家的施放事件。";
                if (result.Warnings.Count > 0)
                    message += "\n" + string.Join("\n", result.Warnings.Take(3));
                SetError(message);
                return;
            }

            result.Plan.Name = EnsureUniquePlanName(result.Plan.Name);
            result.Plan.Mechanics ??= new();
            result.Plan.PhaseAnchors ??= new();
            LocalizeMechanics(result.Plan.Mechanics);
            LocalizePhaseAnchors(result.Plan.PhaseAnchors);
            result.Plan.SortMechanics();
            result.Plan.LastActivatedUtc = DateTime.UtcNow;
            Config.Plans.Add(result.Plan);
            Config.ActivePlanId = result.Plan.Id;
            Config.Save();

            Playback.StopPreview();
            ClearTimelineTransientState();

            lastImportWarnings = result.Warnings.Count == 0
                ? string.Empty
                : string.Join("\n", result.Warnings.Take(5));

            var autoMechanicCount = result.Plan.Mechanics.Count(static m => m.Source == MechanicMarkerSource.Import);
            var status =
                $"已导入 {result.MatchedEntries} 条减伤记录、{autoMechanicCount} 个自动机制点、{result.Plan.PhaseAnchors.Count} 个阶段锚点" +
                $"（共 {result.TotalCastEvents} 条施放事件，跳过 {result.SkippedCasts} 条非减伤/重复施放），已设为当前方案。";
            if (result.Warnings.Count > 0)
                status += $"\n提示（{result.Warnings.Count} 条）：" + string.Join("；", result.Warnings.Take(3));

            status += "\n下一步：在“时间轴”页的“方案设置”里给该方案绑定对应副本，之后才会参与自动切换。";

            SetStatus(status);
            timelineView = 0;
            activeTab = 1;
        }
        catch (Exception ex)
        {
            HandleAsyncError(ex, "导入减伤记录");
        }
    }

    private string EnsureUniquePlanName(string name)
    {
        var baseName = string.IsNullOrWhiteSpace(name) ? "未命名方案" : name.Trim();
        var candidate = baseName;
        var suffix = 2;

        while (Config.Plans.Any(p => string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)))
            candidate = $"{baseName} ({suffix++})";

        return candidate;
    }

    private void HandleAsyncError(Exception ex, string context)
    {
        if (ex is AggregateException aggregate)
            ex = aggregate.GetBaseException();

        var message = ex is FflogsException ? ex.Message : $"{context}失败：{ex.Message}";
        SetError(message);
        Plugin.Log.Error(ex, context);
    }
}
