namespace Musically.API.Contracts;

/// <summary>
/// How song points decay as playback time progresses.
/// </summary>
public enum DecayCurve
{
    Linear = 0,
    Flat = 1,
    Stepped = 2,
    Exponential = 3
}

/// <summary>
/// Order in which masked alphanumeric characters are revealed during a song.
/// </summary>
public enum RevealOrder
{
    RareFirst = 0,
    CommonFirst = 1,
    Random = 2,
    WordStartsFirst = 3,
    LeftToRight = 4
}

/// <summary>
/// Which mask(s) receive scheduled letter reveals during active play.
/// </summary>
public enum RevealTargetMode
{
    SharedBag = 0,
    SeparateBalancedPools = 1,
    TitleOnly = 2,
    ArtistOnly = 3
}

/// <summary>
/// How word boundaries and punctuation appear in masked titles and artists.
/// </summary>
public enum ShowWordStructure
{
    SpacesAndPunctuation = 0,
    WordLengthsOnly = 1,
    HiddenBoundaries = 2
}

/// <summary>
/// Which target(s) players must solve on each song.
/// </summary>
public enum RequiredTargets
{
    TitleAndArtist = 0,
    TitleOnly = 1,
    ArtistOnly = 2,
    TitleOrArtist = 3
}

/// <summary>
/// Damerau-Levenshtein fuzzy typo tolerance tier for guesses.
/// </summary>
public enum TypoTolerance
{
    Strict = 0,
    Standard = 1,
    Forgiving = 2
}

/// <summary>
/// Condition for ending an active song before the full track duration completes.
/// </summary>
public enum EndSongEarlyMode
{
    Off = 0,
    AllSolved = 1,
    PercentSolved = 2,
    FirstNSolvers = 3
}

/// <summary>
/// Built-in game-wide ruleset presets; any manual edit switches to <see cref="Custom"/>.
/// </summary>
public enum GameRulesPreset
{
    Custom = 0,
    Classic = 1,
    PartyCasual = 2,
    HardcorePurist = 3,
    SpeedBlitz = 4
}

/// <summary>
/// Lobby-locked scoring ruleset for a game room.
/// </summary>
[GenerateSerializer]
public sealed record ScoringRulesDto(
    [property: Id(0)] ScoringMode ScoringMode = ScoringMode.Absolute,
    [property: Id(1)] int MaxSongPoints = 1000,
    [property: Id(2)] int MinFloorPoints = 150,
    [property: Id(3)] int TitlePointSharePercent = 50,
    [property: Id(4)] DecayCurve DecayCurve = DecayCurve.Linear,
    [property: Id(5)] int WrongGuessPenalty = 0,
    [property: Id(6)] int RelativeRoundTargetPoints = 1000);

/// <summary>
/// Lobby-locked progressive letter reveal ruleset for a game room.
/// </summary>
[GenerateSerializer]
public sealed record RevealRulesDto(
    [property: Id(0)] int MaxRevealPercent = 100,
    [property: Id(1)] int InitialSilenceSeconds = 8,
    [property: Id(2)] int FinalRevealBufferSeconds = 4,
    [property: Id(3)] RevealOrder RevealOrder = RevealOrder.RareFirst,
    [property: Id(4)] RevealTargetMode RevealTargetMode = RevealTargetMode.SharedBag,
    [property: Id(5)] ShowWordStructure ShowWordStructure = ShowWordStructure.SpacesAndPunctuation);

/// <summary>
/// Lobby-locked guessing, cooldown, and normalization ruleset for a game room.
/// </summary>
[GenerateSerializer]
public sealed record MatchingRulesDto(
    [property: Id(0)] RequiredTargets RequiredTargets = RequiredTargets.TitleAndArtist,
    [property: Id(1)] int WrongGuessCooldownMs = 1000,
    [property: Id(2)] int? MaxGuessesPerSong = null,
    [property: Id(3)] TypoTolerance TypoTolerance = TypoTolerance.Standard,
    [property: Id(4)] bool IgnoreLeadingThe = true,
    [property: Id(5)] bool AllowAmpersandSwap = true,
    [property: Id(6)] bool RequireFeaturedArtist = false,
    [property: Id(7)] bool StripEditionTags = true);

/// <summary>
/// Lobby-locked pacing, early-end, pass, and visibility ruleset for a game room.
/// </summary>
[GenerateSerializer]
public sealed record PacingRulesDto(
    [property: Id(0)] bool AllowPlayerPass = false,
    [property: Id(1)] EndSongEarlyMode EndSongEarlyMode = EndSongEarlyMode.AllSolved,
    [property: Id(2)] int EndSongEarlyThreshold = 100,
    [property: Id(3)] bool LockRoomAfterStart = false,
    [property: Id(4)] bool HideLiveScoresUntilSummary = false,
    [property: Id(5)] bool ShowStageSolvers = true,
    [property: Id(6)] int SongDurationSeconds = 60);

/// <summary>
/// Extensible room rules &amp; live pacing settings synchronized across Host, Stage, and DB recovery.
/// The four nested sub-records are Lobby-locked (`Game Rules` tab); the three scalar fields stay
/// live-editable mid-game (`Settings` tab).
/// </summary>
[GenerateSerializer]
public sealed record RoomOptionsDto(
    [property: Id(0)] ScoringRulesDto Scoring,
    [property: Id(1)] RevealRulesDto Reveals,
    [property: Id(2)] MatchingRulesDto Matching,
    [property: Id(3)] PacingRulesDto Pacing,
    [property: Id(4)] bool AutoAdvanceEnabled = false,
    [property: Id(5)] int SummaryDurationMs = 10000,
    [property: Id(6)] int ScoreboardRevealIntervalMs = 1500,
    [property: Id(7)] RaffleOptionsDto? Raffles = null,
    [property: Id(8)] ThemeRulesDto? Theme = null,
    [property: Id(9)] ChatOptionsDto? Chat = null)
{
    public RoomOptionsDto()
        : this(new ScoringRulesDto(), new RevealRulesDto(), new MatchingRulesDto(), new PacingRulesDto())
    {
    }
}

/// <summary>
/// Partial-update payload for Host room options mutations (`null` fields preserve current value).
/// </summary>
[GenerateSerializer]
public sealed record UpdateRoomOptionsInputDto(
    [property: Id(0)] ScoringRulesDto? Scoring = null,
    [property: Id(1)] RevealRulesDto? Reveals = null,
    [property: Id(2)] MatchingRulesDto? Matching = null,
    [property: Id(3)] PacingRulesDto? Pacing = null,
    [property: Id(4)] bool? AutoAdvanceEnabled = null,
    [property: Id(5)] int? SummaryDurationMs = null,
    [property: Id(6)] int? ScoreboardRevealIntervalMs = null,
    [property: Id(7)] RaffleOptionsDto? Raffles = null,
    [property: Id(8)] ThemeRulesDto? Theme = null,
    [property: Id(9)] ChatOptionsDto? Chat = null);
