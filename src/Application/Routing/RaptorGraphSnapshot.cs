using TransitRouting.Domain.Routing;

namespace TransitRouting.Application.Routing;

public sealed class RaptorGraphSnapshot(
    IReadOnlyDictionary<string, IReadOnlyList<RouteTripSchedule>> schedulesByRoute,
    IReadOnlyDictionary<string, IReadOnlyList<string>> routesByStop,
    IReadOnlyDictionary<string, IReadOnlyList<FootpathTransfer>> transfersByStop,
    IReadOnlyDictionary<string, FareRule> fareRulesByRoute,
    DateTimeOffset loadedAt)
{
    public IReadOnlyDictionary<string, IReadOnlyList<RouteTripSchedule>> SchedulesByRoute { get; } = schedulesByRoute;
    public IReadOnlyDictionary<string, IReadOnlyList<string>> RoutesByStop { get; } = routesByStop;
    public IReadOnlyDictionary<string, IReadOnlyList<FootpathTransfer>> TransfersByStop { get; } = transfersByStop;
    public IReadOnlyDictionary<string, FareRule> FareRulesByRoute { get; } = fareRulesByRoute;
    public DateTimeOffset LoadedAt { get; } = loadedAt;

    public RaptorRouter CreateRouter(ILiveScheduleOverlay? liveOverlay = null)
        => new(SchedulesByRoute, RoutesByStop, TransfersByStop, liveOverlay);

    public MultiCriteriaRaptorRouter CreateMultiCriteriaRouter(ILiveScheduleOverlay? liveOverlay = null)
        => new(
            SchedulesByRoute,
            RoutesByStop,
            TransfersByStop,
            new StandardTransitFarePolicy(FareRulesByRoute),
            liveOverlay);
}

public interface IRaptorGraphProvider
{
    RaptorGraphSnapshot Current { get; }
    Task ReloadAsync(CancellationToken cancellationToken = default);
}
