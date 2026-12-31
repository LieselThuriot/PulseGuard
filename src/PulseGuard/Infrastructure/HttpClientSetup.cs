using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;
using PulseGuard.Agents;
using PulseGuard.Checks;
using PulseGuard.Models;
using System.Net.Http.Headers;
using System.Net.Mime;
using System.Net.Sockets;

namespace PulseGuard.Infrastructure;

internal static class HttpClientSetup
{
    private const int MaxConnectionsPerServer = 25;
    private static readonly TimeSpan s_pooledConnectionLifetime = TimeSpan.FromMinutes(2);

    public static void ConfigurePulseHttpClients(this IServiceCollection services)
    {
        services.AddHttpClient();

        services.AddHttpClient("Badges", (sp, x) =>
                {
                    x.BaseAddress = new Uri("https://img.shields.io/badge/");
                    x.DefaultRequestHeaders.Accept.Clear();
                    x.DefaultRequestHeaders.Accept.Add(new(MediaTypeNames.Image.Svg));
                    x.DefaultRequestHeaders.CacheControl = new()
                    {
                        Public = true,
                        MaxAge = TimeSpan.FromSeconds(sp.GetRequiredService<IOptions<PulseOptions>>().Value.Interval * 30)
                    };
                })
                .ConfigurePrimaryHttpMessageHandler(CreateSocketsHttpHandler)
                .AddResilienceHandler("badges-retry", builder =>
                {
                    builder.AddRetry(new HttpRetryStrategyOptions
                    {
                        MaxRetryAttempts = 3,
                        BackoffType = DelayBackoffType.Linear,
                        Delay = TimeSpan.FromMilliseconds(333)
                    });
                });

        services.AddHttpClient("Webhooks", x =>
                {
                    x.DefaultRequestHeaders.SetDefaultHeaders();
                    x.Timeout = TimeSpan.FromSeconds(5);
                })
                .ConfigurePrimaryHttpMessageHandler(CreateSocketsHttpHandler)
                .AddResilienceHandler("webhooks-retry", builder =>
                {
                    builder.AddRetry(new HttpRetryStrategyOptions
                    {
                        MaxRetryAttempts = 3,
                        BackoffType = DelayBackoffType.Linear,
                        Delay = TimeSpan.FromSeconds(1)
                    });
                });

        services.AddHttpClient("TokenRequest", x =>
                {
                    x.DefaultRequestHeaders.SetDefaultHeaders();
                    x.Timeout = TimeSpan.FromSeconds(15);
                })
                .ConfigurePrimaryHttpMessageHandler(CreateSocketsHttpHandler)
                .AddResilienceHandler("token-request-retry", builder =>
                {
                    builder.AddRetry(new HttpRetryStrategyOptions
                    {
                        MaxRetryAttempts = 3,
                        BackoffType = DelayBackoffType.Exponential,
                        Delay = TimeSpan.FromMilliseconds(500),
                        UseJitter = true
                    });
                });

        // Uses HttpClientHandler instead of SocketsHttpHandler because SocketsHttpHandler.SslOptions.RemoteCertificateValidationCallback
        // does not receive HttpRequestMessage, which is required for per-request "IgnoreSslErrors" handling.
        services.AddHttpClient<PulseCheckFactory>(x => x.DefaultRequestHeaders.SetDefaultHeaders())
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
                {
                    MaxConnectionsPerServer = MaxConnectionsPerServer,
                    ClientCertificateOptions = ClientCertificateOption.Manual,
                    ServerCertificateCustomValidationCallback = (httpRequestMessage, _, _, policyErrors) =>
                    {
                        if (policyErrors is System.Net.Security.SslPolicyErrors.None)
                        {
                            return true;
                        }

                        IReadOnlyDictionary<string, object?> options = httpRequestMessage.Options;
                        return options.ContainsKey("IgnoreSslErrors");
                    }
                })
                .AddResilienceHandler("pulse-check-retry", ConfigureSocketRetry);

        services.AddHttpClient<AgentCheckFactory>(x => x.DefaultRequestHeaders.SetDefaultHeaders())
                .ConfigurePrimaryHttpMessageHandler(CreateSocketsHttpHandler)
                .AddResilienceHandler("agent-check-retry", ConfigureSocketRetry);

        services.AddHttpClient(Services.AdminDiscoveryService.HttpClientName, x =>
                {
                    x.DefaultRequestHeaders.SetDefaultHeaders();
                    x.Timeout = TimeSpan.FromSeconds(15);
                })
                .ConfigurePrimaryHttpMessageHandler(CreateSocketsHttpHandler)
                .AddResilienceHandler("azure-discovery-retry", ConfigureSocketRetry);

        // Redirects are not followed so credentials never reach another host, and cookies are disabled
        // so a session established by one credential cannot authenticate a request made with another.
        services.AddHttpClient(Services.AdminDiscoveryService.DevOpsHttpClientName, x =>
                {
                    x.DefaultRequestHeaders.SetDefaultHeaders();
                    x.Timeout = TimeSpan.FromSeconds(15);
                })
                .ConfigurePrimaryHttpMessageHandler(static () =>
                {
                    SocketsHttpHandler handler = CreateSocketsHttpHandler();
                    handler.AllowAutoRedirect = false;
                    handler.UseCookies = false;
                    return handler;
                })
                .AddResilienceHandler("devops-discovery-retry", ConfigureSocketRetry);
    }

    private static SocketsHttpHandler CreateSocketsHttpHandler() => new()
    {
        MaxConnectionsPerServer = MaxConnectionsPerServer,
        PooledConnectionLifetime = s_pooledConnectionLifetime
    };

    private static void ConfigureSocketRetry(ResiliencePipelineBuilder<HttpResponseMessage> builder)
    {
        builder.AddRetry(new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = 3,
            BackoffType = DelayBackoffType.Linear,
            Delay = TimeSpan.FromMilliseconds(333),
            ShouldHandle = static args => ValueTask.FromResult(IsSocketException(args.Outcome.Exception))
        });
    }

    private static bool IsSocketException(Exception? exception)
    {
        while (exception is not null)
        {
            if (exception is SocketException)
            {
                return true;
            }

            exception = exception.InnerException;
        }

        return false;
    }

    private static void SetDefaultHeaders(this HttpRequestHeaders headers)
    {
        headers.CacheControl = new() { NoCache = true };
        headers.UserAgent.Add(new("PulseGuard", AppInfo.Version));
    }
}