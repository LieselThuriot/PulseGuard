using Azure.ResourceManager;
using Azure.ResourceManager.AppService;
using PulseGuard.Entities;
using PulseGuard.Models;
using System.Globalization;

namespace PulseGuard.Agents.Implementations;

public sealed class WebAppDeploymentAgent(ArmClient client, IReadOnlyList<PulseAgentConfiguration> options, ILogger<AgentCheck> logger) : AgentCheck(options)
{
    private enum DeploymentStatus
    {
        Pending = 0,
        Building = 1,
        Deploying = 2,
        Failed = 3,
        Succeeded = 4
    }

    private readonly ArmClient _client = client;
    private readonly ILogger<AgentCheck> _logger = logger;

    public override Task<IReadOnlyList<AgentReport>> CheckAsync(CancellationToken token)
    {
        DateTimeOffset window = AgentConstants.GetDeploymentWindow();
        return IterateDeployments(window, token);
    }

    private async Task<IReadOnlyList<AgentReport>> IterateDeployments(DateTimeOffset window, CancellationToken token)
    {
        List<AgentReport> reports = [];
        foreach (PulseAgentConfiguration option in Options)
        {
            try
            {
                string subscriptionId = option.SubscriptionId;
                string resourceGroupName = option.Location;
                string name = option.ApplicationName;

                var resourceId = WebSiteResource.CreateResourceIdentifier(subscriptionId, resourceGroupName, name);
                var website = await _client.GetWebSiteResource(resourceId).GetAsync(token);

                if (!website.HasValue)
                {
                    _logger.WebAppNotFound(resourceId.ToString());
                    continue;
                }

                var deployments = website.Value.GetSiteDeployments();
                var query = deployments.GetAllAsync(token)
                                       .Where(x => x.HasData)
                                       .Select(x => x.Data)
                                       .Where(x => x.StartOn.HasValue && x.EndOn.HasValue && x.Status.HasValue)
                                       .Where(x => x.StartOn >= window)
                                       .WithCancellation(token);

                await foreach (WebAppDeploymentData deployment in query)
                {
                    DateTimeOffset start = deployment.StartOn.GetValueOrDefault();
                    DateTimeOffset? end = deployment.EndOn;

                    int rawStatus = deployment.Status.GetValueOrDefault();
                    var status = (DeploymentStatus)rawStatus;
                    string statusText = Enum.IsDefined(status) ? status.ToString() : rawStatus.ToString(CultureInfo.InvariantCulture);

                    (string? type, string? commit, string? buildNumber) = GetEnrichments(deployment);

                    DeploymentAgentReport report = new(option,
                                                       deployment.Author,
                                                       statusText,
                                                       start,
                                                       end,
                                                       type,
                                                       commit,
                                                       buildNumber);
                    reports.Add(report);
                }
            }
            catch (Exception innerException) when (innerException is not OperationCanceledException)
            {
                _logger.ErrorCheckingDeploymentAgent(innerException);
            }
        }

        return reports;
    }

    private (string? type, string? commit, string? buildNumber) GetEnrichments(WebAppDeploymentData deployment)
    {
        try
        {
            if (!string.IsNullOrEmpty(deployment.Message) &&
                PulseSerializerContext.Default.DeploymentMessageData.Deserialize(deployment.Message) is DeploymentMessageData messageData)
            {
                return (messageData.Type, messageData.CommitId, messageData.BuildNumber);
            }
        }
        catch (Exception ex)
        {
            _logger.FailedToDeserializeDeploymentMessage(ex, deployment.Message);
        }

        return default;
    }
}

public sealed record DeploymentMessageData(string? Type, string? CommitId, string? BuildNumber);