using Microsoft.EntityFrameworkCore;
using Azure;
using Azure.Data.Tables;
using Azure.Storage.Queues.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PulseGuard.Agents;
using PulseGuard.Checks;
using PulseGuard.Entities;
using PulseGuard.Models;
using PulseGuard.Services;
using PulseGuard.Services.Hosted;
using System.Net;
using TableStorage.Linq;

namespace PulseGuard.Tests;

[Collection(AzuriteCollection.Name)]
[Trait("Category", "Integration")]
public sealed class HostedWorkersIntegrationTests(AzuriteFixture fixture)
{
    private static readonly TimeSpan s_waitTimeout = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task PulseHostedService_SchedulesEnabledPulsesGroupsAgentsSkipsDisabledAndRunsPeriodicCleanup()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        string enabledGroup = AzuriteFixture.UniqueId("sched-grp");
        string enabledName = AzuriteFixture.UniqueId("sched-en");
        string disabledName = AzuriteFixture.UniqueId("sched-dis");

        string agentType = AzuriteFixture.UniqueId("agent-type");
        string sharedLocation = $"https://agent.test/{AzuriteFixture.UniqueId("loc")}";
        string agentSqidA1 = AzuriteFixture.UniqueId("ag-a1");
        string agentSqidA2 = AzuriteFixture.UniqueId("ag-a2");
        string agentSqidB = AzuriteFixture.UniqueId("ag-b");
        string agentSqidDisabled = AzuriteFixture.UniqueId("ag-dis");

        DateTimeOffset utcNow = DateTimeOffset.UtcNow;
        DateTimeOffset startTime = new(utcNow.Year, utcNow.Month, utcNow.Day, 0, 1, 0, TimeSpan.Zero);
        ManualTimeProvider timeProvider = new(startTime);

        string staleSqid = AzuriteFixture.UniqueId("clean-stale");
        string freshSqid = AzuriteFixture.UniqueId("clean-fresh");

        PulseConfiguration enabledConfig = new()
        {
            Group = enabledGroup,
            Name = enabledName,
            Sqid = AzuriteFixture.UniqueId("sq-en"),
            Type = PulseCheckType.StatusCode,
            Location = "https://enabled.test/health",
            Timeout = 5000,
            Enabled = true
        };
        PulseConfiguration disabledConfig = new()
        {
            Group = enabledGroup,
            Name = disabledName,
            Sqid = AzuriteFixture.UniqueId("sq-dis"),
            Type = PulseCheckType.StatusCode,
            Location = "https://disabled.test/health",
            Timeout = 5000,
            Enabled = false
        };
        PulseAgentConfiguration agentA1 = new()
        {
            Sqid = agentSqidA1,
            Type = agentType,
            Location = sharedLocation,
            AuthenticationId = "ApiKey|auth-a",
            Enabled = true
        };
        PulseAgentConfiguration agentA2 = new()
        {
            Sqid = agentSqidA2,
            Type = agentType,
            Location = sharedLocation,
            AuthenticationId = "ApiKey|auth-a",
            Enabled = true
        };
        PulseAgentConfiguration agentB = new()
        {
            Sqid = agentSqidB,
            Type = agentType,
            Location = sharedLocation,
            AuthenticationId = "ApiKey|auth-b",
            Enabled = true
        };
        PulseAgentConfiguration agentDisabled = new()
        {
            Sqid = agentSqidDisabled,
            Type = agentType,
            Location = sharedLocation,
            AuthenticationId = "ApiKey|auth-a",
            Enabled = false
        };

        await DeleteScheduleClaimIfExistsAsync(fixture);
        await context.UpsertAsync(enabledConfig, CancellationToken.None);
        await context.UpsertAsync(disabledConfig, CancellationToken.None);
        await context.UpsertAsync(agentA1, CancellationToken.None);
        await context.UpsertAsync(agentA2, CancellationToken.None);
        await context.UpsertAsync(agentB, CancellationToken.None);
        await context.UpsertAsync(agentDisabled, CancellationToken.None);

        string staleDay = startTime.AddDays(-1).ToString(PulseCheckResult.PartitionKeyFormat);
        string freshDay = startTime.ToString(PulseCheckResult.PartitionKeyFormat);
        await context.UpsertAsync(CreateDailyPulseCheckResult(staleSqid, staleDay), CancellationToken.None);
        await context.UpsertAsync(CreateDailyPulseCheckResult(freshSqid, freshDay), CancellationToken.None);

