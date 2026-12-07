-- Card 017: Extensible room & round options (End Song Early, Stage reveal cadence, persisted auto-advance settings).

ALTER TABLE rooms
    ADD COLUMN IF NOT EXISTS end_song_early_enabled boolean NOT NULL DEFAULT TRUE,
    ADD COLUMN IF NOT EXISTS scoreboard_reveal_interval_ms integer NOT NULL DEFAULT 1500,
    ADD COLUMN IF NOT EXISTS auto_advance_enabled boolean NOT NULL DEFAULT FALSE,
    ADD COLUMN IF NOT EXISTS summary_duration_ms integer NOT NULL DEFAULT 5000;
