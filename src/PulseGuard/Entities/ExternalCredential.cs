namespace PulseGuard.Entities;

public abstract class ExternalCredential
{
    public string PartitionKey { get; set; } = "";
    public string Id { get; set; } = "";
}
