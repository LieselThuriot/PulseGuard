using Azure;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Http.HttpResults;
using PulseGuard.Agents;
using PulseGuard.Entities;
using PulseGuard.Models.Admin;
using Microsoft.EntityFrameworkCore;

namespace PulseGuard.Routes.Admin;

internal sealed class AdminAgentConfigRoutes
{
    internal static void Map(RouteGroupBuilder builder)
    {
        builder.MapGet("{id}/{type}", static async Task<Results<Ok<PulseAgentCreationRequest>, NotFound>> (string id, string type, PulseDbContext context, CancellationToken token) =>
        {
            var configuration = await context.AgentConfigurations.Where(x => x.Sqid == id && x.Type == type).FirstOrDefaultAsync(token);

            if (configuration is null)
            {
                return TypedResults.NotFound();
            }

            CredentialOverview? credentialOverview = ((IHaveCredentials)configuration).ToCredentialOverview();

            return TypedResults.Ok(new PulseAgentCreationRequest()
            {
                Location = configuration.Location,
                ApplicationName = configuration.ApplicationName,
                SubscriptionId = configuration.SubscriptionId,
                BuildDefinitionId = configuration.BuildDefinitionId,
                StageName = configuration.StageName,
                Enabled = configuration.Enabled,
                Headers = configuration.GetHeaders().ToDictionary(x => x.name, x => x.values),
                Credential = credentialOverview
            });
        });

        builder.MapPut("{id}/{type}/{enabled}", static async Task<Results<NoContent, NotFound, Conflict>> (string id, string type, bool enabled, PulseDbContext context, ILogger<AdminAgentConfigRoutes> logger, CancellationToken token) =>
        {
            var config = await context.AgentConfigurations.FindAsync([id, type], token);
            if (config is null)
            {
                return TypedResults.NotFound();
            }

            config.Enabled = enabled;

            try
            {
                context.AgentConfigurations.Update(config);
                await context.SaveChangesAsync(token);

                logger.UpdatedAgentConfigurationEnabled(id, type, enabled);
                return TypedResults.NoContent();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorUpdatingAgentConfigurationEnabled(ex, id, type, enabled);
                return TypedResults.Conflict();
            }
        });

        builder.MapPost("{id}/{type}", static async Task<Results<Created, BadRequest<string>, Conflict>> (string id, string type, PulseAgentCreationRequest request, PulseDbContext context, ILogger<AdminAgentConfigRoutes> logger, CancellationToken token) =>
        {
            if (request.IsInvalid(type, out string? validation))
            {
                return TypedResults.BadRequest(validation);
            }

            PulseAgentConfiguration config = new()
            {
                Sqid = id,
                Type = type,
                Location = request.Location,
                ApplicationName = request.ApplicationName,
                SubscriptionId = request.SubscriptionId,
                BuildDefinitionId = request.BuildDefinitionId,
                StageName = request.StageName,
                Enabled = request.Enabled,
                Headers = PulseAgentConfiguration.CreateHeaders(request.Headers)
            };

            ((IHaveCredentials)config).SetCredential(request.Credential?.Type, request.Credential?.Id);

            try
            {
                context.AgentConfigurations.Add(config);
                await context.SaveChangesAsync(token);

                logger.CreatedAgentConfiguration(id, type);
                return TypedResults.Created();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorCreatingAgentConfiguration(ex, id, type);
                return TypedResults.Conflict();
            }
        });

        builder.MapPut("{id}/{type}", static async Task<Results<NoContent, BadRequest<string>, NotFound, Conflict>> (string id, string type, PulseAgentCreationRequest request, PulseDbContext context, ILogger<AdminAgentConfigRoutes> logger, CancellationToken token) =>
        {
            if (request.IsInvalid(type, out string? validation))
            {
                return TypedResults.BadRequest(validation);
            }

            PulseAgentConfiguration config = new()
            {
                Sqid = id,
                Type = type,
                Location = request.Location,
                ApplicationName = request.ApplicationName,
                SubscriptionId = request.SubscriptionId,
                BuildDefinitionId = request.BuildDefinitionId,
                StageName = request.StageName,
                Enabled = request.Enabled,
                Headers = PulseAgentConfiguration.CreateHeaders(request.Headers)
            };

            ((IHaveCredentials)config).SetCredential(request.Credential?.Type, request.Credential?.Id);

            try
            {
                context.AgentConfigurations.Update(config);
                await context.SaveChangesAsync(token);

                logger.UpdatedAgentConfiguration(id, type);
                return TypedResults.NoContent();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorUpdatingAgentConfiguration(ex, id, type);
                return TypedResults.Conflict();
            }
        });

        builder.MapDelete("{id}/{type}", static async Task<Results<NoContent, NotFound>> (string id, string type, PulseDbContext context, ILogger<AdminAgentConfigRoutes> logger, CancellationToken token) =>
        {
            var configuration = await context.AgentConfigurations.FindAsync([id, type], token);

            if (configuration is null)
            {
                return TypedResults.NotFound();
            }

            context.AgentConfigurations.Remove(configuration);
            await context.SaveChangesAsync(token);

            logger.DeletedAgentConfiguration(id, type);
            return TypedResults.NoContent();
        });
    }
}
