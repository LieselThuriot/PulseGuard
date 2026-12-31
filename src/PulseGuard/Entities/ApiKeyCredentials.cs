namespace PulseGuard.Entities;

public sealed class ApiKeyCredentials : ExternalCredential
{
    public const string Partition = "ApiKeyCredentials";

    public string Header { get; set; } = "";
    public string ApiKey { get; set; } = "";

    public ApiKeyCredentials() => PartitionKey = Partition;
}
