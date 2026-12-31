using ProtoBuf;
using PulseGuard.Checks;

#nullable disable

namespace PulseGuard.Entities;

[ProtoContract(IgnoreListHandling = true, UseProtoMembersOnly = true)]
public sealed class PulseConfiguration : IHaveCredentials
{
    [ProtoMember(1)]
    public string Group { get; set; }

    [ProtoMember(2)]
    public string Name { get; set; }

    [ProtoMember(3)]
    public string Location { get; set; }

    [ProtoMember(4)]
    public PulseCheckType Type { get; set; }

    [ProtoMember(5)]
    public int Timeout { get; set; }

    [ProtoMember(6)]
    public int? DegrationTimeout { get; set; }

    [ProtoMember(7)]
    public bool Enabled { get; set; }

    [ProtoMember(8)]
    public bool IgnoreSslErrors { get; set; }

    [ProtoMember(9)]
    public string Sqid { get; set; }

    [ProtoMember(10)]
    public string ComparisonValue { get; set; }

    [ProtoMember(11)]
    public string Headers { get; set; }

    [ProtoMember(12)]
    public string AuthenticationId { get; set; }

    public IEnumerable<(string name, string values)> GetHeaders()
    {
        if (!string.IsNullOrEmpty(Headers))
        {
            foreach (string header in Headers.Split(';', StringSplitOptions.RemoveEmptyEntries))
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