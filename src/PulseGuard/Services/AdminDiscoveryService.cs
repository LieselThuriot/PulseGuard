using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Monitor.Query.Logs;
using Azure.Monitor.Query.Logs.Models;
using Azure.ResourceManager;
using Azure.ResourceManager.AppService;
using Azure.ResourceManager.Resources;
using PulseGuard.Entities;
using PulseGuard.Models;
using PulseGuard.Models.Admin;
using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace PulseGuard.Services;

public sealed class AdminDiscoveryService(
    IHttpClientFactory httpClientFactory,
    ArmClient armClient,
    LogsQueryClient logsQueryClient,
    TokenCredential credential,
    AuthService authService,
    ILogger<AdminDiscoveryService> logger)
{
    internal const string HttpClientName = "AzureDiscovery";
    internal const string DevOpsHttpClientName = "DevOpsDiscovery";
    internal const string DevOpsHost = "dev.azure.com";
    internal const string DevOpsReleaseHost = "vsrm.dev.azure.com";
    internal const string DevOpsProfileHost = "app.vssps.visualstudio.com";
    private const string DevOpsContinuationHeader = "x-ms-continuationtoken";
    private const string AuthorizationHeader = "Authorization";
    private const int MaxDevOpsPages = 10;
    private const int MaxDevOpsSegmentLength = 128;
    private static readonly SearchValues<char> ForbiddenDevOpsSegmentCharacters = SearchValues.Create(@"/\?#@:%");
    private const string ArmManagementHost = "management.azure.com";
    private const string ArmDefaultScope = "https://management.azure.com/.default";
    private const string WorkspacesApiVersion = "2023-09-01";
    private const int MaxArmPages = 10;
    private const string WorkspaceApplicationsQuery =
        "AppPerformanceCounters | where TimeGenerated >= ago(24h) | where isnotempty(AppRoleName) | distinct AppRoleName | order by AppRoleName asc | take 200";

    private readonly IHttpClientFactory _httpClientFactory = httpClientFactory;
    private readonly ArmClient _armClient = armClient;
    private readonly LogsQueryClient _logsQueryClient = logsQueryClient;
    private readonly TokenCredential _credential = credential;
    private readonly AuthService _authService = authService;
    private readonly ILogger<AdminDiscoveryService> _logger = logger;

    public async Task<IReadOnlyList<AzureSubscriptionOption>> GetAzureSubscriptionsAsync(CancellationToken token)
    {
        try
        {
            List<AzureSubscriptionOption> subscriptions = [];

            await foreach (SubscriptionResource subscription in _armClient.GetSubscriptions().GetAllAsync(token))
            {
                string? subscriptionId = subscription.Data.SubscriptionId;
                if (string.IsNullOrWhiteSpace(subscriptionId))
                {
                    continue;
                }

                string displayName = string.IsNullOrWhiteSpace(subscription.Data.DisplayName)
                    ? subscriptionId
                    : subscription.Data.DisplayName;

                subscriptions.Add(new AzureSubscriptionOption(subscriptionId, displayName));
            }

            subscriptions.Sort(static (a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
            return subscriptions;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsUpstreamException(ex))
        {
            _logger.ErrorDiscoveringAzureSubscriptions(ex);
            throw new AdminDiscoveryException("Failed to retrieve Azure subscriptions from Azure Resource Manager.", ex);
        }
    }

    public async Task<IReadOnlyList<LogAnalyticsWorkspaceOption>> GetLogAnalyticsWorkspacesAsync(string subscriptionId, CancellationToken token)
    {
        if (!TryParseGuid(subscriptionId, out Guid parsedSubscriptionId))
        {
            throw new ArgumentException("Invalid subscription ID.", nameof(subscriptionId));
        }

        string canonicalSubscriptionId = parsedSubscriptionId.ToString("D");

        try
        {
            AccessToken accessToken = await _credential.GetTokenAsync(new TokenRequestContext([ArmDefaultScope]), token);
            HttpClient client = _httpClientFactory.CreateClient(HttpClientName);

            List<LogAnalyticsWorkspaceOption> workspaces = [];
            string? nextUrl = $"https://{ArmManagementHost}/subscriptions/{canonicalSubscriptionId}/providers/Microsoft.OperationalInsights/workspaces?api-version={WorkspacesApiVersion}";

            for (int page = 0; page < MaxArmPages && nextUrl is not null; page++)
            {
                using HttpRequestMessage request = new(HttpMethod.Get, nextUrl);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken.Token);

                using HttpResponseMessage response = await client.SendAsync(request, token);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.ErrorDiscoveringLogAnalyticsWorkspacesStatusCode(canonicalSubscriptionId, (int)response.StatusCode);
                    throw new AdminDiscoveryException($"Azure Resource Manager returned HTTP {(int)response.StatusCode} while listing Log Analytics workspaces.");
                }

                ArmWorkspaceListResponse? payload = await PulseSerializerContext.Default.ArmWorkspaceListResponse.DeserializeAsync(response, token);
                if (payload?.Value is not null)
                {
                    foreach (ArmWorkspaceItem item in payload.Value)
                    {
                        string? customerId = item.Properties?.CustomerId;
                        if (string.IsNullOrWhiteSpace(customerId))
                        {
                            continue;
                        }

                        string name = string.IsNullOrWhiteSpace(item.Name) ? customerId : item.Name;
                        string resourceGroup = TryExtractResourceGroup(item.Id) ?? string.Empty;

                        workspaces.Add(new LogAnalyticsWorkspaceOption(customerId, name, resourceGroup));
                    }
                }

                string? rawNextLink = payload?.NextLink;
                if (string.IsNullOrWhiteSpace(rawNextLink))
                {
                    nextUrl = null;
                }
                else if (IsAllowedArmNextLink(rawNextLink))
                {
                    nextUrl = rawNextLink;
                }
                else
                {
                    _logger.LogAnalyticsWorkspacesRejectedNextLink(canonicalSubscriptionId);
                    nextUrl = null;
                }
            }

            if (nextUrl is not null)
            {
                _logger.LogAnalyticsWorkspacesPagingTruncated(canonicalSubscriptionId, MaxArmPages);
            }

            workspaces.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return workspaces;
        }
        catch (AdminDiscoveryException)
        {
            throw;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsUpstreamException(ex))
        {
            _logger.ErrorDiscoveringLogAnalyticsWorkspaces(ex, canonicalSubscriptionId);
            throw new AdminDiscoveryException("Failed to retrieve Log Analytics workspaces from Azure Resource Manager.", ex);
        }
    }

    public async Task<IReadOnlyList<string>> GetWorkspaceApplicationsAsync(string workspaceId, CancellationToken token)
    {
        if (!TryParseGuid(workspaceId, out Guid parsedWorkspaceId))
        {
            throw new ArgumentException("Invalid workspace ID.", nameof(workspaceId));
        }

        string canonicalWorkspaceId = parsedWorkspaceId.ToString("D");

        try
        {
            LogsQueryTimeRange timeRange = new(TimeSpan.FromHours(24));
            LogsQueryOptions options = new()
            {
                ServerTimeout = TimeSpan.FromSeconds(30)
            };

            Response<LogsQueryResult> result = await _logsQueryClient.QueryWorkspaceAsync(
                canonicalWorkspaceId,
                WorkspaceApplicationsQuery,
                timeRange,
                options,
                token);

            List<string> applications = [];

            if (result.Value?.AllTables is { Count: > 0 })
            {
                foreach (LogsTableRow row in result.Value.AllTables[0].Rows)
                {
                    string? appRoleName = row.GetString("AppRoleName");
                    if (!string.IsNullOrWhiteSpace(appRoleName))
                    {
                        applications.Add(appRoleName);
                    }
                }
            }

            return applications;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsUpstreamException(ex))
        {
            _logger.ErrorDiscoveringWorkspaceApplications(ex, canonicalWorkspaceId);
            throw new AdminDiscoveryException("Failed to query applications from the Log Analytics workspace.", ex);
        }
    }

    public async Task<IReadOnlyList<AzureWebAppOption>> GetAzureWebAppsAsync(string subscriptionId, CancellationToken token)
    {
        if (!TryParseGuid(subscriptionId, out Guid parsedSubscriptionId))
        {
            throw new ArgumentException("Invalid subscription ID.", nameof(subscriptionId));
        }

        string canonicalSubscriptionId = parsedSubscriptionId.ToString("D");

        try
        {
            SubscriptionResource subscription = _armClient.GetSubscriptionResource(
                SubscriptionResource.CreateResourceIdentifier(canonicalSubscriptionId));

            List<AzureWebAppOption> webApps = [];

            await foreach (WebSiteResource site in subscription.GetWebSitesAsync(token))
            {
                if (!site.HasData || string.IsNullOrWhiteSpace(site.Data.Name))
                {
                    continue;
                }

                string resourceGroup = !string.IsNullOrWhiteSpace(site.Data.ResourceGroup)
                    ? site.Data.ResourceGroup
                    : site.Data.Id?.ResourceGroupName ?? TryExtractResourceGroup(site.Data.Id?.ToString()) ?? string.Empty;

                webApps.Add(new AzureWebAppOption(site.Data.Name, resourceGroup, canonicalSubscriptionId));
            }

            webApps.Sort(static (a, b) =>
            {
                int rgCompare = string.Compare(a.ResourceGroup, b.ResourceGroup, StringComparison.OrdinalIgnoreCase);
                return rgCompare != 0 ? rgCompare : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            return webApps;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsUpstreamException(ex))
        {
            _logger.ErrorDiscoveringAzureWebApps(ex, canonicalSubscriptionId);
            throw new AdminDiscoveryException("Failed to retrieve Azure Web Apps from Azure Resource Manager.", ex);
        }
    }

    public async Task<DevOpsDeploymentDiscoveryResult> GetDevOpsDeploymentOptionsAsync(DevOpsDiscoveryRequest request, CancellationToken token)
    {
        Uri environmentsUri = BuildDevOpsUri(DevOpsHost, request.Organization, request.Project, "distributedtask/environments?api-version=7.1");
        Uri buildDefinitionsUri = BuildDevOpsUri(DevOpsHost, request.Organization, request.Project, "build/definitions?api-version=7.1");
        IReadOnlyList<AuthHeader> headers = await ResolveDevOpsHeadersAsync(request.Credential, request.Headers, token);

        Task<List<DevOpsEnvironmentItem>> environmentsTask = FetchDevOpsItemsAsync(
            request.Organization, request.Project, environmentsUri, headers, "environments", PulseSerializerContext.Default.DevOpsEnvironmentListResponse, static x => x.Value, token);
        Task<List<DevOpsBuildDefinitionItem>> buildDefinitionsTask = FetchDevOpsItemsAsync(
            request.Organization, request.Project, buildDefinitionsUri, headers, "build definitions", PulseSerializerContext.Default.DevOpsBuildDefinitionListResponse, static x => x.Value, token);

        await Task.WhenAll(environmentsTask, buildDefinitionsTask);

        return new DevOpsDeploymentDiscoveryResult(
            ToSortedOptions((await environmentsTask).Select(static x => (x.Id, x.Name))),
            ToSortedOptions((await buildDefinitionsTask).Select(static x => (x.Id, x.Name))));
    }

    public async Task<DevOpsReleaseDiscoveryResult> GetDevOpsReleaseOptionsAsync(DevOpsDiscoveryRequest request, CancellationToken token)
    {
        Uri uri = BuildDevOpsUri(DevOpsReleaseHost, request.Organization, request.Project, "release/definitions?$expand=environments&api-version=7.1");
        IReadOnlyList<AuthHeader> headers = await ResolveDevOpsHeadersAsync(request.Credential, request.Headers, token);

        List<DevOpsReleaseDefinitionItem> items = await FetchDevOpsItemsAsync(
            request.Organization, request.Project, uri, headers, "release definitions", PulseSerializerContext.Default.DevOpsReleaseDefinitionListResponse, static x => x.Value, token);

        List<DevOpsReleaseDefinitionOption> definitions = [];
        foreach (DevOpsReleaseDefinitionItem item in items)
        {
            if (item.Id is not int id || string.IsNullOrWhiteSpace(item.Name))
            {
                continue;
            }

            List<string> stages = [.. (item.Environments ?? [])
                .Select(static x => x.Name)
                .OfType<string>()
                .Where(static x => !string.IsNullOrWhiteSpace(x))];

            definitions.Add(new DevOpsReleaseDefinitionOption(id, item.Name, stages));
        }

        definitions.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return new DevOpsReleaseDiscoveryResult(definitions);
    }

    public async Task<IReadOnlyList<string>> GetDevOpsOrganizationsAsync(DevOpsOrganizationDiscoveryRequest request, IEnumerable<string> knownOrganizations, CancellationToken token)
    {
        HashSet<string> organizations = [with(StringComparer.OrdinalIgnoreCase)];
        foreach (string organization in knownOrganizations)
        {
            if (!string.IsNullOrWhiteSpace(organization))
            {
                organizations.Add(organization.Trim());
            }
        }

        if (request.Credential is not null || HasAuthorization(SanitizeHeaders(request.Headers)))
        {
            organizations.UnionWith(await FetchDevOpsAccountNamesAsync(request, token));
        }

        return [.. organizations.Order(StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<IReadOnlyList<string>> GetDevOpsProjectsAsync(DevOpsProjectsDiscoveryRequest request, CancellationToken token)
    {
        Uri uri = BuildDevOpsProjectsUri(request.Organization);
        IReadOnlyList<AuthHeader> headers = await ResolveDevOpsHeadersAsync(request.Credential, request.Headers, token);

        List<DevOpsProjectItem> items = await FetchDevOpsItemsAsync(
            request.Organization, "*", uri, headers, "projects", PulseSerializerContext.Default.DevOpsProjectListResponse, static x => x.Value, token);

        return [.. items
            .Select(static x => x.Name)
            .OfType<string>()
            .Where(static x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)];
    }

    // Best effort: single-organization PATs and service principals cannot read the profile API, so failures yield an empty list.
    private async Task<IReadOnlyList<string>> FetchDevOpsAccountNamesAsync(DevOpsOrganizationDiscoveryRequest request, CancellationToken token)
    {
        try
        {
            IReadOnlyList<AuthHeader> headers = await ResolveDevOpsHeadersAsync(request.Credential, request.Headers, token);

            DevOpsProfileResponse? profile = await GetDevOpsProfileResourceAsync(
                "profile/profiles/me?api-version=7.1", headers, "profile", PulseSerializerContext.Default.DevOpsProfileResponse, token);
            if (profile is null)
            {
                return [];
            }

            if (!TryParseGuid(profile.Id, out Guid memberId))
            {
                _logger.DevOpsOrganizationLookupInvalidProfile();
                return [];
            }

            DevOpsAccountListResponse? accounts = await GetDevOpsProfileResourceAsync(
                $"accounts?memberId={memberId:D}&api-version=7.1", headers, "accounts", PulseSerializerContext.Default.DevOpsAccountListResponse, token);

            return [.. (accounts?.Value ?? [])
                .Select(static x => x.AccountName)
                .OfType<string>()
                .Where(IsValidDevOpsSegment)];
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is AdminDiscoveryException or ArgumentException || IsUpstreamException(ex))
        {
            _logger.DevOpsOrganizationLookupFailed(ex.GetType().Name);
            return [];
        }
    }

    private async Task<TResponse?> GetDevOpsProfileResourceAsync<TResponse>(
        string apiPathAndQuery,
        IReadOnlyList<AuthHeader> headers,
        string resource,
        JsonTypeInfo<TResponse> typeInfo,
        CancellationToken token)
        where TResponse : class
    {
        Uri uri = new($"https://{DevOpsProfileHost}/_apis/{apiPathAndQuery}");
        if (!IsAllowedDevOpsProfileUri(uri))
        {
            throw new ArgumentException("Invalid Azure DevOps profile address.");
        }

        HttpClient client = _httpClientFactory.CreateClient(DevOpsHttpClientName);
        using HttpRequestMessage request = new(HttpMethod.Get, uri);
        foreach (AuthHeader header in headers)
        {
            header.ApplyTo(request);
        }

        using HttpResponseMessage response = await client.SendAsync(request, token);
        if (response.StatusCode is not HttpStatusCode.OK)
        {
            _logger.DevOpsOrganizationLookupStatusCode(resource, (int)response.StatusCode);
            return null;
        }

        return await typeInfo.DeserializeAsync(response, token);
    }

    internal static bool IsValidDevOpsSegment(string? value)
        => !string.IsNullOrWhiteSpace(value)
            && value.Length <= MaxDevOpsSegmentLength
            && !char.IsWhiteSpace(value[0])
            && !char.IsWhiteSpace(value[^1])
            && value is not "."
            && !value.Contains("..", StringComparison.Ordinal)
            && !value.AsSpan().ContainsAny(ForbiddenDevOpsSegmentCharacters)
            && !value.Any(char.IsControl);

    internal static Uri BuildDevOpsUri(string host, string? organization, string? project, string apiPathAndQuery)
    {
        if (!IsValidDevOpsSegment(organization))
        {
            throw new ArgumentException("Invalid Azure DevOps organization.");
        }

        if (!IsValidDevOpsSegment(project))
        {
            throw new ArgumentException("Invalid Azure DevOps project.");
        }

        string url = $"https://{host}/{Uri.EscapeDataString(organization!)}/{Uri.EscapeDataString(project!)}/_apis/{apiPathAndQuery}";
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || !IsAllowedDevOpsUri(uri))
        {
            throw new ArgumentException("Invalid Azure DevOps organization or project.");
        }

        return uri;
    }

    internal static Uri BuildDevOpsProjectsUri(string? organization)
    {
        if (!IsValidDevOpsSegment(organization)
            || !Uri.TryCreate($"https://{DevOpsHost}/{Uri.EscapeDataString(organization!)}/_apis/projects?api-version=7.1", UriKind.Absolute, out Uri? uri)
            || !IsAllowedDevOpsUri(uri))
        {
            throw new ArgumentException("Invalid Azure DevOps organization.");
        }

        return uri;
    }

    internal static bool IsAllowedDevOpsProfileUri(Uri uri)
        => string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && string.Equals(uri.Host, DevOpsProfileHost, StringComparison.OrdinalIgnoreCase)
            && uri.IsDefaultPort
            && string.IsNullOrEmpty(uri.UserInfo);

    internal static bool IsAllowedDevOpsUri(Uri uri)
        => string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && (string.Equals(uri.Host, DevOpsHost, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Host, DevOpsReleaseHost, StringComparison.OrdinalIgnoreCase))
            && uri.IsDefaultPort
            && string.IsNullOrEmpty(uri.UserInfo);

    internal static Dictionary<string, string> SanitizeHeaders(IReadOnlyDictionary<string, string>? headers)
    {
        Dictionary<string, string> sanitized = [with(StringComparer.OrdinalIgnoreCase)];

        if (headers is null)
        {
            return sanitized;
        }

        foreach ((string name, string? value) in headers)
        {
            if (IsSafeHeader(name, value))
            {
                sanitized[name.Trim()] = value;
            }
        }

        return sanitized;
    }

    private static bool IsSafeHeader(string name, string? value)
        => !string.IsNullOrWhiteSpace(name)
            && value is not null
            && name.AsSpan().IndexOfAny('\r', '\n') < 0
            && value.AsSpan().IndexOfAny('\r', '\n') < 0
            && !string.Equals(name.Trim(), "Host", StringComparison.OrdinalIgnoreCase);

    private static bool HasAuthorization(Dictionary<string, string> headers)
        => headers.TryGetValue(AuthorizationHeader, out string? authorization) && !string.IsNullOrWhiteSpace(authorization);

    private async Task<IReadOnlyList<AuthHeader>> ResolveDevOpsHeadersAsync(CredentialOverview? credential, IReadOnlyDictionary<string, string>? customHeaders, CancellationToken token)
    {
        Dictionary<string, string> headers = SanitizeHeaders(customHeaders);
        AuthHeader? authHeader = await ResolveDevOpsCredentialAsync(credential, token);

        if (authHeader is not null)
        {
            // The selected credential takes precedence over a custom header with the same name.
            headers.Remove(authHeader.Header);
        }
        else if (!HasAuthorization(headers))
        {
            throw new ArgumentException("Select a credential or provide an Authorization header.");
        }

        List<AuthHeader> result = [.. headers.Select(static x => new AuthHeader(x.Key, x.Value))];
        if (authHeader is not null)
        {
            result.Add(authHeader);
        }

        return result;
    }

    private async Task<AuthHeader?> ResolveDevOpsCredentialAsync(CredentialOverview? overview, CancellationToken token)
    {
        if (overview is null)
        {
            return null;
        }

        if (!Enum.IsDefined(overview.Type))
        {
            throw new ArgumentException("Invalid credential type.");
        }

        DevOpsCredentialHolder holder = new();
        ((IHaveCredentials)holder).SetCredential(overview.Type, overview.Id);

        AuthHeader? authHeader;
        try
        {
            authHeader = await _authService.GetAsync(holder, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Token endpoint failures carry upstream response text in the exception message, so only the type is logged.
            _logger.ErrorResolvingDevOpsCredential(overview.Type.ToString(), ex.GetType().Name);
            throw new AdminDiscoveryException("The selected credential could not be resolved. Verify that it exists and is configured correctly.");
        }

        if (authHeader is not null && !IsSafeHeader(authHeader.Header, authHeader.Value))
        {
            throw new ArgumentException("The selected credential does not produce a valid request header.");
        }

        return authHeader;
    }

    private async Task<List<TItem>> FetchDevOpsItemsAsync<TResponse, TItem>(
        string organization,
        string project,
        Uri uri,
        IReadOnlyList<AuthHeader> headers,
        string resource,
        JsonTypeInfo<TResponse> typeInfo,
        Func<TResponse, List<TItem>?> getItems,
        CancellationToken token)
        where TResponse : class
    {
        try
        {
            HttpClient client = _httpClientFactory.CreateClient(DevOpsHttpClientName);
            List<TItem> items = [];
            Uri? nextUri = uri;

            for (int page = 0; page < MaxDevOpsPages && nextUri is not null; page++)
            {
                using HttpRequestMessage request = new(HttpMethod.Get, nextUri);
                foreach (AuthHeader header in headers)
                {
                    header.ApplyTo(request);
                }

                using HttpResponseMessage response = await client.SendAsync(request, token);
                if (response.StatusCode is not HttpStatusCode.OK)
                {
                    int statusCode = (int)response.StatusCode;
                    _logger.ErrorDiscoveringDevOpsStatusCode(resource, organization, project, statusCode);
                    throw new AdminDiscoveryException(GetDevOpsErrorMessage(response.StatusCode, resource));
                }

                TResponse? payload = await typeInfo.DeserializeAsync(response, token);
                if (payload is not null && getItems(payload) is { } pageItems)
                {
                    items.AddRange(pageItems);
                }

                string? continuation = response.Headers.TryGetValues(DevOpsContinuationHeader, out IEnumerable<string>? values)
                    ? values.FirstOrDefault()
                    : null;

                nextUri = string.IsNullOrWhiteSpace(continuation)
                    ? null
                    : new Uri($"{uri.AbsoluteUri}&continuationToken={Uri.EscapeDataString(continuation)}");
            }

            if (nextUri is not null)
            {
                _logger.DevOpsDiscoveryPagingTruncated(resource, organization, project, MaxDevOpsPages);
            }

            return items;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsUpstreamException(ex))
        {
            _logger.ErrorDiscoveringDevOps(ex, resource, organization, project);
            throw new AdminDiscoveryException($"Failed to retrieve {resource} from Azure DevOps.", ex);
        }
    }

    // Azure DevOps answers invalid credentials with a sign-in page (203) or a redirect to it (302) as well as 401/403.
    private static string GetDevOpsErrorMessage(HttpStatusCode statusCode, string resource) => statusCode switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.Redirect or HttpStatusCode.NonAuthoritativeInformation
            => $"Azure DevOps rejected the credentials (HTTP {(int)statusCode}). Verify the selected credential or Authorization header has read permissions.",
        HttpStatusCode.NotFound => "Azure DevOps organization or project was not found (HTTP 404).",
        _ => $"Azure DevOps returned HTTP {(int)statusCode} while listing {resource}."
    };

    private static List<DevOpsOption> ToSortedOptions(IEnumerable<(int? Id, string? Name)> items)
    {
        List<DevOpsOption> options = [];
        foreach ((int? itemId, string? name) in items)
        {
            if (itemId is int id && !string.IsNullOrWhiteSpace(name))
            {
                options.Add(new DevOpsOption(id, name));
            }
        }

        options.Sort(static (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return options;
    }

    private sealed class DevOpsCredentialHolder : IHaveCredentials
    {
        public string? AuthenticationId { get; set; }
    }

    internal static bool IsValidGuid(string? value) => TryParseGuid(value, out _);

    internal static string? TryExtractResourceGroup(string? armResourceId)
    {
        if (string.IsNullOrWhiteSpace(armResourceId))
        {
            return null;
        }

        string[] segments = armResourceId.Split('/');
        for (int i = 0; i < segments.Length - 1; i++)
        {
            if (string.Equals(segments[i], "resourceGroups", StringComparison.OrdinalIgnoreCase))
            {
                string resourceGroup = segments[i + 1].Trim();
                return resourceGroup.Length > 0 ? resourceGroup : null;
            }
        }

        return null;
    }

    internal static bool IsAllowedArmNextLink(string? nextLink)
    {
        if (string.IsNullOrWhiteSpace(nextLink))
        {
            return false;
        }

        if (!Uri.TryCreate(nextLink, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && string.Equals(uri.Host, ArmManagementHost, StringComparison.OrdinalIgnoreCase)
            && uri.IsDefaultPort
            && string.IsNullOrEmpty(uri.UserInfo);
    }

    private static bool TryParseGuid(string? value, out Guid result)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length != value.Trim().Length)
        {
            result = default;
            return false;
        }

        return Guid.TryParse(value, out result);
    }

    private static bool IsUpstreamException(Exception ex)
        => ex is RequestFailedException
            or AuthenticationFailedException
            or CredentialUnavailableException
            or HttpRequestException
            or JsonException
            or TaskCanceledException;
}

public sealed class AdminDiscoveryException : Exception
{
    public AdminDiscoveryException() { }
    public AdminDiscoveryException(string message) : base(message) { }
    public AdminDiscoveryException(string message, Exception innerException) : base(message, innerException) { }
}
