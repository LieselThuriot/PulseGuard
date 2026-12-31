using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PulseGuard.Agents;
using PulseGuard.Checks;
using PulseGuard.Entities;
using PulseGuard.Models;
using PulseGuard.Services;
using System.Net;
using System.Net.Sockets;
using TableStorage.Linq;

namespace PulseGuard.Tests;

[Collection(AzuriteCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PulseCheckExecutorIntegrationTests(AzuriteFixture fixture)
{
    [Fact]
    public async Task ExecuteAsync_HealthyCheck_PersistsHealthyPulse()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        using FakeHttpMessageHandler handler = FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "ok");
        using ExecutorHarness harness = CreateHarness(fixture, handler, TimeProvider.System);

        PulseConfiguration config = CreateConfig(AzuriteFixture.UniqueId("exec-ok"), timeout: 5000);

        await harness.Executor.ExecuteAsync(config, CancellationToken.None);

        Pulse pulse = Assert.Single(await context.Pulses.Where(x => x.Sqid == config.Sqid).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(PulseStates.Healthy, pulse.State);
        Assert.Equal(PulseReport.HealthyMessage, pulse.Message);
        Assert.Null(pulse.Error);
    }

    [Fact]
    public async Task ExecuteAsync_SlowHealthyCheckExceedingDegrationTimeout_PersistsDegradedPulse()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        ManualTimeProvider timeProvider = new();
        using FakeHttpMessageHandler handler = new((_, _) =>
        {
            timeProvider.Advance(TimeSpan.FromMilliseconds(15));
            return Task.FromResult(FakeHttpMessageHandler.CreateResponse(HttpStatusCode.OK, "slow-ok"));
        });
        using ExecutorHarness harness = CreateHarness(fixture, handler, timeProvider);

        PulseConfiguration config = CreateConfig(AzuriteFixture.UniqueId("exec-deg"), timeout: 5000, degrationTimeout: 10);

        await harness.Executor.ExecuteAsync(config, CancellationToken.None);

        Pulse pulse = Assert.Single(await context.Pulses.Where(x => x.Sqid == config.Sqid).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(PulseStates.Degraded, pulse.State);
        Assert.Equal("Pulse check took longer than the expected 10ms", pulse.Message);
        Assert.Equal("Pulse degraded because it took 15ms to complete", pulse.Error);
        Assert.Equal(15, pulse.LastElapsedMilliseconds);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(10, 10)]
    [InlineData(1000, 10)]
    public async Task ExecuteAsync_HealthyCheckWithinOrEqualToDegrationTimeout_PersistsHealthyPulse(int degrationTimeout, int elapsedMs)
    {
        PulseDbContext context = fixture.CreatePulseContext();
        ManualTimeProvider timeProvider = new();
        using FakeHttpMessageHandler handler = new((_, _) =>
        {
            if (elapsedMs > 0)
            {
                timeProvider.Advance(TimeSpan.FromMilliseconds(elapsedMs));
            }

            return Task.FromResult(FakeHttpMessageHandler.CreateResponse(HttpStatusCode.OK, "ok"));
        });
        using ExecutorHarness harness = CreateHarness(fixture, handler, timeProvider);

        PulseConfiguration config = CreateConfig(AzuriteFixture.UniqueId("exec-within"), timeout: 5000, degrationTimeout: degrationTimeout);

        await harness.Executor.ExecuteAsync(config, CancellationToken.None);

        Pulse pulse = Assert.Single(await context.Pulses.Where(x => x.Sqid == config.Sqid).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(PulseStates.Healthy, pulse.State);
        Assert.Equal(PulseReport.HealthyMessage, pulse.Message);
        Assert.Null(pulse.Error);
        Assert.Equal(elapsedMs, pulse.LastElapsedMilliseconds);
    }

    [Fact]
    public async Task ExecuteAsync_HealthyCheckWithNullDegrationTimeoutAndPositiveElapsed_PersistsHealthyPulse()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        ManualTimeProvider timeProvider = new();
        using FakeHttpMessageHandler handler = new((_, _) =>
        {
            timeProvider.Advance(TimeSpan.FromMilliseconds(250));
            return Task.FromResult(FakeHttpMessageHandler.CreateResponse(HttpStatusCode.OK, "ok"));
        });
        using ExecutorHarness harness = CreateHarness(fixture, handler, timeProvider);

        PulseConfiguration config = CreateConfig(AzuriteFixture.UniqueId("exec-null-deg"), timeout: 5000, degrationTimeout: null);

        await harness.Executor.ExecuteAsync(config, CancellationToken.None);

        Pulse pulse = Assert.Single(await context.Pulses.Where(x => x.Sqid == config.Sqid).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(PulseStates.Healthy, pulse.State);
        Assert.Equal(PulseReport.HealthyMessage, pulse.Message);
        Assert.Null(pulse.Error);
        Assert.Equal(250, pulse.LastElapsedMilliseconds);
    }

    [Fact]
    public async Task ExecuteAsync_NonHealthyCheckExceedingDegrationTimeout_DoesNotOverwriteWithDegraded()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        ManualTimeProvider timeProvider = new();
        using FakeHttpMessageHandler handler = new((_, _) =>
        {
            timeProvider.Advance(TimeSpan.FromMilliseconds(50));
            return Task.FromResult(FakeHttpMessageHandler.CreateResponse(HttpStatusCode.InternalServerError, "fail"));
        });
        using ExecutorHarness harness = CreateHarness(fixture, handler, timeProvider);

        PulseConfiguration config = CreateConfig(AzuriteFixture.UniqueId("exec-unhealthy-deg"), timeout: 5000, degrationTimeout: 0);

        await harness.Executor.ExecuteAsync(config, CancellationToken.None);

        Pulse pulse = Assert.Single(await context.Pulses.Where(x => x.Sqid == config.Sqid).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(PulseStates.Unhealthy, pulse.State);
        Assert.Equal(50, pulse.LastElapsedMilliseconds);
    }

    [Fact]
    public async Task ExecuteAsync_CheckTimeout_PersistsTimedOutPulseWithTimeoutElapsedMs()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        ManualTimeProvider timeProvider = new();
        TaskCompletionSource requestStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using FakeHttpMessageHandler handler = new(async (_, ct) =>
        {
            requestStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return FakeHttpMessageHandler.CreateResponse(HttpStatusCode.OK, "never");
        });
        using ExecutorHarness harness = CreateHarness(fixture, handler, timeProvider);

        PulseConfiguration config = CreateConfig(AzuriteFixture.UniqueId("exec-to"), timeout: 60, degrationTimeout: 0);

        Task executeTask = harness.Executor.ExecuteAsync(config, CancellationToken.None);
        await requestStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        timeProvider.Advance(TimeSpan.FromMilliseconds(60));
        await executeTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Pulse pulse = Assert.Single(await context.Pulses.Where(x => x.Sqid == config.Sqid).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(PulseStates.TimedOut, pulse.State);
        Assert.Equal(60, pulse.LastElapsedMilliseconds);
        Assert.Equal("Pulse check failed due timeout", pulse.Message);
        Assert.Equal("Pulse timed out after 60ms", pulse.Error);
    }

    [Fact]
    public async Task ExecuteAsync_SocketException_PersistsUnhealthyPulseWithSocketError()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        SocketException socketEx = new((int)SocketError.ConnectionRefused);
        using FakeHttpMessageHandler handler = new((_, _) => Task.FromException<HttpResponseMessage>(socketEx));
        using ExecutorHarness harness = CreateHarness(fixture, handler, TimeProvider.System);

        PulseConfiguration config = CreateConfig(AzuriteFixture.UniqueId("exec-sock"), timeout: 5000);

        await harness.Executor.ExecuteAsync(config, CancellationToken.None);

        Pulse pulse = Assert.Single(await context.Pulses.Where(x => x.Sqid == config.Sqid).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(PulseStates.Unhealthy, pulse.State);
        Assert.Equal("Pulse check failed due to socket exception", pulse.Message);
        Assert.Equal(socketEx.Message, pulse.Error);
    }

    [Fact]
    public async Task ExecuteAsync_HttpRequestExceptionWithInnerException_PersistsFormattedUnhealthyPulse()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        HttpRequestException httpEx = new("Connection failed.", new IOException("Remote host closed connection."));
        using FakeHttpMessageHandler handler = new((_, _) => Task.FromException<HttpResponseMessage>(httpEx));
        using ExecutorHarness harness = CreateHarness(fixture, handler, TimeProvider.System);

        PulseConfiguration config = CreateConfig(AzuriteFixture.UniqueId("exec-http"), timeout: 5000);

        await harness.Executor.ExecuteAsync(config, CancellationToken.None);

        Pulse pulse = Assert.Single(await context.Pulses.Where(x => x.Sqid == config.Sqid).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(PulseStates.Unhealthy, pulse.State);
        Assert.Equal("Pulse check failed due to http request exception", pulse.Message);
        Assert.Equal("Connection failed: Remote host closed connection", pulse.Error);
    }

    [Fact]
    public async Task ExecuteAsync_GenericException_PersistsUnhealthyPulseWithExceptionMessage()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        using FakeHttpMessageHandler handler = new((_, _) => Task.FromException<HttpResponseMessage>(new InvalidOperationException("Unexpected boom")));
        using ExecutorHarness harness = CreateHarness(fixture, handler, TimeProvider.System);

        PulseConfiguration config = CreateConfig(AzuriteFixture.UniqueId("exec-ex"), timeout: 5000);

        await harness.Executor.ExecuteAsync(config, CancellationToken.None);

        Pulse pulse = Assert.Single(await context.Pulses.Where(x => x.Sqid == config.Sqid).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(PulseStates.Unhealthy, pulse.State);
        Assert.Equal("Pulse check failed due to exception", pulse.Message);
        Assert.Equal("Unexpected boom", pulse.Error);
    }

    private static ExecutorHarness CreateHarness(AzuriteFixture fixture, FakeHttpMessageHandler handler, TimeProvider timeProvider)
    {
        HttpClient httpClient = new(handler);
        MemoryCache cache = new(new MemoryCacheOptions());
        EncryptionService encryptionService = new(Options.Create(new EncryptionOptions { Password = "test-secret", Iterations = 1000 }));
        OAuth2CredentialsService oauthService = new(fixture.ContextFactory, new SingleHttpClientFactory(httpClient), encryptionService, timeProvider);
        AuthService authService = new(fixture.ContextFactory, oauthService, cache, encryptionService);

        IOptions<PulseOptions> pulseOptions = Options.Create(new PulseOptions());
        WebhookService webhookService = new(new FakeQueueServiceClient(new FakeQueueClient()), pulseOptions, NullLogger<WebhookService>.Instance);
        PulseStore store = new(fixture.ContextFactory, webhookService, pulseOptions, NullLogger<PulseStore>.Instance, timeProvider);

        PulseCheckFactory checkFactory = new(httpClient, NullLogger<PulseCheck>.Instance);
        AgentCheckFactory agentFactory = new(httpClient, null!, null!, NullLogger<AgentCheck>.Instance);
        PulseCheckExecutor executor = new(store, authService, checkFactory, agentFactory, NullLogger<PulseCheckExecutor>.Instance, timeProvider);

        return new ExecutorHarness(executor, authService, oauthService, cache, httpClient);
    }

    private static PulseConfiguration CreateConfig(string sqid, int timeout, int? degrationTimeout = null) => new()
    {
        Sqid = sqid,
        Group = "ExecutorTests",
        Name = sqid,
        Type = PulseCheckType.StatusCode,
        Location = "https://pulse.test/health",
        Timeout = timeout,
        DegrationTimeout = degrationTimeout,
        Enabled = true
    };

    private sealed class ExecutorHarness(
        PulseCheckExecutor executor,
        AuthService authService,
        OAuth2CredentialsService oauthService,
        MemoryCache cache,
        HttpClient httpClient) : IDisposable
    {
        public PulseCheckExecutor Executor { get; } = executor;

        public void Dispose()
        {
            authService.Dispose();
            oauthService.Dispose();
            cache.Dispose();
            httpClient.Dispose();
        }
    }

    private sealed class SingleHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
}
