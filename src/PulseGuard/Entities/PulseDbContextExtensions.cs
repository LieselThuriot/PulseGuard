using Microsoft.EntityFrameworkCore;

namespace PulseGuard.Entities;

internal static class PulseDbContextExtensions
{
    public static async Task UpsertAsync<T>(this PulseDbContext context, T entity, CancellationToken token) where T : class
    {
        context.Set<T>().Update(entity);

        try
        {
            await context.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ChangeTracker.Clear();
            context.Set<T>().Add(entity);
            await context.SaveChangesAsync(token);
        }
        finally
        {
            context.ChangeTracker.Clear();
        }
    }

    public static async Task DeleteIfExistsAsync<T>(this PulseDbContext context, T entity, CancellationToken token) where T : class
    {
        context.Set<T>().Remove(entity);

        try
        {
            await context.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
        }
        finally
        {
            context.ChangeTracker.Clear();
        }
    }
}