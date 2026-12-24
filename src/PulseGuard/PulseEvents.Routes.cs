namespace PulseGuard;

public static partial class PulseEvents
{
    // AdminRoutes events (1000-1099)
    [LoggerMessage(EventId = 1001, Level = LogLevel.Information, Message = "Deleted User {id}")]
    public static partial void DeletedUser(this ILogger logger, string id);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Information, Message = "Updated User {id}")]
    public static partial void UpdatedUser(this ILogger logger, string id);

    [LoggerMessage(EventId = 1003, Level = LogLevel.Error, Message = "Error updating User {id}")]
    public static partial void ErrorUpdatingUser(this ILogger logger, Exception ex, string id);

    [LoggerMessage(EventId = 1004, Level = LogLevel.Information, Message = "Renamed User {id}")]
    public static partial void RenamedUser(this ILogger logger, string id);

    [LoggerMessage(EventId = 1005, Level = LogLevel.Error, Message = "Error renaming User {id}")]
    public static partial void ErrorRenamingUser(this ILogger logger, Exception ex, string id);

    [LoggerMessage(EventId = 1006, Level = LogLevel.Information, Message = "Created User {id}")]
    public static partial void CreatedUser(this ILogger logger, string id);

    [LoggerMessage(EventId = 1007, Level = LogLevel.Error, Message = "Error creating User {id}")]
    public static partial void ErrorCreatingUser(this ILogger logger, Exception ex, string id);

    [LoggerMessage(EventId = 1008, Level = LogLevel.Information, Message = "Updated Pulse Entry {Id} to Group: {Group}, Name: {Name}")]
    public static partial void UpdatedPulseEntry(this ILogger logger, string id, string group, string name);

    [LoggerMessage(EventId = 1009, Level = LogLevel.Information, Message = "Deleted Webhook Entry {Id}")]
    public static partial void DeletedWebhookEntry(this ILogger logger, string id);

    [LoggerMessage(EventId = 1010, Level = LogLevel.Information, Message = "Updated Webhook Entry {Id}")]
    public static partial void UpdatedWebhookEntry(this ILogger logger, string id);

    [LoggerMessage(EventId = 1011, Level = LogLevel.Error, Message = "Error updating Webhook Entry {Id}")]
    public static partial void ErrorUpdatingWebhookEntry(this ILogger logger, Exception ex, string id);

    [LoggerMessage(EventId = 1012, Level = LogLevel.Information, Message = "Created Webhook Entry {Id}")]
    public static partial void CreatedWebhookEntry(this ILogger logger, string id);

    [LoggerMessage(EventId = 1013, Level = LogLevel.Error, Message = "Error creating Webhook Entry")]
    public static partial void ErrorCreatingWebhookEntry(this ILogger logger, Exception ex);

    [LoggerMessage(EventId = 1014, Level = LogLevel.Information, Message = "Updated Agent Configuration {Id} of type {Type} to Enabled: {Enabled}")]
    public static partial void UpdatedAgentConfigurationEnabled(this ILogger logger, string id, string type, bool enabled);

    [LoggerMessage(EventId = 1015, Level = LogLevel.Error, Message = "Error updating Agent Configuration {Id} of type {Type} to Enabled: {Enabled}")]
    public static partial void ErrorUpdatingAgentConfigurationEnabled(this ILogger logger, Exception ex, string id, string type, bool enabled);

    [LoggerMessage(EventId = 1016, Level = LogLevel.Information, Message = "Created Agent Configuration {Id} of type {Type}")]
    public static partial void CreatedAgentConfiguration(this ILogger logger, string id, string type);

    [LoggerMessage(EventId = 1017, Level = LogLevel.Error, Message = "Error creating Agent Configuration {Id} of type {Type}")]
    public static partial void ErrorCreatingAgentConfiguration(this ILogger logger, Exception ex, string id, string type);

    [LoggerMessage(EventId = 1018, Level = LogLevel.Information, Message = "Updated Agent Configuration {Id} of type {Type}")]
    public static partial void UpdatedAgentConfiguration(this ILogger logger, string id, string type);

    [LoggerMessage(EventId = 1019, Level = LogLevel.Error, Message = "Error updating Agent Configuration {Id} of type {Type}")]
    public static partial void ErrorUpdatingAgentConfiguration(this ILogger logger, Exception ex, string id, string type);

    // Additional Admin events
    [LoggerMessage(EventId = 1020, Level = LogLevel.Information, Message = "Deleted Agent Configuration {Id} of type {Type}")]
    public static partial void DeletedAgentConfiguration(this ILogger logger, string id, string type);

    [LoggerMessage(EventId = 1021, Level = LogLevel.Information, Message = "Created Normal Configuration {Id} of type {Type}")]
    public static partial void CreatedNormalConfiguration(this ILogger logger, string id, string type);

    [LoggerMessage(EventId = 1022, Level = LogLevel.Error, Message = "Error creating Normal Configuration")]
    public static partial void ErrorCreatingNormalConfiguration(this ILogger logger, Exception ex);

    [LoggerMessage(EventId = 1023, Level = LogLevel.Information, Message = "Updated Normal Configuration {Id} of type {Type}")]
    public static partial void UpdatedNormalConfiguration(this ILogger logger, string id, string type);

    [LoggerMessage(EventId = 1024, Level = LogLevel.Error, Message = "Error updating Normal Configuration {Id} of type {Type}")]
    public static partial void ErrorUpdatingNormalConfiguration(this ILogger logger, Exception ex, string id, string type);

    [LoggerMessage(EventId = 1025, Level = LogLevel.Information, Message = "Updated Normal Configuration {Id} to Enabled: {Enabled}")]
    public static partial void UpdatedNormalConfigurationEnabled(this ILogger logger, string id, bool enabled);

    [LoggerMessage(EventId = 1026, Level = LogLevel.Error, Message = "Error updating Normal Configuration {Id} to Enabled: {Enabled}")]
    public static partial void ErrorUpdatingNormalConfigurationEnabled(this ILogger logger, Exception ex, string id, bool enabled);

    [LoggerMessage(EventId = 1027, Level = LogLevel.Information, Message = "Deleted Normal Configuration {Id}")]
    public static partial void DeletedNormalConfiguration(this ILogger logger, string id);

    [LoggerMessage(EventId = 1028, Level = LogLevel.Warning, Message = "Error discovering Azure subscriptions")]
    public static partial void ErrorDiscoveringAzureSubscriptions(this ILogger logger, Exception ex);

    [LoggerMessage(EventId = 1029, Level = LogLevel.Warning, Message = "Error discovering Log Analytics workspaces for subscription {SubscriptionId}")]
    public static partial void ErrorDiscoveringLogAnalyticsWorkspaces(this ILogger logger, Exception ex, string subscriptionId);

    [LoggerMessage(EventId = 1030, Level = LogLevel.Warning, Message = "Azure Resource Manager returned HTTP {StatusCode} while discovering Log Analytics workspaces for subscription {SubscriptionId}")]
    public static partial void ErrorDiscoveringLogAnalyticsWorkspacesStatusCode(this ILogger logger, string subscriptionId, int statusCode);

    [LoggerMessage(EventId = 1031, Level = LogLevel.Warning, Message = "Error discovering applications for Log Analytics workspace {WorkspaceId}")]
    public static partial void ErrorDiscoveringWorkspaceApplications(this ILogger logger, Exception ex, string workspaceId);

    [LoggerMessage(EventId = 1032, Level = LogLevel.Warning, Message = "Error discovering Azure Web Apps for subscription {SubscriptionId}")]
    public static partial void ErrorDiscoveringAzureWebApps(this ILogger logger, Exception ex, string subscriptionId);

    [LoggerMessage(EventId = 1033, Level = LogLevel.Warning, Message = "Error discovering Azure DevOps {Resource} for {Organization}/{Project}")]
    public static partial void ErrorDiscoveringDevOps(this ILogger logger, Exception ex, string resource, string organization, string project);

    [LoggerMessage(EventId = 1034, Level = LogLevel.Warning, Message = "Azure DevOps returned HTTP {StatusCode} while discovering {Resource} for {Organization}/{Project}")]
    public static partial void ErrorDiscoveringDevOpsStatusCode(this ILogger logger, string resource, string organization, string project, int statusCode);

    [LoggerMessage(EventId = 1035, Level = LogLevel.Warning, Message = "Could not resolve the {CredentialType} credential for Azure DevOps discovery ({ErrorType})")]
    public static partial void ErrorResolvingDevOpsCredential(this ILogger logger, string credentialType, string errorType);

    [LoggerMessage(EventId = 1036, Level = LogLevel.Warning, Message = "Truncated Log Analytics workspace discovery for subscription {SubscriptionId} after reaching the maximum of {MaxPages} pages")]
    public static partial void LogAnalyticsWorkspacesPagingTruncated(this ILogger logger, string subscriptionId, int maxPages);

    [LoggerMessage(EventId = 1037, Level = LogLevel.Warning, Message = "Rejected disallowed ARM nextLink while discovering Log Analytics workspaces for subscription {SubscriptionId}")]
    public static partial void LogAnalyticsWorkspacesRejectedNextLink(this ILogger logger, string subscriptionId);

    [LoggerMessage(EventId = 1038, Level = LogLevel.Warning, Message = "Truncated Azure DevOps {Resource} discovery for {Organization}/{Project} after reaching the maximum of {MaxPages} pages")]
    public static partial void DevOpsDiscoveryPagingTruncated(this ILogger logger, string resource, string organization, string project, int maxPages);

    [LoggerMessage(EventId = 1039, Level = LogLevel.Information, Message = "Azure DevOps returned HTTP {StatusCode} for the {Resource} lookup; only known organizations are listed")]
    public static partial void DevOpsOrganizationLookupStatusCode(this ILogger logger, string resource, int statusCode);

    [LoggerMessage(EventId = 1040, Level = LogLevel.Warning, Message = "Azure DevOps organization lookup failed ({ErrorType}); only known organizations are listed")]
    public static partial void DevOpsOrganizationLookupFailed(this ILogger logger, string errorType);

    [LoggerMessage(EventId = 1041, Level = LogLevel.Warning, Message = "Azure DevOps returned a profile without a valid ID; only known organizations are listed")]
    public static partial void DevOpsOrganizationLookupInvalidProfile(this ILogger logger);
}