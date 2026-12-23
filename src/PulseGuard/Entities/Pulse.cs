using PulseGuard.Models;
using TableStorage;

namespace PulseGuard.Entities;

[TableSet(PartitionKey = nameof(Sqid), RowKey = nameof(ContinuationToken))]
public sealed partial class Pulse
{
    public partial string Sqid { set; get; }
    public partial string ContinuationToken { set; get; }
    public partial string Message { get; set; }
    public partial string? Error { get; set; }
    public partial PulseStates State { get; set; }
    public partial DateTimeOffset CreationTimestamp { get; set; }
    public partial DateTimeOffset LastUpdatedTimestamp { get; set; }
    public partial long? LastElapsedMilliseconds { get; set; }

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
            Timestamp = timestamp,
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