        FakeQueueClient queueClient = new();
        PulseOptions options = new() { Interval = 5, CleaningInterval = 3 };
        IOptions<PulseOptions> wrappedOptions = Options.Create(options);
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), wrappedOptions);
        WebhookService webhookService = new(new FakeQueueServiceClient(new FakeQueueClient()), wrappedOptions, NullLogger<WebhookService>.Instance);
        PulseStore store = new(fixture.ContextFactory, webhookService, wrappedOptions, NullLogger<PulseStore>.Instance, timeProvider);
        IntervalClaimService claimService = new(fixture.ContextFactory, NullLogger<IntervalClaimService>.Instance);

        ServiceCollection sc = new();
        sc.AddSingleton(fixture.ContextFactory);
        sc.AddSingleton(claimService);
        sc.AddSingleton(store);
        await using ServiceProvider provider = sc.BuildServiceProvider();

        using PulseHostedService service = new(
            provider,
            queue,
            new StaticOptionsMonitor<PulseOptions>(options),
            NullLogger<PulseHostedService>.Instance,
            timeProvider);

        try
        {
            await service.StartAsync(CancellationToken.None);
            await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);

            // Tick 1: 00:05:00Z (tick % 3 == 1 -> schedules, does not clean)
            timeProvider.Advance(TimeSpan.FromMinutes(4));
            await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);

            TimeSpan expectedTtl = TimeSpan.FromMinutes(5);
            List<(CheckJob Job, TimeSpan? Ttl)> sent = [.. queueClient.SentMessages.Select(m =>
                (PulseSerializerContext.Default.CheckJob.Deserialize(m.Body)!, m.TimeToLive))];

            (CheckJob enabledPulseJob, TimeSpan? pulseTtl) = Assert.Single(
                sent,
                s => s.Job.Kind == CheckJobKind.Pulse && s.Job.Targets.Any(t => t.PartitionKey == enabledGroup && t.RowKey == enabledName));
            Assert.Equal(expectedTtl, pulseTtl);
            Assert.Single(enabledPulseJob.Targets);

            Assert.DoesNotContain(
                sent,
                s => s.Job.Kind == CheckJobKind.Pulse && s.Job.Targets.Any(t => t.PartitionKey == enabledGroup && t.RowKey == disabledName));

            List<CheckJob> agentJobs = [.. sent.Where(s => s.Job.Kind == CheckJobKind.Agent && s.Job.AgentType == agentType).Select(s => s.Job)];
            Assert.Equal(2, agentJobs.Count);

            CheckJob groupedAuthA = Assert.Single(agentJobs, j => j.Targets.Count == 2);
            Assert.Contains(groupedAuthA.Targets, t => t.PartitionKey == agentSqidA1 && t.RowKey == agentType);
            Assert.Contains(groupedAuthA.Targets, t => t.PartitionKey == agentSqidA2 && t.RowKey == agentType);

            CheckJob separateAuthB = Assert.Single(agentJobs, j => j.Targets.Count == 1);
            Assert.Equal(new CheckJobTarget(agentSqidB, agentType), separateAuthB.Targets[0]);

            Assert.DoesNotContain(agentJobs.SelectMany(j => j.Targets), t => t.PartitionKey == agentSqidDisabled);
            Assert.NotNull(await context.PulseCheckResults.FindAsync([staleDay, staleSqid], CancellationToken.None));

            // Tick 2: 00:10:00Z (tick % 3 == 2 -> still does not clean)
            timeProvider.Advance(TimeSpan.FromMinutes(5));
            await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
            Assert.NotNull(await context.PulseCheckResults.FindAsync([staleDay, staleSqid], CancellationToken.None));

            // Tick 3: 00:15:00Z (tick % 3 == 0 -> runs CleanRecent, which archives results from days other than today)
            timeProvider.Advance(TimeSpan.FromMinutes(5));
            await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);

            Assert.Null(await context.PulseCheckResults.FindAsync([staleDay, staleSqid], CancellationToken.None));
            Assert.NotNull(await context.PulseCheckResults.FindAsync([freshDay, freshSqid], CancellationToken.None));

            await service.StopAsync(CancellationToken.None);
        }
        finally
        {
            await DeleteScheduleClaimIfExistsAsync(fixture);
            await context.DeleteEntityAsync(enabledConfig, CancellationToken.None);
            await context.DeleteEntityAsync(disabledConfig, CancellationToken.None);
            await context.DeleteEntityAsync(agentA1, CancellationToken.None);
            await context.DeleteEntityAsync(agentA2, CancellationToken.None);
            await context.DeleteEntityAsync(agentB, CancellationToken.None);
            await context.DeleteEntityAsync(agentDisabled, CancellationToken.None);
        }
    }

    [Fact]
    public async Task CheckWorkerHostedService_ExecutesEnabledPulseWithIdentifierOverridePersistsAndDeletesMessage()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        string sqid = AzuriteFixture.UniqueId("cw-sqid");
        string configGroup = AzuriteFixture.UniqueId("cw-cfg-grp");
        string configName = AzuriteFixture.UniqueId("cw-cfg-name");
        string overrideGroup = AzuriteFixture.UniqueId("cw-ovr-grp");
        string overrideName = AzuriteFixture.UniqueId("cw-ovr-name");
        string targetUrl = $"https://worker-check.test/{sqid}/health";

        await context.UpsertAsync(new PulseConfiguration
        {
            Group = configGroup,
            Name = configName,
            Sqid = sqid,
            Type = PulseCheckType.StatusCode,
            Location = targetUrl,
            Timeout = 5000,
            Enabled = true
        }, CancellationToken.None);

        await context.UpsertAsync(new UniqueIdentifier
        {
            Id = sqid,
            Group = overrideGroup,
            Name = overrideName
        }, CancellationToken.None);

        ManualTimeProvider timeProvider = new(new DateTimeOffset(2026, 6, 2, 12, 0, 0, TimeSpan.Zero));
        using FakeHttpMessageHandler httpHandler = FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "ok");
        using WorkerScopeHarness harness = CreateWorkerHarness(fixture, httpHandler, timeProvider);

        TaskCompletionSource deleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int receiveCalls = 0;
        CheckJob job = new(CheckJobKind.Pulse, "", [new CheckJobTarget(configGroup, configName)]);
        FakeQueueClient queueClient = new()
        {
            OnReceiveMessage = (_, _) =>
            {
                if (Interlocked.Increment(ref receiveCalls) == 1)
                {
                    return Task.FromResult(Response.FromValue<QueueMessage?>(CreateCheckJobMessage("msg-cw-1", "pop-cw-1", job), new FakeAzureResponse(200)));
                }

                return Task.FromResult(Response.FromValue<QueueMessage?>(null, new FakeAzureResponse(200)));
            },
            OnDeleteMessage = (_, _, _) =>
            {
                deleted.TrySetResult();
                return Task.FromResult<Response>(new FakeAzureResponse(204));
            }
        };

        PulseOptions options = new() { Interval = 5, QueuePollingSeconds = 60, SimultaneousPulses = 2 };
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(options));
        using CheckWorkerHostedService worker = new(queue, harness.Services, Options.Create(options), NullLogger<CheckWorkerHostedService>.Instance, timeProvider);

        await worker.StartAsync(CancellationToken.None);
        await deleted.Task.WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        await worker.StopAsync(CancellationToken.None);

        CapturedRequest captured = Assert.Single(httpHandler.Requests);
        Assert.Equal(targetUrl, captured.Url);
        Assert.Equal([("msg-cw-1", "pop-cw-1")], queueClient.DeletedMessages);

        Pulse persistedPulse = Assert.Single(await context.Pulses.Where(x => x.Sqid == sqid).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(PulseStates.Healthy, persistedPulse.State);

        string day = timeProvider.GetUtcNow().ToString(PulseCheckResult.PartitionKeyFormat);
        PulseCheckResult? blobResult = await context.PulseCheckResults.FindAsync([day, sqid], CancellationToken.None);

        Assert.NotNull(blobResult);
        Assert.Equal(overrideGroup, blobResult.Group);
        Assert.Equal(overrideName, blobResult.Name);
        Assert.Single(blobResult.Items);
    }

    [Fact]
    public async Task CheckWorkerHostedService_SkipsDisabledPulseConfig()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        string sqid = AzuriteFixture.UniqueId("cw-dis");
        string group = AzuriteFixture.UniqueId("cw-dis-grp");
        string name = AzuriteFixture.UniqueId("cw-dis-name");

        await context.UpsertAsync(new PulseConfiguration
        {
            Group = group,
            Name = name,
            Sqid = sqid,
            Type = PulseCheckType.StatusCode,
            Location = "https://disabled-worker.test/health",
            Timeout = 5000,
            Enabled = false
        }, CancellationToken.None);

        ManualTimeProvider timeProvider = new();
        using FakeHttpMessageHandler httpHandler = FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "ok");
        using WorkerScopeHarness harness = CreateWorkerHarness(fixture, httpHandler, timeProvider);

        TaskCompletionSource deleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int receiveCalls = 0;
        CheckJob job = new(CheckJobKind.Pulse, "", [new CheckJobTarget(group, name)]);
        FakeQueueClient queueClient = new()
        {
            OnReceiveMessage = (_, _) =>
            {
                if (Interlocked.Increment(ref receiveCalls) == 1)
                {
                    return Task.FromResult(Response.FromValue<QueueMessage?>(CreateCheckJobMessage("msg-cw-dis", "pop-cw-dis", job), new FakeAzureResponse(200)));
                }

                return Task.FromResult(Response.FromValue<QueueMessage?>(null, new FakeAzureResponse(200)));
            },
            OnDeleteMessage = (_, _, _) =>
            {
                deleted.TrySetResult();
                return Task.FromResult<Response>(new FakeAzureResponse(204));
            }
        };

        PulseOptions options = new() { Interval = 5, QueuePollingSeconds = 60, SimultaneousPulses = 2 };
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(options));
        using CheckWorkerHostedService worker = new(queue, harness.Services, Options.Create(options), NullLogger<CheckWorkerHostedService>.Instance, timeProvider);

        await worker.StartAsync(CancellationToken.None);
        await deleted.Task.WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        await worker.StopAsync(CancellationToken.None);

        Assert.Empty(httpHandler.Requests);
        Assert.Equal([("msg-cw-dis", "pop-cw-dis")], queueClient.DeletedMessages);
        Assert.Empty(await context.Pulses.Where(x => x.Sqid == sqid).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CheckWorkerHostedService_DeletesMessage_WhenJobExceedsIntervalTimeout()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        string sqid = AzuriteFixture.UniqueId("cw-to");
        string group = AzuriteFixture.UniqueId("cw-to-grp");
        string name = AzuriteFixture.UniqueId("cw-to-name");

        await context.UpsertAsync(new PulseConfiguration
        {
            Group = group,
            Name = name,
            Sqid = sqid,
            Type = PulseCheckType.StatusCode,
            Location = $"https://timeout-worker.test/{sqid}/health",
            Timeout = 600_000,
            Enabled = true
        }, CancellationToken.None);

        ManualTimeProvider timeProvider = new();
        TaskCompletionSource requestStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using FakeHttpMessageHandler httpHandler = new(async (_, ct) =>
        {
            requestStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return FakeHttpMessageHandler.CreateResponse(HttpStatusCode.OK, "never");
        });
        using WorkerScopeHarness harness = CreateWorkerHarness(fixture, httpHandler, timeProvider);

        TaskCompletionSource deleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int receiveCalls = 0;
        CheckJob job = new(CheckJobKind.Pulse, "", [new CheckJobTarget(group, name)]);
        FakeQueueClient queueClient = new()
        {
            OnReceiveMessage = (_, _) =>
            {
                if (Interlocked.Increment(ref receiveCalls) == 1)
                {
                    return Task.FromResult(Response.FromValue<QueueMessage?>(CreateCheckJobMessage("msg-cw-to", "pop-cw-to", job), new FakeAzureResponse(200)));
                }

                return Task.FromResult(Response.FromValue<QueueMessage?>(null, new FakeAzureResponse(200)));
            },
            OnDeleteMessage = (_, _, _) =>
            {
                deleted.TrySetResult();
                return Task.FromResult<Response>(new FakeAzureResponse(204));
            }
        };

        PulseOptions options = new() { Interval = 1, QueuePollingSeconds = 600, SimultaneousPulses = 2 };
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(options));
        RecordingLogger<CheckWorkerHostedService> logger = new();
        using CheckWorkerHostedService worker = new(queue, harness.Services, Options.Create(options), logger, timeProvider);

        await worker.StartAsync(CancellationToken.None);
        await requestStarted.Task.WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);

        // Per-job timeout is Interval (1m) - 5s = 55s
        timeProvider.Advance(TimeSpan.FromSeconds(55));
        await deleted.Task.WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal([("msg-cw-to", "pop-cw-to")], queueClient.DeletedMessages);
        Assert.Empty(queueClient.UpdatedMessages);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task WebhookHostedService_FiltersWildcardsAndExactGroupName_SignsPayloadsAndGroupsAuth()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        string testId = AzuriteFixture.UniqueId("wh-flt");
        string group = AzuriteFixture.UniqueId("Core");
        string name = AzuriteFixture.UniqueId("API");

        Webhook hookAll = new() { Id = AzuriteFixture.UniqueId("wh-all"), Secret = "s-all", Group = "*", Name = "*", Location = $"https://hooks.test/{testId}/all", Enabled = true, Type = WebhookType.All };
        Webhook hookGroup = new() { Id = AzuriteFixture.UniqueId("wh-grp"), Secret = "s-grp", Group = group, Name = "*", Location = $"https://hooks.test/{testId}/group", Enabled = true, Type = WebhookType.StateChange, AuthenticationId = "ApiKey|cred-1" };
        Webhook hookName = new() { Id = AzuriteFixture.UniqueId("wh-name"), Secret = "s-name", Group = "*", Name = name, Location = $"https://hooks.test/{testId}/name", Enabled = true, Type = WebhookType.StateChange, AuthenticationId = "ApiKey|cred-1" };
        Webhook hookExact = new() { Id = AzuriteFixture.UniqueId("wh-exact"), Secret = "s-exact", Group = group, Name = name, Location = $"https://hooks.test/{testId}/exact", Enabled = true, Type = WebhookType.ThresholdBreach };
        Webhook hookOtherGroup = new() { Id = AzuriteFixture.UniqueId("wh-og"), Secret = "s-og", Group = AzuriteFixture.UniqueId("Billing"), Name = name, Location = $"https://hooks.test/{testId}/other-group", Enabled = true, Type = WebhookType.All };
        Webhook hookOtherName = new() { Id = AzuriteFixture.UniqueId("wh-on"), Secret = "s-on", Group = group, Name = AzuriteFixture.UniqueId("Worker"), Location = $"https://hooks.test/{testId}/other-name", Enabled = true, Type = WebhookType.All };
        Webhook hookWrongCase = new() { Id = AzuriteFixture.UniqueId("wh-case"), Secret = "s-case", Group = group.ToLowerInvariant(), Name = name.ToLowerInvariant(), Location = $"https://hooks.test/{testId}/wrong-case", Enabled = true, Type = WebhookType.All };

        Webhook[] inserted = [hookAll, hookGroup, hookName, hookExact, hookOtherGroup, hookOtherName, hookWrongCase];
        foreach (Webhook hook in inserted)
        {
            await context.UpsertAsync(hook, CancellationToken.None);
        }

        WebhookEvent stateEvent = new("id-state", group, name, new WebhookEventPayload("Healthy", "Unhealthy", 1700000000, 4.5, "500"));
        ThresholdWebhookEvent thresholdEvent = new("id-thresh", group, name, 1700000060, 10);

        int batch = 0;
        FakeQueueClient queueClient = new()
        {
            OnReceiveMessages = (_, _) =>
            {
                if (Interlocked.Increment(ref batch) == 1)
                {
                    QueueMessage[] msgs =
                    [
                        QueuesModelFactory.QueueMessage("m-state", "p-state", new BinaryData(PulseSerializerContext.Default.WebhookEventBase.SerializeToUtf8Bytes(stateEvent)), 1),
                        QueuesModelFactory.QueueMessage("m-thresh", "p-thresh", new BinaryData(PulseSerializerContext.Default.WebhookEventBase.SerializeToUtf8Bytes(thresholdEvent)), 1)
                    ];
                    return Task.FromResult(Response.FromValue(msgs, new FakeAzureResponse(200)));
                }

                return Task.FromResult(Response.FromValue(Array.Empty<QueueMessage>(), new FakeAzureResponse(200)));
            }
        };

        using RecordingWebhookHttpHandler httpHandler = new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using HttpClient httpClient = new(httpHandler);
        using MemoryCache cache = new(new MemoryCacheOptions());
        cache.Set("auth:ApiKey:cred-1", new AuthHeader("X-Api-Key", "secret-token"));
        using AuthService authService = new(fixture.ContextFactory, null!, cache, null!);

        PulseOptions options = new() { QueuePollingSeconds = 1 };
        IOptions<PulseOptions> wrappedOptions = Options.Create(options);
        WebhookService webhookService = new(new FakeQueueServiceClient(queueClient), wrappedOptions, NullLogger<WebhookService>.Instance);
        RecordingLogger<WebhookHostedService> logger = new();
        ManualTimeProvider timeProvider = new();

        using WebhookHostedService service = new(
            webhookService,
            new SingleHttpClientFactory(httpClient),
            fixture.ContextFactory,
            authService,
            wrappedOptions,
            logger,
            timeProvider);

        try
        {
            await service.StartAsync(CancellationToken.None);
            await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
            timeProvider.Advance(TimeSpan.FromSeconds(1));
            await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
            await service.StopAsync(CancellationToken.None);

            List<CapturedWebhookRequest> testRequests = [.. httpHandler.Requests.Where(r => r.Url.StartsWith($"https://hooks.test/{testId}/", StringComparison.Ordinal))];

            // StateChange event hits: all, group, name (3 requests). ThresholdBreach hits: all, exact (2 requests).
            Assert.Equal(5, testRequests.Count);
            Assert.DoesNotContain(testRequests, r => r.Url.EndsWith("/other-group", StringComparison.Ordinal));
            Assert.DoesNotContain(testRequests, r => r.Url.EndsWith("/other-name", StringComparison.Ordinal));
            Assert.DoesNotContain(testRequests, r => r.Url.EndsWith("/wrong-case", StringComparison.Ordinal));

            CapturedWebhookRequest groupReq = Assert.Single(testRequests, r => r.Url.EndsWith("/group", StringComparison.Ordinal));
            Assert.Equal(HttpMethod.Post, groupReq.Method);
            Assert.Equal(["secret-token"], groupReq.RequestHeaders["X-Api-Key"]);
            Assert.Contains(groupReq.ContentHeaders.Keys, k => k.Contains("Signature", StringComparison.OrdinalIgnoreCase) || k.StartsWith("X-", StringComparison.OrdinalIgnoreCase));
            WebhookEvent parsedState = Assert.IsType<WebhookEvent>(PulseSerializerContext.Default.WebhookEventBase.Deserialize(groupReq.Body));
            Assert.Equal("id-state", parsedState.Id);
            Assert.Equal("Unhealthy", parsedState.Payload.NewState);

            CapturedWebhookRequest nameReq = Assert.Single(testRequests, r => r.Url.EndsWith("/name", StringComparison.Ordinal));
            Assert.Equal(["secret-token"], nameReq.RequestHeaders["X-Api-Key"]);

            CapturedWebhookRequest exactReq = Assert.Single(testRequests, r => r.Url.EndsWith("/exact", StringComparison.Ordinal));
            Assert.False(exactReq.RequestHeaders.ContainsKey("X-Api-Key"));
            ThresholdWebhookEvent parsedThreshold = Assert.IsType<ThresholdWebhookEvent>(PulseSerializerContext.Default.WebhookEventBase.Deserialize(exactReq.Body));
            Assert.Equal("id-thresh", parsedThreshold.Id);
            Assert.Equal(10, parsedThreshold.Threshold);

            Assert.Equal(2, testRequests.Count(r => r.Url.EndsWith("/all", StringComparison.Ordinal)));
            Assert.Equal([("m-state", "p-state"), ("m-thresh", "p-thresh")], queueClient.DeletedMessages);
            Assert.Contains(logger.Entries, e => e.Level == LogLevel.Debug && e.EventId.Name == "SentWebhook");
        }
        finally
        {
            foreach (Webhook hook in inserted)
            {
                await context.DeleteEntityAsync(hook, CancellationToken.None);
            }
        }
    }

    [Fact]
    public async Task WebhookHostedService_HandlesNonSuccessStatusNetworkErrorsAndUnknownEventTypeWithoutThrowing()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        string testId = AzuriteFixture.UniqueId("wh-err");
        string group500 = AzuriteFixture.UniqueId("grp-500");
        string groupNet = AzuriteFixture.UniqueId("grp-net");
        string name = AzuriteFixture.UniqueId("svc");

        Webhook hook500 = new() { Id = AzuriteFixture.UniqueId("wh-500"), Secret = "s1", Group = group500, Name = name, Location = $"https://hooks.test/{testId}/fail", Enabled = true, Type = WebhookType.ThresholdBreach };
        Webhook hookNet = new() { Id = AzuriteFixture.UniqueId("wh-net"), Secret = "s2", Group = groupNet, Name = name, Location = $"https://hooks.test/{testId}/net", Enabled = true, Type = WebhookType.ThresholdBreach };
        await context.UpsertAsync(hook500, CancellationToken.None);
        await context.UpsertAsync(hookNet, CancellationToken.None);

        ThresholdWebhookEvent event500 = new("id-500", group500, name, 1700000060, 5);
        ThresholdWebhookEvent eventNet = new("id-net", groupNet, name, 1700000060, 5);

        int batch = 0;
        FakeQueueClient queueClient = new()
        {
            OnReceiveMessages = (_, _) =>
            {
                if (Interlocked.Increment(ref batch) == 1)
                {
                    QueueMessage[] msgs =
                    [
                        QueuesModelFactory.QueueMessage("m-500", "p-500", new BinaryData(PulseSerializerContext.Default.WebhookEventBase.SerializeToUtf8Bytes(event500)), 1),
                        QueuesModelFactory.QueueMessage("m-net", "p-net", new BinaryData(PulseSerializerContext.Default.WebhookEventBase.SerializeToUtf8Bytes(eventNet)), 1),
                        QueuesModelFactory.QueueMessage("m-unk", "p-unk", BinaryData.FromString("""{"$type":"unknown-event"}"""), 1)
                    ];
                    return Task.FromResult(Response.FromValue(msgs, new FakeAzureResponse(200)));
                }

                return Task.FromResult(Response.FromValue(Array.Empty<QueueMessage>(), new FakeAzureResponse(200)));
            }
        };

        using RecordingWebhookHttpHandler httpHandler = new((req, _) =>
        {
            if (req.RequestUri!.AbsoluteUri.EndsWith("/net", StringComparison.Ordinal))
            {
                return Task.FromException<HttpResponseMessage>(new HttpRequestException("connection refused"));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        });
        using HttpClient httpClient = new(httpHandler);
        using MemoryCache cache = new(new MemoryCacheOptions());
        using AuthService authService = new(fixture.ContextFactory, null!, cache, null!);

        PulseOptions options = new() { QueuePollingSeconds = 1 };
        IOptions<PulseOptions> wrappedOptions = Options.Create(options);
        WebhookService webhookService = new(new FakeQueueServiceClient(queueClient), wrappedOptions, NullLogger<WebhookService>.Instance);
        RecordingLogger<WebhookHostedService> logger = new();
        ManualTimeProvider timeProvider = new();

        using WebhookHostedService service = new(
            webhookService,
            new SingleHttpClientFactory(httpClient),
            fixture.ContextFactory,
            authService,
            wrappedOptions,
            logger,
            timeProvider);

        try
        {
            await service.StartAsync(CancellationToken.None);
            await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
            timeProvider.Advance(TimeSpan.FromSeconds(1));
            await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
            await service.StopAsync(CancellationToken.None);

            Assert.Equal([("m-500", "p-500"), ("m-net", "p-net"), ("m-unk", "p-unk")], queueClient.DeletedMessages);
            Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error && e.Exception is null);
            Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error && e.Exception is HttpRequestException);
            Assert.Contains(logger.Entries, e => e.EventId.Name == "UnknownWebhookEventType");
        }
        finally
        {
            await context.DeleteEntityAsync(hook500, CancellationToken.None);
            await context.DeleteEntityAsync(hookNet, CancellationToken.None);
        }
    }

    [Fact]
    public async Task WebhookHostedService_DrainsAzuriteQueueLoadsEnabledWebhooksDeliversPayloadAndDeletesMessages()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        string sqid = AzuriteFixture.UniqueId("wh-sqid");
        string group = AzuriteFixture.UniqueId("wh-grp");
        string name = AzuriteFixture.UniqueId("wh-name");

        string stateHookUrl = $"https://hooks.test/{sqid}/state";
        string allHookUrl = $"https://hooks.test/{sqid}/all";
        string disabledHookUrl = $"https://hooks.test/{sqid}/disabled";

        Webhook stateHook = new()
        {
            Id = AzuriteFixture.UniqueId("wh-en-state"),
            Secret = "secret-state",
            Group = group,
            Name = name,
            Location = stateHookUrl,
            Enabled = true,
            Type = WebhookType.StateChange
        };
        Webhook allHook = new()
        {
            Id = AzuriteFixture.UniqueId("wh-en-all"),
            Secret = "secret-all",
            Group = group,
            Name = "*",
            Location = allHookUrl,
            Enabled = true,
            Type = WebhookType.All
        };
        Webhook disabledHook = new()
        {
            Id = AzuriteFixture.UniqueId("wh-dis"),
            Secret = "secret-dis",
            Group = group,
            Name = "*",
            Location = disabledHookUrl,
            Enabled = false,
            Type = WebhookType.All
        };

        await context.UpsertAsync(stateHook, CancellationToken.None);
        await context.UpsertAsync(allHook, CancellationToken.None);
        await context.UpsertAsync(disabledHook, CancellationToken.None);

        PulseOptions options = new() { CreateStorageIfNotExists = true, QueuePollingSeconds = 1 };
        IOptions<PulseOptions> wrappedOptions = Options.Create(options);
        WebhookService webhookService = new(fixture.CreateQueueServiceClient(), wrappedOptions, NullLogger<WebhookService>.Instance);
        await webhookService.InitializeAsync(CancellationToken.None);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        Pulse oldPulse = new()
        {
            Sqid = sqid,
            State = PulseStates.Healthy,
            CreationTimestamp = now.AddMinutes(-5),
            LastUpdatedTimestamp = now
        };
        Pulse newPulse = new()
        {
            Sqid = sqid,
            State = PulseStates.Unhealthy,
            Message = "HTTP 503",
            CreationTimestamp = now,
            LastUpdatedTimestamp = now
        };
        PulseConfiguration config = new()
        {
            Sqid = sqid,
            Group = group,
            Name = name
        };

        await webhookService.PostAsync(oldPulse, newPulse, config, CancellationToken.None);

        using FakeHttpMessageHandler httpHandler = FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "received");
        using HttpClient httpClient = new(httpHandler);
        using MemoryCache cache = new(new MemoryCacheOptions());
        EncryptionService encryptionService = new(Options.Create(new EncryptionOptions { Password = "test-secret", Iterations = 1000 }));
        using OAuth2CredentialsService oauthService = new(fixture.ContextFactory, new SingleHttpClientFactory(httpClient), encryptionService, TimeProvider.System);
        using AuthService authService = new(fixture.ContextFactory, oauthService, cache, encryptionService);
        ManualTimeProvider timeProvider = new();

        using WebhookHostedService service = new(
            webhookService,
            new SingleHttpClientFactory(httpClient),
            fixture.ContextFactory,
            authService,
            wrappedOptions,
            NullLogger<WebhookHostedService>.Instance,
            timeProvider);

        try
        {
            await service.StartAsync(CancellationToken.None);
            await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
            timeProvider.Advance(TimeSpan.FromSeconds(1));
            await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
            await service.StopAsync(CancellationToken.None);

            Assert.Contains(httpHandler.Requests, r => r.Method == HttpMethod.Post && r.Url == stateHookUrl);
            Assert.Contains(httpHandler.Requests, r => r.Method == HttpMethod.Post && r.Url == allHookUrl);
            Assert.DoesNotContain(httpHandler.Requests, r => r.Url == disabledHookUrl);

            List<WebhookEventMessage> remaining = [];
            await foreach (WebhookEventMessage msg in webhookService.ReceiveMessagesAsync(CancellationToken.None))
            {
                remaining.Add(msg);
            }

            Assert.Empty(remaining);
        }
        finally
        {
            await context.DeleteEntityAsync(stateHook, CancellationToken.None);
            await context.DeleteEntityAsync(allHook, CancellationToken.None);
            await context.DeleteEntityAsync(disabledHook, CancellationToken.None);
        }
    }

    [Fact]
    public async Task PulseEventRefreshHostedService_SkipsPollingAndClearsDeduplicationState_WhenNoListenersConnected()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        string sqid = AzuriteFixture.UniqueId("sse-nolisten");
        string group = AzuriteFixture.UniqueId("sse-grp");
        string name = AzuriteFixture.UniqueId("sse-name");
        DateTimeOffset t0 = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset pulseTimestamp = t0.AddSeconds(5);

        await context.UpsertAsync(new UniqueIdentifier
        {
            Id = sqid,
            Group = group,
            Name = name
        }, CancellationToken.None);

        await context.UpsertAsync(new PulseConfiguration
        {
            Sqid = sqid,
            Group = group,
            Name = name,
            Type = PulseCheckType.StatusCode,
            Location = "https://example.test/health",
            Enabled = true
        }, CancellationToken.None);

        await context.UpsertAsync(new Pulse
        {
            Sqid = sqid,
            ContinuationToken = Pulse.CreateContinuationToken(t0),
            State = PulseStates.Healthy,
            CreationTimestamp = t0,
            LastUpdatedTimestamp = pulseTimestamp,
            LastElapsedMilliseconds = 25
        }, CancellationToken.None);

        ManualTimeProvider timeProvider = new(t0);
        PulseEventService eventService = new(NullLogger<PulseEventService>.Instance);
        using PulseEventRefreshHostedService service = new(fixture.ContextFactory, eventService, NullLogger<PulseEventRefreshHostedService>.Instance, timeProvider);

        await service.StartAsync(CancellationToken.None);
        await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);

        // Tick 1 with listener connected populates deduplication state
        RecordingPulseListener firstListener = new();
        using (eventService.Listen(firstListener))
        {
            timeProvider.Advance(TimeSpan.FromSeconds(15));
            await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        }

        Assert.Single(firstListener.Events, e => e.Id == sqid);

        // Tick 2 with no listeners skips polling and clears deduplication state
        timeProvider.Advance(TimeSpan.FromSeconds(15));
        await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);

        // Tick 3 with a new listener re-emits the same unchanged pulse because deduplication state was cleared
        RecordingPulseListener secondListener = new();
        using (eventService.Listen(secondListener))
        {
            timeProvider.Advance(TimeSpan.FromSeconds(15));
            await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        }

        await service.StopAsync(CancellationToken.None);

        PulseEventInfo replayed = Assert.Single(secondListener.Events, e => e.Id == sqid);
        Assert.Equal(group, replayed.Group);
        Assert.Equal(name, replayed.Name);
        Assert.Equal(PulseStates.Healthy, replayed.State);
        Assert.Equal(pulseTimestamp, replayed.Creation);
        Assert.Equal(25, replayed.ElapsedMilliseconds);
    }

    [Fact]
    public async Task PulseEventRefreshHostedService_PollsResolvesIdentifierDeduplicatesUnchangedAndNotifiesOnUpdate()
    {
        PulseDbContext context = fixture.CreatePulseContext();
        string sqid = AzuriteFixture.UniqueId("sse-poll");
        string group = AzuriteFixture.UniqueId("sse-grp");
        string name = AzuriteFixture.UniqueId("sse-name");
        DateTimeOffset t0 = new(2027, 1, 2, 0, 0, 0, TimeSpan.Zero);
        DateTimeOffset firstTimestamp = t0.AddSeconds(5);
        string continuationToken = Pulse.CreateContinuationToken(t0);

        await context.UpsertAsync(new UniqueIdentifier
        {
            Id = sqid,
            Group = group,
            Name = name
        }, CancellationToken.None);

        await context.UpsertAsync(new PulseConfiguration
        {
            Sqid = sqid,
            Group = group,
            Name = name,
            Type = PulseCheckType.StatusCode,
            Location = "https://example.test/health",
            Enabled = true
        }, CancellationToken.None);

        await context.UpsertAsync(new Pulse
        {
            Sqid = sqid,
            ContinuationToken = continuationToken,
            State = PulseStates.Healthy,
            CreationTimestamp = t0,
            LastUpdatedTimestamp = firstTimestamp,
            LastElapsedMilliseconds = 42
        }, CancellationToken.None);

        ManualTimeProvider timeProvider = new(t0);
        PulseEventService eventService = new(NullLogger<PulseEventService>.Instance);
        RecordingPulseListener listener = new();
        using IDisposable subscription = eventService.Listen(listener);
        using PulseEventRefreshHostedService service = new(fixture.ContextFactory, eventService, NullLogger<PulseEventRefreshHostedService>.Instance, timeProvider);

        await service.StartAsync(CancellationToken.None);
        await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);

        // Tick 1: notifies listener with resolved UniqueIdentifier
        timeProvider.Advance(TimeSpan.FromSeconds(15));
        await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);

        PulseEventInfo firstEvent = Assert.Single(listener.Events, e => e.Id == sqid);
        Assert.Equal(group, firstEvent.Group);
        Assert.Equal(name, firstEvent.Name);
        Assert.Equal(PulseStates.Healthy, firstEvent.State);
        Assert.Equal(firstTimestamp, firstEvent.Creation);
        Assert.Equal(42, firstEvent.ElapsedMilliseconds);

        // Tick 2: unchanged pulse is not re-notified
        timeProvider.Advance(TimeSpan.FromSeconds(15));
        await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        Assert.Single(listener.Events, e => e.Id == sqid);

        // Update pulse with newer LastUpdatedTimestamp
        DateTimeOffset updatedTimestamp = t0.AddSeconds(35);
        await context.UpsertAsync(new Pulse
        {
            Sqid = sqid,
            ContinuationToken = continuationToken,
            State = PulseStates.Degraded,
            CreationTimestamp = t0,
            LastUpdatedTimestamp = updatedTimestamp,
            LastElapsedMilliseconds = 123
        }, CancellationToken.None);

        // Tick 3: updated pulse notifies listener again
        timeProvider.Advance(TimeSpan.FromSeconds(15));
        await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);

        await service.StopAsync(CancellationToken.None);

        List<PulseEventInfo> matching = [.. listener.Events.Where(e => e.Id == sqid)];
        Assert.Equal(2, matching.Count);
        Assert.Equal(PulseStates.Degraded, matching[1].State);
        Assert.Equal(updatedTimestamp, matching[1].Creation);
        Assert.Equal(123, matching[1].ElapsedMilliseconds);
    }

    private static PulseCheckResult CreateDailyPulseCheckResult(string sqid, string day) => new()
    {
        Day = day,
        Sqid = sqid,
        Group = "daily-group",
        Name = "daily-name",
        Items = [new() { State = PulseStates.Healthy, Timestamp = 1700000000, ElapsedMilliseconds = 5 }]
    };

    private static async Task DeleteScheduleClaimIfExistsAsync(AzuriteFixture fixture)
    {
        await using PulseDbContext context = await fixture.ContextFactory.CreateDbContextAsync(CancellationToken.None);
        IntervalClaim? existing = await context.IntervalClaims.FindAsync([IntervalClaim.Partition, "schedule"], CancellationToken.None);
        if (existing is not null)
        {
            await context.DeleteEntityAsync(existing, CancellationToken.None);
        }
    }

    private static QueueMessage CreateCheckJobMessage(string messageId, string popReceipt, CheckJob job)
    {
        string json = PulseSerializerContext.Default.CheckJob.Serialize(job);
        return QueuesModelFactory.QueueMessage(messageId, popReceipt, BinaryData.FromString(json), 1);
    }

    private static WorkerScopeHarness CreateWorkerHarness(AzuriteFixture fixture, FakeHttpMessageHandler handler, TimeProvider timeProvider)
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

        ServiceCollection services = new();
        services.AddSingleton(fixture.ContextFactory);
        services.AddSingleton(executor);
        ServiceProvider provider = services.BuildServiceProvider();

        return new WorkerScopeHarness(provider, authService, oauthService, cache, httpClient);
    }

    private sealed class WorkerScopeHarness(
        ServiceProvider provider,
        AuthService authService,
        OAuth2CredentialsService oauthService,
        MemoryCache cache,
        HttpClient httpClient) : IDisposable
    {
        public IServiceProvider Services => provider;

        public void Dispose()
        {
            provider.Dispose();
            authService.Dispose();
            oauthService.Dispose();
            cache.Dispose();
            httpClient.Dispose();
        }
    }

    private sealed record CapturedWebhookRequest(
        HttpMethod Method,
        string Url,
        IReadOnlyDictionary<string, string[]> RequestHeaders,
        IReadOnlyDictionary<string, string[]> ContentHeaders,
        string Body);

    private sealed class RecordingWebhookHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        private readonly Lock _lock = new();
        private readonly List<CapturedWebhookRequest> _requests = [];

        public IReadOnlyList<CapturedWebhookRequest> Requests
        {
            get
            {
                lock (_lock)
                {
                    return [.. _requests];
                }
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : string.Empty;
            Dictionary<string, string[]> contentHeaders = request.Content is not null
                ? request.Content.Headers.ToDictionary(h => h.Key, h => h.Value.ToArray(), StringComparer.OrdinalIgnoreCase)
                : [];

            CapturedWebhookRequest captured = new(
                request.Method,
                request.RequestUri!.AbsoluteUri,
                request.Headers.ToDictionary(h => h.Key, h => h.Value.ToArray(), StringComparer.OrdinalIgnoreCase),
                contentHeaders,
                body);

            lock (_lock)
            {
                _requests.Add(captured);
            }

            return await responder(request, cancellationToken);
        }
    }

    private sealed class RecordingPulseListener : IPulseListener
    {
        private readonly Lock _lock = new();
        private readonly List<PulseEventInfo> _events = [];

        public IReadOnlyList<PulseEventInfo> Events
        {
            get
            {
                lock (_lock)
                {
                    return [.. _events];
                }
            }
        }

        public void OnPulse(PulseEventInfo pulse)
        {
            lock (_lock)
            {
                _events.Add(pulse);
            }
        }
    }

    private sealed class SingleHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;

        public T Get(string? name) => value;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
