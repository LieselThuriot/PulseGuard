using Azure.Core;
using Azure.Monitor.Query.Logs;
using Azure.ResourceManager;
using PulseGuard.Services;
using Hosted = PulseGuard.Services.Hosted;

namespace PulseGuard.Infrastructure;

internal static class ServicesSetup
{
    public static void ConfigurePulseServices(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddMemoryCache(options => options.TrackStatistics = true);

        services.AddSingleton<IdService>();

        services.AddSingleton<ApiKeyService>();
        services.AddSingleton<PulseStore>();
        services.AddSingleton<IntervalClaimService>();
        // Scoped because PulseCheckExecutor depends on transient typed HttpClient factories (PulseCheckFactory, AgentCheckFactory).
        services.AddScoped<PulseCheckExecutor>();

        services.AddSingleton<WebhookService>();
        services.AddSingleton<CheckJobQueue>();

        services.AddSingleton(sp => new ArmClient(sp.GetRequiredService<TokenCredential>()));
        services.AddSingleton(sp => new LogsQueryClient(sp.GetRequiredService<TokenCredential>()));
        services.AddSingleton<AdminDiscoveryService>();

        services.AddSingleton<PulseEventService>();
        services.AddSingleton<IPulseEventService>(sp => sp.GetRequiredService<PulseEventService>());
        services.AddSingleton<IPulseRegistrationService>(sp => sp.GetRequiredService<PulseEventService>());

        services.AddSingleton<EncryptionService>();
        services.AddSingleton<OAuth2CredentialsService>();
        services.AddSingleton<AuthService>();

        services.AddHostedService<Hosted.PulseHostedService>();
        services.AddHostedService<Hosted.CheckWorkerHostedService>();
        services.AddHostedService<Hosted.WebhookHostedService>();
        services.AddHostedService<Hosted.PulseEventRefreshHostedService>();
    }
}
