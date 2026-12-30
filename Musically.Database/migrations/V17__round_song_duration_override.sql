ALTER TABLE game_round_configs
    ADD COLUMN IF NOT EXISTS song_duration_seconds_override integer NULL;
