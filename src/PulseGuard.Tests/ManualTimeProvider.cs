namespace PulseGuard.Tests;

internal sealed class ManualTimeProvider(DateTimeOffset? startUtc = null) : TimeProvider
{
    private readonly Lock _lock = new();
    private readonly List<ManualTimer> _timers = [];
    private readonly List<TimerWaiter> _waiters = [];

    private DateTimeOffset _utcNow = (startUtc ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)).ToUniversalTime();

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock)
        {
            return _utcNow;
        }
    }

    public override long GetTimestamp()
    {
        lock (_lock)
        {
            return _utcNow.UtcTicks;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);
        ValidateTimerArguments(dueTime, period);

        ManualTimer timer = new(this, callback, state);
        List<TaskCompletionSource>? completedWaiters = null;
        bool fireImmediately = false;

        lock (_lock)
        {
            _timers.Add(timer);
            fireImmediately = timer.ScheduleLocked(_utcNow, dueTime, period);
            completedWaiters = CollectSatisfiedWaitersLocked();
        }

        SignalWaiters(completedWaiters);

        if (fireImmediately)
        {
            ThreadPool.UnsafeQueueUserWorkItem(static t => t.InvokeCallback(), timer, preferLocal: false);
        }

        return timer;
    }

    public void Advance(TimeSpan delta)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delta, TimeSpan.Zero);

        DateTimeOffset target;
        lock (_lock)
        {
            target = _utcNow + delta;
        }

        while (true)
        {
            List<ManualTimer> dueTimers;

            lock (_lock)
            {
                DateTimeOffset? nextDue = null;
                foreach (ManualTimer timer in _timers)
                {
                    if (!timer.IsDisposed && timer.DueAt is DateTimeOffset dueAt && dueAt <= target)
                    {
                        if (nextDue is null || dueAt < nextDue.Value)
                        {
                            nextDue = dueAt;
                        }
                    }
                }

                if (nextDue is null)
                {
                    _utcNow = target;
                    break;
                }

                _utcNow = nextDue.Value;
                dueTimers = [];

                foreach (ManualTimer timer in _timers)
                {
                    if (!timer.IsDisposed && timer.DueAt is DateTimeOffset dueAt && dueAt <= _utcNow)
                    {
                        timer.RescheduleAfterFireLocked(_utcNow);
                        dueTimers.Add(timer);
                    }
                }
            }

            foreach (ManualTimer timer in dueTimers)
            {
                timer.InvokeCallback();
            }
        }
    }

    public async Task WaitForTimerCountAsync(int minCount, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minCount);

        TimerWaiter waiter;
        lock (_lock)
        {
            if (GetActiveTimerCountLocked() >= minCount)
            {
                return;
            }

            waiter = new TimerWaiter(minCount, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            _waiters.Add(waiter);
        }

        await using CancellationTokenRegistration registration = cancellationToken.Register(
            static state =>
            {
                (ManualTimeProvider provider, TimerWaiter pending, CancellationToken ct) = ((ManualTimeProvider, TimerWaiter, CancellationToken))state!;
                lock (provider._lock)
                {
                    provider._waiters.Remove(pending);
                }

                pending.Completion.TrySetCanceled(ct);
            },
            (this, waiter, cancellationToken));

        await waiter.Completion.Task;
    }

    private bool ChangeTimer(ManualTimer timer, TimeSpan dueTime, TimeSpan period)
    {
        ValidateTimerArguments(dueTime, period);

        List<TaskCompletionSource>? completedWaiters = null;
        bool fireImmediately = false;

        lock (_lock)
        {
            if (timer.IsDisposed)
            {
                return false;
            }

            fireImmediately = timer.ScheduleLocked(_utcNow, dueTime, period);
            completedWaiters = CollectSatisfiedWaitersLocked();
        }

        SignalWaiters(completedWaiters);

        if (fireImmediately)
        {
            ThreadPool.UnsafeQueueUserWorkItem(static t => t.InvokeCallback(), timer, preferLocal: false);
        }

        return true;
    }

    private void DisposeTimer(ManualTimer timer)
    {
        lock (_lock)
        {
            if (timer.IsDisposed)
            {
                return;
            }

            timer.DisposeLocked();
            _timers.Remove(timer);
        }
    }

    private int GetActiveTimerCountLocked()
    {
        int count = 0;
        foreach (ManualTimer timer in _timers)
        {
            if (!timer.IsDisposed && timer.DueAt.HasValue)
            {
                count++;
            }
        }

        return count;
    }

    private List<TaskCompletionSource>? CollectSatisfiedWaitersLocked()
    {
        if (_waiters.Count is 0)
        {
            return null;
        }

        int activeCount = GetActiveTimerCountLocked();
        List<TaskCompletionSource>? satisfied = null;

        for (int i = _waiters.Count - 1; i >= 0; i--)
        {
            if (activeCount >= _waiters[i].MinCount)
            {
                satisfied ??= [];
                satisfied.Add(_waiters[i].Completion);
                _waiters.RemoveAt(i);
            }
        }

        return satisfied;
    }

    private static void SignalWaiters(List<TaskCompletionSource>? waiters)
    {
        if (waiters is null)
        {
            return;
        }

        foreach (TaskCompletionSource completion in waiters)
        {
            completion.TrySetResult();
        }
    }

    private static void ValidateTimerArguments(TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime != Timeout.InfiniteTimeSpan && dueTime < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(dueTime));
        }

        if (period != Timeout.InfiniteTimeSpan && period < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(period));
        }
    }

    private sealed record TimerWaiter(int MinCount, TaskCompletionSource Completion);

    private sealed class ManualTimer(ManualTimeProvider provider, TimerCallback callback, object? state) : ITimer
    {
        public bool IsDisposed { get; private set; }
        public DateTimeOffset? DueAt { get; private set; }
        private TimeSpan _period = Timeout.InfiniteTimeSpan;

        public bool ScheduleLocked(DateTimeOffset now, TimeSpan dueTime, TimeSpan period)
        {
            _period = period;

            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                DueAt = null;
                return false;
            }

            if (dueTime == TimeSpan.Zero)
            {
                DueAt = period != Timeout.InfiniteTimeSpan && period > TimeSpan.Zero
                    ? now + period
                    : null;
                return true;
            }

            DueAt = now + dueTime;
            return false;
        }

        public void RescheduleAfterFireLocked(DateTimeOffset now)
        {
            DueAt = _period != Timeout.InfiniteTimeSpan && _period > TimeSpan.Zero
                ? now + _period
                : null;
        }

        public void DisposeLocked()
        {
            IsDisposed = true;
            DueAt = null;
            _period = Timeout.InfiniteTimeSpan;
        }

        public void InvokeCallback()
        {
            lock (provider._lock)
            {
                if (IsDisposed)
                {
                    return;
                }
            }

            callback(state);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => provider.ChangeTimer(this, dueTime, period);

        public void Dispose() => provider.DisposeTimer(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
