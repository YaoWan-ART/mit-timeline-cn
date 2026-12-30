using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Dalamud.Plugin.Services;

namespace MitTimelineCN;

/// <summary>
/// FFLogs v2 客户端（国服 cn.fflogs.com 同构 API）。
/// 负责 OAuth token 缓存、GraphQL 请求、重试与错误信息映射。
/// </summary>
public sealed class FflogsClient
{
    private const string DefaultBaseUrl = "https://cn.fflogs.com";

    private readonly HttpClient httpClient;
    private readonly IPluginLog? log;
    private readonly SemaphoreSlim tokenSemaphore = new(1, 1);

    private string baseUrl = DefaultBaseUrl;
    private string clientId = string.Empty;
    private string clientSecret = string.Empty;
    private string accessToken = string.Empty;
    private DateTime tokenExpiresUtc = DateTime.MinValue;

    public FflogsClient(IPluginLog? log = null)
    {
        this.log = log;
        httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
        httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("YaoWanMitTimeline/0.1");
    }

    public string BaseUrl => baseUrl;

    public void Configure(string? url, string? id, string? secret)
    {
        var normalizedUrl = NormalizeBaseUrl(url);
        var normalizedId = id?.Trim() ?? string.Empty;
        var normalizedSecret = secret?.Trim() ?? string.Empty;

        var changed = !string.Equals(baseUrl, normalizedUrl, StringComparison.OrdinalIgnoreCase)
                      || !string.Equals(clientId, normalizedId, StringComparison.Ordinal)
                      || !string.Equals(clientSecret, normalizedSecret, StringComparison.Ordinal);

        baseUrl = normalizedUrl;
        clientId = normalizedId;
        clientSecret = normalizedSecret;

        if (changed)
        {
            accessToken = string.Empty;
            tokenExpiresUtc = DateTime.MinValue;
        }
    }

    public static string NormalizeBaseUrl(string? value)
    {
        var url = string.IsNullOrWhiteSpace(value) ? DefaultBaseUrl : value.Trim();
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://" + url;
        }

        url = url.Trim().TrimEnd('/');
        foreach (var suffix in new[] { "/api/v2/client", "/api/v2", "/oauth/token" })
        {
            if (url.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                url = url[..^suffix.Length].TrimEnd('/');
                break;
            }
        }

