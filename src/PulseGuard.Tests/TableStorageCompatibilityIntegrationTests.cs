using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Microsoft.EntityFrameworkCore;
using PulseGuard.Checks;
using PulseGuard.Entities;
using PulseGuard.Entities.Serializers;
using PulseGuard.Models;
using System.Text;

namespace PulseGuard.Tests;

[Collection(AzuriteCollection.Name)]
[Trait("Category", "Integration")]
public sealed class TableStorageCompatibilityIntegrationTests(AzuriteFixture fixture)
{
    private static readonly string[] s_mainTables = ["AgentConfigurations", "Configurations", "Credentials", "Deployments", "Heatmaps", "Pulses", "Settings", "State", "Webhooks"];
    private static readonly string[] s_blobContainers = ["archivedpulseagentresults", "archivedpulsecheckresults", "pulseagentresults", "pulsecheckresults"];

    [Fact]
    public async Task MigrateStorageAsync_CreatesMainCompatibleTablesAndBlobContainers_WithoutRecentPulses()
    {
        await using PulseDbContext context = fixture.CreatePulseContext();
        await context.Database.MigrateStorageAsync(cancellationToken: TestContext.Current.CancellationToken);

        List<string> tables = [];
        await foreach (var table in new TableServiceClient(fixture.ConnectionString).QueryAsync(cancellationToken: TestContext.Current.CancellationToken))
        {
            tables.Add(table.Name);
        }

        // EFMigrationsHistory is the EF migrations ledger written by MigrateStorageAsync; main has no equivalent, so it is excluded from the compatibility set.
        Assert.Equal(s_mainTables, tables.Where(x => x != "EFMigrationsHistory").Order(StringComparer.Ordinal).ToArray());
        Assert.DoesNotContain("RecentPulses", tables);

        List<string> containers = [];
        await foreach (var container in new BlobServiceClient(fixture.ConnectionString).GetBlobContainersAsync(cancellationToken: TestContext.Current.CancellationToken))
        {
            containers.Add(container.Name);
        }

        Assert.Equal(s_blobContainers, containers.Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task SettingsRows_ReadBackThroughPulseDbContext_WithoutCrossPartitionLeakage()
    {
        string uid = AzuriteFixture.UniqueId("uid");
        string userId = AzuriteFixture.UniqueId("user");
        string keyHash = AzuriteFixture.UniqueId("keyhash");
        string apiKeyId = AzuriteFixture.UniqueId("key-id");
        DateTimeOffset visited = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);

        await SeedTableAsync("Settings", new TableEntity("UniqueIdentifier", uid) { ["Group"] = "Core", ["Name"] = "Frontend" });
        await SeedTableAsync("Settings", new TableEntity("User", userId) { ["Nickname"] = "Ada", ["Roles"] = "Admin,Viewer", ["LastVisited"] = visited });
        await SeedTableAsync("Settings", new TableEntity("PulseApiKey", keyHash) { ["Id"] = apiKeyId, ["Label"] = "ci", ["Created"] = visited, ["ValidFor"] = 30 });

        await using PulseDbContext context = fixture.CreatePulseContext();

        UniqueIdentifier identifier = await context.UniqueIdentifiers.SingleAsync(x => x.Id == uid, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("Core", identifier.Group);
        Assert.Equal("Frontend", identifier.Name);

        User user = await context.Users.SingleAsync(x => x.UserId == userId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("Ada", user.Nickname);
        Assert.Equal(["Admin", "Viewer"], user.GetRoles());
        Assert.Equal(visited, user.LastVisited);

        PulseApiKey apiKey = await context.ApiKeys.SingleAsync(x => x.KeyHash == keyHash, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(apiKeyId, apiKey.Id);
        Assert.Equal("ci", apiKey.Label);
        Assert.Equal(visited, apiKey.Created);
        Assert.Equal(30, apiKey.ValidFor);

        Assert.Null(await context.UniqueIdentifiers.FirstOrDefaultAsync(x => x.Id == userId, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(await context.UniqueIdentifiers.FirstOrDefaultAsync(x => x.Id == keyHash, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(await context.Users.FirstOrDefaultAsync(x => x.UserId == uid, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(await context.Users.FirstOrDefaultAsync(x => x.UserId == keyHash, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(await context.ApiKeys.FirstOrDefaultAsync(x => x.KeyHash == uid, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(await context.ApiKeys.FirstOrDefaultAsync(x => x.KeyHash == userId, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task StateRows_ReadBackThroughPulseDbContext_WithoutCrossPartitionLeakage()
    {
        string sqid = AzuriteFixture.UniqueId("fc");
        string claimName = AzuriteFixture.UniqueId("claim");
        DateTimeOffset interval = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

        await SeedTableAsync("State", new TableEntity("FailCounter", sqid) { ["Value"] = 3 });
        await SeedTableAsync("State", new TableEntity("IntervalClaim", claimName) { ["Interval"] = interval });

        await using PulseDbContext context = fixture.CreatePulseContext();

        FailCounter counter = await context.FailCounters.SingleAsync(x => x.Sqid == sqid, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(3, counter.Value);

        IntervalClaim claim = await context.IntervalClaims.SingleAsync(x => x.Name == claimName, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(interval, claim.Interval);
        Assert.NotNull(claim.ETag);

        Assert.Null(await context.FailCounters.FirstOrDefaultAsync(x => x.Sqid == claimName, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(await context.IntervalClaims.FirstOrDefaultAsync(x => x.Name == sqid, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CredentialRows_ReadBackThroughPulseDbContext_WithTphDiscriminatorIsolation()
    {
        string oauthId = AzuriteFixture.UniqueId("oauth");
        string basicId = AzuriteFixture.UniqueId("basic");
        string apiKeyId = AzuriteFixture.UniqueId("apikey");

        await SeedTableAsync("Credentials", new TableEntity("OAuth2Credentials", oauthId) { ["TokenEndpoint"] = "https://idp.test/token", ["ClientId"] = "client", ["ClientSecret"] = "enc-secret", ["Scopes"] = "api.read" });
        await SeedTableAsync("Credentials", new TableEntity("BasicCredentials", basicId) { ["Username"] = "svc", ["Password"] = "enc-pass" });
        await SeedTableAsync("Credentials", new TableEntity("ApiKeyCredentials", apiKeyId) { ["Header"] = "X-Key", ["ApiKey"] = "enc-key" });

        await using PulseDbContext context = fixture.CreatePulseContext();

        OAuth2Credentials oauth = await context.OAuth2Credentials.SingleAsync(x => x.Id == oauthId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("https://idp.test/token", oauth.TokenEndpoint);
        Assert.Equal("client", oauth.ClientId);
        Assert.Equal("enc-secret", oauth.ClientSecret);
        Assert.Equal("api.read", oauth.Scopes);

        BasicCredentials basic = await context.BasicCredentials.SingleAsync(x => x.Id == basicId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("svc", basic.Username);
        Assert.Equal("enc-pass", basic.Password);

        ApiKeyCredentials apiKey = await context.ApiKeyCredentials.SingleAsync(x => x.Id == apiKeyId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("X-Key", apiKey.Header);
        Assert.Equal("enc-key", apiKey.ApiKey);

        Assert.Null(await context.BasicCredentials.FirstOrDefaultAsync(x => x.Id == oauthId, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(await context.ApiKeyCredentials.FirstOrDefaultAsync(x => x.Id == basicId, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(await context.OAuth2Credentials.FirstOrDefaultAsync(x => x.Id == apiKeyId, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ConfigurationRows_ReadBackThroughPulseDbContext()
    {
        string group = AzuriteFixture.UniqueId("cfg-group");
        string name = AzuriteFixture.UniqueId("cfg-name");
        string sqid = AzuriteFixture.UniqueId("cfg-sqid");
        string agentSqid = AzuriteFixture.UniqueId("agent-sqid");
        string agentType = AzuriteFixture.UniqueId("agent-type");

        await SeedTableAsync("Configurations", new TableEntity(group, name)
        {
            ["Location"] = "https://cfg.test/health",
            ["Type"] = 1,
            ["Timeout"] = 5000,
            ["DegrationTimeout"] = 2500,
            ["Enabled"] = true,
            ["IgnoreSslErrors"] = true,
            ["Sqid"] = sqid,
            ["ComparisonValue"] = "ok",
            ["Headers"] = "X-Test:1",
            ["AuthenticationId"] = "ApiKey|cred-1"
        });
        await SeedTableAsync("AgentConfigurations", new TableEntity(agentSqid, agentType)
        {
            ["Location"] = "https://agent.test",
            ["ApplicationName"] = "app",
            ["SubscriptionId"] = "sub-1",
            ["BuildDefinitionId"] = 42,
            ["StageName"] = "prod",
            ["Enabled"] = true,
            ["Headers"] = "Accept:json",
            ["AuthenticationId"] = "Basic|cred-2"
        });

        await using PulseDbContext context = fixture.CreatePulseContext();

        PulseConfiguration configuration = await context.Configurations.SingleAsync(x => x.Group == group && x.Name == name, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(PulseCheckType.StatusCode, configuration.Type);
        Assert.Equal("https://cfg.test/health", configuration.Location);
        Assert.Equal(5000, configuration.Timeout);
        Assert.Equal(2500, configuration.DegrationTimeout);
        Assert.True(configuration.Enabled);
        Assert.True(configuration.IgnoreSslErrors);
        Assert.Equal(sqid, configuration.Sqid);
        Assert.Equal("ok", configuration.ComparisonValue);
        Assert.Equal("X-Test:1", configuration.Headers);
        Assert.Equal("ApiKey|cred-1", configuration.AuthenticationId);

        PulseAgentConfiguration agent = await context.AgentConfigurations.SingleAsync(x => x.Sqid == agentSqid && x.Type == agentType, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("https://agent.test", agent.Location);
        Assert.Equal("app", agent.ApplicationName);
        Assert.Equal("sub-1", agent.SubscriptionId);
        Assert.Equal(42, agent.BuildDefinitionId);
        Assert.Equal("prod", agent.StageName);
        Assert.True(agent.Enabled);
        Assert.Equal("Accept:json", agent.Headers);
        Assert.Equal("Basic|cred-2", agent.AuthenticationId);

        Assert.Null(await context.AgentConfigurations.FirstOrDefaultAsync(x => x.Sqid == group, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Null(await context.Configurations.FirstOrDefaultAsync(x => x.Group == agentSqid, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PulseWebhookDeploymentAndHeatmapRows_ReadBackThroughPulseDbContext()
    {
        string sqid = AzuriteFixture.UniqueId("pulse-sqid");
        string otherSqid = AzuriteFixture.UniqueId("pulse-other");
        string token = Pulse.CreateContinuationToken(new DateTimeOffset(2026, 5, 6, 7, 8, 9, TimeSpan.Zero));
        string webhookId = AzuriteFixture.UniqueId("hook");
        const string day = "20260506";
        DateTimeOffset created = new(2026, 5, 6, 7, 8, 9, TimeSpan.Zero);

        await SeedTableAsync("Pulses", new TableEntity(sqid, token)
        {
            ["Message"] = "HTTP 503",
            ["Error"] = "boom",
            ["State"] = 3,
            ["CreationTimestamp"] = created,
            ["LastUpdatedTimestamp"] = created.AddMinutes(1),
            ["LastElapsedMilliseconds"] = 321L
        });
        await SeedTableAsync("Webhooks", new TableEntity(webhookId, "hook-secret")
        {
            ["Group"] = "Core",
            ["Name"] = "API",
            ["Location"] = "https://hooks.test/api",
            ["Enabled"] = true,
            ["Type"] = 2,
            ["AuthenticationId"] = "ApiKey|cred-9"
        });
        await SeedTableAsync("Deployments", new TableEntity(sqid, token)
        {
            ["Start"] = created,
            ["End"] = created.AddMinutes(4),
            ["Status"] = "succeeded",
            ["Author"] = "ada",
            ["Type"] = "release",
            ["CommitId"] = "abc123",
            ["BuildNumber"] = "build-7"
        });
        await SeedTableAsync("Heatmaps", new TableEntity(sqid, day)
        {
            ["Unknown"] = 0,
            ["Healthy"] = 2,
            ["Degraded"] = 1,
            ["Unhealthy"] = 3,
            ["TimedOut"] = 4
        });

        await using PulseDbContext context = fixture.CreatePulseContext();

        Pulse pulse = await context.Pulses.SingleAsync(x => x.Sqid == sqid, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(token, pulse.ContinuationToken);
        Assert.Equal("HTTP 503", pulse.Message);
        Assert.Equal("boom", pulse.Error);
        Assert.Equal(PulseStates.Unhealthy, pulse.State);
        Assert.Equal(created, pulse.CreationTimestamp);
        Assert.Equal(created.AddMinutes(1), pulse.LastUpdatedTimestamp);
        Assert.Equal(321, pulse.LastElapsedMilliseconds);
        Assert.Empty(await context.Pulses.Where(x => x.Sqid == otherSqid).ToListAsync(cancellationToken: TestContext.Current.CancellationToken));

        Webhook webhook = await context.Webhooks.SingleAsync(x => x.Id == webhookId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("hook-secret", webhook.Secret);
        Assert.Equal("Core", webhook.Group);
        Assert.Equal("API", webhook.Name);
        Assert.Equal("https://hooks.test/api", webhook.Location);
        Assert.True(webhook.Enabled);
        Assert.Equal(WebhookType.ThresholdBreach, webhook.Type);
        Assert.Equal("ApiKey|cred-9", webhook.AuthenticationId);

        DeploymentResult deployment = await context.Deployments.SingleAsync(x => x.Sqid == sqid, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(created, deployment.Start);
        Assert.Equal(created.AddMinutes(4), deployment.End);
        Assert.Equal("succeeded", deployment.Status);
        Assert.Equal("ada", deployment.Author);
        Assert.Equal("release", deployment.Type);
        Assert.Equal("abc123", deployment.CommitId);
        Assert.Equal("build-7", deployment.BuildNumber);

        Heatmap heatmap = await context.Heatmaps.FindAsync([sqid, day], CancellationToken.None) ?? throw new InvalidOperationException("Heatmap was not found.");
        Assert.Equal(0, heatmap.Unknown);
        Assert.Equal(2, heatmap.Healthy);
        Assert.Equal(1, heatmap.Degraded);
        Assert.Equal(3, heatmap.Unhealthy);
        Assert.Equal(4, heatmap.TimedOut);
    }

    [Fact]
    public async Task LegacyStringEnumRows_ReadThroughPulseDbContext_AndNewEnumWritesAreIntegers()
    {
        string sqid = AzuriteFixture.UniqueId("legacy-pulse");
        string token = Pulse.CreateContinuationToken(new DateTimeOffset(2026, 7, 8, 9, 10, 11, TimeSpan.Zero));
        string group = AzuriteFixture.UniqueId("legacy-group");
        string name = AzuriteFixture.UniqueId("legacy-name");
        string webhookId = AzuriteFixture.UniqueId("legacy-hook");
        DateTimeOffset created = new(2026, 7, 8, 9, 10, 11, TimeSpan.Zero);

        await SeedTableAsync("Pulses", new TableEntity(sqid, token)
        {
            ["Message"] = "legacy",
            ["State"] = "Degraded",
            ["CreationTimestamp"] = created,
            ["LastUpdatedTimestamp"] = created
        });
        await SeedTableAsync("Configurations", new TableEntity(group, name)
        {
            ["Location"] = "https://legacy.test/health",
            ["Type"] = "StatusCode",
            ["Timeout"] = 1000,
            ["DegrationTimeout"] = 500,
            ["Enabled"] = true,
            ["IgnoreSslErrors"] = false,
            ["Sqid"] = sqid,
            ["ComparisonValue"] = "",
            ["Headers"] = "",
            ["AuthenticationId"] = ""
        });
        await SeedTableAsync("Webhooks", new TableEntity(webhookId, "legacy-secret")
        {
            ["Group"] = "Core",
            ["Name"] = "Legacy",
            ["Location"] = "https://hooks.test/legacy",
            ["Enabled"] = true,
            ["Type"] = "ThresholdBreach",
            ["AuthenticationId"] = ""
        });

        await using PulseDbContext context = fixture.CreatePulseContext();

        Pulse pulse = await context.Pulses.SingleAsync(x => x.Sqid == sqid, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(PulseStates.Degraded, pulse.State);

        PulseConfiguration configuration = await context.Configurations.SingleAsync(x => x.Group == group && x.Name == name, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(PulseCheckType.StatusCode, configuration.Type);

        Webhook webhook = await context.Webhooks.SingleAsync(x => x.Id == webhookId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(WebhookType.ThresholdBreach, webhook.Type);

        string writtenSqid = AzuriteFixture.UniqueId("written-pulse");
        string writtenToken = Pulse.CreateContinuationToken(created.AddMinutes(1));
        context.Pulses.Add(new Pulse
        {
            Sqid = writtenSqid,
            ContinuationToken = writtenToken,
            Message = "written",
            State = PulseStates.Unhealthy,
            CreationTimestamp = created,
            LastUpdatedTimestamp = created
        });
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        TableClient pulses = new TableServiceClient(fixture.ConnectionString).GetTableClient("Pulses");
        TableEntity row = (await pulses.GetEntityAsync<TableEntity>(writtenSqid, writtenToken, cancellationToken: TestContext.Current.CancellationToken)).Value;
        Assert.Equal((int)PulseStates.Unhealthy, Assert.IsType<int>(row["State"]));
    }

    [Fact]
    public async Task DailyAppendBlobs_ReadBackThroughPulseDbContext_WithMainTextFormat()
    {
        await using PulseDbContext context = fixture.CreatePulseContext();
        await context.Database.MigrateStorageAsync(cancellationToken: TestContext.Current.CancellationToken);

        BlobServiceClient blobs = new(fixture.ConnectionString);
        string day = DateTimeOffset.UtcNow.ToString(PulseCheckResult.PartitionKeyFormat);
        string pulseSqid = AzuriteFixture.UniqueId("daily-pulse");
        string agentSqid = AzuriteFixture.UniqueId("daily-agent");
        long first = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long second = first + 60;

        await AppendTextAsync(blobs, "pulsecheckresults", $"{day}/{pulseSqid}", $"{day};{pulseSqid};Blob Group;Blob Name>1;{first};55", create: true);
        await AppendTextAsync(blobs, "pulsecheckresults", $"{day}/{pulseSqid}", $"|3;{second};210", create: false);

        PulseCheckResult? pulse = await context.PulseCheckResults.FindAsync([day, pulseSqid], CancellationToken.None);
        Assert.NotNull(pulse);
        Assert.Equal(day, pulse.Day);
        Assert.Equal(pulseSqid, pulse.Sqid);
        Assert.Equal("Blob Group", pulse.Group);
        Assert.Equal("Blob Name", pulse.Name);
        Assert.Equal(2, pulse.Items.Count);
        Assert.Equal(PulseStates.Healthy, pulse.Items[0].State);
        Assert.Equal(first, pulse.Items[0].Timestamp);
        Assert.Equal(55, pulse.Items[0].ElapsedMilliseconds);
        Assert.Equal(PulseStates.Unhealthy, pulse.Items[1].State);
        Assert.Equal(second, pulse.Items[1].Timestamp);
        Assert.Equal(210, pulse.Items[1].ElapsedMilliseconds);

        await AppendTextAsync(blobs, "pulseagentresults", $"{day}/{agentSqid}", $"{day};{agentSqid}>{first};18.5;256;9.25", create: true);
        await AppendTextAsync(blobs, "pulseagentresults", $"{day}/{agentSqid}", $"|{second};20;300;10", create: false);

        PulseAgentCheckResult? agent = await context.PulseAgentResults.FindAsync([day, agentSqid], CancellationToken.None);
        Assert.NotNull(agent);
        Assert.Equal(day, agent.Day);
        Assert.Equal(agentSqid, agent.Sqid);
        Assert.Equal(2, agent.Items.Count);
        Assert.Equal(first, agent.Items[0].Timestamp);
        Assert.Equal(18.5, agent.Items[0].Cpu);
        Assert.Equal(256.0, agent.Items[0].Memory);
        Assert.Equal(9.25, agent.Items[0].InputOutput);
        Assert.Equal(20.0, agent.Items[1].Cpu);
        Assert.Equal(300.0, agent.Items[1].Memory);
        Assert.Equal(10.0, agent.Items[1].InputOutput);
    }

    [Fact]
    public async Task ArchivedProtobufBlobs_ReadBackThroughPulseDbContext()
    {
        await using PulseDbContext context = fixture.CreatePulseContext();
        await context.Database.MigrateStorageAsync(cancellationToken: TestContext.Current.CancellationToken);

        BlobServiceClient blobs = new(fixture.ConnectionString);
        PulseBlobSerializer serializer = new();
        string year = DateTimeOffset.UtcNow.Year.ToString("D4");
        string pulseSqid = AzuriteFixture.UniqueId("arch-pulse");
        string agentSqid = AzuriteFixture.UniqueId("arch-agent");
        long timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        ArchivedPulseCheckResult archivedPulse = new()
        {
            Year = year,
            Sqid = pulseSqid,
            Group = "Archive Group",
            Name = "Archive Name",
            Items = [
                new() { State = PulseStates.Degraded, Timestamp = timestamp, ElapsedMilliseconds = 77 },
                new() { State = PulseStates.Healthy, Timestamp = timestamp + 60, ElapsedMilliseconds = null }
            ]
        };
        await UploadBlobAsync(blobs, "archivedpulsecheckresults", $"{year}/{pulseSqid}", serializer.Serialize("", archivedPulse));

        ArchivedPulseAgentCheckResult archivedAgent = new()
        {
            Year = year,
            Sqid = agentSqid,
            Items = [
                new() { Timestamp = timestamp, Cpu = 18.5, Memory = 256, InputOutput = 9.25 }
            ]
        };
        await UploadBlobAsync(blobs, "archivedpulseagentresults", $"{year}/{agentSqid}", serializer.Serialize("", archivedAgent));

        ArchivedPulseCheckResult? readPulse = await context.ArchivedPulseCheckResults.FindAsync([year, pulseSqid], CancellationToken.None);
        Assert.NotNull(readPulse);
        Assert.Equal("Archive Group", readPulse.Group);
        Assert.Equal("Archive Name", readPulse.Name);
        Assert.Equal(2, readPulse.Items.Count);
        Assert.Equal(PulseStates.Degraded, readPulse.Items[0].State);
        Assert.Equal(timestamp, readPulse.Items[0].Timestamp);
        Assert.Equal(77, readPulse.Items[0].ElapsedMilliseconds);
        Assert.Equal(PulseStates.Healthy, readPulse.Items[1].State);
        Assert.Null(readPulse.Items[1].ElapsedMilliseconds);

        ArchivedPulseAgentCheckResult? readAgent = await context.ArchivedPulseAgentResults.FindAsync([year, agentSqid], CancellationToken.None);
        Assert.NotNull(readAgent);
        PulseAgentCheckResultDetail detail = Assert.Single(readAgent.Items);
        Assert.Equal(timestamp, detail.Timestamp);
        Assert.Equal(18.5, detail.Cpu);
        Assert.Equal(256.0, detail.Memory);
        Assert.Equal(9.25, detail.InputOutput);
    }

    [Fact]
    public async Task IntervalClaim_UpdateRespectsETagConcurrency_RejectsStaleAndAcceptsFresh()
    {
        string name = AzuriteFixture.UniqueId("etag-claim");
        DateTimeOffset original = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset updated = original.AddMinutes(5);

        await SeedTableAsync("State", new TableEntity("IntervalClaim", name) { ["Interval"] = original });

        await using PulseDbContext staleReader = fixture.CreatePulseContext();
        IntervalClaim stale = await staleReader.IntervalClaims.SingleAsync(x => x.Name == name, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(string.IsNullOrEmpty(stale.ETag));

        await using (PulseDbContext winner = fixture.CreatePulseContext())
        {
            IntervalClaim current = await winner.IntervalClaims.SingleAsync(x => x.Name == name, cancellationToken: TestContext.Current.CancellationToken);
            current.Interval = updated;
            winner.IntervalClaims.Update(current);
            await winner.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using (PulseDbContext staleWriter = fixture.CreatePulseContext())
        {
            stale.Interval = updated.AddMinutes(1);
            staleWriter.IntervalClaims.Update(stale);
            await Assert.ThrowsAnyAsync<DbUpdateException>(() => staleWriter.SaveChangesAsync(TestContext.Current.CancellationToken));
        }

        await using (PulseDbContext freshWriter = fixture.CreatePulseContext())
        {
            IntervalClaim fresh = await freshWriter.IntervalClaims.SingleAsync(x => x.Name == name, cancellationToken: TestContext.Current.CancellationToken);
            fresh.Interval = updated.AddMinutes(1);
            freshWriter.IntervalClaims.Update(fresh);
            await freshWriter.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        TableClient state = new TableServiceClient(fixture.ConnectionString).GetTableClient("State");
        TableEntity row = (await state.GetEntityAsync<TableEntity>("IntervalClaim", name, cancellationToken: TestContext.Current.CancellationToken)).Value;
        Assert.Equal(updated.AddMinutes(1), row.GetDateTimeOffset("Interval"));
    }

    private async Task SeedTableAsync(string table, TableEntity entity)
    {
        TableClient client = new TableServiceClient(fixture.ConnectionString).GetTableClient(table);
        await client.CreateIfNotExistsAsync();
        await client.UpsertEntityAsync(entity, TableUpdateMode.Replace);
    }

    private static async Task AppendTextAsync(BlobServiceClient blobs, string container, string blobName, string text, bool create)
    {
        BlobContainerClient containerClient = blobs.GetBlobContainerClient(container);
        await containerClient.CreateIfNotExistsAsync();
        AppendBlobClient client = containerClient.GetAppendBlobClient(blobName);
        if (create)
        {
            await client.CreateIfNotExistsAsync();
        }

        await using MemoryStream stream = new(Encoding.UTF8.GetBytes(text));
        await client.AppendBlockAsync(stream);
    }

    private static async Task UploadBlobAsync(BlobServiceClient blobs, string container, string blobName, BinaryData data)
    {
        BlobContainerClient containerClient = blobs.GetBlobContainerClient(container);
        await containerClient.CreateIfNotExistsAsync();
        await using Stream stream = data.ToStream();
        await containerClient.GetBlockBlobClient(blobName).UploadAsync(stream);
    }
}
