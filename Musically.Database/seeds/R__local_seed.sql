-- Local-only repeatable seed placeholder (mounted only by build/docker-compose.yaml).
-- Guard ensures this script never executes against a non-local database.
DO $$
BEGIN
    IF current_database() <> 'musicallydb' THEN
        RAISE EXCEPTION 'Refusing to run local seed against non-local database: %', current_database();
    END IF;
END $$;
