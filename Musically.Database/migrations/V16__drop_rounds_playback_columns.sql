-- Issue #166: Drop write-only intra-round playback columns from rounds.
-- Live playback timing is authoritative in RoomRuntimeState and room_events/room_snapshots.
ALTER TABLE rounds
    DROP COLUMN IF EXISTS paused_at_utc,
    DROP COLUMN IF EXISTS paused_duration_ms,
    DROP COLUMN IF EXISTS drift_adjustment_ms,
    DROP COLUMN IF EXISTS last_known_audio_offset_ms;
