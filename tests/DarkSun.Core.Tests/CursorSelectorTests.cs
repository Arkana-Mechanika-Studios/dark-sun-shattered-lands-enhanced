using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>
/// The mouse cursor's image (sub_6C103, matched C read against the disassembly): the resource is read and handed to the software cursor, the choice is remembered,
/// and an image above 0x800 bytes is left alone. No original case captured it; the expectations are worked out from the code.
/// </summary>
public sealed class CursorSelectorTests
{
    private sealed class Images : ICursorImages<string>
    {
        public Dictionary<(bool Icon, int Id), long> Sizes { get; } = [];

        public HashSet<(bool Icon, int Id)> Unreadable { get; } = [];

        public List<string> Log { get; } = [];

        public long? Size(bool icon, int resource)
        {
            Log.Add($"size {(icon ? "ICON" : "BMP")} {resource}");
            return Sizes.TryGetValue((icon, resource), out var size) ? size : null;
        }

        public string? Read(bool icon, int resource)
        {
            Log.Add($"read {(icon ? "ICON" : "BMP")} {resource}");
            return Unreadable.Contains((icon, resource)) ? null : $"{(icon ? "icon" : "bmp")}{resource}";
        }
    }

    private static (CursorSelector<string> Selector, GuiCursor<string> Cursor, Images Images, CursorRig Rig) Create()
    {
        var rig = new CursorRig();
        var (cursor, _) = rig.Cursor();
        var images = new Images();
        for (var id = 0; id < 20; id++)
        {
            images.Sizes[(false, id)] = 100;
            images.Sizes[(true, id)] = 100;
        }
        return (new CursorSelector<string>(cursor, images), cursor, images, rig);
    }

    [Fact]
    public void ABmpResourceIsReadAndBecomesTheCursorBitmapWithFrameZero()
    {
        var (selector, cursor, images, _) = Create();
        cursor.Frame = 4;

        selector.Select(5, 0);

        Assert.Equal(["size BMP 5", "read BMP 5"], images.Log);
        Assert.Equal("bmp5", cursor.Bitmap);
        Assert.Equal(0, cursor.Frame);
        Assert.Equal((5, 0), (selector.Resource, selector.Service));
    }

    [Fact]
    public void ANonzeroKindReadsAnIconResource()
    {
        var (selector, cursor, images, _) = Create();

        selector.Select(7, 1);

        Assert.Equal(["size ICON 7", "read ICON 7"], images.Log);
        Assert.Equal("icon7", cursor.Bitmap);
    }

    [Fact]
    public void TheSameChoiceAgainDoesNothing()
    {
        var (selector, cursor, images, rig) = Create();
        selector.Select(5, 0);
        images.Log.Clear();
        rig.Calls.Clear();

        selector.Select(5, 0);

        Assert.Empty(images.Log);
        Assert.Empty(rig.Calls);
        Assert.Equal("bmp5", cursor.Bitmap);
    }

    [Fact]
    public void TheSameResourceOfAnotherKindIsAnotherChoice()
    {
        var (selector, cursor, images, _) = Create();
        selector.Select(5, 0);
        images.Log.Clear();

        selector.Select(5, 1);

        Assert.Equal(["size ICON 5", "read ICON 5"], images.Log);
        Assert.Equal("icon5", cursor.Bitmap);
    }

    [Fact]
    public void TheKindIsComparedAsAWholeWord()
    {
        var (selector, _, images, _) = Create();
        selector.Select(5, 1);
        images.Log.Clear();

        selector.Select(5, 2);                  // both read the ICON, but 2 is not the remembered 1

        Assert.Equal(["size ICON 5", "read ICON 5"], images.Log);
        Assert.Equal((5, 2), (selector.Resource, selector.Service));
    }

    [Fact]
    public void NothingIsRememberedAtStartSoTheFirstChoiceOfZeroIsMade()
    {
        var (selector, _, images, _) = Create();

        selector.Select(0, 0);

        Assert.Equal(["size BMP 0", "read BMP 0"], images.Log);
    }

    [Fact]
    public void TheStartingMemoryIsMinusOneWithAKindOfZero()
    {
        var (selector, _, images, _) = Create();

        selector.Select(0xFFFF, 0);             // a word: -1

        Assert.Empty(images.Log);
    }

    [Theory]
    [InlineData(0x800, true)]
    [InlineData(0x801, false)]
    [InlineData(0x10000, false)]
    public void AnImageAboveTwoKilobytesIsNotMadeTheCursor(long size, bool taken)
    {
        var (selector, cursor, images, _) = Create();
        images.Sizes[(false, 9)] = size;

        selector.Select(9, 0);

        Assert.Equal(taken ? "bmp9" : "arrow", cursor.Bitmap);
        Assert.Equal(taken, images.Log.Contains("read BMP 9"));
        Assert.Equal(taken ? 9 : -1, selector.Resource);              // a refused choice is not remembered, so asking again asks again
    }

    [Fact]
    public void TheSizeLimitHoldsForIconsToo()
    {
        var (selector, cursor, images, _) = Create();
        images.Sizes[(true, 9)] = 0x801;

        selector.Select(9, 1);

        Assert.Equal("arrow", cursor.Bitmap);
        Assert.DoesNotContain("read ICON 9", images.Log);
    }

    [Fact]
    public void AResourceTheLookupDoesNotFindIsStillReadAndFailsToTheDefaultCursor()
    {
        var (selector, cursor, images, _) = Create();
        images.Sizes.Remove((false, 12));
        images.Unreadable.Add((false, 12));

        selector.Select(12, 0);

        // no buffer was ever filled, so the cursor takes the null bitmap, which is the default cursor; the choice is remembered as if it had worked
        Assert.Equal(["size BMP 12", "read BMP 12"], images.Log);
        Assert.Equal("default", cursor.Bitmap);
        Assert.Equal(12, selector.Resource);
    }

    [Fact]
    public void AFailedReadLeavesTheBitmapThePreviousReadFilled()
    {
        var (selector, cursor, images, _) = Create();
        selector.Select(5, 0);
        images.Unreadable.Add((false, 6));

        selector.Select(6, 0);

        Assert.Equal("bmp5", cursor.Bitmap);                          // the buffer still holds the picture of resource 5
        Assert.Equal(6, selector.Resource);
        Assert.Equal("bmp5", selector.Buffer);
    }

    [Fact]
    public void TheCursorIsErasedAndDrawnAgainAroundTheChange()
    {
        var (selector, _, _, rig) = Create();
        rig.Sizes["bmp5"] = (8, 10);
        selector.Select(5, 0);

        // sub_39FF8: erase (nothing drawn yet), the bitmap is switched, then the cursor is drawn with the new bitmap
        Assert.Equal(["sub 1 0,0,8,10", "make 0,0,8,10", "copy 2>3", "bitmap 1 0,0 0 bmp5#0"], rig.Calls);
    }
}
