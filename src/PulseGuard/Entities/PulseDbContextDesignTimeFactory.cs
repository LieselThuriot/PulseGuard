using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using PulseGuard.Infrastructure;
using TableStorage;

namespace PulseGuard.Entities;

internal sealed class PulseDbContextDesignTimeFactory : IDesignTimeDbContextFactory<PulseDbContext>
{
    public PulseDbContext CreateDbContext(string[] args)
    {
        const string connectionString = "UseDevelopmentStorage=true";
        var optionsBuilder = new DbContextOptionsBuilder<PulseDbContext>();
        optionsBuilder.UsePulseStorage(new TableServiceClient(connectionString), new BlobServiceClient(connectionString), CreateIfNotExistsMode.Disabled);
        return new PulseDbContext(optionsBuilder.Options);
    }
}
