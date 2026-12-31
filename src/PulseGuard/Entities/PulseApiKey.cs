namespace PulseGuard.Entities;

public sealed class PulseApiKey
{
    public const string Partition = "PulseApiKey";

    public string PartitionKey { get; set; } = Partition;
    public string KeyHash { get; set; } = "";
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public DateTimeOffset Created { get; set; }
    public int? ValidFor { get; set; }
}
