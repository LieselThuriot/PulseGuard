using PulseGuard.Models;
using PulseGuard.Services;

namespace PulseGuard.Agents.Implementations;

public sealed class ApplicationInsightsAgent(HttpClient client, IReadOnlyList<Entities.PulseAgentConfiguration> options, AuthHeader? authorization, ILogger<AgentCheck> logger) : HttpAgentCheck(client, options, authorization)
{
    private readonly ILogger<AgentCheck> _logger = logger;

    public override async Task<IReadOnlyList<AgentReport>> CheckAsync(CancellationToken token)
    {
        List<AgentReport> result = [with(Options.Count)];

        foreach (var option in Options)
        {
            try
            {
                result.Add(await Query(option, token));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.AgentCheckFailed(ex);
                result.Add(PulseAgentReport.Fail(option));
            }
        }

        return result;
    }

    private async Task<AgentReport> Query(Entities.PulseAgentConfiguration option, CancellationToken token)
    {
        using var response = await Post("""
            {
              "query": "performanceCounters | where timestamp >= ago(10m) | where name in ('Available Bytes', 'Private Bytes', '% Processor Time Normalized', 'IO Data Bytes/sec') | project timestamp = todatetime(format_datetime(timestamp, 'yyyy-MM-dd HH:mm')), name, value | evaluate pivot(name, any(value)) | order by timestamp desc | take 1 | project CPU = toreal(['% Processor Time Normalized']), Memory = iff(toreal(['Available Bytes']) > 0, toreal(['Private Bytes']) / toreal(['Available Bytes']) * 100, real(null)), IO = toreal(['IO Data Bytes/sec'])"
            }
            """, option, token);

        if (!response.IsSuccessStatusCode)
        {
            _logger.ApplicationInsightsRequestFailed((int)response.StatusCode);
            return PulseAgentReport.Fail(option);
        }

        string pulseResponse = await response.Content.ReadAsStringAsync(token);

        if (string.IsNullOrWhiteSpace(pulseResponse))
        {
            _logger.CouldNotReadApplicationInsights();
            return PulseAgentReport.Fail(option);
        }

        ApplicationInsightsQueryResponse? insight = null;

        try
        {
            insight = PulseSerializerContext.Default.ApplicationInsightsQueryResponse.Deserialize(pulseResponse);
        }
        catch (Exception ex)
        {
            _logger.AgentCheckFailedDueToDeserializationError(ex);
        }

        if (insight is null || insight.Tables.Count is 0 || insight.Tables[0].Rows.Count is 0)
        {
            _logger.AgentCheckFailedDueToDeserializationErrorNoEx();
            return PulseAgentReport.Fail(option);
        }

        var row = insight.Tables[0].Rows[0];
        return new PulseAgentReport(option, LargerThanZero(row.ElementAtOrDefault(0)), LargerThanZero(row.ElementAtOrDefault(1)), LargerThanZero(row.ElementAtOrDefault(2)));
    }

    public sealed record ApplicationInsightsQueryResponse(List<ApplicationInsightsQueryResponseTable> Tables);
    public sealed record ApplicationInsightsQueryResponseTable(List<List<double?>> Rows);
}