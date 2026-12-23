using Azure.Data.Tables;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PulseGuard.Checks;
using PulseGuard.Entities;
using PulseGuard.Models;
using PulseGuard.Services;
using TableStorage.Linq;

namespace PulseGuard.Tests;

[Collection(AzuriteCollection.Name)]
[Trait("Category", "Integration")]
public sealed class PulseStoreIntegrationTests(AzuriteFixture fixture)
{
    [Fact]
    public async Task StoreAsync_FirstHealthyCheck_PersistsPulseCheckResultRecentAndHeatmap()
    {
        PulseContext context = fixture.CreatePulseContext();
        FakeQueueClient queueClient = new();
        PulseStore store = CreateStore(context, queueClient);

        string sqid = AzuriteFixture.UniqueId("ps");
        PulseConfiguration config = CreateConfig(sqid, "GroupA", "OrdersApi");
        DateTimeOffset creation = DateTimeOffset.UtcNow;
        string day = creation.ToString(PulseCheckResult.PartitionKeyFormat);

        await store.StoreAsync(PulseReport.Success(config), creation, 42, CancellationToken.None);

        List<Pulse> pulses = await context.Pulses.Where(x => x.Sqid == sqid).ToListAsync();
        Pulse storedPulse = Assert.Single(pulses);
        Assert.Equal(PulseStates.Healthy, storedPulse.State);
        Assert.Equal(PulseReport.HealthyMessage, storedPulse.Message);
        Assert.Null(storedPulse.Error);
        Assert.Equal(42, storedPulse.LastElapsedMilliseconds);

        List<Pulse> recentPulses = await context.RecentPulses.Where(x => x.Sqid == sqid).ToListAsync();
        Pulse recentPulse = Assert.Single(recentPulses);
        Assert.Equal(storedPulse.ContinuationToken, recentPulse.ContinuationToken);
        Assert.Equal(PulseStates.Healthy, recentPulse.State);

        PulseCheckResult? checkResult = await context.PulseCheckResults.FindAsync(day, sqid, CancellationToken.None);
        Assert.NotNull(checkResult);
        Assert.Equal(config.Group, checkResult.Group);
        Assert.Equal(config.Name, checkResult.Name);
        PulseCheckResultDetail detail = Assert.Single(checkResult.Items);
        Assert.Equal(PulseStates.Healthy, detail.State);
        Assert.Equal(creation.ToUnixTimeSeconds(), detail.Timestamp);
        Assert.Equal(42, detail.ElapsedMilliseconds);

        Heatmap? heatmap = await context.Heatmaps.FindAsync(sqid, day, CancellationToken.None);
        Assert.NotNull(heatmap);
        Assert.Equal(1, heatmap.Healthy);
        Assert.Equal(0, heatmap.Unhealthy);
        Assert.Equal(0, heatmap.Degraded);
        Assert.Equal(0, heatmap.TimedOut);

        FailCounter? failCounter = await context.State.FindFailCounterAsync(sqid, CancellationToken.None);
        Assert.NotNull(failCounter);
        Assert.Equal(0, failCounter.Value);

        Assert.Empty(queueClient.SentMessages);
    }

