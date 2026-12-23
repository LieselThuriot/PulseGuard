using Azure.Storage.Queues;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PulseGuard.Entities;
using PulseGuard.Entities.Serializers;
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

    public async Task InitializeAsync()
    {
        await _azurite.StartAsync();
        ConnectionString = _azurite.GetConnectionString();

        ServiceCollection services = new();
        services.AddPulseContext(
            ConnectionString,
            tables =>
            {
                tables.CreateTableIfNotExists = CreateIfNotExistsMode.Once;
                tables.EnableFluentCompilationAtRuntime();
            },
            blobs =>
            {
                blobs.CreateContainerIfNotExists = CreateIfNotExistsMode.Once;
                blobs.Serializer = new PulseBlobSerializer();
                blobs.EnableCompilationAtRuntime();
            });

        _serviceProvider = services.BuildServiceProvider();
    }

    public async Task DisposeAsync()
    {
        if (_serviceProvider is not null)
        {
            await _serviceProvider.DisposeAsync();
        }

        await _azurite.DisposeAsync();
    }

    public PulseContext CreatePulseContext()
    {
        ObjectDisposedException.ThrowIf(_serviceProvider is null, this);
        return _serviceProvider.GetRequiredService<PulseContext>();
    }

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
