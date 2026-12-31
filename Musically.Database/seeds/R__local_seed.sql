-- Local-only repeatable seed data (mounted only by infra/docker/docker-compose.yaml).
-- Guard ensures this script never executes against a non-local database.
DO $$
BEGIN
    IF current_database() <> 'musicallydb' THEN
        RAISE EXCEPTION 'Refusing to run local seed against non-local database: %', current_database();
    END IF;
END $$;

INSERT INTO tracks (
    track_id,
    provider_type,
    external_track_id,
    raw_title,
    clean_title,
    artist_name,
    album_art_url,
    release_year,
    audio_url,
    start_offset_ms,
    duration_ms,
    is_active
) VALUES
    ('00000000-0000-4000-8000-000000000001', 'local', 'demo-01', 'Midnight Skyline (Radio Edit)', 'Midnight Skyline', 'Sample Quartet', NULL, 2021, '/media/00000000-0000-4000-8000-000000000001', 0, 60000, true),
    ('00000000-0000-4000-8000-000000000002', 'local', 'demo-02', 'Golden Hour Drive', 'Golden Hour Drive', 'The Neon Pines', NULL, 2019, '/media/00000000-0000-4000-8000-000000000002', 0, 60000, true),
    ('00000000-0000-4000-8000-000000000003', 'local', 'demo-03', 'Electric Harbor - Live', 'Electric Harbor', 'harborline', NULL, 2022, '/media/00000000-0000-4000-8000-000000000003', 0, 60000, true),
    ('00000000-0000-4000-8000-000000000004', 'local', 'demo-04', 'Paper Lanterns', 'Paper Lanterns', 'glass & cedar', NULL, 2020, '/media/00000000-0000-4000-8000-000000000004', 0, 60000, true),
    ('00000000-0000-4000-8000-000000000005', 'local', 'demo-05', 'Starlight Boulevard (2024 Remaster)', 'Starlight Boulevard', 'Echo Valley', NULL, 2024, '/media/00000000-0000-4000-8000-000000000005', 0, 60000, true)
ON CONFLICT (track_id) DO UPDATE
SET start_offset_ms = EXCLUDED.start_offset_ms,
    duration_ms = EXCLUDED.duration_ms,
    release_year = COALESCE(EXCLUDED.release_year, tracks.release_year);
