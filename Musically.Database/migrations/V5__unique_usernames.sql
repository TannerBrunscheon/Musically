-- Card 018: Enforce case-insensitive global username uniqueness on users
-- and per-room username uniqueness on room_players.

WITH ranked_users AS (
    SELECT
        user_id,
        btrim(display_name) AS clean_name,
        ROW_NUMBER() OVER (
            PARTITION BY lower(btrim(display_name))
            ORDER BY created_at_utc ASC, user_id ASC
        ) AS rn
    FROM users
)
UPDATE users u
SET display_name = CASE
    WHEN r.rn = 1 THEN r.clean_name
    ELSE left(r.clean_name, 35) || '_' || substr(replace(u.user_id::text, '-', ''), 1, 4)
END
FROM ranked_users r
WHERE u.user_id = r.user_id
  AND (u.display_name <> r.clean_name OR r.rn > 1);

WITH ranked_room_players AS (
    SELECT
        room_code,
        player_session_id,
        public_player_id,
        btrim(display_name) AS clean_name,
        ROW_NUMBER() OVER (
            PARTITION BY room_code, lower(btrim(display_name))
            ORDER BY last_seen_utc DESC, player_session_id ASC
        ) AS rn
    FROM room_players
)
UPDATE room_players rp
SET display_name = CASE
    WHEN r.rn = 1 THEN r.clean_name
    ELSE left(r.clean_name, 35) || '_' || substr(replace(r.public_player_id::text, '-', ''), 1, 4)
END
FROM ranked_room_players r
WHERE rp.room_code = r.room_code
  AND rp.player_session_id = r.player_session_id
  AND (rp.display_name <> r.clean_name OR r.rn > 1);

CREATE UNIQUE INDEX IF NOT EXISTS ux_users_display_name_ci
    ON users (lower(display_name));

CREATE UNIQUE INDEX IF NOT EXISTS ux_room_players_room_display_name_ci
    ON room_players (room_code, lower(display_name));
