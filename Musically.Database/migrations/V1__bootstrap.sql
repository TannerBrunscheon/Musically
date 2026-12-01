-- Bootstrap migration: enables pgcrypto for UUID generation and token hashing helpers.
-- Core game tables (rooms, rounds, room_players, tracks, round_results) will follow
-- in V2__core_game_tables.sql once docs/architecture.md is approved (Card 002).
CREATE EXTENSION IF NOT EXISTS pgcrypto;
