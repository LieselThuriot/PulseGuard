namespace PulseGuard.Entities;

public sealed class User
{
    public const string Partition = "User";

    public string PartitionKey { get; set; } = Partition;
    public string UserId { get; set; } = "";
    public string? Nickname { get; set; }
    public string? Roles { get; set; }
    public DateTimeOffset? LastVisited { get; set; }

    public IEnumerable<string> GetRoles()
    {
        if (Roles is null)
        {
            return [];
        }

        return Roles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
