using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Game.Flow;
using Musically.API.Game.Grains;
using Musically.API.Game.Queue;
using Musically.API.Game.Shared;
using Musically.API.Security;

namespace Musically.Tests.Game.Grains;

public sealed class RoomGrainFencingTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);

    private static (RoomRuntimeState State, Guid HostId, string HostToken, SelectedTrack[] Tracks) CreateLobbyState()
    {
        Guid hostId = Guid.NewGuid();
        string hostToken = SecurityGuards.GenerateHostToken();
        string hostTokenHash = SecurityGuards.HashHostToken(hostToken);

        SelectedTrack[] tracks =
        [
            new(Guid.Parse("11111111-1111-4111-8111-111111111101"), "Track One", "Track One", "Artist A", null, "local", "/media/1", 0, 30000),
            new(Guid.Parse("11111111-1111-4111-8111-111111111102"), "Track Two", "Track Two", "Artist B", null, "local", "/media/2", 0, 30000),
            new(Guid.Parse("11111111-1111-4111-8111-111111111103"), "Track Three", "Track Three", "Artist C", null, "local", "/media/3", 0, 30000)
        ];

        RoomRuntimeState state = new("FENCE1", hostId, "Host", hostTokenHash, totalRounds: 2, songsPerRound: 1, ScoringMode.Absolute, BaseUtc);
        state.RecordAndApplyEvent(
            new RoomCreatedEvent(
                hostId,
                "Host",
                hostTokenHash,
                TotalRounds: 2,
                SongsPerRound: 1,
                new RoomOptionsDto(),
                DisplayToken: null,
                DisplayTokenHash: null,
                ProviderType: "local",
                ExternalPlaylistId: null,
                PlaylistTrackIds: tracks.Select(t => t.TrackId).ToArray(),
                RoundPlans:
                [
                    new RoomRoundPlanSpec(1, "local", null, "Initial Pack", 1, 1, false, [tracks[0].TrackId], [tracks[0].TrackId]),
                    new RoomRoundPlanSpec(2, "local", null, "Initial Pack 2", 1, 1, false, [tracks[1].TrackId], [tracks[1].TrackId])
                ],
                InitialTracks: tracks),
            BaseUtc);
        state.DisplayConnectionIds.Add("conn-stage");
        return (state, hostId, hostToken, tracks);
    }

    [Fact]
    public void UpdatePlaylist_InterleavedSlowAAndFastB_BWinsAndStaleARejected()
    {
        (RoomRuntimeState state, Guid hostId, string hostToken, SelectedTrack[] tracks) = CreateLobbyState();

        long revBeforeEdits = state.QueueRevision;

        // Fast B commits first using revBeforeEdits
        QueuePlanMutationHelper.DecideUpdatePlaylist(
            state, hostId, hostToken, gameRoundNumber: 2, "spotify", "pl-B", "Playlist B",
            [tracks[1]], [tracks[1].TrackId], BaseUtc.AddSeconds(1), expectedQueueRevision: revBeforeEdits);

        Assert.Equal("Playlist B", state.GetRoundPlan(2)!.PlaylistName);
        Assert.Equal(revBeforeEdits + 1, state.QueueRevision);

        // Slow A arrives late with stale revBeforeEdits -> rejected, Playlist B remains intact
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() =>
            QueuePlanMutationHelper.DecideUpdatePlaylist(
                state, hostId, hostToken, gameRoundNumber: 2, "spotify", "pl-A", "Playlist A",
                [tracks[2]], [tracks[2].TrackId], BaseUtc.AddSeconds(2), expectedQueueRevision: revBeforeEdits));

        Assert.Contains("modified by another action", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Playlist B", state.GetRoundPlan(2)!.PlaylistName);
    }

    [Fact]
    public void AddGameRound_DuplicateWithStaleQueueRevision_IsRejectedCleanly()
    {
        (RoomRuntimeState state, Guid hostId, string hostToken, SelectedTrack[] tracks) = CreateLobbyState();
        long initialRevision = state.QueueRevision;

        QueueRoundPlanDecisions.DecideAddGameRound(
            state, hostId, hostToken, "local", null, "Extra Round 1", 1,
            [tracks[2]], [tracks[2].TrackId], BaseUtc.AddSeconds(1), expectedQueueRevision: initialRevision);

        Assert.Equal(3, state.TotalRounds);
        Assert.Equal(initialRevision + 1, state.QueueRevision);

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() =>
            QueueRoundPlanDecisions.DecideAddGameRound(
                state, hostId, hostToken, "local", null, "Duplicate Extra", 1,
                [tracks[2]], [tracks[2].TrackId], BaseUtc.AddSeconds(2), expectedQueueRevision: initialRevision));

        Assert.Contains("modified by another action", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, state.TotalRounds);
    }

    [Fact]
    public void UpdatePlaylist_UnrelatedGameplayAndPresenceEvents_DoNotBumpQueueRevision()
    {
        (RoomRuntimeState state, Guid hostId, string hostToken, SelectedTrack[] tracks) = CreateLobbyState();
        long revBeforeGameplay = state.QueueRevision;

        state.RecordAndApplyEvent(
            new PlayerJoinedEvent("11111111-1111-4111-8111-111111111111", Guid.NewGuid(), null, "Alice", 0),
            BaseUtc.AddSeconds(1));
        state.RecordAndApplyEvent(
            new PlayerDisconnectedEvent("11111111-1111-4111-8111-111111111111"),
            BaseUtc.AddSeconds(2));

        Assert.Equal(revBeforeGameplay, state.QueueRevision);

        // Editing unstarted Round 2 with the pre-gameplay QueueRevision still succeeds (no false conflict)
        QueuePlanMutationHelper.DecideUpdatePlaylist(
            state, hostId, hostToken, gameRoundNumber: 2, "local", null, "Updated Round 2",
            [tracks[2]], [tracks[2].TrackId], BaseUtc.AddSeconds(3), expectedQueueRevision: revBeforeGameplay);

        Assert.Equal("Updated Round 2", state.GetRoundPlan(2)!.PlaylistName);
    }

    [Fact]
    public void StartGeneration_StaleCancelAndFinishGameRace_FenceLateMutations()
    {
        (RoomRuntimeState state, Guid hostId, string hostToken, SelectedTrack[] tracks) = CreateLobbyState();

        // Start attempt #1
        StartRoundPreparation prep1 = GameFlowDecisions.PrepareStartNextRound(state, hostId, hostToken, allowAutoAdvance: false);
        Assert.True(state.IsStartingRound);
        Assert.Equal(1, prep1.StartGeneration);

        // Stale cancellation (generation 0) must NOT clear attempt #1
        if (state.ActiveStartGeneration == 0)
        {
            state.IsStartingRound = false;
        }
        Assert.True(state.IsStartingRound);

        // FinishGame invalidates active generation and clears IsStartingRound
        state.RecordAndApplyEvent(new GameFinishedEvent(hostId), BaseUtc.AddSeconds(5));
        Assert.Equal(RoomStatus.Finished, state.Status);
        Assert.False(state.IsStartingRound);
        Assert.True(state.ActiveStartGeneration > prep1.StartGeneration);

        // Late commit for attempt #1 is rejected cleanly
        StartedRoundRecord fakeStarted = new(
            Guid.NewGuid(), state.RoomCode, prep1.NextRoundNumber, 1, 42, string.Empty, tracks[0], 1, 1);
        Assert.Throws<InvalidOperationException>(() =>
            GameFlowDecisions.DecideCommitStartedRound(
                state, hostId, hostToken, fakeStarted, tracks[0], prep1, BaseUtc.AddSeconds(6)));
        Assert.Equal(RoomStatus.Finished, state.Status);
    }

    [Fact]
    public void RoomSnapshotMapper_RoundTripsQueueRevisionAcrossRestore()
    {
        (RoomRuntimeState state, Guid hostId, string hostToken, SelectedTrack[] tracks) = CreateLobbyState();

        QueuePlanMutationHelper.DecideUpdatePlaylist(
            state, hostId, hostToken, gameRoundNumber: 2, "local", null, "Snapshot Pack",
            [tracks[2]], [tracks[2].TrackId], BaseUtc.AddSeconds(1), expectedQueueRevision: state.QueueRevision);
        Assert.Equal(1, state.QueueRevision);

        RoomRuntimeSnapshot snapshot = RoomSnapshotMapper.Capture(state);
        string json = RoomSnapshotMapper.Serialize(snapshot);
        RoomRuntimeSnapshot deserialized = RoomSnapshotMapper.Deserialize(json);
        RoomRuntimeState restored = RoomSnapshotMapper.Restore(deserialized, state.EventStream.LastSeq, []);

        Assert.Equal(1, restored.QueueRevision);
    }
}
