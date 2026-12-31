using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PulseGuard.Entities;
using PulseGuard.Models;
using SecureWebhooks;

namespace PulseGuard.Services.Hosted;

internal sealed class WebhookHostedService(WebhookService webhookClient, IHttpClientFactory factory, IDbContextFactory<PulseDbContext> contextFactory, AuthService authService, IOptions<PulseOptions> options, ILogger<WebhookHostedService> logger, TimeProvider timeProvider) : BackgroundService
{
    private readonly WebhookService _webhookClient = webhookClient;
    private readonly IHttpClientFactory _httpClientFactory = factory;
    private readonly IDbContextFactory<PulseDbContext> _contextFactory = contextFactory;
    private readonly AuthService _authService = authService;
    private readonly TimeSpan _pollingInterval = TimeSpan.FromSeconds(options.Value.QueuePollingSeconds);
    private readonly ILogger<WebhookHostedService> _logger = logger;
    private readonly TimeProvider _timeProvider = timeProvider;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _webhookClient.InitializeAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_pollingInterval, _timeProvider, stoppingToken);
                await HandleWebhooks(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.ErrorCheckingWebhooks(ex);
            }
        }
    }

    private static IEnumerable<Entities.Webhook> FilterWebhooks(IEnumerable<Entities.Webhook> webhooks, string group, string name)
    {
        return webhooks.Where(x => (x.Group == "*" || x.Group == group) && (x.Name == "*" || x.Name == name));
    }

    private async Task Handle(HttpClient client, WebhookEventBase webhookEvent, IEnumerable<Entities.Webhook> webhooks, CancellationToken cancellationToken)
    {
        foreach (var group in FilterWebhooks(webhooks, webhookEvent.Group, webhookEvent.Name).GroupBy(x => x.AuthenticationId ?? ""))
        {
            AuthHeader? auth = await _authService.GetAsync(group.First(), cancellationToken);

            foreach (Entities.Webhook webhook in group)
            {
                await Send(client, webhook.Secret, webhook.Location, auth, webhookEvent, cancellationToken);
            }
        }
    }

    private async Task HandleWebhooks(CancellationToken stoppingToken)
    {
        Lazy<HttpClient> client = new(() => _httpClientFactory.CreateClient("Webhooks"));
        ILookup<WebhookType, Entities.Webhook>? webhooks = null;
        IEnumerable<Entities.Webhook> allHooks = [];

        await foreach (WebhookEventMessage message in _webhookClient.ReceiveMessagesAsync(stoppingToken))
        {
            if (webhooks is null)
            {
                // Only load the webhooks once there is something to send
                // Our search is not optimized on table side anyway, so it's most likely cheaper to just fetch all enabled webhooks and filter in memory
                await using PulseDbContext context = await _contextFactory.CreateDbContextAsync(stoppingToken);
                webhooks = (await context.Webhooks.Where(x => x.Enabled).ToListAsync(stoppingToken)).ToLookup(x => x.Type);
                allHooks = webhooks[WebhookType.All];
            }

            try
            {
                if (message.WebhookEvent is null)
                {
                    _logger.UnknownWebhookEventType(message.Id);
                }
                else
                {
                    WebhookType type = message.WebhookEvent switch
                    {
                        WebhookEvent => WebhookType.StateChange,
                        ThresholdWebhookEvent => WebhookType.ThresholdBreach,
                    };
                    await Handle(client.Value, message.WebhookEvent, webhooks[type].Concat(allHooks), stoppingToken);
                }

                await _webhookClient.DeleteMessageAsync(message);
            }
            catch (Exception ex)
            {
                _logger.ErrorHandlingWebhook(ex, message.Id);
            }
        }
    }

    private async Task Send(HttpClient client, string secret, string location, AuthHeader? authorization, WebhookEventBase webhookEvent, CancellationToken cancellationToken)
    {
        string eventName = webhookEvent switch
        {
            WebhookEvent => "state_change",
            ThresholdWebhookEvent => "threshold_breach",
        };

        try
        {
            StringContent content = WebhookHelpers.CreateContentWithSecureHeader(secret, webhookEvent, PulseSerializerContext.Default.WebhookEventBase);
            using HttpRequestMessage request = new(HttpMethod.Post, location)
            {
                Content = content
            };

            authorization?.ApplyTo(request);
            using HttpResponseMessage response = await client.SendAsync(request, cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                PulseMetrics.RecordWebhook(eventName, "success");
                _logger.SentWebhook(location);
            }
            else
            {
                PulseMetrics.RecordWebhook(eventName, "http_error");
                _logger.ErrorSendingWebhookWithStatus(location, (int)response.StatusCode);
            }
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            // Cancelled by shutdown: not a delivery failure.
            _logger.ErrorSendingWebhook(ex, location);
        }
        catch (Exception ex)
        {
            PulseMetrics.RecordWebhook(eventName, "error");
            _logger.ErrorSendingWebhook(ex, location);
        }
    }
}