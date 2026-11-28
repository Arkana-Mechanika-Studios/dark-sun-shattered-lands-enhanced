using DarkSun.Core.World.Inventory;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// The slider bar of the character windows (sub_7B256). Expectations are worked out from the symbolic assembly of sub_7B256 (the argument order of its
/// calls and the 16-bit arithmetic); no original case captured it.
/// </summary>
public sealed class SliderBarTests
{
    private sealed class Resources(List<string> log, params int[] missing) : IPieceBitmapResources
    {
        public IPieceBitmap? Read(int resourceId, bool firstFrameOnly)
        {
            log.Add($"read {resourceId} {firstFrameOnly}");
            return missing.Contains(resourceId) ? null : new PartsBitmap($"bmp{resourceId}", 164, 12, log);
        }

        public int ObjectBitmap(int objectId) => -1;
    }

    private sealed class Surfaces(List<string> log, int handle = 7) : IBarSurfaces
    {
        public int CreateSubSurface(int parent, int left, int top, int right, int bottom)
        {
            log.Add($"sub {parent} {left},{top},{right},{bottom}");
            return handle;
        }

        public void DrawBitmap(int surface, int x, int y, IPieceBitmap bitmap, int frame)
        {
            log.Add($"surface {surface} at {x},{y} frame {frame}");
            bitmap.Draw(x, y, frame);
        }

        public void ReleaseSurface(int surface) => log.Add($"release {surface}");
    }

    private static List<string> Draw(int x, int y, int maximum, int value, int handle = 7, params int[] missing)
    {
        var log = new List<string>();
        new SliderBar(new Resources(log, missing), new Surfaces(log, handle)).Draw(new PartsCanvas { Log = log }, x, y, maximum, value);
        return log;
    }

    [Fact]
    public void TheFrameIsDrawnAtThePointAndTheFillIsClippedToAShareOfIt()
    {
        // the window is at (100, 50); 50 of 100 is 50 * 164 / 100 = 82, halved: 41
        Assert.Equal(
        [
            "read 20106 False", "read 20107 False", "draw bmp20106 110,70 frame 0",
            "sub 1 111,71,152,80", "surface 7 at 111,71 frame 0", "draw bmp20107 111,71 frame 0", "release 7",
        ], Draw(10, 20, 100, 50));
    }

    [Fact]
    public void AFullValueFillsEightyTwoPixelsAndAZeroValueOne()
    {
        Assert.Contains("sub 1 111,71,193,80", Draw(10, 20, 100, 100));                  // 100 * 164 / 100 / 2 = 82; right = 100 + 10 + 82 + 1
        Assert.Contains("sub 1 111,71,111,80", Draw(10, 20, 100, 0));                    // width 0: right = left, a column of the inclusive rectangle
    }

    [Fact]
    public void AMaximumOfZeroLeavesTheValueUndivided()
    {
        Assert.Contains("sub 1 111,71,4211,80", Draw(10, 20, 0, 50));                    // 50 * 164 = 8200, halved: 4100; right = 100 + 10 + 4100 + 1
        Assert.Contains("sub 1 111,71,143,80", Draw(10, 20, 0, 400));                    // 400 * 164 = 65600 wraps to 64, halved: 32; right = 100 + 10 + 32 + 1
    }

    [Fact]
    public void TheMaximumIsAnUnsignedWordAndTheProductIsCutToSixteenBits()
    {
        Assert.Contains("sub 1 111,71,111,80", Draw(10, 20, -1, 400));                   // 64 / 65535 = 0
        Assert.Contains("sub 1 111,71,152,80", Draw(10, 20, 65536 + 100, 50));           // the maximum is a word: 100
        Assert.Contains("sub 1 111,71,152,80", Draw(10, 20, 100, 65536 + 50));           // the product is cut to a word: 50 * 164
    }

    [Fact]
    public void ASurfaceThatCannotBeMadeDrawsOnlyTheFrame()
    {
        Assert.Equal(["read 20106 False", "read 20107 False", "draw bmp20106 110,70 frame 0", "sub 1 111,71,152,80"], Draw(10, 20, 100, 50, handle: -1));
        Assert.Equal(4, Draw(10, 20, 100, 50, handle: 0xFFFF).Count);                    // the handle is a word: 0xFFFF is -1
    }

    [Theory]
    [InlineData(20106, OriginalMessage.SliderFrameFailed, 1)]
    [InlineData(20107, OriginalMessage.SliderFillFailed, 2)]
    public void ABitmapThatCannotBeReadEndsTheDrawWithTheOriginalsMessage(int missing, OriginalMessage message, int reads)
    {
        var log = new List<string>();
        var bar = new SliderBar(new Resources(log, missing), new Surfaces(log));
        var error = Assert.Throws<InvalidOperationException>(() => bar.Draw(new PartsCanvas { Log = log }, 10, 20, 100, 50));
        Assert.Equal(OriginalText.Get(message), error.Message);
        Assert.Equal(reads, log.Count);                                                   // nothing is drawn: the frame is drawn after both are read
    }
}
