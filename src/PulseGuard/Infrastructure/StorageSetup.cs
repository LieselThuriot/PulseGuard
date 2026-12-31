using Azure.Core;
using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Azure.Storage.Queues;
using Microsoft.EntityFrameworkCore;
using PulseGuard.Entities;
using PulseGuard.Entities.Serializers;
using TableStorage;
using TableStorage.Blobs.EntityFrameworkCore;
using TableStorage.EntityFrameworkCore;

namespace PulseGuard.Infrastructure;

internal static class StorageSetup
{
    private const string StoreName = "PulseStore";

    public static void AddPulseStorage(this IServiceCollection services, IConfiguration configuration, TokenCredential credential, CreateIfNotExistsMode createIfNotExists)
    {
        string? accountName = configuration[StoreName];
        if (!string.IsNullOrWhiteSpace(accountName))
        {
            TableServiceClient tableClient = new(GetServiceUri(accountName, "table"), credential);
            BlobServiceClient blobClient = new(GetServiceUri(accountName, "blob"), credential);

            services.AddSingleton(tableClient);
            services.AddSingleton(blobClient);
            services.AddSingleton(new QueueServiceClient(GetServiceUri(accountName, "queue"), credential));
            AddDbContext(services, tableClient, blobClient, createIfNotExists);
            return;
        }

        string connectionString = configuration.GetConnectionString(StoreName) ?? throw new InvalidOperationException($"Either the '{StoreName}' setting or the '{StoreName}' connection string must be provided.");
        TableServiceClient connectionTableClient = new(connectionString);
        BlobServiceClient connectionBlobClient = new(connectionString);

        services.AddSingleton(connectionTableClient);
        services.AddSingleton(connectionBlobClient);
        services.AddSingleton(new QueueServiceClient(connectionString));
        AddDbContext(services, connectionTableClient, connectionBlobClient, createIfNotExists);
    }

    private static void AddDbContext(IServiceCollection services, TableServiceClient tableClient, BlobServiceClient blobClient, CreateIfNotExistsMode createMode)
    {
        services.AddDbContextFactory<PulseDbContext>(options => options.UsePulseStorage(tableClient, blobClient, createMode));
        services.AddScoped(serviceProvider => serviceProvider.GetRequiredService<IDbContextFactory<PulseDbContext>>().CreateDbContext());
    }

    internal static DbContextOptionsBuilder UsePulseStorage(this DbContextOptionsBuilder options, TableServiceClient tableClient, BlobServiceClient blobClient, CreateIfNotExistsMode createMode)
        => options
            .UseTableStorage(tableClient, tables => tables.CreateTableIfNotExists = createMode)
            .UseBlobStorage(blobClient, blobs =>
            {
                blobs.CreateContainerIfNotExists = createMode;
                blobs.Serializer = new PulseBlobSerializer();
            })
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);

    private static Uri GetServiceUri(string accountName, string service) => new($"https://{accountName}.{service}.core.windows.net");
}
