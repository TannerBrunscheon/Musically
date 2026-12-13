using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR.Client;
using Musically.API.Contracts;

namespace Musically.Tests.Characterization;

public sealed class RecordingHubClient
{
    public sealed record LoadTrackEvent(Guid RoundId, string ProviderType, string PlaybackUri, int StartOffsetMs, int DurationMs);
    public sealed record PlayerSolvedEvent(Guid PlayerId, string DisplayName, string Target, int PointsAwarded, int TotalScore, int SolveTimeMs, bool FullySolved);
    public sealed record RoomRosterEvent(int ActivePlayerCount, IReadOnlyList<PlayerSummaryDto> TopPlayers);
    public sealed record RoundStartedEvent(Guid RoundId, int RoundNumber, int TotalRounds, string InitialTitleMask, string InitialArtistMask, int DurationMs);
    public sealed record RevealCharactersEvent(Guid RoundId, IReadOnlyList<CharRevealDto> Reveals);
    public sealed record RoundElapsedEvent(Guid RoundId, int ElapsedMs);
    public sealed record RoundEndedEvent(Guid RoundId, string Title, string Artist, string? AlbumArtUrl, IReadOnlyList<PlayerSummaryDto> Leaderboard);
    public sealed record StandingsUpdatedEvent(SummaryDetailsDto? Summary, IReadOnlyList<PlayerSummaryDto> TopPlayers);
    public sealed record GameEndedEvent(int TotalRounds, IReadOnlyList<PlayerSummaryDto> FinalLeaderboard);
    public sealed record GuessAcceptedEvent(Guid RoundId, string Target, int PointsAwarded, int TotalScore, int RankInRound, bool FullySolved);
    public sealed record GuessRejectedEvent(Guid RoundId, string Reason, int CooldownMs);
    public sealed record KickedFromRoomEvent(string RoomCode, string Reason);

    public ConcurrentQueue<LoadTrackEvent> LoadTracks { get; } = new();
    public ConcurrentQueue<PlayerSolvedEvent> PlayerSolvedNotifications { get; } = new();
    public ConcurrentQueue<RoomRosterEvent> RoomRosterUpdates { get; } = new();
    public ConcurrentQueue<HostActiveSongDto> HostSongMetadataUpdates { get; } = new();
    public ConcurrentQueue<RoomQueueDto> RoomQueueUpdates { get; } = new();
    public ConcurrentQueue<RoundStartedEvent> RoundsStarted { get; } = new();
    public ConcurrentQueue<SongContextDto> SongContextUpdates { get; } = new();
    public ConcurrentQueue<RevealCharactersEvent> CharacterReveals { get; } = new();
    public ConcurrentQueue<RoundElapsedEvent> RoundsPaused { get; } = new();
    public ConcurrentQueue<RoundElapsedEvent> RoundsResumed { get; } = new();
    public ConcurrentQueue<RoundEndedEvent> RoundsEnded { get; } = new();
    public ConcurrentQueue<SummaryDetailsDto> StageSummariesUpdated { get; } = new();
    public ConcurrentQueue<StandingsUpdatedEvent> StandingsUpdates { get; } = new();
    public ConcurrentQueue<DateTimeOffset> ScoreboardRevealsCompleted { get; } = new();
    public ConcurrentQueue<RoomOptionsDto> RoomOptionsUpdates { get; } = new();
    public ConcurrentQueue<GameEndedEvent> GamesEnded { get; } = new();
    public ConcurrentQueue<GuessAcceptedEvent> GuessesAccepted { get; } = new();
    public ConcurrentQueue<GuessRejectedEvent> GuessesRejected { get; } = new();
    public ConcurrentQueue<RoomSyncSnapshotDto> FullStateSyncs { get; } = new();
    public ConcurrentQueue<KickedFromRoomEvent> KickedEvents { get; } = new();
    public ConcurrentQueue<string> DisplayTokensRevoked { get; } = new();

