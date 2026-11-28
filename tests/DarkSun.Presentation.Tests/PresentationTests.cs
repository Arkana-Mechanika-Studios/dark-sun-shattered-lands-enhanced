using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.World;

namespace DarkSun.Presentation.Tests;

public sealed class PresentationTests
{
    [Fact]
    public void CanvasesDrawCoveredPixelsOnlyMirroredAndClipped()
    {
        var image = new IndexedImage(2, 1);
        image.Draw(new BitmapSpan(0, 0, [7]));                  // pixel (1, 0) stays uncovered
        var canvas = new IndexedCanvas(3, 1);
        canvas.Draw(image, 0, 0, mirrored: true);              // the covered pixel lands at x = 1
        canvas.Draw(image, 2, 0, mirrored: false);             // the second pixel would fall off the canvas
        Assert.Equal([false, true, true], canvas.Covered);
        Assert.Equal([0, 7, 7], canvas.Pixels);
    }

    [Fact]
    public void CanvasColoursExpandSixBitValues()
    {
        var bytes = new byte[Palette.Size];
        bytes[21] = 63;                                        // colour 7: red 63
        var canvas = new IndexedCanvas(2, 1);
        var image = new IndexedImage(1, 1);
        image.Draw(new BitmapSpan(0, 0, [7]));
        canvas.Draw(image, 0, 0, mirrored: false);
        Assert.Equal([0xFFFF0000u, 0u], canvas.ToArgb(Palette.Read(bytes)));
        Assert.Equal((0, 0x82, 0x7D), (IndexedCanvas.Expand(0), IndexedCanvas.Expand(32), IndexedCanvas.Expand(31)));
    }

    /// <summary>The player's region 2 (only read) composes into a fully covered 2048 x 1568 canvas.</summary>
    [Fact]
    public void AnInstalledRegionComposes()
    {
        if (GameDirectory.Locate() is not { } folder || !File.Exists(Path.Combine(folder, "RGN02.GFF")))
        {
            return;
        }
        GffArchive Open(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, name)));
        var scene = RegionScene.Compose(Open("RGN02.GFF"), Open("GPLDATA.GFF"), Open("SEGOBJEX.GFF"));
        Assert.Equal(2, scene.Region.Id);
        Assert.Equal((RegionGrid.Width * 16, RegionGrid.Height * 16), (scene.Canvas.Width, scene.Canvas.Height));
        Assert.All(scene.Canvas.Covered, Assert.True);
    }
}
