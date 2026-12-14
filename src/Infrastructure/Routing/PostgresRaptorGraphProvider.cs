using Npgsql;
using TransitRouting.Application.Routing;
using TransitRouting.Domain.Routing;

namespace TransitRouting.Infrastructure.Routing;

public sealed class PostgresRaptorGraphProvider(string connectionString) : IRaptorGraphProvider
{
    private volatile RaptorGraphSnapshot? _current;

    public RaptorGraphSnapshot Current
        => _current ?? throw new InvalidOperationException("El grafo RAPTOR aún no ha sido cargado en memoria.");

    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken);

        var stopTimesByTrip = new Dictionary<string, (string RouteId, List<StopArrival> Stops)>();

        const string stopTimesSql = """
            SELECT
                t.route_id,
                st.trip_id,
                st.stop_id,
                st.stop_sequence,
                CAST(EXTRACT(EPOCH FROM st.arrival_time) AS INTEGER) AS arr_sec,
                CAST(EXTRACT(EPOCH FROM st.departure_time) AS INTEGER) AS dep_sec
            FROM stop_times st
            JOIN trips t ON t.trip_id = st.trip_id
            ORDER BY t.route_id, st.trip_id, st.stop_sequence;
            """;

        await using (var cmd = new NpgsqlCommand(stopTimesSql, conn))
        await using (var reader = await cmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                string routeId = reader.GetString(0);
                string tripId = reader.GetString(1);
                string stopId = reader.GetString(2);
                int seq = reader.GetInt32(3);
                int arrSec = reader.GetInt32(4);
                int depSec = reader.GetInt32(5);

                if (!stopTimesByTrip.TryGetValue(tripId, out var entry))
                {
                    entry = (routeId, new List<StopArrival>());
                    stopTimesByTrip[tripId] = entry;
                }

                entry.Stops.Add(new StopArrival(stopId, seq, arrSec, depSec));
            }
        }

        var schedulesByRoute = new Dictionary<string, List<RouteTripSchedule>>();
        var routesByStopSets = new Dictionary<string, HashSet<string>>();

        foreach (var (tripId, entry) in stopTimesByTrip)
        {
            if (entry.Stops.Count == 0) continue;

            if (!schedulesByRoute.TryGetValue(entry.RouteId, out var tripList))
            {
                tripList = new List<RouteTripSchedule>();
                schedulesByRoute[entry.RouteId] = tripList;
            }

            tripList.Add(new RouteTripSchedule(entry.RouteId, tripId, entry.Stops));

            foreach (var stop in entry.Stops)
            {
                if (!routesByStopSets.TryGetValue(stop.StopId, out var rSet))
                {
                    rSet = new HashSet<string>();
                    routesByStopSets[stop.StopId] = rSet;
                }
                rSet.Add(entry.RouteId);
            }
        }

        var frozenSchedules = schedulesByRoute.ToDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlyList<RouteTripSchedule>)kvp.Value
                .OrderBy(t => t.Stops[0].DepartureSeconds)
                .ToList());

        var frozenRoutesByStop = routesByStopSets.ToDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlyList<string>)kvp.Value.ToList());

        var transfersByStop = new Dictionary<string, List<FootpathTransfer>>();
        const string transfersSql = """
            SELECT from_stop_id, to_stop_id, walk_seconds
            FROM footpath_transfers;
            """;

        await using (var cmd = new NpgsqlCommand(transfersSql, conn))
        await using (var reader = await cmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                string fromId = reader.GetString(0);
                string toId = reader.GetString(1);
                int walkSec = reader.GetInt32(2);

                if (!transfersByStop.TryGetValue(fromId, out var list))
                {
                    list = new List<FootpathTransfer>();
                    transfersByStop[fromId] = list;
                }

                list.Add(new FootpathTransfer(fromId, toId, walkSec));
            }
        }

        var frozenTransfers = transfersByStop.ToDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlyList<FootpathTransfer>)kvp.Value);

        var fareRules = new Dictionary<string, FareRule>();
        const string faresSql = """
            SELECT
                route_id,
                base_fare,
                currency,
                integration_group_id,
                integrated_transfer_discount,
                max_transfer_window_seconds
            FROM route_fare_rules;
            """;

        await using (var cmd = new NpgsqlCommand(faresSql, conn))
        await using (var reader = await cmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                string rId = reader.GetString(0);
                fareRules[rId] = new FareRule(
                    RouteId: rId,
                    BaseFare: reader.GetDecimal(1),
                    Currency: reader.GetString(2),
                    IntegrationGroupId: reader.IsDBNull(3) ? null : reader.GetString(3),
                    IntegratedTransferDiscount: reader.GetDecimal(4),
                    MaxTransferWindowSeconds: reader.GetInt32(5));
            }
        }

        _current = new RaptorGraphSnapshot(
            frozenSchedules,
            frozenRoutesByStop,
            frozenTransfers,
            fareRules,
            DateTimeOffset.UtcNow);
    }
}
