using System.Collections.Concurrent;
using TransitRouting.Domain.Routing;

namespace TransitRouting.Infrastructure.Routing;

public sealed class InMemoryLiveScheduleOverlay : ILiveScheduleOverlay
{
    private readonly ConcurrentDictionary<(string TripId, int StopSequence), int> _delaysByTripStop = new();
    private readonly ConcurrentDictionary<(string TripId, string StopId), bool> _blockedSegments = new();

    public void SetDelay(string tripId, int stopSequence, int delaySeconds)
        => _delaysByTripStop[(tripId, stopSequence)] = delaySeconds;

    public void SetSegmentBlockedOrDeviated(string tripId, string stopId, bool isBlocked)
        => _blockedSegments[(tripId, stopId)] = isBlocked;

    public int GetDelaySeconds(string tripId, int stopSequence)
        => _delaysByTripStop.TryGetValue((tripId, stopSequence), out int delay) ? delay : 0;

    public bool IsSegmentBlockedOrDeviated(string tripId, string stopId)
        => _blockedSegments.TryGetValue((tripId, stopId), out bool blocked) && blocked;
}
