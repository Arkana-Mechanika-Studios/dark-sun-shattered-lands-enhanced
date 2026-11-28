namespace DarkSun.Core.Tests;

public sealed class BorlandRandomTests
{
    [Fact]
    public void TheSequenceFollowsTheLibrarysGenerator()
    {
        var random = new BorlandRandom();
        Assert.Equal([346, 130, 10982, 1090, 11656], Enumerable.Range(0, 5).Select(_ => random.Next()));
        random.Seed(0x1234);
        Assert.Equal([8151, 11177, 8835], Enumerable.Range(0, 3).Select(_ => random.Next()));
    }
}
