using Azure;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Http.HttpResults;
using PulseGuard.Entities;
using PulseGuard.Models.Admin;
using System.Security.Claims;
using TableStorage;

namespace PulseGuard.Routes.Admin;

internal sealed class AdminUserRoutes
{
    internal static void Map(RouteGroupBuilder builder)
    {
        builder.MapGet("", static (PulseContext context) => TypedResults.Ok(context.Settings.WhereUser().Select(x => new UserEntry(x))));

        builder.MapGet("{id}", static async Task<Results<Ok<UserEntry>, NotFound>> (string id, PulseContext context, CancellationToken token) =>
        {
            User? user = await context.Settings.FindUserAsync(id, token);

            if (user is null)
            {
                return TypedResults.NotFound();
            }

            UserEntry result = new(user);
            return TypedResults.Ok(result);
        });

        builder.MapDelete("{id}", static async Task<Results<NoContent, NotFound>> (string id, PulseContext context, ILogger<AdminUserRoutes> logger, CancellationToken token) =>
        {
            User? user = await context.Settings.FindUserAsync(id, token);

            if (user is null)
            {
                return TypedResults.NotFound();
            }

            await context.Settings.DeleteEntityAsync(user, token);
            logger.DeletedUser(id);

            return TypedResults.NoContent();
        });

        builder.MapPut("{id}", static async Task<Results<NoContent, BadRequest<string>, NotFound, Conflict>> (string id, UserCreateOrUpdateRequest request, PulseContext context, ILogger<AdminUserRoutes> logger, ClaimsPrincipal currentUser, CancellationToken token) =>
        {
            if (request.Roles is not null)
            {
                IEnumerable<string> myRoles = currentUser.Identities.SelectMany(i => i.FindAll(i.RoleClaimType)).Select(r => r.Value);
                if (!myRoles.Contains("Owner") && request.Roles.Except(myRoles).Any())
                {
                    return TypedResults.BadRequest("You're only allowed to give roles you have yourself.");
                }
            }

            User? user = await context.Settings.FindUserAsync(id, token);

            if (user is null)
            {
                return TypedResults.NotFound();
            }

            user.Roles = request.GetRoles();
            user.Nickname = request.Nickname;

            try
            {
                await context.Settings.UpdateEntityAsync(user, user.ETag, TableUpdateMode.Replace, token);
                logger.UpdatedUser(user.UserId);
                return TypedResults.NoContent();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorUpdatingUser(ex, user.UserId);
                return TypedResults.Conflict();
            }
        });

        builder.MapPut("{id}/name", static async Task<Results<NoContent, NotFound, Conflict>> (string id, RenameUserRequest request, PulseContext context, ILogger<AdminUserRoutes> logger, CancellationToken token) =>
        {
            User? user = await context.Settings.FindUserAsync(id, token);

            if (user is null)
            {
                return TypedResults.NotFound();
            }

            user.Nickname = request.Nickname;

            try
            {
                await context.Settings.UpdateEntityAsync(user, user.ETag, TableUpdateMode.Replace, token);
                logger.RenamedUser(id);

                return TypedResults.NoContent();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorRenamingUser(ex, id);
                return TypedResults.Conflict();
            }
        });

        builder.MapPost("{id}", static async Task<Results<Created, Conflict>> (string id, UserCreateOrUpdateRequest request, PulseContext context, ILogger<AdminUserRoutes> logger, CancellationToken token) =>
        {
            User user = new()
            {
                UserId = id,
                Nickname = request.Nickname,
                Roles = request.GetRoles()
            };

            try
            {
                await context.Settings.AddEntityAsync(user, token);
                logger.CreatedUser(user.UserId);

                return TypedResults.Created();
            }
            catch (RequestFailedException ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorCreatingUser(ex, user.UserId);
                return TypedResults.Conflict();
            }
        });
    }
}
