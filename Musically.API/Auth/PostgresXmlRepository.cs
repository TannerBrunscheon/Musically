using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Npgsql;

namespace Musically.API.Auth;

/// <summary>
/// Persists ASP.NET Core Data Protection key-ring XML in PostgreSQL (`data_protection_keys`)
/// so BFF auth cookies and OIDC correlation/nonce cookies survive container restarts.
/// </summary>
public sealed class PostgresXmlRepository(NpgsqlDataSource dataSource, ILogger<PostgresXmlRepository> logger)
    : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        List<XElement> elements = [];

        using NpgsqlConnection connection = dataSource.OpenConnection();
        using NpgsqlCommand command = new(
            "SELECT xml FROM data_protection_keys ORDER BY created_at_utc ASC;",
            connection);

        using NpgsqlDataReader reader = command.ExecuteReader();
        while (reader.Read())
        {
            string xml = reader.GetString(0);
            elements.Add(XElement.Parse(xml));
        }

        return elements;
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);

        using NpgsqlConnection connection = dataSource.OpenConnection();
        using NpgsqlCommand command = new(
            "INSERT INTO data_protection_keys (friendly_name, xml) VALUES (@friendlyName, @xml);",
            connection);

        command.Parameters.AddWithValue("friendlyName", (object?)friendlyName ?? DBNull.Value);
        command.Parameters.AddWithValue("xml", element.ToString(SaveOptions.DisableFormatting));
        command.ExecuteNonQuery();

        logger.LogInformation("Stored ASP.NET Core Data Protection key '{FriendlyName}' in PostgreSQL.", friendlyName);
    }
}

public static class PostgresDataProtectionExtensions
{
    /// <summary>
    /// Configures Data Protection key persistence using PostgreSQL when a shared NpgsqlDataSource exists.
    /// </summary>
    public static IDataProtectionBuilder PersistKeysToPostgres(
        this IDataProtectionBuilder builder,
        IServiceCollection services)
    {
        services.AddSingleton<IXmlRepository, PostgresXmlRepository>();
        services.AddOptions<KeyManagementOptions>()
            .Configure<IXmlRepository>((options, repository) =>
            {
                options.XmlRepository = repository;
            });

        return builder;
    }
}
