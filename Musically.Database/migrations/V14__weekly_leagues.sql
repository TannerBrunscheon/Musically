-- V14__weekly_leagues.sql
-- Additive, backward-compatible Weekly Leagues schema for #67.
-- Contains no DELETE or seed statements.

CREATE TABLE IF NOT EXISTS leagues (
    league_id            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    owner_user_id        uuid NOT NULL REFERENCES users(user_id),
    name                 text NOT NULL,
    slug                 text NOT NULL UNIQUE,
    league_settings_json jsonb NOT NULL DEFAULT '{}'::jsonb,
    default_rules_json   jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at_utc       timestamptz NOT NULL DEFAULT now(),
    updated_at_utc       timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS idx_leagues_owner_user_id ON leagues (owner_user_id);

CREATE TABLE IF NOT EXISTS league_members (
    league_id     uuid NOT NULL REFERENCES leagues(league_id) ON DELETE CASCADE,
    user_id       uuid NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    role          integer NOT NULL DEFAULT 1, -- 0 = Admin, 1 = Host
    joined_at_utc timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (league_id, user_id)
);

CREATE INDEX IF NOT EXISTS idx_league_members_user_id ON league_members (user_id);

CREATE TABLE IF NOT EXISTS league_host_invites (
    invite_id           uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    league_id           uuid NOT NULL REFERENCES leagues(league_id) ON DELETE CASCADE,
    token_hash          text NOT NULL UNIQUE,
    email               text NULL,
    role                integer NOT NULL DEFAULT 1, -- 1 = Host
    created_by_user_id  uuid NOT NULL REFERENCES users(user_id),
    created_at_utc      timestamptz NOT NULL DEFAULT now(),
    expires_at_utc      timestamptz NOT NULL,
    accepted_by_user_id uuid NULL REFERENCES users(user_id),
    accepted_at_utc     timestamptz NULL,
    revoked_at_utc      timestamptz NULL
);

CREATE INDEX IF NOT EXISTS idx_league_host_invites_league_id ON league_host_invites (league_id);

CREATE TABLE IF NOT EXISTS league_teams (
    team_id         uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    league_id       uuid NOT NULL REFERENCES leagues(league_id) ON DELETE CASCADE,
    name            text NOT NULL,
    captain_user_id uuid NULL REFERENCES users(user_id),
    join_code       text NOT NULL,
    is_archived     boolean NOT NULL DEFAULT false,
    is_solo_entity  boolean NOT NULL DEFAULT false,
    created_at_utc  timestamptz NOT NULL DEFAULT now()
);

CREATE UNIQUE INDEX IF NOT EXISTS idx_league_teams_league_join_code
    ON league_teams (league_id, join_code)
    WHERE is_archived = false;

CREATE TABLE IF NOT EXISTS league_team_members (
    team_id       uuid NOT NULL REFERENCES league_teams(team_id) ON DELETE CASCADE,
    league_id     uuid NOT NULL REFERENCES leagues(league_id) ON DELETE CASCADE,
    user_id       uuid NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    role          integer NOT NULL DEFAULT 1, -- 0 = Captain, 1 = Member
    joined_at_utc timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (team_id, user_id)
);

CREATE INDEX IF NOT EXISTS idx_league_team_members_league_user
    ON league_team_members (league_id, user_id);

CREATE TABLE IF NOT EXISTS league_match_results (
    room_code               text NOT NULL REFERENCES rooms(room_code) ON DELETE CASCADE,
    entity_type             integer NOT NULL, -- 0 = Player, 1 = Team
    entity_id               uuid NOT NULL,
    league_id               uuid NOT NULL REFERENCES leagues(league_id) ON DELETE CASCADE,
    counts_toward_standings boolean NOT NULL DEFAULT true,
    competition_format      integer NOT NULL DEFAULT 0,
    entity_name             text NOT NULL,
    final_points            integer NOT NULL DEFAULT 0,
    final_rank              integer NOT NULL DEFAULT 0,
    played_at_utc           timestamptz NOT NULL DEFAULT now(),
    participants_json       jsonb NOT NULL DEFAULT '[]'::jsonb,
    PRIMARY KEY (room_code, entity_type, entity_id)
);

CREATE INDEX IF NOT EXISTS idx_league_match_results_league_played
    ON league_match_results (league_id, played_at_utc DESC);

ALTER TABLE rooms
    ADD COLUMN IF NOT EXISTS league_id uuid NULL REFERENCES leagues(league_id) ON DELETE SET NULL,
    ADD COLUMN IF NOT EXISTS counts_toward_standings boolean NOT NULL DEFAULT true;

CREATE INDEX IF NOT EXISTS idx_rooms_league_id ON rooms (league_id) WHERE league_id IS NOT NULL;
