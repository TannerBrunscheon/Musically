-- Add nullable release_year column to tracks for Host-only metadata previews (#57).
ALTER TABLE tracks
    ADD COLUMN IF NOT EXISTS release_year integer NULL;
