using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using PulseGuard.Agents;
using PulseGuard.Entities;
using PulseGuard.Models;
using PulseGuard.Models.Admin;
using PulseGuard.Services;
using TableStorage.Linq;

namespace PulseGuard.Routes.Admin;

internal static class AdminDiscoveryRoutes
{
    internal static void Map(RouteGroupBuilder builder)
    {
        var azure = builder.MapGroup("azure");

        azure.MapGet("subscriptions", static async Task<Results<Ok<IReadOnlyList<AzureSubscriptionOption>>, JsonHttpResult<string>>> (AdminDiscoveryService discoveryService, CancellationToken token) =>
        {
            try
            {
                IReadOnlyList<AzureSubscriptionOption> subscriptions = await discoveryService.GetAzureSubscriptionsAsync(token);
                return TypedResults.Ok(subscriptions);
            }
            catch (AdminDiscoveryException ex)
            {
                return TypedResults.Json(ex.Message, statusCode: StatusCodes.Status502BadGateway);
            }
        });

        azure.MapGet("subscriptions/{subscriptionId}/workspaces", static async Task<Results<Ok<IReadOnlyList<LogAnalyticsWorkspaceOption>>, BadRequest<string>, JsonHttpResult<string>>> (string subscriptionId, AdminDiscoveryService discoveryService, CancellationToken token) =>
        {
            if (!AdminDiscoveryService.IsValidGuid(subscriptionId))
            {
                return TypedResults.BadRequest("Invalid subscription ID.");
            }

            try
            {
                IReadOnlyList<LogAnalyticsWorkspaceOption> workspaces = await discoveryService.GetLogAnalyticsWorkspacesAsync(subscriptionId, token);
                return TypedResults.Ok(workspaces);
            }
            catch (AdminDiscoveryException ex)
            {
                return TypedResults.Json(ex.Message, statusCode: StatusCodes.Status502BadGateway);
            }
        });

        azure.MapGet("workspaces/{workspaceId}/applications", static async Task<Results<Ok<IReadOnlyList<string>>, BadRequest<string>, JsonHttpResult<string>>> (string workspaceId, AdminDiscoveryService discoveryService, CancellationToken token) =>
        {
            if (!AdminDiscoveryService.IsValidGuid(workspaceId))
            {
                return TypedResults.BadRequest("Invalid workspace ID.");
            }

            try
            {
                IReadOnlyList<string> applications = await discoveryService.GetWorkspaceApplicationsAsync(workspaceId, token);
                return TypedResults.Ok(applications);
            }
            catch (AdminDiscoveryException ex)
            {
                return TypedResults.Json(ex.Message, statusCode: StatusCodes.Status502BadGateway);
            }
        });

        azure.MapGet("subscriptions/{subscriptionId}/webapps", static async Task<Results<Ok<IReadOnlyList<AzureWebAppOption>>, BadRequest<string>, JsonHttpResult<string>>> (string subscriptionId, AdminDiscoveryService discoveryService, CancellationToken token) =>
        {
            if (!AdminDiscoveryService.IsValidGuid(subscriptionId))
            {
                return TypedResults.BadRequest("Invalid subscription ID.");
            }

            try
            {
                IReadOnlyList<AzureWebAppOption> webApps = await discoveryService.GetAzureWebAppsAsync(subscriptionId, token);
                return TypedResults.Ok(webApps);
            }
            catch (AdminDiscoveryException ex)
            {
                return TypedResults.Json(ex.Message, statusCode: StatusCodes.Status502BadGateway);
            }
        });

        var devops = builder.MapGroup("devops");

        devops.MapGet("organizations", static async Task<Ok<IReadOnlyList<string>>> (PulseContext context, IOptions<PulseOptions> pulseOptions, CancellationToken token) =>
        {
            List<string> knownOrganizations = await context.AgentConfigurations
                .Where(x => x.Type == nameof(AgentCheckType.DevOpsDeployment) || x.Type == nameof(AgentCheckType.DevOpsRelease))
                .SelectFields(x => new { x.Location })
                .Select(x => x.Location)
                .Distinct()
                .ToListAsync(token);

            IReadOnlyList<string> organizations = AdminDiscoveryService.MergeDevOpsOrganizations(knownOrganizations, pulseOptions.Value.DevOpsOrganizations);
            return TypedResults.Ok(organizations);
        });

        devops.MapPost("projects", static async Task<Results<Ok<IReadOnlyList<string>>, BadRequest<string>, JsonHttpResult<string>>> (DevOpsProjectsDiscoveryRequest request, AdminDiscoveryService discoveryService, CancellationToken token) =>
        {
            try
            {
                IReadOnlyList<string> projects = await discoveryService.GetDevOpsProjectsAsync(request, token);
                return TypedResults.Ok(projects);
            }
            catch (ArgumentException ex)
            {
                return TypedResults.BadRequest(ex.Message);
            }
            catch (AdminDiscoveryException ex)
            {
                return TypedResults.Json(ex.Message, statusCode: StatusCodes.Status502BadGateway);
            }
        });

        devops.MapPost("deployments", static async Task<Results<Ok<DevOpsDeploymentDiscoveryResult>, BadRequest<string>, JsonHttpResult<string>>> (DevOpsDiscoveryRequest request, AdminDiscoveryService discoveryService, CancellationToken token) =>
        {
            try
            {
                DevOpsDeploymentDiscoveryResult result = await discoveryService.GetDevOpsDeploymentOptionsAsync(request, token);
                return TypedResults.Ok(result);
            }
            catch (ArgumentException ex)
            {
                return TypedResults.BadRequest(ex.Message);
            }
            catch (AdminDiscoveryException ex)
            {
                return TypedResults.Json(ex.Message, statusCode: StatusCodes.Status502BadGateway);
            }
        });

        devops.MapPost("releases", static async Task<Results<Ok<DevOpsReleaseDiscoveryResult>, BadRequest<string>, JsonHttpResult<string>>> (DevOpsDiscoveryRequest request, AdminDiscoveryService discoveryService, CancellationToken token) =>
        {
            try
            {
                DevOpsReleaseDiscoveryResult result = await discoveryService.GetDevOpsReleaseOptionsAsync(request, token);
                return TypedResults.Ok(result);
            }
            catch (ArgumentException ex)
            {
                return TypedResults.BadRequest(ex.Message);
            }
            catch (AdminDiscoveryException ex)
            {
                return TypedResults.Json(ex.Message, statusCode: StatusCodes.Status502BadGateway);
            }
        });
    }
}
