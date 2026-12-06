-- Flyway V4: 60-second round default and separate title/artist solving

ALTER TABLE tracks
    ALTER COLUMN duration_ms SET DEFAULT 60000;

ALTER TABLE round_results
    ADD COLUMN IF NOT EXISTS solve_target text NOT NULL DEFAULT 'title';

DO $$
BEGIN
    IF EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conrelid = 'round_results'::regclass
          AND contype = 'p'
          AND pg_get_constraintdef(oid) NOT LIKE '%solve_target%'
    ) THEN
        ALTER TABLE round_results DROP CONSTRAINT round_results_pkey;
        ALTER TABLE round_results ADD CONSTRAINT round_results_pkey PRIMARY KEY (round_id, player_session_id, solve_target);
    END IF;
END
$$;
