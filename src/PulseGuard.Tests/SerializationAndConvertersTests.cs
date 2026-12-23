using PulseGuard.Agents;
using PulseGuard.Checks;
using PulseGuard.Entities;
using PulseGuard.Entities.Serializers;
using PulseGuard.Models;
using PulseGuard.Models.Admin;
using PulseGuard.Services;
using System.Text.Json;
using TableStorage;

namespace PulseGuard.Tests;

public sealed class SerializationAndConvertersTests
{
    [Theory]
    [InlineData(PulseStates.Unknown, "Unknown", 0, '0')]
    [InlineData(PulseStates.Healthy, "Healthy", 1, '1')]
    [InlineData(PulseStates.Degraded, "Degraded", 2, '2')]
    [InlineData(PulseStates.Unhealthy, "Unhealthy", 3, '3')]
    [InlineData(PulseStates.TimedOut, "TimedOut", 4, '4')]
    public static void PulseStates_RoundTripsThroughJsonAndFastStringHelpers(
        PulseStates state,
        string expectedName,
        int expectedNumber,
        char expectedChar)
    {
        string json = JsonSerializer.Serialize(state);

        Assert.Equal($"\"{expectedName}\"", json);
        Assert.Equal(state, JsonSerializer.Deserialize<PulseStates>(json));
        Assert.Equal(state, JsonSerializer.Deserialize<PulseStates>($"{expectedNumber}"));
        Assert.Equal(expectedName, state.Stringify());
        Assert.Equal(expectedNumber, state.Numberify());
        Assert.Equal(state, PulseStatesFastString.FromString(expectedName));
        Assert.Equal(state, PulseStatesFastString.FromNumber(expectedNumber));
        Assert.Equal(state, PulseStatesFastString.FromNumber(expectedChar));
    }

    [Theory]
    [InlineData("\"healthy\"", PulseStates.Healthy)]
    [InlineData("\"  DEGRADED  \"", PulseStates.Degraded)]
    [InlineData("\"UnHeAlThY\"", PulseStates.Unhealthy)]
    [InlineData("\" timedout \"", PulseStates.TimedOut)]
    [InlineData("\"UNKNOWN\"", PulseStates.Unknown)]
    public static void PulseStatesJsonConverter_ReadsCaseInsensitiveAndTrimmedStrings(string json, PulseStates expected)
        => Assert.Equal(expected, JsonSerializer.Deserialize<PulseStates>(json));

    [Theory]
    [InlineData("\"invalid\"")]
    [InlineData("\"\"")]
    [InlineData("-1")]
    [InlineData("5")]
    [InlineData("99")]
    public static void PulseStatesJsonConverter_ThrowsArgumentOutOfRangeException_ForInvalidStringOrNumber(string json)
        => Assert.Throws<ArgumentOutOfRangeException>(() => JsonSerializer.Deserialize<PulseStates>(json));

