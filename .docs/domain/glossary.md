# Extended Domain Glossary

See [root `CONTEXT.md`](../../CONTEXT.md) for primary domain terms. Supplementary technical & operational terminology:

- **PostgreSignalR Backplane**: SignalR scale-out adapter configured with `ChannelRouting.Shared`, prefix `musictrivia`, single shared `NpgsqlDataSource`, and `AddBackplaneTablePayloadStrategy` (`NOTIFY` 8 KB ceiling).
- **BFF Auth (`musically.auth`)**: Backend-for-Frontend authentication pattern where `.NET 11` holds OIDC secrets and sets an `HttpOnly; SameSite=Lax` cookie; Vue 3 holds zero tokens or auth SDKs.
- **Claim Guest Stats (`claim-guest`)**: Attaching unclaimed guest `room_players` and `round_results` rows (`user_id IS NULL`) to a newly signed-in user via secret `playerSessionId`.
- **Host Token (`hostToken`)**: High-entropy per-room bearer secret stored client-side in `sessionStorage` and hashed (SHA-256) in Postgres `rooms.host_token_hash`; recoverable for the owning `host_user_id`.
- **Round-Relative Elapsed Time**: `currentAudioPositionMs - startOffsetMs`, normalized across both HTML5 `<audio>` and Spotify Web Playback SDK.
- **Chunked Scoreboard Reveal (`ChunkedLeaderboardReveal.vue`)**: Host summary display staging uncapped standings bottom-up before firing `CompleteScoreboardReveal`.
