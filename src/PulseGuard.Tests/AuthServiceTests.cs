using Microsoft.Extensions.Caching.Memory;
using PulseGuard.Entities;
using PulseGuard.Services;

namespace PulseGuard.Tests;

public sealed class AuthServiceTests
{
    [Fact]
    public static void AuthHeader_ApplyTo_AddsHeaderWithoutValidation()
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "https://example.com");
        AuthHeader header = new("X-Custom-Key", "raw token value");

        header.ApplyTo(request);

        Assert.True(request.Headers.TryGetValues("X-Custom-Key", out IEnumerable<string>? values));
        Assert.Equal(["raw token value"], values);
    }

    [Theory]
    [InlineData("apikey", CredentialType.ApiKey)]
    [InlineData("ApiKey", CredentialType.ApiKey)]
    [InlineData("apikeycredentials", CredentialType.ApiKey)]
    [InlineData("basic", CredentialType.Basic)]
    [InlineData("BasicCredentials", CredentialType.Basic)]
    [InlineData("oauth2", CredentialType.OAuth2)]
    [InlineData("OAuth2Credentials", CredentialType.OAuth2)]
    public static void ToCredentialType_ParsesKnownValuesCaseInsensitively(string input, CredentialType expected)
        => Assert.Equal(expected, input.ToCredentialType());

    [Theory]
    [InlineData("")]
    [InlineData("bearer")]
    [InlineData("unknown")]
    public static void ToCredentialType_ThrowsArgumentException_ForUnknownValues(string input)
        => Assert.Throws<ArgumentException>(() => input.ToCredentialType());

    [Fact]
    public static void ToCredentialType_ThrowsArgumentException_ForNull()
        => Assert.Throws<ArgumentException>(() => ((string)null!).ToCredentialType());

    [Fact]
    public static void IHaveCredentials_SetAndGetCredential_RoundTripsAndHandlesPipeInId()
    {
        IHaveCredentials holder = new FakeCredentialHolder();

        holder.SetCredential(CredentialType.ApiKey, "tenant|cred-1");

        Assert.Equal("ApiKey|tenant|cred-1", holder.AuthenticationId);
        (CredentialType Type, string Id)? parsed = holder.GetCredential();
        Assert.NotNull(parsed);
        Assert.Equal(CredentialType.ApiKey, parsed.Value.Type);
        Assert.Equal("tenant|cred-1", parsed.Value.Id);
    }

    [Theory]
    [InlineData(null, "cred-1")]
    [InlineData(CredentialType.Basic, null)]
    [InlineData(CredentialType.Basic, "")]
    public static void IHaveCredentials_SetCredential_ClearsAuthenticationId_WhenTypeOrIdMissing(CredentialType? type, string? id)
    {
        IHaveCredentials holder = new FakeCredentialHolder { AuthenticationId = "Basic|existing" };

        holder.SetCredential(type, id);

        Assert.Null(holder.AuthenticationId);
        Assert.Null(holder.GetCredential());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public static async Task GetAsync_WithConfiguration_ReturnsNull_WhenAuthenticationIdIsNullOrEmpty(string? authenticationId)
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        using AuthService service = new(null!, null!, cache, null!);
        FakeCredentialHolder configuration = new() { AuthenticationId = authenticationId };

        AuthHeader? header = await service.GetAsync(configuration, CancellationToken.None);

        Assert.Null(header);
    }

    [Theory]
    [InlineData(CredentialType.Basic, "basic-1", "Authorization", "Basic dXNlcjpwYXNz")]
    [InlineData(CredentialType.ApiKey, "key-1", "X-Api-Key", "secret-key")]
    [InlineData(CredentialType.OAuth2, "oauth-1", "Authorization", "Bearer token-123")]
    public static async Task GetAsync_WithConfiguration_ResolvesCachedHeader(
        CredentialType type,
        string id,
        string headerName,
        string headerValue)
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        AuthHeader expected = new(headerName, headerValue);
        cache.Set($"auth:{type}:{id}", expected);
        using AuthService service = new(null!, null!, cache, null!);
        FakeCredentialHolder configuration = new();
        ((IHaveCredentials)configuration).SetCredential(type, id);

        AuthHeader? actual = await service.GetAsync(configuration, CancellationToken.None);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public static async Task GetAsync_ReturnsNullAndCachesNull_ForUnknownCredentialType()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        using AuthService service = new(null!, null!, cache, null!);
        const CredentialType unknownType = (CredentialType)999;
        const string id = "unknown-id";

        AuthHeader? first = await service.GetAsync(unknownType, id, CancellationToken.None);
        bool isCached = cache.TryGetValue($"auth:{unknownType}:{id}", out AuthHeader? cachedValue);
        AuthHeader? second = await service.GetAsync(unknownType, id, CancellationToken.None);

        Assert.Null(first);
        Assert.True(isCached);
        Assert.Null(cachedValue);
        Assert.Null(second);
    }

    [Fact]
    public static async Task GetAsync_ReturnsCachedHeaderEvenWhenCancellationTokenIsCancelled()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        AuthHeader expected = new("X-Api-Key", "cached-value");
        cache.Set("auth:ApiKey:cached-id", expected);
        using AuthService service = new(null!, null!, cache, null!);
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        AuthHeader? actual = await service.GetAsync(CredentialType.ApiKey, "cached-id", cts.Token);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public static async Task GetAsync_ThrowsOperationCanceledException_WhenUncachedAndTokenIsCancelled()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        using AuthService service = new(null!, null!, cache, null!);
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.GetAsync(CredentialType.Basic, "missing-id", cts.Token));
    }

    [Fact]
    public static async Task GetAsync_RespectsCacheRemoval()
    {
        using MemoryCache cache = new(new MemoryCacheOptions());
        const CredentialType unknownType = (CredentialType)999;
        const string cacheKey = "auth:999:evict-id";
        AuthHeader initial = new("X-Test", "before");
        cache.Set(cacheKey, initial);
        using AuthService service = new(null!, null!, cache, null!);

        AuthHeader? beforeRemoval = await service.GetAsync(unknownType, "evict-id", CancellationToken.None);
        cache.Remove(cacheKey);
        AuthHeader? afterRemoval = await service.GetAsync(unknownType, "evict-id", CancellationToken.None);

        Assert.Equal(initial, beforeRemoval);
        Assert.Null(afterRemoval);
    }

    private sealed class FakeCredentialHolder : IHaveCredentials
    {
        public string? AuthenticationId { get; set; }
    }
}
