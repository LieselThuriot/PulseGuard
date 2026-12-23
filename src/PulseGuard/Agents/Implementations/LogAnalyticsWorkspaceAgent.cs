using Azure;
using Azure.Monitor.Query.Logs;
using Azure.Monitor.Query.Logs.Models;
using PulseGuard.Entities;
using PulseGuard.Models;
using System.Globalization;
using System.Text;

namespace PulseGuard.Agents.Implementations;

public sealed class LogAnalyticsWorkspaceAgent(LogsQueryClient logsQueryClient, IReadOnlyList<PulseAgentConfiguration> options, ILogger<AgentCheck> logger) : AgentCheck(options)
{
    private readonly LogsQueryClient _logsQueryClient = logsQueryClient;
    private readonly ILogger<AgentCheck> _logger = logger;

    public override async Task<IReadOnlyList<AgentReport>> CheckAsync(CancellationToken token)
    {
        if (Options.Count is 0)
        {
            return [];
        }

        try
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            LogsQueryTimeRange timeRange = new(now.AddMinutes(-10), now);

            LogsQueryOptions options = new()
            {
                ServerTimeout = TimeSpan.FromMinutes(1)
            };

            string query = $$"""
            let apps = datatable(AppRoleName:string)
            [
                {{string.Join(", ", Options.Select(x => "'" + EscapeKqlStringLiteral(x.ApplicationName) + "'"))}}
            ];
            AppPerformanceCounters
            | where TimeGenerated >= ago(10m)
            | join kind=inner (apps) on AppRoleName
            | where Name in ('Available Bytes', 'Private Bytes', '% Processor Time Normalized', 'IO Data Bytes/sec')
            | project AppRoleName, TimeGenerated = todatetime(format_datetime(TimeGenerated, 'yyyy-MM-dd HH:mm')), Name, Value
            | evaluate pivot(Name, any(Value))
            | summarize arg_max(TimeGenerated, *) by AppRoleName
            | project AppRoleName, CPU = toreal(['% Processor Time Normalized']), Memory = iff(toreal(['Available Bytes']) > 0, toreal(['Private Bytes']) / toreal(['Available Bytes']) * 100, real(null)), IO = toreal(['IO Data Bytes/sec'])
            """;

            string workspaceId = Options[0].Location;
            Response<LogsQueryResult> result = await _logsQueryClient.QueryWorkspaceAsync(workspaceId, query, timeRange, options, token);

            if (result.Value?.AllTables is not null && result.Value.AllTables.Count is not 0)
            {
                List<PulseAgentReport> reports = [with(Options.Count)];
                ILookup<string, PulseAgentConfiguration> configurationsByApp = Options.ToLookup(x => x.ApplicationName, StringComparer.OrdinalIgnoreCase);

                foreach (LogsTableRow row in result.Value.AllTables[0].Rows)
                {
                    string? appRoleName = row.GetString("AppRoleName");

                    if (string.IsNullOrEmpty(appRoleName) || !configurationsByApp.Contains(appRoleName))
                    {
                        continue;
                    }

                    double? cpu = LargerThanZero(row.GetDouble("CPU"));
                    double? memory = LargerThanZero(row.GetDouble("Memory"));
                    double? io = LargerThanZero(row.GetDouble("IO"));

                    foreach (PulseAgentConfiguration configuration in configurationsByApp[appRoleName])
                    {
                        reports.Add(new(configuration, cpu, memory, io));
                    }
                }

                return reports;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.AgentCheckFailed(ex);
        }

        return PulseAgentReport.Fail(Options);
    }

    internal static string EscapeKqlStringLiteral(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        StringBuilder sb = new(value.Length);

        foreach (char c in value)
        {
            switch (c)
            {
                case '\\':
                    sb.Append(@"\\");
                    break;
                case '\'':
                    sb.Append(@"\'");
                    break;
                case '\r':
                    sb.Append(@"\r");
                    break;
                case '\n':
                    sb.Append(@"\n");
                    break;
                case '\t':
                    sb.Append(@"\t");
                    break;
                default:
                    if (char.IsControl(c))
                    {
                        sb.Append(@"\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        return sb.ToString();
    }
}