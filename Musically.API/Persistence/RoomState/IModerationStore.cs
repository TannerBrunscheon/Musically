namespace Musically.API.Persistence.RoomState;

public interface IModerationStore
{
    Task PersistScoreAdjustmentAsync(
        ScoreAdjustmentPersistenceRequest request,
        CancellationToken cancellationToken = default);

    Task PersistPlayerKickAsync(
        KickPlayerPersistenceRequest request,
        CancellationToken cancellationToken = default);
}
