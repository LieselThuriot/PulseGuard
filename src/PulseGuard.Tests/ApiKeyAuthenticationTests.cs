using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PulseGuard.Entities;
using PulseGuard.Infrastructure;
using PulseGuard.Services;
using System.Security.Claims;
using System.Text.Encodings.Web;

namespace PulseGuard.Tests;

public sealed class ApiKeyAuthenticationTests
{
    private static string GetCacheKey(string key) => $"api-key-auth:{ApiKeyService.ComputeHash(key)}";

    [Fact]
    public static void ComputeHash_ReturnsDeterministicUppercaseSha256Hex()
    {
        string first = ApiKeyService.ComputeHash("pg_test-key");
        string second = ApiKeyService.ComputeHash("pg_test-key");
        string different = ApiKeyService.ComputeHash("pg_test-KEY");

        Assert.Equal(first, second);
        Assert.NotEqual(first, different);
        Assert.Equal(64, first.Length);
        Assert.True(first.All(c => c is (>= '0' and <= '9') or (>= 'A' and <= 'F')));
    }

    [Fact]
    public static void Generate_ReturnsUniqueUrlSafePrefixedKeys()
    {
        string first = ApiKeyService.Generate();
        string second = ApiKeyService.Generate();

        Assert.StartsWith(ApiKeyService.KeyPrefix, first, StringComparison.Ordinal);
        Assert.StartsWith(ApiKeyService.KeyPrefix, second, StringComparison.Ordinal);
        Assert.NotEqual(first, second);
        Assert.Equal(46, first.Length);
        Assert.DoesNotContain('=', first);
        Assert.DoesNotContain('+', first);
        Assert.DoesNotContain('/', first);
    }

    [Fact]
    public static void Create_PopulatesEntityAndMatchingKeyHash()
    {
        DateTimeOffset before = DateTimeOffset.UtcNow;
        (PulseApiKey apiKey, string key) = ApiKeyService.Create("CI Pipeline", 30, TimeProvider.System);
        DateTimeOffset after = DateTimeOffset.UtcNow;

        Assert.StartsWith(ApiKeyService.KeyPrefix, key, StringComparison.Ordinal);
        Assert.True(Guid.TryParseExact(apiKey.Id, "N", out _));
        Assert.Equal(ApiKeyService.ComputeHash(key), apiKey.KeyHash);
        Assert.Equal("CI Pipeline", apiKey.Label);
        Assert.Equal(30, apiKey.ValidFor);
        Assert.InRange(apiKey.Created, before.AddSeconds(-1), after.AddSeconds(1));
    }

    [Fact]
    public static async Task FindValidAsync_ReturnsCachedKey_WhenValidWithoutExpiration()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        (PulseApiKey created, string key) = ApiKeyService.Create("No Expiry", null, TimeProvider.System);
        cache.Set(GetCacheKey(key), created);
        ApiKeyService service = new(null!, cache, TimeProvider.System);

        PulseApiKey? result = await service.FindValidAsync(key, CancellationToken.None);

