-- Bootstrap migration: enables pgcrypto for UUID generation and token hashing helpers.
-- Auth, profile, and core game tables (users, user_external_logins, user_passkeys,
-- webauthn_challenges, data_protection_keys, tracks, rooms, rounds, room_players,
-- round_results) will follow in V2__core_game_tables.sql once docs/architecture.md is approved (Card 002).
CREATE EXTENSION IF NOT EXISTS pgcrypto;
