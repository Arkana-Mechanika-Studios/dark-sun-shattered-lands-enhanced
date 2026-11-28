using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>The pictures of the interface's table, logged as they are drawn.</summary>
internal sealed class LoggedPictures(List<string> log) : IPieceBitmapSource
{
    public IPieceBitmap? Read(int index) => new Picture(index, log);

    private sealed class Picture(int index, List<string> log) : IPieceBitmap
    {
        public int Width(int frame) => 10;

        public int Height(int frame) => 10;

        public void Draw(int x, int y, int frame) => log.Add($"picture {index} {x} {y} {frame}");
    }
}

/// <summary>
/// The window callbacks that draw one picture (sub_74F40, sub_65270, sub_68BD0, sub_68BF0). Expectations are worked out from their matched C and, for
/// sub_74F40, the disassembly; no original case captured them.
/// </summary>
public sealed class WindowPicturesTests
{
    [Fact]
    public void TheScreenBackgroundIsPictureOneAtTheOriginUnlessTheRefreshWordIsSet()
    {
        var log = new List<string>();
        var w = new PartsWorld();
        var pictures = new WindowPictures(w.World, new PieceBitmaps(new LoggedPictures(log)));
        Assert.Equal(0, pictures.DrawScreenBackground());
        Assert.Equal(["picture 1 0 0 0"], log);
        w.World.Screens.Refresh = true;
        Assert.Equal(0, pictures.DrawScreenBackground());
        Assert.Single(log);
    }

    [Fact]
    public void TheContainerPictureIsPictureNineAtTheWindowsOrigin()
    {
        var log = new List<string>();
        var pictures = new WindowPictures(new PartsWorld().World, new PieceBitmaps(new LoggedPictures(log)));
        Assert.Equal(0, pictures.DrawContainerPicture(120, 40));
        Assert.Equal(["picture 9 120 40 0"], log);
    }

    [Fact]
    public void TheActionWindowsTwoCallbacksDrawPicturesTenAndSixteen()
    {
        var log = new List<string>();
        var pictures = new WindowPictures(new PartsWorld().World, new PieceBitmaps(new LoggedPictures(log)));
        Assert.Equal(0, pictures.DrawActionFirst(5, 6));
        Assert.Equal(0, pictures.DrawActionSecond(7, 8));
        Assert.Equal(["picture 10 5 6 0", "picture 16 7 8 0"], log);
    }
}
