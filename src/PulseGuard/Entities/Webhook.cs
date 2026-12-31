
namespace PulseGuard.Entities;

public sealed class Webhook : IHaveCredentials
{
    public string Id { get; set; } = "";
    public string Secret { get; set; } = "";
    public string Group { get; set; } = "";
    public string Name { get; set; } = "";
    public string Location { get; set; } = "";
    public bool Enabled { get; set; }
    public WebhookType Type { get; set; }
    public string? AuthenticationId { get; set; }
}

public enum WebhookType
{
    All = 0,
    StateChange = 1,
    ThresholdBreach = 2
}