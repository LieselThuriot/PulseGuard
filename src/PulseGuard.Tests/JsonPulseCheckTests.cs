using PulseGuard.Checks.Implementations;

namespace PulseGuard.Tests;

public sealed class JsonPulseCheckTests
{
    [Fact]
    public static void IsJsonSubset_MatchesTopLevelProperties()
    {
        const string subset = """{"status":"Healthy","code":200}""";
        const string full = """{"status":"Healthy","code":200,"extra":"ignored","timestamp":"2026-01-01T00:00:00Z"}""";

        Assert.True(JsonPulseCheck.IsJsonSubset(subset, full));
    }

    [Fact]
    public static void IsJsonSubset_MatchesExactNestedObjects()
    {
        const string subset = """{"service":{"name":"api","db":{"healthy":true}}}""";
        const string full = """{"service":{"db":{"healthy":true},"name":"api"},"region":"eu"}""";

        Assert.True(JsonPulseCheck.IsJsonSubset(subset, full));
    }

    [Fact]
    public static void IsJsonSubset_ReturnsFalse_WhenNestedObjectHasExtraProperties()
    {
        Assert.False(JsonPulseCheck.IsJsonSubset("""{"errors":{}}""", """{"errors":{"db":"down"}}"""));

        const string subset = """{"service":{"name":"api","db":{"healthy":true}}}""";
        const string full = """{"service":{"name":"api","version":"1.0","db":{"healthy":true,"latencyMs":12}},"region":"eu"}""";

        Assert.False(JsonPulseCheck.IsJsonSubset(subset, full));
    }

    [Fact]
    public static void IsJsonSubset_MatchesExactArrays()
    {
        const string subset = """{"items":[{"id":1},{"id":2}]}""";
        const string full = """{"items":[{"id":1},{"id":2}],"total":2}""";

        Assert.True(JsonPulseCheck.IsJsonSubset(subset, full));
    }

    [Fact]
    public static void IsJsonSubset_ReturnsFalse_WhenArrayLengthOrElementsDiffer()
    {
        Assert.False(JsonPulseCheck.IsJsonSubset("""{"items":[1,2]}""", """{"items":[1,2,3]}"""));
        Assert.False(JsonPulseCheck.IsJsonSubset("""{"items":[{"id":1}]}""", """{"items":[{"id":1,"name":"a"}]}"""));
    }

    [Fact]
    public static void IsJsonSubset_HandlesDuplicateKeysWithLastKeyWinning()
    {
        Assert.True(JsonPulseCheck.IsJsonSubset(
            """{"status":"Unhealthy","status":"Healthy"}""",
            """{"status":"Healthy","extra":1}"""));

        Assert.False(JsonPulseCheck.IsJsonSubset(
            """{"status":"Healthy"}""",
            """{"status":"Healthy","status":"Unhealthy"}"""));

        Assert.True(JsonPulseCheck.IsJsonSubset(
            """{"status":"Unhealthy"}""",
            """{"status":"Healthy","status":"Unhealthy"}"""));
    }

    [Fact]
    public static void IsJsonSubset_SupportsTrailingCommasAndComments()
    {
        const string subset = """
            // expected response
            {
                /* status must be healthy */
                "status": "Healthy",
            }
            """;
        const string full = """
            {
                "status": "Healthy", // ok
                "extra": [1, 2,],
            }
            """;

        Assert.True(JsonPulseCheck.IsJsonSubset(subset, full));
    }

    [Fact]
    public static void IsJsonSubset_ReturnsFalse_WhenPropertyIsMissing()
    {
        const string subset = """{"status":"Healthy","required":true}""";
        const string full = """{"status":"Healthy"}""";

        Assert.False(JsonPulseCheck.IsJsonSubset(subset, full));
    }

    [Fact]
    public static void IsJsonSubset_HandlesExplicitNullProperties()
    {
        Assert.True(JsonPulseCheck.IsJsonSubset("""{"error":null}""", """{"error":null,"ok":true}"""));
        Assert.False(JsonPulseCheck.IsJsonSubset("""{"error":null}""", """{"error":"boom"}"""));
        Assert.False(JsonPulseCheck.IsJsonSubset("""{"error":null}""", """{"ok":true}"""));
        Assert.False(JsonPulseCheck.IsJsonSubset("""{"error":"boom"}""", """{"error":null}"""));
    }

    [Theory]
    [InlineData("", """{"a":1}""")]
    [InlineData("   ", """{"a":1}""")]
    [InlineData("""{"a":1}""", "")]
    [InlineData("""{"a":1}""", "   ")]
    [InlineData("{invalid", """{"a":1}""")]
    [InlineData("""{"a":1}""", "{invalid")]
    [InlineData("[1,2]", "[1,2]")]
    public static void IsJsonSubset_ReturnsFalse_ForInvalidOrNonObjectJson(string subset, string full)
        => Assert.False(JsonPulseCheck.IsJsonSubset(subset, full));

    [Theory]
    [InlineData("""{"value":"1"}""", """{"value":1}""")]
    [InlineData("""{"value":true}""", """{"value":"true"}""")]
    [InlineData("""{"value":{}}""", """{"value":[]}""")]
    [InlineData("""{"value":[]}""", """{"value":{}}""")]
    public static void IsJsonSubset_ReturnsFalse_WhenValueTypesMismatch(string subset, string full)
        => Assert.False(JsonPulseCheck.IsJsonSubset(subset, full));
}
