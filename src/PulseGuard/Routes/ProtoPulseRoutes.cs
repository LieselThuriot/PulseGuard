using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PulseGuard.Entities;
using PulseGuard.Models;

namespace PulseGuard.Routes;

public static class ProtoPulseRoutes
{
    extension(IEndpointRouteBuilder builder)
    {
        public void MapProtoPulses()
        {
            var apiV1 = builder.MapGroup("/api/1.0");
            apiV1.MapGroup("pulses").WithTags("ProtoPulses").CreatePulseMappings();
            apiV1.MapGroup("metrics").WithTags("Metrics").CreateMetricsMappings();
        }

        private void CreateMetricsMappings()
        {
            builder.MapGet("{id}", async Task<Results<ProtoResult, NotFound>> (string id, PulseDbContext context, CancellationToken token) =>
            {
                var results = (await context.PulseAgentResults.Where(x => x.Sqid == id).ToListAsync(token)).OrderBy(x => x.Day).ToList();
                return results.Count is 0 ? TypedResults.NotFound() : Proto.Result(new PulseMetricsResultGroup(results.SelectMany(x => x.Items)));
            });

            builder.MapGet("{id}/archived", async Task<Results<ProtoResult, NotFound>> (string id, PulseDbContext context, IMemoryCache cache, CancellationToken token) =>
            {
                var items = await cache.GetCached($"PulseMetrics-{id}", async () => (await context.ArchivedPulseAgentResults.Where(x => x.Sqid == id).ToListAsync(token)).SelectMany(x => x.Items).ToList());
                return Proto.ImmutableResult(new PulseMetricsResultGroup(items));
            });
        }

        private void CreatePulseMappings()
        {
            builder.MapGet("details/{id}", async Task<Results<ProtoResult, NotFound>> (string id, PulseDbContext context, CancellationToken token) =>
            {
                UniqueIdentifier? info = await context.UniqueIdentifiers.FindAsync([UniqueIdentifier.Partition, id], token);
                if (info is null)
                {
                    return TypedResults.NotFound();
                }

                var results = (await context.PulseCheckResults.Where(x => x.Sqid == id).ToListAsync(token)).OrderBy(x => x.Day).ToList();
                return results.Count is 0 ? TypedResults.NotFound() : Proto.Result(new PulseDetailResultGroup(info.Group, info.Name, results.SelectMany(x => x.Items)));
            });

            builder.MapGet("details/{id}/archived", async Task<Results<ProtoResult, NotFound>> (string id, PulseDbContext context, IMemoryCache cache, CancellationToken token) =>
            {
                UniqueIdentifier? info = await context.UniqueIdentifiers.FindAsync([UniqueIdentifier.Partition, id], token);
                if (info is null)
                {
                    return TypedResults.NotFound();
                }

                var items = await cache.GetCached($"PulseDetails-{id}", async () => (await context.ArchivedPulseCheckResults.Where(x => x.Sqid == id).ToListAsync(token)).SelectMany(x => x.Items).ToList());
                return Proto.ImmutableResult(new PulseDetailResultGroup(info.Group, info.Name, items));
            });

            builder.MapGet("heatmap/{id}", async Task<Results<NotFound, ProtoResult>> (string id, PulseDbContext context, CancellationToken token) =>
            {
                var entries = (await context.Heatmaps.Where(x => x.Sqid == id).ToListAsync(token)).OrderBy(x => x.Day).TakeLast(370)
                    .Select(x => new PulseHeatmap(x.Day, x.Unknown, x.Healthy, x.Degraded, x.Unhealthy, x.TimedOut)).ToList();
                return entries.Count is 0 ? TypedResults.NotFound() : Proto.Result(new PulseHeatmaps(id, entries));
            });
        }
    }

    internal static DateTimeOffset? GetEndOfDayCacheExpiration(DateTimeOffset utcNow)
    {
        DateTimeOffset candidate = new DateTimeOffset(utcNow.UtcDateTime.Date, TimeSpan.Zero).AddDays(1).AddMinutes(-5);
        return candidate > utcNow ? candidate : null;
    }

    private static Task<T> GetCached<T>(this IMemoryCache cache, string key, Func<Task<T>> factory)
    {
        if (GetEndOfDayCacheExpiration(DateTimeOffset.UtcNow) is not { } expiration)
        {
            return factory();
        }

        return cache.GetOrCreateAsync(key, x =>
        {
            x.AbsoluteExpiration = expiration;
            return factory();
        })!;
    }
}