    public void Attach(HubConnection connection)
    {
        connection.On<Guid, string, string, int, int>(
            "LoadTrack",
            (roundId, providerType, playbackUri, startOffsetMs, durationMs) =>
                LoadTracks.Enqueue(new LoadTrackEvent(roundId, providerType, playbackUri, startOffsetMs, durationMs)));

        connection.On<Guid, string, string, int, int, int, bool>(
            "PlayerSolvedNotification",
            (playerId, displayName, target, pointsAwarded, totalScore, solveTimeMs, fullySolved) =>
                PlayerSolvedNotifications.Enqueue(new PlayerSolvedEvent(playerId, displayName, target, pointsAwarded, totalScore, solveTimeMs, fullySolved)));

        connection.On<int, IReadOnlyList<PlayerSummaryDto>>(
            "RoomRosterUpdated",
            (activeCount, topPlayers) => RoomRosterUpdates.Enqueue(new RoomRosterEvent(activeCount, topPlayers)));

        connection.On<HostActiveSongDto>(
            "HostSongMetadataUpdated",
            song => HostSongMetadataUpdates.Enqueue(song));

        connection.On<RoomQueueDto>(
            "RoomQueueUpdated",
            queue => RoomQueueUpdates.Enqueue(queue));

        connection.On<Guid, int, int, string, string, int>(
            "RoundStarted",
            (roundId, roundNumber, totalRounds, titleMask, artistMask, durationMs) =>
                RoundsStarted.Enqueue(new RoundStartedEvent(roundId, roundNumber, totalRounds, titleMask, artistMask, durationMs)));

        connection.On<SongContextDto>(
            "SongContextUpdated",
            context => SongContextUpdates.Enqueue(context));

        connection.On<Guid, IReadOnlyList<CharRevealDto>>(
            "RevealCharacters",
            (roundId, reveals) => CharacterReveals.Enqueue(new RevealCharactersEvent(roundId, reveals)));

        connection.On<Guid, int>(
            "RoundPaused",
            (roundId, elapsedMs) => RoundsPaused.Enqueue(new RoundElapsedEvent(roundId, elapsedMs)));

        connection.On<Guid, int>(
            "RoundResumed",
            (roundId, elapsedMs) => RoundsResumed.Enqueue(new RoundElapsedEvent(roundId, elapsedMs)));

        connection.On<Guid, string, string, string?, IReadOnlyList<PlayerSummaryDto>>(
            "RoundEnded",
            (roundId, title, artist, albumArtUrl, leaderboard) =>
                RoundsEnded.Enqueue(new RoundEndedEvent(roundId, title, artist, albumArtUrl, leaderboard)));

        connection.On<SummaryDetailsDto>(
            "StageSummaryUpdated",
            summary => StageSummariesUpdated.Enqueue(summary));

        connection.On<SummaryDetailsDto?, IReadOnlyList<PlayerSummaryDto>>(
            "StandingsUpdated",
            (summary, topPlayers) => StandingsUpdates.Enqueue(new StandingsUpdatedEvent(summary, topPlayers)));

        connection.On(
            "ScoreboardRevealCompleted",
            () => ScoreboardRevealsCompleted.Enqueue(DateTimeOffset.UtcNow));

        connection.On<RoomOptionsDto>(
            "RoomOptionsUpdated",
            options => RoomOptionsUpdates.Enqueue(options));

        connection.On<int, IReadOnlyList<PlayerSummaryDto>>(
            "GameEnded",
            (totalRounds, leaderboard) => GamesEnded.Enqueue(new GameEndedEvent(totalRounds, leaderboard)));

        connection.On<Guid, string, int, int, int, bool>(
            "GuessAccepted",
            (roundId, target, pointsAwarded, totalScore, rankInRound, fullySolved) =>
                GuessesAccepted.Enqueue(new GuessAcceptedEvent(roundId, target, pointsAwarded, totalScore, rankInRound, fullySolved)));

        connection.On<Guid, string, int>(
            "GuessRejected",
            (roundId, reason, cooldownMs) => GuessesRejected.Enqueue(new GuessRejectedEvent(roundId, reason, cooldownMs)));

        connection.On<RoomSyncSnapshotDto>(
            "FullStateSync",
            snapshot => FullStateSyncs.Enqueue(snapshot));

        connection.On<string, string>(
            "KickedFromRoom",
            (roomCode, reason) => KickedEvents.Enqueue(new KickedFromRoomEvent(roomCode, reason)));

        connection.On<string>(
            "DisplayTokenRevoked",
            roomCode => DisplayTokensRevoked.Enqueue(roomCode));
    }

    public static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan? timeout = null)
    {
        DateTime deadline = DateTime.UtcNow.Add(timeout ?? TimeSpan.FromSeconds(5));
        while (!predicate())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Timed out waiting for expected SignalR callback condition.");
            }

            await Task.Delay(15);
        }
    }
}
