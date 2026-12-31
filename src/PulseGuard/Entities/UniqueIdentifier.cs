namespace PulseGuard.Entities;

public sealed class UniqueIdentifier
{
    public const string Partition = "UniqueIdentifier";

    public string PartitionKey { get; set; } = Partition;
    public string Id { get; set; } = "";
    public string Group { get; set; } = "";
    public string Name { get; set; } = "";

    public string GetFullName()
    {
        string result = Name;

        if (!string.IsNullOrWhiteSpace(Group))
        {
            result = $"{Group} > {result}";
        }

        return result;
    }

    public (string? Group, string Name) GetFullNameTuple() => (Group is "" ? null : Group, Name);
}