    [Fact]
    public async Task StoreAsync_StateTransitions_UpdatesPulseFailCounterHeatmapAndPostsWebhooks()
    {
        PulseContext context = fixture.CreatePulseContext();
        FakeQueueClient queueClient = new();
        PulseOptions options = new() { Interval = 1, AlertThreshold = 2 };
        PulseStore store = CreateStore(context, queueClient, options);

        string sqid = AzuriteFixture.UniqueId("pt");
        PulseConfiguration config = CreateConfig(sqid, "Core", "PaymentsApi");

        // 1. Initial Healthy
        DateTimeOffset t1 = DateTimeOffset.UtcNow;
        await store.StoreAsync(PulseReport.Success(config), t1, 30, CancellationToken.None);

        // Ensure next ContinuationToken (1-second resolution) is distinct
        await WaitForNextSecondAsync(t1);

        // 2. Healthy -> Unhealthy (triggers state-change webhook, FailCounter = 1)
        DateTimeOffset t2 = DateTimeOffset.UtcNow;
        PulseReport unhealthy = PulseReport.Fail(config, "HTTP 500", "Internal Server Error");
        await store.StoreAsync(unhealthy, t2, 120, CancellationToken.None);

        FailCounter? counterAfterFirstFail = await context.State.FindFailCounterAsync(sqid, CancellationToken.None);
        Assert.NotNull(counterAfterFirstFail);
        Assert.Equal(1, counterAfterFirstFail.Value);

        // 3. Same Unhealthy state (updates existing pulse, FailCounter = 2 == AlertThreshold -> triggers threshold webhook)
        DateTimeOffset t3 = DateTimeOffset.UtcNow;
        await store.StoreAsync(unhealthy, t3, 150, CancellationToken.None);

        FailCounter? counterAtThreshold = await context.State.FindFailCounterAsync(sqid, CancellationToken.None);
        Assert.NotNull(counterAtThreshold);
        Assert.Equal(2, counterAtThreshold.Value);

        // Ensure next ContinuationToken is distinct
        await WaitForNextSecondAsync(t3);

        // 4. Unhealthy -> Healthy (triggers recovery state-change webhook, resets FailCounter = 0)
        DateTimeOffset t4 = DateTimeOffset.UtcNow;
        await store.StoreAsync(PulseReport.Success(config), t4, 25, CancellationToken.None);
        DateTimeOffset after = DateTimeOffset.UtcNow;

        FailCounter? counterAfterRecovery = await context.State.FindFailCounterAsync(sqid, CancellationToken.None);
        Assert.NotNull(counterAfterRecovery);
        Assert.Equal(0, counterAfterRecovery.Value);

        List<Pulse> pulses = await context.Pulses.Where(x => x.Sqid == sqid).ToListAsync();
        Assert.Equal(3, pulses.Count);
        Assert.Equal(PulseStates.Healthy, pulses[0].State);
        Assert.Equal(25, pulses[0].LastElapsedMilliseconds);
        Assert.Equal(PulseStates.Unhealthy, pulses[1].State);
        Assert.Equal(150, pulses[1].LastElapsedMilliseconds);
        Assert.Equal(PulseStates.Healthy, pulses[2].State);

        string[] days = [.. new[] { t1, t2, t3, t4, after }
            .Select(t => t.ToString(PulseCheckResult.PartitionKeyFormat))
            .Distinct()];

        int totalHealthy = 0;
        int totalUnhealthy = 0;
        int totalBlobItems = 0;

        foreach (string day in days)
        {
            Heatmap? heatmap = await context.Heatmaps.FindAsync(sqid, day, CancellationToken.None);
            if (heatmap is not null)
            {
                totalHealthy += heatmap.Healthy;
                totalUnhealthy += heatmap.Unhealthy;
            }

            PulseCheckResult? blobResult = await context.PulseCheckResults.FindAsync(day, sqid, CancellationToken.None);
            if (blobResult is not null)
            {
                totalBlobItems += blobResult.Items.Count;
            }
        }

        Assert.Equal(2, totalHealthy);
        Assert.Equal(2, totalUnhealthy);
        Assert.Equal(4, totalBlobItems);

        Assert.Equal(3, queueClient.SentMessages.Count);

        WebhookEvent downEvent = Assert.IsType<WebhookEvent>(
            PulseSerializerContext.Default.WebhookEventBase.Deserialize(queueClient.SentMessages[0].Body));
        Assert.Equal(sqid, downEvent.Id);
        Assert.Equal("Healthy", downEvent.Payload.OldState);
        Assert.Equal("Unhealthy", downEvent.Payload.NewState);
        Assert.Equal("HTTP 500", downEvent.Payload.Reason);

        ThresholdWebhookEvent thresholdEvent = Assert.IsType<ThresholdWebhookEvent>(
            PulseSerializerContext.Default.WebhookEventBase.Deserialize(queueClient.SentMessages[1].Body));
        Assert.Equal(sqid, thresholdEvent.Id);
        Assert.Equal(2, thresholdEvent.Threshold);

        WebhookEvent recoveryEvent = Assert.IsType<WebhookEvent>(
            PulseSerializerContext.Default.WebhookEventBase.Deserialize(queueClient.SentMessages[2].Body));
        Assert.Equal(sqid, recoveryEvent.Id);
        Assert.Equal("Unhealthy", recoveryEvent.Payload.OldState);
        Assert.Equal("Healthy", recoveryEvent.Payload.NewState);
    }

    [Fact]
    public async Task CleanRecent_RemovesExpiredRecentPulsesAndKeepsFreshOnes()
    {
        PulseContext context = fixture.CreatePulseContext();
        PulseStore store = CreateStore(context, new FakeQueueClient());

        string sqid = AzuriteFixture.UniqueId("pc");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset expiredTime = now.AddMinutes(-(PulseContext.RecentMinutes + 30));
        DateTimeOffset freshTime = now.AddMinutes(-5);

        Pulse expiredPulse = new()
        {
            Sqid = sqid,
            ContinuationToken = Pulse.CreateContinuationToken(expiredTime),
            State = PulseStates.Healthy,
            Message = "Expired",
            CreationTimestamp = expiredTime,
            LastUpdatedTimestamp = expiredTime,
            LastElapsedMilliseconds = 10
        };

        Pulse freshPulse = new()
        {
            Sqid = sqid,
            ContinuationToken = Pulse.CreateContinuationToken(freshTime),
            State = PulseStates.Healthy,
            Message = "Fresh",
            CreationTimestamp = freshTime,
            LastUpdatedTimestamp = freshTime,
            LastElapsedMilliseconds = 15
        };

        await context.RecentPulses.UpsertEntityAsync(expiredPulse, TableUpdateMode.Replace, CancellationToken.None);
        await context.RecentPulses.UpsertEntityAsync(freshPulse, TableUpdateMode.Replace, CancellationToken.None);

        await store.CleanRecent(CancellationToken.None);

        List<Pulse> remaining = await context.RecentPulses.Where(x => x.Sqid == sqid).ToListAsync();
        Pulse kept = Assert.Single(remaining);
        Assert.Equal(freshPulse.ContinuationToken, kept.ContinuationToken);
        Assert.Equal("Fresh", kept.Message);
    }

