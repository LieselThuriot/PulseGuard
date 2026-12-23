using PulseGuard.Services;

namespace PulseGuard.Tests;

public sealed class IdServiceTests
{
    [Fact]
    public static void GetSqid_IsDeterministicAcrossCallsAndInstances()
    {
        IdService first = new();
        IdService second = new();

        string id1 = first.GetSqid("Payments", "Checkout API");
        string id2 = first.GetSqid("Payments", "Checkout API");
        string id3 = second.GetSqid("Payments", "Checkout API");

        Assert.Equal(id1, id2);
        Assert.Equal(id1, id3);
        Assert.True(id1.Length >= 6);
        Assert.True(id1.All(char.IsLetterOrDigit));
    }

    [Fact]
    public static void GetSqid_ProducesDistinctIds_ForDistinctInputs()
    {
        IdService service = new();

        string[] ids =
        [
            service.GetSqid("GroupA", "Service1"),
            service.GetSqid("GroupB", "Service1"),
            service.GetSqid("GroupA", "Service2"),
            service.GetSqid("Service1", "GroupA"),
            service.GetSqid("groupa", "service1")
        ];

        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("group", "")]
    [InlineData("", "name")]
    [InlineData("日本語", "🚀-service")]
    [InlineData("group|with|pipes", "name")]
    public static void GetSqid_HandlesEdgeCaseInputs(string group, string name)
    {
        IdService service = new();

        string sqid = service.GetSqid(group, name);

        Assert.True(sqid.Length >= 6);
        Assert.True(sqid.All(char.IsLetterOrDigit));
    }

    [Fact]
    public static void GetRandomSqid_GeneratesUniqueAlphanumericIdsWithMinimumLength()
    {
        IdService service = new();
        HashSet<string> generated = [];

        for (int i = 0; i < 100; i++)
        {
            string sqid = service.GetRandomSqid();
            Assert.True(sqid.Length >= 6);
            Assert.True(sqid.All(char.IsLetterOrDigit));
            generated.Add(sqid);
        }

        Assert.Equal(100, generated.Count);
    }
}
