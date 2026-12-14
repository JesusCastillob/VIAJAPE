using StackExchange.Redis;
using TransitRouting.Domain.Interfaces;

namespace TransitRouting.Infrastructure.Caching;

public sealed class RedisDeviationStateStore(IConnectionMultiplexer redis) : IDeviationStateStore
{
    public async Task<(int ConsecutiveOutliers, bool IsDeviated)> RegisterObservationAsync(
        string vehicleId,
        bool isOutlier,
        int requiredConsecutive,
        CancellationToken cancellationToken = default)
    {
        var db = redis.GetDatabase();
        string streakKey = $"deviation:streak:{vehicleId}";
        string stateKey = $"deviation:active:{vehicleId}";

        if (!isOutlier)
        {
            await db.KeyDeleteAsync([streakKey, stateKey]);
            return (0, false);
        }

        long streak = await db.StringIncrementAsync(streakKey);
        await db.KeyExpireAsync(streakKey, TimeSpan.FromMinutes(10));

        bool isDeviated = streak >= requiredConsecutive;
        if (isDeviated)
        {
            await db.StringSetAsync(stateKey, "1", TimeSpan.FromMinutes(15));
        }

        return ((int)streak, isDeviated);
    }
}
