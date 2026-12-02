-- Card 002: Core game, auth, data protection, and music provider tables.

CREATE TABLE IF NOT EXISTS users (
    user_id         uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    logto_subject   text NOT NULL UNIQUE,
    email           text NULL CHECK (email IS NULL OR email = lower(email)),
    display_name    text NOT NULL,
    avatar_url      text NULL,
    is_admin        boolean NOT NULL DEFAULT false,
    created_at_utc  timestamptz NOT NULL DEFAULT now(),
    updated_at_utc  timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS data_protection_keys (
    key_id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    friendly_name   text NULL,
    xml             text NOT NULL,
    created_at_utc  timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS tracks (
    track_id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    provider_type     text NOT NULL DEFAULT 'local',
    external_track_id text NULL,
    raw_title         text NOT NULL,
    clean_title       text NOT NULL,
    artist_name       text NOT NULL,
    album_art_url     text NULL,
    audio_url         text NULL,
    start_offset_ms   integer NOT NULL DEFAULT 0 CHECK (start_offset_ms >= 0),
    duration_ms       integer NOT NULL DEFAULT 30000 CHECK (duration_ms > 0),
    is_active         boolean NOT NULL DEFAULT true,
    created_at_utc    timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS user_music_connections (
    user_id                 uuid NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    provider_type           text NOT NULL,
    external_account_id     text NOT NULL,
    encrypted_refresh_token text NOT NULL,
    scopes                  text NOT NULL,
    updated_at_utc          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (user_id, provider_type)
);

CREATE TABLE IF NOT EXISTS rooms (
    room_code             varchar(12) PRIMARY KEY,
    host_user_id          uuid NOT NULL REFERENCES users(user_id),
    host_name             text NOT NULL,
    host_token_hash       text NOT NULL,
    status                text NOT NULL,
    current_round_number  integer NOT NULL DEFAULT 0,
    total_rounds          integer NOT NULL DEFAULT 10 CHECK (total_rounds BETWEEN 1 AND 50),
    owner_instance_id     text NULL,
    heartbeat_utc         timestamptz NOT NULL DEFAULT now(),
    created_at_utc        timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS rounds (
    round_id                    uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    room_code                   varchar(12) NOT NULL REFERENCES rooms(room_code) ON DELETE CASCADE,
    round_number                integer NOT NULL,
    track_id                    uuid NOT NULL REFERENCES tracks(track_id),
    reveal_seed                 integer NOT NULL,
    started_at_utc              timestamptz NULL,
    paused_at_utc               timestamptz NULL,
    paused_duration_ms          integer NOT NULL DEFAULT 0,
    drift_adjustment_ms         integer NOT NULL DEFAULT 0,
    last_known_audio_offset_ms  integer NOT NULL DEFAULT 0,
    ended_at_utc                timestamptz NULL,
    UNIQUE (room_code, round_number)
);

CREATE TABLE IF NOT EXISTS room_players (
    room_code           varchar(12) NOT NULL REFERENCES rooms(room_code) ON DELETE CASCADE,
    player_session_id   text NOT NULL,
    public_player_id    uuid NOT NULL DEFAULT gen_random_uuid(),
    user_id             uuid NULL REFERENCES users(user_id) ON DELETE SET NULL,
    display_name        text NOT NULL,
    total_score         integer NOT NULL DEFAULT 0,
    is_connected        boolean NOT NULL DEFAULT true,
    last_seen_utc       timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (room_code, player_session_id)
);

CREATE TABLE IF NOT EXISTS round_results (
    round_id            uuid NOT NULL REFERENCES rounds(round_id) ON DELETE CASCADE,
    room_code           varchar(12) NOT NULL REFERENCES rooms(room_code) ON DELETE CASCADE,
    round_number        integer NOT NULL,
    track_id            uuid NOT NULL REFERENCES tracks(track_id),
    player_session_id   text NOT NULL,
    user_id             uuid NULL REFERENCES users(user_id) ON DELETE SET NULL,
    points_awarded      integer NOT NULL,
    solve_time_ms       integer NOT NULL,
    created_at_utc      timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (round_id, player_session_id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ix_room_players_room_public_id
    ON room_players (room_code, public_player_id);

CREATE INDEX IF NOT EXISTS ix_room_players_session_id
    ON room_players (player_session_id);

CREATE INDEX IF NOT EXISTS ix_room_players_user_id
    ON room_players (user_id)
    WHERE user_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_round_results_session_id
    ON round_results (player_session_id);

CREATE INDEX IF NOT EXISTS ix_round_results_user_id
    ON round_results (user_id)
    WHERE user_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_rooms_status_heartbeat
    ON rooms (status, heartbeat_utc);

CREATE UNIQUE INDEX IF NOT EXISTS ix_tracks_provider_external_id
    ON tracks (provider_type, external_track_id)
    WHERE external_track_id IS NOT NULL;
