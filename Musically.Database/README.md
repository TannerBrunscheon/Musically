# Musically.Database

Flyway migrations and local development seeds for **Musically** (PostgreSQL 17+).

- `migrations/` — Versioned schema migrations (`V<N>__<slug>.sql`) deployed by `Flyway.Dockerfile` both locally and on Railway (`test` and `production`):
  - `V1__bootstrap.sql` — Enables `pgcrypto`.
  - `V2__core_game_tables.sql` — Creates `users`, `data_protection_keys`, `tracks`, `user_music_connections`, `rooms`, `rounds`, `room_players`, `round_results`, and their indexes.
  - `V3__room_music_source.sql` — Adds `provider_type`, `external_playlist_id`, and `playlist_track_ids` columns to `rooms` and creates `ix_tracks_provider_active` on `tracks`.
  - `V4__sixty_second_rounds_and_dual_solve.sql` — Sets `tracks.duration_ms` default to `60000` (1-minute rounds) and adds `round_results.solve_target` (`'title'` / `'artist'`) with composite primary key `(round_id, player_session_id, solve_target)`.
  - `V5__unique_usernames.sql` — Enforces case-insensitive unique usernames across `users` and `room_players`.
  - `V6__rounds_and_songs_hierarchy.sql` — Adds `Game -> Rounds -> Songs` columns (`songs_per_round`, `scoring_mode`, `current_game_round_number`, `current_song_number` on `rooms`; `game_round_number`, `song_number` on `rounds`; `current_round_score`, `current_song_score`, `last_song_points` on `room_players`) plus `game_round_configs` and `game_round_player_scores`.
- `seeds/` — Local-only repeatable seed (`R__local_seed.sql`) mounted by `build/docker-compose.yaml` (guarded to only execute when `current_database() = 'musicallydb'`). Railway never mounts `seeds/`.
