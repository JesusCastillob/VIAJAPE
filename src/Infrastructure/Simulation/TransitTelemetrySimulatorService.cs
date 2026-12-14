using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TransitRouting.Domain.Entities;
using TransitRouting.Domain.Interfaces;
using TransitRouting.Domain.Services;
using TransitRouting.Infrastructure.Routing;

namespace TransitRouting.Infrastructure.Simulation;

public sealed class TransitTelemetrySimulatorService(
    ILiveEtaPublisher livePublisher,
    InMemoryLiveScheduleOverlay liveOverlay,
    EtaCalculationService etaService,
    ILogger<TransitTelemetrySimulatorService> logger) : BackgroundService
{
    private sealed record Waypoint(double Lat, double Lon);

    private sealed class SimulatedBusState
    {
        public required string VehicleId { get; init; }
        public required string RouteId { get; init; }
        public required string TripId { get; init; }
        public required string TargetStopId { get; init; }
        public required int TargetStopSequence { get; init; }
        public required IReadOnlyList<Waypoint> Path { get; init; }
        public int SegmentIndex { get; set; }
        public double ProgressInSegment { get; set; }
        public int AccumulatedDelaySeconds { get; set; }
        public int TickCount { get; set; }
    }

    private readonly List<SimulatedBusState> _buses =
    [
        new()
        {
            VehicleId = "BUS-CR-101",
            RouteId = "ROUTE_CORREDOR_ROJO",
            TripId = "TRIP_CR_108",
            TargetStopId = "STOP_MARSANO",
            TargetStopSequence = 6,
            Path =
            [
                new(-12.0908, -77.0185),
                new(-12.0914, -77.0110),
                new(-12.0921, -77.0032),
                new(-12.0928, -76.9945),
                new(-12.0935, -76.9850)
            ],
            AccumulatedDelaySeconds = 60
        },
        new()
        {
            VehicleId = "BUS-TR-204",
            RouteId = "ROUTE_TRONCAL_BRT",
            TripId = "TRIP_BRT_55",
            TargetStopId = "STOP_EST_CENTRAL",
            TargetStopSequence = 9,
            Path =
            [
                new(-12.0840, -77.0355),
                new(-12.0755, -77.0362),
                new(-12.0662, -77.0368),
                new(-12.0568, -77.0374)
            ],
            AccumulatedDelaySeconds = 30
        }
    ];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Iniciando simulador de telemetría GPS y retrasos en vivo...");

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            foreach (var bus in _buses)
            {
                await StepBusAsync(bus, stoppingToken);
            }
        }
    }

    private async Task StepBusAsync(SimulatedBusState bus, CancellationToken ct)
    {
        bus.TickCount++;

        bus.ProgressInSegment += 0.22;
        if (bus.ProgressInSegment >= 1.0)
        {
            bus.ProgressInSegment = 0.0;
            bus.SegmentIndex = (bus.SegmentIndex + 1) % (bus.Path.Count - 1);
        }

        var p1 = bus.Path[bus.SegmentIndex];
        var p2 = bus.Path[bus.SegmentIndex + 1];

        double lat = p1.Lat + ((p2.Lat - p1.Lat) * bus.ProgressInSegment);
        double lon = p1.Lon + ((p2.Lon - p1.Lon) * bus.ProgressInSegment);

        int deltaDelay = (bus.TickCount % 6 == 0) ? 15 : 0;
        bus.AccumulatedDelaySeconds = Math.Min(240, bus.AccumulatedDelaySeconds + deltaDelay);

        liveOverlay.SetDelay(bus.TripId, bus.TargetStopSequence, bus.AccumulatedDelaySeconds);

        bool isDeviated = bus.VehicleId == "BUS-CR-101" && bus.TickCount is >= 8 and <= 11;
        if (isDeviated)
        {
            lat += 0.0018;
            lon += 0.0012;
        }
        liveOverlay.SetSegmentBlockedOrDeviated(bus.TripId, bus.TargetStopId, isDeviated);

        double speedMps = isDeviated ? 4.2 : 6.5;
        var recordedAt = DateTimeOffset.UtcNow;

        var ping = new GpsPing(
            VehicleId: bus.VehicleId,
            TripId: bus.TripId,
            Latitude: lat,
            Longitude: lon,
            SpeedMetersPerSecond: speedMps,
            RecordedAt: recordedAt);

        await livePublisher.PublishVehiclePositionAsync(
            bus.RouteId,
            ping,
            isDeviated,
            bus.AccumulatedDelaySeconds,
            ct);

        int remainingSegments = Math.Max(1, (bus.Path.Count - 1) - bus.SegmentIndex);
        double remainingMeters = remainingSegments * 650.0 * (1.0 - bus.ProgressInSegment);

        var snapshot = new RouteMetricsSnapshot(
            RouteId: bus.RouteId,
            TripId: bus.TripId,
            StopId: bus.TargetStopId,
            DistanceToRouteMeters: isDeviated ? 215.0 : 12.0,
            RemainingMeters: remainingMeters,
            StopsAhead: remainingSegments,
            HistoricalSpeedMetersPerSecond: 5.8);

        var (etaSeconds, confidence) = etaService.Calculate(ping, snapshot, isDeviated);
        int? liveEtaSeconds = etaSeconds.HasValue
            ? etaSeconds.Value + bus.AccumulatedDelaySeconds
            : null;

        var etaResult = new TelemetryEvaluationResult(
            VehicleId: bus.VehicleId,
            TripId: bus.TripId,
            StopId: bus.TargetStopId,
            DistanceToRouteMeters: isDeviated ? 215.0 : 12.0,
            IsDeviated: isDeviated,
            EtaSeconds: liveEtaSeconds,
            Confidence: confidence);

        await livePublisher.PublishStopEtaAsync(etaResult, ct);
    }
}
