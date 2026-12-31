using Azure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PulseGuard.Entities;
using PulseGuard.Models;
using TableStorage.Blobs.EntityFrameworkCore;

namespace PulseGuard.Services;

public sealed class PulseStore(IDbContextFactory<PulseDbContext> contextFactory, WebhookService webhookService, IOptions<PulseOptions> options, ILogger<PulseStore> logger, TimeProvider timeProvider)
{
    private readonly IDbContextFactory<PulseDbContext> _contextFactory = contextFactory;
    private readonly WebhookService _webhookService = webhookService;
    private readonly PulseOptions _options = options.Value;
    private readonly ILogger _logger = logger;
    private readonly TimeProvider _timeProvider = timeProvider;

    public Task StoreAsync(PulseReport report, DateTimeOffset creation, long elapsedMilliseconds, CancellationToken token)
    {
        _logger.StoringPulseReport(report.Options.Sqid, report.Options.Name);

        return Task.WhenAll(StoreBlobsAsync(report, creation, elapsedMilliseconds, token), StoreTablesAsync(report, creation, elapsedMilliseconds, token));
    }

    private async Task StoreTablesAsync(PulseReport report, DateTimeOffset creation, long elapsedMilliseconds, CancellationToken token)
    {
        try
        {
            await using PulseDbContext context = await _contextFactory.CreateDbContextAsync(token);
            DateTimeOffset start = creation.AddMinutes(_options.Interval * -3);
            Pulse? pulse = await context.Pulses.Where(x => x.Sqid == report.Options.Sqid).FirstOrDefaultAsync(token);
            Task? webhookTask = null;

            if (pulse is null || pulse.LastUpdatedTimestamp < start)
            {
                _logger.CreatingNewPulse(report.Options.Sqid, report.Options.Name);
                pulse = Pulse.From(report, creation);
            }
            else if (pulse.State == report.State && pulse.Message == report.Message && pulse.Error == report.Error)
            {
                _logger.UpdatingExistingPulse(report.Options.Sqid, report.Options.Name);
                pulse.LastUpdatedTimestamp = creation;
            }
            else
            {
                Pulse oldPulse = pulse;
                _logger.UpdatingExistingPulseDueToStateChange(report.Options.Sqid, report.Options.Name);
                PulseMetrics.RecordStateChange(report.State);
                pulse.LastUpdatedTimestamp = creation;
                context.Pulses.Update(pulse);
                await context.SaveChangesAsync(token);
                context.ChangeTracker.Clear();

                _logger.CreatingNewPulseForName(report.Options.Name);
                pulse = Pulse.From(report, creation);
                webhookTask = _webhookService.PostAsync(oldPulse, pulse, report.Options, token);
            }

            pulse.LastElapsedMilliseconds = elapsedMilliseconds;
            await context.UpsertAsync(pulse, token);
            context.ChangeTracker.Clear();

            await TrackFailuresAsync(context, report, pulse, token);
            await TrackHeatmapAsync(context, pulse, token);

            if (webhookTask is not null)
            {
                await webhookTask;
            }
        }
        catch (Exception e)
        {
            _logger.FailedToStorePulseReport(e, report.Options.Sqid, report.Options.Name);
        }
    }

    private static async Task TrackHeatmapAsync(PulseDbContext context, Pulse pulse, CancellationToken token)
    {
        string day = pulse.LastUpdatedTimestamp.ToString(PulseCheckResult.PartitionKeyFormat);
        Heatmap heatmap = await context.Heatmaps.FindAsync([pulse.Sqid, day], token) ?? new Heatmap { Sqid = pulse.Sqid, Day = day };
        heatmap.Increment(pulse.State);
        await context.UpsertAsync(heatmap, token);
    }

    private async Task TrackFailuresAsync(PulseDbContext context, PulseReport report, Pulse pulse, CancellationToken token)
    {
        FailCounter pulseCounter = await context.FailCounters.FindAsync([FailCounter.Partition, report.Options.Sqid], token) ?? new FailCounter
        {
            Sqid = report.Options.Sqid,
            Value = 0
        };

        pulseCounter.Value = report.State is PulseStates.Healthy ? 0 : pulseCounter.Value + 1;
        await context.UpsertAsync(pulseCounter, token);

        if (_options.AlertThreshold > 0 && pulseCounter.Value == _options.AlertThreshold)
        {
            DateTimeOffset since = _timeProvider.GetUtcNow().AddMinutes(-_options.Interval * pulseCounter.Value);
            _logger.PulseReachedAlertThreshold(report.Options.Sqid, pulseCounter.Value, since);
            PulseMetrics.RecordAlertThreshold();
            await _webhookService.PostAsync(pulse, since, pulseCounter.Value, report.Options, token);
        }
    }

    private async Task StoreBlobsAsync(PulseReport report, DateTimeOffset creation, long elapsedMilliseconds, CancellationToken token)
    {
        (string partition, string row, BinaryData data) = PulseCheckResult.GetAppendValue(report, creation, elapsedMilliseconds);
        await using PulseDbContext context = await _contextFactory.CreateDbContextAsync(token);

        try
        {
            try
            {
                await context.PulseCheckResults.AppendAsync(partition, row, data, cancellationToken: token);
            }
            catch (RequestFailedException ex) when (ex.Status == 404)
            {
                await context.UpsertAsync(PulseCheckResult.From(report, creation, elapsedMilliseconds), token);
            }
        }
        catch (Exception e)
        {
            _logger.FailedToAppendPulseCheckResult(e, report.Options.Sqid, report.Options.Name);
            await context.UpsertAsync(PulseCheckResult.From(report, creation, elapsedMilliseconds), token);
        }
    }

