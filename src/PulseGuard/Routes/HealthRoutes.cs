using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using PulseGuard.Entities;
using PulseGuard.Models;
using System.Diagnostics;
using System.Net;
using System.Net.Mime;
using System.Text;

namespace PulseGuard.Routes;

public static class HealthRoutes
{
    private static DateTimeOffset GetOffset(int interval) => DateTimeOffset.UtcNow.AddMinutes(-interval * 2.5);
    private static HttpStatusCode MapToStatusCode(PulseStates state) => state switch
    {
        PulseStates.Healthy or PulseStates.Degraded => HttpStatusCode.OK,
        PulseStates.TimedOut => HttpStatusCode.GatewayTimeout,
        PulseStates.Unknown => HttpStatusCode.NotFound,
        _ => HttpStatusCode.ServiceUnavailable
    };

    extension(IEndpointRouteBuilder builder)
    {
        public void MapHealth()
        {
            builder.MapGet("/version", () => TypedResults.Ok(new AppVersion(AppInfo.Version))).WithTags("Health").AllowAnonymous();
            var healthGroup = builder.MapGroup("/health").WithTags("Health");

            healthGroup.MapGet("", async (IMemoryCache cache, PulseDbContext context, ILogger<Program> logger, CancellationToken token) =>
            {
                PulseStates state = await cache.GetOrCreateAsync("health", async entry =>
                {
                    entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(10);
                    try
                    {
                        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
                        cts.CancelAfter(5000);
                        Stopwatch sw = Stopwatch.StartNew();
                        _ = await context.Configurations.FirstOrDefaultAsync(cts.Token);
                        return sw.ElapsedMilliseconds > 1000 ? PulseStates.Degraded : PulseStates.Healthy;
                    }
                    catch (Exception ex)
                    {
                        logger.FailedHealthChecks(ex);
                        return PulseStates.TimedOut;
                    }
                });
                return TypedResults.Text(state.Stringify(), MediaTypeNames.Text.Plain, Encoding.Default, (int)MapToStatusCode(state));
            }).AllowAnonymous();

            healthGroup.MapGet("applications", async (IOptions<PulseOptions> options, PulseDbContext context, CancellationToken token) =>
            {
                var identifiers = await context.UniqueIdentifiers.ToDictionaryAsync(x => x.Id, token);
                DateTimeOffset offset = GetOffset(options.Value.Interval);
                var pulses = await context.Pulses.Where(x => x.LastUpdatedTimestamp > offset)
                    .Select(x => new { x.Sqid, x.State, x.LastUpdatedTimestamp }).ToListAsync(token);
                return pulses.GroupBy(x => x.Sqid).Where(x => identifiers.ContainsKey(x.Key))
                    .Select(x => (identifier: identifiers[x.Key], pulse: x.OrderByDescending(y => y.LastUpdatedTimestamp).First()))
                    .GroupBy(x => x.identifier.GetFullName())
                    .Select(x => (Name: x.Key, State: x.OrderByDescending(y => y.pulse.LastUpdatedTimestamp).Select(y => y.pulse.State).First()))
                    .OrderBy(x => x.Name).ToDictionary(x => x.Name, x => x.State);
            });

            healthGroup.MapGet("query", async ([FromQuery(Name = "id")] string[] ids, IOptions<PulseOptions> options, PulseDbContext context, CancellationToken token) =>
            {
                if (ids is not { Length: > 0 })
                {
                    return Results.BadRequest();
                }

                DateTimeOffset offset = GetOffset(options.Value.Interval);
                List<Pulse> states = [];
                foreach (string id in ids.Distinct())
                {
                    states.AddRange(await context.Pulses.Where(x => x.Sqid == id && x.LastUpdatedTimestamp > offset).ToListAsync(token));
                }

                PulseStates state = states.GroupBy(x => x.Sqid).Select(x => x.OrderByDescending(y => y.LastUpdatedTimestamp).First().State)
                    .Aggregate(PulseStates.Unknown, (current, value) => current < value ? value : current);
                return Results.Text(state.Stringify(), MediaTypeNames.Text.Plain, Encoding.Default, (int)MapToStatusCode(state));
            });

            healthGroup.MapGet("query/details", async Task<Results<BadRequest, Ok<Dictionary<string, HealthQueryDetail>>, Ok<HealthQueryDetail>>> ([FromQuery(Name = "id")] string[] ids, IOptions<PulseOptions> options, PulseDbContext context, CancellationToken token) =>
            {
                if (ids is not { Length: > 0 })
                {
                    return TypedResults.BadRequest();
                }

                var identifiers = (await context.UniqueIdentifiers.ToListAsync(token)).Where(x => ids.Contains(x.Id)).ToDictionary(x => x.Id);
                DateTimeOffset offset = GetOffset(options.Value.Interval);
                List<Pulse> pulses = [];
                foreach (string id in ids.Distinct())
                {
                    pulses.AddRange(await context.Pulses.Where(x => x.Sqid == id && x.LastUpdatedTimestamp > offset).ToListAsync(token));
                }

                Dictionary<string, HealthQueryDetail> details = pulses.GroupBy(x => x.Sqid).Where(x => identifiers.ContainsKey(x.Key))
                    .ToDictionary(x => x.Key, x =>
                    {
                        var pulse = x.OrderByDescending(y => y.LastUpdatedTimestamp).First();
                        (string? group, string name) = identifiers[x.Key].GetFullNameTuple();
                        return new HealthQueryDetail(group, name, pulse.State, pulse.LastElapsedMilliseconds);
                    });
                foreach (string id in ids)
                {
                    details.TryAdd(id, HealthQueryDetail.Missing);
                }

                return details.Count switch { 1 => TypedResults.Ok(details.Values.First()), _ => TypedResults.Ok(details) };
            });
        }
    }
}
