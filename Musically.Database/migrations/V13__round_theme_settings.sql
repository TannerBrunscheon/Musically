ALTER TABLE game_round_configs
    ADD COLUMN IF NOT EXISTS is_theme_round boolean NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS secret_theme_answer text NULL,
    ADD COLUMN IF NOT EXISTS theme_reveal_timing integer NULL,
    ADD COLUMN IF NOT EXISTS theme_reward_type integer NULL;
