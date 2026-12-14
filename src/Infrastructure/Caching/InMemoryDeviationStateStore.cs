using System.Collections.Concurrent;
using TransitRouting.Domain.Interfaces;

namespace TransitRouting.Infrastructure.Caching;

/// <summary>
/// Implementación local del contador de desvíos consecutivos para entornos
/// de desarrollo o despliegues single-node sin Redis. No es consistente
/// entre réplicas: en producción debe usarse RedisDeviationStateStore.
/// </summary>
public sealed class InMemoryDeviationStateStore : IDeviationStateStore
{
    private sealed record StreakState(int Count, DateTime LastSeenUtc);

    private readonly ConcurrentDictionary<string, StreakState> _streaks = new();

    public Task<(int ConsecutiveOutliers, bool IsDeviated)> RegisterObservationAsync(
        string vehicleId,
        bool isOutlier,
        int requiredConsecutive,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        if (!isOutlier)
        {
            _streaks.TryRemove(vehicleId, out _);
            return Task.FromResult((0, false));
        }

        int streak = _streaks.AddOrUpdate(
            vehicleId,
            _ => new StreakState(1, now),
            (_, existing) => (now - existing.LastSeenUtc) > TimeSpan.FromMinutes(10)
                ? new StreakState(1, now)
                : existing with { Count = existing.Count + 1, LastSeenUtc = now }).Count;

        return Task.FromResult((streak, streak >= requiredConsecutive));
    }
}
