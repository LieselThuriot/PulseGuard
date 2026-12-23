using PulseGuard.Routes;

namespace PulseGuard.Tests;

public sealed class ProtoPulseRoutesTests
{
    [Fact]
    public static void GetEndOfDayCacheExpiration_MidDayUtc_ReturnsSameDay2355Utc()
    {
        DateTimeOffset now = new(2026, 6, 15, 12, 30, 0, TimeSpan.Zero);

        DateTimeOffset? expiration = ProtoPulseRoutes.GetEndOfDayCacheExpiration(now);

        Assert.Equal(new DateTimeOffset(2026, 6, 15, 23, 55, 0, TimeSpan.Zero), expiration);
    }

    [Fact]
    public static void GetEndOfDayCacheExpiration_At235459Utc_ReturnsSameDay2355Utc()
    {
        DateTimeOffset now = new(2026, 6, 15, 23, 54, 59, TimeSpan.Zero);

        DateTimeOffset? expiration = ProtoPulseRoutes.GetEndOfDayCacheExpiration(now);

        Assert.Equal(new DateTimeOffset(2026, 6, 15, 23, 55, 0, TimeSpan.Zero), expiration);
    }

    [Fact]
    public static void GetEndOfDayCacheExpiration_At235500Utc_ReturnsNull()
    {
        DateTimeOffset now = new(2026, 6, 15, 23, 55, 0, TimeSpan.Zero);

        DateTimeOffset? expiration = ProtoPulseRoutes.GetEndOfDayCacheExpiration(now);

        Assert.Null(expiration);
    }

    [Fact]
    public static void GetEndOfDayCacheExpiration_At235959Utc_ReturnsNull()
    {
        DateTimeOffset now = new(2026, 6, 15, 23, 59, 59, TimeSpan.Zero);

        DateTimeOffset? expiration = ProtoPulseRoutes.GetEndOfDayCacheExpiration(now);

        Assert.Null(expiration);
    }

    [Fact]
    public static void GetEndOfDayCacheExpiration_NonUtcOffsets_ComputesRelativeToUtcDay()
    {
        // 2026-06-16 01:30:00 +02:00 == 2026-06-15 23:30:00 UTC -> same UTC day 23:55:00Z
        DateTimeOffset positiveOffset = new(2026, 6, 16, 1, 30, 0, TimeSpan.FromHours(2));
        Assert.Equal(new DateTimeOffset(2026, 6, 15, 23, 55, 0, TimeSpan.Zero), ProtoPulseRoutes.GetEndOfDayCacheExpiration(positiveOffset));

        // 2026-06-15 18:56:00 -05:00 == 2026-06-15 23:56:00 UTC -> pre-midnight window, skip cache
        DateTimeOffset negativeOffset = new(2026, 6, 15, 18, 56, 0, TimeSpan.FromHours(-5));
        Assert.Null(ProtoPulseRoutes.GetEndOfDayCacheExpiration(negativeOffset));
    }
}
