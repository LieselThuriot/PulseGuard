using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using PulseGuard.Entities;
using PulseGuard.Infrastructure;
using PulseGuard.Models.Admin;
using PulseGuard.Services;

namespace PulseGuard.Routes.Admin;

internal static class AdminCredentialRoutes
{
    internal static void Map(RouteGroupBuilder builder)
    {
        builder.MapGet("ids", static (PulseDbContext context) => TypedResults.Ok(context.Credentials.Select(x => new CredentialOverview(x.PartitionKey.ToCredentialType(), x.Id))));
        var creds = builder.MapGroup("").RequireAuthorization(AuthSetup.CredentialsPolicy);
        creds.MapGet("", static async Task<Ok<IEnumerable<CredentialEntry>>> (PulseDbContext context, CancellationToken token) =>
        {
            var values = await context.Credentials.ToListAsync(token);
            return TypedResults.Ok(values.Select<ExternalCredential, CredentialEntry>(x => x switch
            {
                OAuth2Credentials value => new OAuth2CredentialEntry(value.Id, value.TokenEndpoint, value.ClientId, value.Scopes),
                BasicCredentials value => new BasicCredentialEntry(value.Id, value.Username),
                ApiKeyCredentials value => new ApiKeyCredentialEntry(value.Id, value.Header),
                _ => throw new InvalidOperationException("Unknown credential type.")
            }));
        });
        MapOAuth2Auth(creds);
        MapBasicAuth(creds);
        MapApiKeyAuth(creds);
    }

    private static void MapOAuth2Auth(RouteGroupBuilder builder)
    {
        var group = builder.MapGroup("oauth2");
        group.MapDelete("{id}", static async Task<NoContent> (string id, PulseDbContext context, OAuth2CredentialsService service, CancellationToken token) =>
        {
            OAuth2Credentials? credential = await context.OAuth2Credentials.FindAsync([OAuth2Credentials.Partition, id], token);
            if (credential is not null)
            {
                context.OAuth2Credentials.Remove(credential);
                await context.SaveChangesAsync(token);
                service.Purge(credential);
            }

            return TypedResults.NoContent();
        });
        group.MapPost("{id}", static async Task<Results<NoContent, Conflict>> (string id, OAuth2CredentialRequest request, PulseDbContext context, EncryptionService encryptionService, CancellationToken token) =>
        {
            OAuth2Credentials value = new() { Id = id, TokenEndpoint = request.TokenEndpoint, ClientId = request.ClientId, ClientSecret = encryptionService.Encrypt(request.ClientSecret), Scopes = request.Scopes };
            try
            {
                context.OAuth2Credentials.Add(value);
                await context.SaveChangesAsync(token);
                return TypedResults.NoContent();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                return TypedResults.Conflict();
            }
        });
        group.MapPut("{id}", static async Task<Results<NoContent, NotFound, Conflict>> (string id, OAuth2CredentialRequest request, PulseDbContext context, OAuth2CredentialsService service, EncryptionService encryptionService, CancellationToken token) =>
        {
            OAuth2Credentials? existing = await context.OAuth2Credentials.FindAsync([OAuth2Credentials.Partition, id], token);
            if (existing is null)
            {
                return TypedResults.NotFound();
            }

            existing.TokenEndpoint = request.TokenEndpoint;
            existing.ClientId = request.ClientId;
            existing.Scopes = request.Scopes;
            if (!string.IsNullOrEmpty(request.ClientSecret))
            {
                existing.ClientSecret = encryptionService.Encrypt(request.ClientSecret);
            }

            try
            {
                context.OAuth2Credentials.Update(existing);
                await context.SaveChangesAsync(token);
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                return TypedResults.Conflict();
            }

            service.Purge(existing);
            return TypedResults.NoContent();
        });
    }

    private static void MapBasicAuth(RouteGroupBuilder builder)
    {
        var group = builder.MapGroup("basic");
        group.MapDelete("{id}", static async Task<NoContent> (string id, PulseDbContext context, CancellationToken token) =>
        {
            BasicCredentials? value = await context.BasicCredentials.FindAsync([BasicCredentials.Partition, id], token);
            if (value is not null)
            {
                context.BasicCredentials.Remove(value);
                await context.SaveChangesAsync(token);
            }

            return TypedResults.NoContent();
        });
        group.MapPost("{id}", static async Task<Results<NoContent, Conflict>> (string id, BasicCredentialRequest request, PulseDbContext context, EncryptionService encryptionService, CancellationToken token) =>
        {
            BasicCredentials value = new() { Id = id, Username = request.Username ?? "", Password = encryptionService.Encrypt(request.Password) };
            try
            {
                context.BasicCredentials.Add(value);
                await context.SaveChangesAsync(token);
                return TypedResults.NoContent();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                return TypedResults.Conflict();
            }
        });
        group.MapPut("{id}", static async Task<Results<NoContent, NotFound, Conflict>> (string id, BasicCredentialRequest request, PulseDbContext context, EncryptionService encryptionService, CancellationToken token) =>
        {
            BasicCredentials? value = await context.BasicCredentials.FindAsync([BasicCredentials.Partition, id], token);
            if (value is null)
            {
                return TypedResults.NotFound();
            }

            value.Username = request.Username ?? "";
            if (!string.IsNullOrEmpty(request.Password))
            {
                value.Password = encryptionService.Encrypt(request.Password);
            }

            try
            {
                context.BasicCredentials.Update(value);
                await context.SaveChangesAsync(token);
                return TypedResults.NoContent();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                return TypedResults.Conflict();
            }
        });
    }

    private static void MapApiKeyAuth(RouteGroupBuilder builder)
    {
        var group = builder.MapGroup("apikey");
        group.MapDelete("{id}", static async Task<NoContent> (string id, PulseDbContext context, CancellationToken token) =>
        {
            ApiKeyCredentials? value = await context.ApiKeyCredentials.FindAsync([ApiKeyCredentials.Partition, id], token);
            if (value is not null)
            {
                context.ApiKeyCredentials.Remove(value);
                await context.SaveChangesAsync(token);
            }

            return TypedResults.NoContent();
        });
        group.MapPost("{id}", static async Task<Results<NoContent, Conflict>> (string id, ApiKeyCredentialRequest request, PulseDbContext context, EncryptionService encryptionService, CancellationToken token) =>
        {
            ApiKeyCredentials value = new() { Id = id, Header = request.Header, ApiKey = encryptionService.Encrypt(request.ApiKey) };
            try
            {
                context.ApiKeyCredentials.Add(value);
                await context.SaveChangesAsync(token);
                return TypedResults.NoContent();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                return TypedResults.Conflict();
            }
        });
        group.MapPut("{id}", static async Task<Results<NoContent, NotFound, Conflict>> (string id, ApiKeyCredentialRequest request, PulseDbContext context, EncryptionService encryptionService, CancellationToken token) =>
        {
            ApiKeyCredentials? value = await context.ApiKeyCredentials.FindAsync([ApiKeyCredentials.Partition, id], token);
            if (value is null)
            {
                return TypedResults.NotFound();
            }

            value.Header = request.Header;
            if (!string.IsNullOrEmpty(request.ApiKey))
            {
                value.ApiKey = encryptionService.Encrypt(request.ApiKey);
            }

            try
            {
                context.ApiKeyCredentials.Update(value);
                await context.SaveChangesAsync(token);
                return TypedResults.NoContent();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                return TypedResults.Conflict();
            }
        });
    }
}
