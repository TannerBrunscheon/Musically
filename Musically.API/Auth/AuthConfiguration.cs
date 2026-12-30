using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Musically.API.Auth;

/// <summary>
/// Registers cookie + self-hosted Logto OIDC BFF authentication services cleanly.
/// </summary>
public static class AuthConfigurationExtensions
{
    public static IServiceCollection AddMusicallyAuth(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.Configure<LogtoOptions>(configuration.GetSection(LogtoOptions.SectionName));
        services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.SectionName));

        LogtoOptions logtoOptions = configuration.GetSection(LogtoOptions.SectionName).Get<LogtoOptions>() ?? new();

        AuthenticationBuilder authBuilder = services.AddAuthentication(options =>
        {
            options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultAuthenticateScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            // Always challenge API/Hub callers with the Cookie scheme so OnRedirectToLogin emits
            // 401 JSON instead of 302 redirecting unauthenticated API requests to Logto.
            // Interactive browser login (/api/auth/login) challenges OpenIdConnect explicitly.
            options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        });

        authBuilder.AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
        {
            options.Cookie.Name = AuthConstants.CookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
            options.SlidingExpiration = true;
            options.ExpireTimeSpan = TimeSpan.FromDays(14);

            options.Events.OnRedirectToLogin = context =>
            {
                if (IsApiOrHubRequest(context.Request.Path))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return context.Response.WriteAsJsonAsync(new
                    {
                        error = "unauthorized",
                        message = "Authentication is required."
                    });
                }

                context.Response.Redirect(context.RedirectUri);
                return Task.CompletedTask;
            };

            options.Events.OnRedirectToAccessDenied = context =>
            {
                if (IsApiOrHubRequest(context.Request.Path))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return context.Response.WriteAsJsonAsync(new
                    {
                        error = "forbidden",
                        message = "Insufficient permissions."
                    });
                }

                context.Response.Redirect(context.RedirectUri);
                return Task.CompletedTask;
            };
        });

        if (logtoOptions.IsConfigured)
        {
            authBuilder.AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, options =>
            {
                options.Authority = logtoOptions.Authority!.TrimEnd('/');
                options.ClientId = logtoOptions.ClientId;
                options.ClientSecret = logtoOptions.ClientSecret;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.ResponseMode = OpenIdConnectResponseMode.Query;
                options.UsePkce = true;
                // Logto's PAR (/oidc/request) rejects standard client OIDC pushes with invalid_scope in .NET 9+;
                // disable PAR so PKCE Authorization Code redirects go straight to Logto's /oidc/auth endpoint.
                options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
                options.GetClaimsFromUserInfoEndpoint = true;
                options.MapInboundClaims = false;
                options.SaveTokens = true;
                options.CallbackPath = AuthConstants.CallbackPath;
                // Intentionally do not bind options.SignedOutCallbackPath to AuthConstants.SignedOutCallbackPath:
                // AuthController.LogoutAsync constructs the Logto end_session URL manually without issuing an
                // OIDC sign-out correlation cookie, so letting OpenIdConnectHandler intercept the callback
                // returns an empty 200 OK instead of letting AuthController.SignoutCallback redirect to "/".
                options.SignedOutRedirectUri = "/";
                options.RequireHttpsMetadata = !environment.IsDevelopment() ||
                    options.Authority.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

                options.Scope.Clear();
                options.Scope.Add("openid");
                options.Scope.Add("profile");
                options.Scope.Add("email");

                options.ClaimActions.MapUniqueJsonKey("email", "email");
                options.ClaimActions.MapUniqueJsonKey("email_verified", "email_verified");
                options.ClaimActions.MapUniqueJsonKey("name", "name");
                options.ClaimActions.MapUniqueJsonKey("preferred_username", "preferred_username");
                options.ClaimActions.MapUniqueJsonKey("picture", "picture");

                options.Events.OnTokenValidated = async context =>
                {
                    if (context.Principal is null)
                    {
                        context.Fail("OIDC principal was null.");
                        return;
                    }

                    IUserSyncService? userSync = context.HttpContext.RequestServices.GetService<IUserSyncService>();
                    if (userSync is null)
                    {
                        context.Fail("Database persistence is unavailable for user synchronization.");
                        return;
                    }

                    UserRecord user = await userSync.UpsertUserFromPrincipalAsync(
                        context.Principal,
                        context.HttpContext.RequestAborted);
                    context.Principal = UserSyncService.EnrichPrincipal(context.Principal, user);
                };

                options.Events.OnRemoteFailure = context =>
                {
                    ILogger logger = context.HttpContext.RequestServices
                        .GetRequiredService<ILoggerFactory>()
                        .CreateLogger("Musically.API.Auth.Oidc");
                    logger.LogWarning(context.Failure, "OIDC remote authentication failure.");
                    context.Response.Redirect("/?authError=1");
                    context.HandleResponse();
                    return Task.CompletedTask;
                };
            });
        }

        services.AddAuthorizationBuilder()
            .AddPolicy(AuthConstants.AdminPolicy, policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.RequireClaim(MusicallyClaimTypes.IsAdmin, "true");
            });
        return services;
    }

    private static bool IsApiOrHubRequest(PathString path) =>
        path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase);
}
