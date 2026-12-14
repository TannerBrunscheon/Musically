-- Card 016 (Slice 3): Live Player Moderation — kick blocklist and score adjustment audit log.

CREATE TABLE IF NOT EXISTS room_kicked_players (
    room_code          varchar(12) NOT NULL REFERENCES rooms(room_code) ON DELETE CASCADE,
    player_session_id  text NOT NULL,
    public_player_id   uuid NOT NULL,
    user_id            uuid NULL REFERENCES users(user_id) ON DELETE SET NULL,
    display_name       text NOT NULL,
    kicked_by_user_id  uuid NULL REFERENCES users(user_id) ON DELETE SET NULL,
    reason             text NULL,
    kicked_at_utc      timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (room_code, player_session_id)
);

CREATE INDEX IF NOT EXISTS ix_room_kicked_players_room_user
    ON room_kicked_players (room_code, user_id)
    WHERE user_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS room_score_adjustments (
    adjustment_id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    room_code              varchar(12) NOT NULL REFERENCES rooms(room_code) ON DELETE CASCADE,
    player_session_id      text NOT NULL,
    public_player_id       uuid NOT NULL,
    game_round_number      integer NOT NULL CHECK (game_round_number >= 1),
    delta_points           integer NOT NULL,
    resulting_round_score  integer NOT NULL CHECK (resulting_round_score >= 0),
    reason                 text NULL,
    adjusted_by_user_id    uuid NULL REFERENCES users(user_id) ON DELETE SET NULL,
    created_at_utc         timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_room_score_adjustments_room_round
    ON room_score_adjustments (room_code, game_round_number, created_at_utc);
