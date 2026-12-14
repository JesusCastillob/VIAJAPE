using TransitRouting.Domain.Entities;

namespace TransitRouting.Domain.Interfaces;

public interface ITransitTelemetryRepository
{
    Task<RouteMetricsSnapshot?> GetRouteMetricsAsync(
        GpsPing ping,
        string targetStopId,
        CancellationToken cancellationToken = default);
}

public interface IDeviationStateStore
{
    Task<(int ConsecutiveOutliers, bool IsDeviated)> RegisterObservationAsync(
        string vehicleId,
        bool isOutlier,
        int requiredConsecutive,
        CancellationToken cancellationToken = default);
}

public interface ILiveEtaPublisher
{
    Task PublishStopEtaAsync(
        TelemetryEvaluationResult result,
        CancellationToken cancellationToken = default);

    Task PublishVehiclePositionAsync(
        string routeId,
        GpsPing ping,
        bool isDeviated,
        int delaySeconds = 0,
        CancellationToken cancellationToken = default);
}
