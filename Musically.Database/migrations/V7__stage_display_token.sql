-- Card 016 (Slice 1): Rotatable read-only Stage Display token hash persisted per room.

ALTER TABLE rooms
    ADD COLUMN IF NOT EXISTS display_token_hash text NULL;
