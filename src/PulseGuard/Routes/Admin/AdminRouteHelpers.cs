using Azure;
using Microsoft.EntityFrameworkCore;
using PulseGuard.Entities;
using PulseGuard.Models.Admin;

namespace PulseGuard.Routes.Admin;

internal static class AdminRouteHelpers
{
    internal static bool IsStorageConflict(Exception ex) => GetRequestFailedException(ex)?.Status is 409 or 412;
    internal static bool IsStorageNotFound(Exception ex) => GetRequestFailedException(ex)?.Status is 404
        || ex is DbUpdateConcurrencyException;
    private static RequestFailedException? GetRequestFailedException(Exception ex)
        => ex as RequestFailedException ?? (ex as DbUpdateException)?.InnerException as RequestFailedException;

    internal static string? ValidatePulseTimeouts(int timeout, int? degrationTimeout)
        => degrationTimeout >= timeout ? "DegrationTimeout must be less than Timeout." : null;

    internal static CredentialOverview? ToCredentialOverview(this IHaveCredentials entity)
        => entity.GetCredential() is (var type, var id) ? new CredentialOverview(type, id) : null;
}
