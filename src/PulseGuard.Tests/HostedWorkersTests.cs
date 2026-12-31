using Azure;
using Azure.Storage.Queues.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PulseGuard.Models;
using PulseGuard.Services;
using PulseGuard.Services.Hosted;

namespace PulseGuard.Tests;

public sealed class HostedWorkersTests
{
    private static readonly TimeSpan s_waitTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public static async Task CheckWorkerHostedService_DeletesMessage_WhenJobIsNull()
    {
        TaskCompletionSource deleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int receiveCalls = 0;
        FakeQueueClient queueClient = new()
        {
            OnReceiveMessage = (_, _) =>
            {
                if (Interlocked.Increment(ref receiveCalls) == 1)
                {
                    QueueMessage nullJobMessage = QueuesModelFactory.QueueMessage("m-null", "p-null", BinaryData.FromString("null"), 1);
                    return Task.FromResult(Response.FromValue<QueueMessage?>(nullJobMessage, new FakeAzureResponse(200)));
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
        bool scopeCreated = false;
        StubServiceProvider services = new(() =>
        {
            scopeCreated = true;
            throw new InvalidOperationException("Should not create scope for null job");
        });
        ManualTimeProvider timeProvider = new();
        using CheckWorkerHostedService worker = new(queue, services, Options.Create(options), NullLogger<CheckWorkerHostedService>.Instance, timeProvider);

        await worker.StartAsync(CancellationToken.None);
        await deleted.Task.WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        await worker.StopAsync(CancellationToken.None);

        Assert.False(scopeCreated);
        Assert.Equal([("m-null", "p-null")], queueClient.DeletedMessages);
        Assert.Empty(queueClient.UpdatedMessages);
    }

    [Fact]
    public static async Task CheckWorkerHostedService_ReleasesMessage_WhenStoppingTokenIsCancelled()
    {
        TaskCompletionSource scopeEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim allowScopeExit = new(false);
        TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int receiveCalls = 0;
        CheckJob job = new(CheckJobKind.Pulse, "", [new CheckJobTarget("Core", "API")]);

        FakeQueueClient queueClient = new()
        {
            OnReceiveMessage = (_, _) =>
            {
                if (Interlocked.Increment(ref receiveCalls) == 1)
                {
                    QueueMessage msg = CreateCheckJobMessage("m-rel", "p-rel", job);
                    return Task.FromResult(Response.FromValue<QueueMessage?>(msg, new FakeAzureResponse(200)));
                }

                return Task.FromResult(Response.FromValue<QueueMessage?>(null, new FakeAzureResponse(200)));
            },
            OnUpdateMessage = (_, _, _, _) =>
            {
                released.TrySetResult();
                UpdateReceipt receipt = QueuesModelFactory.UpdateReceipt("pop-updated", DateTimeOffset.UtcNow);
                return Task.FromResult(Response.FromValue(receipt, new FakeAzureResponse(204)));
            }
        };

        PulseOptions options = new() { Interval = 5, QueuePollingSeconds = 60, SimultaneousPulses = 2 };
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(options));
        StubServiceProvider services = new(() =>
        {
            scopeEntered.TrySetResult();
            allowScopeExit.Wait(s_waitTimeout);
            throw new OperationCanceledException();
        });
        ManualTimeProvider timeProvider = new();
        using CheckWorkerHostedService worker = new(queue, services, Options.Create(options), NullLogger<CheckWorkerHostedService>.Instance, timeProvider);

        await worker.StartAsync(CancellationToken.None);
        await scopeEntered.Task.WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        await worker.StopAsync(CancellationToken.None);
        allowScopeExit.Set();
        await released.Task.WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);

        Assert.Empty(queueClient.DeletedMessages);
        Assert.Equal([("m-rel", "p-rel", TimeSpan.Zero)], queueClient.UpdatedMessages);
    }

    [Fact]
    public static async Task CheckWorkerHostedService_SwallowsAndLogs_WhenReleaseFails()
    {
        TaskCompletionSource scopeEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim allowScopeExit = new(false);
        int receiveCalls = 0;
        CheckJob job = new(CheckJobKind.Pulse, "", [new CheckJobTarget("Core", "API")]);

        FakeQueueClient queueClient = new()
        {
            OnReceiveMessage = (_, _) =>
            {
                if (Interlocked.Increment(ref receiveCalls) == 1)
                {
                    QueueMessage msg = CreateCheckJobMessage("m-rel-err", "p-rel-err", job);
                    return Task.FromResult(Response.FromValue<QueueMessage?>(msg, new FakeAzureResponse(200)));
                }

                return Task.FromResult(Response.FromValue<QueueMessage?>(null, new FakeAzureResponse(200)));
            },
            OnUpdateMessage = (_, _, _, _) => Task.FromException<Response<UpdateReceipt>>(new InvalidOperationException("release failed"))
        };

        PulseOptions options = new() { Interval = 5, QueuePollingSeconds = 60, SimultaneousPulses = 2 };
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(options));
        StubServiceProvider services = new(() =>
        {
            scopeEntered.TrySetResult();
            allowScopeExit.Wait(s_waitTimeout);
            throw new OperationCanceledException();
        });
        SignalingLogger<CheckWorkerHostedService> logger = new();
        Task errorLogged = logger.WaitForCountAsync(LogLevel.Error, 1);
        ManualTimeProvider timeProvider = new();
        using CheckWorkerHostedService worker = new(queue, services, Options.Create(options), logger, timeProvider);

        await worker.StartAsync(CancellationToken.None);
        await scopeEntered.Task.WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        await worker.StopAsync(CancellationToken.None);
        allowScopeExit.Set();
        await errorLogged.WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);

