using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Musically.API.Auth;
using Npgsql;

namespace Musically.LoadTest;

public static class CookieAuthHelper
{
    public const string LoadTestSubject = "loadtest-synthetic-host";

    public static async Task<string> ResolveOrMintHostCookieAsync(
        LoadTestOptions options,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(options.HostCookie))
        {
            return options.HostCookie;
        }

        if (string.IsNullOrWhiteSpace(options.DbConnectionString))
        {
            throw new InvalidOperationException(
                "Either --host-cookie (MUSICALLY_AUTH_COOKIE) or --db-connection is required for authenticated Host flows.");
        }

        NpgsqlConnectionStringBuilder csBuilder = new(options.DbConnectionString)
        {
            MaxPoolSize = 4
        };
        await using NpgsqlDataSource dataSource = new NpgsqlDataSourceBuilder(csBuilder.ConnectionString).Build();

        // Ensure a persisted Data Protection key exists (either created by API or bootstrapped here).
        await WaitForApiOrBootstrapDataProtectionKeyAsync(dataSource, cancellationToken);

        Guid userId;
        await using (NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken))
        {
            const string upsertUserSql = """
                INSERT INTO users (logto_subject, email, display_name, is_admin)
                VALUES (@Subject, 'loadtest@musically.local', 'LoadTest Host', false)
                ON CONFLICT (logto_subject) DO UPDATE
                SET display_name = EXCLUDED.display_name,
                    updated_at_utc = now()
                RETURNING user_id;
                """;

            userId = await conn.ExecuteScalarAsync<Guid>(
                new CommandDefinition(upsertUserSql, new { Subject = LoadTestSubject }, cancellationToken: cancellationToken));
        }

        ServiceCollection services = new();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddSingleton(dataSource);
        services.AddDataProtection()
            .SetApplicationName("Musically")
            .PersistKeysToPostgres(services);

        await using ServiceProvider sp = services.BuildServiceProvider();
        IDataProtectionProvider dp = sp.GetRequiredService<IDataProtectionProvider>();
        IDataProtector cookieProtector = dp.CreateProtector(
            "Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware",
            CookieAuthenticationDefaults.AuthenticationScheme,
            "v2");

        TicketDataFormat ticketFormat = new(cookieProtector);

        ClaimsIdentity identity = new(
        [
            new Claim("sub", LoadTestSubject),
            new Claim(MusicallyClaimTypes.UserId, userId.ToString("D")),
            new Claim(MusicallyClaimTypes.DisplayName, "LoadTest Host"),
            new Claim(MusicallyClaimTypes.IsAdmin, "false")
        ],
        CookieAuthenticationDefaults.AuthenticationScheme);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        AuthenticationProperties props = new()
        {
            IssuedUtc = now,
            ExpiresUtc = now.AddDays(1),
            IsPersistent = true
        };

        AuthenticationTicket ticket = new(new ClaimsPrincipal(identity), props, CookieAuthenticationDefaults.AuthenticationScheme);
        return ticketFormat.Protect(ticket);
    }

    private static async Task WaitForApiOrBootstrapDataProtectionKeyAsync(
        NpgsqlDataSource dataSource,
        CancellationToken cancellationToken)
    {
        for (int i = 0; i < 15; i++)
        {
            await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
            int keyCount = await conn.ExecuteScalarAsync<int>(
                new CommandDefinition("SELECT COUNT(*)::int FROM data_protection_keys;", cancellationToken: cancellationToken));
            if (keyCount > 0)
            {
                return;
            }

            await Task.Delay(200, cancellationToken);
        }
    }
}
