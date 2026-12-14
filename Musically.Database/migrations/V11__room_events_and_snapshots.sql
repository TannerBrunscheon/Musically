-- Issue #75 (Slice 3): Event-sourced room timeline append log and round-boundary snapshots.

CREATE TABLE IF NOT EXISTS room_events (
    room_code       varchar(12) NOT NULL REFERENCES rooms(room_code) ON DELETE CASCADE,
    seq             bigint NOT NULL CHECK (seq >= 1),
    event_type      varchar(64) NOT NULL,
    schema_version  integer NOT NULL DEFAULT 1,
    payload_jsonb   jsonb NOT NULL,
    occurred_at_utc timestamptz NOT NULL,
    PRIMARY KEY (room_code, seq)
);

CREATE INDEX IF NOT EXISTS ix_room_events_room_occurred
    ON room_events (room_code, occurred_at_utc, seq);

CREATE TABLE IF NOT EXISTS room_snapshots (
    room_code       varchar(12) PRIMARY KEY REFERENCES rooms(room_code) ON DELETE CASCADE,
    seq             bigint NOT NULL CHECK (seq >= 0),
    schema_version  integer NOT NULL DEFAULT 1,
    snapshot_jsonb  jsonb NOT NULL,
    updated_at_utc  timestamptz NOT NULL DEFAULT now()
);
