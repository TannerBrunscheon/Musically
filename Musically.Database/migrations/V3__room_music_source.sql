-- Card 005: Persist room music provider source and index tracks by provider/active status.

ALTER TABLE rooms
    ADD COLUMN IF NOT EXISTS provider_type text NOT NULL DEFAULT 'local',
    ADD COLUMN IF NOT EXISTS external_playlist_id text NULL;

CREATE INDEX IF NOT EXISTS ix_tracks_provider_active
    ON tracks (provider_type, is_active);
