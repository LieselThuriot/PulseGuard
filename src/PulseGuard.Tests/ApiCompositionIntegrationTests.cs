using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Net.Http.Headers;
using PulseGuard.Infrastructure;
using System.Net;
using Testcontainers.Azurite;

namespace PulseGuard.Tests;

public sealed class ApiCompositionIntegrationTests(ApiCompositionIntegrationTests.AzuriteAppFixture fixture)
    : IClassFixture<ApiCompositionIntegrationTests.AzuriteAppFixture>
{
    [Fact]
    public async Task WarmupEndpoint_ReturnsOkWithContentSecurityPolicyHeader()
    {
        using HttpClient client = fixture.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(HealthCheckSetup.WarmupPath);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TryGetValues(HeaderNames.ContentSecurityPolicy, out IEnumerable<string>? cspValues));
        Assert.Contains(cspValues, v => v.Contains("default-src 'self'", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UserEndpoint_ReturnsOkWithNoStoreCacheControl()
    {
        using HttpClient client = fixture.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/api/1.0/user");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.CacheControl);
        Assert.True(response.Headers.CacheControl.NoCache);
        Assert.True(response.Headers.CacheControl.NoStore);
        Assert.True(response.Headers.CacheControl.MustRevalidate);
    }

    [Fact]
    public async Task PulsesEndpoint_ReturnsOkWithEmptyJsonArrayOnFreshContainer()
    {
        using HttpClient client = fixture.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/api/1.0/pulses");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        Assert.Equal("[]", body);
    }

    public sealed class AzuriteAppFixture : IAsyncLifetime
    {
        private readonly AzuriteContainer _azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:latest")
            .WithCommand("--skipApiVersionCheck")
            .Build();
        private PulseGuardWebApplicationFactory? _factory;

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

        private sealed class PulseGuardWebApplicationFactory(string connectionString) : WebApplicationFactory<Program>
        {
            protected override void ConfigureWebHost(IWebHostBuilder builder)
            {
                builder.UseEnvironment("Testing");
                builder.UseSetting("ConnectionStrings:PulseStore", connectionString);
                builder.UseSetting("pulse:CreateStorageIfNotExists", "true");
                builder.UseSetting("encryption:Password", "test-secret");
            }
        }
    }
}