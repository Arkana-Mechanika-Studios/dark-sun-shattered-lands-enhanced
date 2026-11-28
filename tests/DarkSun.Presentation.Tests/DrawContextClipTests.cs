using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Tests;

/// <summary>
/// The drawing context's initialiser and clip list transfers (sub_3E86B, sub_3E8C5, sub_3E8E7, sub_3E94B, sub_3E983, matched C). Expectations are worked out
/// from the C; no original case captured them.
/// </summary>
public sealed class DrawContextClipTests
{
    private static (DrawContext Context, GraphicsSurfaces Surfaces) Create(bool screen = true)
    {
        var surfaces = new GraphicsSurfaces(0x100, 0x400);
        if (screen)
        {
            surfaces.SetRight(0, 319);
            surfaces.SetBottom(0, 199);
        }
        return (new DrawContext(surfaces), surfaces);
    }

    private static GuiRegion Region(params GuiRectangle[] rectangles)
    {
        var region = new GuiRegion();
        foreach (var rectangle in rectangles)
        {
            region.Add(rectangle);
        }
        return region;
    }

    [Fact]
    public void InitialisingMakesATwoByTwoSubSurfaceOfPageZeroAndResetsTheCells()
    {
        var (context, surfaces) = Create();
        context.SetPending(image: 5, surface: 1, flag: 1);
        context.SetOrigin(30, 40);
        context.ClipRegion.Add(new GuiRectangle(1, 2, 3, 4));
        context.ClipRegion.Bounds = new GuiRectangle(9, 9, 9, 9);
        var font = new UiFont(new byte[0x300]);

        Assert.Equal(0, context.Initialise(font));

        Assert.Equal(2, context.DrawSurface);                              // the first free slot after the two screen pages
        Assert.True(surfaces.IsAllocated(2));
        Assert.Equal((0, 0, 1, 1), (surfaces.Left(2), surfaces.Top(2), surfaces.Right(2), surfaces.Bottom(2)));
        Assert.Equal(0, surfaces.Root((ushort)context.DrawSurface));       // it shares page 0 pixels
        Assert.Equal((short)0, context.ShownImage);
        Assert.Equal((short)0, context.PendingImage);
        Assert.Same(font, context.ActiveFont);
        Assert.Equal(0, context.ClipRegion.Count);
        Assert.Equal(default, context.ClipRegion.Bounds);
        Assert.Equal((0, 0), (context.OriginX, context.OriginY));
    }

    [Fact]
    public void InitialisingLeavesThePendingCopyAndFlagAlone()
    {
        var (context, _) = Create();
        context.SetPending(image: 1, surface: 0, flag: 7);
        context.Initialise(null);
        Assert.Equal((short)1, context.PendingImageCopy);
        Assert.Equal((short)7, context.PendingFlag);
        Assert.Null(context.ActiveFont);
    }

    [Fact]
    public void AFailedSurfaceCreationAnswersMinusOneAndTouchesNothingElse()
    {
        var (context, _) = Create(screen: false);                           // page 0 is too small to hold the corner (1, 1)
        context.SetOrigin(30, 40);
        context.ClipRegion.Add(new GuiRectangle(1, 2, 3, 4));

        Assert.Equal(-1, context.Initialise(new UiFont(new byte[0x300])));

        Assert.Equal((short)-1, context.DrawSurface);
        Assert.Null(context.ActiveFont);
        Assert.Equal(1, context.ClipRegion.Count);
        Assert.Equal((30, 40), (context.OriginX, context.OriginY));
    }

    [Fact]
    public void LoadingTheClipListCopiesTheCallersRegionIn()
    {
        var (context, _) = Create();
        var list = Region(new GuiRectangle(1, 2, 3, 4), new GuiRectangle(5, 6, 7, 8));
        list.Bounds = new GuiRectangle(1, 2, 7, 8);

        Assert.Equal(0, context.LoadClip(list));

        Assert.Equal(2, context.ClipRegion.Count);
        Assert.Equal(new GuiRectangle(5, 6, 7, 8), context.ClipRegion[1]);
        Assert.Equal(new GuiRectangle(1, 2, 7, 8), context.ClipRegion.Bounds);
        list.Add(new GuiRectangle(9, 9, 9, 9));
        Assert.Equal(2, context.ClipRegion.Count);                         // a copy, not an alias
    }

    [Fact]
    public void StoringTheClipListCopiesItOutAndAMissingRegionChangesNothing()
    {
        var (context, _) = Create();
        context.ClipRegion.Add(new GuiRectangle(1, 2, 3, 4));
        var list = Region(new GuiRectangle(9, 9, 9, 9), new GuiRectangle(8, 8, 8, 8));

        Assert.Equal(0, context.StoreClip(list));
        Assert.Equal(1, list.Count);
        Assert.Equal(new GuiRectangle(1, 2, 3, 4), list[0]);

        Assert.Equal(0, context.StoreClip(null));
        Assert.Equal(0, context.LoadClip(null));
        Assert.Equal(1, context.ClipRegion.Count);
    }

    [Fact]
    public void SavingTheContextKeepsTheClipListAndTheOriginInTheRecord()
    {
        var (context, _) = Create();
        context.ClipRegion.Add(new GuiRectangle(10, 20, 30, 40));
        context.SetOrigin(-5, 70);
        var saved = new SavedDrawContext();

        Assert.Equal(0, context.Save(saved));

        Assert.Equal(1, saved.Clip.Count);
        Assert.Equal(new GuiRectangle(10, 20, 30, 40), saved.Clip[0]);
        Assert.Equal((-5, 70), (saved.OriginX, saved.OriginY));
    }

    [Fact]
    public void RestoringTheContextTakesTheClipListAndTheOriginFromTheRecord()
    {
        var (context, _) = Create();
        context.SetOrigin(1, 1);
        context.ClipRegion.Add(new GuiRectangle(1, 1, 1, 1));
        var saved = new SavedDrawContext { OriginX = 12, OriginY = -3 };
        saved.Clip.Add(new GuiRectangle(2, 2, 6, 6));
        saved.Clip.Add(new GuiRectangle(7, 7, 9, 9));

        Assert.Equal(0, context.Restore(saved));

        Assert.Equal(2, context.ClipRegion.Count);
        Assert.Equal(new GuiRectangle(7, 7, 9, 9), context.ClipRegion[1]);
        Assert.Equal((12, -3), (context.OriginX, context.OriginY));
    }

    [Fact]
    public void ARoundTripRestoresWhatWasSaved()
    {
        var (context, _) = Create();
        context.ClipRegion.Add(new GuiRectangle(10, 20, 30, 40));
        context.SetOrigin(8, 9);
        var saved = new SavedDrawContext();
        context.Save(saved);

        context.ClipRegion.Clear();
        context.SetOrigin(0, 0);
        context.Restore(saved);

        Assert.Equal(new GuiRectangle(10, 20, 30, 40), context.ClipRegion[0]);
        Assert.Equal((8, 9), (context.OriginX, context.OriginY));
    }

    [Fact]
    public void SavingOrRestoringWithoutARecordThrows()
    {
        var (context, _) = Create();
        Assert.Throws<ArgumentNullException>(() => context.Save(null!));
        Assert.Throws<ArgumentNullException>(() => context.Restore(null!));
    }
}
