# Card 012: 60s Rounds, Start-From-Beginning Playback & Dual Title/Artist Bag Guessing

## Goal
Align live gameplay with host-tested expectations:
1. Start every song at `startOffsetMs = 0` (the beginning of the track).
2. Play **1-minute rounds (`60,000 ms`)** instead of 30 seconds (`30,000 ms`), including 62-second bundled demo MP3s and `V4` DB default updates.
3. Require players to guess **both Song Title and Artist separately** in any order (`Title` first or `Artist` first), matching every submitted guess against unsolved Title and Artist targets while preserving edition-tag sanitization (`TitleSanitizer`) for noisy remaster/live tags.
4. Treat Song Title and Artist alphanumeric characters as **one combined frequency-tiered shuffled bag** for progressive reveals across both boards.

## Verification
- Backend suite (`dotnet test Musically.sln -c Release` in `mcr.microsoft.com/dotnet/sdk:11.0` with `postgres:17`)
- Frontend checks (`npm run lint:oxlint`, `npm run test:run`, `npm run build`, `npm audit --omit=dev`)
- Docker Compose full-stack build + `node scripts/smoke-test.mjs http://127.0.0.1:8080 --allow-unconfigured-auth`
