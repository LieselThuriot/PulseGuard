using Microsoft.AspNetCore.Http.HttpResults;
using PulseGuard.Entities;
using PulseGuard.Models.Admin;
using PulseGuard.Services;
using TableStorage;
using TableStorage.Linq;

namespace PulseGuard.Routes.Admin;

internal static class AdminApiKeyRoutes
{
    private const int MaxApiKeyValidityDays = 365;

    internal static void Map(RouteGroupBuilder builder)
    {
        builder.MapGet("", static async Task<Ok<IEnumerable<ApiKeyEntry>>> (PulseContext context, CancellationToken token) =>
        {
            var keys = await context.Settings.WherePulseApiKey().ToListAsync(token);
            return TypedResults.Ok(keys.Select(key => new ApiKeyEntry(
                key.Id,
                key.Label,
                key.Created,
                key.ValidFor)));
        });

        builder.MapPost("", static async Task<Results<Ok<ApiKeyCreatedResponse>, BadRequest<string>>> (ApiKeyCreationRequest request, PulseContext context, TimeProvider timeProvider, CancellationToken token) =>
        {
            if (string.IsNullOrWhiteSpace(request.Label))
            {
                return TypedResults.BadRequest("Label is required.");
            }

            if (request.Label.Trim().Length > 100)
            {
                return TypedResults.BadRequest("Label must be 100 characters or fewer.");
            }

            if (request.ValidForDays is <= 0)
            {
                return TypedResults.BadRequest("ValidForDays must be greater than zero, or null for no expiration.");
            }

            if (request.ValidForDays > MaxApiKeyValidityDays)
            {
                return TypedResults.BadRequest($"ValidForDays must be {MaxApiKeyValidityDays} or fewer.");
            }

            (PulseApiKey apiKey, string key) = ApiKeyService.Create(request.Label.Trim(), request.ValidForDays, timeProvider);

            await context.Settings.AddEntityAsync(apiKey, token);
            return TypedResults.Ok(new ApiKeyCreatedResponse(apiKey.Id, key));
        });

        builder.MapDelete("{id}", static async Task<Results<NoContent, NotFound>> (string id, PulseContext context, ApiKeyService apiKeyService, CancellationToken token) =>
        {
            PulseApiKey? apiKey = await context.Settings.WherePulseApiKey().Where(x => x.Id == id).FirstOrDefaultAsync(token);

            if (apiKey is null)
            {
                return TypedResults.NotFound();
            }

            await context.Settings.DeleteEntityAsync(apiKey, token);
            apiKeyService.RemoveFromCache(apiKey.KeyHash);
            return TypedResults.NoContent();
        });
    }
}
