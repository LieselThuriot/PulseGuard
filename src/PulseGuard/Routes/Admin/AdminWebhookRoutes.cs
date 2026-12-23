using Azure;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Http.HttpResults;
using PulseGuard.Entities;
using PulseGuard.Models.Admin;
using TableStorage;
using TableStorage.Linq;

namespace PulseGuard.Routes.Admin;

internal sealed class AdminWebhookRoutes
{
    internal static void Map(RouteGroupBuilder builder)
    {
        builder.MapGet("", static (PulseContext context) => TypedResults.Ok(context.Webhooks.Select(x => new WebhookEntry(x.Id, x.Type, x.Group, x.Name, x.Location, x.Enabled, null))));

        builder.MapGet("{id}", static async Task<Results<Ok<WebhookEntry>, NotFound>> (string id, PulseContext context, CancellationToken token) =>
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

        builder.MapDelete("{id}", static async Task<Results<NoContent, NotFound>> (string id, PulseContext context, ILogger<AdminWebhookRoutes> logger, CancellationToken token) =>
        {
            var webhook = await context.Webhooks.Where(x => x.Id == id).FirstOrDefaultAsync(token);

            if (webhook is null)
            {
                return TypedResults.NotFound();
            }

            await context.Webhooks.DeleteEntityAsync(webhook, token);
            logger.DeletedWebhookEntry(id);

            return TypedResults.NoContent();
        });

        builder.MapPut("{id}", static async Task<Results<NoContent, NotFound, Conflict>> (string id, WebhookUpdateRequest request, PulseContext context, ILogger<AdminWebhookRoutes> logger, CancellationToken token) =>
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
                await context.Webhooks.UpdateEntityAsync(webhook, webhook.ETag, TableUpdateMode.Replace, token);
                logger.UpdatedWebhookEntry(id);

                return TypedResults.NoContent();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorUpdatingWebhookEntry(ex, id);
                return TypedResults.Conflict();
            }
        });

        builder.MapPut("{id}/{enabled}", static async Task<Results<NoContent, NotFound, Conflict>> (string id, bool enabled, PulseContext context, ILogger<AdminWebhookRoutes> logger, CancellationToken token) =>
        {
            var webhook = await context.Webhooks.Where(x => x.Id == id).FirstOrDefaultAsync(token);

            if (webhook is null)
            {
                return TypedResults.NotFound();
            }

            webhook.Enabled = enabled;

            try
            {
                await context.Webhooks.UpdateEntityAsync(webhook, webhook.ETag, TableUpdateMode.Replace, token);
                logger.UpdatedWebhookEntry(id);

                return TypedResults.NoContent();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorUpdatingWebhookEntry(ex, id);
                return TypedResults.Conflict();
            }
        });

        builder.MapPost("", static async Task<Results<Created, Conflict>> (WebhookCreationRequest request, PulseContext context, ILogger<AdminWebhookRoutes> logger, CancellationToken token) =>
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
                await context.Webhooks.AddEntityAsync(webhook, token);
                logger.CreatedWebhookEntry(webhook.Id);

                return TypedResults.Created();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorCreatingWebhookEntry(ex);
                return TypedResults.Conflict();
            }
        });
    }
}
