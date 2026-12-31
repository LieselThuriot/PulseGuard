using Microsoft.EntityFrameworkCore;
using PulseGuard.Entities;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using PulseGuard.Infrastructure;

namespace PulseGuard.Tests;

public sealed class HealthCheckSetupTests
{
    [Fact]
    public static async Task DataProtectionWarmupCheck_ReturnsHealthy_WhenProviderSucceeds()
    {
        HealthCheckSetup.DataProtectionWarmupCheck check = new(new EphemeralDataProtectionProvider());

        HealthCheckResult result = await check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);

        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Null(result.Exception);
    }

    [Fact]
    public static async Task DataProtectionWarmupCheck_ReturnsUnhealthy_WithException_WhenProviderThrows()
    {
        HealthCheckSetup.DataProtectionWarmupCheck check = new(new ThrowingDataProtectionProvider());

        HealthCheckResult result = await check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal("Data Protection warmup failed.", result.Description);
        Assert.IsType<InvalidOperationException>(result.Exception);
    }

    [Fact]
    public static async Task DataProtectionWarmupCheck_ThrowsOperationCanceled_WhenTokenAlreadyCancelled()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        HealthCheckSetup.DataProtectionWarmupCheck check = new(new EphemeralDataProtectionProvider());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check.CheckHealthAsync(new HealthCheckContext(), cts.Token));
    }

    [Fact]
    public static async Task TableStorageWarmupCheck_ReturnsUnhealthy_WithException_WhenDbContextCannotBeCreated()
    {
        HealthCheckSetup.TableStorageWarmupCheck check = new(new ThrowingContextFactory());

        HealthCheckResult result = await check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal("Table Storage warmup failed.", result.Description);
        Assert.IsType<InvalidOperationException>(result.Exception);
    }

    [Fact]
    public static Task TableStorageWarmupCheck_PropagatesOperationCanceled()
    {
        HealthCheckSetup.TableStorageWarmupCheck check = new(new CancelingContextFactory());

        return Assert.ThrowsAnyAsync<OperationCanceledException>(() => check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None));
    }

    [Fact]
    public static async Task TableStorageWarmupCheck_ThrowsOperationCanceled_WhenTokenAlreadyCancelled_WithoutCreatingScope()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        RecordingContextFactory contextFactory = new();
        HealthCheckSetup.TableStorageWarmupCheck check = new(contextFactory);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check.CheckHealthAsync(new HealthCheckContext(), cts.Token));

        Assert.Equal(0, contextFactory.CreateContextCalls);
    }

    private sealed class ThrowingDataProtectionProvider : IDataProtectionProvider
    {
        public IDataProtector CreateProtector(string purpose) => throw new InvalidOperationException("keys unavailable");
    }

    private sealed class ThrowingContextFactory : IDbContextFactory<PulseDbContext>
    {
        public PulseDbContext CreateDbContext() => throw new InvalidOperationException("context unavailable");

        public Task<PulseDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("context unavailable");
    }

    private sealed class CancelingContextFactory : IDbContextFactory<PulseDbContext>
    {
        public PulseDbContext CreateDbContext() => throw new OperationCanceledException();

        public Task<PulseDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
            => throw new OperationCanceledException();
    }

    private sealed class RecordingContextFactory : IDbContextFactory<PulseDbContext>
    {
        public int CreateContextCalls { get; private set; }

        public PulseDbContext CreateDbContext()
        {
            CreateContextCalls++;
            throw new InvalidOperationException("context should not be created");
        }

        public Task<PulseDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            CreateContextCalls++;
            throw new InvalidOperationException("context should not be created");
        }
    }
}
