using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PulseGuard.Entities;
using PulseGuard.Models;

namespace PulseGuard.Routes;

public static class PulseRoutes
{
    extension(IEndpointRouteBuilder builder)
    {
        public void MapPulses()
        {
            RouteGroupBuilder group = builder.MapGroup("/api/1.0/pulses").WithTags("Pulses");
            group.MapGet("", async (PulseDbContext context, CancellationToken token, [FromQuery] uint? minutes = null) =>
            {
                uint minuteOffset = minutes ?? PulseDbContext.RecentMinutes;
                DateTimeOffset cutoff = DateTimeOffset.UtcNow.AddMinutes(-minuteOffset);
                var query = context.Pulses.Where(x => x.LastUpdatedTimestamp > cutoff)
                    .Select(x => new { x.Sqid, x.Message, x.State, x.CreationTimestamp, x.LastUpdatedTimestamp });

                var pulses = await query.ToListAsync(token);
                Dictionary<string, UniqueIdentifier> identifiers = await context.UniqueIdentifiers.ToDictionaryAsync(x => x.Id, token);
                return pulses.Where(x => identifiers.ContainsKey(x.Sqid)).GroupBy(x => identifiers[x.Sqid].Group ?? "")
                    .Select(group => new PulseOverviewGroup(group.Key,
                        group.GroupBy(x => identifiers[x.Sqid]).Select(items => new PulseOverviewGroupItem(items.Key.Id, items.Key.Name,
                            items.Select(x => new PulseOverviewItem(x.State, x.Message, x.CreationTimestamp, x.LastUpdatedTimestamp)))))).ToList();
            });

            group.MapGet("list", async (PulseDbContext context, CancellationToken token) =>
            {
                var identifiers = await context.UniqueIdentifiers.Select(x => new { x.Id, x.Group, x.Name }).ToListAsync(token);
                return identifiers.Select(x => new PulseReference(x.Id, string.IsNullOrEmpty(x.Group) ? null : x.Group, x.Name))
                    .OrderBy(x => x.Group ?? "{").ThenBy(x => x.Name).ToList();
            });

            group.MapGet("application/{id}", async Task<Results<Ok<PulseDetailGroupItem>, NotFound>> (string id, PulseDbContext context, CancellationToken token, [FromQuery] string? continuationToken = null, [FromQuery] int pageSize = 10) =>
            {
                UniqueIdentifier? identifier = await context.UniqueIdentifiers.FindAsync([UniqueIdentifier.Partition, id], token);
                if (identifier is null)
                {
                    return TypedResults.NotFound();
                }

                var query = context.Pulses.Where(x => x.Sqid == id);
                if (!string.IsNullOrEmpty(continuationToken))
                {
                    query = query.Where(x => string.Compare(x.ContinuationToken, continuationToken) > 0);
                }

                List<Pulse> items = await query.Take(pageSize).ToListAsync(token);
                if (items.Count is 0)
                {
                    return TypedResults.NotFound();
                }

                Pulse pulse = items[^1];
                return TypedResults.Ok(new PulseDetailGroupItem(pulse.Sqid, identifier.Name, items.Count < pageSize ? null : pulse.ContinuationToken,
                    items.Select(x => new PulseDetailItem(x.State, x.Message, x.CreationTimestamp, x.LastUpdatedTimestamp, x.Error))));
            });

            group.MapGet("application/{id}/deployments", async Task<Results<NotFound, Ok<PulseDeployments>>> (string id, PulseDbContext context, CancellationToken token) =>
            {
                var deployments = await context.Deployments.Where(x => x.Sqid == id).Select(x => new PulseDeployment(x.Status, x.Start, x.End, x.Author, x.Type, x.CommitId, x.BuildNumber)).ToListAsync(token);
                return deployments.Count is 0 ? TypedResults.NotFound() : TypedResults.Ok(new PulseDeployments(id, deployments));
            });
        }
    }
}
