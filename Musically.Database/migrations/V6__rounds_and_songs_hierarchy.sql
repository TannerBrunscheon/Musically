-- Card 015: Game -> Rounds -> Songs hierarchy, per-round playlist configs, scoring mode, and round/song scores.

ALTER TABLE rooms
    ADD COLUMN IF NOT EXISTS songs_per_round integer NOT NULL DEFAULT 1 CHECK (songs_per_round BETWEEN 1 AND 50),
    ADD COLUMN IF NOT EXISTS scoring_mode text NOT NULL DEFAULT 'Absolute',
    ADD COLUMN IF NOT EXISTS current_game_round_number integer NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS current_song_number integer NOT NULL DEFAULT 0;

ALTER TABLE rounds
    ADD COLUMN IF NOT EXISTS game_round_number integer NOT NULL DEFAULT 1,
    ADD COLUMN IF NOT EXISTS song_number integer NOT NULL DEFAULT 1;

ALTER TABLE room_players
    ADD COLUMN IF NOT EXISTS current_round_score integer NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS current_song_score integer NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS last_song_points integer NULL;

CREATE TABLE IF NOT EXISTS game_round_configs (
    room_code             varchar(12) NOT NULL REFERENCES rooms(room_code) ON DELETE CASCADE,
    game_round_number     integer NOT NULL CHECK (game_round_number >= 1),
    configured_songs_count integer NOT NULL DEFAULT 1 CHECK (configured_songs_count BETWEEN 1 AND 50),
    effective_songs_count integer NOT NULL DEFAULT 1 CHECK (effective_songs_count BETWEEN 1 AND 50),
    is_capped_to_playlist boolean NOT NULL DEFAULT false,
    provider_type         text NOT NULL DEFAULT 'local',
    external_playlist_id  text NULL,
    playlist_name         text NULL,
    playlist_track_ids    uuid[] NULL,
    played_songs_count    integer NOT NULL DEFAULT 0,
    is_completed          boolean NOT NULL DEFAULT false,
    PRIMARY KEY (room_code, game_round_number)
);

CREATE TABLE IF NOT EXISTS game_round_player_scores (
    room_code            varchar(12) NOT NULL REFERENCES rooms(room_code) ON DELETE CASCADE,
    game_round_number    integer NOT NULL CHECK (game_round_number >= 1),
    player_session_id    text NOT NULL,
    round_score          integer NOT NULL DEFAULT 0,
    game_points_awarded  integer NOT NULL DEFAULT 0,
    PRIMARY KEY (room_code, game_round_number, player_session_id)
);

CREATE INDEX IF NOT EXISTS ix_rounds_room_game_round
    ON rounds (room_code, game_round_number, song_number);
