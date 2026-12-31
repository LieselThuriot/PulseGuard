using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using PulseGuard.Entities;
using PulseGuard.Models.Admin;
using PulseGuard.Services;

namespace PulseGuard.Routes.Admin;

internal static class AdminApiKeyRoutes
{
    private const int MaxApiKeyValidityDays = 365;

    internal static void Map(RouteGroupBuilder builder)
    {
        builder.MapGet("", static async Task<Ok<IEnumerable<ApiKeyEntry>>> (PulseDbContext context, CancellationToken token) =>
        {
            var keys = await context.ApiKeys.ToListAsync(token);
            return TypedResults.Ok(keys.Select(key => new ApiKeyEntry(key.Id, key.Label, key.Created, key.ValidFor)));
        });

        builder.MapPost("", static async Task<Results<Ok<ApiKeyCreatedResponse>, BadRequest<string>>> (ApiKeyCreationRequest request, PulseDbContext context, TimeProvider timeProvider, CancellationToken token) =>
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
            context.ApiKeys.Add(apiKey);
            await context.SaveChangesAsync(token);
            return TypedResults.Ok(new ApiKeyCreatedResponse(apiKey.Id, key));
        });

        builder.MapDelete("{id}", static async Task<Results<NoContent, NotFound>> (string id, PulseDbContext context, ApiKeyService service, CancellationToken token) =>
        {
            PulseApiKey? apiKey = await context.ApiKeys.Where(x => x.Id == id).FirstOrDefaultAsync(token);
            if (apiKey is null)
            {
                return TypedResults.NotFound();
            }

            context.ApiKeys.Remove(apiKey);
            await context.SaveChangesAsync(token);
            service.RemoveFromCache(apiKey.KeyHash);
            return TypedResults.NoContent();
        });
    }
}
