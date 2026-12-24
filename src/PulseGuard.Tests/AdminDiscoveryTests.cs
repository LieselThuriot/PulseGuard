using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Data.Tables;
using Azure.Monitor.Query.Logs;
using Azure.ResourceManager;
using Azure.Storage.Blobs;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PulseGuard.Entities;
using PulseGuard.Entities.Serializers;
using PulseGuard.Infrastructure;
using PulseGuard.Models;
using PulseGuard.Models.Admin;
using PulseGuard.Routes.Admin;
using PulseGuard.Services;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using TableStorage;

namespace PulseGuard.Tests;

public sealed class AdminDiscoveryTests
{
    [Theory]
    [InlineData("11111111-2222-3333-4444-555555555555")]
    [InlineData("A1B2C3D4-E5F6-7890-ABCD-EF1234567890")]
    [InlineData("11111111222233334444555555555555")]
    public static void IsValidGuid_ReturnsTrue_ForValidGuids(string value)
        => Assert.True(AdminDiscoveryService.IsValidGuid(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-guid")]
    [InlineData(" 11111111-2222-3333-4444-555555555555 ")]
    [InlineData("../11111111-2222-3333-4444-555555555555")]
    [InlineData("11111111-2222-3333-4444-555555555555/../../providers")]
    [InlineData("11111111-2222-3333-4444-555555555555?api-version=2023-09-01")]
    public static void IsValidGuid_ReturnsFalse_ForInvalidOrPathTraversalInputs(string? value)
        => Assert.False(AdminDiscoveryService.IsValidGuid(value));

    [Theory]
    [InlineData("/subscriptions/11111111-2222-3333-4444-555555555555/resourceGroups/rg-pulseguard-prod/providers/Microsoft.OperationalInsights/workspaces/law-prod", "rg-pulseguard-prod")]
    [InlineData("/subscriptions/11111111-2222-3333-4444-555555555555/resourcegroups/My-Mixed-RG/providers/Microsoft.Web/sites/app-1", "My-Mixed-RG")]
    [InlineData("/subscriptions/11111111-2222-3333-4444-555555555555/RESOURCEGROUPS/rg-upper", "rg-upper")]
    [InlineData("subscriptions/sub-1/ResourceGroups/rg-relative/providers/foo", "rg-relative")]
    public static void TryExtractResourceGroup_ExtractsResourceGroup_CaseInsensitively(string armResourceId, string expected)
        => Assert.Equal(expected, AdminDiscoveryService.TryExtractResourceGroup(armResourceId));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/subscriptions/11111111-2222-3333-4444-555555555555")]
    [InlineData("/subscriptions/11111111-2222-3333-4444-555555555555/resourceGroups")]
    [InlineData("/subscriptions/11111111-2222-3333-4444-555555555555/resourceGroups/")]
    [InlineData("/subscriptions/11111111-2222-3333-4444-555555555555/resourceGroups//providers/Microsoft.OperationalInsights/workspaces/law-1")]
    [InlineData("not-an-arm-id")]
    public static void TryExtractResourceGroup_ReturnsNull_ForMalformedIds(string? armResourceId)
        => Assert.Null(AdminDiscoveryService.TryExtractResourceGroup(armResourceId));

    [Theory]
    [InlineData("https://management.azure.com/subscriptions/11111111-2222-3333-4444-555555555555/providers/Microsoft.OperationalInsights/workspaces?api-version=2023-09-01&$skiptoken=abc")]
    [InlineData("https://MANAGEMENT.AZURE.COM/subscriptions/sub/providers/Microsoft.OperationalInsights/workspaces?api-version=2023-09-01")]
    [InlineData("https://management.azure.com:443/subscriptions/sub/next")]
    public static void IsAllowedArmNextLink_ReturnsTrue_ForValidArmHttpsLinks(string nextLink)
        => Assert.True(AdminDiscoveryService.IsAllowedArmNextLink(nextLink));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/subscriptions/11111111-2222-3333-4444-555555555555/workspaces")]
    [InlineData("http://management.azure.com/subscriptions/sub/workspaces")]
    [InlineData("https://evil.example.com/subscriptions/sub/workspaces")]
    [InlineData("https://management.azure.com.evil.com/subscriptions/sub/workspaces")]
    [InlineData("https://management.azure.com:8443/subscriptions/sub/workspaces")]
    [InlineData("https://user:pass@management.azure.com/subscriptions/sub/workspaces")]
    public static void IsAllowedArmNextLink_ReturnsFalse_ForDisallowedLinks(string? nextLink)
        => Assert.False(AdminDiscoveryService.IsAllowedArmNextLink(nextLink));

    [Fact]
    public static void SerializerContext_RoundTrips_AzureSubscriptionOptions()
    {
        IReadOnlyList<AzureSubscriptionOption> input =
        [
            new("11111111-2222-3333-4444-555555555555", "Production"),
            new("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", "Staging")
        ];

        string json = JsonSerializer.Serialize(input, PulseSerializerContext.Default.IReadOnlyListAzureSubscriptionOption);
        List<AzureSubscriptionOption>? roundTripped = JsonSerializer.Deserialize(json, PulseSerializerContext.Default.ListAzureSubscriptionOption);

        Assert.NotNull(roundTripped);
        Assert.Equal(input, roundTripped);
    }

    [Fact]
    public static void SerializerContext_RoundTrips_LogAnalyticsWorkspaceOptions()
    {
        IReadOnlyList<LogAnalyticsWorkspaceOption> input =
        [
            new("22222222-3333-4444-5555-666666666666", "law-prod", "rg-prod")
        ];

        string json = JsonSerializer.Serialize(input, PulseSerializerContext.Default.IReadOnlyListLogAnalyticsWorkspaceOption);
        List<LogAnalyticsWorkspaceOption>? roundTripped = JsonSerializer.Deserialize(json, PulseSerializerContext.Default.ListLogAnalyticsWorkspaceOption);

        Assert.NotNull(roundTripped);
        Assert.Equal(input, roundTripped);
    }

    [Fact]
    public static void SerializerContext_RoundTrips_AzureWebAppOptions()
    {
        IReadOnlyList<AzureWebAppOption> input =
        [
            new("pulseguard-api", "rg-prod", "11111111-2222-3333-4444-555555555555")
        ];

        string json = JsonSerializer.Serialize(input, PulseSerializerContext.Default.IReadOnlyListAzureWebAppOption);
        List<AzureWebAppOption>? roundTripped = JsonSerializer.Deserialize(json, PulseSerializerContext.Default.ListAzureWebAppOption);

        Assert.NotNull(roundTripped);
        Assert.Equal(input, roundTripped);
    }

    [Fact]
    public static void SerializerContext_RoundTrips_WorkspaceApplicationNames()
    {
        IReadOnlyList<string> input = ["pulseguard-api", "pulseguard-worker"];

        string json = JsonSerializer.Serialize(input, PulseSerializerContext.Default.IReadOnlyListString);
        List<string>? roundTripped = JsonSerializer.Deserialize(json, PulseSerializerContext.Default.ListString);

        Assert.NotNull(roundTripped);
        Assert.Equal(input, roundTripped);
    }

    [Fact]
    public static void SerializerContext_Deserializes_ArmWorkspaceListResponse()
    {
        const string payload = """
        {
          "value": [
            {
              "id": "/subscriptions/11111111-2222-3333-4444-555555555555/resourceGroups/rg-observability/providers/Microsoft.OperationalInsights/workspaces/law-prod",
              "name": "law-prod",
              "type": "Microsoft.OperationalInsights/workspaces",
              "location": "westeurope",
              "properties": {
                "customerId": "99999999-8888-7777-6666-555555555555",
                "provisioningState": "Succeeded"
              }
            },
            {
              "id": "/subscriptions/11111111-2222-3333-4444-555555555555/resourceGroups/rg-empty/providers/Microsoft.OperationalInsights/workspaces/law-missing-id",
              "name": "law-missing-id",
              "properties": {}
            }
          ],
          "nextLink": "https://management.azure.com/subscriptions/11111111-2222-3333-4444-555555555555/providers/Microsoft.OperationalInsights/workspaces?api-version=2023-09-01&$skiptoken=page2"
        }
        """;

        ArmWorkspaceListResponse? response = JsonSerializer.Deserialize(payload, PulseSerializerContext.Default.ArmWorkspaceListResponse);

        Assert.NotNull(response);
        Assert.NotNull(response.Value);
        Assert.Equal(2, response.Value.Count);
        Assert.Equal("law-prod", response.Value[0].Name);
        Assert.Equal("99999999-8888-7777-6666-555555555555", response.Value[0].Properties?.CustomerId);
        Assert.Equal("rg-observability", AdminDiscoveryService.TryExtractResourceGroup(response.Value[0].Id));
        Assert.Null(response.Value[1].Properties?.CustomerId);
        Assert.True(AdminDiscoveryService.IsAllowedArmNextLink(response.NextLink));
    }

    [Theory]
    [InlineData("contoso")]
    [InlineData("My Project")]
    [InlineData("my-project_name")]
    [InlineData("Contoso.Web.Api")]
    public static void IsValidDevOpsSegment_ReturnsTrue_ForValidNames(string value)
        => Assert.True(AdminDiscoveryService.IsValidDevOpsSegment(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" padded")]
    [InlineData("padded ")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a..b")]
    [InlineData("a?b")]
    [InlineData("a#b")]
    [InlineData("a@b")]
    [InlineData("a:b")]
    [InlineData("a%2Fb")]
    [InlineData("a\r\nb")]
    [InlineData("a\tb")]
    [InlineData("a\0b")]
    public static void IsValidDevOpsSegment_ReturnsFalse_ForUnsafeNames(string? value)
        => Assert.False(AdminDiscoveryService.IsValidDevOpsSegment(value));

    [Fact]
    public static void IsValidDevOpsSegment_EnforcesMaximumLength()
    {
        Assert.True(AdminDiscoveryService.IsValidDevOpsSegment(new string('a', 128)));
        Assert.False(AdminDiscoveryService.IsValidDevOpsSegment(new string('a', 129)));
    }

    [Theory]
    [InlineData("dev.azure.com")]
    [InlineData("vsrm.dev.azure.com")]
    public static void BuildDevOpsUri_EscapesSegments_OnAllowedHosts(string host)
    {
        Uri uri = AdminDiscoveryService.BuildDevOpsUri(host, "contoso", "My Project", "build/definitions?api-version=7.1");

        Assert.Equal($"https://{host}/contoso/My%20Project/_apis/build/definitions?api-version=7.1", uri.AbsoluteUri);
    }

    [Theory]
    [InlineData("evil.example.com", "contoso", "project")]
    [InlineData("dev.azure.com.evil.com", "contoso", "project")]
    [InlineData("user@dev.azure.com", "contoso", "project")]
    [InlineData("dev.azure.com:8443", "contoso", "project")]
    [InlineData("dev.azure.com", "../contoso", "project")]
    [InlineData("dev.azure.com", "contoso", "project?x=1")]
    [InlineData("dev.azure.com", null, "project")]
    [InlineData("dev.azure.com", "contoso", null)]
    public static void BuildDevOpsUri_Throws_ForDisallowedHostsOrSegments(string host, string? organization, string? project)
        => Assert.Throws<ArgumentException>(() => AdminDiscoveryService.BuildDevOpsUri(host, organization, project, "build/definitions?api-version=7.1"));

    [Fact]
    public static void SanitizeHeaders_SkipsHostAndInjectedHeaders()
    {
        Dictionary<string, string> headers = new()
        {
            ["Authorization"] = "Basic abc",
            ["X-Custom"] = "value",
            ["Host"] = "evil.example.com",
            [" host "] = "evil.example.com",
            ["X-Bad\r\nName"] = "value",
            ["X-Bad-Value"] = "value\r\nX-Injected: 1",
            ["X-Bad-Newline"] = "value\n",
            [""] = "value",
            ["X-Null"] = null!
        };

        Dictionary<string, string> sanitized = AdminDiscoveryService.SanitizeHeaders(headers);

        Assert.Equal(["Authorization", "X-Custom"], sanitized.Keys.Order());
        Assert.Equal("Basic abc", sanitized["authorization"]);
        Assert.Empty(AdminDiscoveryService.SanitizeHeaders(null));
    }

    [Fact]
    public static void SerializerContext_RoundTrips_DevOpsDiscoveryRequest()
    {
        DevOpsDiscoveryRequest input = new("contoso", "My Project", new CredentialOverview(CredentialType.Basic, "pat"), new() { ["X-Custom"] = "value" });

        string json = JsonSerializer.Serialize(input, PulseSerializerContext.Default.DevOpsDiscoveryRequest);
        DevOpsDiscoveryRequest? roundTripped = JsonSerializer.Deserialize(json, PulseSerializerContext.Default.DevOpsDiscoveryRequest);

        Assert.NotNull(roundTripped);
        Assert.Equal(input.Organization, roundTripped.Organization);
        Assert.Equal(input.Project, roundTripped.Project);
        Assert.Equal(input.Credential, roundTripped.Credential);
        Assert.Equal(input.Headers, roundTripped.Headers);
    }

    [Fact]
    public static void SerializerContext_RoundTrips_DevOpsDeploymentDiscoveryResult()
    {
        DevOpsDeploymentDiscoveryResult input = new([new(1, "Production")], [new(42, "CI-Build")]);

        string json = JsonSerializer.Serialize(input, PulseSerializerContext.Default.DevOpsDeploymentDiscoveryResult);
        DevOpsDeploymentDiscoveryResult? roundTripped = JsonSerializer.Deserialize(json, PulseSerializerContext.Default.DevOpsDeploymentDiscoveryResult);

        Assert.NotNull(roundTripped);
        Assert.Equal(input.Environments, roundTripped.Environments);
        Assert.Equal(input.BuildDefinitions, roundTripped.BuildDefinitions);
    }

    [Fact]
    public static void SerializerContext_RoundTrips_DevOpsReleaseDiscoveryResult()
    {
        DevOpsReleaseDiscoveryResult input = new([new(7, "Release-Prod", ["Stage 1", "Stage 2"])]);

        string json = JsonSerializer.Serialize(input, PulseSerializerContext.Default.DevOpsReleaseDiscoveryResult);
        DevOpsReleaseDiscoveryResult? roundTripped = JsonSerializer.Deserialize(json, PulseSerializerContext.Default.DevOpsReleaseDiscoveryResult);

        Assert.NotNull(roundTripped);
        DevOpsReleaseDefinitionOption definition = Assert.Single(roundTripped.ReleaseDefinitions);
        Assert.Equal(7, definition.Id);
        Assert.Equal("Release-Prod", definition.Name);
        Assert.Equal(["Stage 1", "Stage 2"], definition.Stages);
    }

    [Fact]
    public static void SerializerContext_Deserializes_DevOpsUpstreamPayloads()
    {
        DevOpsEnvironmentListResponse? environments = JsonSerializer.Deserialize(
            """{ "count": 1, "value": [{ "id": 1, "name": "Production" }] }""", PulseSerializerContext.Default.DevOpsEnvironmentListResponse);
        DevOpsBuildDefinitionListResponse? builds = JsonSerializer.Deserialize(
            """{ "count": 1, "value": [{ "id": 42, "name": "CI-Build", "path": "\\" }] }""", PulseSerializerContext.Default.DevOpsBuildDefinitionListResponse);
        DevOpsReleaseDefinitionListResponse? releases = JsonSerializer.Deserialize(
            """{ "value": [{ "id": 7, "name": "Release-Prod", "environments": [{ "id": 3, "name": "Stage 1" }] }] }""", PulseSerializerContext.Default.DevOpsReleaseDefinitionListResponse);

        DevOpsEnvironmentItem environment = Assert.Single(environments!.Value!);
        Assert.Equal((1, "Production"), (environment.Id, environment.Name));
        DevOpsBuildDefinitionItem build = Assert.Single(builds!.Value!);
        Assert.Equal((42, "CI-Build"), (build.Id, build.Name));
        DevOpsReleaseDefinitionItem release = Assert.Single(releases!.Value!);
        Assert.Equal((7, "Release-Prod"), (release.Id, release.Name));
        Assert.Equal("Stage 1", Assert.Single(release.Environments!).Name);
    }

    [Fact]
    public static async Task GetDevOpsDeploymentOptionsAsync_ReturnsSortedOptions_AcrossPages()
    {
        using StubHandler handler = new(request =>
        {
            string url = request.RequestUri!.AbsoluteUri;
            if (url.Contains("/build/definitions", StringComparison.Ordinal))
            {
                return Json("""{ "value": [{ "id": 2, "name": "zeta" }, { "id": 1, "name": "Alpha" }] }""");
            }

            if (url.Contains("continuationToken=next%2Fpage", StringComparison.Ordinal))
            {
                return Json("""{ "value": [{ "id": 3, "name": "acceptance" }] }""");
            }

            HttpResponseMessage first = Json("""{ "value": [{ "id": 4, "name": "Production" }, { "id": 5, "name": " " }] }""");
            first.Headers.Add("x-ms-continuationtoken", "next/page");
            return first;
        });

        DevOpsDeploymentDiscoveryResult result = await CreateService(handler).GetDevOpsDeploymentOptionsAsync(HeaderRequest(), CancellationToken.None);

        Assert.Equal([new(3, "acceptance"), new(4, "Production")], result.Environments);
        Assert.Equal([new(1, "Alpha"), new(2, "zeta")], result.BuildDefinitions);
    }

    [Fact]
    public static async Task GetDevOpsReleaseOptionsAsync_FiltersBlankStages_AndPrefersCredential()
    {
        List<string> authorization = [];
        using StubHandler handler = new(request =>
        {
            Assert.Equal("https://vsrm.dev.azure.com/contoso/My%20Project/_apis/release/definitions?$expand=environments&api-version=7.1", request.RequestUri!.AbsoluteUri);
            authorization.AddRange(request.Headers.GetValues("Authorization"));
            return Json("""{ "value": [{ "id": 8, "name": "web" }, { "id": 7, "name": "API", "environments": [{ "name": "Test" }, { "name": " " }, { "name": "Prod" }] }] }""");
        });
        using MemoryCache cache = new(new MemoryCacheOptions());
        cache.Set("auth:Basic:pat", new AuthHeader("Authorization", "Basic stored"));

        DevOpsDiscoveryRequest request = HeaderRequest() with { Credential = new CredentialOverview(CredentialType.Basic, "pat") };
        DevOpsReleaseDiscoveryResult result = await CreateService(handler, cache).GetDevOpsReleaseOptionsAsync(request, CancellationToken.None);

        Assert.Equal(["Basic stored"], authorization);
        Assert.Equal(["API", "web"], result.ReleaseDefinitions.Select(x => x.Name));
        Assert.Equal(["Test", "Prod"], result.ReleaseDefinitions[0].Stages);
        Assert.Empty(result.ReleaseDefinitions[1].Stages);
    }

    [Theory]
    [InlineData(203, "rejected the credentials (HTTP 203)")]
    [InlineData(302, "rejected the credentials (HTTP 302)")]
    [InlineData(401, "rejected the credentials (HTTP 401)")]
    [InlineData(403, "rejected the credentials (HTTP 403)")]
    [InlineData(404, "was not found (HTTP 404)")]
    [InlineData(500, "returned HTTP 500")]
    public static async Task GetDevOpsReleaseOptionsAsync_MapsFailures_WithoutLeakingSecrets(int statusCode, string expected)
    {
        using StubHandler handler = new(_ => new HttpResponseMessage((HttpStatusCode)statusCode) { Content = new StringContent("upstream-body") });

        AdminDiscoveryException exception = await Assert.ThrowsAsync<AdminDiscoveryException>(
            () => CreateService(handler).GetDevOpsReleaseOptionsAsync(HeaderRequest(), CancellationToken.None));

        Assert.Contains(expected, exception.Message);
        Assert.DoesNotContain("upstream-body", exception.ToString());
        Assert.DoesNotContain("header-secret", exception.ToString());
    }

    [Fact]
    public static async Task GetDevOpsDeploymentOptionsAsync_Throws_WhenAuthenticationIsMissing()
    {
        using StubHandler handler = new(_ => throw new InvalidOperationException("No request expected."));

        await Assert.ThrowsAsync<ArgumentException>(
            () => CreateService(handler).GetDevOpsDeploymentOptionsAsync(HeaderRequest() with { Headers = null }, CancellationToken.None));
    }

    [Fact]
    public static async Task GetDevOpsReleaseOptionsAsync_LogsWarning_WhenPagingLimitIsReached()
    {
        int calls = 0;
        using StubHandler handler = new(_ =>
        {
            int page = ++calls;
            HttpResponseMessage response = Json($$"""{ "value": [{ "id": {{page}}, "name": "Release-{{page:D2}}" }] }""");
            response.Headers.Add("x-ms-continuationtoken", $"token-{page}");
            return response;
        });
        CapturingLogger<AdminDiscoveryService> logger = new();

        DevOpsReleaseDiscoveryResult result = await CreateService(handler, logger: logger)
            .GetDevOpsReleaseOptionsAsync(HeaderRequest(), CancellationToken.None);

        Assert.Equal(10, calls);
        Assert.Equal(10, result.ReleaseDefinitions.Count);
        Assert.Contains(logger.Entries, x => x.Level == LogLevel.Warning && x.EventId == 1038);
    }

    [Fact]
    public static async Task GetAzureSubscriptionsAsync_ListsSortsAndFallsBackToSubscriptionId()
    {
        const string subAlpha = "11111111-1111-1111-1111-111111111111";
        const string subFallback = "22222222-2222-2222-2222-222222222222";
        const string subZeta = "33333333-3333-3333-3333-333333333333";

        using StubHandler armHandler = new(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Contains("/subscriptions", request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
            return Json($$"""
            {
              "value": [
                {
                  "id": "/subscriptions/{{subZeta}}",
                  "subscriptionId": "{{subZeta}}",
                  "displayName": "zeta",
                  "state": "Enabled"
                },
                {
                  "id": "/subscriptions/{{subFallback}}",
                  "subscriptionId": "{{subFallback}}",
                  "displayName": "   ",
                  "state": "Enabled"
                },
                {
                  "id": "/subscriptions/{{subAlpha}}",
                  "subscriptionId": "{{subAlpha}}",
                  "displayName": "Alpha",
                  "state": "Enabled"
                },
                {
                  "id": "/subscriptions/",
                  "subscriptionId": "",
                  "displayName": "Missing ID",
                  "state": "Enabled"
                }
              ]
            }
            """);
        });

        using HttpClient armHttp = new(armHandler, disposeHandler: false);
        AdminDiscoveryService service = CreateAzureService(armClient: CreateArmClient(armHttp));

        IReadOnlyList<AzureSubscriptionOption> result = await service.GetAzureSubscriptionsAsync(CancellationToken.None);

        Assert.Equal(
            [
                new AzureSubscriptionOption(subFallback, subFallback),
                new AzureSubscriptionOption(subAlpha, "Alpha"),
                new AzureSubscriptionOption(subZeta, "zeta"),
            ],
            result);
    }

    [Fact]
    public static async Task GetAzureSubscriptionsAsync_ThrowsAdminDiscoveryException_OnUpstreamFailure()
    {
        using StubHandler armHandler = new(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("arm-error-body") });
        using HttpClient armHttp = new(armHandler, disposeHandler: false);
        AdminDiscoveryService service = CreateAzureService(armClient: CreateArmClient(armHttp));

        AdminDiscoveryException ex = await Assert.ThrowsAsync<AdminDiscoveryException>(
            () => service.GetAzureSubscriptionsAsync(CancellationToken.None));

        Assert.Contains("Azure subscriptions", ex.Message);
    }

    [Fact]
    public static async Task GetLogAnalyticsWorkspacesAsync_UsesBearerToken_ExtractsFields_SortsAndPages()
    {
        const string subscriptionId = "11111111-2222-3333-4444-555555555555";
        const string page2Url = $"https://management.azure.com/subscriptions/{subscriptionId}/providers/Microsoft.OperationalInsights/workspaces?api-version=2023-09-01&$skiptoken=page2";
        List<string> authHeaders = [];
        List<string> requestedUrls = [];

        using StubHandler handler = new(request =>
        {
            requestedUrls.Add(request.RequestUri!.AbsoluteUri);
            authHeaders.Add(request.Headers.Authorization!.ToString());

            if (request.RequestUri.AbsoluteUri == page2Url)
            {
                return Json($$"""
                {
                  "value": [
                    {
                      "id": "/subscriptions/{{subscriptionId}}/resourceGroups/rg-alpha/providers/Microsoft.OperationalInsights/workspaces/Alpha-Law",
                      "name": "Alpha-Law",
                      "properties": { "customerId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa" }
                    },
                    {
                      "id": "/subscriptions/{{subscriptionId}}/resourceGroups/rg-unnamed/providers/Microsoft.OperationalInsights/workspaces/unnamed",
                      "name": "",
                      "properties": { "customerId": "00000000-0000-0000-0000-000000000001" }
                    }
                  ]
                }
                """);
            }

            return Json($$"""
            {
              "value": [
                {
                  "id": "/subscriptions/{{subscriptionId}}/resourceGroups/rg-zeta/providers/Microsoft.OperationalInsights/workspaces/zeta-law",
                  "name": "zeta-law",
                  "properties": { "customerId": "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb" }
                },
                {
                  "id": "/subscriptions/{{subscriptionId}}/resourceGroups/rg-skip/providers/Microsoft.OperationalInsights/workspaces/missing-customer",
                  "name": "missing-customer",
                  "properties": {}
                }
              ],
              "nextLink": "{{page2Url}}"
            }
            """);
        });

        AdminDiscoveryService service = CreateAzureService(httpHandler: handler, expectedHttpClientName: AdminDiscoveryService.HttpClientName);

        IReadOnlyList<LogAnalyticsWorkspaceOption> result = await service.GetLogAnalyticsWorkspacesAsync(subscriptionId, CancellationToken.None);

        Assert.Equal(2, requestedUrls.Count);
        Assert.All(authHeaders, h => Assert.Equal("Bearer test-arm-token", h));
        Assert.Equal(
            [
                new LogAnalyticsWorkspaceOption("00000000-0000-0000-0000-000000000001", "00000000-0000-0000-0000-000000000001", "rg-unnamed"),
                new LogAnalyticsWorkspaceOption("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa", "Alpha-Law", "rg-alpha"),
                new LogAnalyticsWorkspaceOption("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb", "zeta-law", "rg-zeta"),
            ],
            result);
    }

    [Fact]
    public static async Task GetLogAnalyticsWorkspacesAsync_RejectsDisallowedNextLink_AndLogsWarning()
    {
        const string subscriptionId = "11111111-2222-3333-4444-555555555555";
        int calls = 0;

        using StubHandler handler = new(_ =>
        {
            calls++;
            return Json($$"""
            {
              "value": [
                {
                  "id": "/subscriptions/{{subscriptionId}}/resourceGroups/rg-prod/providers/Microsoft.OperationalInsights/workspaces/law-prod",
                  "name": "law-prod",
                  "properties": { "customerId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa" }
                }
              ],
              "nextLink": "https://evil.example.com/subscriptions/{{subscriptionId}}/workspaces?page=2"
            }
            """);
        });
        CapturingLogger<AdminDiscoveryService> logger = new();
        AdminDiscoveryService service = CreateAzureService(httpHandler: handler, expectedHttpClientName: AdminDiscoveryService.HttpClientName, logger: logger);

        IReadOnlyList<LogAnalyticsWorkspaceOption> result = await service.GetLogAnalyticsWorkspacesAsync(subscriptionId, CancellationToken.None);

        Assert.Equal(1, calls);
        Assert.Single(result);
        Assert.Contains(logger.Entries, x => x.Level == LogLevel.Warning && x.EventId == 1037);
        Assert.DoesNotContain(logger.Entries, x => x.EventId == 1036);
    }

    [Fact]
    public static async Task GetLogAnalyticsWorkspacesAsync_LogsWarning_WhenPagingLimitIsReached()
    {
        const string subscriptionId = "11111111-2222-3333-4444-555555555555";
        int calls = 0;

        using StubHandler handler = new(_ =>
        {
            int page = ++calls;
            return Json($$"""
            {
              "value": [
                {
                  "id": "/subscriptions/{{subscriptionId}}/resourceGroups/rg-prod/providers/Microsoft.OperationalInsights/workspaces/law-{{page:D2}}",
                  "name": "law-{{page:D2}}",
                  "properties": { "customerId": "00000000-0000-0000-0000-0000000000{{page:D2}}" }
                }
              ],
              "nextLink": "https://management.azure.com/subscriptions/{{subscriptionId}}/providers/Microsoft.OperationalInsights/workspaces?api-version=2023-09-01&$skiptoken=page{{page + 1}}"
            }
            """);
        });
        CapturingLogger<AdminDiscoveryService> logger = new();
        AdminDiscoveryService service = CreateAzureService(httpHandler: handler, expectedHttpClientName: AdminDiscoveryService.HttpClientName, logger: logger);

        IReadOnlyList<LogAnalyticsWorkspaceOption> result = await service.GetLogAnalyticsWorkspacesAsync(subscriptionId, CancellationToken.None);

        Assert.Equal(10, calls);
        Assert.Equal(10, result.Count);
        Assert.Contains(logger.Entries, x => x.Level == LogLevel.Warning && x.EventId == 1036);
    }

    [Fact]
    public static async Task GetLogAnalyticsWorkspacesAsync_ThrowsAdminDiscoveryException_OnNon200Status()
    {
        const string subscriptionId = "11111111-2222-3333-4444-555555555555";
        using StubHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("forbidden-details") });
        AdminDiscoveryService service = CreateAzureService(httpHandler: handler, expectedHttpClientName: AdminDiscoveryService.HttpClientName);

        AdminDiscoveryException ex = await Assert.ThrowsAsync<AdminDiscoveryException>(
            () => service.GetLogAnalyticsWorkspacesAsync(subscriptionId, CancellationToken.None));

        Assert.Contains("HTTP 403", ex.Message);
        Assert.DoesNotContain("forbidden-details", ex.ToString());
    }

