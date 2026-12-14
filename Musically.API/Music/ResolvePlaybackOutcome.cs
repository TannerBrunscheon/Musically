namespace Musically.API.Music;

public sealed record PlaybackResolutionSuccess(ResolvedPlayback Playback);

public sealed record PlaybackUnavailable(string ProviderType, string Reason);

public union ResolvePlaybackOutcome(PlaybackResolutionSuccess, PlaybackUnavailable);
