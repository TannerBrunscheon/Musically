-- Card 016 (Slice 2): Pre-materialized ordered track queue per GameRound.

ALTER TABLE game_round_configs
    ADD COLUMN IF NOT EXISTS queued_track_ids uuid[] NULL;
