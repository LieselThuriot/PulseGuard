using System.ComponentModel.DataAnnotations.Schema;
using ProtoBuf;

namespace PulseGuard.Entities;

[ProtoContract]
public sealed class ArchivedPulseAgentCheckResult
{
    [ProtoMember(1)]
    public string Year { get; set; } = "";

    [ProtoMember(2)]
    public string Sqid { get; set; } = "";

    [ProtoMember(3)]
    public string Group { get; set; } = "";

    [ProtoMember(4)]
    public string Name { get; set; } = "";

    [NotMapped]
    [ProtoMember(5, DataFormat = DataFormat.Group)]
    public PulseAgentCheckResultDetails Items { get; set; } = [];
}