    [Fact]
    public async Task CleanRecent_ArchivesPriorDayPulseAndAgentBlobsAndUpsertsHeatmap()
    {
        PulseContext context = fixture.CreatePulseContext();
        PulseStore store = CreateStore(context, new FakeQueueClient());

        string pulseSqid = AzuriteFixture.UniqueId("arch-p");
        string agentSqid = AzuriteFixture.UniqueId("arch-a");
        DateTimeOffset yesterday = DateTimeOffset.UtcNow.AddDays(-1);
        string yesterdayDay = yesterday.ToString(PulseCheckResult.PartitionKeyFormat);
        string yesterdayYear = yesterdayDay[..4];

        PulseConfiguration pulseConfig = CreateConfig(pulseSqid, "ArchiveGroup", "ArchiveApi");
        PulseCheckResult dailyPulseBlob = PulseCheckResult.From(PulseReport.Success(pulseConfig), yesterday, 55);
        dailyPulseBlob.Items.Add(new PulseCheckResultDetail
        {
            State = PulseStates.Unhealthy,
            Timestamp = yesterday.AddMinutes(5).ToUnixTimeSeconds(),
            ElapsedMilliseconds = 210
        });

        PulseAgentConfiguration agentConfig = new()
        {
            Sqid = agentSqid,
            Type = "ApplicationInsights",
            Location = "https://ai.test/archive",
            Enabled = true
        };
        PulseAgentCheckResult dailyAgentBlob = PulseAgentCheckResult.From(
            new PulseAgentReport(agentConfig, 18.5, 256.0, 9.25),
            yesterday);

        await context.PulseCheckResults.UpsertEntityAsync(dailyPulseBlob, CancellationToken.None);
        await context.PulseAgentResults.UpsertEntityAsync(dailyAgentBlob, CancellationToken.None);

        await store.CleanRecent(CancellationToken.None);

        Assert.Null(await context.PulseCheckResults.FindAsync(yesterdayDay, pulseSqid, CancellationToken.None));
        Assert.Null(await context.PulseAgentResults.FindAsync(yesterdayDay, agentSqid, CancellationToken.None));

        ArchivedPulseCheckResult? archivedPulse = await context.ArchivedPulseCheckResults.FindAsync(yesterdayYear, pulseSqid, CancellationToken.None);
        Assert.NotNull(archivedPulse);
        Assert.Equal("ArchiveGroup", archivedPulse.Group);
        Assert.Equal("ArchiveApi", archivedPulse.Name);
        Assert.Equal(2, archivedPulse.Items.Count);
        Assert.Equal(PulseStates.Healthy, archivedPulse.Items[0].State);
        Assert.Equal(55, archivedPulse.Items[0].ElapsedMilliseconds);
        Assert.Equal(PulseStates.Unhealthy, archivedPulse.Items[1].State);
        Assert.Equal(210, archivedPulse.Items[1].ElapsedMilliseconds);

        ArchivedPulseAgentCheckResult? archivedAgent = await context.ArchivedPulseAgentResults.FindAsync(yesterdayYear, agentSqid, CancellationToken.None);
        Assert.NotNull(archivedAgent);
        PulseAgentCheckResultDetail archivedAgentDetail = Assert.Single(archivedAgent.Items);
        Assert.Equal(18.5, archivedAgentDetail.Cpu);
        Assert.Equal(256.0, archivedAgentDetail.Memory);
        Assert.Equal(9.25, archivedAgentDetail.InputOutput);
        Assert.Equal(yesterday.ToUnixTimeSeconds(), archivedAgentDetail.Timestamp);

        Heatmap? heatmap = await context.Heatmaps.FindAsync(pulseSqid, yesterdayDay, CancellationToken.None);
        Assert.NotNull(heatmap);
        Assert.Equal(1, heatmap.Healthy);
        Assert.Equal(1, heatmap.Unhealthy);
        Assert.Equal(0, heatmap.Degraded);
        Assert.Equal(0, heatmap.TimedOut);
    }

