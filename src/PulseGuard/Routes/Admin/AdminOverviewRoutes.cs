using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using PulseGuard.Checks;
using PulseGuard.Entities;
using PulseGuard.Models.Admin;

namespace PulseGuard.Routes.Admin;

internal sealed class AdminOverviewRoutes
{
    internal static void Map(RouteGroupBuilder builder)
    {
        builder.MapGet("", static async Task<Ok<List<PulseEntry>>> (PulseDbContext context, CancellationToken token) =>
        {
            var identifiers = await context.UniqueIdentifiers.Select(x => new { x.Id, x.Group, x.Name }).ToDictionaryAsync(x => x.Id, x => (x.Group, x.Name), token);
            PulseEntry? Create(string id, PulseEntryType type, string subType, bool enabled) => identifiers.TryGetValue(id, out var info) ? new PulseEntry(id, type, subType, info.Group, info.Name, enabled) : null;
            var normal = await context.Configurations.Select(x => new { x.Sqid, x.Type, x.Enabled }).ToListAsync(token);
            var agents = await context.AgentConfigurations.Select(x => new { x.Sqid, x.Type, x.Enabled }).ToListAsync(token);
            List<PulseEntry?> entries = [.. normal.Select(x => Create(x.Sqid, PulseEntryType.Normal, x.Type.Stringify(), x.Enabled)), .. agents.Select(x => Create(x.Sqid, PulseEntryType.Agent, x.Type, x.Enabled))];
            return TypedResults.Ok(entries.OfType<PulseEntry>().ToList());
        });

        builder.MapPut("{id}/name", static async Task<Results<NoContent, BadRequest>> (string id, PulseUpdateRequest entry, PulseDbContext context, ILogger<AdminOverviewRoutes> logger, CancellationToken token) =>
        {
            if (entry is not { Group: not null, Name: not null })
            {
                return TypedResults.BadRequest();
            }

            UniqueIdentifier? identifier = await context.UniqueIdentifiers.FindAsync([UniqueIdentifier.Partition, id], token);
            if (identifier is not null)
            {
                identifier.Group = entry.Group;
                identifier.Name = entry.Name;
                context.UniqueIdentifiers.Update(identifier);
                await context.SaveChangesAsync(token);
                logger.UpdatedPulseEntry(id, entry.Group, entry.Name);
            }

            return TypedResults.NoContent();
        });
    }
}
