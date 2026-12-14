namespace TransitRouting.Domain.Entities;

public sealed record GpsPing(
    string VehicleId,
    string TripId,
    double Latitude,
    double Longitude,
    double SpeedMetersPerSecond,
    DateTimeOffset RecordedAt
);

public sealed record RouteMetricsSnapshot(
    string RouteId,
    string TripId,
    string StopId,
    double DistanceToRouteMeters,
    double RemainingMeters,
    int StopsAhead,
    double? HistoricalSpeedMetersPerSecond
);

public sealed record TelemetryEvaluationResult(
    string VehicleId,
    string TripId,
    string StopId,
    double DistanceToRouteMeters,
    bool IsDeviated,
    int? EtaSeconds,
    string Confidence
);