    [Fact]
    public static async Task GetWorkspaceApplicationsAsync_ExecutesKqlQuery_AndExtractsNonEmptyAppRoleNames()
    {
        const string workspaceId = "99999999-8888-7777-6666-555555555555";
        string? capturedUrl = null;
        string? capturedBody = null;

        using StubHandler logsHandler = new(async (request, ct) =>
        {
            capturedUrl = request.RequestUri!.AbsoluteUri;
            capturedBody = await request.Content!.ReadAsStringAsync(ct);
            return Json("""
            {
              "tables": [
                {
                  "name": "PrimaryResult",
                  "columns": [
                    { "name": "AppRoleName", "type": "string" }
                  ],
                  "rows": [
                    ["pulseguard-api"],
                    [""],
                    ["   "],
                    [null],
                    ["pulseguard-worker"]
                  ]
                }
              ]
            }
            """);
        });

        using HttpClient logsHttp = new(logsHandler, disposeHandler: false);
        AdminDiscoveryService service = CreateAzureService(logsQueryClient: CreateLogsQueryClient(logsHttp));

        IReadOnlyList<string> result = await service.GetWorkspaceApplicationsAsync(workspaceId, CancellationToken.None);

        Assert.NotNull(capturedUrl);
        Assert.Contains($"/workspaces/{workspaceId}/query", capturedUrl, StringComparison.Ordinal);
        Assert.NotNull(capturedBody);
        Assert.Contains("AppPerformanceCounters", capturedBody, StringComparison.Ordinal);
        Assert.Equal(["pulseguard-api", "pulseguard-worker"], result);
    }

