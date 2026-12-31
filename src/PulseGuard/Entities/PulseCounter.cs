namespace PulseGuard.Entities;

public class FailCounter
{
    public const string Partition = "FailCounter";

    public string PartitionKey { get; set; } = Partition;
    public string Sqid { get; set; } = "";
    public int Value { get; set; }
}
