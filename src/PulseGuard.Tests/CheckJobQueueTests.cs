using Azure;
using Azure.Storage.Queues.Models;
using Microsoft.Extensions.Options;
using PulseGuard.Models;
using PulseGuard.Services;

namespace PulseGuard.Tests;

public sealed class CheckJobQueueTests
{
    [Fact]
    public static void Constructor_RequestsCheckJobsQueue()
    {
        FakeQueueClient queueClient = new();
        FakeQueueServiceClient serviceClient = new(queueClient);

        _ = new CheckJobQueue(serviceClient, Options.Create(new PulseOptions()));

        Assert.Equal(["checkjobs"], serviceClient.RequestedQueues);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public static async Task InitializeAsync_RespectsCreateStorageIfNotExists(bool createIfNotExists, int expectedCalls)
    {
        FakeQueueClient queueClient = new();
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(new PulseOptions { CreateStorageIfNotExists = createIfNotExists }));

        await queue.InitializeAsync(CancellationToken.None);

        Assert.Equal(expectedCalls, queueClient.CreateIfNotExistsCalls);
    }

    [Fact]
    public static async Task SendAsync_SerializesPulseAndAgentJobsWithTimeToLive()
    {
        FakeQueueClient queueClient = new();
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(new PulseOptions()));
        CheckJob pulseJob = new(CheckJobKind.Pulse, "", [new CheckJobTarget("Core", "API")]);
        CheckJob agentJob = new(CheckJobKind.Agent, "ApplicationInsights", [new CheckJobTarget("sqid-1", "ApplicationInsights"), new CheckJobTarget("sqid-2", "ApplicationInsights")]);
        TimeSpan ttl = TimeSpan.FromMinutes(5);

        await queue.SendAsync(pulseJob, ttl, CancellationToken.None);
        await queue.SendAsync(agentJob, ttl, CancellationToken.None);

        Assert.Equal(2, queueClient.SentMessages.Count);
        Assert.Equal(ttl, queueClient.SentMessages[0].TimeToLive);
        Assert.Equal(ttl, queueClient.SentMessages[1].TimeToLive);

        CheckJob? deserializedPulse = PulseSerializerContext.Default.CheckJob.Deserialize(queueClient.SentMessages[0].Body);
        Assert.NotNull(deserializedPulse);
        Assert.Equal(CheckJobKind.Pulse, deserializedPulse.Kind);
        Assert.Equal("", deserializedPulse.AgentType);
        Assert.Equal([new CheckJobTarget("Core", "API")], deserializedPulse.Targets);

        CheckJob? deserializedAgent = PulseSerializerContext.Default.CheckJob.Deserialize(queueClient.SentMessages[1].Body);
        Assert.NotNull(deserializedAgent);
        Assert.Equal(CheckJobKind.Agent, deserializedAgent.Kind);
        Assert.Equal("ApplicationInsights", deserializedAgent.AgentType);
        Assert.Equal(2, deserializedAgent.Targets.Count);
        Assert.Equal("sqid-2", deserializedAgent.Targets[1].PartitionKey);
    }

    [Fact]
    public static async Task ReceiveAsync_ReturnsNull_WhenQueueIsEmpty()
    {
        FakeQueueClient queueClient = new();
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(new PulseOptions()));

        CheckJobMessage? received = await queue.ReceiveAsync(TimeSpan.FromMinutes(5), CancellationToken.None);

        Assert.Null(received);
    }

    [Fact]
    public static async Task ReceiveAsync_DeserializesValidCheckJobMessage()
    {
        CheckJob original = new(CheckJobKind.Agent, "DevOpsDeployment", [new CheckJobTarget("sqid-1", "DevOpsDeployment")]);
        BinaryData payload = new(PulseSerializerContext.Default.CheckJob.SerializeToUtf8Bytes(original));
        QueueMessage queueMessage = QueuesModelFactory.QueueMessage("id-42", "pop-42", payload, 1);
        TimeSpan? capturedVisibility = null;

        FakeQueueClient queueClient = new()
        {
            OnReceiveMessage = (visibility, _) =>
            {
                capturedVisibility = visibility;
                return Task.FromResult(Response.FromValue<QueueMessage?>(queueMessage, new FakeAzureResponse(200)));
            }
        };
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(new PulseOptions()));

        CheckJobMessage? received = await queue.ReceiveAsync(TimeSpan.FromMinutes(3), CancellationToken.None);

        Assert.Equal(TimeSpan.FromMinutes(3), capturedVisibility);
        Assert.NotNull(received);
        Assert.Equal("id-42", received.Value.MessageId);
        Assert.Equal("pop-42", received.Value.PopReceipt);
        Assert.NotNull(received.Value.Job);
        Assert.Equal(CheckJobKind.Agent, received.Value.Job.Kind);
        Assert.Equal("DevOpsDeployment", received.Value.Job.AgentType);
        Assert.Equal([new CheckJobTarget("sqid-1", "DevOpsDeployment")], received.Value.Job.Targets);
    }

    [Fact]
    public static async Task ReceiveAsync_ReturnsMessageWithNullJob_WhenPayloadIsCorrupt()
    {
        QueueMessage corrupt = QueuesModelFactory.QueueMessage("id-bad", "pop-bad", BinaryData.FromString("{not valid json"), 1);
        FakeQueueClient queueClient = new()
        {
            OnReceiveMessage = (_, _) => Task.FromResult(Response.FromValue<QueueMessage?>(corrupt, new FakeAzureResponse(200)))
        };
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(new PulseOptions()));

        CheckJobMessage? received = await queue.ReceiveAsync(TimeSpan.FromMinutes(1), CancellationToken.None);

        Assert.NotNull(received);
        Assert.Equal("id-bad", received.Value.MessageId);
        Assert.Equal("pop-bad", received.Value.PopReceipt);
        Assert.Null(received.Value.Job);
    }

    [Fact]
    public static async Task DeleteAsync_DeletesMessageByIdAndPopReceipt()
    {
        FakeQueueClient queueClient = new();
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(new PulseOptions()));

        await queue.DeleteAsync(new CheckJobMessage("m-1", "p-1", null));

        Assert.Equal([("m-1", "p-1")], queueClient.DeletedMessages);
    }

    [Fact]
    public static async Task ReleaseAsync_UpdatesMessageVisibilityTimeoutToZero()
    {
        FakeQueueClient queueClient = new();
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(new PulseOptions()));

        await queue.ReleaseAsync(new CheckJobMessage("m-2", "p-2", null));

        Assert.Equal([("m-2", "p-2", TimeSpan.Zero)], queueClient.UpdatedMessages);
    }
}
