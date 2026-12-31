
#nullable disable

namespace PulseGuard.Entities;

public sealed class PulseAgentConfiguration : IHaveCredentials
{
    public string Sqid { get; set; }
    public string Type { get; set; } //typeof AgentCheckType
    public string Location { get; set; }
    public string ApplicationName { get; set; }
    public string SubscriptionId { get; set; }
    public int? BuildDefinitionId { get; set; }
    public string StageName { get; set; }
    public bool Enabled { get; set; }
    public string Headers { get; set; }
    public string AuthenticationId { get; set; }

    public IEnumerable<(string name, string values)> GetHeaders() => ParseHeaders(Headers);

    public static IEnumerable<(string name, string values)> ParseHeaders(string headers)
    {
        if (!string.IsNullOrEmpty(headers))
        {
            foreach (string header in headers.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] split = header.Split(':', 2);
                if (split.Length < 2 || string.IsNullOrWhiteSpace(split[0]))
                {
                    continue;
                }

                yield return (split[0].Trim(), split[1]);
            }
        }
    }

    public static string CreateHeaders(IDictionary<string, string> headers)
    {
        if (headers is null || headers.Count is 0)
        {
            return null;
        }

        return string.Join(";", headers.Select(x => x.Key + ":" + x.Value));
    }
}