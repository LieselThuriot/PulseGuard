using Azure;
using Azure.Core;
using Azure.Storage.Queues;
using Azure.Storage.Queues.Models;
using Microsoft.Extensions.Logging;

namespace PulseGuard.Tests;

internal sealed class FakeQueueServiceClient(FakeQueueClient queueClient) : QueueServiceClient
{
    public List<string> RequestedQueues { get; } = [];

    public override QueueClient GetQueueClient(string queueName)
    {
        RequestedQueues.Add(queueName);
        return queueClient;
    }
}

internal sealed class FakeQueueClient : QueueClient
{
    private readonly Lock _lock = new();

    public int CreateIfNotExistsCalls { get; private set; }
    public List<(BinaryData Body, TimeSpan? TimeToLive)> SentMessages { get; } = [];
    public List<(string MessageId, string PopReceipt)> DeletedMessages { get; } = [];
    public List<(string MessageId, string PopReceipt, TimeSpan VisibilityTimeout)> UpdatedMessages { get; } = [];

    public Func<TimeSpan?, CancellationToken, Task<Response<QueueMessage?>>>? OnReceiveMessage { get; set; }
    public Func<int?, CancellationToken, Task<Response<QueueMessage[]>>>? OnReceiveMessages { get; set; }
    public Func<string, string, CancellationToken, Task<Response>>? OnDeleteMessage { get; set; }
    public Func<string, string, TimeSpan, CancellationToken, Task<Response<UpdateReceipt>>>? OnUpdateMessage { get; set; }

    public override int MaxPeekableMessages => 32;

    public override Task<Response> CreateIfNotExistsAsync(IDictionary<string, string>? metadata = null, CancellationToken cancellationToken = default)
    {
        CreateIfNotExistsCalls++;
        return Task.FromResult<Response>(new FakeAzureResponse(201));
    }

    public override Task<Response<SendReceipt>> SendMessageAsync(BinaryData message, TimeSpan? visibilityTimeout = null, TimeSpan? timeToLive = null, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            SentMessages.Add((message, timeToLive));
        }

        SendReceipt receipt = QueuesModelFactory.SendReceipt("msg-1", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(5), "pop-1", DateTimeOffset.UtcNow);
        return Task.FromResult(Response.FromValue(receipt, new FakeAzureResponse(201)));
    }

    public override Task<Response<QueueMessage>> ReceiveMessageAsync(TimeSpan? visibilityTimeout = null, CancellationToken cancellationToken = default)
    {
        if (OnReceiveMessage is not null)
        {
            return OnReceiveMessage(visibilityTimeout, cancellationToken)!;
        }

        return Task.FromResult(Response.FromValue<QueueMessage>(null!, new FakeAzureResponse(200)));
    }

    public override Task<Response<QueueMessage[]>> ReceiveMessagesAsync(int? maxMessages = null, TimeSpan? visibilityTimeout = null, CancellationToken cancellationToken = default)
    {
        if (OnReceiveMessages is not null)
        {
            return OnReceiveMessages(maxMessages, cancellationToken);
        }

        return Task.FromResult(Response.FromValue(Array.Empty<QueueMessage>(), new FakeAzureResponse(200)));
    }

    public override Task<Response> DeleteMessageAsync(string messageId, string popReceipt, CancellationToken cancellationToken = default)
    {
        DeletedMessages.Add((messageId, popReceipt));
        if (OnDeleteMessage is not null)
        {
            return OnDeleteMessage(messageId, popReceipt, cancellationToken);
        }

        return Task.FromResult<Response>(new FakeAzureResponse(204));
    }

    public override Task<Response<UpdateReceipt>> UpdateMessageAsync(string messageId, string popReceipt, string? messageText = null, TimeSpan visibilityTimeout = default, CancellationToken cancellationToken = default)
    {
        UpdatedMessages.Add((messageId, popReceipt, visibilityTimeout));
        if (OnUpdateMessage is not null)
        {
            return OnUpdateMessage(messageId, popReceipt, visibilityTimeout, cancellationToken);
        }

        UpdateReceipt receipt = QueuesModelFactory.UpdateReceipt("pop-updated", DateTimeOffset.UtcNow);
        return Task.FromResult(Response.FromValue(receipt, new FakeAzureResponse(204)));
    }
}

internal sealed class FakeAzureResponse(int status, bool isError = false) : Response
{
    public override int Status => status;
    public override string ReasonPhrase => string.Empty;
    public override Stream? ContentStream { get; set; }
    public override string ClientRequestId { get; set; } = string.Empty;
    public override bool IsError => isError;

    public override void Dispose()
    {
    }

    protected override bool ContainsHeader(string name) => false;
    protected override IEnumerable<HttpHeader> EnumerateHeaders() => [];
    protected override bool TryGetHeader(string name, out string value)
    {
        value = string.Empty;
        return false;
    }

    protected override bool TryGetHeaderValues(string name, out IEnumerable<string> values)
    {
        values = [];
        return false;
    }
}

internal sealed record LogEntry(LogLevel Level, EventId EventId, string Message, Exception? Exception);

internal sealed class RecordingLogger<T> : ILogger<T>
{
    private readonly Lock _lock = new();
    private readonly List<LogEntry> _entries = [];

    public IReadOnlyList<LogEntry> Entries
    {
        get
        {
            lock (_lock)
            {
                return [.. _entries];
            }
        }
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (_lock)
        {
            _entries.Add(new LogEntry(logLevel, eventId, formatter(state, exception), exception));
        }
    }
}
