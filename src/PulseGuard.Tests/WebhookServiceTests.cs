using Azure;
using Azure.Storage.Queues.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PulseGuard.Entities;
using PulseGuard.Models;
using PulseGuard.Services;

namespace PulseGuard.Tests;

public sealed class WebhookServiceTests
{
    [Fact]
    public static void Constructor_RequestsWebhooksQueue()
    {
        FakeQueueClient queueClient = new();
        FakeQueueServiceClient serviceClient = new(queueClient);

        _ = new WebhookService(serviceClient, Options.Create(new PulseOptions()), NullLogger<WebhookService>.Instance);

        Assert.Equal(["webhooks"], serviceClient.RequestedQueues);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public static async Task InitializeAsync_RespectsCreateStorageIfNotExists(bool createIfNotExists, int expectedCalls)
    {
        FakeQueueClient queueClient = new();
        WebhookService service = new(
            new FakeQueueServiceClient(queueClient),
            Options.Create(new PulseOptions { CreateStorageIfNotExists = createIfNotExists }),
            NullLogger<WebhookService>.Instance);

        await service.InitializeAsync(CancellationToken.None);

        Assert.Equal(expectedCalls, queueClient.CreateIfNotExistsCalls);
    }

    [Fact]
    public static async Task PostAsync_StateChange_SerializesWebhookEventWithDurationAndStates()
    {
        FakeQueueClient queueClient = new();
        WebhookService service = new(new FakeQueueServiceClient(queueClient), Options.Create(new PulseOptions()), NullLogger<WebhookService>.Instance);
        DateTimeOffset oldCreated = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset oldUpdated = oldCreated.AddMinutes(12.5);
        DateTimeOffset newCreated = new(2026, 12, 23, 10, 15, 0, TimeSpan.Zero);

        Pulse oldPulse = new()
        {
            Sqid = "sqid-1",
            State = PulseStates.Healthy,
            CreationTimestamp = oldCreated,
            LastUpdatedTimestamp = oldUpdated,
        };
        Pulse newPulse = new()
        {
            Sqid = "sqid-1",
            State = PulseStates.Unhealthy,
            CreationTimestamp = newCreated,
            Message = "500 Internal Server Error",
        };
        PulseConfiguration config = new() { Group = "Core", Name = "Orders" };

        await service.PostAsync(oldPulse, newPulse, config, CancellationToken.None);

        (BinaryData body, _) = Assert.Single(queueClient.SentMessages);
        WebhookEventBase? deserialized = PulseSerializerContext.Default.WebhookEventBase.Deserialize(body);
        WebhookEvent stateEvent = Assert.IsType<WebhookEvent>(deserialized);
        Assert.Equal("sqid-1", stateEvent.Id);
        Assert.Equal("Core", stateEvent.Group);
        Assert.Equal("Orders", stateEvent.Name);
        Assert.Equal("Healthy", stateEvent.Payload.OldState);
        Assert.Equal("Unhealthy", stateEvent.Payload.NewState);
        Assert.Equal(newCreated.ToUnixTimeSeconds(), stateEvent.Payload.Timestamp);
        Assert.Equal(12.5, stateEvent.Payload.Duration);
        Assert.Equal("500 Internal Server Error", stateEvent.Payload.Reason);
    }

    [Fact]
    public static async Task PostAsync_ThresholdBreach_SerializesThresholdWebhookEvent()
    {
        FakeQueueClient queueClient = new();
        WebhookService service = new(new FakeQueueServiceClient(queueClient), Options.Create(new PulseOptions()), NullLogger<WebhookService>.Instance);
        DateTimeOffset since = new(2026, 12, 23, 11, 30, 0, TimeSpan.Zero);
        Pulse pulse = new() { Sqid = "sqid-2" };
        PulseConfiguration config = new() { Group = "Payments", Name = "Gateway" };

        await service.PostAsync(pulse, since, 15, config, CancellationToken.None);

        (BinaryData body, _) = Assert.Single(queueClient.SentMessages);
        WebhookEventBase? deserialized = PulseSerializerContext.Default.WebhookEventBase.Deserialize(body);
        ThresholdWebhookEvent thresholdEvent = Assert.IsType<ThresholdWebhookEvent>(deserialized);
        Assert.Equal("sqid-2", thresholdEvent.Id);
        Assert.Equal("Payments", thresholdEvent.Group);
        Assert.Equal("Gateway", thresholdEvent.Name);
        Assert.Equal(since.ToUnixTimeSeconds(), thresholdEvent.Timestamp);
        Assert.Equal(15, thresholdEvent.Threshold);
    }

    [Fact]
    public static async Task ReceiveMessagesAsync_DrainsBatchesAndHandlesCorruptPayloads()
    {
        WebhookEventBase stateEvent = new WebhookEvent("id-1", "Core", "API", new WebhookEventPayload("Healthy", "Degraded", 1000, 5.0, "Slow"));
        WebhookEventBase thresholdEvent = new ThresholdWebhookEvent("id-2", "Core", "API", 2000, 10);

        QueueMessage[] batch1 =
        [
            QueuesModelFactory.QueueMessage("m-1", "p-1", new BinaryData(PulseSerializerContext.Default.WebhookEventBase.SerializeToUtf8Bytes(stateEvent)), 1),
            QueuesModelFactory.QueueMessage("m-bad", "p-bad", BinaryData.FromString("not-json"), 1),
        ];
        QueueMessage[] batch2 =
        [
            QueuesModelFactory.QueueMessage("m-2", "p-2", new BinaryData(PulseSerializerContext.Default.WebhookEventBase.SerializeToUtf8Bytes(thresholdEvent)), 1),
        ];

        int callCount = 0;
        FakeQueueClient queueClient = new()
        {
            OnReceiveMessages = (_, _) =>
            {
                callCount++;
                QueueMessage[] batch = callCount switch
                {
                    1 => batch1,
                    2 => batch2,
                    _ => [],
                };
                return Task.FromResult(Response.FromValue(batch, new FakeAzureResponse(200)));
            }
        };

        RecordingLogger<WebhookService> logger = new();
        WebhookService service = new(new FakeQueueServiceClient(queueClient), Options.Create(new PulseOptions()), logger);

        List<WebhookEventMessage> received = [];
        await foreach (WebhookEventMessage msg in service.ReceiveMessagesAsync(CancellationToken.None))
        {
            received.Add(msg);
        }

        Assert.Equal(3, callCount);
        Assert.Equal(3, received.Count);
        Assert.Equal("m-1", received[0].Id);
        Assert.IsType<WebhookEvent>(received[0].WebhookEvent);
        Assert.Equal("m-bad", received[1].Id);
        Assert.Null(received[1].WebhookEvent);
        Assert.Equal("m-2", received[2].Id);
        Assert.IsType<ThresholdWebhookEvent>(received[2].WebhookEvent);
        Assert.Single(logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public static async Task ReceiveMessagesAsync_StopsImmediately_WhenTokenIsCancelled()
    {
        int calls = 0;
        FakeQueueClient queueClient = new()
        {
            OnReceiveMessages = (_, _) =>
            {
                calls++;
                return Task.FromResult(Response.FromValue(Array.Empty<QueueMessage>(), new FakeAzureResponse(200)));
            }
        };
        WebhookService service = new(new FakeQueueServiceClient(queueClient), Options.Create(new PulseOptions()), NullLogger<WebhookService>.Instance);
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        List<WebhookEventMessage> received = [];
        await foreach (WebhookEventMessage msg in service.ReceiveMessagesAsync(cts.Token))
        {
            received.Add(msg);
        }

        Assert.Empty(received);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(204, false, true)]
    [InlineData(404, true, false)]
    public static async Task DeleteMessageAsync_ReturnsNegatedIsError(int status, bool isError, bool expected)
    {
        FakeQueueClient queueClient = new()
        {
            OnDeleteMessage = (_, _, _) => Task.FromResult<Response>(new FakeAzureResponse(status, isError))
        };
        WebhookService service = new(new FakeQueueServiceClient(queueClient), Options.Create(new PulseOptions()), NullLogger<WebhookService>.Instance);

        bool deleted = await service.DeleteMessageAsync(new WebhookEventMessage("m-9", "p-9", null));

        Assert.Equal(expected, deleted);
        Assert.Equal([("m-9", "p-9")], queueClient.DeletedMessages);
    }
}
