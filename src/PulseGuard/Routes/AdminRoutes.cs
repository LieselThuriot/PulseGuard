using PulseGuard.Infrastructure;
using PulseGuard.Models;
using PulseGuard.Routes.Admin;
using System.Security.Claims;

namespace PulseGuard.Routes;

public static class AdminRoutes
{
    private const string UserEndpoint = "api/1.0/user";

    extension(IEndpointRouteBuilder builder)
    {
        public void MapAdministration(bool authorized)
        {
            if (!authorized)
            {
                EmptyUserInfo emptyUserInfoInstance = new();
                builder.MapGet(UserEndpoint, () => TypedResults.Ok(emptyUserInfoInstance));
                return;
            }

            builder.MapGet(UserEndpoint, static (ClaimsPrincipal user) => TypedResults.Ok(new UserInfo(
                user.Identity?.Name,
                user.FindFirstValue("firstname"),
                user.FindFirstValue("lastname"),
                user.Identities.SelectMany(i => i.FindAll(i.RoleClaimType)).Select(r => r.Value)
            )));

            var appGroup = builder.MapGroup("api/1.0/admin").RequireAuthorization(AuthSetup.AdministratorPolicy);

            var configurations = appGroup.MapGroup("configurations").WithTags("Admin", "Overview");
            AdminOverviewRoutes.Map(configurations);
            AdminPulseConfigRoutes.Map(configurations.MapGroup("pulse").WithTags("Admin", "PulseConfigurations"));
            AdminAgentConfigRoutes.Map(configurations.MapGroup("agent").WithTags("Admin", "AgentConfigurations"));

            AdminWebhookRoutes.Map(appGroup.MapGroup("webhooks").WithTags("Admin", "Webhooks"));
            AdminUserRoutes.Map(appGroup.MapGroup("users").WithTags("Admin", "Users"));
            AdminCredentialRoutes.Map(appGroup.MapGroup("credentials").WithTags("Admin", "Credentials"));
            AdminDiscoveryRoutes.Map(appGroup.MapGroup("discovery").WithTags("Admin", "Discovery"));
            AdminApiKeyRoutes.Map(appGroup.MapGroup("api-keys").WithTags("Admin", "API Keys").RequireAuthorization(AuthSetup.ApiKeyPolicy));
        }
    }
}
