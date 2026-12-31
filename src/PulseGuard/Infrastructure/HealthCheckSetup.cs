using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using PulseGuard.Entities;

namespace PulseGuard.Infrastructure;

internal static class HealthCheckSetup
{
    public const string WarmupPath = "/warmup";

    public static void AddPulseHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks().AddCheck<DataProtectionWarmupCheck>("data-protection").AddCheck<TableStorageWarmupCheck>("table-storage");
    }

    internal sealed class DataProtectionWarmupCheck(IDataProtectionProvider provider) : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                provider.CreateProtector(nameof(DataProtectionWarmupCheck)).Protect([0]);
                return Task.FromResult(HealthCheckResult.Healthy());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Task.FromResult(HealthCheckResult.Unhealthy("Data Protection warmup failed.", ex));
            }
        }
    }

    internal sealed class TableStorageWarmupCheck(IDbContextFactory<PulseDbContext> contextFactory) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await using PulseDbContext dbContext = await contextFactory.CreateDbContextAsync(cancellationToken);
                _ = await dbContext.Configurations.FirstOrDefaultAsync(cancellationToken);
                return HealthCheckResult.Healthy();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return HealthCheckResult.Unhealthy("Table Storage warmup failed.", ex);
            }
        }
    }
}
