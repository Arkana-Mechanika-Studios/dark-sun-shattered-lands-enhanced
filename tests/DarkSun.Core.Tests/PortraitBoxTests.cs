using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>The portrait box of the inventory and creation windows (sub_70F54 exe 0x67964), worked out by hand from the disassembly. The original has no captured case for it.</summary>
public sealed class PortraitBoxTests
{
    private sealed class Picture(int index, int width, int height, List<string> log) : IPieceBitmap
    {
        public int Width(int frame) => width;

        public int Height(int frame) => height;

        public void Draw(int x, int y, int frame) => log.Add($"draw {index} {x},{y} frame {frame}");

        public void DrawClipped(int x, int y, int frame, int left, int top, int right, int bottom) =>
            log.Add($"clipped {index} {x},{y} frame {frame} in {left},{top},{right},{bottom}");
    }

    private sealed class Source(List<string> log, int width, int height) : IPieceBitmapSource
    {
        public IPieceBitmap? Read(int index)
        {
            log.Add($"read {index}");
            return new Picture(index, width, height, log);
        }
    }

    private sealed class NoSource(List<string> log) : IPieceBitmapSource
    {
        public IPieceBitmap? Read(int index)
        {
            log.Add($"read {index}");
            return null;
        }
    }

    private static byte[] Record(ushort picture)
    {
        var record = new byte[58];
        record[0x18] = (byte)picture;
        record[0x19] = (byte)(picture >> 8);
        return record;
    }

    private static List<string> Run(int width, int height, ushort picture = 5, int x = 100, int y = 40)
    {
        var log = new List<string>();
        new PortraitBox(new PieceBitmaps(new Source(log, width, height))).Draw(Record(picture), x, y);
        return log;
    }

    [Fact]
    public void ThePictureIsThePieceAtThePictureWordPlusThirtyTwo()
    {
        Assert.Equal(37, PortraitBox.PieceIndex(Record(5)));
        Assert.Equal("read 37", Run(30, 30)[0]);
        Assert.Equal("read 45", Run(30, 30, picture: 13)[0]);
    }

    [Fact]
    public void ASmallPictureIsCentredAcrossTheBoxAndStandsOnItsBottom()
    {
        // box (101, 41)-(130, 70); 20 wide: 100 + (30 - 20) / 2 + 1 = 106; 24 high: 40 + 31 - 24 = 47
        Assert.Equal(["read 37", "draw 37 106,47 frame 0"], Run(20, 24));
    }

    [Fact]
    public void AnOddMarginTruncatesTowardsZero()
    {
        // 25 wide: (30 - 25) / 2 = 2, not 3; 21 high: y + 31 - 21 = 50
        Assert.Equal("draw 37 103,50 frame 0", Run(25, 21)[1]);
        Assert.Equal("draw 37 104,50 frame 0", Run(24, 21)[1]);
        // 35 wide: (30 - 35) / 2 = -2, not -3
        Assert.Equal("clipped 37 99,41 frame 0 in 101,41,130,70", Run(35, 30)[1]);
    }

    [Fact]
    public void APictureThirtyOrLessInBothDirectionsIsDrawnOnTheScreen()
    {
        Assert.Equal(["read 37", "draw 37 101,41 frame 0"], Run(30, 30));
    }

    [Fact]
    public void AWiderOrHigherPictureIsDrawnThroughASubSurfaceOfTheBox()
    {
        // 40 wide: (30 - 40) / 2 = -5, so it starts at 96; 30 high stands at y + 1
        Assert.Equal(["read 37", "clipped 37 96,41 frame 0 in 101,41,130,70"], Run(40, 30));
        // 20 wide and 31 high: x 106, y 40 + 31 - 31 = 40
        Assert.Equal(["read 37", "clipped 37 106,40 frame 0 in 101,41,130,70"], Run(20, 31));
    }

    [Fact]
    public void APictureMoreThanThirtyTwoHighStartsAtTheTopOfTheBox()
    {
        Assert.Equal("clipped 37 106,41 frame 0 in 101,41,130,70", Run(20, 33)[1]);
        // 32 high is not "more than 32": y + 31 - 32
        Assert.Equal("clipped 37 106,39 frame 0 in 101,41,130,70", Run(20, 32)[1]);
    }

    [Fact]
    public void APictureThatCannotBeLoadedDrawsNothing()
    {
        var log = new List<string>();
        new PortraitBox(new PieceBitmaps(new NoSource(log))).Draw(Record(5), 0, 0);
        Assert.Equal(["read 37"], log);
        // a picture word that puts the index past the table: the source is not asked
        new PortraitBox(new PieceBitmaps(new NoSource(log))).Draw(Record(100), 0, 0);
        Assert.Equal(["read 37"], log);
    }
}
