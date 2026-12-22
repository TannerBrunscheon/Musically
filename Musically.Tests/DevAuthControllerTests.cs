using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Controllers;

namespace Musically.Tests;

public sealed class DevAuthControllerTests
{
    [Theory]
    [InlineData("Production", true)]
    [InlineData("Production", false)]
    [InlineData("Staging", true)]
    [InlineData("Development", false)]
    [InlineData("Testing", false)]
    public async Task LoginAsync_ReturnsNotFound_WhenOutsideAllowedEnvironmentOrDisabled(
        string environmentName,
        bool enableFlag)
    {
        DevAuthController controller = CreateController(environmentName, enableFlag, new StubUserSyncService());

        IActionResult result = await controller.LoginAsync(
            new DevLoginRequest("e2e@example.com", "E2E Tester"),
            CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public async Task LoginAsync_IssuesCookieAndReturnsSession_WhenEnabled(string environmentName)
    {
        StubAuthService authService = new();
        StubUserSyncService userSync = new();
        DevAuthController controller = CreateController(environmentName, enableFlag: true, userSync, authService);

        IActionResult result = await controller.LoginAsync(
            new DevLoginRequest("admin-e2e@example.com", "E2E Admin", IsAdmin: true),
            CancellationToken.None);

        OkObjectResult ok = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(ok.Value);
        Assert.True(authService.SignedIn);
        Assert.Equal(CookieAuthenticationDefaults.AuthenticationScheme, authService.LastScheme);
        Assert.Equal("true", authService.LastPrincipal?.FindFirstValue(MusicallyClaimTypes.IsAdmin));
        Assert.Equal("E2E Admin", authService.LastPrincipal?.FindFirstValue(MusicallyClaimTypes.DisplayName));
        Assert.Equal(1, userSync.UpsertCalls);
    }

    [Fact]
    public async Task LoginAsync_RejectsInvalidEmailOrDisplayName_WhenEnabled()
    {
        DevAuthController controller = CreateController("Development", enableFlag: true, new StubUserSyncService());

        IActionResult badEmail = await controller.LoginAsync(
            new DevLoginRequest("not-an-email", "Tester"),
            CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(badEmail);

        IActionResult badName = await controller.LoginAsync(
            new DevLoginRequest("valid@example.com", ""),
            CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(badName);
    }

    private static DevAuthController CreateController(
        string environmentName,
        bool enableFlag,
        IUserSyncService userSyncService,
        StubAuthService? authService = null)
    {
        ServiceCollection services = new();
        services.AddSingleton<IAuthenticationService>(authService ?? new StubAuthService());
        ServiceProvider provider = services.BuildServiceProvider();

        DefaultHttpContext httpContext = new() { RequestServices = provider };
        return new DevAuthController(
            new FakeHostEnvironment(environmentName),
            Options.Create(new AuthOptions { EnableDevLogin = enableFlag }),
            userSyncService)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };
    }

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Musically.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class StubAuthService : IAuthenticationService
    {
        public bool SignedIn { get; private set; }
        public string? LastScheme { get; private set; }
        public ClaimsPrincipal? LastPrincipal { get; private set; }

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            Task.FromResult(AuthenticateResult.NoResult());

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) =>
            Task.CompletedTask;

        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) =>
            Task.CompletedTask;

        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
        {
            SignedIn = true;
            LastScheme = scheme;
            LastPrincipal = principal;
            return Task.CompletedTask;
        }

        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) =>
            Task.CompletedTask;
    }

    private sealed class StubUserSyncService : IUserSyncService
    {
        public int UpsertCalls { get; private set; }

        public Task<UserRecord> UpsertUserFromPrincipalAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
        {
            UpsertCalls++;
            string sub = principal.FindFirstValue("sub") ?? "dev:unknown";
            string? email = principal.FindFirstValue("email");
            string name = principal.FindFirstValue("name") ?? "Player";
            return Task.FromResult(new UserRecord(Guid.NewGuid(), sub, email, name, null, false));
        }

        public Task<UserRecord?> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<UserRecord?>(null);

        public Task<UserRecord?> UpdateDisplayNameAsync(Guid userId, string displayName, CancellationToken cancellationToken = default) =>
            Task.FromResult<UserRecord?>(null);

        public Task<PlayerStatsRecord> GetPlayerStatsAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PlayerStatsRecord(0, 0, 0, 0));

        public Task<ClaimGuestResult> ClaimGuestHistoryAsync(Guid userId, string normalizedPlayerSessionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ClaimGuestResult(0, 0));
    }
}
