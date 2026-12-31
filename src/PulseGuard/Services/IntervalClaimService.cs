using Azure;
using Microsoft.EntityFrameworkCore;
using PulseGuard.Entities;

namespace PulseGuard.Services;

/// <summary>
/// Lets exactly one instance claim an interval, using a state row that holds the last claimed interval and optimistic concurrency.
/// </summary>
public sealed class IntervalClaimService(IDbContextFactory<PulseDbContext> contextFactory, ILogger<IntervalClaimService> logger)
{
    private readonly IDbContextFactory<PulseDbContext> _contextFactory = contextFactory;
    private readonly ILogger<IntervalClaimService> _logger = logger;

    public async Task<bool> TryClaimAsync(string name, DateTimeOffset interval, CancellationToken token)
    {
        await using PulseDbContext context = await _contextFactory.CreateDbContextAsync(token);

        try
        {
            IntervalClaim? claim = await context.IntervalClaims.FindAsync([IntervalClaim.Partition, name], token);
            if (claim is null)
            {
                context.IntervalClaims.Add(new IntervalClaim { Name = name, Interval = interval });
                await context.SaveChangesAsync(token);
                return true;
            }

            if (claim.Interval >= interval)
            {
                if (claim.Interval > interval)
                {
                    _logger.IntervalClaimAhead(name, claim.Interval, interval);
                }

                return false;
            }

            if (string.IsNullOrEmpty(claim.ETag))
            {
                throw new InvalidOperationException("Interval claim was read without an ETag.");
            }

            claim.Interval = interval;
            context.IntervalClaims.Update(claim);
            await context.SaveChangesAsync(token);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        catch (DbUpdateException ex) when (ex.InnerException is RequestFailedException { Status: 409 or 412 })
        {
            return false;
        }
    }
}