    public async Task StoreAsync(PulseAgentReport report, DateTimeOffset creation, CancellationToken token)
    {
        _logger.StoringAgentReport(report.Options.Sqid, report.Options.Type);
        (string partition, string row, BinaryData data) = PulseAgentCheckResult.GetAppendValue(report, creation);
        await using PulseDbContext context = await _contextFactory.CreateDbContextAsync(token);

        try
        {
            try
            {
                await context.PulseAgentResults.AppendAsync(partition, row, data, cancellationToken: token);
            }
            catch (RequestFailedException ex) when (ex.Status == 404)
            {
                await context.UpsertAsync(PulseAgentCheckResult.From(report, creation), token);
            }
        }
        catch (Exception e)
        {
            _logger.FailedToAppendAgentResult(e, report.Options.Sqid, report.Options.Type);
            await context.UpsertAsync(PulseAgentCheckResult.From(report, creation), token);
        }
    }

    public async Task StoreAsync(DeploymentAgentReport report, CancellationToken token)
    {
        _logger.StoringDeploymentAgentReport(report.Options.Sqid, report.Options.Type);
        try
        {
            await using PulseDbContext context = await _contextFactory.CreateDbContextAsync(token);
            DeploymentResult deployment = new()
            {
                Sqid = report.Options.Sqid,
                ContinuationToken = Pulse.CreateContinuationToken(report.Start),
                Start = report.Start,
                End = report.End,
                Author = report.Author,
                Status = report.Status,
                Type = report.Type,
                CommitId = report.CommitId,
                BuildNumber = report.BuildNumber
            };

            await context.UpsertAsync(deployment, token);
        }
        catch (Exception e)
        {
            _logger.FailedToStoreDeploymentAgentReport(e, report.Options.Sqid, report.Options.Type);
        }
    }

    public Task CleanRecent(CancellationToken token) => Task.WhenAll(CleanPulseChecksAsync(token), CleanAgentResultsAsync(token));

    private async Task CleanPulseChecksAsync(CancellationToken token)
    {
        try
        {
            string today = _timeProvider.GetUtcNow().ToString(PulseCheckResult.PartitionKeyFormat);
            await using PulseDbContext context = await _contextFactory.CreateDbContextAsync(token);
            List<PulseCheckResult> pulses = await context.PulseCheckResults.Where(x => string.Compare(x.Day, today) < 0).ToListAsync(token);

            foreach (PulseCheckResult pulse in pulses)
            {
                try
                {
                    string year = pulse.Day[..4];
                    _logger.CleaningUpPulseCheckResult(pulse.Sqid, pulse.Day, year);
                    ArchivedPulseCheckResult? archive = await context.ArchivedPulseCheckResults.FindAsync([year, pulse.Sqid], token);
                    archive ??= new() { Year = year, Sqid = pulse.Sqid, Items = [] };
                    archive.Group = pulse.Group;
                    archive.Name = pulse.Name;
                    archive.Items.AddRange(pulse.Items);
                    await context.UpsertAsync(archive, token);
                    context.ChangeTracker.Clear();
                    await context.DeleteIfExistsAsync(pulse, CancellationToken.None);
                }
                catch (Exception innerEx)
                {
                    _logger.FailedToCleanUpPulses(innerEx, pulse.Day, pulse.Sqid);
                }

                try
                {
                    await context.UpsertAsync(Heatmap.From(pulse), CancellationToken.None);
                }
                catch (Exception innerEx)
                {
                    _logger.FailedToUpdateHeatmap(innerEx, pulse.Day, pulse.Sqid);
                }
            }
        }
        catch (Exception outerEx)
        {
            _logger.FailedToCleanUpPulsesOuter(outerEx);
        }
    }

    private async Task CleanAgentResultsAsync(CancellationToken token)
    {
        try
        {
            string today = _timeProvider.GetUtcNow().ToString(PulseAgentCheckResult.PartitionKeyFormat);
            await using PulseDbContext context = await _contextFactory.CreateDbContextAsync(token);
            List<PulseAgentCheckResult> pulses = await context.PulseAgentResults.Where(x => string.Compare(x.Day, today) < 0).ToListAsync(token);

            foreach (PulseAgentCheckResult pulse in pulses)
            {
                try
                {
                    string year = pulse.Day[..4];
                    _logger.CleaningUpPulseAgentResult(pulse.Sqid, pulse.Day, year);
                    ArchivedPulseAgentCheckResult? archive = await context.ArchivedPulseAgentResults.FindAsync([year, pulse.Sqid], token);
                    archive ??= new() { Year = year, Sqid = pulse.Sqid, Items = [] };
                    archive.Items.AddRange(pulse.Items);
                    await context.UpsertAsync(archive, token);
                    context.ChangeTracker.Clear();
                    await context.DeleteIfExistsAsync(pulse, CancellationToken.None);
                }
                catch (Exception innerEx)
                {
                    _logger.FailedToCleanUpAgents(innerEx, pulse.Day, pulse.Sqid);
                }
            }
        }
        catch (Exception outerEx)
        {
            _logger.FailedToCleanUpAgentsOuter(outerEx);
        }
    }
}