    [Fact]
    public static async Task GetWorkspaceApplicationsAsync_ThrowsAdminDiscoveryException_OnUpstreamFailure()
    {
        const string workspaceId = "99999999-8888-7777-6666-555555555555";
        using StubHandler logsHandler = new(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("logs-error") });
        using HttpClient logsHttp = new(logsHandler, disposeHandler: false);
        AdminDiscoveryService service = CreateAzureService(logsQueryClient: CreateLogsQueryClient(logsHttp));

        AdminDiscoveryException ex = await Assert.ThrowsAsync<AdminDiscoveryException>(
            () => service.GetWorkspaceApplicationsAsync(workspaceId, CancellationToken.None));

        Assert.Contains("Log Analytics workspace", ex.Message);
    }

    [Fact]
    public static async Task GetAzureWebAppsAsync_ListsAndSortsByResourceGroupThenName()
    {
        const string subscriptionId = "11111111-2222-3333-4444-555555555555";

        using StubHandler armHandler = new(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Contains($"/subscriptions/{subscriptionId}/providers/Microsoft.Web/sites", request.RequestUri!.AbsolutePath, StringComparison.Ordinal);
            return Json($$"""
            {
              "value": [
                {
                  "id": "/subscriptions/{{subscriptionId}}/resourceGroups/rg-beta/providers/Microsoft.Web/sites/api-app",
                  "name": "api-app",
                  "type": "Microsoft.Web/sites",
                  "location": "westeurope",
                  "properties": { "resourceGroup": "rg-beta" }
                },
                {
                  "id": "/subscriptions/{{subscriptionId}}/resourceGroups/rg-alpha/providers/Microsoft.Web/sites/zeta-app",
                  "name": "zeta-app",
                  "type": "Microsoft.Web/sites",
                  "location": "westeurope",
                  "properties": {}
                },
                {
                  "id": "/subscriptions/{{subscriptionId}}/resourceGroups/rg-alpha/providers/Microsoft.Web/sites/Alpha-App",
                  "name": "Alpha-App",
                  "type": "Microsoft.Web/sites",
                  "location": "westeurope",
                  "properties": { "resourceGroup": "rg-alpha" }
                }
              ]
            }
            """);
        });

        using HttpClient armHttp = new(armHandler, disposeHandler: false);
        AdminDiscoveryService service = CreateAzureService(armClient: CreateArmClient(armHttp));

        IReadOnlyList<AzureWebAppOption> result = await service.GetAzureWebAppsAsync(subscriptionId, CancellationToken.None);

        Assert.Equal(
            [
                new AzureWebAppOption("Alpha-App", "rg-alpha", subscriptionId),
                new AzureWebAppOption("zeta-app", "rg-alpha", subscriptionId),
                new AzureWebAppOption("api-app", "rg-beta", subscriptionId),
            ],
            result);
    }

    [Fact]
    public static async Task GetAzureWebAppsAsync_ThrowsAdminDiscoveryException_OnUpstreamFailure()
    {
        const string subscriptionId = "11111111-2222-3333-4444-555555555555";
        using StubHandler armHandler = new(_ => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent("arm-failure") });
        using HttpClient armHttp = new(armHandler, disposeHandler: false);
        AdminDiscoveryService service = CreateAzureService(armClient: CreateArmClient(armHttp));

        AdminDiscoveryException ex = await Assert.ThrowsAsync<AdminDiscoveryException>(
            () => service.GetAzureWebAppsAsync(subscriptionId, CancellationToken.None));

        Assert.Contains("Azure Web Apps", ex.Message);
    }

    [Fact]
    public static async Task DiscoveryRoutes_RejectUnauthenticatedAndNonAdminRequests()
    {
        using StubHandler handler = new(_ => throw new InvalidOperationException("No upstream call expected."));
        using HttpClient armHttp = new(handler, disposeHandler: false);
        using HttpClient logsHttp = new(handler, disposeHandler: false);
        AdminDiscoveryService service = CreateAzureService(handler, CreateArmClient(armHttp), CreateLogsQueryClient(logsHttp));

        await using WebApplication app = await CreateDiscoveryRouteTestAppAsync(service);
        using HttpClient client = app.GetTestClient();

        using HttpResponseMessage unauthGet = await client.GetAsync("/api/1.0/admin/discovery/azure/subscriptions");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthGet.StatusCode);

        using HttpResponseMessage unauthPost = await client.PostAsJsonAsync("/api/1.0/admin/discovery/devops/deployments", HeaderRequest());
        Assert.Equal(HttpStatusCode.Unauthorized, unauthPost.StatusCode);

        using HttpRequestMessage nonAdminGet = new(HttpMethod.Get, "/api/1.0/admin/discovery/azure/subscriptions");
        nonAdminGet.Headers.Add(RouteTestAuthHandler.RoleHeader, "Viewer");
        using HttpResponseMessage nonAdminGetResponse = await client.SendAsync(nonAdminGet);
        Assert.Equal(HttpStatusCode.Forbidden, nonAdminGetResponse.StatusCode);

        using HttpRequestMessage nonAdminPost = new(HttpMethod.Post, "/api/1.0/admin/discovery/devops/releases")
        {
            Content = JsonContent.Create(HeaderRequest())
        };
        nonAdminPost.Headers.Add(RouteTestAuthHandler.RoleHeader, "Viewer");
        using HttpResponseMessage nonAdminPostResponse = await client.SendAsync(nonAdminPost);
        Assert.Equal(HttpStatusCode.Forbidden, nonAdminPostResponse.StatusCode);
    }

    [Fact]
    public static async Task DiscoveryRoutes_ReturnBadRequest_ForInvalidInputs()
    {
        using StubHandler handler = new(_ => throw new InvalidOperationException("No upstream call expected."));
        using HttpClient armHttp = new(handler, disposeHandler: false);
        using HttpClient logsHttp = new(handler, disposeHandler: false);
        AdminDiscoveryService service = CreateAzureService(handler, CreateArmClient(armHttp), CreateLogsQueryClient(logsHttp));

        await using WebApplication app = await CreateDiscoveryRouteTestAppAsync(service);
        using HttpClient client = app.GetTestClient();
        client.DefaultRequestHeaders.Add(RouteTestAuthHandler.RoleHeader, AuthSetup.AdministratorPolicy);

        using HttpResponseMessage badSubWorkspaces = await client.GetAsync("/api/1.0/admin/discovery/azure/subscriptions/not-a-guid/workspaces");
        Assert.Equal(HttpStatusCode.BadRequest, badSubWorkspaces.StatusCode);

        using HttpResponseMessage badWorkspaceApps = await client.GetAsync("/api/1.0/admin/discovery/azure/workspaces/not-a-guid/applications");
        Assert.Equal(HttpStatusCode.BadRequest, badWorkspaceApps.StatusCode);

        using HttpResponseMessage badSubWebApps = await client.GetAsync("/api/1.0/admin/discovery/azure/subscriptions/not-a-guid/webapps");
        Assert.Equal(HttpStatusCode.BadRequest, badSubWebApps.StatusCode);

        using HttpResponseMessage badDevOpsOrg = await client.PostAsJsonAsync(
            "/api/1.0/admin/discovery/devops/deployments",
            HeaderRequest() with { Organization = "../evil" });
        Assert.Equal(HttpStatusCode.BadRequest, badDevOpsOrg.StatusCode);

        using HttpResponseMessage badDevOpsProject = await client.PostAsJsonAsync(
            "/api/1.0/admin/discovery/devops/releases",
            HeaderRequest() with { Project = "bad/project" });
        Assert.Equal(HttpStatusCode.BadRequest, badDevOpsProject.StatusCode);

        using HttpResponseMessage missingDevOpsAuth = await client.PostAsJsonAsync(
            "/api/1.0/admin/discovery/devops/deployments",
            HeaderRequest() with { Headers = null, Credential = null });
        Assert.Equal(HttpStatusCode.BadRequest, missingDevOpsAuth.StatusCode);
    }

    [Fact]
    public static async Task DiscoveryRoutes_ReturnBadGatewayWithCleanMessage_OnUpstreamFailure()
    {
        const string validGuid = "11111111-2222-3333-4444-555555555555";
        using StubHandler failingHandler = new(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("secret-upstream-stacktrace") });
        using HttpClient armHttp = new(failingHandler, disposeHandler: false);
        using HttpClient logsHttp = new(failingHandler, disposeHandler: false);
        AdminDiscoveryService service = CreateAzureService(failingHandler, CreateArmClient(armHttp), CreateLogsQueryClient(logsHttp));

        await using WebApplication app = await CreateDiscoveryRouteTestAppAsync(service);
        using HttpClient client = app.GetTestClient();
        client.DefaultRequestHeaders.Add(RouteTestAuthHandler.RoleHeader, AuthSetup.AdministratorPolicy);

        (string ExpectedFragment, Func<Task<HttpResponseMessage>> Call)[] cases =
        [
            ("Azure subscriptions", () => client.GetAsync("/api/1.0/admin/discovery/azure/subscriptions")),
            ("HTTP 500", () => client.GetAsync($"/api/1.0/admin/discovery/azure/subscriptions/{validGuid}/workspaces")),
            ("Log Analytics workspace", () => client.GetAsync($"/api/1.0/admin/discovery/azure/workspaces/{validGuid}/applications")),
            ("Azure Web Apps", () => client.GetAsync($"/api/1.0/admin/discovery/azure/subscriptions/{validGuid}/webapps")),
            ("HTTP 500", () => client.PostAsJsonAsync("/api/1.0/admin/discovery/devops/deployments", HeaderRequest())),
            ("HTTP 500", () => client.PostAsJsonAsync("/api/1.0/admin/discovery/devops/releases", HeaderRequest())),
        ];

        foreach ((string expectedFragment, Func<Task<HttpResponseMessage>> call) in cases)
        {
            using HttpResponseMessage response = await call();
            Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);

            string? message = await response.Content.ReadFromJsonAsync<string>();
            Assert.NotNull(message);
            Assert.Contains(expectedFragment, message);
            Assert.DoesNotContain("secret-upstream-stacktrace", message);
            Assert.DoesNotContain("header-secret", message);
        }
    }

    [Fact]
    public static async Task GetDevOpsOrganizationsAsync_ReturnsKnownOrganizationsOnly_WithoutAuthentication()
    {
        using StubHandler handler = new(_ => throw new InvalidOperationException("No request expected."));

        IReadOnlyList<string> result = await CreateService(handler).GetDevOpsOrganizationsAsync(
            new(null, new() { ["Authorization"] = " ", ["X-Custom"] = "value" }), [" zeta ", "Contoso", "", "  ", null!, "contoso"], CancellationToken.None);

        Assert.Equal(["Contoso", "zeta"], result);
    }

    [Fact]
    public static async Task GetDevOpsOrganizationsAsync_MergesKnownOrganizationsWithAccounts()
    {
        List<string> urls = [];
        using StubHandler handler = new(request =>
        {
            urls.Add(request.RequestUri!.AbsoluteUri);
            Assert.Equal("Basic header-secret", Assert.Single(request.Headers.GetValues("Authorization")));
            return request.RequestUri.AbsolutePath.EndsWith("/profiles/me", StringComparison.Ordinal)
                ? Json($$"""{ "id": "{{ProfileId.ToUpperInvariant()}}" }""")
                : Json("""{ "value": [{ "accountName": "CONTOSO" }, { "accountName": "Alpha" }, { "accountName": " " }, { "accountName": null }, { "accountName": "bad/org" }] }""");
        });

        IReadOnlyList<string> result = await CreateService(handler).GetDevOpsOrganizationsAsync(OrganizationsRequest(), ["zeta", "contoso"], CancellationToken.None);

        Assert.Equal(["Alpha", "contoso", "zeta"], result);
        Assert.Equal(
            [
                "https://app.vssps.visualstudio.com/_apis/profile/profiles/me?api-version=7.1",
                $"https://app.vssps.visualstudio.com/_apis/accounts?memberId={ProfileId}&api-version=7.1",
            ],
            urls);
    }

    [Theory]
    [InlineData(203, false)]
    [InlineData(302, false)]
    [InlineData(401, false)]
    [InlineData(403, false)]
    [InlineData(500, false)]
    [InlineData(401, true)]
    public static async Task GetDevOpsOrganizationsAsync_FallsBackToKnownOrganizations_OnNon200Status(int statusCode, bool failAccounts)
    {
        using StubHandler handler = new(request =>
            failAccounts && request.RequestUri!.AbsolutePath.EndsWith("/profiles/me", StringComparison.Ordinal)
                ? Json($$"""{ "id": "{{ProfileId}}" }""")
                : new HttpResponseMessage((HttpStatusCode)statusCode) { Content = new StringContent("upstream-body") });
        CapturingLogger<AdminDiscoveryService> logger = new();

        IReadOnlyList<string> result = await CreateService(handler, logger: logger).GetDevOpsOrganizationsAsync(OrganizationsRequest(), ["contoso"], CancellationToken.None);

        Assert.Equal(["contoso"], result);
        (LogLevel _, int eventId, string message) = Assert.Single(logger.Entries);
        Assert.Equal(1039, eventId);
        Assert.Contains($"HTTP {statusCode}", message);
        Assert.DoesNotContain("upstream-body", message);
        Assert.DoesNotContain("header-secret", message);
    }

    [Fact]
    public static async Task GetDevOpsOrganizationsAsync_FallsBackToKnownOrganizations_OnUpstreamException()
    {
        using StubHandler throwing = new(_ => throw new HttpRequestException("header-secret"));
        using StubHandler malformed = new(_ => Json("<html>"));

        foreach (StubHandler handler in new[] { throwing, malformed })
        {
            CapturingLogger<AdminDiscoveryService> logger = new();

            IReadOnlyList<string> result = await CreateService(handler, logger: logger).GetDevOpsOrganizationsAsync(OrganizationsRequest(), ["contoso"], CancellationToken.None);

            Assert.Equal(["contoso"], result);
            (LogLevel _, int eventId, string message) = Assert.Single(logger.Entries);
            Assert.Equal(1040, eventId);
            Assert.DoesNotContain("header-secret", message);
        }
    }

    [Fact]
    public static async Task GetDevOpsOrganizationsAsync_FallsBackToKnownOrganizations_WhenCredentialCannotBeResolved()
    {
        using StubHandler handler = new(_ => throw new InvalidOperationException("No request expected."));
        using MemoryCache cache = new(new MemoryCacheOptions());
        CapturingLogger<AdminDiscoveryService> logger = new();

        // Nothing is cached and the auth service has no storage, so resolving the credential fails.
        IReadOnlyList<string> result = await CreateService(handler, cache, logger).GetDevOpsOrganizationsAsync(
            new(new CredentialOverview(CredentialType.Basic, "missing"), null), ["contoso"], CancellationToken.None);

        Assert.Equal(["contoso"], result);
        Assert.Contains(logger.Entries, x => x.EventId == 1035);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("\"me\"")]
    [InlineData("\"11111111-2222-3333-4444-555555555555&x=1\"")]
    public static async Task GetDevOpsOrganizationsAsync_RejectsInvalidProfileIds(string id)
    {
        int calls = 0;
        using StubHandler handler = new(_ =>
        {
            calls++;
            return Json($$"""{ "id": {{id}} }""");
        });

        IReadOnlyList<string> result = await CreateService(handler).GetDevOpsOrganizationsAsync(OrganizationsRequest(), ["contoso"], CancellationToken.None);

        Assert.Equal(["contoso"], result);
        Assert.Equal(1, calls);
    }

    [Fact]
    public static async Task GetDevOpsOrganizationsAsync_PropagatesCallerCancellation()
    {
        using CancellationTokenSource source = new();
        await source.CancelAsync();
        using StubHandler handler = new((_, ct) => Task.FromCanceled<HttpResponseMessage>(ct));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateService(handler).GetDevOpsOrganizationsAsync(OrganizationsRequest(), ["contoso"], source.Token));
    }

    [Theory]
    [InlineData("https://app.vssps.visualstudio.com/_apis/accounts", true)]
    [InlineData("http://app.vssps.visualstudio.com/_apis/accounts", false)]
    [InlineData("https://app.vssps.visualstudio.com:8443/_apis/accounts", false)]
    [InlineData("https://user@app.vssps.visualstudio.com/_apis/accounts", false)]
    [InlineData("https://app.vssps.visualstudio.com.evil.com/_apis/accounts", false)]
    [InlineData("https://dev.azure.com/_apis/accounts", false)]
    public static void IsAllowedDevOpsProfileUri_OnlyAcceptsProfileHost(string uri, bool expected)
        => Assert.Equal(expected, AdminDiscoveryService.IsAllowedDevOpsProfileUri(new Uri(uri)));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("../evil")]
    [InlineData("org?x=1")]
    [InlineData("org@evil.com")]
    public static async Task GetDevOpsProjectsAsync_Throws_ForInvalidOrganization(string? organization)
    {
        using StubHandler handler = new(_ => throw new InvalidOperationException("No request expected."));

        await Assert.ThrowsAsync<ArgumentException>(
            () => CreateService(handler).GetDevOpsProjectsAsync(ProjectsRequest() with { Organization = organization! }, CancellationToken.None));
    }

    [Fact]
    public static async Task GetDevOpsProjectsAsync_Throws_WhenAuthenticationIsMissing()
    {
        using StubHandler handler = new(_ => throw new InvalidOperationException("No request expected."));

        await Assert.ThrowsAsync<ArgumentException>(
            () => CreateService(handler).GetDevOpsProjectsAsync(ProjectsRequest() with { Headers = null }, CancellationToken.None));
    }

    [Fact]
    public static async Task GetDevOpsProjectsAsync_EscapesUrl_Pages_SortsAndDeduplicates()
    {
        List<string> urls = [];
        using StubHandler handler = new(request =>
        {
            urls.Add(request.RequestUri!.AbsoluteUri);
            if (urls.Count > 1)
            {
                return Json("""{ "value": [{ "name": "alpha" }, { "name": "ZETA" }] }""");
            }

            HttpResponseMessage first = Json("""{ "value": [{ "name": "zeta" }, { "name": " " }, { "name": null }, { "name": "My Project" }] }""");
            first.Headers.Add("x-ms-continuationtoken", "next/page");
            return first;
        });

        IReadOnlyList<string> result = await CreateService(handler).GetDevOpsProjectsAsync(ProjectsRequest() with { Organization = "My Org" }, CancellationToken.None);

        Assert.Equal(["alpha", "My Project", "zeta"], result);
        Assert.Equal(
            [
                "https://dev.azure.com/My%20Org/_apis/projects?api-version=7.1",
                "https://dev.azure.com/My%20Org/_apis/projects?api-version=7.1&continuationToken=next%2Fpage",
            ],
            urls);
    }

    [Theory]
    [InlineData(401, "rejected the credentials (HTTP 401)")]
    [InlineData(404, "was not found (HTTP 404)")]
    public static async Task GetDevOpsProjectsAsync_MapsFailures_WithoutLeakingSecrets(int statusCode, string expected)
    {
        using StubHandler handler = new(_ => new HttpResponseMessage((HttpStatusCode)statusCode) { Content = new StringContent("upstream-body") });

        AdminDiscoveryException exception = await Assert.ThrowsAsync<AdminDiscoveryException>(
            () => CreateService(handler).GetDevOpsProjectsAsync(ProjectsRequest(), CancellationToken.None));

        Assert.Contains(expected, exception.Message);
        Assert.DoesNotContain("upstream-body", exception.ToString());
        Assert.DoesNotContain("header-secret", exception.ToString());
    }

    [Fact]
    public static void SerializerContext_RoundTrips_OrganizationAndProjectsRequests()
    {
        CredentialOverview credential = new(CredentialType.Basic, "pat");
        DevOpsOrganizationDiscoveryRequest organizations = new(credential, new() { ["X-Custom"] = "value" });
        DevOpsProjectsDiscoveryRequest projects = new("contoso", credential, new() { ["X-Custom"] = "value" });

        string organizationsJson = JsonSerializer.Serialize(organizations, PulseSerializerContext.Default.DevOpsOrganizationDiscoveryRequest);
        string projectsJson = JsonSerializer.Serialize(projects, PulseSerializerContext.Default.DevOpsProjectsDiscoveryRequest);
        DevOpsOrganizationDiscoveryRequest? organizationsResult = JsonSerializer.Deserialize(organizationsJson, PulseSerializerContext.Default.DevOpsOrganizationDiscoveryRequest);
        DevOpsProjectsDiscoveryRequest? projectsResult = JsonSerializer.Deserialize(projectsJson, PulseSerializerContext.Default.DevOpsProjectsDiscoveryRequest);

        Assert.NotNull(organizationsResult);
        Assert.Equal(credential, organizationsResult.Credential);
        Assert.Equal(organizations.Headers, organizationsResult.Headers);
        Assert.NotNull(projectsResult);
        Assert.Equal("contoso", projectsResult.Organization);
        Assert.Equal(credential, projectsResult.Credential);
        Assert.Equal(projects.Headers, projectsResult.Headers);
    }

    [Fact]
    public static void SerializerContext_RoundTrips_OrganizationAndProjectUpstreamPayloads()
    {
        const string profileJson = """{"id":"11111111-2222-3333-4444-555555555555"}""";
        const string accountsJson = """{"value":[{"accountName":"contoso"}]}""";
        const string projectsJson = """{"value":[{"name":"My Project"}]}""";

        DevOpsProfileResponse? profile = JsonSerializer.Deserialize(profileJson, PulseSerializerContext.Default.DevOpsProfileResponse);
        DevOpsAccountListResponse? accounts = JsonSerializer.Deserialize(accountsJson, PulseSerializerContext.Default.DevOpsAccountListResponse);
        DevOpsProjectListResponse? projects = JsonSerializer.Deserialize(projectsJson, PulseSerializerContext.Default.DevOpsProjectListResponse);

        Assert.Equal(ProfileId, profile!.Id);
        Assert.Equal("contoso", Assert.Single(accounts!.Value!).AccountName);
        Assert.Equal("My Project", Assert.Single(projects!.Value!).Name);
        Assert.Equal(profileJson, JsonSerializer.Serialize(profile, PulseSerializerContext.Default.DevOpsProfileResponse));
        Assert.Equal(accountsJson, JsonSerializer.Serialize(accounts, PulseSerializerContext.Default.DevOpsAccountListResponse));
        Assert.Equal(projectsJson, JsonSerializer.Serialize(projects, PulseSerializerContext.Default.DevOpsProjectListResponse));
    }

    [Theory]
    [InlineData("organizations")]
    [InlineData("projects")]
    public static async Task OrganizationAndProjectRoutes_RejectUnauthenticatedAndNonAdminRequests(string route)
    {
        using StubHandler handler = new(_ => throw new InvalidOperationException("No upstream call expected."));
        await using WebApplication app = await CreateDiscoveryRouteTestAppAsync(CreateService(handler));
        using HttpClient client = app.GetTestClient();
        string url = $"/api/1.0/admin/discovery/devops/{route}";

        using HttpResponseMessage unauthenticated = await client.PostAsJsonAsync(url, ProjectsRequest());
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);

        client.DefaultRequestHeaders.Add(RouteTestAuthHandler.RoleHeader, "Viewer");
        using HttpResponseMessage nonAdmin = await client.PostAsJsonAsync(url, ProjectsRequest());
        Assert.Equal(HttpStatusCode.Forbidden, nonAdmin.StatusCode);
    }

    [Fact]
    public static async Task ProjectsRoute_ReturnsExpectedStatusCodes()
    {
        const string url = "/api/1.0/admin/discovery/devops/projects";
        HttpStatusCode upstreamStatus = HttpStatusCode.OK;
        using StubHandler handler = new(_ =>
        {
            HttpResponseMessage response = Json("""{ "value": [{ "name": "web" }, { "name": "API" }] }""");
            response.StatusCode = upstreamStatus;
            return response;
        });
        await using WebApplication app = await CreateDiscoveryRouteTestAppAsync(CreateService(handler));
        using HttpClient client = app.GetTestClient();
        client.DefaultRequestHeaders.Add(RouteTestAuthHandler.RoleHeader, AuthSetup.AdministratorPolicy);

        using HttpResponseMessage invalidOrganization = await client.PostAsJsonAsync(url, ProjectsRequest() with { Organization = "../evil" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidOrganization.StatusCode);

        using HttpResponseMessage missingAuth = await client.PostAsJsonAsync(url, ProjectsRequest() with { Headers = null });
        Assert.Equal(HttpStatusCode.BadRequest, missingAuth.StatusCode);

        using HttpResponseMessage success = await client.PostAsJsonAsync(url, ProjectsRequest());
        Assert.Equal(HttpStatusCode.OK, success.StatusCode);
        Assert.Equal(["API", "web"], await success.Content.ReadFromJsonAsync<List<string>>());

        upstreamStatus = HttpStatusCode.InternalServerError;
        using HttpResponseMessage failure = await client.PostAsJsonAsync(url, ProjectsRequest());
        Assert.Equal(HttpStatusCode.BadGateway, failure.StatusCode);
        Assert.Contains("HTTP 500", await failure.Content.ReadFromJsonAsync<string>());
    }

    [Fact]
    public static async Task OrganizationsRoute_LoadsKnownOrganizationsFromAgentConfigurations()
    {
        string? tableQuery = null;
        using StubHandler tableHandler = new(request =>
        {
            tableQuery = Uri.UnescapeDataString(request.RequestUri!.Query).Replace('+', ' ');
            return Json("""
            {
              "value": [
                { "PartitionKey": "a", "RowKey": "DevOpsRelease", "Location": "zeta" },
                { "PartitionKey": "b", "RowKey": "DevOpsDeployment", "Location": "Contoso" },
                { "PartitionKey": "c", "RowKey": "DevOpsDeployment", "Location": "contoso" },
                { "PartitionKey": "d", "RowKey": "DevOpsDeployment" }
              ]
            }
            """);
        });
        using StubHandler handler = new(_ => throw new InvalidOperationException("No upstream call expected."));
        await using WebApplication app = await CreateDiscoveryRouteTestAppAsync(CreateService(handler), tableHandler);
        using HttpClient client = app.GetTestClient();
        client.DefaultRequestHeaders.Add(RouteTestAuthHandler.RoleHeader, AuthSetup.AdministratorPolicy);

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/1.0/admin/discovery/devops/organizations", new DevOpsOrganizationDiscoveryRequest(null, null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Contoso", "zeta"], await response.Content.ReadFromJsonAsync<List<string>>());
        Assert.NotNull(tableQuery);
        Assert.Contains("RowKey eq 'DevOpsDeployment'", tableQuery);
        Assert.Contains("RowKey eq 'DevOpsRelease'", tableQuery);
    }

    private const string ProfileId = "11111111-2222-3333-4444-555555555555";

    private static DevOpsOrganizationDiscoveryRequest OrganizationsRequest()
        => new(null, new() { ["Authorization"] = "Basic header-secret" });

    private static DevOpsProjectsDiscoveryRequest ProjectsRequest()
        => new("contoso", null, new() { ["Authorization"] = "Basic header-secret" });

    private static DevOpsDiscoveryRequest HeaderRequest()
        => new("contoso", "My Project", null, new() { ["Authorization"] = "Basic header-secret" });

    private static HttpResponseMessage Json(string content)
        => new(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8, "application/json") };

    // Only the HTTP client factory and the auth cache are used by the DevOps paths under test.
    private static AdminDiscoveryService CreateService(StubHandler handler, IMemoryCache? cache = null, ILogger<AdminDiscoveryService>? logger = null)
        => new(
            new StubHttpClientFactory(handler, AdminDiscoveryService.DevOpsHttpClientName),
            null!,
            null!,
            null!,
            new AuthService(null!, null!, cache!, null!),
            logger ?? NullLogger<AdminDiscoveryService>.Instance);

    private static AdminDiscoveryService CreateAzureService(
        StubHandler? httpHandler = null,
        ArmClient? armClient = null,
        LogsQueryClient? logsQueryClient = null,
        string? expectedHttpClientName = null,
        ILogger<AdminDiscoveryService>? logger = null)
        => new(
            httpHandler is not null ? new StubHttpClientFactory(httpHandler, expectedHttpClientName) : null!,
            armClient!,
            logsQueryClient!,
            new FakeTokenCredential(),
            new AuthService(null!, null!, null!, null!),
            logger ?? NullLogger<AdminDiscoveryService>.Instance);

    private static ArmClient CreateArmClient(HttpClient httpClient)
        => new(new FakeTokenCredential(), "11111111-2222-3333-4444-555555555555", new ArmClientOptions
        {
            Transport = new FakePipelineTransport(httpClient),
            Retry = { MaxRetries = 0 },
        });

    private static LogsQueryClient CreateLogsQueryClient(HttpClient httpClient)
        => new(new FakeTokenCredential(), new LogsQueryClientOptions
        {
            Transport = new FakePipelineTransport(httpClient),
            Retry = { MaxRetries = 0 },
        });

    private static async Task<WebApplication> CreateDiscoveryRouteTestAppAsync(AdminDiscoveryService service, StubHandler? tableHandler = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(x => x.SerializerOptions.TypeInfoResolverChain.Insert(0, PulseSerializerContext.Default));
        builder.Services.AddSingleton(service);
        AddStubPulseContext(builder.Services, tableHandler ?? new StubHandler(_ => throw new InvalidOperationException("No storage call expected.")));
        builder.Services.AddAuthentication(RouteTestAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, RouteTestAuthHandler>(RouteTestAuthHandler.SchemeName, _ => { });
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(AuthSetup.AdministratorPolicy, policy => policy.RequireAuthenticatedUser().RequireRole(AuthSetup.AdministratorPolicy));

        WebApplication app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();

        RouteGroupBuilder group = app.MapGroup("api/1.0/admin")
            .RequireAuthorization(AuthSetup.AdministratorPolicy)
            .MapGroup("discovery");
        AdminDiscoveryRoutes.Map(group);

        await app.StartAsync();
        return app;
    }

    private static void AddStubPulseContext(IServiceCollection services, StubHandler tableHandler)
    {
        TableClientOptions options = new()
        {
            Transport = new FakePipelineTransport(new HttpClient(tableHandler)),
            Retry = { MaxRetries = 0 },
        };
        services.AddSingleton(new TableServiceClient("UseDevelopmentStorage=true", options));
        services.AddSingleton(new BlobServiceClient("UseDevelopmentStorage=true"));
        services.AddPulseContext(
            tables =>
            {
                tables.CreateTableIfNotExists = CreateIfNotExistsMode.Disabled;
                tables.EnableFluentCompilationAtRuntime();
            },
            blobs =>
            {
                blobs.CreateContainerIfNotExists = CreateIfNotExistsMode.Disabled;
                blobs.Serializer = new PulseBlobSerializer();
                blobs.EnableCompilationAtRuntime();
            });
    }

    private sealed class StubHttpClientFactory(StubHandler handler, string? expectedName = null) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            if (expectedName is not null)
            {
                Assert.Equal(expectedName, name);
            }

            return new HttpClient(handler, disposeHandler: false);
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
            : this((request, _) => Task.FromResult(respond(request)))
        {
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => respond(request, cancellationToken);
    }

    private sealed class FakeTokenCredential : TokenCredential
    {
        private static readonly AccessToken Token = new("test-arm-token", DateTimeOffset.UtcNow.AddHours(1));

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) => Token;

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) => ValueTask.FromResult(Token);
    }

    private sealed class FakePipelineTransport(HttpClient client) : HttpPipelineTransport
    {
        private readonly HttpClientTransport _inner = new(client);

        public override Request CreateRequest() => _inner.CreateRequest();

        public override void Process(HttpMessage message) => _inner.Process(message);

        public override ValueTask ProcessAsync(HttpMessage message) => _inner.ProcessAsync(message);
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, int EventId, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, eventId.Id, formatter(state, exception)));
    }

    private sealed class RouteTestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        internal const string SchemeName = "DiscoveryRouteTest";
        internal const string RoleHeader = "X-Test-Role";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(RoleHeader, out Microsoft.Extensions.Primitives.StringValues roles) || roles.Count == 0)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            List<Claim> claims = [new(ClaimTypes.Name, "test-user")];
            foreach (string? role in roles)
            {
                if (!string.IsNullOrWhiteSpace(role))
                {
                    claims.Add(new Claim(ClaimTypes.Role, role));
                }
            }

            ClaimsIdentity identity = new(claims, SchemeName);
            AuthenticationTicket ticket = new(new ClaimsPrincipal(identity), SchemeName);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