    [Theory]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[]")]
    public static void PulseStatesJsonConverter_ThrowsJsonException_ForUnsupportedTokens(string json)
        => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PulseStates>(json));

    [Fact]
    public static void PulseStatesFastString_HandlesInvalidInputs()
    {
        Assert.False(PulseStatesFastString.TryFromString("bogus", out PulseStates result));
        Assert.Equal(PulseStates.Unknown, result);
        Assert.False(PulseStatesFastString.TryFromString(null!, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => ((PulseStates)99).Stringify());
        Assert.Throws<ArgumentOutOfRangeException>(() => ((PulseStates)99).Numberify());
        Assert.Throws<ArgumentOutOfRangeException>(() => PulseStatesFastString.FromNumber('5'));
        Assert.Throws<ArgumentOutOfRangeException>(() => PulseStatesFastString.FromNumber('a'));
    }

    [Theory]
    [InlineData(PulseCheckType.HealthApi, "HealthApi", 0)]
    [InlineData(PulseCheckType.StatusCode, "StatusCode", 1)]
    [InlineData(PulseCheckType.Json, "Json", 2)]
    [InlineData(PulseCheckType.Contains, "Contains", 3)]
    [InlineData(PulseCheckType.HealthCheck, "HealthCheck", 4)]
    [InlineData(PulseCheckType.StatusApi, "StatusApi", 5)]
    public static void PulseCheckType_RoundTripsThroughJsonAndFastStringHelpers(
        PulseCheckType type,
        string expectedName,
        int expectedNumber)
    {
        string json = JsonSerializer.Serialize(type);

        Assert.Equal($"\"{expectedName}\"", json);
        Assert.Equal(type, JsonSerializer.Deserialize<PulseCheckType>(json));
        Assert.Equal(type, JsonSerializer.Deserialize<PulseCheckType>($"{expectedNumber}"));
        Assert.Equal(expectedName, type.Stringify());
        Assert.Equal(type, PulseCheckTypeFastString.FromString(expectedName));
        Assert.Equal(type, PulseCheckTypeFastString.FromNumber(expectedNumber));
    }

    [Theory]
    [InlineData("\"healthapi\"")]
    [InlineData("\"Unknown\"")]
    [InlineData("-1")]
    [InlineData("6")]
    public static void PulseCheckTypeJsonConverter_ThrowsArgumentOutOfRangeException_ForInvalidValues(string json)
        => Assert.Throws<ArgumentOutOfRangeException>(() => JsonSerializer.Deserialize<PulseCheckType>(json));

    [Theory]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("[]")]
    public static void PulseCheckTypeJsonConverter_ThrowsJsonException_ForUnsupportedTokens(string json)
        => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PulseCheckType>(json));

    [Fact]
    public static void PulseCheckTypeFastString_ThrowsForInvalidEnumValue()
        => Assert.Throws<ArgumentOutOfRangeException>(() => ((PulseCheckType)99).Stringify());

    [Theory]
    [InlineData(AgentCheckType.ApplicationInsights, "ApplicationInsights", 1)]
    [InlineData(AgentCheckType.LogAnalyticsWorkspace, "LogAnalyticsWorkspace", 2)]
    [InlineData(AgentCheckType.WebAppDeployment, "WebAppDeployment", 3)]
    [InlineData(AgentCheckType.DevOpsDeployment, "DevOpsDeployment", 4)]
    [InlineData(AgentCheckType.DevOpsRelease, "DevOpsRelease", 5)]
    public static void AgentCheckType_RoundTripsThroughJsonAndFastStringHelpers(
        AgentCheckType type,
        string expectedName,
        int expectedNumber)
    {
        string json = JsonSerializer.Serialize(type);

        Assert.Equal($"\"{expectedName}\"", json);
        Assert.Equal(type, JsonSerializer.Deserialize<AgentCheckType>(json));
        Assert.Equal(type, JsonSerializer.Deserialize<AgentCheckType>($"{expectedNumber}"));
        Assert.Equal(expectedName, type.Stringify());
        Assert.Equal(type, AgentCheckTypeFastString.FromString(expectedName));
        Assert.Equal(type, AgentCheckTypeFastString.FromNumber(expectedNumber));
    }

    [Theory]
    [InlineData("\"applicationinsights\"")]
    [InlineData("\"Invalid\"")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("6")]
    public static void AgentCheckTypeJsonConverter_ThrowsArgumentOutOfRangeException_ForInvalidValues(string json)
        => Assert.Throws<ArgumentOutOfRangeException>(() => JsonSerializer.Deserialize<AgentCheckType>(json));

    [Theory]
    [InlineData("false")]
    [InlineData("{}")]
    [InlineData("[]")]
    public static void AgentCheckTypeJsonConverter_ThrowsJsonException_ForUnsupportedTokens(string json)
        => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AgentCheckType>(json));

    [Fact]
    public static void AgentCheckTypeFastString_ThrowsForInvalidEnumValue()
        => Assert.Throws<ArgumentOutOfRangeException>(() => ((AgentCheckType)0).Stringify());

    [Fact]
    public static async Task PulseBlobSerializer_RoundTripsPulseCheckResult()
    {
        PulseBlobSerializer serializer = new();
        PulseCheckResult original = new()
        {
            Day = "20261223",
            Sqid = "abc123",
            Group = "Core",
            Name = "API",
            Items =
            [
                new() { State = PulseStates.Healthy, Timestamp = 1766448000, ElapsedMilliseconds = 42 },
                new() { State = PulseStates.TimedOut, Timestamp = 1766448060, ElapsedMilliseconds = null }
            ]
        };

        BinaryData data = serializer.Serialize("key", original);
        await using Stream stream = data.ToStream();
        PulseCheckResult? deserialized = await serializer.DeserializeAsync<PulseCheckResult>("key", stream, CancellationToken.None);

        Assert.NotNull(deserialized);
        Assert.Equal(original.Day, deserialized.Day);
        Assert.Equal(original.Sqid, deserialized.Sqid);
        Assert.Equal(original.Group, deserialized.Group);
        Assert.Equal(original.Name, deserialized.Name);
        Assert.Equal(2, deserialized.Items.Count);
        Assert.Equal(original.Items[0], deserialized.Items[0]);
        Assert.Equal(original.Items[1], deserialized.Items[1]);
    }

    [Fact]
    public static async Task PulseBlobSerializer_RoundTripsArchivedPulseCheckResult()
    {
        PulseBlobSerializer serializer = new();
        ArchivedPulseCheckResult original = new()
        {
            Year = "2026",
            Sqid = "abc123",
            Group = "Core",
            Name = "API",
            Items =
            [
                new() { State = PulseStates.Degraded, Timestamp = 1766448000, ElapsedMilliseconds = 250 },
                new() { State = PulseStates.Unhealthy, Timestamp = 1766448120, ElapsedMilliseconds = null }
            ]
        };

        BinaryData data = serializer.Serialize("key", original);
        await using Stream stream = data.ToStream();
        ArchivedPulseCheckResult? deserialized = await serializer.DeserializeAsync<ArchivedPulseCheckResult>("key", stream, CancellationToken.None);

        Assert.NotNull(deserialized);
        Assert.Equal(original.Year, deserialized.Year);
        Assert.Equal(original.Sqid, deserialized.Sqid);
        Assert.Equal(original.Group, deserialized.Group);
        Assert.Equal(original.Name, deserialized.Name);
        Assert.Equal(2, deserialized.Items.Count);
        Assert.Equal(original.Items[0], deserialized.Items[0]);
        Assert.Equal(original.Items[1], deserialized.Items[1]);
    }

    [Fact]
    public static async Task PulseBlobSerializer_RoundTripsPulseAgentCheckResult()
    {
        PulseBlobSerializer serializer = new();
        PulseAgentCheckResult original = new()
        {
            Day = "20261223",
            Sqid = "agent1",
            Items =
            [
                new() { Timestamp = 1766448000, Cpu = 12.5, Memory = 64.25, InputOutput = 1.5 },
                new() { Timestamp = 1766448060, Cpu = null, Memory = 70.0, InputOutput = null }
            ]
        };

        BinaryData data = serializer.Serialize("key", original);
        await using Stream stream = data.ToStream();
        PulseAgentCheckResult? deserialized = await serializer.DeserializeAsync<PulseAgentCheckResult>("key", stream, CancellationToken.None);

        Assert.NotNull(deserialized);
        Assert.Equal(original.Day, deserialized.Day);
        Assert.Equal(original.Sqid, deserialized.Sqid);
        Assert.Equal(2, deserialized.Items.Count);
        Assert.Equal(original.Items[0], deserialized.Items[0]);
        Assert.Equal(original.Items[1], deserialized.Items[1]);
    }

    [Fact]
    public static async Task PulseBlobSerializer_RoundTripsArchivedPulseAgentCheckResult()
    {
        PulseBlobSerializer serializer = new();
        ArchivedPulseAgentCheckResult original = new()
        {
            Year = "2026",
            Sqid = "agent1",
            Group = "Infra",
            Name = "Worker",
            Items =
            [
                new() { Timestamp = 1766448000, Cpu = 33.3, Memory = 55.5, InputOutput = 2.0 },
                new() { Timestamp = 1766448060, Cpu = null, Memory = null, InputOutput = null }
            ]
        };

        BinaryData data = serializer.Serialize("key", original);
        await using Stream stream = data.ToStream();
        ArchivedPulseAgentCheckResult? deserialized = await serializer.DeserializeAsync<ArchivedPulseAgentCheckResult>("key", stream, CancellationToken.None);

        Assert.NotNull(deserialized);
        Assert.Equal(original.Year, deserialized.Year);
        Assert.Equal(original.Sqid, deserialized.Sqid);
        Assert.Equal(original.Group, deserialized.Group);
        Assert.Equal(original.Name, deserialized.Name);
        Assert.Equal(2, deserialized.Items.Count);
        Assert.Equal(original.Items[0], deserialized.Items[0]);
        Assert.Equal(original.Items[1], deserialized.Items[1]);
    }

    [Fact]
    public static async Task PulseBlobSerializer_ThrowsNotSupportedException_ForUnregisteredBlobEntity()
    {
        PulseBlobSerializer serializer = new();
        UnsupportedBlobEntity entity = new();

        Assert.Throws<NotSupportedException>(() => serializer.Serialize("key", entity));
        await using MemoryStream stream = new("{}"u8.ToArray());
        await Assert.ThrowsAsync<NotSupportedException>(async () => await serializer.DeserializeAsync<UnsupportedBlobEntity>("key", stream, CancellationToken.None));
    }

    [Fact]
    public static async Task PulseBlobSerializer_ThrowsForEmptyOrCorruptPayloads()
    {
        PulseBlobSerializer serializer = new();

        await using MemoryStream emptyPulse = new();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            async () => await serializer.DeserializeAsync<PulseCheckResult>("key", emptyPulse, CancellationToken.None));

        await using MemoryStream corruptAgent = new("no-separator"u8.ToArray());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            async () => await serializer.DeserializeAsync<PulseAgentCheckResult>("key", corruptAgent, CancellationToken.None));

        await using MemoryStream corruptProto = new([0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]);
        await Assert.ThrowsAsync<OverflowException>(
            async () => await serializer.DeserializeAsync<ArchivedPulseCheckResult>("key", corruptProto, CancellationToken.None));
    }

    [Fact]
    public static void DateTimeOffsetSurrogate_RoundTripsUnixTimeSeconds()
    {
        DateTimeOffset original = new(2026, 12, 23, 14, 30, 45, TimeSpan.Zero);

        DateTimeOffsetSurrogate surrogate = original;
        DateTimeOffset restored = surrogate;

        Assert.Equal(original.ToUnixTimeSeconds(), surrogate.UnixTimeSeconds);
        Assert.Equal(original, restored);
    }

    [Fact]
    public static void PulseSerializerContext_RoundTripsHealthAndStatusApiResponses()
    {
        HealthApiResponse health = new(
            PulseStates.Degraded,
            null,
            [new HealthApiResponseDetail("Database", PulseStates.Healthy)]);

        string healthJson = PulseSerializerContext.Default.HealthApiResponse.Serialize(health);
        Assert.DoesNotContain("\"message\"", healthJson, StringComparison.Ordinal);
        Assert.Contains("\"state\":\"Degraded\"", healthJson, StringComparison.Ordinal);

        HealthApiResponse? restoredHealth = PulseSerializerContext.Default.HealthApiResponse.Deserialize(healthJson);
        Assert.NotNull(restoredHealth);
        Assert.Equal(PulseStates.Degraded, restoredHealth.State);
        Assert.Null(restoredHealth.Message);
        Assert.Single(restoredHealth.Dependencies!);

        StatusApiResponse status = new(
            PulseStates.Healthy,
            new Dictionary<string, StatusApiDetails> { ["cache"] = new(PulseStates.Healthy) },
            null);

        byte[] statusBytes = PulseSerializerContext.Default.StatusApiResponse.SerializeToUtf8Bytes(status);
        StatusApiResponse? restoredStatus = PulseSerializerContext.Default.StatusApiResponse.Deserialize(statusBytes);
        Assert.NotNull(restoredStatus);
        Assert.Equal(PulseStates.Healthy, restoredStatus.Status);
        Assert.NotNull(restoredStatus.Details);
        Assert.Equal(PulseStates.Healthy, restoredStatus.Details["cache"].Status);
        Assert.Null(restoredStatus.Entries);
    }

    [Fact]
    public static void PulseSerializerContext_RoundTripsPolymorphicWebhookEvents()
    {
        WebhookEventBase stateChange = new WebhookEvent(
            "id-1",
            "Core",
            "API",
            new WebhookEventPayload("Healthy", "Unhealthy", 1766448000, 12.5, "Timeout"));
        WebhookEventBase threshold = new ThresholdWebhookEvent("id-2", "Core", "API", 1766448060, 3);

        string stateChangeJson = PulseSerializerContext.Default.WebhookEventBase.Serialize(stateChange);
        string thresholdJson = PulseSerializerContext.Default.WebhookEventBase.Serialize(threshold);

        WebhookEventBase? restoredStateChange = PulseSerializerContext.Default.WebhookEventBase.Deserialize(stateChangeJson);
        WebhookEventBase? restoredThreshold = PulseSerializerContext.Default.WebhookEventBase.Deserialize(thresholdJson);

        WebhookEvent typedStateChange = Assert.IsType<WebhookEvent>(restoredStateChange);
        Assert.Equal("Timeout", typedStateChange.Payload.Reason);

        ThresholdWebhookEvent typedThreshold = Assert.IsType<ThresholdWebhookEvent>(restoredThreshold);
        Assert.Equal(3, typedThreshold.Threshold);
    }

    [Fact]
    public static void PulseSerializerContext_RoundTripsPolymorphicCredentialEntriesAndAdminDtos()
    {
        CredentialEntry apiKeyEntry = new ApiKeyCredentialEntry("cred-1", "X-Api-Key");
        CredentialEntry basicEntry = new BasicCredentialEntry("cred-2", "admin");
        CredentialEntry oauthEntry = new OAuth2CredentialEntry("cred-3", "https://idp.example.com/token", "cid", "read");

        Assert.Equal(apiKeyEntry, PulseSerializerContext.Default.CredentialEntry.Deserialize(PulseSerializerContext.Default.CredentialEntry.Serialize(apiKeyEntry)));
        Assert.Equal(basicEntry, PulseSerializerContext.Default.CredentialEntry.Deserialize(PulseSerializerContext.Default.CredentialEntry.Serialize(basicEntry)));
        Assert.Equal(oauthEntry, PulseSerializerContext.Default.CredentialEntry.Deserialize(PulseSerializerContext.Default.CredentialEntry.Serialize(oauthEntry)));

        ApiKeyCreatedResponse created = new("key-id", "pg_secret");
        string createdJson = PulseSerializerContext.Default.ApiKeyCreatedResponse.Serialize(created);
        Assert.Equal(created, PulseSerializerContext.Default.ApiKeyCreatedResponse.Deserialize(createdJson));

        CheckJob job = new(CheckJobKind.Pulse, "", [new CheckJobTarget("Core", "API")]);
        string jobJson = PulseSerializerContext.Default.CheckJob.Serialize(job);
        CheckJob? restoredJob = PulseSerializerContext.Default.CheckJob.Deserialize(jobJson);
        Assert.NotNull(restoredJob);
        Assert.Equal(CheckJobKind.Pulse, restoredJob.Kind);
        Assert.Single(restoredJob.Targets);
        Assert.Equal("Core", restoredJob.Targets[0].PartitionKey);
    }

    [Fact]
    public static async Task PulseSerializerContext_RoundTripsViaAsyncStreamExtensions()
    {
        UserInfo user = new("u-1", "Ada", "Lovelace", ["Administrator", "ApiKeys"]);
        await using MemoryStream stream = new();

        await PulseSerializerContext.Default.UserInfo.SerializeAsync(stream, user, CancellationToken.None);
        stream.Position = 0;
        UserInfo? restored = await PulseSerializerContext.Default.UserInfo.DeserializeAsync(stream, CancellationToken.None);

        Assert.NotNull(restored);
        Assert.Equal("u-1", restored.Id);
        Assert.Equal("Ada", restored.Firstname);
        Assert.Equal("Lovelace", restored.Lastname);
        Assert.Equal(["Administrator", "ApiKeys"], restored.Roles);
    }

    private sealed class UnsupportedBlobEntity : IBlobEntity
    {
        public string PartitionKey { get; set; } = "";
        public string RowKey { get; set; } = "";
        public object this[string key]
        {
            get => "";
            set
            {
            }
        }
    }
}