        Assert.Same(created, result);
    }

    [Fact]
    public static async Task FindValidAsync_ReturnsCachedKey_WhenWithinValidityWindow()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        (PulseApiKey created, string key) = ApiKeyService.Create("Active Key", 7, TimeProvider.System);
        cache.Set(GetCacheKey(key), created);
        ApiKeyService service = new(null!, cache, TimeProvider.System);

        PulseApiKey? result = await service.FindValidAsync(key, CancellationToken.None);

        Assert.Same(created, result);
    }

    [Fact]
    public static async Task FindValidAsync_EvictsAndReturnsNull_WhenCachedKeyIsExpired()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        string key = ApiKeyService.Generate();
        PulseApiKey expired = new()
        {
            Id = Guid.CreateVersion7().ToString("N"),
            KeyHash = ApiKeyService.ComputeHash(key),
            Label = "Expired Key",
            Created = DateTimeOffset.UtcNow.AddDays(-10),
            ValidFor = 5
        };
        string cacheKey = GetCacheKey(key);
        cache.Set(cacheKey, expired);
        ApiKeyService service = new(null!, cache, TimeProvider.System);

        PulseApiKey? result = await service.FindValidAsync(key, CancellationToken.None);

        Assert.Null(result);
        Assert.False(cache.TryGetValue(cacheKey, out _));
    }

    [Fact]
    public static async Task FindValidAsync_ValidBeforeExpiry_EvictsAndReturnsNullAfterAdvancingTimeProvider()
    {
        ManualTimeProvider timeProvider = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        using MemoryCache cache = new(new MemoryCacheOptions());
        (PulseApiKey created, string key) = ApiKeyService.Create("Expiring Key", validForDays: 5, timeProvider);
        string cacheKey = GetCacheKey(key);
        cache.Set(cacheKey, created);
        ApiKeyService service = new(null!, cache, timeProvider);

        Assert.Same(created, await service.FindValidAsync(key, CancellationToken.None));

        timeProvider.Advance(TimeSpan.FromDays(4) + TimeSpan.FromHours(23));
        Assert.Same(created, await service.FindValidAsync(key, CancellationToken.None));

        timeProvider.Advance(TimeSpan.FromHours(1));
        PulseApiKey? expiredResult = await service.FindValidAsync(key, CancellationToken.None);

        Assert.Null(expiredResult);
        Assert.False(cache.TryGetValue(cacheKey, out _));
    }

    [Fact]
    public static async Task FindValidAsync_EvictsAndReturnsNull_WhenValidForOverflowsDateTimeOffset()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        string key = ApiKeyService.Generate();
        PulseApiKey overflowKey = new()
        {
            Id = Guid.CreateVersion7().ToString("N"),
            KeyHash = ApiKeyService.ComputeHash(key),
            Label = "Overflow Key",
            Created = DateTimeOffset.UtcNow,
            ValidFor = int.MaxValue
        };
        string cacheKey = GetCacheKey(key);
        cache.Set(cacheKey, overflowKey);
        ApiKeyService service = new(null!, cache, TimeProvider.System);

        PulseApiKey? result = await service.FindValidAsync(key, CancellationToken.None);

        Assert.Null(result);
        Assert.False(cache.TryGetValue(cacheKey, out _));
    }

    [Fact]
    public static void RemoveFromCache_RemovesEntryByKeyHash()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        (PulseApiKey created, string key) = ApiKeyService.Create("Revoked Key", null, TimeProvider.System);
        string cacheKey = GetCacheKey(key);
        cache.Set(cacheKey, created);
        ApiKeyService service = new(null!, cache, TimeProvider.System);

        service.RemoveFromCache(created.KeyHash);

        Assert.False(cache.TryGetValue(cacheKey, out _));
    }

    [Fact]
    public static async Task Handler_DelegatesToCookieScheme_WhenHeaderIsMissing()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        StubAuthenticationService authService = new()
        {
            AuthenticateResultToReturn = AuthenticateResult.NoResult()
        };
        (ApiKeyAuthenticationHandler handler, _) = await CreateHandlerAsync(cache, authService);

        AuthenticateResult result = await handler.AuthenticateAsync();

        Assert.True(result.None);
        Assert.Equal(CookieAuthenticationDefaults.AuthenticationScheme, authService.LastAuthenticateScheme);
    }

    [Fact]
    public static async Task Handler_Fails_WhenMultipleApiKeyHeadersArePresent()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        (ApiKeyAuthenticationHandler handler, DefaultHttpContext context) = await CreateHandlerAsync(cache, new StubAuthenticationService());
        context.Request.Headers.Append("x-api-key", "key-1");
        context.Request.Headers.Append("x-api-key", "key-2");

        AuthenticateResult result = await handler.AuthenticateAsync();

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Failure);
        Assert.Equal("The 'x-api-key' header must contain a single value.", result.Failure.Message);
    }

    [Fact]
    public static async Task Handler_Fails_WhenApiKeyHeaderIsEmpty()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        (ApiKeyAuthenticationHandler handler, DefaultHttpContext context) = await CreateHandlerAsync(cache, new StubAuthenticationService());
        context.Request.Headers["x-api-key"] = "";

        AuthenticateResult result = await handler.AuthenticateAsync();

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Failure);
        Assert.Equal("The API key is empty.", result.Failure.Message);
    }

    [Fact]
    public static async Task Handler_SucceedsWithExpectedPrincipal_WhenApiKeyIsValid()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        (PulseApiKey created, string key) = ApiKeyService.Create("Valid Key", 30, TimeProvider.System);
        cache.Set(GetCacheKey(key), created);
        (ApiKeyAuthenticationHandler handler, DefaultHttpContext context) = await CreateHandlerAsync(cache, new StubAuthenticationService());
        context.Request.Headers["x-api-key"] = key;

        AuthenticateResult result = await handler.AuthenticateAsync();

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Ticket);
        Assert.Equal(AuthSetup.CookieOrApiKeyScheme, result.Ticket.AuthenticationScheme);
        Assert.NotNull(result.Principal);
        Assert.NotNull(result.Principal.Identity);
        Assert.True(result.Principal.Identity.IsAuthenticated);
        Assert.Equal(AuthSetup.CookieOrApiKeyScheme, result.Principal.Identity.AuthenticationType);
        Assert.Equal("API key", result.Principal.Identity.Name);
        Assert.Equal("API key", result.Principal.FindFirst(ClaimTypes.Name)?.Value);
    }

    [Fact]
    public static async Task Handler_Fails_WhenApiKeyIsInvalidOrExpired()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        string key = ApiKeyService.Generate();
        cache.Set<PulseApiKey?>(GetCacheKey(key), null);
        (ApiKeyAuthenticationHandler handler, DefaultHttpContext context) = await CreateHandlerAsync(cache, new StubAuthenticationService());
        context.Request.Headers["x-api-key"] = key;

        AuthenticateResult result = await handler.AuthenticateAsync();

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Failure);
        Assert.Equal("The API key is invalid or expired.", result.Failure.Message);
    }

    [Fact]
    public static async Task Handler_Challenge_Returns401WithoutDelegating_WhenApiKeyHeaderIsPresent()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        StubAuthenticationService authService = new();
        (ApiKeyAuthenticationHandler handler, DefaultHttpContext context) = await CreateHandlerAsync(cache, authService);
        context.Request.Headers["x-api-key"] = "pg_anything";

        await handler.ChallengeAsync(new AuthenticationProperties());

        Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        Assert.Null(authService.LastChallengeScheme);
    }

    [Fact]
    public static async Task Handler_Challenge_DelegatesToOpenIdConnect_WhenApiKeyHeaderIsMissing()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        StubAuthenticationService authService = new();
        (ApiKeyAuthenticationHandler handler, _) = await CreateHandlerAsync(cache, authService);

        await handler.ChallengeAsync(new AuthenticationProperties());

        Assert.Equal(OpenIdConnectDefaults.AuthenticationScheme, authService.LastChallengeScheme);
    }

    [Fact]
    public static async Task Handler_Forbid_Returns403WithoutDelegating_WhenApiKeyHeaderIsPresent()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        StubAuthenticationService authService = new();
        (ApiKeyAuthenticationHandler handler, DefaultHttpContext context) = await CreateHandlerAsync(cache, authService);
        context.Request.Headers["x-api-key"] = "pg_anything";

        await handler.ForbidAsync(new AuthenticationProperties());

        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        Assert.Null(authService.LastForbidScheme);
    }

    [Fact]
    public static async Task Handler_Forbid_DelegatesToCookieScheme_WhenApiKeyHeaderIsMissing()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        StubAuthenticationService authService = new();
        (ApiKeyAuthenticationHandler handler, _) = await CreateHandlerAsync(cache, authService);

        await handler.ForbidAsync(new AuthenticationProperties());

        Assert.Equal(CookieAuthenticationDefaults.AuthenticationScheme, authService.LastForbidScheme);
    }

    private static async Task<(ApiKeyAuthenticationHandler Handler, DefaultHttpContext Context)> CreateHandlerAsync(
        IMemoryCache cache,
        StubAuthenticationService authService)
    {
        ApiKeyService apiKeyService = new(null!, cache, TimeProvider.System);
        ApiKeyAuthenticationHandler handler = new(
            new StaticOptionsMonitor<AuthenticationSchemeOptions>(new()),
            NullLoggerFactory.Instance,
            UrlEncoder.Default,
            apiKeyService);

        DefaultHttpContext context = new()
        {
            RequestServices = new SingleServiceProvider(typeof(IAuthenticationService), authService)
        };

        AuthenticationScheme scheme = new(
            AuthSetup.CookieOrApiKeyScheme,
            AuthSetup.CookieOrApiKeyScheme,
            typeof(ApiKeyAuthenticationHandler));

        await handler.InitializeAsync(scheme, context);
        return (handler, context);
    }

    private sealed class StaticOptionsMonitor<T>(T currentValue) : IOptionsMonitor<T>
    {
        public T CurrentValue => currentValue;
        public T Get(string? name) => currentValue;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class SingleServiceProvider(Type serviceType, object instance) : IServiceProvider
    {
        public object? GetService(Type requestedType) => requestedType == serviceType ? instance : null;
    }

    private sealed class StubAuthenticationService : IAuthenticationService
    {
        public AuthenticateResult AuthenticateResultToReturn { get; set; } = AuthenticateResult.NoResult();
        public string? LastAuthenticateScheme { get; private set; }
        public string? LastChallengeScheme { get; private set; }
        public string? LastForbidScheme { get; private set; }

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
        {
            LastAuthenticateScheme = scheme;
            return Task.FromResult(AuthenticateResultToReturn);
        }

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
        {
            LastChallengeScheme = scheme;
            return Task.CompletedTask;
        }

        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
        {
            LastForbidScheme = scheme;
            return Task.CompletedTask;
        }

        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
            => Task.CompletedTask;

        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
            => Task.CompletedTask;
    }
}
