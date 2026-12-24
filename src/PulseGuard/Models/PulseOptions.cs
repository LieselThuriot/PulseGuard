namespace PulseGuard.Models;

public sealed class PulseOptions
{
    public int Interval { get; set => field = Math.Max(1, value); } = 1;
    public int CleaningInterval { get; set => field = Math.Max(1, value); } = 13;
    public int SimultaneousPulses { get; set => field = Math.Max(1, value); } = 20;
    public int AlertThreshold { get; set; } = 5;

    public int QueuePollingSeconds { get; set => field = Math.Max(1, value); } = 10;
    public bool CreateStorageIfNotExists { get; set; }
    public string[]? DevOpsOrganizations { get; set; }
}