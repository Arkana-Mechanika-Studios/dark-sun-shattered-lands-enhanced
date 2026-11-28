using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>The load and save dialog's paint callback (sub_7CDFD, matched C): picture 0x11 at the window's corner.</summary>
public sealed class SaveDialogPaintTests
{
    [Fact]
    public void ThePaintDrawsPictureSeventeenAtTheWindowsCornerAndAnswersZero()
    {
        var log = new List<string>();
        var paint = new SaveDialogPaint(new PieceBitmaps(new LoggedPictures(log)));

        Assert.Equal(0, paint.Paint(80, 33));

        Assert.Equal(["picture 17 80 33 0"], log);
    }

    [Fact]
    public void ANegativeCornerIsPassedOn()
    {
        var log = new List<string>();

        new SaveDialogPaint(new PieceBitmaps(new LoggedPictures(log))).Paint(-4, -9);

        Assert.Equal(["picture 17 -4 -9 0"], log);
    }
}
