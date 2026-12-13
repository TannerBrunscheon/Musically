using Dapper;
using Musically.API.Contracts;
using Npgsql;

namespace Musically.API.Persistence.Shared;

internal static class PostgresPersistenceHelpers
{
    public static async Task ExecuteInTransactionAsync(
        NpgsqlDataSource dataSource,
        string sql,
        object parameters,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, parameters, transaction: transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }

    public static RoomStatus ParseRoomStatus(string? raw) =>
        Enum.TryParse(raw, ignoreCase: true, out RoomStatus parsed) && Enum.IsDefined(parsed)
            ? parsed
            : RoomStatus.Lobby;

    public static ScoringMode ParseScoringMode(string? raw) =>
        Enum.TryParse(raw, ignoreCase: true, out ScoringMode parsed)
            ? parsed
            : ScoringMode.Absolute;

    public static DateTimeOffset ToUtcOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    public static DateTimeOffset? ToNullableUtcOffset(DateTime? value) =>
        value.HasValue ? ToUtcOffset(value.Value) : null;
}