        return url.Length == 0 ? DefaultBaseUrl : url;
    }

    public async Task<FflogsReport> GetReportAsync(string code, CancellationToken ct = default)
    {
        const string query = """
            query Report($code: String!) {
              reportData {
                report(code: $code) {
                  title
                  fights {
                    id
                    name
                    encounterID
                    startTime
                    endTime
                    kill
                    fightPercentage
                    phaseTransitions {
                      id
                      startTime
                    }
                  }
                }
              }
            }
            """;

        var data = await PostGraphqlAsync(query, new Dictionary<string, object?>
        {
            ["code"] = code,
        }, ct).ConfigureAwait(false);

        var report = GetReportElement(data)
                     ?? throw new FflogsException($"未找到报告 {code}。请检查报告代码、链接和域名。");

        var result = new FflogsReport
        {
            Title = GetString(report, "title") ?? string.Empty,
        };

        if (report.TryGetProperty("fights", out var fights) && fights.ValueKind == JsonValueKind.Array)
        {
            foreach (var fight in fights.EnumerateArray())
            {
                var id = GetInt(fight, "id");
                if (id is null)
                    continue;

                result.Fights.Add(new FflogsFight
                {
                    Id = id.Value,
                    Name = GetString(fight, "name") ?? $"Fight {id}",
                    EncounterId = GetInt(fight, "encounterID") ?? 0,
                    StartTime = GetDouble(fight, "startTime") ?? 0,
                    EndTime = GetDouble(fight, "endTime") ?? 0,
                    Kill = GetBool(fight, "kill") ?? false,
                    FightPercentage = GetDouble(fight, "fightPercentage") ?? 0,
                    PhaseTransitions = ParsePhaseTransitions(fight),
                });
            }
        }

        if (result.Fights.Count == 0)
            throw new FflogsException("报告中没有任何战斗记录。请确认报告代码是否正确，以及报告是否公开。");

        return result;
    }

    public async Task<List<FflogsPlayer>> GetPlayersAsync(string code, int fightId, CancellationToken ct = default)
    {
        const string query = """
            query Players($code: String!, $fight: Int!) {
              reportData {
                report(code: $code) {
                  playerDetails(fightIDs: [$fight])
                }
              }
            }
            """;

        var data = await PostGraphqlAsync(query, new Dictionary<string, object?>
        {
            ["code"] = code,
            ["fight"] = fightId,
        }, ct).ConfigureAwait(false);

        var report = GetReportElement(data)
                     ?? throw new FflogsException($"未找到战斗 #{fightId} 的玩家信息。");

        if (!report.TryGetProperty("playerDetails", out var details)
            || details.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            throw new FflogsException("FFLogs 没有返回玩家信息，请确认该场战斗存在玩家数据。");
        }

        var players = ParsePlayerDetails(details);
        if (players.Count == 0)
            throw new FflogsException("未能从报告中解析出任何玩家。请确认该场战斗存在玩家数据。");

        return players;
    }

    public async Task<Dictionary<uint, string>> GetAbilityNamesAsync(string code, CancellationToken ct = default)
    {
        const string query = """
            query Abilities($code: String!) {
              reportData {
                report(code: $code) {
                  masterData {
                    abilities {
                      gameID
                      name
                    }
                  }
                }
              }
            }
            """;

        var data = await PostGraphqlAsync(query, new Dictionary<string, object?>
        {
            ["code"] = code,
        }, ct).ConfigureAwait(false);

        var names = new Dictionary<uint, string>();
        var report = GetReportElement(data);
        if (report is null)
            return names;

        if (!report.Value.TryGetProperty("masterData", out var masterData)
            || masterData.ValueKind != JsonValueKind.Object)
        {
            return names;
        }

        if (!masterData.TryGetProperty("abilities", out var abilities)
            || abilities.ValueKind != JsonValueKind.Array)
        {
            return names;
        }

        foreach (var ability in abilities.EnumerateArray())
        {
            var id = GetUInt(ability, "gameID");
            var name = GetString(ability, "name");
            if (id is not null && id.Value > 0 && !string.IsNullOrWhiteSpace(name))
                names[id.Value] = name;
        }

        return names;
    }

    /// <summary>拉取报告里的 NPC actor 名称，用于“Boss 可选中”锚点的目标选择。</summary>
    public async Task<Dictionary<int, string>> GetActorNamesAsync(string code, CancellationToken ct = default)
    {
        const string query = """
            query Actors($code: String!) {
              reportData {
                report(code: $code) {
                  masterData {
                    actors(type: "NPC") {
                      id
                      name
                    }
                  }
                }
              }
            }
            """;

        var data = await PostGraphqlAsync(query, new Dictionary<string, object?>
        {
            ["code"] = code,
        }, ct).ConfigureAwait(false);

        var names = new Dictionary<int, string>();
        var report = GetReportElement(data);
        if (report is null
            || !report.Value.TryGetProperty("masterData", out var masterData)
            || masterData.ValueKind != JsonValueKind.Object
            || !masterData.TryGetProperty("actors", out var actors)
            || actors.ValueKind != JsonValueKind.Array)
        {
            return names;
        }

        foreach (var actor in actors.EnumerateArray())
        {
            var id = GetInt(actor, "id");
            var name = GetString(actor, "name");
            if (id is not null && id.Value > 0 && !string.IsNullOrWhiteSpace(name))
                names[id.Value] = name;
        }

        return names;
    }

    public async Task<List<FflogsCastEvent>> GetCastsAsync(
        string code,
        FflogsFight fight,
        CancellationToken ct = default)
    {
        const string query = """
            query Casts($code: String!, $fight: Int!, $start: Float, $end: Float) {
              reportData {
                report(code: $code) {
                  events(
                    fightIDs: [$fight],
                    startTime: $start,
                    endTime: $end,
                    dataType: Casts,
                    hostilityType: Friendlies,
                    limit: 10000
                  ) {
                    data
                    nextPageTimestamp
                  }
                }
              }
            }
            """;

        var result = new List<FflogsCastEvent>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        double? nextStart = fight.StartTime;

        for (var page = 0; page < 50 && nextStart is not null; page++)
        {
            var data = await PostGraphqlAsync(query, new Dictionary<string, object?>
            {
                ["code"] = code,
                ["fight"] = fight.Id,
                ["start"] = nextStart.Value,
                ["end"] = fight.EndTime,
            }, ct).ConfigureAwait(false);

            var report = GetReportElement(data);
            if (report is null || !report.Value.TryGetProperty("events", out var events))
                break;

            var pages = events.ValueKind == JsonValueKind.Array
                ? events.EnumerateArray().ToList()
                : new List<JsonElement> { events };

            double? nextPageTimestamp = null;
            foreach (var pageElement in pages)
            {
                if (pageElement.ValueKind == JsonValueKind.String)
                {
                    using var pageDocument = JsonDocument.Parse(pageElement.GetString() ?? "null");
                    ParseEventsPage(pageDocument.RootElement.Clone(), result, seen);
                    continue;
                }

                if (pageElement.ValueKind != JsonValueKind.Object)
                    continue;

                ParseEventsPage(pageElement, result, seen);
                var pageNext = GetDouble(pageElement, "nextPageTimestamp");
                if (pageNext is > 0)
                    nextPageTimestamp = pageNext;
            }

            if (nextPageTimestamp is null || nextPageTimestamp.Value <= nextStart.Value)
                break;

            nextStart = nextPageTimestamp;
        }

        return result;
    }

    /// <summary>拉取敌方施放/读条事件（Casts, hostilityType: Enemies），用于阶段锚点的读条/技能ID触发。</summary>
    public async Task<List<FflogsCastEvent>> GetEnemyCastsAsync(
        string code,
        FflogsFight fight,
        CancellationToken ct = default)
    {
        const string query = """
            query EnemyCasts($code: String!, $fight: Int!, $start: Float, $end: Float) {
              reportData {
                report(code: $code) {
                  events(
                    fightIDs: [$fight],
                    startTime: $start,
                    endTime: $end,
                    dataType: Casts,
                    hostilityType: Enemies,
                    limit: 10000
                  ) {
                    data
                    nextPageTimestamp
                  }
                }
              }
            }
            """;

        var result = new List<FflogsCastEvent>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        double? nextStart = fight.StartTime;

        for (var page = 0; page < 100 && nextStart is not null; page++)
        {
            var data = await PostGraphqlAsync(query, new Dictionary<string, object?>
            {
                ["code"] = code,
                ["fight"] = fight.Id,
                ["start"] = nextStart.Value,
                ["end"] = fight.EndTime,
            }, ct).ConfigureAwait(false);

            var report = GetReportElement(data);
            if (report is null || !report.Value.TryGetProperty("events", out var events))
                break;

            var pages = events.ValueKind == JsonValueKind.Array
                ? events.EnumerateArray().ToList()
                : new List<JsonElement> { events };

            double? nextPageTimestamp = null;
            foreach (var pageElement in pages)
            {
                if (pageElement.ValueKind == JsonValueKind.String)
                {
                    using var pageDocument = JsonDocument.Parse(pageElement.GetString() ?? "null");
                    ParseEventsPage(pageDocument.RootElement.Clone(), result, seen);
                    continue;
                }

                if (pageElement.ValueKind != JsonValueKind.Object)
                    continue;

                ParseEventsPage(pageElement, result, seen);
                var pageNext = GetDouble(pageElement, "nextPageTimestamp");
                if (pageNext is > 0)
                    nextPageTimestamp = pageNext;
            }

            if (nextPageTimestamp is null || nextPageTimestamp.Value <= nextStart.Value)
                break;

            nextStart = nextPageTimestamp;
        }

        return result;
    }

    public async Task<List<FflogsDamageEvent>> GetDamageTakenAsync(
        string code,
        FflogsFight fight,
        CancellationToken ct = default)
    {
        const string query = """
            query DamageTaken($code: String!, $fight: Int!, $start: Float, $end: Float) {
              reportData {
                report(code: $code) {
                  events(
                    fightIDs: [$fight],
                    startTime: $start,
                    endTime: $end,
                    dataType: DamageTaken,
                    hostilityType: Friendlies,
                    limit: 10000
                  ) {
                    data
                    nextPageTimestamp
                  }
                }
              }
            }
            """;

        var result = new List<FflogsDamageEvent>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        double? nextStart = fight.StartTime;

        for (var page = 0; page < 50 && nextStart is not null; page++)
        {
            var data = await PostGraphqlAsync(query, new Dictionary<string, object?>
            {
                ["code"] = code,
                ["fight"] = fight.Id,
                ["start"] = nextStart.Value,
                ["end"] = fight.EndTime,
            }, ct).ConfigureAwait(false);

            var report = GetReportElement(data);
            if (report is null || !report.Value.TryGetProperty("events", out var events))
                break;

            var pages = events.ValueKind == JsonValueKind.Array
                ? events.EnumerateArray().ToList()
                : new List<JsonElement> { events };

            double? nextPageTimestamp = null;
            foreach (var pageElement in pages)
            {
                if (pageElement.ValueKind == JsonValueKind.String)
                {
                    using var pageDocument = JsonDocument.Parse(pageElement.GetString() ?? "null");
                    ParseDamageEventsPage(pageDocument.RootElement.Clone(), result, seen);
                    continue;
                }

                if (pageElement.ValueKind != JsonValueKind.Object)
                    continue;

                ParseDamageEventsPage(pageElement, result, seen);
                var pageNext = GetDouble(pageElement, "nextPageTimestamp");
                if (pageNext is > 0)
                    nextPageTimestamp = pageNext;
            }

            if (nextPageTimestamp is null || nextPageTimestamp.Value <= nextStart.Value)
                break;

            nextStart = nextPageTimestamp;
        }

        return result;
    }

    private static void ParseDamageEventsPage(
        JsonElement page,
        List<FflogsDamageEvent> output,
        HashSet<string> seen)
    {
        if (!page.TryGetProperty("data", out var dataElement))
            return;

        if (dataElement.ValueKind == JsonValueKind.String)
        {
            using var dataDocument = JsonDocument.Parse(dataElement.GetString() ?? "[]");
            AddDamageEvents(dataDocument.RootElement.Clone(), output, seen);
            return;
        }

        AddDamageEvents(dataElement, output, seen);
    }

    private static void AddDamageEvents(
        JsonElement dataElement,
        List<FflogsDamageEvent> output,
        HashSet<string> seen)
    {
        if (dataElement.ValueKind != JsonValueKind.Array)
            return;

        foreach (var ev in dataElement.EnumerateArray())
        {
            if (ev.ValueKind != JsonValueKind.Object)
                continue;

            var timestamp = GetDouble(ev, "timestamp");
            var abilityId = GetUInt(ev, "abilityGameID");
            if (timestamp is null || abilityId is null || abilityId.Value == 0)
                continue;

            var type = GetString(ev, "type") ?? string.Empty;
            var sourceId = GetInt(ev, "sourceID") ?? 0;
            var targetId = GetInt(ev, "targetID") ?? 0;

            var key = string.Create(CultureInfo.InvariantCulture,
                $"{timestamp.Value:0.###}|{type}|{sourceId}|{targetId}|{abilityId.Value}");
            if (!seen.Add(key))
                continue;

            output.Add(new FflogsDamageEvent
            {
                Timestamp = timestamp.Value,
                Type = type,
                SourceId = sourceId,
                TargetId = targetId,
                AbilityGameId = abilityId.Value,
                Amount = GetDouble(ev, "amount") ?? 0,
                UnmitigatedAmount = GetDouble(ev, "unmitigatedAmount") ?? 0,
                Absorbed = GetDouble(ev, "absorbed") ?? 0,
            });
        }
    }

    private static void ParseEventsPage(
        JsonElement page,
        List<FflogsCastEvent> output,
        HashSet<string> seen)
    {
        if (!page.TryGetProperty("data", out var dataElement))
            return;

        if (dataElement.ValueKind == JsonValueKind.String)
        {
            using var dataDocument = JsonDocument.Parse(dataElement.GetString() ?? "[]");
            AddEvents(dataDocument.RootElement.Clone(), output, seen);
            return;
        }

        AddEvents(dataElement, output, seen);
    }

    private static void AddEvents(
        JsonElement dataElement,
        List<FflogsCastEvent> output,
        HashSet<string> seen)
    {
        if (dataElement.ValueKind != JsonValueKind.Array)
            return;

        foreach (var ev in dataElement.EnumerateArray())
        {
            if (ev.ValueKind != JsonValueKind.Object)
                continue;

            var timestamp = GetDouble(ev, "timestamp");
            var abilityId = GetUInt(ev, "abilityGameID");
            if (timestamp is null || abilityId is null || abilityId.Value == 0)
                continue;

            var sourceId = GetInt(ev, "sourceID") ?? 0;
            var targetId = GetInt(ev, "targetID") ?? 0;
            var type = GetString(ev, "type") ?? string.Empty;

            var key = string.Create(CultureInfo.InvariantCulture,
                $"{timestamp.Value:0.###}|{type}|{sourceId}|{abilityId.Value}|{targetId}");
            if (!seen.Add(key))
                continue;

            output.Add(new FflogsCastEvent
            {
                Timestamp = timestamp.Value,
                Type = type,
                SourceId = sourceId,
                TargetId = targetId,
                AbilityGameId = abilityId.Value,
            });
        }
    }

    private static List<FflogsPhaseTransition> ParsePhaseTransitions(JsonElement fight)
    {
        var result = new List<FflogsPhaseTransition>();
        if (!fight.TryGetProperty("phaseTransitions", out var phaseTransitions)
            || phaseTransitions.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var phase in phaseTransitions.EnumerateArray())
        {
            var startTime = GetDouble(phase, "startTime");
            if (startTime is null)
                continue;

            result.Add(new FflogsPhaseTransition
            {
                Id = GetInt(phase, "id") ?? 0,
                StartTime = startTime.Value,
            });
        }

        result.Sort(static (a, b) => a.StartTime.CompareTo(b.StartTime));
        return result;
    }

    private static List<FflogsPlayer> ParsePlayerDetails(JsonElement details)
    {
        JsonElement root = details;
        if (root.ValueKind == JsonValueKind.String)
        {
            using var document = JsonDocument.Parse(root.GetString() ?? "null");
            root = document.RootElement.Clone();
        }

        for (var depth = 0; depth < 5; depth++)
        {
            if (root.ValueKind != JsonValueKind.Object)
                break;

            if (root.TryGetProperty("tanks", out _)
                || root.TryGetProperty("healers", out _)
                || root.TryGetProperty("dps", out _)
                || root.TryGetProperty("players", out _))
            {
                break;
            }

            if (root.TryGetProperty("playerDetails", out var innerDetails))
            {
                root = innerDetails;
                continue;
            }

            if (root.TryGetProperty("data", out var data))
            {
                root = data;
                continue;
            }

            break;
        }

        var result = new List<FflogsPlayer>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void ParseArray(string propertyName, string role)
        {
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty(propertyName, out var array)
                || array.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    continue;

                var name = GetString(item, "name") ?? string.Empty;
                if (name.Length == 0)
                    continue;

                var type = GetString(item, "type")
                           ?? GetString(item, "job")
                           ?? string.Empty;

                if (type.Length == 0
                    && item.TryGetProperty("specs", out var specs)
                    && specs.ValueKind == JsonValueKind.Array
                    && specs.GetArrayLength() > 0)
                {
                    var firstSpec = specs[0];
                    if (firstSpec.ValueKind == JsonValueKind.Object)
                        type = GetString(firstSpec, "spec") ?? type;
                }

                var actorId = GetInt(item, "id")
                              ?? GetInt(item, "actorID")
                              ?? GetInt(item, "actorId")
                              ?? 0;

                var key = $"{role}|{actorId}|{name}|{type}";
                if (!seen.Add(key))
                    continue;

                result.Add(new FflogsPlayer
                {
                    ActorId = actorId,
                    Name = name,
                    Type = type,
                    Role = role,
                });
            }
        }

        ParseArray("tanks", "tank");
        ParseArray("healers", "healer");
        ParseArray("dps", "dps");

        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("players", out var players)
            && players.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in players.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    continue;

                var name = GetString(item, "name") ?? string.Empty;
                if (name.Length == 0)
                    continue;

                var actorId = GetInt(item, "id") ?? GetInt(item, "actorID") ?? 0;
                var type = GetString(item, "type") ?? string.Empty;
                var key = $"player|{actorId}|{name}|{type}";
                if (!seen.Add(key))
                    continue;

                result.Add(new FflogsPlayer
                {
                    ActorId = actorId,
                    Name = name,
                    Type = type,
                    Role = "player",
                });
            }
        }

        return result;
    }

    private async Task<JsonElement> PostGraphqlAsync(
        string query,
        Dictionary<string, object?> variables,
        CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new { query, variables });

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var token = await GetAccessTokenAsync(false, ct).ConfigureAwait(false);

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/v2/client");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

            HttpResponseMessage response;
            try
            {
                response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct)
                    .ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new FflogsException($"无法连接 FFLogs：{ex.Message}", ex);
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new FflogsException("FFLogs 请求超时，请检查网络或稍后重试。", ex);
            }

            using (response)
            {
                var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

                if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
                {
                    await InvalidateTokenAsync(token).ConfigureAwait(false);
                    log?.Debug("FFLogs token 失效，正在刷新并重试。");
                    continue;
                }

                if ((response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
                    && attempt < 2)
                {
                    var seconds = GetRetryAfterSeconds(response);
                    if (seconds < 0)
                        seconds = 1 + attempt;
                    log?.Debug($"FFLogs 返回 {(int)response.StatusCode}，{seconds:0.#} 秒后重试。");
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(seconds, 30)), ct).ConfigureAwait(false);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                    throw MapHttpError(response.StatusCode, text, isTokenRequest: false);

                return ParseGraphqlResponse(text);
            }
        }

        throw new FflogsException("FFLogs 请求失败：重试多次后仍未成功，请稍后再试。");
    }

    private async Task<string> GetAccessTokenAsync(bool forceRefresh, CancellationToken ct)
    {
        if (clientId.Length == 0 || clientSecret.Length == 0)
            throw new FflogsException("请先在设置中填写 FFLogs Client ID 和 Client Secret。");

        await tokenSemaphore.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!forceRefresh
                && accessToken.Length > 0
                && DateTime.UtcNow < tokenExpiresUtc)
            {
                return accessToken;
            }

            var body = await RequestTokenAsync(ct).ConfigureAwait(false);
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;

            if (!root.TryGetProperty("access_token", out var tokenElement)
                || tokenElement.GetString() is not { Length: > 0 } newToken)
            {
                throw new FflogsException("FFLogs 认证响应中没有 access_token，请检查 API 凭据。");
            }

            var expiresIn = GetDouble(root, "expires_in") ?? 3600;
            accessToken = newToken;
            tokenExpiresUtc = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn - 60));
            log?.Debug("FFLogs OAuth token 已刷新。");
            return accessToken;
        }
        finally
        {
            tokenSemaphore.Release();
        }
    }

    private async Task<string> RequestTokenAsync(CancellationToken ct)
    {
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{clientSecret}"));

        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/oauth/token");
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
            request.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
            });

            HttpResponseMessage response;
            try
            {
                response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct)
                    .ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new FflogsException($"无法连接 FFLogs 认证服务器：{ex.Message}", ex);
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new FflogsException("连接 FFLogs 认证服务器超时，请检查网络。", ex);
            }

            using (response)
            {
                var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                    return text;

                if ((response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
                    && attempt < 2)
                {
                    var seconds = GetRetryAfterSeconds(response);
                    if (seconds < 0)
                        seconds = 1 + attempt;
                    log?.Debug($"FFLogs OAuth 返回 {(int)response.StatusCode}，{seconds:0.#} 秒后重试。");
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(seconds, 30)), ct).ConfigureAwait(false);
                    continue;
                }

                throw MapHttpError(response.StatusCode, text, isTokenRequest: true);
            }
        }

        throw new FflogsException("FFLogs 认证失败：重试多次后仍未成功，请稍后再试。");
    }

    private async Task InvalidateTokenAsync(string usedToken)
    {
        await tokenSemaphore.WaitAsync().ConfigureAwait(false);
        try
        {
            if (string.Equals(accessToken, usedToken, StringComparison.Ordinal))
            {
                accessToken = string.Empty;
                tokenExpiresUtc = DateTime.MinValue;
            }
        }
        finally
        {
            tokenSemaphore.Release();
        }
    }

    private static JsonElement ParseGraphqlResponse(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;

            if (root.TryGetProperty("errors", out var errors)
                && errors.ValueKind == JsonValueKind.Array
                && errors.GetArrayLength() > 0)
            {
                var messages = new List<string>();
                foreach (var error in errors.EnumerateArray())
                {
                    var message = error.ValueKind == JsonValueKind.Object
                        ? GetString(error, "message")
                        : error.ToString();
                    if (!string.IsNullOrWhiteSpace(message))
                        messages.Add(message);
                }

                throw new FflogsException("FFLogs GraphQL 返回错误：" +
                                          (messages.Count > 0 ? string.Join("；", messages) : "未知错误"));
            }

            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                throw new FflogsException("FFLogs 返回数据为空，请稍后再试。");

            return data.Clone();
        }
        catch (JsonException ex)
        {
            throw new FflogsException("FFLogs 返回了无法解析的内容，可能被网络或网页验证拦截。", ex);
        }
    }

    private static FflogsException MapHttpError(HttpStatusCode statusCode, string body, bool isTokenRequest)
    {
        var code = (int)statusCode;
        var detail = ExtractErrorDetail(body);

        if (isTokenRequest)
        {
            var oauthError = ExtractOAuthError(body);
            if (oauthError.Equals("invalid_client", StringComparison.OrdinalIgnoreCase))
            {
                return new FflogsException(
                    "FFLogs 认证失败：Client ID 或 Client Secret 无效。请确认填写的是 API Client 页面生成的 Client ID（不是应用名称 / Client Name）和对应的 Client Secret。");
            }

            if (oauthError.Equals("unauthorized_client", StringComparison.OrdinalIgnoreCase))
            {
                return new FflogsException(
                    "FFLogs 认证失败：这个 API Client 不允许使用 client_credentials 授权（unauthorized_client）。请重新创建客户端，并确认不要勾选“Public Client (PKCE only)”。");
            }

            if (oauthError.Length > 0)
                return new FflogsException($"FFLogs 认证失败（{code} {oauthError}）：{detail}");
        }

        var message = code switch
        {
            400 when isTokenRequest => "FFLogs 认证失败（400）：Client ID 或 Client Secret 无效。",
            401 when isTokenRequest => "FFLogs 认证失败（401）：Client ID 或 Client Secret 无效。",
            401 => "FFLogs 认证失败（401）：API 凭据无效或已过期，请检查设置。",
            403 => "FFLogs 拒绝访问（403）：该报告不是公开报告，或没有读取权限。",
            404 => "FFLogs 未找到内容（404）：请检查报告链接、报告代码或 API 域名。",
            429 => "FFLogs 请求过于频繁（429）：已触发限流，请稍后再试。",
            >= 500 => $"FFLogs 服务器暂时不可用（{code}）：请稍后重试。",
            _ when isTokenRequest => $"FFLogs 认证失败（{code}）。",
            _ => $"FFLogs 请求失败（{code}）。",
        };

        if (detail.Length > 0 && code < 500 && code is not (401 or 403 or 404 or 429))
            message += $" 详情：{detail}";

        return new FflogsException(message);
    }

    private static string ExtractErrorDetail(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return string.Empty;

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;

            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
            {
                var parts = new List<string>();
                foreach (var error in errors.EnumerateArray())
                {
                    var message = error.ValueKind == JsonValueKind.Object
                        ? GetString(error, "message")
                        : error.ToString();
                    if (!string.IsNullOrWhiteSpace(message))
                        parts.Add(message);
                }

                return Truncate(string.Join("；", parts), 300);
            }

            if (root.TryGetProperty("error", out var errorElement))
                return Truncate(errorElement.ValueKind == JsonValueKind.String
                    ? errorElement.GetString() ?? string.Empty
                    : errorElement.ToString(), 300);

            if (root.TryGetProperty("message", out var messageElement))
                return Truncate(messageElement.GetString() ?? string.Empty, 300);

            return Truncate(root.ToString(), 300);
        }
        catch (JsonException)
        {
            return Truncate(body, 300);
        }
    }

    private static string ExtractOAuthError(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return string.Empty;

        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.String)
            {
                return error.GetString() ?? string.Empty;
            }
        }
        catch (JsonException)
        {
        }

        return string.Empty;
    }

    private static double GetRetryAfterSeconds(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delta)
            return Math.Clamp(delta.TotalSeconds, 0, 30);
        if (retryAfter?.Date is { } date)
            return Math.Clamp((date - DateTimeOffset.UtcNow).TotalSeconds, 0, 30);
        return -1;
    }

    private static JsonElement? GetReportElement(JsonElement data)
    {
        if (!data.TryGetProperty("reportData", out var reportData)
            || reportData.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!reportData.TryGetProperty("report", out var report)
            || report.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return report;
    }

    private static string? GetString(JsonElement obj, string property)
    {
        if (obj.ValueKind == JsonValueKind.Object
            && obj.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        return null;
    }

    private static double? GetDouble(JsonElement obj, string property)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(property, out var value))
            return null;

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number))
            return number;

        if (value.ValueKind == JsonValueKind.String
            && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
        {
            return number;
        }

        return null;
    }

    private static int? GetInt(JsonElement obj, string property)
    {
        var value = GetDouble(obj, property);
        if (value is null || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
            return null;
        return (int)value.Value;
    }

    private static uint? GetUInt(JsonElement obj, string property)
    {
        var value = GetDouble(obj, property);
        if (value is null || value.Value < 0 || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
            return null;
        return (uint)value.Value;
    }

    private static bool? GetBool(JsonElement obj, string property)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(property, out var value))
            return null;

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(value.GetString(), out var parsed) => parsed,
            _ => null,
        };
    }

    private static string Truncate(string value, int maxLength)
    {
        value = value.ReplaceLineEndings(" ").Trim();
        return value.Length <= maxLength ? value : value[..maxLength] + "…";
    }
}