    [Fact]
    public async Task StoreAsync_PulseAgentReport_CreatesAndAppendsMetrics()
    {
        PulseContext context = fixture.CreatePulseContext();
        PulseStore store = CreateStore(context, new FakeQueueClient());

        string sqid = AzuriteFixture.UniqueId("pa");
        PulseAgentConfiguration config = new()
        {
            Sqid = sqid,
            Type = "ApplicationInsights",
            Location = "https://ai.test/metrics",
            Enabled = true
        };

        DateTimeOffset firstTime = DateTimeOffset.UtcNow;
        DateTimeOffset secondTime = firstTime.AddSeconds(30);
        string day = firstTime.ToString(PulseAgentCheckResult.PartitionKeyFormat);

        await store.StoreAsync(new PulseAgentReport(config, 24.5, 512.0, 12.25), firstTime, CancellationToken.None);
        await store.StoreAsync(new PulseAgentReport(config, 31.0, 540.5, 18.75), secondTime, CancellationToken.None);

        PulseAgentCheckResult? stored = await context.PulseAgentResults.FindAsync(day, sqid, CancellationToken.None);
        Assert.NotNull(stored);
        Assert.Equal(sqid, stored.Sqid);
        Assert.Equal(2, stored.Items.Count);
        Assert.Equal(24.5, stored.Items[0].Cpu);
        Assert.Equal(512.0, stored.Items[0].Memory);
        Assert.Equal(12.25, stored.Items[0].InputOutput);
        Assert.Equal(firstTime.ToUnixTimeSeconds(), stored.Items[0].Timestamp);
        Assert.Equal(31.0, stored.Items[1].Cpu);
        Assert.Equal(540.5, stored.Items[1].Memory);
        Assert.Equal(18.75, stored.Items[1].InputOutput);
        Assert.Equal(secondTime.ToUnixTimeSeconds(), stored.Items[1].Timestamp);
    }

    [Fact]
    public async Task StoreAsync_DeploymentAgentReport_PersistsAndReadsBack()
    {
        PulseContext context = fixture.CreatePulseContext();
        PulseStore store = CreateStore(context, new FakeQueueClient());

        string sqid = AzuriteFixture.UniqueId("pd");
        PulseAgentConfiguration config = new()
        {
            Sqid = sqid,
            Type = "DevOpsDeployment",
            Location = "project",
            Enabled = true
        };

        DateTimeOffset start = new(2026, 12, 23, 14, 0, 0, TimeSpan.Zero);
        DateTimeOffset end = start.AddMinutes(4);
        DeploymentAgentReport report = new(
            config,
            Author: "ci-bot",
            Status: "succeeded",
            Start: start,
            End: end,
            Type: "release",
            CommitId: "abc123def",
            BuildNumber: "2026.12.23.1");

        await store.StoreAsync(report, CancellationToken.None);

        List<DeploymentResult> deployments = await context.Deployments.Where(x => x.Sqid == sqid).ToListAsync();
        DeploymentResult stored = Assert.Single(deployments);
        Assert.Equal(sqid, stored.Sqid);
        Assert.Equal(Pulse.CreateContinuationToken(start), stored.ContinuationToken);
        Assert.Equal(start, stored.Start);
        Assert.Equal(end, stored.End);
        Assert.Equal("ci-bot", stored.Author);
        Assert.Equal("succeeded", stored.Status);
        Assert.Equal("release", stored.Type);
        Assert.Equal("abc123def", stored.CommitId);
        Assert.Equal("2026.12.23.1", stored.BuildNumber);
    }

    private static PulseStore CreateStore(PulseContext context, FakeQueueClient queueClient, PulseOptions? options = null)
    {
        IOptions<PulseOptions> wrapped = Options.Create(options ?? new PulseOptions());
        WebhookService webhookService = new(new FakeQueueServiceClient(queueClient), wrapped, NullLogger<WebhookService>.Instance);
        return new PulseStore(context, webhookService, wrapped, NullLogger<PulseStore>.Instance, TimeProvider.System);
    }

    private static PulseConfiguration CreateConfig(string sqid, string group, string name) => new()
    {
        Sqid = sqid,
        Group = group,
        Name = name,
        Type = PulseCheckType.StatusCode,
        Location = "https://example.test/health",
        Timeout = 5000,
        Enabled = true
    };

    private static async Task WaitForNextSecondAsync(DateTimeOffset previous)
    {
        long targetSecond = previous.ToUnixTimeSeconds() + 1;
        while (DateTimeOffset.UtcNow.ToUnixTimeSeconds() < targetSecond)
        {
            await Task.Delay(50);
        }
    }
}
