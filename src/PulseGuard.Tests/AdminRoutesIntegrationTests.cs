using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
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
using Testcontainers.Azurite;

namespace PulseGuard.Tests;

public sealed class AdminRoutesIntegrationTests(AdminRoutesIntegrationTests.AuthenticatedAzuriteFixture fixture)
    : IClassFixture<AdminRoutesIntegrationTests.AuthenticatedAzuriteFixture>
{
    [Fact]
    public async Task PulseConfigurationRoutes_CreateValidateAndUpdateMissing()
    {
        using HttpClient client = fixture.CreateClient();

        PulseCreationRequest validRequest = new()
        {
            Type = PulseCheckType.StatusCode,
            Group = "Core",
            Name = "Health",
            Location = "https://example.test/health",
            Timeout = 10,
            DegrationTimeout = 5,
            Enabled = true
        };

        using HttpResponseMessage createResponse = await client.PostAsJsonAsync("/api/1.0/admin/configurations/pulse", validRequest);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        PulseCreationRequest invalidTimeoutRequest = new()
        {
            Type = PulseCheckType.StatusCode,
            Group = "Core",
            Name = "InvalidTimeout",
            Location = "https://example.test/health",
            Timeout = 10,
            DegrationTimeout = 10,
            Enabled = true
        };

        using HttpResponseMessage invalidResponse = await client.PostAsJsonAsync("/api/1.0/admin/configurations/pulse", invalidTimeoutRequest);
        Assert.Equal(HttpStatusCode.BadRequest, invalidResponse.StatusCode);

        PulseCreationRequest missingRequest = new()
        {
            Type = PulseCheckType.StatusCode,
            Group = "MissingGroup",
            Name = "MissingHealth",
            Location = "https://example.test/health",
            Timeout = 10,
            DegrationTimeout = 5,
            Enabled = true
        };

        using HttpResponseMessage missingUpdateResponse = await client.PutAsJsonAsync("/api/1.0/admin/configurations/pulse/missing-sqid", missingRequest);
        Assert.Equal(HttpStatusCode.NotFound, missingUpdateResponse.StatusCode);
    }

    [Fact]
    public async Task BasicCredentialRoutes_CreateDuplicateConflictAndUpdate()
    {
        using HttpClient client = fixture.CreateClient();

        BasicCredentialRequest createRequest = new("svc-user", "initial-secret");
        using HttpResponseMessage createResponse = await client.PostAsJsonAsync("/api/1.0/admin/credentials/basic/cred-1", createRequest);
        Assert.Equal(HttpStatusCode.NoContent, createResponse.StatusCode);

        using HttpResponseMessage duplicateResponse = await client.PostAsJsonAsync("/api/1.0/admin/credentials/basic/cred-1", createRequest);
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        BasicCredentialRequest updateRequest = new("svc-user-updated", "updated-secret");
        using HttpResponseMessage missingUpdateResponse = await client.PutAsJsonAsync("/api/1.0/admin/credentials/basic/missing-cred", updateRequest);
        Assert.Equal(HttpStatusCode.NotFound, missingUpdateResponse.StatusCode);

        using HttpResponseMessage existingUpdateResponse = await client.PutAsJsonAsync("/api/1.0/admin/credentials/basic/cred-1", updateRequest);
        Assert.Equal(HttpStatusCode.NoContent, existingUpdateResponse.StatusCode);
    }

    public sealed class AuthenticatedAzuriteFixture : IAsyncLifetime
    {
        private readonly AzuriteContainer _azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:latest")
            .WithCommand("--skipApiVersionCheck")
            .Build();
        private AuthenticatedPulseGuardFactory? _factory;

        public HttpClient CreateClient()
        {
            ObjectDisposedException.ThrowIf(_factory is null, this);
            return _factory.CreateClient();
        }

        public async Task InitializeAsync()
        {
            await _azurite.StartAsync();
            _factory = new(_azurite.GetConnectionString());
        }

        public async Task DisposeAsync()
        {
            if (_factory is not null)
            {
                await _factory.DisposeAsync();
            }

            await _azurite.DisposeAsync();
        }

        private sealed class AuthenticatedPulseGuardFactory(string connectionString) : WebApplicationFactory<Program>
        {
            protected override void ConfigureWebHost(IWebHostBuilder builder)
            {
                builder.UseEnvironment("Testing");
                builder.UseSetting("ConnectionStrings:PulseStore", connectionString);
                builder.UseSetting("pulse:CreateStorageIfNotExists", "true");
                builder.UseSetting("encryption:Password", "test-secret");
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
            }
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
}
