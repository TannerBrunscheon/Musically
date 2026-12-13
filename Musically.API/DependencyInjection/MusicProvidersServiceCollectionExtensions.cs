using Musically.API.Music;
using Musically.API.Music.Local;
using Musically.API.Music.Spotify;

namespace Musically.API.DependencyInjection;

/// <summary>
/// Registers pluggable music providers, Spotify OAuth HTTP client/options, and local demo track seeding.
/// </summary>
public static class MusicProvidersServiceCollectionExtensions
{
    public static IServiceCollection AddMusicallyMusicProviders(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<SpotifyOptions>(configuration.GetSection(SpotifyOptions.SectionName));
        services.AddHttpClient(SpotifyMusicProvider.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddSingleton<LocalDemoMusicProvider>();
        services.AddSingleton<SpotifyMusicProvider>();
        services.AddSingleton<IMusicProvider>(sp => sp.GetRequiredService<LocalDemoMusicProvider>());
        services.AddSingleton<IMusicProvider>(sp => sp.GetRequiredService<SpotifyMusicProvider>());
        services.AddSingleton<IMusicProviderRegistry, MusicProviderRegistry>();
        services.AddHostedService<LocalDemoTrackSeeder>();
        return services;
    }
}
