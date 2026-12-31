using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PulseGuard.Checks;
using PulseGuard.Infrastructure;
using PulseGuard.Models.Admin;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;

namespace PulseGuard.Tests;

[Collection(AzuriteCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AdminRoutesIntegrationTests(AzuriteFixture fixture) : IAsyncLifetime
{
    private WebApplicationFactory<Program>? _factory;

    public ValueTask InitializeAsync()
    {
        _factory = fixture.CreateWebApplicationFactory(builder =>
        {
            builder.UseSetting("Authentication:Authority", "https://issuer.example.test");
            builder.UseSetting("Authentication:Id", "test-client-id");
            builder.UseSetting("Authentication:Secret", "test-client-secret");

            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(options =>
                        {
                            options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                            options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
                            options.DefaultScheme = TestAuthHandler.SchemeName;
                        })
                        .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            });
        });

        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task PulseConfigurationRoutes_CreateValidateAndUpdateMissing()
    {
        using HttpClient client = _factory!.CreateClient();
        string suffix = Guid.NewGuid().ToString("N");

        PulseCreationRequest validRequest = new()
        {
            Type = PulseCheckType.StatusCode,
            Group = $"Core-{suffix}",
            Name = $"Health-{suffix}",
            Location = "https://example.test/health",
            Timeout = 10,
            DegrationTimeout = 5,
            Enabled = true
        };

        using HttpResponseMessage createResponse = await client.PostAsJsonAsync("/api/1.0/admin/configurations/pulse", validRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        PulseCreationRequest invalidTimeoutRequest = new()
        {
            Type = PulseCheckType.StatusCode,
            Group = $"Core-{suffix}",
            Name = $"InvalidTimeout-{suffix}",
            Location = "https://example.test/health",
            Timeout = 10,
            DegrationTimeout = 10,
            Enabled = true
        };

        using HttpResponseMessage invalidResponse = await client.PostAsJsonAsync("/api/1.0/admin/configurations/pulse", invalidTimeoutRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, invalidResponse.StatusCode);

        PulseCreationRequest missingRequest = new()
        {
            Type = PulseCheckType.StatusCode,
            Group = $"MissingGroup-{suffix}",
            Name = $"MissingHealth-{suffix}",
            Location = "https://example.test/health",
            Timeout = 10,
            DegrationTimeout = 5,
            Enabled = true
        };

        using HttpResponseMessage missingUpdateResponse = await client.PutAsJsonAsync($"/api/1.0/admin/configurations/pulse/missing-{suffix}", missingRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, missingUpdateResponse.StatusCode);
    }

    [Fact]
    public async Task BasicCredentialRoutes_CreateDuplicateConflictAndUpdate()
    {
        using HttpClient client = _factory!.CreateClient();
        string credId = AzuriteFixture.UniqueId("cred");
        string missingCredId = AzuriteFixture.UniqueId("missing-cred");

        BasicCredentialRequest createRequest = new("svc-user", "initial-secret");
        using HttpResponseMessage createResponse = await client.PostAsJsonAsync($"/api/1.0/admin/credentials/basic/{credId}", createRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, createResponse.StatusCode);

        using HttpResponseMessage duplicateResponse = await client.PostAsJsonAsync($"/api/1.0/admin/credentials/basic/{credId}", createRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        BasicCredentialRequest updateRequest = new("svc-user-updated", "updated-secret");
        using HttpResponseMessage missingUpdateResponse = await client.PutAsJsonAsync($"/api/1.0/admin/credentials/basic/{missingCredId}", updateRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, missingUpdateResponse.StatusCode);

        using HttpResponseMessage existingUpdateResponse = await client.PutAsJsonAsync($"/api/1.0/admin/credentials/basic/{credId}", updateRequest, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, existingUpdateResponse.StatusCode);
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        internal const string SchemeName = "TestAdmin";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            Claim[] claims =
            [
                new(ClaimTypes.Name, "test-admin"),
                new(ClaimTypes.Role, AuthSetup.AdministratorPolicy),
                new(ClaimTypes.Role, AuthSetup.CredentialsPolicy),
                new(ClaimTypes.Role, AuthSetup.ApiKeyPolicy)
            ];

            ClaimsIdentity identity = new(claims, SchemeName);
            ClaimsPrincipal principal = new(identity);
            AuthenticationTicket ticket = new(principal, SchemeName);

            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
