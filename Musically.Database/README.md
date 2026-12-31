# Musically.Database

Flyway migrations and local development seeds for **Musically** (PostgreSQL 17+).

- `migrations/` — Versioned schema migrations (`V<N>__<slug>.sql`) deployed by `Flyway.Dockerfile` both locally and on Railway (`test` and `production`):
  - `V1__bootstrap.sql` — Enables `pgcrypto`.
  - `V2__core_game_tables.sql` — Creates `users`, `data_protection_keys`, `tracks`, `user_music_connections`, `rooms`, `rounds`, `room_players`, `round_results`, and their indexes.
  - `V3__room_music_source.sql` — Adds `provider_type`, `external_playlist_id`, and `playlist_track_ids` columns to `rooms` and creates `ix_tracks_provider_active` on `tracks`.
  - `V4__sixty_second_rounds_and_dual_solve.sql` — Sets `tracks.duration_ms` default to `60000` (1-minute rounds) and adds `round_results.solve_target` (`'title'` / `'artist'`) with composite primary key `(round_id, player_session_id, solve_target)`.
  - `V5__unique_usernames.sql` — Enforces case-insensitive unique usernames across `users` and `room_players`.
  - `V6__rounds_and_songs_hierarchy.sql` — Adds `Game -> Rounds -> Songs` columns (`songs_per_round`, `scoring_mode`, `current_game_round_number`, `current_song_number` on `rooms`; `game_round_number`, `song_number` on `rounds`; `current_round_score`, `current_song_score`, `last_song_points` on `room_players`) plus `game_round_configs` and `game_round_player_scores`.
  - `V7__stage_display_token.sql` — Adds `display_token_hash` to `rooms` for read-only `/stage` display joins.
  - `V8__round_queued_tracks.sql` — Adds `queued_track_ids` to `game_round_configs`.
  - `V9__room_moderation_and_blocklist.sql` — Creates `room_kicked_players` and `room_score_adjustments`.
  - `V10__room_options_and_reveal_speed.sql` — Adds `end_song_early_enabled` and `scoreboard_reveal_interval_ms` to `rooms`.
  - `V11__room_events_and_snapshots.sql` — Creates append-only `room_events` (`(room_code, seq)`, `event_type`, `schema_version`, `payload_jsonb`, `occurred_at_utc`) and `room_snapshots` (`room_code`, `seq`, `schema_version`, `snapshot_jsonb`, `updated_at_utc`).
- `seeds/` — Local-only repeatable seed (`R__local_seed.sql`) mounted by `infra/docker/docker-compose.yaml` (guarded to only execute when `current_database() = 'musicallydb'`). Railway never mounts `seeds/`.
