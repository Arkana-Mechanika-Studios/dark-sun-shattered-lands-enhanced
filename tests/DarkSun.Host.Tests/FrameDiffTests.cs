namespace DarkSun.Host.Tests;

/// <summary>The measuring helper of the original-frame replays: counts and connected regions of differing pixels (synthetic frames; no private data).</summary>
public sealed class FrameDiffTests
{
    private static byte[] Frame() => new byte[OriginalFrame.Width * OriginalFrame.Height];

    [Fact]
    public void EqualFramesHaveNoDifference()
    {
        var diff = new FrameDiff(Frame(), Frame());
        Assert.Equal(0, diff.Count);
        Assert.Empty(diff.Regions);
    }

    [Fact]
    public void DifferencesAreGroupedIntoConnectedRegionsLargestFirst()
    {
        var actual = Frame();
        void Set(int x, int y) => actual[y * OriginalFrame.Width + x] = 1;
        // a 3 x 2 block at (10, 20), a diagonal pair at (100, 50) (8-connected: one region) and a lone pixel at (300, 190)
        for (var y = 20; y < 22; y++)
        {
            for (var x = 10; x < 13; x++)
            {
                Set(x, y);
            }
        }
        Set(100, 50);
        Set(101, 51);
        Set(300, 190);
        var diff = new FrameDiff(Frame(), actual);
        Assert.Equal(9, diff.Count);
        Assert.Equal([new FrameDiff.Region(10, 20, 12, 21, 6), new FrameDiff.Region(100, 50, 101, 51, 2), new FrameDiff.Region(300, 190, 300, 190, 1)], diff.Regions);
        Assert.Contains("9 differing pixels", diff.Report("synthetic", palettesEqual: true));
    }
}
