using TransitRouting.Application.Routing;
using TransitRouting.Domain.Routing;

namespace TransitRouting.Infrastructure.Routing;

/// <summary>
/// Proveedor de grafo RAPTOR en memoria (seed de red demo) para entornos
/// de desarrollo/demo sin PostGIS. Produce el mismo snapshot inmutable
/// que <see cref="PostgresRaptorGraphProvider"/> a partir de datos hardcodeados.
/// </summary>
public sealed class InMemoryRaptorGraphProvider : IRaptorGraphProvider
{
    private volatile RaptorGraphSnapshot? _current;

    public RaptorGraphSnapshot Current
        => _current ?? throw new InvalidOperationException("El grafo RAPTOR aún no ha sido cargado en memoria.");

    public Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        // ===== Red demo: Corredor Rojo (Avenida ↔ Naranjal) + Metropolitano (Centro ↔ Parque) =====
        var crStops = new[]
        {
            ("STOP_CR_AVENIDA", 1, 250), ("STOP_CR_TOMASALBA", 2, 620),
            ("STOP_CR_CENTRO", 3, 980), ("STOP_CR_MARSANO", 4, 1350),
            ("STOP_CR_ANGAMOS", 5, 1720), ("STOP_CR_NARANJAL", 6, 2100)
        };

        List<RouteTripSchedule> BuildTrips(string routeId, string prefix, int headwaySec, int firstDeparture)
        {
            var trips = new List<RouteTripSchedule>();
            for (int i = 0; i < 8; i++)
            {
                int dep0 = firstDeparture + i * headwaySec;
                var stops = new List<StopArrival>();
                for (int s = 0; s < crStops.Length; s++)
                {
                    int arrival = dep0 + s * 130;
                    stops.Add(new StopArrival(crStops[s].Item1, crStops[s].Item2, arrival, arrival + 20));
                }
                trips.Add(new RouteTripSchedule(routeId, $"{prefix}_{i:D2}", stops));
            }
            return trips;
        }

        var schedulesByRoute = new Dictionary<string, IReadOnlyList<RouteTripSchedule>>
        {
            ["ROUTE_CORREDOR_ROJO"] = BuildTrips("ROUTE_CORREDOR_ROJO", "TRIP_CR", headwaySec: 300, firstDeparture: 6 * 3600),
            ["ROUTE_METRO_VERDE"] = BuildTrips("ROUTE_METRO_VERDE", "TRIP_MV", headwaySec: 420, firstDeparture: 6 * 3600 + 120)
        };

        var routesByStop = new Dictionary<string, IReadOnlyList<string>>();
        foreach (var (routeId, trips) in schedulesByRoute)
            foreach (var stop in trips[0].Stops)
            {
                if (!routesByStop.TryGetValue(stop.StopId, out var list))
                    routesByStop[stop.StopId] = list = [];
                if (!list.Contains(routeId))
                    routesByStop[stop.StopId] = [.. list, routeId];
            }

        // Transbordos peatonales entre paradas cercanas (parada homónima de otra ruta).
        var transfersByStop = new Dictionary<string, IReadOnlyList<FootpathTransfer>>
        {
            ["STOP_CR_CENTRO"] = [new FootpathTransfer("STOP_CR_CENTRO", "STOP_CR_TOMASALBA", 240)],
            ["STOP_CR_ANGAMOS"] = [new FootpathTransfer("STOP_CR_ANGAMOS", "STOP_CR_MARSANO", 300)]
        };

        var fareRules = new Dictionary<string, FareRule>
        {
            ["ROUTE_CORREDOR_ROJO"] = new FareRule(
                RouteId: "ROUTE_CORREDOR_ROJO", BaseFare: 3.00m, Currency: "PEN",
                IntegrationGroupId: "GRP_LIMA_INTEGRA", IntegratedTransferDiscount: 1.00m),
            ["ROUTE_METRO_VERDE"] = new FareRule(
                RouteId: "ROUTE_METRO_VERDE", BaseFare: 2.50m, Currency: "PEN",
                IntegrationGroupId: "GRP_LIMA_INTEGRA", IntegratedTransferDiscount: 1.00m)
        };

        _current = new RaptorGraphSnapshot(
            schedulesByRoute, routesByStop, transfersByStop, fareRules, DateTimeOffset.UtcNow);

        return Task.CompletedTask;
    }
}
