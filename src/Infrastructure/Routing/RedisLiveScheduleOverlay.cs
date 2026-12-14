using TransitRouting.Domain.Routing;

namespace TransitRouting.Infrastructure.Routing;

/// <summary>
/// Overlay de horarios en vivo compartido entre réplicas mediante Redis.
/// Resuelve la inconsistencia de estado cuando webapi corre con replicas > 1:
/// el ingestor de telemetría escribe retrasos/bloqueos y TODAS las réplicas
/// de planificación los leen del mismo almacén.
/// Mantiene una caché local de corta TTL para no penalizar el hot-path de RAPTOR.
/// </summary>
public sealed class RedisLiveScheduleOverlay(
    StackExchange.Redis.IConnectionMultiplexer redis,
    TimeSpan? cacheTtl = null) : ILiveScheduleOverlay, IDisposable
{
    private const string DelayKeyPrefix = "live:delay:";
    private const string BlockedKeyPrefix = "live:blocked:";

    private readonly TimeSpan _cacheTtl = cacheTtl ?? TimeSpan.FromSeconds(5);
    private readonly Dictionary<(string TripId, int StopSequence), (int Delay, DateTime ExpiresAt)> _delayCache = new();
    private readonly Dictionary<(string TripId, string StopId), (bool Blocked, DateTime ExpiresAt)> _blockedCache = new();
    private readonly object _cacheLock = new();

    public void SetDelay(string tripId, int stopSequence, int delaySeconds)
    {
        var db = redis.GetDatabase();
        db.StringSet(DelayKeyPrefix + tripId + ":" + stopSequence, delaySeconds, TimeSpan.FromHours(26));

        lock (_cacheLock)
        {
            _delayCache[(tripId, stopSequence)] = (delaySeconds, DateTime.UtcNow.Add(_cacheTtl));
        }
    }

    public void SetSegmentBlockedOrDeviated(string tripId, string stopId, bool isBlocked)
    {
        var db = redis.GetDatabase();
        string key = BlockedKeyPrefix + tripId + ":" + stopId;
        if (isBlocked)
            db.StringSet(key, 1, TimeSpan.FromHours(26));
        else
            db.KeyDelete(key);

        lock (_cacheLock)
        {
            _blockedCache[(tripId, stopId)] = (isBlocked, DateTime.UtcNow.Add(_cacheTtl));
        }
    }

    public int GetDelaySeconds(string tripId, int stopSequence)
    {
        var key = (tripId, stopSequence);
        var now = DateTime.UtcNow;

        lock (_cacheLock)
        {
            if (_delayCache.TryGetValue(key, out var hit) && hit.ExpiresAt > now)
                return hit.Delay;
        }

        var db = redis.GetDatabase();
        var value = db.StringGet(DelayKeyPrefix + tripId + ":" + stopSequence);
        int delay = value.IsNullOrEmpty ? 0 : (int)value;

        lock (_cacheLock)
        {
            _delayCache[key] = (delay, now.Add(_cacheTtl));
        }

        return delay;
    }

    public bool IsSegmentBlockedOrDeviated(string tripId, string stopId)
    {
        var key = (tripId, stopId);
        var now = DateTime.UtcNow;

        lock (_cacheLock)
        {
            if (_blockedCache.TryGetValue(key, out var hit) && hit.ExpiresAt > now)
                return hit.Blocked;
        }

        var db = redis.GetDatabase();
        bool blocked = !db.StringGet(BlockedKeyPrefix + tripId + ":" + stopId).IsNullOrEmpty;

        lock (_cacheLock)
        {
            _blockedCache[key] = (blocked, now.Add(_cacheTtl));
        }

        return blocked;
    }

    public void Dispose()
    {
        lock (_cacheLock)
        {
            _delayCache.Clear();
            _blockedCache.Clear();
        }
    }
}
