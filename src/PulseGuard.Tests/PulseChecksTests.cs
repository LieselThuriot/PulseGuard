using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PulseGuard.Checks;
using PulseGuard.Checks.Implementations;
using PulseGuard.Entities;
using PulseGuard.Models;
using System.Net;

namespace PulseGuard.Tests;

public sealed class PulseChecksTests
{
    private static readonly ILogger<PulseCheck> s_logger = NullLogger<PulseCheck>.Instance;

    [Fact]
    public static async Task StatusCodePulseCheck_ReturnsHealthy_ForSuccessStatus()
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "ignored"),
            client => new StatusCodePulseCheck(client, Config(PulseCheckType.StatusCode), null, s_logger));

        Assert.Equal(PulseStates.Healthy, report.State);
        Assert.Null(report.Error);
    }

    [Fact]
    public static async Task StatusCodePulseCheck_ReturnsUnhealthy_WithStatusAndBody_ForServiceUnavailable()
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.ServiceUnavailable, "database down"),
            client => new StatusCodePulseCheck(client, Config(PulseCheckType.StatusCode), null, s_logger));

        Assert.Equal(PulseStates.Unhealthy, report.State);
        Assert.Equal("Pulse check failed with status code ServiceUnavailable", report.Message);
        Assert.Equal("database down", report.Error);
    }

    [Fact]
    public static async Task ContainsPulseCheck_ReturnsHealthy_WhenBodyContainsComparisonValue()
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "<html>status: OK</html>"),
            client => new ContainsPulseCheck(client, Config(PulseCheckType.Contains, "status: OK"), null, s_logger));

        Assert.Equal(PulseStates.Healthy, report.State);
        Assert.Null(report.Error);
    }

    [Theory]
    [InlineData(404)]
    [InlineData(500)]
    public static async Task ContainsPulseCheck_ReturnsHealthy_WhenNonSuccessBodyContainsComparisonValue(int statusCode)
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond((HttpStatusCode)statusCode, "maintenance OK"),
            client => new ContainsPulseCheck(client, Config(PulseCheckType.Contains, "OK"), null, s_logger));

        Assert.Equal(PulseStates.Healthy, report.State);
    }

    [Fact]
    public static async Task ContainsPulseCheck_ReturnsUnhealthy_WhenBodyDoesNotContainComparisonValue()
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "something else"),
            client => new ContainsPulseCheck(client, Config(PulseCheckType.Contains, "OK"), null, s_logger));

        Assert.Equal(PulseStates.Unhealthy, report.State);
        Assert.Equal("Pulse check failed due to mismatched page content", report.Message);
        Assert.Equal("something else", report.Error);
    }

    [Fact]
    public static async Task ContainsPulseCheck_ReturnsUnhealthy_WhenBodyIsEmpty()
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, string.Empty),
            client => new ContainsPulseCheck(client, Config(PulseCheckType.Contains, "OK"), null, s_logger));

        Assert.Equal(PulseStates.Unhealthy, report.State);
        Assert.Equal("Pulse check failed with null response", report.Message);
        Assert.Null(report.Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public static async Task ContainsPulseCheck_ReturnsUnhealthy_WhenComparisonValueIsMissing(string? comparisonValue)
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "OK"),
            client => new ContainsPulseCheck(client, Config(PulseCheckType.Contains, comparisonValue), null, s_logger));

        Assert.Equal(PulseStates.Unhealthy, report.State);
        Assert.Equal("Pulse check failed due to missing comparison value", report.Message);
    }

    [Fact]
    public static async Task JsonPulseCheck_ReturnsHealthy_WhenResponseContainsExpectedSubset()
    {
        const string body = """{"status":"Healthy","uptime":42}""";

        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, body),
            client => new JsonPulseCheck(client, Config(PulseCheckType.Json, """{"status":"Healthy"}"""), null, s_logger));

        Assert.Equal(PulseStates.Healthy, report.State);
        Assert.Null(report.Error);
    }

    [Fact]
    public static async Task JsonPulseCheck_ReturnsHealthy_WhenNonSuccessResponseContainsExpectedSubset()
    {
        const string body = """{"status":"Healthy","uptime":42}""";

        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.InternalServerError, body),
            client => new JsonPulseCheck(client, Config(PulseCheckType.Json, """{"status":"Healthy"}"""), null, s_logger));

        Assert.Equal(PulseStates.Healthy, report.State);
    }

    [Fact]
    public static async Task JsonPulseCheck_ReturnsUnhealthy_WhenJsonDoesNotMatch()
    {
        const string body = """{"status":"Unhealthy"}""";

        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, body),
            client => new JsonPulseCheck(client, Config(PulseCheckType.Json, """{"status":"Healthy"}"""), null, s_logger));

        Assert.Equal(PulseStates.Unhealthy, report.State);
        Assert.Equal("Pulse check failed due to mismatched JSON", report.Message);
        Assert.Equal(body, report.Error);
    }

    [Fact]
    public static async Task JsonPulseCheck_ReturnsUnhealthy_WhenBodyIsEmpty()
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, string.Empty),
            client => new JsonPulseCheck(client, Config(PulseCheckType.Json, """{"status":"Healthy"}"""), null, s_logger));

        Assert.Equal(PulseStates.Unhealthy, report.State);
        Assert.Equal("Pulse check failed with null response", report.Message);
    }

    [Fact]
    public static async Task JsonPulseCheck_ReturnsUnhealthy_WhenBodyIsWhitespace()
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "   \n\t "),
            client => new JsonPulseCheck(client, Config(PulseCheckType.Json, """{"status":"Healthy"}"""), null, s_logger));

        Assert.Equal(PulseStates.Unhealthy, report.State);
        Assert.Equal("Pulse check failed with null response", report.Message);
        Assert.Null(report.Error);
    }

    [Theory]
    [InlineData("Healthy\n")]
    [InlineData(" Healthy ")]
    public static async Task HealthCheckPulseCheck_ReturnsHealthy_ForTrimmedHealthyBody(string body)
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, body),
            client => new HealthCheckPulseCheck(client, Config(PulseCheckType.HealthCheck), null, s_logger));

        Assert.Equal(PulseStates.Healthy, report.State);
        Assert.Null(report.Error);
    }

    [Fact]
    public static async Task HealthCheckPulseCheck_ReturnsDegraded_ForDegradedBody()
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "Degraded"),
            client => new HealthCheckPulseCheck(client, Config(PulseCheckType.HealthCheck), null, s_logger));

        Assert.Equal(PulseStates.Degraded, report.State);
        Assert.Equal("Pulse check failed with status Degraded", report.Message);
        Assert.Equal("Degraded", report.Error);
    }

    [Fact]
    public static async Task HealthCheckPulseCheck_ReturnsUnhealthy_ForUnknownBody()
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "SomethingElse"),
            client => new HealthCheckPulseCheck(client, Config(PulseCheckType.HealthCheck), null, s_logger));

        Assert.Equal(PulseStates.Unhealthy, report.State);
        Assert.Equal("Pulse check failed due to unknown health response", report.Message);
        Assert.Equal("SomethingElse", report.Error);
    }

    [Fact]
    public static async Task HealthCheckPulseCheck_ReturnsUnhealthy_ForWhitespaceBody()
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, "   \n"),
            client => new HealthCheckPulseCheck(client, Config(PulseCheckType.HealthCheck), null, s_logger));

        Assert.Equal(PulseStates.Unhealthy, report.State);
        Assert.Equal("Pulse check failed with null response", report.Message);
    }

    [Fact]
    public static async Task HealthApiPulseCheck_ReturnsHealthy_ForHealthyJson()
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, """{"state":"Healthy"}"""),
            client => new HealthApiPulseCheck(client, Config(PulseCheckType.HealthApi), null, s_logger));

        Assert.Equal(PulseStates.Healthy, report.State);
        Assert.Equal("Pulse check succeeded", report.Message);
        Assert.Null(report.Error);
    }

    [Fact]
    public static async Task HealthApiPulseCheck_ReturnsUnhealthy_WithMessage_ForUnhealthyJson()
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.ServiceUnavailable, """{"state":"Unhealthy","message":"db down"}"""),
            client => new HealthApiPulseCheck(client, Config(PulseCheckType.HealthApi), null, s_logger));

        Assert.Equal(PulseStates.Unhealthy, report.State);
        Assert.Equal("db down", report.Message);
        Assert.NotNull(report.Error);
        Assert.Contains("db down", report.Error);
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("{not json")]
    public static async Task HealthApiPulseCheck_ReturnsUnhealthy_ForWhitespaceOrInvalidJson(string body)
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, body),
            client => new HealthApiPulseCheck(client, Config(PulseCheckType.HealthApi), null, s_logger));

        Assert.Equal(PulseStates.Unhealthy, report.State);
    }

    [Fact]
    public static async Task StatusApiPulseCheck_ReturnsHealthy_ForHealthyJson()
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, """{"status":"Healthy"}"""),
            client => new StatusApiPulseCheck(client, Config(PulseCheckType.StatusApi), null, s_logger));

        Assert.Equal(PulseStates.Healthy, report.State);
        Assert.Null(report.Error);
    }

    [Fact]
    public static async Task StatusApiPulseCheck_ReturnsDegraded_ForDegradedJson()
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, """{"status":"Degraded"}"""),
            client => new StatusApiPulseCheck(client, Config(PulseCheckType.StatusApi), null, s_logger));

        Assert.Equal(PulseStates.Degraded, report.State);
        Assert.Equal("Pulse check failed with status Degraded", report.Message);
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("not json")]
    public static async Task StatusApiPulseCheck_ReturnsUnhealthy_ForWhitespaceOrInvalidJson(string body)
    {
        PulseReport report = await RunAsync(
            FakeHttpMessageHandler.Respond(HttpStatusCode.OK, body),
            client => new StatusApiPulseCheck(client, Config(PulseCheckType.StatusApi), null, s_logger));

        Assert.Equal(PulseStates.Unhealthy, report.State);
    }

    [Theory]
    [InlineData(PulseCheckType.HealthApi, typeof(HealthApiPulseCheck))]
    [InlineData(PulseCheckType.StatusCode, typeof(StatusCodePulseCheck))]
    [InlineData(PulseCheckType.Json, typeof(JsonPulseCheck))]
    [InlineData(PulseCheckType.Contains, typeof(ContainsPulseCheck))]
    [InlineData(PulseCheckType.HealthCheck, typeof(HealthCheckPulseCheck))]
    [InlineData(PulseCheckType.StatusApi, typeof(StatusApiPulseCheck))]
    public static void PulseCheckFactory_CreatesExpectedCheck_ForEachType(PulseCheckType type, Type expected)
    {
        using HttpClient client = new();
        PulseCheckFactory factory = new(client, s_logger);

        PulseCheck check = factory.Create(Config(type), null);

        Assert.IsType(expected, check);
    }

    [Fact]
    public static void PulseCheckFactory_Throws_ForInvalidType()
    {
        using HttpClient client = new();
        PulseCheckFactory factory = new(client, s_logger);

        Assert.Throws<ArgumentOutOfRangeException>(() => factory.Create(Config((PulseCheckType)999), null));
    }

    [Fact]
    public static void PulseConfiguration_GetHeaders_ParsesValidHeaders()
    {
        PulseConfiguration config = Config(PulseCheckType.StatusCode);
        config.Headers = "X-Api:one;X-Trace:two";

        List<(string name, string values)> expected = [("X-Api", "one"), ("X-Trace", "two")];
        Assert.Equal<(string name, string values)>(expected, config.GetHeaders());
    }

    [Fact]
    public static void PulseConfiguration_GetHeaders_KeepsColonsInValues()
    {
        PulseConfiguration config = Config(PulseCheckType.StatusCode);
        config.Headers = "Authorization:Bearer a:b:c";

        List<(string name, string values)> expected = [("Authorization", "Bearer a:b:c")];
        Assert.Equal<(string name, string values)>(expected, config.GetHeaders());
    }

    [Fact]
    public static void PulseConfiguration_GetHeaders_TrimsHeaderNames_AndSkipsMalformedEntries()
    {
        PulseConfiguration config = Config(PulseCheckType.StatusCode);
        config.Headers = " X-Padded :value;NoColon;:missingName;   :blank;X-Ok:1";

        List<(string name, string values)> expected = [("X-Padded", "value"), ("X-Ok", "1")];
        Assert.Equal<(string name, string values)>(expected, config.GetHeaders());
    }

    [Fact]
    public static void PulseConfiguration_GetHeaders_ReturnsEmpty_WhenHeadersMissing()
    {
        PulseConfiguration config = Config(PulseCheckType.StatusCode);
        config.Headers = null;

        Assert.Empty(config.GetHeaders());
    }

    [Fact]
    public static void PulseAgentConfiguration_ParseHeaders_ParsesValidHeaders()
    {
        List<(string name, string values)> expected = [("X-Api", "one"), ("Authorization", "Bearer a:b")];
        Assert.Equal<(string name, string values)>(expected, PulseAgentConfiguration.ParseHeaders("X-Api:one;Authorization:Bearer a:b"));
    }

    [Fact]
    public static void PulseAgentConfiguration_ParseHeaders_TrimsNames_AndSkipsMalformedEntries()
    {
        List<(string name, string values)> expected = [("X-Ok", "1")];
        Assert.Equal<(string name, string values)>(expected, PulseAgentConfiguration.ParseHeaders(" NoColon ;:missing;  : blank;X-Ok:1"));
    }

    [Fact]
    public static void PulseAgentConfiguration_ParseHeaders_ReturnsEmpty_ForNullOrEmpty()
    {
        Assert.Empty(PulseAgentConfiguration.ParseHeaders(null));
        Assert.Empty(PulseAgentConfiguration.ParseHeaders(string.Empty));
    }

    private static PulseConfiguration Config(PulseCheckType type, string? comparisonValue = null) => new()
    {
        Group = "group",
        Name = "pulse",
        Location = "https://pulse.test/health",
        Type = type,
        Timeout = 1000,
        ComparisonValue = comparisonValue,
    };

    private static async Task<PulseReport> RunAsync(FakeHttpMessageHandler handler, Func<HttpClient, PulseCheck> create)
    {
        using HttpClient client = new(handler);
        return await create(client).CheckAsync(CancellationToken.None);
    }
}
