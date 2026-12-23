using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PulseGuard.Models;
using PulseGuard.Services;

namespace PulseGuard.Tests;

public sealed class PulseEventServiceTests
{
    [Fact]
    public static void Listen_ThrowsArgumentNullException_WhenListenerIsNull()
    {
        PulseEventService service = new(NullLogger<PulseEventService>.Instance);

        Assert.Throws<ArgumentNullException>(() => service.Listen(null!));
    }

    [Fact]
    public static void HasListeners_TracksRegistrationsAndDisposals()
    {
        PulseEventService service = new(NullLogger<PulseEventService>.Instance);
        RecordingListener first = new();
        RecordingListener second = new();

        Assert.False(service.HasListeners);

        IDisposable handle1 = service.Listen(first);
        Assert.True(service.HasListeners);

        IDisposable handle2 = service.Listen(second);
        Assert.True(service.HasListeners);

        handle1.Dispose();
        Assert.True(service.HasListeners);

        // Disposing the same handle again is idempotent
        handle1.Dispose();
        Assert.True(service.HasListeners);

        handle2.Dispose();
        Assert.False(service.HasListeners);
    }

    [Fact]
    public static void Notify_DoesNothing_WhenNoListenersRegistered()
    {
        RecordingLogger<PulseEventService> logger = new();
        PulseEventService service = new(logger);

        service.Notify("id-1", "Core", "API", PulseStates.Healthy, DateTimeOffset.UtcNow, 42);

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public static void Notify_FansOutEventInfoToAllRegisteredListeners_AndStopsAfterDisposal()
    {
        PulseEventService service = new(NullLogger<PulseEventService>.Instance);
        RecordingListener first = new();
        RecordingListener second = new();
        DateTimeOffset timestamp = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

        using IDisposable handle1 = service.Listen(first);
        IDisposable handle2 = service.Listen(second);

        service.Notify("sqid-1", "Core", "API", PulseStates.Degraded, timestamp, 150);

        PulseEventInfo expected = new("sqid-1", "Core", "API", PulseStates.Degraded, timestamp, 150);
        Assert.Equal([expected], first.Events);
        Assert.Equal([expected], second.Events);

        handle2.Dispose();
        service.Notify("sqid-2", "Core", "Worker", PulseStates.Healthy, timestamp.AddMinutes(1), 25);

        Assert.Equal(2, first.Events.Count);
        Assert.Single(second.Events);
        Assert.Equal("sqid-2", first.Events[1].Id);
    }

    [Fact]
    public static void Notify_IsolatesThrowingListener_LogsErrorAndNotifiesRemainingListeners()
    {
        RecordingLogger<PulseEventService> logger = new();
        PulseEventService service = new(logger);
        RecordingListener before = new();
        ThrowingListener failing = new(new InvalidOperationException("listener boom"));
        RecordingListener after = new();
        DateTimeOffset timestamp = DateTimeOffset.UtcNow;

        using IDisposable h1 = service.Listen(before);
        using IDisposable h2 = service.Listen(failing);
        using IDisposable h3 = service.Listen(after);

        service.Notify("sqid-err", "Core", "API", PulseStates.Unhealthy, timestamp, 999);

        Assert.Single(before.Events);
        Assert.Single(after.Events);
        LogEntry entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.IsType<InvalidOperationException>(entry.Exception);
    }

    [Fact]
    public static async Task ConcurrentListenNotifyAndDispose_AreThreadSafe()
    {
        RecordingLogger<PulseEventService> logger = new();
        PulseEventService service = new(logger);
        DateTimeOffset timestamp = DateTimeOffset.UtcNow;

        Task[] tasks =
        [
            .. Enumerable.Range(0, 16).Select(worker => Task.Run(() =>
            {
                for (int i = 0; i < 50; i++)
                {
                    RecordingListener listener = new();
                    using IDisposable handle = service.Listen(listener);
                    service.Notify($"id-{worker}-{i}", "Group", "Name", PulseStates.Healthy, timestamp, i);
                }
            })),
        ];

        await Task.WhenAll(tasks);

        Assert.False(service.HasListeners);
        Assert.Empty(logger.Entries);
    }

    private sealed class RecordingListener : IPulseListener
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

    private sealed class ThrowingListener(Exception exception) : IPulseListener
    {
        public void OnPulse(PulseEventInfo pulse) => throw exception;
    }
}
