using System;
using System.Collections.Generic;
using System.Linq;

namespace MitTimelineCN;

/// <summary>
/// 从 FFLogs 的 DamageTaken 事件中提取减伤相关的机制时间点：
/// - 同一时间窗口内命中 4 人及以上 → 团伤（包含“坦克大伤害 + 全团掉血”的挡枪机制）
/// - 只命中坦克（1~2 人）、且单次伤害/该技能在整场的最高伤害达到阈值 → 死刑
/// 同一技能连续命中（间隔 ≤ 3.5s，单段最多 6s）合并，再按时间窗口合并不同技能的命中。
/// </summary>
public static class FflogsMechanicsExtractor
{
    private const double BurstGapSeconds = 3.5;
    private const double BurstMaxSpanSeconds = 6.0;
    private const double ClusterMergeGapSeconds = 1.0;
    private const double ClusterMaxSpanSeconds = 8.0;
    private const double TankbusterMinDamage = 40_000;

    public static List<MechanicMarker> Extract(
        FflogsFight fight,
        IReadOnlyList<FflogsDamageEvent> events,
        IReadOnlySet<int> playerActorIds,
        IReadOnlySet<int> tankActorIds,
        IReadOnlyDictionary<uint, string> abilityNames)
    {
        var result = new List<MechanicMarker>();
        if (events.Count == 0 || playerActorIds.Count == 0)
            return result;

        var damageByAbility = new Dictionary<uint, double>();
        var eventsByAbility = new Dictionary<uint, List<FflogsDamageEvent>>();

        foreach (var ev in events)
        {
            if (!string.Equals(ev.Type, "damage", StringComparison.OrdinalIgnoreCase))
                continue;
            if (ev.AbilityGameId == 0 || ev.TargetId <= 0)
                continue;
            if (!playerActorIds.Contains(ev.TargetId))
                continue;

            // 玩家的技能/防御技能产生的“伤害”事件不计入 Boss 机制
            if (ev.SourceId > 0 && playerActorIds.Contains(ev.SourceId))
                continue;

            abilityNames.TryGetValue(ev.AbilityGameId, out var abilityName);
            var normalizedName = MitigationLibrary.NormalizeName(abilityName ?? string.Empty);
            if (normalizedName is "攻击" or "attack")
                continue;

            if (MitigationLibrary.FindById(ev.AbilityGameId) is not null)
                continue;

            var damageValue = GetDamageValue(ev);
            if (!damageByAbility.TryGetValue(ev.AbilityGameId, out var previousMax) || damageValue > previousMax)
                damageByAbility[ev.AbilityGameId] = damageValue;

            if (!eventsByAbility.TryGetValue(ev.AbilityGameId, out var list))
            {
                list = new List<FflogsDamageEvent>();
                eventsByAbility[ev.AbilityGameId] = list;
            }

            list.Add(ev);
        }

        if (eventsByAbility.Count == 0)
            return result;

        // 按技能分 burst：同一技能连续命中合并，但单段不超过 6 秒，避免无限连锁
        var bursts = new List<Burst>();
        foreach (var (abilityId, list) in eventsByAbility)
        {
            list.Sort(static (a, b) => a.Timestamp.CompareTo(b.Timestamp));
            var current = new List<FflogsDamageEvent>();

            foreach (var ev in list)
            {
                if (current.Count > 0
                    && ((ev.Timestamp - current[^1].Timestamp) / 1000.0 > BurstGapSeconds
                        || (ev.Timestamp - current[0].Timestamp) / 1000.0 > BurstMaxSpanSeconds))
                {
                    bursts.Add(CreateBurst(abilityId, current));
                    current = new List<FflogsDamageEvent>();
                }

                current.Add(ev);
            }

            if (current.Count > 0)
                bursts.Add(CreateBurst(abilityId, current));
        }

        bursts.Sort(static (a, b) =>
        {
            var compare = a.StartTimestamp.CompareTo(b.StartTimestamp);
            return compare != 0 ? compare : a.EndTimestamp.CompareTo(b.EndTimestamp);
        });

        // 跨技能合并同一时间窗口内的伤害，这样“坦克大伤害 + 全团掉血”会合并成一个团伤机制
        var clusters = new List<Cluster>();
        foreach (var burst in bursts)
        {
            if (clusters.Count == 0
                || burst.StartTimestamp > clusters[^1].EndTimestamp + ClusterMergeGapSeconds * 1000.0
                || burst.StartTimestamp > clusters[^1].StartTimestamp + ClusterMaxSpanSeconds * 1000.0)
            {
                var cluster = new Cluster
                {
                    StartTimestamp = burst.StartTimestamp,
                    EndTimestamp = burst.EndTimestamp,
                };
                cluster.AddBurst(burst);
                clusters.Add(cluster);
            }
            else
            {
                var cluster = clusters[^1];
                cluster.EndTimestamp = Math.Max(cluster.EndTimestamp, burst.EndTimestamp);
                cluster.AddBurst(burst);
            }
        }

        foreach (var cluster in clusters)
        {
            if (cluster.Targets.Count == 0)
                continue;

            var kind = Classify(cluster, tankActorIds, damageByAbility);
            if (kind is null)
                continue;

            var representative = kind == MechanicKind.Raidwide
                ? cluster.Bursts.OrderByDescending(static b => b.TotalDamage).ThenBy(static b => b.StartTimestamp).First()
                : cluster.Bursts.OrderByDescending(static b => b.MaxDamage).ThenBy(static b => b.StartTimestamp).First();

            var timeSeconds = (cluster.StartTimestamp - fight.StartTime) / 1000.0;
            if (timeSeconds < -0.5)
                continue;

            var name = abilityNames.TryGetValue(representative.AbilityId, out var abilityName)
                       && !string.IsNullOrWhiteSpace(abilityName)
                ? abilityName
                : $"Ability {representative.AbilityId}";

            result.Add(new MechanicMarker
            {
                TimeSeconds = Math.Round(Math.Max(0, timeSeconds), 2),
                Name = name,
                Kind = kind.Value,
                Source = MechanicMarkerSource.Import,
                AbilityGameId = representative.AbilityId,
                TargetActorIds = cluster.Targets.OrderBy(static id => id).ToList(),
                TargetCount = cluster.Targets.Count,
                MaxDamage = cluster.MaxDamage,
                TotalDamage = cluster.TotalDamage,
            });
        }

        result.Sort(static (a, b) => a.TimeSeconds.CompareTo(b.TimeSeconds));
        return result;
    }

