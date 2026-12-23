using PulseGuard.Entities;
using PulseGuard.Models;
using PulseGuard.Services;

namespace PulseGuard.Agents.Implementations;

/// <summary>
/// For YAML pipelines using Environments and Deployments
/// </summary>
public sealed class DevOpsDeploymentAgent(HttpClient client, IReadOnlyList<PulseAgentConfiguration> options, AuthHeader? authorization, ILogger<AgentCheck> logger) : HttpAgentCheck(client, options, authorization)
{
    private readonly ILogger<AgentCheck> _logger = logger;

    public override Task<IReadOnlyList<AgentReport>> CheckAsync(CancellationToken token)
    {
        DateTimeOffset window = AgentConstants.GetDeploymentWindow();
        return IterateEnvironments(window, token);
    }

    private async Task<IReadOnlyList<AgentReport>> IterateEnvironments(DateTimeOffset window, CancellationToken token)
    {
        List<AgentReport> reports = [];
        Dictionary<(string project, string team, int buildId), (string? author, string? commitId, string? buildNumber)> enrichmentCache = [];

        foreach (var environmentGroup in Options.GroupBy(o => (project: o.Location, team: o.ApplicationName, environmentId: o.SubscriptionId, headers: o.Headers)))
        {
            var (project, team, environmentId, headers) = environmentGroup.Key;

            try
            {
                await HandleEnvironment(window, reports, enrichmentCache, environmentGroup, project, team, environmentId, headers, token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.ErrorProcessingDeploymentsDevOps(ex, environmentGroup.Key.project, environmentGroup.Key.team, environmentGroup.Key.environmentId);
            }
        }

        return reports;
    }

    private async Task HandleEnvironment(DateTimeOffset window, List<AgentReport> reports, Dictionary<(string project, string team, int buildId), (string? author, string? commitId, string? buildNumber)> enrichmentCache, IGrouping<(string project, string team, string environmentId, string headers), PulseAgentConfiguration> environmentGroup, string project, string team, string environmentId, string headers, CancellationToken token)
    {
        List<(string name, string values)> headerList = [.. PulseAgentConfiguration.ParseHeaders(headers)];

        EnvironmentDeploymentRecords? response = await GetDeployments(project, team, environmentId, headerList, token).ConfigureAwait(false);

        if (response?.Value is null)
        {
            return;
        }

        ILookup<int, EnvironmentDeploymentRecord> deploymentRecords = response.Value.Where(x => x.StartTime >= window && x.Definition?.Id is not null && x.Result is not "cancelled")
                                                                                    .ToLookup(x => x.Definition.Id.GetValueOrDefault());

        await IterateBuilds(reports, enrichmentCache, environmentGroup, project, team, headerList, deploymentRecords, token);
    }

    private async Task IterateBuilds(List<AgentReport> reports, Dictionary<(string project, string team, int buildId), (string? author, string? commitId, string? buildNumber)> enrichmentCache, IGrouping<(string project, string team, string environmentId, string headers), PulseAgentConfiguration> environmentGroup, string project, string team, IEnumerable<(string name, string values)> headerList, ILookup<int, EnvironmentDeploymentRecord> deploymentRecords, CancellationToken token)
    {
        foreach (var buildGroup in environmentGroup.GroupBy(o => o.BuildDefinitionId.GetValueOrDefault()))
        {
            foreach (EnvironmentDeploymentRecord? deployment in deploymentRecords[buildGroup.Key])
            {
                string? author = null;
                string? commitId = null;
                string? buildNumber = null;

                if (deployment.Owner?.Id is int buildId)
                {
                    (string project, string team, int buildId) cacheKey = (project, team, buildId);
                    if (!enrichmentCache.TryGetValue(cacheKey, out (string? author, string? commitId, string? buildNumber) cached))
                    {
                        cached = await GetEnrichments(project, team, buildId, headerList, token);
                        enrichmentCache[cacheKey] = cached;
                    }

                    (author, commitId, buildNumber) = cached;
                }

                var reportsToAdd = buildGroup.Select(option => new DeploymentAgentReport(option,
                                                                                         author,
                                                                                         deployment.Result,
                                                                                         deployment.StartTime,
                                                                                         deployment.FinishTime,
                                                                                         "Deployment",
                                                                                         commitId,
                                                                                         buildNumber));
                reports.AddRange(reportsToAdd);
            }
        }
    }

    private async Task<EnvironmentDeploymentRecords?> GetDeployments(string project, string team, string environmentId, IEnumerable<(string name, string values)> headers, CancellationToken token)
    {
        // Requires Read access to Environments and Deployments
        string environmentUrl = $"https://dev.azure.com/{Uri.EscapeDataString(project)}/{Uri.EscapeDataString(team)}/_apis/distributedtask/environments/{Uri.EscapeDataString(environmentId)}/environmentdeploymentrecords?api-version=7.1&top=5";

        using HttpResponseMessage result = await Get(environmentUrl, headers, token);

        if (!result.IsSuccessStatusCode)
        {
            _logger.FailedToRetrieveDeploymentRecordsDevOps(environmentId, (int)result.StatusCode);
            return null;
        }

        return await PulseSerializerContext.Default.EnvironmentDeploymentRecords.DeserializeAsync(result, token);
    }

    private async Task<(string? author, string? commitId, string? buildNumber)> GetEnrichments(string project, string team, int buildId, IEnumerable<(string name, string values)> headers, CancellationToken token)
    {
        try
        {
            // Requires Read access to Builds
            string buildUrl = $"https://dev.azure.com/{Uri.EscapeDataString(project)}/{Uri.EscapeDataString(team)}/_apis/build/builds/{buildId}?api-version=7.1";

            using var buildResult = await Get(buildUrl, headers, token);

            if (buildResult.IsSuccessStatusCode)
            {
                EnvironmentDeploymentBuildRecord? buildRecord = await PulseSerializerContext.Default.EnvironmentDeploymentBuildRecord.DeserializeAsync(buildResult, token);
                if (buildRecord is not null)
                {
                    string? author = buildRecord.RequestedFor?.DisplayName ?? buildRecord.RequestedFor?.UniqueName;
                    string? commitId = buildRecord.SourceVersion;
                    string? buildNumber = buildRecord.BuildNumber;
                    return (author, commitId, buildNumber);
                }
            }
            else
            {
                _logger.FailedToRetrieveBuildEnrichments(buildId.ToString(), (int)buildResult.StatusCode);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.ErrorRetrievingBuildEnrichments(ex, buildId.ToString());
        }

        return default;
    }
}

public sealed record EnvironmentDeploymentRecords(List<EnvironmentDeploymentRecord>? Value);
public sealed record EnvironmentDeploymentRecord(string Result, DateTimeOffset StartTime, DateTimeOffset? FinishTime, EnvironmentDeploymentOwner Owner, EnvironmentDeploymentDefinition Definition);
public sealed record EnvironmentDeploymentOwner(int? Id);
public sealed record EnvironmentDeploymentDefinition(int? Id);

public sealed record EnvironmentDeploymentBuildRecord(string? SourceVersion, EnvironmentDeploymentBuildRequestedfor? RequestedFor, string? BuildNumber);
public sealed record EnvironmentDeploymentBuildRequestedfor(string? DisplayName, string? UniqueName);