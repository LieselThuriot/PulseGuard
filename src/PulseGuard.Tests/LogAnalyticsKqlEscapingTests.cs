using PulseGuard.Agents.Implementations;

namespace PulseGuard.Tests;

public sealed class LogAnalyticsKqlEscapingTests
{
    [Fact]
    public static void EscapeKqlStringLiteral_ReturnsEmpty_ForEmptyInput()
        => Assert.Equal(string.Empty, LogAnalyticsWorkspaceAgent.EscapeKqlStringLiteral(string.Empty));

    [Fact]
    public static void EscapeKqlStringLiteral_LeavesPlainTextUnchanged()
        => Assert.Equal("pulse-guard-api.v3", LogAnalyticsWorkspaceAgent.EscapeKqlStringLiteral("pulse-guard-api.v3"));

    [Fact]
    public static void EscapeKqlStringLiteral_EscapesQuotesBackslashesAndWhitespaceControls()
    {
        const string input = "a'b\\c\rd\ne\tf";

        string escaped = LogAnalyticsWorkspaceAgent.EscapeKqlStringLiteral(input);

        Assert.Equal(@"a\'b\\c\rd\ne\tf", escaped);
    }

    [Fact]
    public static void EscapeKqlStringLiteral_EscapesOtherControlCharactersAsUnicode()
    {
        const string input = "\0\u0007\u001f";

        string escaped = LogAnalyticsWorkspaceAgent.EscapeKqlStringLiteral(input);

        Assert.Equal(@"\u0000\u0007\u001f", escaped);
    }

    [Fact]
    public static void EscapeKqlStringLiteral_NeutralizesKqlInjectionPayload()
    {
        const string payload = "app']; AppPerformanceCounters | take 1; //";

        string escaped = LogAnalyticsWorkspaceAgent.EscapeKqlStringLiteral(payload);

        Assert.Equal(@"app\']; AppPerformanceCounters | take 1; //", escaped);
        Assert.DoesNotContain("'", escaped.Replace(@"\'", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }
}