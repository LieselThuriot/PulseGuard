using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Azure.Storage.Queues;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PulseGuard.Entities;
using PulseGuard.Infrastructure;
using TableStorage;
using Testcontainers.Azurite;

namespace PulseGuard.Tests;

[CollectionDefinition(Name)]
public sealed class AzuriteCollection : ICollectionFixture<AzuriteFixture>
{
    public const string Name = "Azurite";
}

public sealed class AzuriteFixture : IAsyncLifetime
{
    private readonly AzuriteContainer _azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:latest")
        .WithCommand("--skipApiVersionCheck")
        .Build();

    private ServiceProvider? _serviceProvider;

    public string ConnectionString { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        await _azurite.StartAsync();
        ConnectionString = _azurite.GetConnectionString();

        TableServiceClient tableClient = new(ConnectionString);
        BlobServiceClient blobClient = new(ConnectionString);

        ServiceCollection services = new();
        services.AddSingleton(tableClient);
        services.AddSingleton(blobClient);
        services.AddDbContextFactory<PulseDbContext>(options => options.UsePulseStorage(tableClient, blobClient, CreateIfNotExistsMode.Once));

        _serviceProvider = services.BuildServiceProvider();
    }

    public async ValueTask DisposeAsync()
    {
        if (_serviceProvider is not null)
        {
            await _serviceProvider.DisposeAsync();
        }

        await _azurite.DisposeAsync();
    }

    public IDbContextFactory<PulseDbContext> ContextFactory
    {
        get
        {
            ObjectDisposedException.ThrowIf(_serviceProvider is null, this);
            return _serviceProvider.GetRequiredService<IDbContextFactory<PulseDbContext>>();
        }
    }

    public PulseDbContext CreatePulseContext() => ContextFactory.CreateDbContext();

    public QueueServiceClient CreateQueueServiceClient() => new(ConnectionString);

    public WebApplicationFactory<Program> CreateWebApplicationFactory(Action<IWebHostBuilder>? configure = null)
        => new PulseGuardWebApplicationFactory(ConnectionString, configure);

    public static string UniqueId(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    private sealed class PulseGuardWebApplicationFactory(string connectionString, Action<IWebHostBuilder>? configure)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:PulseStore", connectionString);
            builder.UseSetting("pulse:CreateStorageIfNotExists", "true");
            builder.UseSetting("encryption:Password", "test-secret");
            configure?.Invoke(builder);
        }
    }
}
