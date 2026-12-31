using Azure;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Http.HttpResults;
using PulseGuard.Entities;
using PulseGuard.Models.Admin;
using Microsoft.EntityFrameworkCore;

namespace PulseGuard.Routes.Admin;

internal sealed class AdminWebhookRoutes
{
    internal static void Map(RouteGroupBuilder builder)
    {
        builder.MapGet("", static (PulseDbContext context) => TypedResults.Ok(context.Webhooks.Select(x => new WebhookEntry(x.Id, x.Type, x.Group, x.Name, x.Location, x.Enabled, null))));

        builder.MapGet("{id}", static async Task<Results<Ok<WebhookEntry>, NotFound>> (string id, PulseDbContext context, CancellationToken token) =>
        {
            var webhook = await context.Webhooks.Where(x => x.Id == id).FirstOrDefaultAsync(token);

            if (webhook is null)
            {
                return TypedResults.NotFound();
            }

            CredentialOverview? credentialOverview = ((IHaveCredentials)webhook).ToCredentialOverview();
            WebhookEntry entry = new(webhook.Id, webhook.Type, webhook.Group, webhook.Name, webhook.Location, webhook.Enabled, credentialOverview);

            return TypedResults.Ok(entry);
        });

        builder.MapDelete("{id}", static async Task<Results<NoContent, NotFound>> (string id, PulseDbContext context, ILogger<AdminWebhookRoutes> logger, CancellationToken token) =>
        {
            var webhook = await context.Webhooks.Where(x => x.Id == id).FirstOrDefaultAsync(token);

            if (webhook is null)
            {
                return TypedResults.NotFound();
            }

            context.Webhooks.Remove(webhook);
            await context.SaveChangesAsync(token);
            logger.DeletedWebhookEntry(id);

            return TypedResults.NoContent();
        });

        builder.MapPut("{id}", static async Task<Results<NoContent, NotFound, Conflict>> (string id, WebhookUpdateRequest request, PulseDbContext context, ILogger<AdminWebhookRoutes> logger, CancellationToken token) =>
        {
            var webhook = await context.Webhooks.Where(x => x.Id == id).FirstOrDefaultAsync(token);

            if (webhook is null)
            {
                return TypedResults.NotFound();
            }

            webhook.Type = request.Type;
            webhook.Group = request.Group;
            webhook.Name = request.Name;
            webhook.Location = request.Location;
            webhook.Enabled = request.Enabled;
            ((IHaveCredentials)webhook).SetCredential(request.Credential?.Type, request.Credential?.Id);

            try
            {
                context.Webhooks.Update(webhook);
                await context.SaveChangesAsync(token);
                logger.UpdatedWebhookEntry(id);

                return TypedResults.NoContent();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorUpdatingWebhookEntry(ex, id);
                return TypedResults.Conflict();
            }
        });

        builder.MapPut("{id}/{enabled}", static async Task<Results<NoContent, NotFound, Conflict>> (string id, bool enabled, PulseDbContext context, ILogger<AdminWebhookRoutes> logger, CancellationToken token) =>
        {
            var webhook = await context.Webhooks.Where(x => x.Id == id).FirstOrDefaultAsync(token);

            if (webhook is null)
            {
                return TypedResults.NotFound();
            }

            webhook.Enabled = enabled;

            try
            {
                context.Webhooks.Update(webhook);
                await context.SaveChangesAsync(token);
                logger.UpdatedWebhookEntry(id);

                return TypedResults.NoContent();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorUpdatingWebhookEntry(ex, id);
                return TypedResults.Conflict();
            }
        });

        builder.MapPost("", static async Task<Results<Created, Conflict>> (WebhookCreationRequest request, PulseDbContext context, ILogger<AdminWebhookRoutes> logger, CancellationToken token) =>
        {
            Webhook webhook = new()
            {
                Id = Guid.CreateVersion7().ToString("N"),
                Secret = request.Secret,
                Type = request.Type,
                Group = request.Group,
                Name = request.Name,
                Location = request.Location,
                Enabled = request.Enabled
            };

            ((IHaveCredentials)webhook).SetCredential(request.Credential?.Type, request.Credential?.Id);

            try
            {
                context.Webhooks.Add(webhook);
                await context.SaveChangesAsync(token);
                logger.CreatedWebhookEntry(webhook.Id);

                return TypedResults.Created();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorCreatingWebhookEntry(ex);
                return TypedResults.Conflict();
            }
        });
    }
}
