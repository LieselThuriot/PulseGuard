using Microsoft.AspNetCore.Http.HttpResults;
using PulseGuard.Checks;
using PulseGuard.Entities;
using PulseGuard.Models.Admin;
using TableStorage;
using TableStorage.Linq;

namespace PulseGuard.Routes.Admin;

internal sealed class AdminOverviewRoutes
{
    internal static void Map(RouteGroupBuilder builder)
    {
        builder.MapGet("", static async Task<Ok<List<PulseEntry>>> (PulseContext context, CancellationToken token) =>
        {
            var identifiers = await context.Settings.WhereUniqueIdentifier()
                                           .SelectFields(x => new { x.Id, x.Group, x.Name })
                                           .ToDictionaryAsync(x => x.Id, x => (x.Group, x.Name), cancellationToken: token);

            PulseEntry? Create(string id, PulseEntryType type, string subType, bool enabled)
            {
                if (!identifiers.TryGetValue(id, out var info))
                {
                    return null;
                }

                return new PulseEntry(id, type, subType, info.Group, info.Name, enabled);
            }

            var configurations = context.Configurations
                                        .SelectFields(x => new { x.Sqid, x.Type, x.Enabled })
                                        .Select(x => Create(x.Sqid, PulseEntryType.Normal, x.Type.Stringify(), x.Enabled));

            var agentConfigurations = context.AgentConfigurations
                                             .SelectFields(x => new { x.Sqid, x.Type, x.Enabled })
                                             .Select(x => Create(x.Sqid, PulseEntryType.Agent, x.Type, x.Enabled));

            var entries = await configurations.Concat(agentConfigurations)
                                              .Where(x => x is not null)
                                              .Select(x => x!)
                                              .ToListAsync(token);

            return TypedResults.Ok(entries);
        });

        builder.MapPut("{id}/name", static async Task<Results<NoContent, BadRequest>> (string id, PulseUpdateRequest entry, PulseContext context, ILogger<AdminOverviewRoutes> logger, CancellationToken token) =>
        {
            if (entry is { Group: not null, Name: not null })
            {
                await context.Settings.UpdateAsync(() => new UniqueIdentifier()
                {
                    Id = id,
                    Group = entry.Group,
                    Name = entry.Name
                },
                token);

                logger.UpdatedPulseEntry(id, entry.Group, entry.Name);
                return TypedResults.NoContent();
            }

            return TypedResults.BadRequest();
        });
    }
}
