using System.Text.Json.Serialization;

namespace PulseGuard.Models.Admin;

public sealed record AzureSubscriptionOption(string SubscriptionId, string DisplayName);

public sealed record LogAnalyticsWorkspaceOption(string WorkspaceId, string Name, string ResourceGroup);

public sealed record AzureWebAppOption(string Name, string ResourceGroup, string SubscriptionId);

public sealed record DevOpsDiscoveryRequest(string Organization, string Project, CredentialOverview? Credential, Dictionary<string, string>? Headers);

public sealed record DevOpsOrganizationDiscoveryRequest(CredentialOverview? Credential, Dictionary<string, string>? Headers);

public sealed record DevOpsProjectsDiscoveryRequest(string Organization, CredentialOverview? Credential, Dictionary<string, string>? Headers);

public sealed record DevOpsOption(int Id, string Name);

public sealed record DevOpsDeploymentDiscoveryResult(IReadOnlyList<DevOpsOption> Environments, IReadOnlyList<DevOpsOption> BuildDefinitions);

public sealed record DevOpsReleaseDefinitionOption(int Id, string Name, IReadOnlyList<string> Stages);

public sealed record DevOpsReleaseDiscoveryResult(IReadOnlyList<DevOpsReleaseDefinitionOption> ReleaseDefinitions);

public sealed class DevOpsProfileResponse
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }
}

public sealed class DevOpsAccountListResponse
{
    [JsonPropertyName("value")]
    public List<DevOpsAccountItem>? Value { get; set; }
}

public sealed class DevOpsAccountItem
{
    [JsonPropertyName("accountName")]
    public string? AccountName { get; set; }
}

public sealed class DevOpsProjectListResponse
{
    [JsonPropertyName("value")]
    public List<DevOpsProjectItem>? Value { get; set; }
}

public sealed class DevOpsProjectItem
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }
}

public sealed class DevOpsEnvironmentListResponse
{
    [JsonPropertyName("value")]
    public List<DevOpsEnvironmentItem>? Value { get; set; }
}

public sealed class DevOpsEnvironmentItem
{
    [JsonPropertyName("id")]
    public int? Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }
}

public sealed class DevOpsBuildDefinitionListResponse
{
    [JsonPropertyName("value")]
    public List<DevOpsBuildDefinitionItem>? Value { get; set; }
}

public sealed class DevOpsBuildDefinitionItem
{
    [JsonPropertyName("id")]
    public int? Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }
}

public sealed class DevOpsReleaseDefinitionListResponse
{
    [JsonPropertyName("value")]
    public List<DevOpsReleaseDefinitionItem>? Value { get; set; }
}

public sealed class DevOpsReleaseDefinitionItem
{
    [JsonPropertyName("id")]
    public int? Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("environments")]
    public List<DevOpsReleaseDefinitionStage>? Environments { get; set; }
}

public sealed class DevOpsReleaseDefinitionStage
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }
}

public sealed class ArmWorkspaceListResponse
{
    [JsonPropertyName("value")]
    public List<ArmWorkspaceItem>? Value { get; set; }

    [JsonPropertyName("nextLink")]
    public string? NextLink { get; set; }
}

public sealed class ArmWorkspaceItem
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("properties")]
    public ArmWorkspaceProperties? Properties { get; set; }
}

public sealed class ArmWorkspaceProperties
{
    [JsonPropertyName("customerId")]
    public string? CustomerId { get; set; }
}
