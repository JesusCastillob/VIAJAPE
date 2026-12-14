namespace TransitRouting.Domain.Routing;

public interface ILiveScheduleOverlay
{
    int GetDelaySeconds(string tripId, int stopSequence);
    bool IsSegmentBlockedOrDeviated(string tripId, string stopId);
}

public sealed class EmptyLiveScheduleOverlay : ILiveScheduleOverlay
{
    public static readonly EmptyLiveScheduleOverlay Instance = new();
    public int GetDelaySeconds(string tripId, int stopSequence) => 0;
    public bool IsSegmentBlockedOrDeviated(string tripId, string stopId) => false;
}
