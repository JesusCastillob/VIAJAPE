using TransitRouting.Application.Abstractions;
using TransitRouting.Domain.Entities;
using TransitRouting.Domain.Interfaces;
using TransitRouting.Domain.Routing;
using TransitRouting.Domain.Services;

namespace TransitRouting.Application.UseCases.Telemetry;

public sealed record EvaluateTelemetryCommand(
    string VehicleId,
    string TripId,
    string TargetStopId,
    double Latitude,
    double Longitude,
    double SpeedMetersPerSecond,
    DateTimeOffset RecordedAt,
    /// <summary>Retraso acumulado del viaje (segundos) reportado por el operador, si aplica.</summary>
    int? LiveDelaySeconds = null,
    /// <summary>Secuencia de la parada objetivo dentro del viaje, requerida para propagar el retraso al overlay de ruteo.</summary>
    int? TargetStopSequence = null
);

public sealed class EvaluateTelemetryUseCase(
    ITransitTelemetryRepository telemetryRepository,
    IDeviationStateStore deviationStore,
    ILiveScheduleOverlay liveOverlay,
    EtaCalculationService etaService,
    ILiveEtaPublisher etaPublisher,
    ITelemetryPipelineOptions options)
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

        bool isOutlier = metrics.DistanceToRouteMeters > options.DeviationThresholdMeters;
        var (_, isDeviated) = await deviationStore.RegisterObservationAsync(
            ping.VehicleId,
            isOutlier,
            options.ConsecutiveOutliersRequired,
            cancellationToken);

        // Propaga el estado en vivo al overlay compartido para que las réplicas
        // de planificación (RAPTOR multi-criterio) lo consideren de forma consistente.
        if (command.LiveDelaySeconds is int delay && command.TargetStopSequence is int seq)
        {
            liveOverlay.SetDelay(command.TripId, seq, delay);
        }
        liveOverlay.SetSegmentBlockedOrDeviated(command.TripId, command.TargetStopId, isDeviated);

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
        await etaPublisher.PublishVehiclePositionAsync(
            metrics.RouteId, ping, isDeviated, command.LiveDelaySeconds ?? 0, cancellationToken);

        return result;
    }
}
