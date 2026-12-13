namespace Musically.API.Persistence.RoomState;

public sealed record StartedRoundRecord(
    Guid RoundId,
    string RoomCode,
    int RoundNumber,
    int TotalRounds,
    int RevealSeed,
    string MaskedInitial,
    SelectedTrack Track,
    int GameRoundNumber = 0,
    int SongNumber = 0,
    int EffectiveSongsInRound = 1);