        Assert.Single(logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public static async Task CheckWorkerHostedService_DeletesMessage_WhenJobTimesOutWithoutShutdown()
    {
        TaskCompletionSource deleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int receiveCalls = 0;
        CheckJob job = new(CheckJobKind.Pulse, "", [new CheckJobTarget("Core", "API")]);

        FakeQueueClient queueClient = new()
        {
            OnReceiveMessage = (_, _) =>
            {
                if (Interlocked.Increment(ref receiveCalls) == 1)
                {
                    QueueMessage msg = CreateCheckJobMessage("m-exp", "p-exp", job);
                    return Task.FromResult(Response.FromValue<QueueMessage?>(msg, new FakeAzureResponse(200)));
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
        StubServiceProvider services = new(() => throw new OperationCanceledException("interval exceeded"));
        SignalingLogger<CheckWorkerHostedService> logger = new();
        ManualTimeProvider timeProvider = new();
        using CheckWorkerHostedService worker = new(queue, services, Options.Create(options), logger, timeProvider);

        await worker.StartAsync(CancellationToken.None);
        await deleted.Task.WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal([("m-exp", "p-exp")], queueClient.DeletedMessages);
        Assert.Empty(queueClient.UpdatedMessages);
        Assert.Single(logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public static async Task CheckWorkerHostedService_SwallowsAndLogs_WhenExpiredDeleteFails()
    {
        int receiveCalls = 0;
        CheckJob job = new(CheckJobKind.Pulse, "", [new CheckJobTarget("Core", "API")]);

        FakeQueueClient queueClient = new()
        {
            OnReceiveMessage = (_, _) =>
            {
                if (Interlocked.Increment(ref receiveCalls) == 1)
                {
                    QueueMessage msg = CreateCheckJobMessage("m-exp-err", "p-exp-err", job);
                    return Task.FromResult(Response.FromValue<QueueMessage?>(msg, new FakeAzureResponse(200)));
                }

                return Task.FromResult(Response.FromValue<QueueMessage?>(null, new FakeAzureResponse(200)));
            },
            OnDeleteMessage = (_, _, _) => Task.FromException<Response>(new InvalidOperationException("delete failed"))
        };

        PulseOptions options = new() { Interval = 5, QueuePollingSeconds = 60, SimultaneousPulses = 2 };
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(options));
        StubServiceProvider services = new(() => throw new OperationCanceledException("interval exceeded"));
        SignalingLogger<CheckWorkerHostedService> logger = new();
        Task twoErrorsLogged = logger.WaitForCountAsync(LogLevel.Error, 2);
        ManualTimeProvider timeProvider = new();
        using CheckWorkerHostedService worker = new(queue, services, Options.Create(options), logger, timeProvider);

        await worker.StartAsync(CancellationToken.None);
        await twoErrorsLogged.WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal(2, logger.Entries.Count(e => e.Level == LogLevel.Error));
    }

    [Fact]
    public static async Task CheckWorkerHostedService_LeavesMessageHidden_WhenExecutionFails()
    {
        int receiveCalls = 0;
        CheckJob job = new(CheckJobKind.Pulse, "", [new CheckJobTarget("Core", "API")]);

        FakeQueueClient queueClient = new()
        {
            OnReceiveMessage = (_, _) =>
            {
                if (Interlocked.Increment(ref receiveCalls) == 1)
                {
                    QueueMessage msg = CreateCheckJobMessage("m-fail", "p-fail", job);
                    return Task.FromResult(Response.FromValue<QueueMessage?>(msg, new FakeAzureResponse(200)));
                }

                return Task.FromResult(Response.FromValue<QueueMessage?>(null, new FakeAzureResponse(200)));
            }
        };

        PulseOptions options = new() { Interval = 5, QueuePollingSeconds = 60, SimultaneousPulses = 2 };
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(options));
        StubServiceProvider services = new(() => throw new InvalidOperationException("boom"));
        SignalingLogger<CheckWorkerHostedService> logger = new();
        Task errorLogged = logger.WaitForCountAsync(LogLevel.Error, 1);
        ManualTimeProvider timeProvider = new();
        using CheckWorkerHostedService worker = new(queue, services, Options.Create(options), logger, timeProvider);

        await worker.StartAsync(CancellationToken.None);
        await errorLogged.WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        await worker.StopAsync(CancellationToken.None);

        Assert.Empty(queueClient.DeletedMessages);
        Assert.Empty(queueClient.UpdatedMessages);
        Assert.Single(logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public static async Task CheckWorkerHostedService_StartAndStop_InitializesQueueAndProcessesCorruptMessage()
    {
        TaskCompletionSource deleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int receiveCalls = 0;
        FakeQueueClient queueClient = new()
        {
            OnReceiveMessage = (_, _) =>
            {
                int call = Interlocked.Increment(ref receiveCalls);
                if (call == 1)
                {
                    return Task.FromException<Response<QueueMessage?>>(new InvalidOperationException("transient receive error"));
                }

                if (call == 2)
                {
                    QueueMessage corrupt = QueuesModelFactory.QueueMessage("m-loop", "p-loop", BinaryData.FromString("bad"), 1);
                    return Task.FromResult(Response.FromValue<QueueMessage?>(corrupt, new FakeAzureResponse(200)));
                }

                return Task.FromResult(Response.FromValue<QueueMessage?>(null, new FakeAzureResponse(200)));
            },
            OnDeleteMessage = (_, _, _) =>
            {
                deleted.TrySetResult();
                return Task.FromResult<Response>(new FakeAzureResponse(204));
            }
        };

        PulseOptions options = new()
        {
            CreateStorageIfNotExists = true,
            Interval = 5,
            QueuePollingSeconds = 1,
            SimultaneousPulses = 2,
        };
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(options));
        RecordingLogger<CheckWorkerHostedService> logger = new();
        ManualTimeProvider timeProvider = new();
        using CheckWorkerHostedService worker = new(queue, new StubServiceProvider(() => throw new InvalidOperationException()), Options.Create(options), logger, timeProvider);

        await worker.StartAsync(CancellationToken.None);
        await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        await deleted.Task.WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal(1, queueClient.CreateIfNotExistsCalls);
        Assert.Contains(queueClient.DeletedMessages, d => d == ("m-loop", "p-loop"));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public static async Task WebhookHostedService_StartAndStop_InitializesQueueAndStopsCleanly()
    {
        FakeQueueClient queueClient = new();
        PulseOptions options = new() { CreateStorageIfNotExists = true, QueuePollingSeconds = 5 };
        IOptions<PulseOptions> wrappedOptions = Options.Create(options);
        WebhookService webhookService = new(new FakeQueueServiceClient(queueClient), wrappedOptions, NullLogger<WebhookService>.Instance);
        ManualTimeProvider timeProvider = new();
        using WebhookHostedService service = new(
            webhookService,
            null!,
            null!,
            null!,
            wrappedOptions,
            NullLogger<WebhookHostedService>.Instance,
            timeProvider);

        await service.StartAsync(CancellationToken.None);
        await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        timeProvider.Advance(TimeSpan.FromSeconds(5));
        await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(1, queueClient.CreateIfNotExistsCalls);
    }

    [Fact]
    public static async Task PulseHostedService_StartAndStop_InitializesQueueAndStopsCleanly()
    {
        FakeQueueClient queueClient = new();
        PulseOptions options = new() { CreateStorageIfNotExists = true, Interval = 5 };
        CheckJobQueue queue = new(new FakeQueueServiceClient(queueClient), Options.Create(options));
        ManualTimeProvider timeProvider = new();
        using PulseHostedService service = new(
            new StubServiceProvider(() => throw new InvalidOperationException()),
            queue,
            new StaticOptionsMonitor<PulseOptions>(options),
            NullLogger<PulseHostedService>.Instance,
            timeProvider);

        await service.StartAsync(CancellationToken.None);
        await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(1, queueClient.CreateIfNotExistsCalls);
    }

    [Fact]
    public static async Task PulseEventRefreshHostedService_StartAndStop_StopsCleanlyOnCancellation()
    {
        PulseEventService eventService = new(NullLogger<PulseEventService>.Instance);
        ManualTimeProvider timeProvider = new();
        using PulseEventRefreshHostedService service = new(null!, eventService, NullLogger<PulseEventRefreshHostedService>.Instance, timeProvider);

        await service.StartAsync(CancellationToken.None);
        await timeProvider.WaitForTimerCountAsync(1, TestContext.Current.CancellationToken).WaitAsync(s_waitTimeout, TestContext.Current.CancellationToken);
        await service.StopAsync(CancellationToken.None);

        Assert.False(eventService.HasListeners);
    }

    private static QueueMessage CreateCheckJobMessage(string messageId, string popReceipt, CheckJob job)
    {
        string json = PulseSerializerContext.Default.CheckJob.Serialize(job);
        return QueuesModelFactory.QueueMessage(messageId, popReceipt, BinaryData.FromString(json), 1);
    }

    private sealed class SignalingLogger<T> : ILogger<T>
    {
        private readonly Lock _lock = new();
        private readonly List<LogEntry> _entries = [];
        private readonly List<(LogLevel Level, int MinCount, TaskCompletionSource Completion)> _waiters = [];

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

        public Task WaitForCountAsync(LogLevel level, int minCount)
        {
            lock (_lock)
            {
                if (_entries.Count(e => e.Level == level) >= minCount)
                {
                    return Task.CompletedTask;
                }

                TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiters.Add((level, minCount, tcs));
                return tcs.Task;
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            List<TaskCompletionSource>? satisfied = null;
            lock (_lock)
            {
                _entries.Add(new LogEntry(logLevel, eventId, formatter(state, exception), exception));
                for (int i = _waiters.Count - 1; i >= 0; i--)
                {
                    if (_entries.Count(e => e.Level == _waiters[i].Level) >= _waiters[i].MinCount)
                    {
                        satisfied ??= [];
                        satisfied.Add(_waiters[i].Completion);
                        _waiters.RemoveAt(i);
                    }
                }
            }

            if (satisfied is not null)
            {
                foreach (TaskCompletionSource completion in satisfied)
                {
                    completion.TrySetResult();
                }
            }
        }
    }

    private sealed class StubServiceProvider(Func<IServiceScope> scopeFactory) : IServiceProvider, IServiceScopeFactory
    {
        public object? GetService(Type serviceType) => serviceType == typeof(IServiceScopeFactory) ? this : null;

        public IServiceScope CreateScope() => scopeFactory();
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;

        public T Get(string? name) => value;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