    private static MechanicKind? Classify(
        Cluster cluster,
        IReadOnlySet<int> tankActorIds,
        IReadOnlyDictionary<uint, double> damageByAbility)
    {
        if (cluster.Targets.Count >= 4)
            return MechanicKind.Raidwide;

        if (tankActorIds.Count == 0
            || cluster.Targets.Count > 2
            || !cluster.Targets.IsSubsetOf(tankActorIds))
        {
            return null;
        }

        var maxAbilityDamage = 0d;
        foreach (var burst in cluster.Bursts)
        {
            if (damageByAbility.TryGetValue(burst.AbilityId, out var value) && value > maxAbilityDamage)
                maxAbilityDamage = value;
        }

        var damageForClassification = Math.Max(cluster.MaxDamage, maxAbilityDamage);
        return damageForClassification >= TankbusterMinDamage ? MechanicKind.Tankbuster : null;
    }

    private static Burst CreateBurst(uint abilityId, List<FflogsDamageEvent> events)
    {
        var burst = new Burst
        {
            AbilityId = abilityId,
            StartTimestamp = events[0].Timestamp,
            EndTimestamp = events[^1].Timestamp,
        };

        foreach (var ev in events)
        {
            burst.Targets.Add(ev.TargetId);
            var damageValue = GetDamageValue(ev);
            burst.TotalDamage += damageValue;
            if (damageValue > burst.MaxDamage)
                burst.MaxDamage = damageValue;
        }

        return burst;
    }

    private static double GetDamageValue(FflogsDamageEvent ev)
    {
        return Math.Max(ev.UnmitigatedAmount, ev.Amount + ev.Absorbed);
    }

    private sealed class Burst
    {
        public uint AbilityId { get; init; }
        public double StartTimestamp { get; init; }
        public double EndTimestamp { get; init; }
        public HashSet<int> Targets { get; } = new();
        public double MaxDamage { get; set; }
        public double TotalDamage { get; set; }
    }

    private sealed class Cluster
    {
        public double StartTimestamp { get; init; }
        public double EndTimestamp { get; set; }
        public HashSet<int> Targets { get; } = new();
        public List<Burst> Bursts { get; } = new();
        public double MaxDamage { get; private set; }
        public double TotalDamage { get; private set; }

        public void AddBurst(Burst burst)
        {
            Bursts.Add(burst);
            Targets.UnionWith(burst.Targets);
            TotalDamage += burst.TotalDamage;
            if (burst.MaxDamage > MaxDamage)
                MaxDamage = burst.MaxDamage;
        }
    }
}
