using Microsoft.EntityFrameworkCore;
using PulseGuard.Entities;

namespace PulseGuard.Services.Hosted;

public sealed class PulseEventRefreshHostedService(IDbContextFactory<PulseDbContext> contextFactory, IPulseEventService pulseEventService, ILogger<PulseEventRefreshHostedService> logger, TimeProvider timeProvider) : BackgroundService
{
    private static readonly TimeSpan s_pollInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan s_margin = TimeSpan.FromMinutes(1);

    private readonly IDbContextFactory<PulseDbContext> _contextFactory = contextFactory;
    private readonly IPulseEventService _pulseEventService = pulseEventService;
    private readonly ILogger<PulseEventRefreshHostedService> _logger = logger;
    private readonly TimeProvider _timeProvider = timeProvider;
    private readonly Dictionary<string, DateTimeOffset> _sent = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        DateTimeOffset since = _timeProvider.GetUtcNow();

        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(s_pollInterval, _timeProvider, stoppingToken);

            if (!_pulseEventService.HasListeners)
            {
                since = _timeProvider.GetUtcNow();
                _sent.Clear();
                continue;
            }

            try
            {
                DateTimeOffset now = _timeProvider.GetUtcNow();
                DateTimeOffset cutoff = since - s_margin;
                await using PulseDbContext context = await _contextFactory.CreateDbContextAsync(stoppingToken);
                List<string> configuredSqids = [.. (await context.Configurations.Where(x => x.Enabled)
                    .Select(x => x.Sqid).ToListAsync(stoppingToken)).Distinct()];
                List<Pulse> pulses = [];
                await Parallel.ForEachAsync(configuredSqids, new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = stoppingToken }, async (sqid, ct) =>
                {
                    await using PulseDbContext partitionContext = await _contextFactory.CreateDbContextAsync(ct);
                    Pulse? pulse = await partitionContext.Pulses.Where(x => x.Sqid == sqid).FirstOrDefaultAsync(ct);
                    if (pulse is not null && pulse.LastUpdatedTimestamp >= cutoff)
                    {
                        lock (pulses)
                        {
                            pulses.Add(pulse);
                        }
                    }
                });
                since = now;

                List<Pulse> updated = [.. pulses.Where(x => !_sent.TryGetValue(x.Sqid, out DateTimeOffset last) || x.LastUpdatedTimestamp > last)];
                if (updated.Count is 0)
                {
                    continue;
                }

                var identifiers = await context.UniqueIdentifiers
                                                .Select(x => new { x.Id, x.Group, x.Name })
                                                .ToDictionaryAsync(x => x.Id, x => (x.Group, x.Name), stoppingToken);

                foreach (Pulse pulse in updated)
                {
                    _sent[pulse.Sqid] = pulse.LastUpdatedTimestamp;
                    if (identifiers.TryGetValue(pulse.Sqid, out var identifier))
                    {
                        _pulseEventService.Notify(pulse.Sqid, identifier.Group, identifier.Name, pulse.State, pulse.LastUpdatedTimestamp, pulse.LastElapsedMilliseconds.GetValueOrDefault());
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.ErrorRefreshingLiveUpdates(ex);
            }
        }
    }
}
