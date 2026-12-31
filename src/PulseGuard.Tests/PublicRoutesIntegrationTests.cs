using Microsoft.EntityFrameworkCore;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using PulseGuard.Checks;
using PulseGuard.Entities;
using PulseGuard.Models;
using PulseGuard.Services;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mime;
using System.Text;
using System.Text.Json;

namespace PulseGuard.Tests;

[Collection(AzuriteCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PublicRoutesIntegrationTests(AzuriteFixture fixture) : IAsyncLifetime
{
    private WebApplicationFactory<Program>? _factory;
    private FakeHttpMessageHandler? _badges;

    public ValueTask InitializeAsync()
    {
        _badges = new FakeHttpMessageHandler((request, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($"<svg xmlns=\"http://www.w3.org/2000/svg\">{WebUtility.HtmlEncode(request.Url)}</svg>", Encoding.UTF8, "image/svg+xml")
        }));

        FakeHttpMessageHandler badges = _badges;
        _factory = fixture.CreateWebApplicationFactory(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient("Badges").ConfigurePrimaryHttpMessageHandler(() => badges);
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

        _badges?.Dispose();
    }

    [Fact]
    public async Task PulseOverview_ReturnsSeededRecentPulseGroupedByGroup()
    {
        using HttpClient client = _factory!.CreateClient();
        PulseDbContext context = fixture.CreatePulseContext();
        string sqid = AzuriteFixture.UniqueId("overview");
        string group = AzuriteFixture.UniqueId("overview-group");
        string name = AzuriteFixture.UniqueId("overview-name");

        await SeedIdentifierAsync(context, sqid, group, name);
        await SeedPulseAsync(context, sqid, PulseStates.Healthy, DateTimeOffset.UtcNow);

        List<PulseOverviewGroup> recent = await client.GetFromJsonAsync<List<PulseOverviewGroup>>("/api/1.0/pulses", cancellationToken: TestContext.Current.CancellationToken) ?? [];
        PulseOverviewGroup recentGroup = Assert.Single(recent, g => g.Group == group);
        PulseOverviewGroupItem recentItem = Assert.Single(recentGroup.Items);
        Assert.Equal(sqid, recentItem.Id);
        Assert.Equal(name, recentItem.Name);
        Assert.Equal(PulseStates.Healthy, Assert.Single(recentItem.Items).State);

        using HttpResponseMessage extended = await client.GetAsync("/api/1.0/pulses?minutes=1440", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, extended.StatusCode);
        List<PulseOverviewGroup> wider = await extended.Content.ReadFromJsonAsync<List<PulseOverviewGroup>>(cancellationToken: TestContext.Current.CancellationToken) ?? [];
        Assert.Contains(wider, g => g.Group == group);
    }

    [Fact]
    public async Task PulseOverview_DefaultWindow_ExcludesPulseOlderThanRecentMinutes()
    {
        using HttpClient client = _factory!.CreateClient();
        PulseDbContext context = fixture.CreatePulseContext();
        string sqid = AzuriteFixture.UniqueId("overview-old");
        string group = AzuriteFixture.UniqueId("overview-old-group");

        await SeedIdentifierAsync(context, sqid, group, AzuriteFixture.UniqueId("overview-old-name"));
        await SeedPulseAsync(context, sqid, PulseStates.Unhealthy, DateTimeOffset.UtcNow.AddMinutes(-PulseDbContext.RecentMinutes - 1));

        List<PulseOverviewGroup> overview = await client.GetFromJsonAsync<List<PulseOverviewGroup>>("/api/1.0/pulses", cancellationToken: TestContext.Current.CancellationToken) ?? [];
        Assert.DoesNotContain(overview, x => x.Group == group);
    }

    [Fact]
    public async Task PulseList_ReturnsReferencesForIdentifiers()
    {
        using HttpClient client = _factory!.CreateClient();
        PulseDbContext context = fixture.CreatePulseContext();
        string sqid = AzuriteFixture.UniqueId("list");
        string group = AzuriteFixture.UniqueId("list-group");
        string name = AzuriteFixture.UniqueId("list-name");

        await SeedIdentifierAsync(context, sqid, group, name);

        List<PulseReference> references = await client.GetFromJsonAsync<List<PulseReference>>("/api/1.0/pulses/list", cancellationToken: TestContext.Current.CancellationToken) ?? [];
        PulseReference reference = Assert.Single(references, r => r.Id == sqid);
        Assert.Equal(group, reference.Group);
        Assert.Equal(name, reference.Name);
    }

    [Fact]
    public async Task PulseApplication_ReturnsDetailsForKnownSqid_AndNotFoundForUnknown()
    {
        using HttpClient client = _factory!.CreateClient();
        PulseDbContext context = fixture.CreatePulseContext();
        string sqid = AzuriteFixture.UniqueId("app");
        string name = AzuriteFixture.UniqueId("app-name");

        await SeedIdentifierAsync(context, sqid, AzuriteFixture.UniqueId("app-group"), name);
        await SeedPulseAsync(context, sqid, PulseStates.Unhealthy, DateTimeOffset.UtcNow);

        PulseDetailGroupItem? detail = await client.GetFromJsonAsync<PulseDetailGroupItem>($"/api/1.0/pulses/application/{sqid}", cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(detail);
        Assert.Equal(sqid, detail.Id);
        Assert.Equal(name, detail.Name);
        PulseDetailItem item = Assert.Single(detail.Items);
        Assert.Equal(PulseStates.Unhealthy, item.State);
        Assert.Null(detail.ContinuationToken);

        using HttpResponseMessage unknown = await client.GetAsync($"/api/1.0/pulses/application/{AzuriteFixture.UniqueId("unknown")}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        using HttpResponseMessage deployments = await client.GetAsync($"/api/1.0/pulses/application/{sqid}/deployments", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, deployments.StatusCode);
    }

    [Fact]
    public async Task PulseApplication_ReturnsSeededDeployments_AndPaginatesWithContinuationToken()
    {
        using HttpClient client = _factory!.CreateClient();
        PulseDbContext context = fixture.CreatePulseContext();
        PulseStore store = CreateStore(fixture);
        string sqid = AzuriteFixture.UniqueId("app-page");
        string name = AzuriteFixture.UniqueId("app-page-name");

        await SeedIdentifierAsync(context, sqid, AzuriteFixture.UniqueId("app-page-group"), name);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        await SeedPulseAsync(context, sqid, PulseStates.Healthy, now.AddSeconds(-4));
        await SeedPulseAsync(context, sqid, PulseStates.Degraded, now.AddSeconds(-2));
        await SeedPulseAsync(context, sqid, PulseStates.Unhealthy, now);

        PulseDetailGroupItem? page1 = await client.GetFromJsonAsync<PulseDetailGroupItem>($"/api/1.0/pulses/application/{sqid}?pageSize=2", cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(page1);
        Assert.Equal(sqid, page1.Id);
        Assert.Equal(name, page1.Name);
        List<PulseDetailItem> page1Items = [.. page1.Items];
        Assert.Equal(2, page1Items.Count);
        Assert.False(string.IsNullOrEmpty(page1.ContinuationToken));

        PulseDetailGroupItem? page2 = await client.GetFromJsonAsync<PulseDetailGroupItem>($"/api/1.0/pulses/application/{sqid}?pageSize=2&continuationToken={Uri.EscapeDataString(page1.ContinuationToken)}", cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(page2);
        Assert.Equal(sqid, page2.Id);
        PulseDetailItem remainingItem = Assert.Single(page2.Items);
        Assert.Null(page2.ContinuationToken);
        Assert.Equal(PulseStates.Healthy, remainingItem.State);
        Assert.DoesNotContain(page1Items, i => i.From == remainingItem.From);

        PulseAgentConfiguration agentConfig = new()
        {
            Sqid = sqid,
            Type = "DevOpsDeployment",
            Location = "project",
            Enabled = true
        };
        DateTimeOffset deployStart = new(2026, 12, 23, 15, 30, 0, TimeSpan.Zero);
        DateTimeOffset deployEnd = deployStart.AddMinutes(3);
        await store.StoreAsync(
            new DeploymentAgentReport(
                agentConfig,
                Author: "release-bot",
                Status: "succeeded",
                Start: deployStart,
                End: deployEnd,
                Type: "release",
                CommitId: "deadbeef123",
                BuildNumber: "2026.12.23.9"),
            CancellationToken.None);

        using HttpResponseMessage deployResponse = await client.GetAsync($"/api/1.0/pulses/application/{sqid}/deployments", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, deployResponse.StatusCode);
        PulseDeployments? deployPayload = await deployResponse.Content.ReadFromJsonAsync<PulseDeployments>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(deployPayload);
        Assert.Equal(sqid, deployPayload.Id);
        PulseDeployment deployment = Assert.Single(deployPayload.Items);
        Assert.Equal("release-bot", deployment.Author);
        Assert.Equal("succeeded", deployment.Status);
        Assert.Equal("release", deployment.Type);
        Assert.Equal("deadbeef123", deployment.CommitId);
        Assert.Equal("2026.12.23.9", deployment.BuildNumber);
        Assert.Equal(deployStart, deployment.From);
        Assert.Equal(deployEnd, deployment.To);
    }

    [Fact]
    public async Task ProtoRoutes_ReturnProtobufForStoredResults_AndNotFoundForUnknown()
    {
        using HttpClient client = _factory!.CreateClient();
        PulseDbContext context = fixture.CreatePulseContext();
        PulseStore store = CreateStore(fixture);
        string sqid = AzuriteFixture.UniqueId("proto");
        PulseConfiguration config = new()
        {
            Sqid = sqid,
            Group = "Proto",
            Name = sqid,
            Type = PulseCheckType.StatusCode,
            Location = "https://example.test/health",
            Timeout = 5000,
            Enabled = true
        };

        await SeedIdentifierAsync(context, sqid, "Proto", sqid);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await store.StoreAsync(PulseReport.Success(config), now, 42, CancellationToken.None);

        await store.StoreAsync(CreateAgentReport(sqid), now, CancellationToken.None);

        await AssertProtobufAsync(client, $"/api/1.0/pulses/details/{sqid}");
        await AssertProtobufAsync(client, $"/api/1.0/pulses/heatmap/{sqid}");
        await AssertProtobufAsync(client, $"/api/1.0/metrics/{sqid}");

        string unknown = AzuriteFixture.UniqueId("proto-unknown");
        using HttpResponseMessage details = await client.GetAsync($"/api/1.0/pulses/details/{unknown}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, details.StatusCode);
        using HttpResponseMessage heatmap = await client.GetAsync($"/api/1.0/pulses/heatmap/{unknown}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, heatmap.StatusCode);
        using HttpResponseMessage metrics = await client.GetAsync($"/api/1.0/metrics/{unknown}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, metrics.StatusCode);
    }

    [Theory]
    [InlineData(PulseStates.Healthy, "04AA6D")]
    [InlineData(PulseStates.Degraded, "FF9800")]
    [InlineData(PulseStates.Unhealthy, "E91E63")]
    [InlineData(PulseStates.TimedOut, "FF0057")]
    public async Task BadgeRoute_ReflectsRecentPulseState(PulseStates state, string color)
    {
        using HttpClient client = _factory!.CreateClient();
        PulseDbContext context = fixture.CreatePulseContext();
        string sqid = AzuriteFixture.UniqueId("badge");

        await SeedIdentifierAsync(context, sqid, "Badge", AzuriteFixture.UniqueId("badge-name"));
        await SeedPulseAsync(context, sqid, state, DateTimeOffset.UtcNow);

        using HttpResponseMessage response = await client.GetAsync($"/1.0/badges/{sqid}", TestContext.Current.CancellationToken);

        AssertSvg(response);
        CapturedRequest captured = _badges!.Requests[^1];
        Assert.EndsWith($"-{state.Stringify()}-{color}?style=flat-square", captured.Url, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BadgeRoute_UnknownIdentifier_ReturnsUnknownSvgBadge()
    {
        using HttpClient client = _factory!.CreateClient();
        string sqid = AzuriteFixture.UniqueId("badge-missing");

        using HttpResponseMessage response = await client.GetAsync($"/1.0/badges/{sqid}", TestContext.Current.CancellationToken);

        AssertSvg(response);
        CapturedRequest captured = _badges!.Requests[^1];
        Assert.EndsWith("Pulse-Unknown-2196F3", captured.Url, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BadgeRoute_KnownIdentifierWithoutRecentPulse_ReturnsUnknownState()
    {
        using HttpClient client = _factory!.CreateClient();
        PulseDbContext context = fixture.CreatePulseContext();
        string sqid = AzuriteFixture.UniqueId("badge-quiet");

        await SeedIdentifierAsync(context, sqid, "Quiet", AzuriteFixture.UniqueId("quiet-name"));

        using HttpResponseMessage response = await client.GetAsync($"/1.0/badges/{sqid}", TestContext.Current.CancellationToken);

        AssertSvg(response);
        CapturedRequest captured = _badges!.Requests[^1];
        Assert.EndsWith($"-{PulseStates.Unknown.Stringify()}-2196F3?style=flat-square", captured.Url, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HealthRoutes_VersionAndHealthReturnExpectedPayloads()
    {
        using HttpClient client = _factory!.CreateClient();

        AppVersion? version = await client.GetFromJsonAsync<AppVersion>("/version", cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(string.IsNullOrWhiteSpace(version?.Version));

        using HttpResponseMessage health = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        string state = await health.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(state is "Healthy" or "Degraded", $"Unexpected health state '{state}'.");
    }

    [Fact]
    public async Task HealthQueryRoutes_ReportRecentStateAndValidateInput()
    {
        using HttpClient client = _factory!.CreateClient();
        PulseDbContext context = fixture.CreatePulseContext();
        string healthy = AzuriteFixture.UniqueId("hq-healthy");
        string unhealthy = AzuriteFixture.UniqueId("hq-unhealthy");
        string unknown = AzuriteFixture.UniqueId("hq-unknown");
        string group = AzuriteFixture.UniqueId("hq-group");
        string healthyName = AzuriteFixture.UniqueId("hq-name");

        await SeedIdentifierAsync(context, healthy, group, healthyName);
        await SeedIdentifierAsync(context, unhealthy, group, AzuriteFixture.UniqueId("hq-name"));
        await SeedPulseAsync(context, healthy, PulseStates.Healthy, DateTimeOffset.UtcNow);
        await SeedPulseAsync(context, unhealthy, PulseStates.Unhealthy, DateTimeOffset.UtcNow);

        using HttpResponseMessage single = await client.GetAsync($"/health/query?id={healthy}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, single.StatusCode);
        Assert.Equal("Healthy", await single.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        using HttpResponseMessage mixed = await client.GetAsync($"/health/query?id={healthy}&id={unhealthy}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, mixed.StatusCode);
        Assert.Equal("Unhealthy", await mixed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        using HttpResponseMessage missing = await client.GetAsync($"/health/query?id={unknown}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("Unknown", await missing.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        using HttpResponseMessage noIds = await client.GetAsync("/health/query", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, noIds.StatusCode);

        using HttpResponseMessage detailNoIds = await client.GetAsync("/health/query/details", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, detailNoIds.StatusCode);

        HealthQueryDetail? detail = await client.GetFromJsonAsync<HealthQueryDetail>($"/health/query/details?id={healthy}", cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(detail);
        Assert.Equal(group, detail.Group);
        Assert.Equal(healthyName, detail.Name);
        Assert.Equal(PulseStates.Healthy, detail.State);
        Assert.Equal(12, detail.LastElapsedMilliseconds);

        using HttpResponseMessage multiDetailResponse = await client.GetAsync($"/health/query/details?id={healthy}&id={unknown}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, multiDetailResponse.StatusCode);
        Dictionary<string, HealthQueryDetail>? multiDetails = await multiDetailResponse.Content.ReadFromJsonAsync<Dictionary<string, HealthQueryDetail>>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(multiDetails);
        Assert.Equal(2, multiDetails.Count);
        Assert.Equal(group, multiDetails[healthy].Group);
        Assert.Equal(healthyName, multiDetails[healthy].Name);
        Assert.Equal(PulseStates.Healthy, multiDetails[healthy].State);
        Assert.Equal(12, multiDetails[healthy].LastElapsedMilliseconds);
        Assert.Equal(HealthQueryDetail.Missing, multiDetails[unknown]);

        string applicationKey = $"{group} > {healthyName}";
        using HttpResponseMessage applications = await client.GetAsync("/health/applications", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, applications.StatusCode);
        using JsonDocument applicationsDocument = JsonDocument.Parse(await applications.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.True(applicationsDocument.RootElement.TryGetProperty(applicationKey, out _));
    }

    [Fact]
    public async Task EventStream_ReplaysRecentPulse_ThenReceivesLiveNotification_AndReleasesListenerOnCancellation()
    {
        using HttpClient client = _factory!.CreateClient();
        PulseDbContext context = fixture.CreatePulseContext();
        IPulseEventService events = _factory.Services.GetRequiredService<IPulseEventService>();
        string sqid = AzuriteFixture.UniqueId("events");
        string group = AzuriteFixture.UniqueId("events-group");

        await SeedIdentifierAsync(context, sqid, group, "Stream");
        await SeedPulseAsync(context, sqid, PulseStates.Healthy, DateTimeOffset.UtcNow);

        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        using CancellationTokenSource stop = new();
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, stop.Token);

        using HttpRequestMessage request = new(HttpMethod.Get, $"/api/1.0/pulses/events/application/{sqid}");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        await using Stream stream = await response.Content.ReadAsStreamAsync(linked.Token);
        using StreamReader reader = new(stream);

        string? replay = await ReadDataLineAsync(reader, sqid, linked.Token);
        Assert.NotNull(replay);
        Assert.Contains("Healthy", replay, StringComparison.Ordinal);

        await WaitUntilAsync(() => events.HasListeners, timeout.Token);
        events.Notify(sqid, group, "Stream", PulseStates.Degraded, DateTimeOffset.UtcNow, 77);

        string? live = await ReadDataLineAsync(reader, sqid, linked.Token);
        Assert.NotNull(live);
        using JsonDocument document = JsonDocument.Parse(live);
        Assert.Equal(sqid, document.RootElement.GetProperty("id").GetString());
        Assert.Equal(group, document.RootElement.GetProperty("group").GetString());
        Assert.Contains("Degraded", live, StringComparison.Ordinal);

        await stop.CancelAsync();
        reader.Dispose();
        await stream.DisposeAsync();
        response.Dispose();
        await WaitUntilAsync(() => !events.HasListeners, timeout.Token);
    }

    private static Task SeedIdentifierAsync(PulseDbContext context, string sqid, string group, string name)
        => context.AddEntityAsync(new UniqueIdentifier { Id = sqid, Group = group, Name = name }, CancellationToken.None);

    private static Task SeedPulseAsync(PulseDbContext context, string sqid, PulseStates state, DateTimeOffset timestamp)
    {
        Pulse pulse = new()
        {
            Sqid = sqid,
            ContinuationToken = Pulse.CreateContinuationToken(timestamp),
            State = state,
            Message = $"{state} seeded",
            CreationTimestamp = timestamp,
            LastUpdatedTimestamp = timestamp,
            LastElapsedMilliseconds = 12
        };

        return context.UpsertAsync(pulse, CancellationToken.None);
    }

    private static PulseStore CreateStore(AzuriteFixture fixture)
    {
        IOptions<PulseOptions> options = Options.Create(new PulseOptions());
        WebhookService webhookService = new(new FakeQueueServiceClient(new FakeQueueClient()), options, NullLogger<WebhookService>.Instance);
        return new PulseStore(fixture.ContextFactory, webhookService, options, NullLogger<PulseStore>.Instance, TimeProvider.System);
    }

    private static PulseAgentReport CreateAgentReport(string sqid)
    {
        PulseAgentConfiguration config = new()
        {
            Sqid = sqid,
            Type = "ApplicationInsights",
            Location = "https://ai.example.test/metrics",
            Enabled = true
        };

        return new PulseAgentReport(config, 24.5, 512.0, 12.25);
    }

    private static async Task AssertProtobufAsync(HttpClient client, string path)
    {
        using HttpResponseMessage response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/protobuf", response.Content.Headers.ContentType?.MediaType);
        Assert.NotEmpty(await response.Content.ReadAsByteArrayAsync());
    }

    private static void AssertSvg(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/svg+xml", response.Content.Headers.ContentType?.MediaType);
    }

    private static async Task<string?> ReadDataLineAsync(StreamReader reader, string sqid, CancellationToken token)
    {
        while (await reader.ReadLineAsync(token) is { } line)
        {
            if (line.StartsWith("data:", StringComparison.Ordinal) && line.Contains(sqid, StringComparison.Ordinal))
            {
                return line["data:".Length..].Trim();
            }
        }

        return null;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken token)
    {
        while (!condition())
        {
            await Task.Delay(25, token);
        }
    }
}

[Collection(AzuriteCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ApiKeyEndToEndIntegrationTests(AzuriteFixture fixture) : IAsyncLifetime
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
                services.PostConfigure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, options =>
                {
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(new OpenIdConnectConfiguration
                    {
                        Issuer = "https://issuer.example.test",
                        AuthorizationEndpoint = "https://issuer.example.test/authorize",
                        TokenEndpoint = "https://issuer.example.test/token",
                        JwksUri = "https://issuer.example.test/jwks"
                    });
                });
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
    public async Task ProtectedRoute_WithoutApiKey_IsChallengedToIdentityProvider()
    {
        using HttpClient client = _factory!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using HttpResponseMessage userResponse = await SendAsync(client, "/api/1.0/user", apiKey: null);
        await AssertIdentityProviderChallengeAsync(userResponse);

        using HttpResponseMessage adminResponse = await SendAsync(client, "/api/1.0/admin/api-keys", apiKey: null);
        await AssertIdentityProviderChallengeAsync(adminResponse);
    }

    [Fact]
    public async Task ProtectedRoute_WithUnknownApiKey_Returns401()
    {
        using HttpClient client = _factory!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using HttpResponseMessage response = await SendAsync(client, "/api/1.0/user", ApiKeyService.Generate());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedRoute_WithExpiredApiKey_Returns401()
    {
        using HttpClient client = _factory!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        PulseDbContext context = fixture.CreatePulseContext();

        (PulseApiKey apiKey, string key) = ApiKeyService.Create(AzuriteFixture.UniqueId("e2e-expired"), validForDays: 1, TimeProvider.System);
        apiKey.Created = DateTimeOffset.UtcNow.AddDays(-2);
        await context.AddEntityAsync(apiKey, CancellationToken.None);

        using HttpResponseMessage response = await SendAsync(client, "/api/1.0/user", key);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedRoute_WithValidApiKey_Returns200AndApiKeyPrincipal()
    {
        using HttpClient client = _factory!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        string key = await SeedApiKeyAsync(AzuriteFixture.UniqueId("e2e-valid"), validForDays: 30);

        using HttpResponseMessage response = await SendAsync(client, "/api/1.0/user", key);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("API key", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AdminRoute_WithValidApiKey_IsForbiddenBecauseKeysCarryNoAdminRoles()
    {
        using HttpClient client = _factory!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        string key = await SeedApiKeyAsync(AzuriteFixture.UniqueId("e2e-admin"), validForDays: null);

        using HttpResponseMessage response = await SendAsync(client, "/api/1.0/admin/api-keys", key);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task<string> SeedApiKeyAsync(string label, int? validForDays)
    {
        PulseDbContext context = fixture.CreatePulseContext();
        (PulseApiKey apiKey, string key) = ApiKeyService.Create(label, validForDays, TimeProvider.System);
        await context.AddEntityAsync(apiKey, CancellationToken.None);
        return key;
    }

    private static async Task AssertIdentityProviderChallengeAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(MediaTypeNames.Text.Html, response.Content.Headers.ContentType?.MediaType);
        string body = await response.Content.ReadAsStringAsync();
        Assert.Contains("action=\"https://issuer.example.test/authorize\"", body, StringComparison.Ordinal);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, string? apiKey)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, path);

        if (apiKey is not null)
        {
            request.Headers.Add("x-api-key", apiKey);
        }

        return await client.SendAsync(request);
    }
}
