using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Net.Http.Headers;
using PulseGuard.Infrastructure;
using System.Net;
using System.Text.Json;

namespace PulseGuard.Tests;

[Collection(AzuriteCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ApiCompositionIntegrationTests(AzuriteFixture fixture) : IAsyncLifetime
{
    private WebApplicationFactory<Program>? _factory;

    public ValueTask InitializeAsync()
    {
        _factory = fixture.CreateWebApplicationFactory();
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
    public async Task WarmupEndpoint_ReturnsOkWithContentSecurityPolicyHeader()
    {
        using HttpClient client = _factory!.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(HealthCheckSetup.WarmupPath, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TryGetValues(HeaderNames.ContentSecurityPolicy, out IEnumerable<string>? cspValues));
        Assert.Contains(cspValues, v => v.Contains("default-src 'self'", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UserEndpoint_ReturnsOkWithNoStoreCacheControl()
    {
        using HttpClient client = _factory!.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/api/1.0/user", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.CacheControl);
        Assert.True(response.Headers.CacheControl.NoCache);
        Assert.True(response.Headers.CacheControl.NoStore);
        Assert.True(response.Headers.CacheControl.MustRevalidate);
    }

    [Fact]
    public async Task PulsesEndpoint_ReturnsOkWithJsonArray()
    {
        using HttpClient client = _factory!.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/api/1.0/pulses", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using JsonDocument doc = JsonDocument.Parse(body);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
    }
}
