-- V15__league_seasons.sql
-- Additive, backward-compatible optional Seasons schema for #122.
-- Contains no DELETE or destructive statements.

ALTER TABLE leagues
    ADD COLUMN IF NOT EXISTS default_season_rules_json jsonb NOT NULL DEFAULT '{}'::jsonb;

CREATE TABLE IF NOT EXISTS seasons (
    season_id            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    league_id            uuid NOT NULL REFERENCES leagues(league_id) ON DELETE CASCADE,
    season_number        integer NOT NULL,
    name                 text NOT NULL,
    status               integer NOT NULL DEFAULT 0, -- 0 = RegistrationOpen, 1 = Active, 2 = Archived
    rules_json           jsonb NOT NULL DEFAULT '{}'::jsonb,
    rules_locked_at_utc  timestamptz NULL,
    starts_at_utc        timestamptz NULL,
    ends_at_utc          timestamptz NULL,
    target_weeks         integer NULL,
    created_at_utc       timestamptz NOT NULL DEFAULT now(),
    activated_at_utc     timestamptz NULL,
    archived_at_utc      timestamptz NULL,
    UNIQUE (league_id, season_number)
);

-- At most one non-archived season (RegistrationOpen or Active) per League.
CREATE UNIQUE INDEX IF NOT EXISTS idx_seasons_one_open_per_league
    ON seasons (league_id)
    WHERE status IN (0, 1);

CREATE INDEX IF NOT EXISTS idx_seasons_league_number
    ON seasons (league_id, season_number DESC);

CREATE TABLE IF NOT EXISTS season_rosters (
    season_id       uuid NOT NULL REFERENCES seasons(season_id) ON DELETE CASCADE,
    entity_type     integer NOT NULL, -- 0 = Player, 1 = Team
    entity_id       uuid NOT NULL,
    entity_name     text NOT NULL,
    is_solo_entity  boolean NOT NULL DEFAULT false,
    members_json    jsonb NOT NULL DEFAULT '[]'::jsonb,
    status          integer NOT NULL DEFAULT 0, -- 0 = Active, 1 = Withdrawn
    updated_at_utc  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (season_id, entity_type, entity_id)
);

CREATE TABLE IF NOT EXISTS season_champions (
    season_id             uuid NOT NULL REFERENCES seasons(season_id) ON DELETE CASCADE,
    entity_type           integer NOT NULL, -- 0 = Player, 1 = Team
    entity_id             uuid NOT NULL,
    league_id             uuid NOT NULL REFERENCES leagues(league_id) ON DELETE CASCADE,
    entity_name           text NOT NULL,
    final_points          bigint NOT NULL DEFAULT 0,
    awarded_at_utc        timestamptz NOT NULL DEFAULT now(),
    member_user_ids_json  jsonb NOT NULL DEFAULT '[]'::jsonb,
    PRIMARY KEY (season_id, entity_type, entity_id)
);

CREATE INDEX IF NOT EXISTS idx_season_champions_league
    ON season_champions (league_id, awarded_at_utc DESC);

ALTER TABLE rooms
    ADD COLUMN IF NOT EXISTS season_id uuid NULL REFERENCES seasons(season_id) ON DELETE SET NULL;

CREATE INDEX IF NOT EXISTS idx_rooms_season_id
    ON rooms (season_id)
    WHERE season_id IS NOT NULL;

ALTER TABLE league_match_results
    ADD COLUMN IF NOT EXISTS season_id uuid NULL REFERENCES seasons(season_id) ON DELETE SET NULL,
    ADD COLUMN IF NOT EXISTS is_voided boolean NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS void_reason text NULL,
    ADD COLUMN IF NOT EXISTS voided_by_user_id uuid NULL REFERENCES users(user_id) ON DELETE SET NULL,
    ADD COLUMN IF NOT EXISTS voided_at_utc timestamptz NULL;

CREATE INDEX IF NOT EXISTS idx_league_match_results_season
    ON league_match_results (season_id, played_at_utc DESC)
    WHERE season_id IS NOT NULL;
