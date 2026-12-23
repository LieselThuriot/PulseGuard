using PulseGuard.Agents;
using PulseGuard.Checks;
using PulseGuard.Entities;
using PulseGuard.Models;
using System.Diagnostics;
using System.Net.Sockets;

namespace PulseGuard.Services;

/// <summary>
/// Executes a single pulse check or grouped agent check and stores the result.
/// </summary>
public sealed class PulseCheckExecutor(PulseStore store, AuthService authService, PulseCheckFactory factory, AgentCheckFactory agentFactory, ILogger<PulseCheckExecutor> logger)
{
    private readonly PulseStore _store = store;
    private readonly AuthService _authService = authService;
    private readonly PulseCheckFactory _factory = factory;
    private readonly AgentCheckFactory _agentFactory = agentFactory;
    private readonly ILogger<PulseCheckExecutor> _logger = logger;

    public async Task ExecuteAsync(PulseConfiguration config, CancellationToken token)
    {
        AuthHeader? auth = await _authService.GetAsync(config, token);
        PulseCheck check = _factory.Create(config, auth);

        PulseReport report;
        var sw = Stopwatch.StartNew();

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(check.Options.Timeout);

            report = await check.CheckAsync(cts.Token);
            sw.Stop();

            report = PostProcessReport(report, sw);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            _logger.PulseTimeout(ex);
            report = PulseReport.TimedOut(check.Options);
        }
        catch (SocketException ex)
        {
            _logger.SocketErrorCheckingPulse(ex);
            report = PulseReport.Fail(check.Options, "Pulse check failed due to socket exception", ex.Message);
        }
        catch (HttpRequestException ex)
        {
            _logger.HttpErrorCheckingPulse(ex);

            string error = ex.Message;
            if (ex.InnerException?.Message is not null)
            {
                error = $"{error.TrimEnd('.', ' ')}: {ex.InnerException.Message.TrimEnd('.', ' ')}";
            }

            report = PulseReport.Fail(check.Options, "Pulse check failed due to http request exception", error);
        }
        catch (Exception ex)
        {
            _logger.ErrorCheckingPulse(ex);
            report = PulseReport.Fail(check.Options, "Pulse check failed due to exception", ex.Message);
        }
        finally
        {
            sw.Stop();
        }

        long elapsedMilliseconds = report.State is PulseStates.TimedOut ? check.Options.Timeout : sw.ElapsedMilliseconds;
        PulseMetrics.RecordCheck(check.Options.Type, report.State, sw.Elapsed);
        PulseMetrics.RecordCheckResult(check.Options, report.State, sw.Elapsed);
        await _store.StoreAsync(report, DateTimeOffset.UtcNow, elapsedMilliseconds, token);
    }

    public async Task ExecuteAsync(string type, IReadOnlyList<PulseAgentConfiguration> configs, CancellationToken token)
    {
        if (configs.Count is 0)
        {
            return;
        }

        AuthHeader? auth = await _authService.GetAsync(configs[0], token); // Grouped by AuthenticationId
        IAgentCheck check = _agentFactory.Create(type, configs, auth);

        IReadOnlyList<AgentReport> reports;
        var sw = Stopwatch.StartNew();

        try
        {
            reports = await check.CheckAsync(token);
            PulseMetrics.RecordAgent(type, "success", sw.Elapsed);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            PulseMetrics.RecordAgent(type, "timeout", sw.Elapsed);
            _logger.AgentTimeout(ex);
            return;
        }
        catch (SocketException ex)
        {
            PulseMetrics.RecordAgent(type, "socket_error", sw.Elapsed);
            _logger.SocketErrorCheckingAgent(ex);
            return;
        }
        catch (HttpRequestException ex)
        {
            PulseMetrics.RecordAgent(type, "http_error", sw.Elapsed);
            _logger.HttpErrorCheckingAgent(ex);
            return;
        }
        catch (Exception ex)
        {
            PulseMetrics.RecordAgent(type, "error", sw.Elapsed);
            _logger.ErrorCheckingAgent(ex);
            return;
        }

        DateTimeOffset creation = DateTimeOffset.UtcNow;
        foreach (AgentReport report in reports)
        {
            try
            {
                await (report switch
                {
                    PulseAgentReport pulseAgentReport => _store.StoreAsync(pulseAgentReport, creation, token),
                    DeploymentAgentReport deploymentAgentReport => _store.StoreAsync(deploymentAgentReport, token),
                    _ => throw new NotSupportedException($"Unsupported agent report type: {report.GetType().Name}")
                });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.ErrorStoringAgentReport(ex, report.Options.Sqid, type);
            }
        }
    }

    private static PulseReport PostProcessReport(PulseReport report, Stopwatch sw)
    {
        if (report.State is PulseStates.Healthy)
        {
            int? degrationTimeout = report.Options.DegrationTimeout;
            if (degrationTimeout.HasValue && sw.ElapsedMilliseconds > degrationTimeout.GetValueOrDefault())
            {
                return report with
                {
                    State = PulseStates.Degraded,
                    Message = $"Pulse check took longer than the expected {degrationTimeout.GetValueOrDefault()}ms",
                    Error = $"Pulse degraded because it took {sw.ElapsedMilliseconds}ms to complete"
                };
            }
        }

        return report;
    }
}
