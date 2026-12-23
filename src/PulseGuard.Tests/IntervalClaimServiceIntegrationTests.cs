using Microsoft.Extensions.Logging.Abstractions;
using PulseGuard.Entities;
using PulseGuard.Services;

namespace PulseGuard.Tests;

[Collection(AzuriteCollection.Name)]
[Trait("Category", "Integration")]
public sealed class IntervalClaimServiceIntegrationTests(AzuriteFixture fixture)
{
    [Fact]
    public async Task TryClaimAsync_FreshSucceeds_SameOrEarlierReturnsFalse_LaterSucceeds()
    {
        PulseContext context = fixture.CreatePulseContext();
        IntervalClaimService service = new(context, NullLogger<IntervalClaimService>.Instance);

        string name = AzuriteFixture.UniqueId("claim");
        DateTimeOffset t1 = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

        bool firstClaim = await service.TryClaimAsync(name, t1, CancellationToken.None);
        bool duplicateClaim = await service.TryClaimAsync(name, t1, CancellationToken.None);
        bool earlierClaim = await service.TryClaimAsync(name, t1.AddMinutes(-1), CancellationToken.None);
        bool laterClaim = await service.TryClaimAsync(name, t1.AddMinutes(1), CancellationToken.None);
        bool duplicateLaterClaim = await service.TryClaimAsync(name, t1.AddMinutes(1), CancellationToken.None);

        Assert.True(firstClaim);
        Assert.False(duplicateClaim);
        Assert.False(earlierClaim);
        Assert.True(laterClaim);
        Assert.False(duplicateLaterClaim);
    }

    [Fact]
    public async Task TryClaimAsync_ConcurrentCallsForSameInterval_AllowExactlyOneWinner()
    {
        PulseContext context = fixture.CreatePulseContext();
        IntervalClaimService service = new(context, NullLogger<IntervalClaimService>.Instance);

        string name = AzuriteFixture.UniqueId("concurrent-claim");
        DateTimeOffset t1 = new(2026, 12, 23, 13, 0, 0, TimeSpan.Zero);
        DateTimeOffset t2 = t1.AddMinutes(1);

        // Concurrent initial creation race (409 Conflict for losers)
        bool[] initialResults = await RunConcurrentClaimsAsync(service, name, t1, concurrency: 8);
        Assert.Equal(1, initialResults.Count(r => r));

        // Concurrent update race with optimistic ETag concurrency (412 Precondition Failed for losers)
        bool[] updateResults = await RunConcurrentClaimsAsync(service, name, t2, concurrency: 8);
        Assert.Equal(1, updateResults.Count(r => r));
    }

    private static Task<bool[]> RunConcurrentClaimsAsync(
        IntervalClaimService service,
        string name,
        DateTimeOffset interval,
        int concurrency)
    {
        TaskCompletionSource startGate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<bool>[] tasks =
        [
            .. Enumerable.Range(0, concurrency).Select(async _ =>
            {
                await startGate.Task;
                return await service.TryClaimAsync(name, interval, CancellationToken.None);
            })
        ];

        startGate.SetResult();
        return Task.WhenAll(tasks);
    }
}
