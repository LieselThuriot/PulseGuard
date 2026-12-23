using Azure;
using Microsoft.AspNetCore.Http.HttpResults;
using PulseGuard.Entities;
using PulseGuard.Infrastructure;
using PulseGuard.Models.Admin;
using PulseGuard.Services;
using TableStorage;
using TableStorage.Linq;

namespace PulseGuard.Routes.Admin;

internal static class AdminCredentialRoutes
{
    internal static void Map(RouteGroupBuilder builder)
    {
        builder.MapGet("ids", static (PulseContext context) => TypedResults.Ok(context.Credentials.Select(x => new CredentialOverview(x.PartitionKey.ToCredentialType(), x.RowKey))));

        var creds = builder.MapGroup("").RequireAuthorization(AuthSetup.CredentialsPolicy);

        creds.MapGet("", static async Task<Ok<IEnumerable<CredentialEntry>>> (PulseContext context, CancellationToken token) =>
        {
            var credentials = await context.Credentials.ToListAsync(token);
            var entries = credentials.Select(x => x.SwitchCaseOrDefault<CredentialEntry>(static x => new OAuth2CredentialEntry(x.Id, x.TokenEndpoint, x.ClientId, x.Scopes),
                                                                                         static x => new BasicCredentialEntry(x.Id, x.Username),
                                                                                         static x => new ApiKeyCredentialEntry(x.Id, x.Header)));
            return TypedResults.Ok(entries);
        });

        MapOAuth2Auth(creds);
        MapBasicAuth(creds);
        MapApiKeyAuth(creds);
    }

    private static void MapOAuth2Auth(RouteGroupBuilder builder)
    {
        var oauth2 = builder.MapGroup("oauth2");
        oauth2.MapDelete("{id}", static async Task<NoContent> (string id, PulseContext context, OAuth2CredentialsService service, CancellationToken token) =>
        {
            var credential = await context.Credentials.FindOAuth2CredentialsAsync(id, token);

            if (credential is not null)
            {
                await context.Credentials.DeleteEntityAsync(credential, token);
                service.Purge(credential);
            }

            return TypedResults.NoContent();
        });

        oauth2.MapPost("{id}", static async Task<Results<NoContent, Conflict>> (string id, OAuth2CredentialRequest request, PulseContext context, EncryptionService encryptionService, CancellationToken token) =>
        {
            OAuth2Credentials credentials = new()
            {
                Id = id,
                TokenEndpoint = request.TokenEndpoint,
                ClientId = request.ClientId,
                ClientSecret = encryptionService.Encrypt(request.ClientSecret),
                Scopes = request.Scopes
            };

            try
            {
                await context.Credentials.AddEntityAsync(credentials, token);
                return TypedResults.NoContent();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                return TypedResults.Conflict();
            }
        });

        oauth2.MapPut("{id}", static async Task<Results<NoContent, NotFound, Conflict>> (string id, OAuth2CredentialRequest request, PulseContext context, OAuth2CredentialsService service, EncryptionService encryptionService, CancellationToken token) =>
        {
            var existing = await context.Credentials.FindOAuth2CredentialsAsync(id, token);

            OAuth2Credentials credentials = new()
            {
                Id = id,
                TokenEndpoint = request.TokenEndpoint,
                ClientId = request.ClientId,
                Scopes = request.Scopes
            };

            if (!string.IsNullOrEmpty(request.ClientSecret))
            {
                credentials.ClientSecret = encryptionService.Encrypt(request.ClientSecret);
            }

            try
            {
                await context.Credentials.UpdateEntityAsync(credentials, token);
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                return TypedResults.Conflict();
            }

            if (existing is not null)
            {
                service.Purge(existing);
            }

            return TypedResults.NoContent();
        });
    }

    private static void MapBasicAuth(RouteGroupBuilder builder)
    {
        var basic = builder.MapGroup("basic");
        basic.MapDelete("{id}", static async Task<NoContent> (string id, PulseContext context, CancellationToken token) =>
        {
            await context.Credentials.DeleteBasicCredentialsAsync(id, token);
            return TypedResults.NoContent();
        });

        basic.MapPost("{id}", static async Task<Results<NoContent, Conflict>> (string id, BasicCredentialRequest request, PulseContext context, EncryptionService encryptionService, CancellationToken token) =>
        {
            BasicCredentials credentials = new()
            {
                Id = id,
                Username = request.Username ?? "",
                Password = encryptionService.Encrypt(request.Password)
            };

            try
            {
                await context.Credentials.AddEntityAsync(credentials, token);
                return TypedResults.NoContent();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                return TypedResults.Conflict();
            }
        });

        basic.MapPut("{id}", static async Task<Results<NoContent, NotFound, Conflict>> (string id, BasicCredentialRequest request, PulseContext context, EncryptionService encryptionService, CancellationToken token) =>
        {
            BasicCredentials credentials = new()
            {
                Id = id,
                Username = request.Username ?? ""
            };

            if (!string.IsNullOrEmpty(request.Password))
            {
                credentials.Password = encryptionService.Encrypt(request.Password);
            }

            try
            {
                await context.Credentials.UpdateEntityAsync(credentials, token);
                return TypedResults.NoContent();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                return TypedResults.Conflict();
            }
        });
    }

    private static void MapApiKeyAuth(RouteGroupBuilder builder)
    {
        var apikey = builder.MapGroup("apikey");
        apikey.MapDelete("{id}", static async Task<NoContent> (string id, PulseContext context, CancellationToken token) =>
        {
            await context.Credentials.DeleteApiKeyCredentialsAsync(id, token);
            return TypedResults.NoContent();
        });

        apikey.MapPost("{id}", static async Task<Results<NoContent, Conflict>> (string id, ApiKeyCredentialRequest request, PulseContext context, EncryptionService encryptionService, CancellationToken token) =>
        {
            ApiKeyCredentials credentials = new()
            {
                Id = id,
                Header = request.Header,
                ApiKey = encryptionService.Encrypt(request.ApiKey)
            };

            try
            {
                await context.Credentials.AddEntityAsync(credentials, token);
                return TypedResults.NoContent();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                return TypedResults.Conflict();
            }
        });

        apikey.MapPut("{id}", static async Task<Results<NoContent, NotFound, Conflict>> (string id, ApiKeyCredentialRequest request, PulseContext context, EncryptionService encryptionService, CancellationToken token) =>
        {
            ApiKeyCredentials credentials = new()
            {
                Id = id,
                Header = request.Header
            };

            if (!string.IsNullOrEmpty(request.ApiKey))
            {
                credentials.ApiKey = encryptionService.Encrypt(request.ApiKey);
            }

            try
            {
                await context.Credentials.UpdateEntityAsync(credentials, token);
                return TypedResults.NoContent();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                return TypedResults.Conflict();
            }
        });
    }
}
