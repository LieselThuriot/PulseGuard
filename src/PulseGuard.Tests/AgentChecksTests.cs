using Azure;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Monitor.Query.Logs;
using Azure.Monitor.Query.Logs.Models;
using Azure.ResourceManager;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PulseGuard.Agents;
using PulseGuard.Agents.Implementations;
using PulseGuard.Entities;
using PulseGuard.Models;
using PulseGuard.Services;
using System.Net;
using System.Globalization;
using System.Text.Json;

namespace PulseGuard.Tests;

public sealed class AgentChecksTests
{
    private static readonly ILogger<AgentCheck> Logger = NullLogger<AgentCheck>.Instance;
    private const string SubscriptionId = "00000000-0000-0000-0000-000000000000";

    [Theory]
    [InlineData(12.5, 12.5)]
    [InlineData(0.0001, 0.0001)]
    [InlineData(0.0, null)]
    [InlineData(-1.0, null)]
    [InlineData(double.NaN, null)]
    [InlineData(double.PositiveInfinity, null)]
    [InlineData(double.NegativeInfinity, null)]
    public static void LargerThanZero_ReturnsValueOnlyWhenFinitePositive(double value, double? expected)
        => Assert.Equal(expected, AgentCheck.LargerThanZero(value));

    [Fact]
    public static void LargerThanZero_ReturnsNull_ForNullValue()
        => Assert.Null(AgentCheck.LargerThanZero(null));

    [Theory]
    [InlineData("ApplicationInsights", typeof(ApplicationInsightsAgent))]
    [InlineData("LogAnalyticsWorkspace", typeof(LogAnalyticsWorkspaceAgent))]
    [InlineData("WebAppDeployment", typeof(WebAppDeploymentAgent))]
    [InlineData("DevOpsDeployment", typeof(DevOpsDeploymentAgent))]
    [InlineData("DevOpsRelease", typeof(DevOpsReleaseAgent))]
    public static void AgentCheckFactory_CreatesExpectedAgent_ForEachType(string type, Type expected)
    {
        using HttpClient client = new();
        AgentCheckFactory factory = new(client, null!, null!, Logger);

        PulseAgentConfiguration option = new() { ApplicationName = "app" };
        IAgentCheck check = factory.Create(type, [option], null);

        Assert.IsType(expected, check);
    }

    [Fact]
    public static void AgentCheckFactory_Throws_ForInvalidType()
    {
        using HttpClient client = new();
        AgentCheckFactory factory = new(client, null!, null!, Logger);

        Assert.Throws<ArgumentOutOfRangeException>(() => factory.Create("Unknown", [], null));
    }

    [Fact]
    public static Task PulseCheckExecutor_ExecuteAsync_ReturnsImmediately_ForEmptyConfigs()
    {
        PulseCheckExecutor executor = new(null!, null!, null!, null!, NullLogger<PulseCheckExecutor>.Instance, TimeProvider.System);

        return executor.ExecuteAsync("ApplicationInsights", [], CancellationToken.None);
    }

    [Fact]
    public static async Task ApplicationInsightsAgent_DeserializesNullCells_AsNullMetrics()
    {
        PulseAgentConfiguration option = new() { Location = "https://ai.test/query" };
        using HttpClient client = new(FakeHttpMessageHandler.Respond(HttpStatusCode.OK, """{"Tables":[{"Rows":[[12.5,null,0]]}]}"""));
        ApplicationInsightsAgent agent = new(client, [option], null, Logger);

        IReadOnlyList<AgentReport> reports = await agent.CheckAsync(CancellationToken.None);

        PulseAgentReport report = Assert.IsType<PulseAgentReport>(Assert.Single(reports));
        Assert.Same(option, report.Options);
        Assert.Equal(12.5, report.CpuPercentage);
        Assert.Null(report.Memory);
        Assert.Null(report.InputOutput);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(500)]
    public static async Task ApplicationInsightsAgent_ReturnsFail_ForNonSuccessStatus(int statusCode)
    {
        PulseAgentConfiguration option = new() { Location = "https://ai.test/query" };
        using HttpClient client = new(FakeHttpMessageHandler.Respond((HttpStatusCode)statusCode, """{"Tables":[{"Rows":[[1,1,1]]}]}"""));
        ApplicationInsightsAgent agent = new(client, [option], null, Logger);

        IReadOnlyList<AgentReport> reports = await agent.CheckAsync(CancellationToken.None);

        AssertFailReport(option, Assert.Single(reports));
    }

