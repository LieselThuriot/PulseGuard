using PulseGuard.Models;

namespace PulseGuard.Entities;

public sealed class Pulse
{
    public string Sqid { set; get; } = "";
    public string ContinuationToken { set; get; } = "";
    public string Message { get; set; } = "";
    public string? Error { get; set; }
    public PulseStates State { get; set; }
    public DateTimeOffset CreationTimestamp { get; set; }
    public DateTimeOffset LastUpdatedTimestamp { get; set; }
    public long? LastElapsedMilliseconds { get; set; }

    public static Pulse From(PulseReport report, DateTimeOffset executionTime)
    {
        DateTimeOffset timestamp = executionTime;
        return new()
        {
            Sqid = report.Options.Sqid,
            ContinuationToken = CreateContinuationToken(timestamp),
            State = report.State,
            Message = report.Message,
            Error = report.Error,
            LastUpdatedTimestamp = timestamp,
            CreationTimestamp = timestamp
        };
    }

    public static string CreateContinuationToken(DateTimeOffset dateTimeOffset)
    {
        const int maxLength = 11;

        long unixTimeSeconds = dateTimeOffset.ToUnixTimeSeconds();
        char[] letters = new char[maxLength];

        for (int i = maxLength - 1; i >= 0; i--)
        {
            long digit = unixTimeSeconds % 10;
            unixTimeSeconds /= 10;

            letters[i] = (char)('Z' - digit);
        }

        return new string(letters);
    }

    public long GetUnixTimeSeconds() => ConvertToUnixTimeSeconds(ContinuationToken);

    public static long ConvertToUnixTimeSeconds(string rowKey)
    {
        long number = 0;

        foreach (char letter in rowKey.AsSpan())
        {
            int digit = 'Z' - letter;
            number = (number * 10) + digit;
        }

        return number;
    }
}