using PulseGuard.Models;

namespace PulseGuard.Entities;

public sealed class Heatmap
{
    public string Sqid { get; set; } = "";

    /// <summary>
    /// Day in yyyyMMdd format
    /// </summary>
    public string Day { get; set; } = "";

    public int Unknown { get; set; }
    public int Healthy { get; set; }
    public int Degraded { get; set; }
    public int Unhealthy { get; set; }
    public int TimedOut { get; set; }

    public void Increment(PulseStates state)
    {
        switch (state)
        {
            case PulseStates.Unknown:
                Unknown++;
                break;
            case PulseStates.Healthy:
                Healthy++;
                break;
            case PulseStates.Degraded:
                Degraded++;
                break;
            case PulseStates.Unhealthy:
                Unhealthy++;
                break;
            case PulseStates.TimedOut:
                TimedOut++;
                break;
        }
    }

    public static Heatmap From(PulseCheckResult pulse)
    {
        var counter = pulse.Items.CountBy(x => x.State).ToList();

        int GetValueOrDefault(PulseStates key)
        {
            return counter.FirstOrDefault(x => x.Key == key).Value;
        }

        return new()
        {
            Sqid = pulse.Sqid,
            Day = pulse.Day,
            Unknown = GetValueOrDefault(PulseStates.Unknown),
            Healthy = GetValueOrDefault(PulseStates.Healthy),
            Degraded = GetValueOrDefault(PulseStates.Degraded),
            Unhealthy = GetValueOrDefault(PulseStates.Unhealthy),
            TimedOut = GetValueOrDefault(PulseStates.TimedOut),
        };
    }
}