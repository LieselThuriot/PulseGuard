
namespace PulseGuard.Entities;

public sealed class DeploymentResult
{
    public string Sqid { set; get; } = "";
    public string ContinuationToken { set; get; } = "";
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset? End { get; set; }
    public string Status { get; set; } = "";
    public string? Author { get; set; }
    public string? Type { get; set; }
    public string? CommitId { get; set; }
    public string? BuildNumber { get; set; }
}