using Azure;
using PulseGuard.Routes.Admin;

namespace PulseGuard.Tests;

public sealed class AdminRouteHelpersTests
{
    [Theory]
    [InlineData(10, null, true)]
    [InlineData(10, 5, true)]
    [InlineData(10, 10, false)]
    [InlineData(10, 15, false)]
    public static void ValidatePulseTimeouts_ValidatesDegrationTimeoutAgainstTimeout(int timeout, int? degrationTimeout, bool expectedValid)
    {
        string? error = AdminRouteHelpers.ValidatePulseTimeouts(timeout, degrationTimeout);

        if (expectedValid)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.NotNull(error);
        }
    }

    [Theory]
    [InlineData(409, true)]
    [InlineData(412, true)]
    [InlineData(404, false)]
    [InlineData(500, false)]
    public static void IsStorageConflict_MatchesConflictAndPreconditionFailedOnly(int statusCode, bool expected)
    {
        RequestFailedException exception = new(statusCode, "Storage error");

        Assert.Equal(expected, AdminRouteHelpers.IsStorageConflict(exception));
    }

    [Theory]
    [InlineData(404, true)]
    [InlineData(409, false)]
    [InlineData(412, false)]
    [InlineData(500, false)]
    public static void IsStorageNotFound_MatchesNotFoundOnly(int statusCode, bool expected)
    {
        RequestFailedException exception = new(statusCode, "Storage error");

        Assert.Equal(expected, AdminRouteHelpers.IsStorageNotFound(exception));
    }
}