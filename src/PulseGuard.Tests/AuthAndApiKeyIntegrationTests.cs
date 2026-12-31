using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using PulseGuard.Entities;
using PulseGuard.Services;
using System.Net;
using System.Net.Mime;
using System.Text;

namespace PulseGuard.Tests;

[Collection(AzuriteCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AuthAndApiKeyIntegrationTests(AzuriteFixture fixture)
{
    [Fact]
    public async Task ApiKeyService_FindValidAsync_ReadsFromTableStoragePopulatesCacheAndRejectsUnknownOrExpired()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        using MemoryCache cache = new(new MemoryCacheOptions());
        ApiKeyService service = new(fixture.ContextFactory, cache, TimeProvider.System);

        (PulseApiKey validApiKey, string validKey) = ApiKeyService.Create(AzuriteFixture.UniqueId("valid-key"), validForDays: 7, TimeProvider.System);
        (PulseApiKey expiredApiKey, string expiredKey) = ApiKeyService.Create(AzuriteFixture.UniqueId("expired-key"), validForDays: 5, TimeProvider.System);
        expiredApiKey.Created = DateTimeOffset.UtcNow.AddDays(-10);

        await context.AddEntityAsync(validApiKey, CancellationToken.None);
        await context.AddEntityAsync(expiredApiKey, CancellationToken.None);

        // Cache miss -> loads valid key from Azurite and populates cache
        PulseApiKey? found = await service.FindValidAsync(validKey, CancellationToken.None);
        Assert.NotNull(found);
        Assert.Equal(validApiKey.Id, found.Id);
        Assert.Equal(validApiKey.Label, found.Label);

        // Delete from Table Storage; subsequent call must still succeed from cache
        await context.DeleteEntityAsync(validApiKey, CancellationToken.None);
        PulseApiKey? cached = await service.FindValidAsync(validKey, CancellationToken.None);
        Assert.NotNull(cached);
        Assert.Equal(validApiKey.Id, cached.Id);

        // Expired key -> returns null
        PulseApiKey? expiredResult = await service.FindValidAsync(expiredKey, CancellationToken.None);
        Assert.Null(expiredResult);

        // Unknown key -> returns null
        PulseApiKey? unknownResult = await service.FindValidAsync(ApiKeyService.Generate(), CancellationToken.None);
        Assert.Null(unknownResult);
    }

    [Fact]
    public async Task AuthService_GetAsync_BasicCredentials_ReadsDecryptsAndCaches()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        using MemoryCache cache = new(new MemoryCacheOptions());
        EncryptionService encryptionService = CreateEncryptionService();
        using HttpClient httpClient = new(FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "{}"));
        using OAuth2CredentialsService oauthService = new(fixture.ContextFactory, new StubHttpClientFactory(httpClient), encryptionService, TimeProvider.System);
        using AuthService authService = new(fixture.ContextFactory, oauthService, cache, encryptionService);

        string id = AzuriteFixture.UniqueId("basic");
        BasicCredentials credentials = new()
        {
            Id = id,
            Username = "svc-account",
            Password = encryptionService.Encrypt("super-secret-pass")
        };
        await context.AddEntityAsync(credentials, CancellationToken.None);

        AuthHeader? header = await authService.GetAsync(CredentialType.Basic, id, CancellationToken.None);

        string expectedValue = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("svc-account:super-secret-pass"));
        Assert.Equal(new AuthHeader("Authorization", expectedValue), header);

        // Delete from Table Storage; subsequent call must return cached header
        await context.DeleteEntityAsync(credentials, CancellationToken.None);
        AuthHeader? cached = await authService.GetAsync(CredentialType.Basic, id, CancellationToken.None);
        Assert.Equal(header, cached);
    }

    [Fact]
    public async Task AuthService_GetAsync_ApiKeyCredentials_ReadsDecryptsAndCaches()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        using MemoryCache cache = new(new MemoryCacheOptions());
        EncryptionService encryptionService = CreateEncryptionService();
        using HttpClient httpClient = new(FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "{}"));
        using OAuth2CredentialsService oauthService = new(fixture.ContextFactory, new StubHttpClientFactory(httpClient), encryptionService, TimeProvider.System);
        using AuthService authService = new(fixture.ContextFactory, oauthService, cache, encryptionService);

        string id = AzuriteFixture.UniqueId("apikey");
        ApiKeyCredentials credentials = new()
        {
            Id = id,
            Header = "X-Service-Key",
            ApiKey = encryptionService.Encrypt("decrypted-api-key-123")
        };
        await context.AddEntityAsync(credentials, CancellationToken.None);

        AuthHeader? header = await authService.GetAsync(CredentialType.ApiKey, id, CancellationToken.None);

        Assert.Equal(new AuthHeader("X-Service-Key", "decrypted-api-key-123"), header);

        // Delete from Table Storage; subsequent call must return cached header
        await context.DeleteEntityAsync(credentials, CancellationToken.None);
        AuthHeader? cached = await authService.GetAsync(CredentialType.ApiKey, id, CancellationToken.None);
        Assert.Equal(header, cached);
    }

    [Fact]
    public async Task AuthService_GetAsync_OAuth2Credentials_ReadsDecryptsFetchesTokenAndCaches()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        using MemoryCache cache = new(new MemoryCacheOptions());
        EncryptionService encryptionService = CreateEncryptionService();

        using FakeHttpMessageHandler handler = new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"access_token":"oauth-tok-456","token_type":"Bearer","expires_in":3600}""",
                Encoding.UTF8,
                MediaTypeNames.Application.Json)
        }));
        using HttpClient httpClient = new(handler);
        using OAuth2CredentialsService oauthService = new(fixture.ContextFactory, new StubHttpClientFactory(httpClient), encryptionService, TimeProvider.System);
        using AuthService authService = new(fixture.ContextFactory, oauthService, cache, encryptionService);

        string id = AzuriteFixture.UniqueId("oauth2");
        OAuth2Credentials credentials = new()
        {
            Id = id,
            TokenEndpoint = "https://idp.example.test/oauth2/token",
            ClientId = "pulse-client",
            ClientSecret = encryptionService.Encrypt("oauth-client-secret"),
            Scopes = "api.read"
        };
        await context.AddEntityAsync(credentials, CancellationToken.None);

        AuthHeader? header = await authService.GetAsync(CredentialType.OAuth2, id, CancellationToken.None);
        AuthHeader? cached = await authService.GetAsync(CredentialType.OAuth2, id, CancellationToken.None);

        Assert.Equal(new AuthHeader("Authorization", "Bearer oauth-tok-456"), header);
        Assert.Equal(header, cached);
        Assert.Single(handler.Requests);
        Assert.Equal("https://idp.example.test/oauth2/token", handler.Requests[0].Url);
    }

    private static EncryptionService CreateEncryptionService()
        => new(Options.Create(new EncryptionOptions { Password = "integration-test-password", Iterations = 1000 }));

    private sealed class StubHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
}
