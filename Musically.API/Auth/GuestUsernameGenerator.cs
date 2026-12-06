using System.Security.Cryptography;
using Dapper;
using Npgsql;

namespace Musically.API.Auth;

/// <summary>
/// Generates fun, music-themed random guest usernames and checks database/room availability.
/// </summary>
public static class GuestUsernameGenerator
{
    private static readonly string[] Adjectives =
    [
        "Vinyl",
        "Treble",
        "Bass",
        "Synth",
        "Disco",
        "Tempo",
        "Jazz",
        "Indie",
        "Funky",
        "Chord",
        "Echo",
        "Reverb",
        "Groove",
        "Stereo",
        "Acoustic",
        "Riff",
        "HiHat",
        "Chorus",
        "Soulful",
        "Melodic",
        "Velvet",
        "Electric",
        "Neon",
        "LoFi",
        "Rhythm"
    ];

    private static readonly string[] Nouns =
    [
        "Fox",
        "Wolf",
        "Otter",
        "Owl",
        "Duck",
        "Tiger",
        "Hawk",
        "Bear",
        "Lynx",
        "Frog",
        "Koala",
        "Hare",
        "Eagle",
        "Badger",
        "Raven",
        "Panda",
        "Falcon",
        "Finch",
        "Viper",
        "Comet",
        "Penguin",
        "Maestro",
        "DJ",
        "Pianist",
        "Drummer"
    ];

    public static string GenerateCandidate(bool includeNumericTag = false)
    {
        string adjective = Adjectives[RandomNumberGenerator.GetInt32(Adjectives.Length)];
        string noun = Nouns[RandomNumberGenerator.GetInt32(Nouns.Length)];
        if (!includeNumericTag)
        {
            return $"{adjective}{noun}";
        }

        int tag = RandomNumberGenerator.GetInt32(10, 999);
        return $"{adjective}{noun}{tag}";
    }

    public static async Task<string> SuggestAvailableUsernameAsync(
        NpgsqlDataSource? dataSource,
        string? roomCode = null,
        CancellationToken cancellationToken = default)
    {
        if (dataSource is null)
        {
            return GenerateCandidate(includeNumericTag: false);
        }

        string? normalizedRoomCode = string.IsNullOrWhiteSpace(roomCode)
            ? null
            : roomCode.Trim().ToUpperInvariant();

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);

        for (int attempt = 0; attempt < 20; attempt++)
        {
            string candidate = GenerateCandidate(includeNumericTag: attempt >= 8);
            bool taken = await IsUsernameTakenAsync(connection, candidate, normalizedRoomCode, cancellationToken);
            if (!taken)
            {
                return candidate;
            }
        }

        return GenerateCandidate(includeNumericTag: true);
    }

    private static async Task<bool> IsUsernameTakenAsync(
        NpgsqlConnection connection,
        string candidate,
        string? normalizedRoomCode,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT EXISTS (
                SELECT 1 FROM users WHERE lower(display_name) = lower(@Candidate)
            ) OR (
                @RoomCode IS NOT NULL AND EXISTS (
                    SELECT 1 FROM room_players WHERE room_code = @RoomCode AND lower(display_name) = lower(@Candidate)
                )
            );
            """;

        return await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(
                sql,
                new { Candidate = candidate, RoomCode = normalizedRoomCode },
                cancellationToken: cancellationToken));
    }
}
