using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PulseGuard.Agents;
using PulseGuard.Checks;
using PulseGuard.Entities;
using PulseGuard.Services;
using System.Net;

namespace PulseGuard.Tests;

public sealed class PulseCheckExecutorTests
{
    [Fact]
    public static async Task ExecuteAsync_Pulse_RethrowsCancellation_WhenCallerTokenIsCancelled()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        using HttpClient client = new(new FakeHttpMessageHandler((_, ct) => Task.FromCanceled<HttpResponseMessage>(ct)));
        using AuthService authService = new(null!, null!, null!, null!);
        PulseCheckFactory checkFactory = new(client, NullLogger<PulseCheck>.Instance);
        PulseCheckExecutor executor = new(null!, authService, checkFactory, null!, NullLogger<PulseCheckExecutor>.Instance, TimeProvider.System);
        PulseConfiguration config = new()
        {
            Type = PulseCheckType.StatusCode,
            Location = "https://pulse.test/health",
            Timeout = 5000,
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => executor.ExecuteAsync(config, cts.Token));
    }

    [Fact]
    public static async Task ExecuteAsync_Pulse_ThrowsArgumentOutOfRangeException_ForInvalidCheckType()
    {
        using HttpClient client = new(FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "ok"));
        using AuthService authService = new(null!, null!, null!, null!);
        PulseCheckFactory checkFactory = new(client, NullLogger<PulseCheck>.Instance);
        PulseCheckExecutor executor = new(null!, authService, checkFactory, null!, NullLogger<PulseCheckExecutor>.Instance, TimeProvider.System);
        PulseConfiguration config = new()
        {
            Type = (PulseCheckType)999,
            Location = "https://pulse.test/health",
        };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => executor.ExecuteAsync(config, CancellationToken.None));
    }

    [Fact]
    public static async Task ExecuteAsync_Agent_ThrowsArgumentOutOfRangeException_ForUnknownAgentType()
    {
        using HttpClient client = new();
        using AuthService authService = new(null!, null!, null!, null!);
        AgentCheckFactory agentFactory = new(client, null!, null!, NullLogger<AgentCheck>.Instance);
        PulseCheckExecutor executor = new(null!, authService, null!, agentFactory, NullLogger<PulseCheckExecutor>.Instance, TimeProvider.System);

        PulseAgentConfiguration config = new() { Sqid = "sqid-1" };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => executor.ExecuteAsync("UnknownAgent", [config], CancellationToken.None));
    }

    [Fact]
    public static async Task ExecuteAsync_Agent_CompletesWithoutStoring_WhenAgentProducesNoReports()
    {
        FakeHttpMessageHandler handler = FakeHttpMessageHandler.Respond(HttpStatusCode.OK, """{"value":[]}""");
        using HttpClient client = new(handler);
        using AuthService authService = new(null!, null!, null!, null!);
        AgentCheckFactory agentFactory = new(client, null!, null!, NullLogger<AgentCheck>.Instance);
        PulseCheckExecutor executor = new(null!, authService, null!, agentFactory, NullLogger<PulseCheckExecutor>.Instance, TimeProvider.System);
        PulseAgentConfiguration config = new()
        {
            Location = "project",
            ApplicationName = "team",
            SubscriptionId = "env",
            BuildDefinitionId = 1,
        };

        await executor.ExecuteAsync("DevOpsDeployment", [config], CancellationToken.None);

        Assert.Single(handler.Requests);
    }

    [Fact]
    public static async Task ExecuteAsync_Agent_LogsAndContinues_WhenStoringReportFails()
    {
        FakeHttpMessageHandler handler = FakeHttpMessageHandler.Respond(HttpStatusCode.OK, """{"Tables":[{"Rows":[[10.5,20.0,1.0]]}]}""");
        using HttpClient client = new(handler);
        using AuthService authService = new(null!, null!, null!, null!);
        AgentCheckFactory agentFactory = new(client, null!, null!, NullLogger<AgentCheck>.Instance);
        RecordingLogger<PulseCheckExecutor> logger = new();
        PulseCheckExecutor executor = new(null!, authService, null!, agentFactory, logger, TimeProvider.System);
        PulseAgentConfiguration first = new() { Sqid = "sqid-1", Location = "https://ai.test/1" };
        PulseAgentConfiguration second = new() { Sqid = "sqid-2", Location = "https://ai.test/2" };

        await executor.ExecuteAsync("ApplicationInsights", [first, second], CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(2, logger.Entries.Count(e => e.Level == LogLevel.Error));
    }
}
