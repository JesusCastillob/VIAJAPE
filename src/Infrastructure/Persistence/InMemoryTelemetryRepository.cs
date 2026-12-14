using System.Collections.Concurrent;
using TransitRouting.Domain.Entities;
using TransitRouting.Domain.Interfaces;

namespace TransitRouting.Infrastructure.Persistence;

/// <summary>
/// Repositorio de telemetría en memoria (haversine) para entornos de desarrollo/demo
/// sin PostGIS. Mantiene la misma semántica que <see cref="PostGisTelemetryRepository"/>:
/// distancia a la polylinea, metros restantes, paradas adelante y velocidad histórica.
/// </summary>
public sealed class InMemoryTelemetryRepository : ITransitTelemetryRepository
{
    public sealed record StopPoint(string StopId, int Sequence, double Lat, double Lon);

    public sealed class TripContext(
        string tripId,
        string routeId,
        IReadOnlyList<StopPoint> stops,
        IReadOnlyList<(double Lat, double Lon)> shape)
    {
        public string TripId { get; } = tripId;
        public string RouteId { get; } = routeId;
        public IReadOnlyList<StopPoint> Stops { get; } = stops;
        public IReadOnlyList<(double Lat, double Lon)> Shape { get; } = shape;
    }

    private readonly ConcurrentDictionary<string, TripContext> _trips = new();
    private readonly ConcurrentBag<double> _historicalSpeeds = new();

    public void RegisterTrip(TripContext trip) => _trips[trip.TripId] = trip;

    public void SeedHistoricalSpeed(double speedMps) => _historicalSpeeds.Add(speedMps);

    public Task<RouteMetricsSnapshot?> GetRouteMetricsAsync(
        GpsPing ping,
        string targetStopId,
        CancellationToken cancellationToken = default)
    {
        if (!_trips.TryGetValue(ping.TripId, out var trip))
            return Task.FromResult<RouteMetricsSnapshot?>(null);

        if (trip.Stops.FirstOrDefault(s => s.StopId == targetStopId) is not { } targetStop)
            return Task.FromResult<RouteMetricsSnapshot?>(null);

        double distanceToRoute = MinDistanceMeters(ping.Latitude, ping.Longitude, trip.Shape);
        double remaining = GreatCircleMeters(ping.Latitude, ping.Longitude, targetStop.Lat, targetStop.Lon);
        int stopsAhead = trip.Stops.Count(s => s.Sequence <= targetStop.Sequence &&
                                               DistanceAtProgress(s.Lat, s.Lon, trip.Shape) >
                                               DistanceAtProgress(ping.Latitude, ping.Longitude, trip.Shape));

        double? historical = _historicalSpeeds.Count > 0 ? _historicalSpeeds.Average() : null;

        return Task.FromResult<RouteMetricsSnapshot?>(new RouteMetricsSnapshot(
            RouteId: trip.RouteId,
            TripId: trip.TripId,
            StopId: targetStopId,
            DistanceToRouteMeters: distanceToRoute,
            RemainingMeters: remaining,
            StopsAhead: stopsAhead,
            HistoricalSpeedMetersPerSecond: historical));
    }

    private static double DistanceAtProgress(double lat, double lon, IReadOnlyList<(double Lat, double Lon)> shape)
    {
        // Progreso aproximado del punto más cercano sobre la polilínea (0..1).
        double best = double.MaxValue;
        double bestFrac = 0;
        for (int i = 0; i < shape.Count - 1; i++)
        {
            var (aLat, aLon) = shape[i];
            var (bLat, bLon) = shape[i + 1];
            double segLen = GreatCircleMeters(aLat, aLon, bLat, bLon);
            if (segLen <= 0) continue;
            double d = PointSegmentMeters(lat, lon, aLat, aLon, bLat, bLon);
            if (d < best)
            {
                best = d;
                double proj = Math.Clamp(d == 0 ? 0.5 :
                    (GreatCircleMeters(aLat, aLon, lat, lon) *
                     ProjectionFactor(lat, lon, aLat, aLon, bLat, bLon)) / segLen, 0, 1);
                bestFrac = (i + proj) / (shape.Count - 1);
            }
        }
        return bestFrac;
    }

    private static double ProjectionFactor(
        double pLat, double pLon, double aLat, double aLon, double bLat, double bLon)
    {
        // Factor coseno entre vectores A->P y A->B (aproximación plana local).
        double vx = bLon - aLon, vy = bLat - aLat;
        double wx = pLon - aLon, wy = pLat - aLat;
        double n1 = Math.Sqrt(vx * vx + vy * vy), n2 = Math.Sqrt(wx * wx + wy * wy);
        if (n1 == 0 || n2 == 0) return 0;
        return Math.Clamp((vx * wx + vy * wy) / (n1 * n2), 0, 1) * n2 / Math.Max(n1, 1e-9) * n1 / Math.Max(n2, 1e-9);
    }

    private static double MinDistanceMeters(
        double lat, double lon, IReadOnlyList<(double Lat, double Lon)> shape)
    {
        double min = double.MaxValue;
        for (int i = 0; i < shape.Count - 1; i++)
            min = Math.Min(min, PointSegmentMeters(lat, lon, shape[i].Lat, shape[i].Lon, shape[i + 1].Lat, shape[i + 1].Lon));
        return min == double.MaxValue ? 0 : min;
    }

    private static double PointSegmentMeters(
        double pLat, double pLon, double aLat, double aLon, double bLat, double bLon)
    {
        // Aproximación euclidea local en metros (suficiente para demo on-premise).
        double ax = MetersPerDegLon(aLat) * (aLon - pLon), ay = 111_320 * (aLat - pLat);
        double bx = MetersPerDegLon(bLat) * (bLon - pLon), by = 111_320 * (bLat - pLat);
        double dx = bx - ax, dy = by - ay;
        double len2 = dx * dx + dy * dy;
        double t = len2 == 0 ? 0 : Math.Clamp(-(ax * dx + ay * dy) / len2, 0, 1);
        double px = ax + t * dx, py = ay + t * dy;
        return Math.Sqrt(px * px + py * py);
    }

    public static double GreatCircleMeters(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6_371_000;
        double dLat = ToRad(lat2 - lat1), dLon = ToRad(lon2 - lon1);
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                   Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * R * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    private static double MetersPerDegLon(double lat) => 111_320 * Math.Cos(ToRad(lat));
    private static double ToRad(double deg) => deg * Math.PI / 180.0;
}
