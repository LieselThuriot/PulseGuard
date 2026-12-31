using Azure;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Http.HttpResults;
using PulseGuard.Checks;
using PulseGuard.Entities;
using PulseGuard.Models.Admin;
using PulseGuard.Services;
using Microsoft.EntityFrameworkCore;

namespace PulseGuard.Routes.Admin;

internal sealed class AdminPulseConfigRoutes
{
    internal static void Map(RouteGroupBuilder builder)
    {
        builder.MapGet("{id}", static async Task<Results<Ok<PulseCreationRequest>, NotFound>> (string id, PulseDbContext context, CancellationToken token) =>
        {
            var configuration = await context.Configurations.Where(x => x.Sqid == id).FirstOrDefaultAsync(token);

            if (configuration is null)
            {
                return TypedResults.NotFound();
            }

            CredentialOverview? credentialOverview = ((IHaveCredentials)configuration).ToCredentialOverview();

            return TypedResults.Ok(new PulseCreationRequest()
            {
                Group = configuration.Group,
                Name = configuration.Name,
                Type = configuration.Type,
                Location = configuration.Location,
                Timeout = configuration.Timeout,
                DegrationTimeout = configuration.DegrationTimeout,
                Enabled = configuration.Enabled,
                IgnoreSslErrors = configuration.IgnoreSslErrors,
                ComparisonValue = configuration.ComparisonValue,
                Headers = configuration.GetHeaders().ToDictionary(x => x.name, x => x.values),
                Credential = credentialOverview
            });
        });

        builder.MapPost("", static async Task<Results<Created, BadRequest<string>, Conflict>> (PulseCreationRequest request, IdService idService, PulseDbContext context, ILogger<AdminPulseConfigRoutes> logger, CancellationToken token) =>
        {
            if (request.Type is PulseCheckType.Json or PulseCheckType.Contains && string.IsNullOrWhiteSpace(request.ComparisonValue))
            {
                return TypedResults.BadRequest($"ComparisonValue is required for {request.Type} type.");
            }

            if (AdminRouteHelpers.ValidatePulseTimeouts(request.Timeout, request.DegrationTimeout) is { } timeoutError)
            {
                return TypedResults.BadRequest(timeoutError);
            }

            string sqid = await GenerateSqidAsync(idService, context, logger, request.Group, request.Name, token);
            PulseConfiguration config = new()
            {
                Group = request.Group,
                Name = request.Name,
                Sqid = sqid,
                Type = request.Type,
                Location = request.Location,
                Timeout = request.Timeout,
                DegrationTimeout = request.DegrationTimeout,
                Enabled = request.Enabled,
                IgnoreSslErrors = request.IgnoreSslErrors,
                ComparisonValue = request.ComparisonValue,
                Headers = PulseConfiguration.CreateHeaders(request.Headers)
            };

            ((IHaveCredentials)config).SetCredential(request.Credential?.Type, request.Credential?.Id);

            try
            {
                context.Configurations.Add(config);
                await context.SaveChangesAsync(token);

                logger.CreatedNormalConfiguration(sqid, request.Type.ToString());
                return TypedResults.Created();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorCreatingNormalConfiguration(ex);
                return TypedResults.Conflict();
            }
        });

        builder.MapPut("{id}", static async Task<Results<NoContent, BadRequest<string>, NotFound, Conflict>> (string id, PulseCreationRequest request, PulseDbContext context, ILogger<AdminPulseConfigRoutes> logger, CancellationToken token) =>
        {
            if (request.Type is PulseCheckType.Json or PulseCheckType.Contains && string.IsNullOrWhiteSpace(request.ComparisonValue))
            {
                return TypedResults.BadRequest($"ComparisonValue is required for {request.Type} type.");
            }

            if (AdminRouteHelpers.ValidatePulseTimeouts(request.Timeout, request.DegrationTimeout) is { } timeoutError)
            {
                return TypedResults.BadRequest(timeoutError);
            }

            PulseConfiguration config = new()
            {
                Group = request.Group,
                Name = request.Name,
                Sqid = id,
                Type = request.Type,
                Location = request.Location,
                Timeout = request.Timeout,
                DegrationTimeout = request.DegrationTimeout,
                Enabled = request.Enabled,
                IgnoreSslErrors = request.IgnoreSslErrors,
                ComparisonValue = request.ComparisonValue,
                Headers = PulseConfiguration.CreateHeaders(request.Headers)
            };

            ((IHaveCredentials)config).SetCredential(request.Credential?.Type, request.Credential?.Id);

            try
            {
                context.Configurations.Update(config);
                await context.SaveChangesAsync(token);

                logger.UpdatedNormalConfiguration(id, request.Type.ToString());
                return TypedResults.NoContent();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorUpdatingNormalConfiguration(ex, id, request.Type.ToString());
                return TypedResults.Conflict();
            }
        });

        builder.MapPut("{id}/{enabled}", static async Task<Results<NoContent, NotFound, Conflict>> (string id, bool enabled, PulseDbContext context, ILogger<AdminPulseConfigRoutes> logger, CancellationToken token) =>
        {
            var config = await context.Configurations.FirstOrDefaultAsync(x => x.Sqid == id, token);
            if (config is null)
            {
                return TypedResults.NotFound();
            }

            config.Enabled = enabled;

            try
            {
                context.Configurations.Update(config);
                await context.SaveChangesAsync(token);

                logger.UpdatedNormalConfigurationEnabled(id, enabled);
                return TypedResults.NoContent();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorUpdatingNormalConfigurationEnabled(ex, id, enabled);
                return TypedResults.Conflict();
            }
        });

        builder.MapDelete("{id}", static async Task<Results<NoContent, NotFound>> (string id, PulseDbContext context, ILogger<AdminPulseConfigRoutes> logger, CancellationToken token) =>
        {
            var configuration = await context.Configurations.Where(x => x.Sqid == id).FirstOrDefaultAsync(token);

            if (configuration is null)
            {
                return TypedResults.NotFound();
            }

            context.Configurations.Remove(configuration);
            await context.SaveChangesAsync(token);

            logger.DeletedNormalConfiguration(id);
            return TypedResults.NoContent();
        });
    }

    private static async Task<string> GenerateSqidAsync(IdService idService, PulseDbContext context, ILogger logger, string group, string name, CancellationToken token)
    {
        string id = idService.GetSqid(group, name);

        int attempt = 0;
        while (true)
        {
            try
            {
                context.UniqueIdentifiers.Add(new UniqueIdentifier()
                {
                    Id = id,
                    Group = group,
                    Name = name
                });
                await context.SaveChangesAsync(token);

                return id;
            }
            catch (DbUpdateException ex) when (ex.InnerException is RequestFailedException { Status: 409 } && ++attempt <= 11)
            {
                context.ChangeTracker.Clear();
                logger.SqidAlreadyExists(ex, id, attempt);
                id = idService.GetRandomSqid();
            }
            catch (RequestFailedException ex) when (ex.Status is 409 && ++attempt <= 11)
            {
                context.ChangeTracker.Clear();
                logger.SqidAlreadyExists(ex, id, attempt);
                id = idService.GetRandomSqid();
            }
        }
    }
}
