using TransitRouting.Domain.Entities;
using TransitRouting.Domain.Interfaces;
using TransitRouting.Domain.Services;

namespace TransitRouting.Application.UseCases.Telemetry;

public sealed record EvaluateTelemetryCommand(
    string VehicleId,
    string TripId,
    string TargetStopId,
    double Latitude,
    double Longitude,
    double SpeedMetersPerSecond,
    DateTimeOffset RecordedAt
);

public sealed class EvaluateTelemetryUseCase(
    ITransitTelemetryRepository telemetryRepository,
    IDeviationStateStore deviationStore,
    EtaCalculationService etaService,
    ILiveEtaPublisher etaPublisher,
    double deviationThresholdMeters = 120.0,
    int consecutiveOutliersRequired = 3)
{
    public async Task<TelemetryEvaluationResult> ExecuteAsync(
        EvaluateTelemetryCommand command,
        CancellationToken cancellationToken = default)
    {
        var ping = new GpsPing(
            command.VehicleId,
            command.TripId,
            command.Latitude,
            command.Longitude,
            command.SpeedMetersPerSecond,
            command.RecordedAt);

        var metrics = await telemetryRepository.GetRouteMetricsAsync(
            ping,
            command.TargetStopId,
            cancellationToken)
            ?? throw new InvalidOperationException(
                $"No se encontraron datos de ruta para TripId={command.TripId} y StopId={command.TargetStopId}");

        bool isOutlier = metrics.DistanceToRouteMeters > deviationThresholdMeters;
        var (_, isDeviated) = await deviationStore.RegisterObservationAsync(
            ping.VehicleId,
            isOutlier,
            consecutiveOutliersRequired,
            cancellationToken);

        var (etaSeconds, confidence) = etaService.Calculate(ping, metrics, isDeviated);

        var result = new TelemetryEvaluationResult(
            ping.VehicleId,
            ping.TripId,
            command.TargetStopId,
            Math.Round(metrics.DistanceToRouteMeters, 1),
            isDeviated,
            etaSeconds,
            confidence);

        await etaPublisher.PublishStopEtaAsync(result, cancellationToken);
        await etaPublisher.PublishVehiclePositionAsync(metrics.RouteId, ping, isDeviated, 0, cancellationToken);

        return result;
    }
}
