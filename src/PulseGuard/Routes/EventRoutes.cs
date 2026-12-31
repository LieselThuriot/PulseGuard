using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PulseGuard.Entities;
using PulseGuard.Models;
using PulseGuard.Services;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace PulseGuard.Routes;

public static class EventRoutes
{
    extension(IEndpointRouteBuilder builder)
    {
        public void MapEvents()
        {
            RouteGroupBuilder group = builder.MapGroup("/api/1.0/pulses/events").WithTags("Events");
            group.MapGet("", (IPulseRegistrationService service, IOptions<PulseOptions> options, PulseDbContext context, CancellationToken token) => TypedResults.ServerSentEvents(ListenForNewPulses(options, context, service, null, token)));
            group.MapGet("application/{application}", (IPulseRegistrationService service, IOptions<PulseOptions> options, PulseDbContext context, string application, CancellationToken token) => TypedResults.ServerSentEvents(ListenForNewPulses(options, context, service, x => x.Id == application, token)));
            group.MapGet("group/{group}", (IPulseRegistrationService service, IOptions<PulseOptions> options, PulseDbContext context, string group, CancellationToken token) => TypedResults.ServerSentEvents(ListenForNewPulses(options, context, service, x => x.Group == group, token)));
        }
    }

    private static async IAsyncEnumerable<PulseEventInfo> ListenForNewPulses(IOptions<PulseOptions> options, PulseDbContext context, IPulseRegistrationService service, Func<PulseEventInfo, bool>? filter, [EnumeratorCancellation] CancellationToken token)
    {
        await foreach (PulseEventInfo existingPulse in ProcessLastEvents(options, context, token))
        {
            if (filter is null || filter(existingPulse))
            {
                yield return existingPulse;
            }
        }

        using PulseEventListener listener = filter is null ? new PulseEventListener() : new FilteredPulseEventListener(filter);
        using IDisposable registration = service.Listen(listener);
        await foreach (PulseEventInfo pulseEventInfo in listener.WithCancellation(token))
        {
            yield return pulseEventInfo;
        }
    }

    private static async IAsyncEnumerable<PulseEventInfo> ProcessLastEvents(IOptions<PulseOptions> options, PulseDbContext context, [EnumeratorCancellation] CancellationToken token)
    {
        DateTimeOffset offset = DateTimeOffset.UtcNow.AddMinutes(-options.Value.Interval * 2.5);
        var identifiers = await context.UniqueIdentifiers.ToDictionaryAsync(x => x.Id, token);
        var pulses = await context.Pulses.Where(x => x.LastUpdatedTimestamp > offset)
            .Select(x => new { x.Sqid, x.State, x.LastUpdatedTimestamp, x.LastElapsedMilliseconds })
            .ToListAsync(token);

        foreach (var pulse in pulses.GroupBy(x => x.Sqid)
                                    .Select(x => x.OrderByDescending(y => y.LastUpdatedTimestamp).First()))
        {
            if (identifiers.TryGetValue(pulse.Sqid, out UniqueIdentifier? identifier))
            {
                yield return new PulseEventInfo(identifier.Id, identifier.Group, identifier.Name, pulse.State, pulse.LastUpdatedTimestamp, pulse.LastElapsedMilliseconds.GetValueOrDefault());
            }
        }
    }

    private sealed class FilteredPulseEventListener(Func<PulseEventInfo, bool> filter) : PulseEventListener
    {
        public override void OnPulse(PulseEventInfo pulse)
        {
            if (filter(pulse))
            {
                base.OnPulse(pulse);
            }
        }
    }

    private class PulseEventListener : IPulseListener, IAsyncEnumerable<PulseEventInfo>, IDisposable
    {
        private readonly SemaphoreSlim _semaphore = new(0);
        private readonly ConcurrentQueue<PulseEventInfo> _queue = [];
        public void Dispose() => _semaphore.Dispose();
        public IAsyncEnumerator<PulseEventInfo> GetAsyncEnumerator(CancellationToken token) => new PulseEventEnumerator(_queue, _semaphore, token);
        public virtual void OnPulse(PulseEventInfo pulse)
        {
            _queue.Enqueue(pulse);
            _semaphore.Release();
        }
    }

    private sealed class PulseEventEnumerator(ConcurrentQueue<PulseEventInfo> queue, SemaphoreSlim semaphore, CancellationToken token) : IAsyncEnumerator<PulseEventInfo>
    {
        public PulseEventInfo Current { get; private set; } = default!;
        public async ValueTask<bool> MoveNextAsync()
        {
            PulseEventInfo? current;
            do
            {
                if (token.IsCancellationRequested)
                {
                    return false;
                }

                await semaphore.WaitAsync(token);
            }
            while (!queue.TryDequeue(out current));
            Current = current;
            return true;
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
