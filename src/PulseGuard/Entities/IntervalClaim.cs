namespace PulseGuard.Entities;

public sealed class IntervalClaim
{
    public const string Partition = "IntervalClaim";

    public string PartitionKey { get; set; } = Partition;
    public string Name { get; set; } = "";
    public DateTimeOffset Interval { get; set; }
    public string? ETag { get; set; }
}
