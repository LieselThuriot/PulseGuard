using PulseGuard.Entities;

namespace PulseGuard.Tests;

internal static class PulseDbContextTestExtensions
{
    public static async Task AddEntityAsync<T>(this PulseDbContext context, T entity, CancellationToken token) where T : class
    {
        context.Set<T>().Add(entity);
        await context.SaveChangesAsync(token);
        context.ChangeTracker.Clear();
    }

    public static async Task DeleteEntityAsync<T>(this PulseDbContext context, T entity, CancellationToken token) where T : class
    {
        context.Set<T>().Remove(entity);
        await context.SaveChangesAsync(token);
        context.ChangeTracker.Clear();
    }
}
