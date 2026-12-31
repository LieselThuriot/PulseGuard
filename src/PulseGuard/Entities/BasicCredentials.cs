namespace PulseGuard.Entities;

public sealed class BasicCredentials : ExternalCredential
{
    public const string Partition = "BasicCredentials";

    public string? Username { get; set; }
    public string Password { get; set; } = "";

    public BasicCredentials() => PartitionKey = Partition;
}
