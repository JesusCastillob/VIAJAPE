using Npgsql;
using TransitRouting.Domain.Entities;
using TransitRouting.Domain.Interfaces;

namespace TransitRouting.Infrastructure.Persistence;

public sealed class PostGisTelemetryRepository(string connectionString) : ITransitTelemetryRepository
{
    private const string Sql = """
        WITH route_ctx AS (
            SELECT
                t.trip_id,
                t.route_id,
                s.geom::geometry AS shape_geom,
                st_target.stop_sequence AS target_seq,
                stop_target.location::geometry AS target_stop_geom
            FROM trips t
            JOIN shapes s ON s.shape_id = t.shape_id
            JOIN stop_times st_target
              ON st_target.trip_id = t.trip_id
             AND st_target.stop_id = @stop_id
            JOIN stops stop_target
              ON stop_target.stop_id = st_target.stop_id
            WHERE t.trip_id = @trip_id
        ),
        metrics AS (
            SELECT
                rc.*,
                ST_Distance(
                    rc.shape_geom::geography,
                    ST_SetSRID(ST_MakePoint(@lon, @lat), 4326)::geography
                ) AS dist_to_route_m,
                ST_LineLocatePoint(
                    rc.shape_geom,
                    ST_LineClosestPoint(rc.shape_geom, ST_SetSRID(ST_MakePoint(@lon, @lat), 4326))
                ) AS bus_frac,
                ST_LineLocatePoint(
                    rc.shape_geom,
                    ST_LineClosestPoint(rc.shape_geom, rc.target_stop_geom)
                ) AS stop_frac,
                ST_Length(rc.shape_geom::geography) AS total_route_m
            FROM route_ctx rc
        ),
        intermediate_stops AS (
            SELECT COUNT(*)::int AS stops_ahead
            FROM stop_times st
            JOIN stops sp ON sp.stop_id = st.stop_id
            CROSS JOIN metrics m
            WHERE st.trip_id = m.trip_id
              AND st.stop_sequence <= m.target_seq
              AND ST_LineLocatePoint(
                    m.shape_geom,
                    ST_LineClosestPoint(m.shape_geom, sp.location::geometry)
                  ) > m.bus_frac
        ),
        historical_speed AS (
            SELECT AVG(vp.speed_mps) AS avg_hist_speed_mps
            FROM vehicle_positions vp
            JOIN trips t2 ON t2.trip_id = vp.trip_id
            CROSS JOIN metrics m
            WHERE t2.route_id = m.route_id
              AND vp.speed_mps > 1.0
              AND EXTRACT(ISODOW FROM vp.recorded_at AT TIME ZONE 'America/Lima')
                  = EXTRACT(ISODOW FROM @recorded_at AT TIME ZONE 'America/Lima')
              AND EXTRACT(HOUR FROM vp.recorded_at AT TIME ZONE 'America/Lima')
                  = EXTRACT(HOUR FROM @recorded_at AT TIME ZONE 'America/Lima')
        )
        SELECT
            m.route_id,
            m.trip_id,
            @stop_id AS stop_id,
            m.dist_to_route_m,
            GREATEST(0.0, (m.stop_frac - m.bus_frac) * m.total_route_m) AS remaining_meters,
            COALESCE(ia.stops_ahead, 0) AS stops_ahead,
            hs.avg_hist_speed_mps
        FROM metrics m
        CROSS JOIN intermediate_stops ia
        CROSS JOIN historical_speed hs;
        """;

    public async Task<RouteMetricsSnapshot?> GetRouteMetricsAsync(
        GpsPing ping,
        string targetStopId,
        CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken);

        await using var cmd = new NpgsqlCommand(Sql, conn);
        cmd.Parameters.AddWithValue("trip_id", ping.TripId);
        cmd.Parameters.AddWithValue("stop_id", targetStopId);
        cmd.Parameters.AddWithValue("lon", ping.Longitude);
        cmd.Parameters.AddWithValue("lat", ping.Latitude);
        cmd.Parameters.AddWithValue("recorded_at", ping.RecordedAt);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        return new RouteMetricsSnapshot(
            RouteId: reader.GetString(0),
            TripId: reader.GetString(1),
            StopId: reader.GetString(2),
            DistanceToRouteMeters: reader.GetDouble(3),
            RemainingMeters: reader.GetDouble(4),
            StopsAhead: reader.GetInt32(5),
            HistoricalSpeedMetersPerSecond: reader.IsDBNull(6) ? null : reader.GetDouble(6)
        );
    }
}
