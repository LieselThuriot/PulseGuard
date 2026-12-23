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
    public static async Task TableStorageWarmupCheck_ReturnsUnhealthy_WithException_WhenPulseContextCannotBeResolved()
    {
        await using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
        HealthCheckSetup.TableStorageWarmupCheck check = new(provider.GetRequiredService<IServiceScopeFactory>());

        HealthCheckResult result = await check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal("Table Storage warmup failed.", result.Description);
        Assert.IsType<InvalidOperationException>(result.Exception);
    }

    [Fact]
    public static Task TableStorageWarmupCheck_PropagatesOperationCanceled()
    {
        HealthCheckSetup.TableStorageWarmupCheck check = new(new CancelingScopeFactory());

        return Assert.ThrowsAnyAsync<OperationCanceledException>(() => check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None));
    }

    [Fact]
    public static async Task TableStorageWarmupCheck_ThrowsOperationCanceled_WhenTokenAlreadyCancelled_WithoutCreatingScope()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        RecordingScopeFactory scopeFactory = new();
        HealthCheckSetup.TableStorageWarmupCheck check = new(scopeFactory);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check.CheckHealthAsync(new HealthCheckContext(), cts.Token));

        Assert.Equal(0, scopeFactory.CreateScopeCalls);
    }

    private sealed class ThrowingDataProtectionProvider : IDataProtectionProvider
    {
        public IDataProtector CreateProtector(string purpose) => throw new InvalidOperationException("keys unavailable");
    }

    private sealed class CancelingScopeFactory : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => throw new OperationCanceledException();
    }

    private sealed class RecordingScopeFactory : IServiceScopeFactory
    {
        public int CreateScopeCalls { get; private set; }

        public IServiceScope CreateScope()
        {
            CreateScopeCalls++;
            throw new InvalidOperationException("scope should not be created");
        }
    }
}
