using Azure;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Http.HttpResults;
using PulseGuard.Entities;
using PulseGuard.Models.Admin;
using System.Security.Claims;

namespace PulseGuard.Routes.Admin;

internal sealed class AdminUserRoutes
{
    internal static void Map(RouteGroupBuilder builder)
    {
        builder.MapGet("", static (PulseDbContext context) => TypedResults.Ok(context.Users.Select(x => new UserEntry(x))));

        builder.MapGet("{id}", static async Task<Results<Ok<UserEntry>, NotFound>> (string id, PulseDbContext context, CancellationToken token) =>
        {
            User? user = await context.Users.FindAsync([User.Partition, id], token);

            if (user is null)
            {
                return TypedResults.NotFound();
            }

            UserEntry result = new(user);
            return TypedResults.Ok(result);
        });

        builder.MapDelete("{id}", static async Task<Results<NoContent, NotFound>> (string id, PulseDbContext context, ILogger<AdminUserRoutes> logger, CancellationToken token) =>
        {
            User? user = await context.Users.FindAsync([User.Partition, id], token);

            if (user is null)
            {
                return TypedResults.NotFound();
            }

            context.Users.Remove(user);
            await context.SaveChangesAsync(token);
            logger.DeletedUser(id);

            return TypedResults.NoContent();
        });

        builder.MapPut("{id}", static async Task<Results<NoContent, BadRequest<string>, NotFound, Conflict>> (string id, UserCreateOrUpdateRequest request, PulseDbContext context, ILogger<AdminUserRoutes> logger, ClaimsPrincipal currentUser, CancellationToken token) =>
        {
            if (request.Roles is not null)
            {
                IEnumerable<string> myRoles = currentUser.Identities.SelectMany(i => i.FindAll(i.RoleClaimType)).Select(r => r.Value);
                if (!myRoles.Contains("Owner") && request.Roles.Except(myRoles).Any())
                {
                    return TypedResults.BadRequest("You're only allowed to give roles you have yourself.");
                }
            }

            User? user = await context.Users.FindAsync([User.Partition, id], token);

            if (user is null)
            {
                return TypedResults.NotFound();
            }

            user.Roles = request.GetRoles();
            user.Nickname = request.Nickname;

            try
            {
                context.Users.Update(user);
                await context.SaveChangesAsync(token);
                logger.UpdatedUser(user.UserId);
                return TypedResults.NoContent();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorUpdatingUser(ex, user.UserId);
                return TypedResults.Conflict();
            }
        });

        builder.MapPut("{id}/name", static async Task<Results<NoContent, NotFound, Conflict>> (string id, RenameUserRequest request, PulseDbContext context, ILogger<AdminUserRoutes> logger, CancellationToken token) =>
        {
            User? user = await context.Users.FindAsync([User.Partition, id], token);

            if (user is null)
            {
                return TypedResults.NotFound();
            }

            user.Nickname = request.Nickname;

            try
            {
                context.Users.Update(user);
                await context.SaveChangesAsync(token);
                logger.RenamedUser(id);

                return TypedResults.NoContent();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageNotFound(ex))
            {
                return TypedResults.NotFound();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorRenamingUser(ex, id);
                return TypedResults.Conflict();
            }
        });

        builder.MapPost("{id}", static async Task<Results<Created, Conflict>> (string id, UserCreateOrUpdateRequest request, PulseDbContext context, ILogger<AdminUserRoutes> logger, CancellationToken token) =>
        {
            User user = new()
            {
                UserId = id,
                Nickname = request.Nickname,
                Roles = request.GetRoles()
            };

            try
            {
                context.Users.Add(user);
                await context.SaveChangesAsync(token);
                logger.CreatedUser(user.UserId);

                return TypedResults.Created();
            }
            catch (Exception ex) when (AdminRouteHelpers.IsStorageConflict(ex))
            {
                logger.ErrorCreatingUser(ex, user.UserId);
                return TypedResults.Conflict();
            }
        });
    }
}