    [Fact]
    public static async Task ApplicationInsightsAgent_ReturnsFail_ForWhitespaceBody()
    {
        PulseAgentConfiguration option = new() { Location = "https://ai.test/query" };
        using HttpClient client = new(FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "   "));
        ApplicationInsightsAgent agent = new(client, [option], null, Logger);

        IReadOnlyList<AgentReport> reports = await agent.CheckAsync(CancellationToken.None);

        AssertFailReport(option, Assert.Single(reports));
    }

    [Fact]
    public static async Task ApplicationInsightsAgent_ContinuesWithRemainingOptions_WhenOneRequestThrows()
    {
        PulseAgentConfiguration failing = new() { Location = "https://ai.test/failing" };
        PulseAgentConfiguration healthy = new() { Location = "https://ai.test/healthy" };
        FakeHttpMessageHandler handler = new((request, _) => request.Url.Contains("failing", StringComparison.Ordinal)
            ? Task.FromException<HttpResponseMessage>(new HttpRequestException("boom"))
            : Task.FromResult(FakeHttpMessageHandler.CreateResponse(HttpStatusCode.OK, """{"Tables":[{"Rows":[[12.5,null,0]]}]}""")));
        using HttpClient client = new(handler);
        ApplicationInsightsAgent agent = new(client, [failing, healthy], null, Logger);

        IReadOnlyList<AgentReport> reports = await agent.CheckAsync(CancellationToken.None);

        Assert.Equal(2, reports.Count);
        AssertFailReport(failing, reports[0]);
        PulseAgentReport second = Assert.IsType<PulseAgentReport>(reports[1]);
        Assert.Same(healthy, second.Options);
        Assert.Equal(12.5, second.CpuPercentage);
    }

    [Fact]
    public static async Task ApplicationInsightsAgent_PropagatesOperationCanceledException()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        using HttpClient client = new(new FakeHttpMessageHandler((_, ct) => Task.FromCanceled<HttpResponseMessage>(ct)));
        ApplicationInsightsAgent agent = new(client, [new PulseAgentConfiguration { Location = "https://ai.test/query" }], null, Logger);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => agent.CheckAsync(cts.Token));
    }

    [Fact]
    public static async Task LogAnalyticsWorkspaceAgent_ReturnsEmpty_WithoutQuerying_WhenNoOptions()
    {
        StubLogsQueryClient client = new((_, _, _, _, _) => throw new InvalidOperationException("should not query"));
        LogAnalyticsWorkspaceAgent agent = new(client, [], Logger);

        IReadOnlyList<AgentReport> reports = await agent.CheckAsync(CancellationToken.None);

        Assert.Empty(reports);
        Assert.Equal(0, client.CallCount);
    }

    [Fact]
    public static async Task LogAnalyticsWorkspaceAgent_MatchesAppRoleNameCaseInsensitively()
    {
        PulseAgentConfiguration config = LogAgentConfig("MyApp", "sqid-1");
        StubLogsQueryClient client = StubWith(("MYAPP", 10d, 50d, 3d));
        LogAnalyticsWorkspaceAgent agent = new(client, [config], Logger);

        IReadOnlyList<AgentReport> reports = await agent.CheckAsync(CancellationToken.None);

        PulseAgentReport report = Assert.IsType<PulseAgentReport>(Assert.Single(reports));
        Assert.Same(config, report.Options);
        Assert.Equal(10d, report.CpuPercentage);
        Assert.Equal(50d, report.Memory);
        Assert.Equal(3d, report.InputOutput);
    }

    [Fact]
    public static async Task LogAnalyticsWorkspaceAgent_ReportsEveryConfig_SharingAnAppRoleName()
    {
        PulseAgentConfiguration first = LogAgentConfig("app", "sqid-a");
        PulseAgentConfiguration second = LogAgentConfig("app", "sqid-b");
        StubLogsQueryClient client = StubWith(("app", 10d, 50d, 3d));
        LogAnalyticsWorkspaceAgent agent = new(client, [first, second], Logger);

        IReadOnlyList<AgentReport> reports = await agent.CheckAsync(CancellationToken.None);

        Assert.Equal(2, reports.Count);
        Assert.Contains(reports, r => ReferenceEquals(r.Options, first));
        Assert.Contains(reports, r => ReferenceEquals(r.Options, second));
    }

    [Fact]
    public static async Task LogAnalyticsWorkspaceAgent_SkipsUnknownAppRoleNames_WithoutFailingBatch()
    {
        PulseAgentConfiguration config = LogAgentConfig("app", "sqid-1");
        StubLogsQueryClient client = StubWith(("unknown", 1d, 1d, 1d), ("app", 10d, 50d, 3d));
        LogAnalyticsWorkspaceAgent agent = new(client, [config], Logger);

        IReadOnlyList<AgentReport> reports = await agent.CheckAsync(CancellationToken.None);

        PulseAgentReport report = Assert.IsType<PulseAgentReport>(Assert.Single(reports));
        Assert.Same(config, report.Options);
        Assert.Equal(10d, report.CpuPercentage);
    }

    [Theory]
    [InlineData(double.NaN, 50d, 3d, null, 50d, 3d)]
    [InlineData(-1d, 50d, 0d, null, 50d, null)]
    [InlineData(10d, double.PositiveInfinity, -0.5d, 10d, null, null)]
    [InlineData(10d, double.NegativeInfinity, double.NaN, 10d, null, null)]
    public static async Task LogAnalyticsWorkspaceAgent_FiltersNonFiniteAndNonPositiveMetrics(double cpu, double memory, double io, double? expectedCpu, double? expectedMemory, double? expectedIo)
    {
        PulseAgentConfiguration config = LogAgentConfig("app", "sqid-1");
        StubLogsQueryClient client = StubWith(("app", cpu, memory, io));
        LogAnalyticsWorkspaceAgent agent = new(client, [config], Logger);

        IReadOnlyList<AgentReport> reports = await agent.CheckAsync(CancellationToken.None);

        PulseAgentReport report = Assert.IsType<PulseAgentReport>(Assert.Single(reports));
        Assert.Same(config, report.Options);
        Assert.Equal(expectedCpu, report.CpuPercentage);
        Assert.Equal(expectedMemory, report.Memory);
        Assert.Equal(expectedIo, report.InputOutput);
    }

    [Fact]
    public static Task LogAnalyticsWorkspaceAgent_PropagatesOperationCanceledException()
    {
        StubLogsQueryClient client = new((_, _, _, _, _) => Task.FromException<Response<LogsQueryResult>>(new OperationCanceledException()));
        LogAnalyticsWorkspaceAgent agent = new(client, [LogAgentConfig("app", "sqid-1")], Logger);

        return Assert.ThrowsAnyAsync<OperationCanceledException>(() => agent.CheckAsync(CancellationToken.None));
    }

    [Fact]
    public static async Task LogAnalyticsWorkspaceAgent_ReturnsFail_WhenQueryThrows()
    {
        PulseAgentConfiguration config = LogAgentConfig("app", "sqid-1");
        StubLogsQueryClient client = new((_, _, _, _, _) => Task.FromException<Response<LogsQueryResult>>(new InvalidOperationException("boom")));
        LogAnalyticsWorkspaceAgent agent = new(client, [config], Logger);

        IReadOnlyList<AgentReport> reports = await agent.CheckAsync(CancellationToken.None);

        AssertFailReport(config, Assert.Single(reports));
    }

    [Fact]
    public static async Task DevOpsDeploymentAgent_EscapesUrlSegments_AndAppliesHeadersAndAuth()
    {
        PulseAgentConfiguration option = new()
        {
            Location = "My Project",
            ApplicationName = "My Team",
            SubscriptionId = "env 1",
            BuildDefinitionId = 7,
            Headers = "X-Custom:one;X-Other:a:b",
        };
        FakeHttpMessageHandler handler = FakeHttpMessageHandler.Respond(HttpStatusCode.OK, Json(new { value = Array.Empty<object>() }));
        using HttpClient client = new(handler);
        DevOpsDeploymentAgent agent = new(client, [option], new AuthHeader("Authorization", "Bearer token"), Logger);

        await agent.CheckAsync(CancellationToken.None);

        CapturedRequest request = Assert.Single(handler.Requests);
        Assert.Equal("https://dev.azure.com/My%20Project/My%20Team/_apis/distributedtask/environments/env%201/environmentdeploymentrecords?api-version=7.1&top=5", request.Url);
        Assert.Equal(["one"], request.Headers["X-Custom"]);
        Assert.Equal(["a:b"], request.Headers["X-Other"]);
        Assert.Equal(["Bearer token"], request.Headers["Authorization"]);
    }

    [Fact]
    public static async Task DevOpsDeploymentAgent_FiltersCancelledAndOutOfWindowDeployments()
    {
        PulseAgentConfiguration option = DevOpsOption(buildDefinitionId: 7);
        string records = Json(new
        {
            value = new[]
            {
                Deployment("succeeded", DateTimeOffset.UtcNow.AddMinutes(-30), owner: 1, definition: 7),
                Deployment("cancelled", DateTimeOffset.UtcNow.AddMinutes(-10), owner: 2, definition: 7),
                Deployment("succeeded", DateTimeOffset.UtcNow.AddHours(-3), owner: 3, definition: 7),
            }
        });
        using HttpClient client = new(DevOpsHandler(records, BuildJson()));
        DevOpsDeploymentAgent agent = new(client, [option], null, Logger);

        IReadOnlyList<AgentReport> reports = await agent.CheckAsync(CancellationToken.None);

        DeploymentAgentReport report = Assert.IsType<DeploymentAgentReport>(Assert.Single(reports));
        Assert.Same(option, report.Options);
        Assert.Equal("succeeded", report.Status);
        Assert.Equal("Jane Doe", report.Author);
        Assert.Equal("abc123", report.CommitId);
        Assert.Equal("20260101.1", report.BuildNumber);
    }

    [Fact]
    public static async Task DevOpsDeploymentAgent_CachesBuildEnrichment_ForSharedBuildId()
    {
        PulseAgentConfiguration option = DevOpsOption(buildDefinitionId: 7);
        string records = Json(new
        {
            value = new[]
            {
                Deployment("succeeded", DateTimeOffset.UtcNow.AddMinutes(-20), owner: 42, definition: 7),
                Deployment("succeeded", DateTimeOffset.UtcNow.AddMinutes(-10), owner: 42, definition: 7),
            }
        });
        FakeHttpMessageHandler handler = DevOpsHandler(records, BuildJson());
        using HttpClient client = new(handler);
        DevOpsDeploymentAgent agent = new(client, [option], null, Logger);

        IReadOnlyList<AgentReport> reports = await agent.CheckAsync(CancellationToken.None);

        Assert.Equal(2, reports.Count);
        Assert.Single(handler.Requests, r => r.Url.Contains("/_apis/build/builds/42", StringComparison.Ordinal));
    }

    [Fact]
    public static async Task DevOpsDeploymentAgent_PropagatesOperationCanceledException()
    {
        using HttpClient client = new(new FakeHttpMessageHandler((_, _) => Task.FromException<HttpResponseMessage>(new OperationCanceledException())));
        DevOpsDeploymentAgent agent = new(client, [DevOpsOption(buildDefinitionId: 7)], null, Logger);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => agent.CheckAsync(CancellationToken.None));
    }

    [Fact]
    public static async Task DevOpsReleaseAgent_EscapesUrlSegments_AndAppliesAuthOnce()
    {
        PulseAgentConfiguration option = new()
        {
            Location = "My Project",
            ApplicationName = "My Team",
            SubscriptionId = "7 x",
            StageName = "Prod",
        };
        FakeHttpMessageHandler handler = FakeHttpMessageHandler.Respond(HttpStatusCode.OK, Json(new { value = Array.Empty<object>() }));
        using HttpClient client = new(handler);
        DevOpsReleaseAgent agent = new(client, [option], new AuthHeader("Authorization", "Bearer token"), Logger);

        await agent.CheckAsync(CancellationToken.None);

        CapturedRequest request = Assert.Single(handler.Requests);
        Assert.Equal("https://vsrm.dev.azure.com/My%20Project/My%20Team/_apis/release/deployments?definitionId=7%20x&latestAttemptsOnly=true&queryOrder=descending&$top=5&api-version=7.1", request.Url);
        Assert.Equal(["Bearer token"], request.Headers["Authorization"]);
    }

    [Fact]
    public static async Task DevOpsReleaseAgent_SkipsConfigs_WithNullOrEmptyStageName()
    {
        PulseAgentConfiguration nullStage = ReleaseOption(stageName: null);
        PulseAgentConfiguration emptyStage = ReleaseOption(stageName: string.Empty);
        PulseAgentConfiguration prod = ReleaseOption(stageName: "Prod");
        FakeHttpMessageHandler handler = ReleaseHandler(
            Json(new { value = new[] { ReleaseItem(1, "succeeded", "Prod", "https://vsrm.test/detail/1") } }),
            ReleaseDetails(DateTimeOffset.UtcNow.AddMinutes(-10)));
        using HttpClient client = new(handler);
        DevOpsReleaseAgent agent = new(client, [nullStage, emptyStage, prod], null, Logger);

        IReadOnlyList<AgentReport> reports = await agent.CheckAsync(CancellationToken.None);

        DeploymentAgentReport report = Assert.IsType<DeploymentAgentReport>(Assert.Single(reports));
        Assert.Same(prod, report.Options);
        Assert.Single(handler.Requests, r => r.Url.Contains("/detail/", StringComparison.Ordinal));
    }

    [Fact]
    public static void DevOpsReleaseDetailsEnvironment_GetRange_UsesEarliestStartAndLatestFinish_WhenJobsAreOutOfOrder()
    {
        DateTimeOffset t = DateTimeOffset.UtcNow.AddHours(-1);
        DevOpsReleaseDetailsEnvironment details = new(
            "succeeded",
            new DevOpsReleaseEnvironmentCreatedBy("Jane Doe"),
            [
                new DevOpsReleaseDetailsEnvironmentDeploySteps(
                [
                    new DevOpsReleaseDetailsEnvironmentReleaseDeployPhases(
                    [
                        new DevOpsReleaseDetailsEnvironmentDeploymentJobs(new DevOpsReleaseDetailsEnvironmentDeploymentJob(t.AddMinutes(30), t.AddMinutes(40))),
                        new DevOpsReleaseDetailsEnvironmentDeploymentJobs(new DevOpsReleaseDetailsEnvironmentDeploymentJob(t, t.AddMinutes(10))),
                        new DevOpsReleaseDetailsEnvironmentDeploymentJobs(new DevOpsReleaseDetailsEnvironmentDeploymentJob(t.AddMinutes(15), t.AddMinutes(60))),
                    ]),
                ]),
            ]);

        (DateTimeOffset? start, DateTimeOffset? end) = details.GetRange();

        Assert.Equal(t, start);
        Assert.Equal(t.AddMinutes(60), end);
    }

    [Fact]
    public static async Task DevOpsReleaseAgent_PropagatesOperationCanceledException()
    {
        using HttpClient client = new(new FakeHttpMessageHandler((_, _) => Task.FromException<HttpResponseMessage>(new OperationCanceledException())));
        DevOpsReleaseAgent agent = new(client, [ReleaseOption(stageName: "Prod")], null, Logger);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => agent.CheckAsync(CancellationToken.None));
    }

    [Fact]
    public static async Task WebAppDeploymentAgent_MapsDeploymentStatus_IncludingUnknownValues()
    {
        PulseAgentConfiguration option = WebAppOption("healthy-app");
        FakeHttpMessageHandler handler = WebAppHandler(
            WebAppDeployment(DateTimeOffset.UtcNow.AddMinutes(-50), 0),
            WebAppDeployment(DateTimeOffset.UtcNow.AddMinutes(-40), 1),
            WebAppDeployment(DateTimeOffset.UtcNow.AddMinutes(-30), 2),
            WebAppDeployment(DateTimeOffset.UtcNow.AddMinutes(-20), 3),
            WebAppDeployment(DateTimeOffset.UtcNow.AddMinutes(-10), 4),
            WebAppDeployment(DateTimeOffset.UtcNow.AddMinutes(-5), 99));

        IReadOnlyList<AgentReport> reports = await RunWebAppAgentAsync(handler, [option], CancellationToken.None);

        string[] statuses = [.. reports.Cast<DeploymentAgentReport>().Select(r => r.Status)];
        Assert.Equal(["Pending", "Building", "Deploying", "Failed", "Succeeded", "99"], statuses);
    }

    [Fact]
    public static async Task WebAppDeploymentAgent_KeepsInWindowDeployment_WhenOutOfWindowDeploymentComesFirst()
    {
        DateTimeOffset inWindow = DateTimeOffset.UtcNow.AddMinutes(-10);
        FakeHttpMessageHandler handler = WebAppHandler(
            WebAppDeployment(DateTimeOffset.UtcNow.AddHours(-3), 4),
            WebAppDeployment(inWindow, 4));

        IReadOnlyList<AgentReport> reports = await RunWebAppAgentAsync(handler, [WebAppOption("healthy-app")], CancellationToken.None);

        DeploymentAgentReport report = Assert.IsType<DeploymentAgentReport>(Assert.Single(reports));
        Assert.Equal(inWindow, report.Start);
    }

    [Fact]
    public static async Task WebAppDeploymentAgent_ParsesEnrichments_FromJsonMessage()
    {
        string message = Json(new { Type = "web", CommitId = "abc123", BuildNumber = "42" });
        FakeHttpMessageHandler handler = WebAppHandler(WebAppDeployment(DateTimeOffset.UtcNow.AddMinutes(-10), 4, message));

        IReadOnlyList<AgentReport> reports = await RunWebAppAgentAsync(handler, [WebAppOption("healthy-app")], CancellationToken.None);

        DeploymentAgentReport report = Assert.IsType<DeploymentAgentReport>(Assert.Single(reports));
        Assert.Equal("web", report.Type);
        Assert.Equal("abc123", report.CommitId);
        Assert.Equal("42", report.BuildNumber);
    }

    [Theory]
    [InlineData("deployed by pipeline")]
    [InlineData("{not json")]
    public static async Task WebAppDeploymentAgent_KeepsReport_WhenMessageIsNotJson(string message)
    {
        FakeHttpMessageHandler handler = WebAppHandler(WebAppDeployment(DateTimeOffset.UtcNow.AddMinutes(-10), 4, message));

        IReadOnlyList<AgentReport> reports = await RunWebAppAgentAsync(handler, [WebAppOption("healthy-app")], CancellationToken.None);

        DeploymentAgentReport report = Assert.IsType<DeploymentAgentReport>(Assert.Single(reports));
        Assert.Equal("Succeeded", report.Status);
        Assert.Null(report.Type);
        Assert.Null(report.CommitId);
        Assert.Null(report.BuildNumber);
    }

    [Fact]
    public static async Task WebAppDeploymentAgent_ContinuesWithRemainingOptions_WhenOneRequestFails()
    {
        PulseAgentConfiguration failing = WebAppOption("failing-app");
        PulseAgentConfiguration healthy = WebAppOption("healthy-app");
        FakeHttpMessageHandler handler = new((request, _) => Task.FromResult(request.Url.Contains("/sites/failing-app", StringComparison.Ordinal)
            ? FakeHttpMessageHandler.CreateResponse(HttpStatusCode.InternalServerError, "{}")
            : WebAppResponse(request, WebAppDeployment(DateTimeOffset.UtcNow.AddMinutes(-10), 4))));

        IReadOnlyList<AgentReport> reports = await RunWebAppAgentAsync(handler, [failing, healthy], CancellationToken.None);

        DeploymentAgentReport report = Assert.IsType<DeploymentAgentReport>(Assert.Single(reports));
        Assert.Same(healthy, report.Options);
    }

    [Fact]
    public static async Task WebAppDeploymentAgent_PropagatesOperationCanceledException()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        FakeHttpMessageHandler handler = WebAppHandler();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunWebAppAgentAsync(handler, [WebAppOption("healthy-app")], cts.Token));
    }

    [Fact]
    public static async Task PulseCheckExecutor_ExecuteAsync_RethrowsCancellation_WhenCallerTokenIsCancelled()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        using HttpClient client = new(new FakeHttpMessageHandler((_, _) => Task.FromException<HttpResponseMessage>(new OperationCanceledException())));
        using AuthService authService = new(null!, null!, null!, null!);
        PulseCheckExecutor executor = CreateExecutor(client, authService);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => executor.ExecuteAsync("ApplicationInsights", [AppInsightsOption()], cts.Token));
    }

    [Fact]
    public static async Task PulseCheckExecutor_ExecuteAsync_HandlesAgentTimeout_WhenCallerTokenIsNotCancelled()
    {
        FakeHttpMessageHandler handler = new((_, _) => Task.FromException<HttpResponseMessage>(new OperationCanceledException()));
        using HttpClient client = new(handler);
        using AuthService authService = new(null!, null!, null!, null!);
        PulseCheckExecutor executor = CreateExecutor(client, authService);

        await executor.ExecuteAsync("ApplicationInsights", [AppInsightsOption()], CancellationToken.None);

        Assert.Single(handler.Requests);
    }

    private static void AssertFailReport(PulseAgentConfiguration option, AgentReport report)
    {
        PulseAgentReport pulse = Assert.IsType<PulseAgentReport>(report);
        Assert.Same(option, pulse.Options);
        Assert.Null(pulse.CpuPercentage);
        Assert.Null(pulse.Memory);
        Assert.Null(pulse.InputOutput);
    }

    private static PulseAgentConfiguration LogAgentConfig(string applicationName, string sqid) => new()
    {
        Sqid = sqid,
        ApplicationName = applicationName,
        Location = "workspace-id",
    };

    private static StubLogsQueryClient StubWith(params (string app, double cpu, double memory, double io)[] rows)
        => new((_, _, _, _, _) => Task.FromResult(Response.FromValue(CreateLogsResult(rows), null!)));

    private static LogsQueryResult CreateLogsResult(params (string app, double cpu, double memory, double io)[] rows)
    {
        IReadOnlyList<LogsTableColumn> columns =
        [
            LogsQueryModelFactory.LogsTableColumn("AppRoleName", LogsColumnType.String),
            LogsQueryModelFactory.LogsTableColumn("CPU", LogsColumnType.Real),
            LogsQueryModelFactory.LogsTableColumn("Memory", LogsColumnType.Real),
            LogsQueryModelFactory.LogsTableColumn("IO", LogsColumnType.Real),
        ];

        IEnumerable<LogsTableRow> tableRows = rows.Select(r => LogsQueryModelFactory.LogsTableRow(columns, new object[] { JsonSerializer.SerializeToElement(r.app), ToJsonNumber(r.cpu), ToJsonNumber(r.memory), ToJsonNumber(r.io) }));
        LogsTable table = LogsQueryModelFactory.LogsTable("PrimaryResult", columns, tableRows);

        return LogsQueryModelFactory.LogsQueryResult([table], BinaryData.FromString("{}"), BinaryData.FromString("{}"), BinaryData.FromString("{}"));
    }

    private static JsonElement ToJsonNumber(double value)
        => double.IsFinite(value) ? JsonSerializer.SerializeToElement(value) : JsonSerializer.SerializeToElement(value.ToString(CultureInfo.InvariantCulture));

    private static PulseAgentConfiguration DevOpsOption(int buildDefinitionId) => new()
    {
        Location = "project",
        ApplicationName = "team",
        SubscriptionId = "environment",
        BuildDefinitionId = buildDefinitionId,
    };

    private static PulseAgentConfiguration ReleaseOption(string? stageName) => new()
    {
        Location = "project",
        ApplicationName = "team",
        SubscriptionId = "7",
        StageName = stageName,
    };

    private static FakeHttpMessageHandler DevOpsHandler(string deploymentRecordsJson, string buildJson)
        => new((request, _) => Task.FromResult(FakeHttpMessageHandler.CreateResponse(
            HttpStatusCode.OK,
            request.Url.Contains("/_apis/build/builds/", StringComparison.Ordinal) ? buildJson : deploymentRecordsJson)));

    private static FakeHttpMessageHandler ReleaseHandler(string deploymentsJson, string detailsJson)
        => new((request, _) => Task.FromResult(FakeHttpMessageHandler.CreateResponse(
            HttpStatusCode.OK,
            request.Url.Contains("/detail/", StringComparison.Ordinal) ? detailsJson : deploymentsJson)));

    private static object Deployment(string result, DateTimeOffset start, int owner, int definition) => new
    {
        result,
        startTime = start,
        finishTime = (DateTimeOffset?)null,
        owner = new { id = owner },
        definition = new { id = definition },
    };

    private static string BuildJson() => Json(new
    {
        sourceVersion = "abc123",
        requestedFor = new { displayName = "Jane Doe", uniqueName = "jane@example.com" },
        buildNumber = "20260101.1",
    });

    private static object ReleaseItem(int id, string status, string stageName, string url) => new
    {
        id,
        deploymentStatus = status,
        releaseEnvironment = new { name = stageName, url },
    };

    private static string ReleaseDetails(DateTimeOffset start) => Json(new
    {
        status = "succeeded",
        releaseCreatedBy = new { displayName = "Jane Doe" },
        deploySteps = new[]
        {
            new
            {
                releaseDeployPhases = new[]
                {
                    new
                    {
                        deploymentJobs = new[]
                        {
                            new { job = new { startTime = start, finishTime = start.AddMinutes(5) } },
                        },
                    },
                },
            },
        },
    });

    private static string Json(object value) => JsonSerializer.Serialize(value);

    private static PulseAgentConfiguration AppInsightsOption() => new() { Location = "https://ai.test/query" };

    private static PulseCheckExecutor CreateExecutor(HttpClient client, AuthService authService)
    {
        AgentCheckFactory agentFactory = new(client, null!, null!, Logger);
        return new PulseCheckExecutor(null!, authService, null!, agentFactory, NullLogger<PulseCheckExecutor>.Instance, TimeProvider.System);
    }

    private static PulseAgentConfiguration WebAppOption(string applicationName) => new()
    {
        SubscriptionId = SubscriptionId,
        Location = "resource-group",
        ApplicationName = applicationName,
    };

    private static async Task<IReadOnlyList<AgentReport>> RunWebAppAgentAsync(FakeHttpMessageHandler handler, IReadOnlyList<PulseAgentConfiguration> options, CancellationToken token)
    {
        using HttpClient http = new(handler);
        ArmClient armClient = new(new FakeTokenCredential(), SubscriptionId, new ArmClientOptions
        {
            Transport = new FakeArmTransport(http),
            Retry = { MaxRetries = 0 },
        });
        WebAppDeploymentAgent agent = new(armClient, options, Logger);

        return await agent.CheckAsync(token);
    }

    private static FakeHttpMessageHandler WebAppHandler(params object[] deployments)
        => new((request, _) => Task.FromResult(WebAppResponse(request, deployments)));

    private static HttpResponseMessage WebAppResponse(CapturedRequest request, params object[] deployments)
    {
        if (request.Url.Contains("/deployments", StringComparison.Ordinal))
        {
            return FakeHttpMessageHandler.CreateResponse(HttpStatusCode.OK, Json(new { value = deployments }));
        }

        string name = request.Url[..request.Url.IndexOf('?', StringComparison.Ordinal)].Split('/')[^1];
        return FakeHttpMessageHandler.CreateResponse(HttpStatusCode.OK, Json(new
        {
            id = $"/subscriptions/{SubscriptionId}/resourceGroups/resource-group/providers/Microsoft.Web/sites/{name}",
            name,
            type = "Microsoft.Web/sites",
            location = "westeurope",
            properties = new { },
        }));
    }

    private static object WebAppDeployment(DateTimeOffset start, int? status, string? message = null) => new
    {
        id = $"/subscriptions/{SubscriptionId}/resourceGroups/resource-group/providers/Microsoft.Web/sites/healthy-app/deployments/deployment",
        name = "deployment",
        properties = new
        {
            status,
            author = "Jane Doe",
            start_time = start,
            end_time = start.AddMinutes(5),
            message,
        },
    };

    private sealed class FakeTokenCredential : TokenCredential
    {
        private static readonly AccessToken Token = new("token", DateTimeOffset.UtcNow.AddHours(1));

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) => Token;

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) => ValueTask.FromResult(Token);
    }

    private sealed class FakeArmTransport(HttpClient client) : HttpPipelineTransport
    {
        private readonly HttpClientTransport _inner = new(client);

        public override Request CreateRequest() => _inner.CreateRequest();

        public override void Process(HttpMessage message) => _inner.Process(message);

        public override ValueTask ProcessAsync(HttpMessage message) => _inner.ProcessAsync(message);
    }

    private sealed class StubLogsQueryClient(Func<string, string, LogsQueryTimeRange, LogsQueryOptions?, CancellationToken, Task<Response<LogsQueryResult>>> responder) : LogsQueryClient
    {
        public int CallCount { get; private set; }

        public override Task<Response<LogsQueryResult>> QueryWorkspaceAsync(string workspaceId, string query, LogsQueryTimeRange timeRange, LogsQueryOptions? options = null, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return responder(workspaceId, query, timeRange, options, cancellationToken);
        }
    }
}
