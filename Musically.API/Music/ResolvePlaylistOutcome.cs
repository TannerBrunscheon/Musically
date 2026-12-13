namespace Musically.API.Music;

public sealed record PlaylistResolutionSuccess(IReadOnlyList<ResolvedMusicTrack> Tracks);

public sealed record PlaylistProviderNotConfigured(string ProviderType, string Message);

public sealed record PlaylistUserConnectionRequired(string ProviderType, string Message);

public sealed record PlaylistNotFoundOrInvalid(string ProviderType, string Message);

public sealed record PlaylistProviderError(string ProviderType, string ErrorCode, string Message);

public union ResolvePlaylistOutcome(
    PlaylistResolutionSuccess,
    PlaylistProviderNotConfigured,
    PlaylistUserConnectionRequired,
    PlaylistNotFoundOrInvalid,
    PlaylistProviderError);
