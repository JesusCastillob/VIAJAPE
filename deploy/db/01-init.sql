CREATE EXTENSION IF NOT EXISTS postgis;

CREATE TABLE IF NOT EXISTS agencies (
    agency_id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    is_formal BOOLEAN NOT NULL DEFAULT TRUE
);

CREATE TABLE IF NOT EXISTS routes (
    route_id TEXT PRIMARY KEY,
    agency_id TEXT NOT NULL REFERENCES agencies(agency_id),
    short_name TEXT NOT NULL,
    long_name TEXT NOT NULL,
    route_type SMALLINT NOT NULL DEFAULT 3
);

CREATE TABLE IF NOT EXISTS stops (
    stop_id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    location GEOGRAPHY(POINT, 4326) NOT NULL
);

CREATE TABLE IF NOT EXISTS shapes (
    shape_id TEXT PRIMARY KEY,
    geom GEOGRAPHY(LINESTRING, 4326) NOT NULL
);

CREATE TABLE IF NOT EXISTS calendar (
    service_id TEXT PRIMARY KEY,
    monday BOOLEAN NOT NULL,
    tuesday BOOLEAN NOT NULL,
    wednesday BOOLEAN NOT NULL,
    thursday BOOLEAN NOT NULL,
    friday BOOLEAN NOT NULL,
    saturday BOOLEAN NOT NULL,
    sunday BOOLEAN NOT NULL,
    start_date DATE NOT NULL,
    end_date DATE NOT NULL
);

CREATE TABLE IF NOT EXISTS trips (
    trip_id TEXT PRIMARY KEY,
    route_id TEXT NOT NULL REFERENCES routes(route_id),
    service_id TEXT NOT NULL REFERENCES calendar(service_id),
    shape_id TEXT NOT NULL REFERENCES shapes(shape_id)
);

CREATE TABLE IF NOT EXISTS stop_times (
    trip_id TEXT NOT NULL REFERENCES trips(trip_id),
    stop_sequence INTEGER NOT NULL,
    stop_id TEXT NOT NULL REFERENCES stops(stop_id),
    arrival_time INTERVAL NOT NULL,
    departure_time INTERVAL NOT NULL,
    PRIMARY KEY (trip_id, stop_sequence)
);

CREATE TABLE IF NOT EXISTS footpath_transfers (
    from_stop_id TEXT NOT NULL REFERENCES stops(stop_id) ON DELETE CASCADE,
    to_stop_id   TEXT NOT NULL REFERENCES stops(stop_id) ON DELETE CASCADE,
    distance_m   DOUBLE PRECISION NOT NULL,
    walk_seconds INTEGER NOT NULL,
    PRIMARY KEY (from_stop_id, to_stop_id),
    CHECK (from_stop_id <> to_stop_id)
);

CREATE INDEX IF NOT EXISTS idx_footpath_transfers_from ON footpath_transfers (from_stop_id);

CREATE TABLE IF NOT EXISTS route_fare_rules (
    route_id                     TEXT PRIMARY KEY REFERENCES routes(route_id) ON DELETE CASCADE,
    base_fare                    NUMERIC(8, 2) NOT NULL CHECK (base_fare >= 0),
    currency                     CHAR(3) NOT NULL DEFAULT 'PEN',
    integration_group_id         TEXT,
    integrated_transfer_discount NUMERIC(8, 2) NOT NULL DEFAULT 0.00,
    max_transfer_window_seconds  INTEGER NOT NULL DEFAULT 5400
);

CREATE TABLE IF NOT EXISTS vehicle_positions (
    recorded_at TIMESTAMPTZ NOT NULL,
    vehicle_id  TEXT NOT NULL,
    trip_id     TEXT REFERENCES trips(trip_id),
    location    GEOGRAPHY(POINT, 4326) NOT NULL,
    speed_mps   REAL NOT NULL,
    PRIMARY KEY (recorded_at, vehicle_id)
) PARTITION BY RANGE (recorded_at);

CREATE INDEX IF NOT EXISTS idx_vehicle_positions_trip_time
    ON vehicle_positions (trip_id, recorded_at DESC);

CREATE INDEX IF NOT EXISTS idx_vehicle_positions_location_gix
    ON vehicle_positions USING GIST (location);

CREATE TABLE IF NOT EXISTS vehicle_positions_default
    PARTITION OF vehicle_positions DEFAULT;
