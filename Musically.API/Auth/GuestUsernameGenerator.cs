using System.Security.Cryptography;
using Dapper;
using Musically.API.Hubs;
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

        string? normalizedRoomCode = null;
        if (!string.IsNullOrWhiteSpace(roomCode))
        {
            string candidateCode = GameGroupNames.NormalizeRoomCode(roomCode);
            if (GameGroupNames.IsValidRoomCode(candidateCode))
            {
                normalizedRoomCode = candidateCode;
            }
        }

        List<string> candidates = new(16);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < 16; i++)
        {
            string candidate = GenerateCandidate(includeNumericTag: i >= 10);
            if (seen.Add(candidate))
            {
                candidates.Add(candidate);
            }
        }

        string[] lowerCandidates = candidates.Select(c => c.ToLowerInvariant()).ToArray();

        const string takenSql = """
            SELECT lower(display_name)
            FROM users
            WHERE lower(display_name) = ANY(@Candidates)
            UNION
            SELECT lower(display_name)
            FROM room_players
            WHERE @RoomCode IS NOT NULL
              AND room_code = @RoomCode
              AND lower(display_name) = ANY(@Candidates);
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        HashSet<string> taken = (await connection.QueryAsync<string>(
            new CommandDefinition(
                takenSql,
                new { Candidates = lowerCandidates, RoomCode = normalizedRoomCode },
                cancellationToken: cancellationToken)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (string candidate in candidates)
        {
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }

        return GenerateCandidate(includeNumericTag: true);
    }
}
