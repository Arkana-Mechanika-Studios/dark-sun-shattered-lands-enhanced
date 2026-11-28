using DarkSun.Content.Graphics;
using DarkSun.Core.World;

namespace DarkSun.Presentation.Tests;

/// <summary>
/// The screen of an object's flight (the surface part of sub_89975 exe 0x81ED5): the scratch surface, the two windows, the frame drawn through them. Expectations are worked out by hand
/// from the symbolic assembly; the original has no captured case.
/// </summary>
public sealed class FlightScreenTests
{
    private sealed class Rig
    {
        public GraphicsSurfaces Surfaces { get; } = new(0x100, 0x4000);
        public SurfaceCanvases Canvases { get; }
        public IndexedCanvas Visible { get; } = new(320, 200);
        public IndexedCanvas Working { get; } = new(320, 200);
        public FlightScreen Screen { get; }
        public int Presented { get; private set; }

        public Rig(IndexedImage? sprite = null)
        {
            foreach (ushort page in new ushort[] { 0, 1 })
            {
                Surfaces.SetLeft(page, 0);
                Surfaces.SetTop(page, 0);
                Surfaces.SetRight(page, 319);
                Surfaces.SetBottom(page, 199);
            }
            Canvases = new SurfaceCanvases(Surfaces);
            Canvases.Attach(0, Visible);
            Canvases.Attach(1, Working);
            Screen = new FlightScreen(Surfaces, Canvases, (_, _) => sprite, () => Presented++);
        }

        public int Allocated => Enumerable.Range(0, GraphicsSurfaces.SlotCount).Count(k => Surfaces.IsAllocated((ushort)k));
    }

    private static IndexedImage Sprite(int width, int height, byte colour)
    {
        var image = new IndexedImage(width, height);
        Array.Fill(image.Pixels, colour);
        Array.Fill(image.Covered, true);
        return image;
    }

    [Fact]
    public void OpenMakesTheScratchSurfaceOf65By65AndAWindowOntoEachPage()
    {
        var rig = new Rig();
        var before = rig.Allocated;

        Assert.True(rig.Screen.Open());

        var scratch = (ushort)rig.Screen.Scratch;
        Assert.Equal((0, 0, 0x40, 0x40), (rig.Surfaces.Left(scratch), rig.Surfaces.Top(scratch), rig.Surfaces.Right(scratch), rig.Surfaces.Bottom(scratch)));
        Assert.Equal(before + 3, rig.Allocated);
        Assert.Equal(0, rig.Surfaces.Root((ushort)rig.Screen.Visible));
        Assert.Equal(1, rig.Surfaces.Root((ushort)rig.Screen.Working));
    }

    [Fact]
    public void CloseReleasesWhatWasMadeAndMayBeRepeated()
    {
        var rig = new Rig();
        var before = rig.Allocated;
        rig.Screen.Open();

        rig.Screen.Close();
        rig.Screen.Close();

        Assert.Equal(before, rig.Allocated);
        Assert.Equal((-1, -1, -1), (rig.Screen.Scratch, rig.Screen.Visible, rig.Screen.Working));
    }

    [Fact]
    public void AnOpenThatFailsPartwayLeavesWhatWasMadeForTheClose()
    {
        // the arena holds the scratch surface and no more slots: fill the table so the first window cannot be made
        var rig = new Rig();
        var made = new List<ushort>();
        for (var k = 0; k < GraphicsSurfaces.SlotCount; k++)
        {
            var handle = rig.Surfaces.CreateSub(0, 0, 0, 0, 0);
            if (handle == 0xFFFF)
            {
                break;
            }
            made.Add(handle);
        }
        rig.Surfaces.Release((short)made[^1]);              // one slot is left: the scratch surface takes it

        Assert.False(rig.Screen.Open());
        Assert.NotEqual(-1, rig.Screen.Scratch);
        Assert.Equal((-1, -1), (rig.Screen.Visible, rig.Screen.Working));
        rig.Screen.Close();
        Assert.Equal(-1, rig.Screen.Scratch);
    }

    [Fact]
    public void AFrameDrawsTheSpriteOnTheWorkingPageShowsTheRectangleOnTheVisibleOneAndPutsTheWorkingPageBack()
    {
        var rig = new Rig(Sprite(6, 4, 0x77));
        for (var k = 0; k < rig.Working.Pixels.Length; k++)
        {
            rig.Working.Pixels[k] = (byte)(1 + k % 200);
            rig.Working.Covered[k] = true;
        }
        var background = rig.Working.Pixels.ToArray();
        rig.Screen.Open();

        // the rectangle (20, 30)-(40, 50); the sprite at (25, 33)
        rig.Screen.Frame(new FlightFrame(20, 30, 40, 50, 5, 25, 33, 7, 3, false));

        // the visible page shows the rectangle with the sprite in it, only there
        Assert.Equal(0x77, rig.Visible.Pixels[33 * 320 + 25]);
        Assert.Equal(0x77, rig.Visible.Pixels[36 * 320 + 30]);
        Assert.Equal(background[33 * 320 + 31], rig.Visible.Pixels[33 * 320 + 31]);       // right of the sprite, inside the rectangle
        Assert.Equal(background[30 * 320 + 20], rig.Visible.Pixels[30 * 320 + 20]);       // the rectangle's corner
        Assert.Equal(0, rig.Visible.Pixels[29 * 320 + 20]);                               // outside it nothing was shown
        Assert.Equal(0, rig.Visible.Pixels[30 * 320 + 41]);
        // the working page has its own pixels back
        Assert.Equal(background, rig.Working.Pixels);
    }

    [Fact]
    public void AMirroredSpriteIsDrawnMirrored()
    {
        var sprite = new IndexedImage(2, 1);
        sprite.Pixels[0] = 0x11;
        sprite.Pixels[1] = 0x22;
        Array.Fill(sprite.Covered, true);
        var plain = new Rig(sprite);
        plain.Screen.Open();
        plain.Screen.Frame(new FlightFrame(0, 0, 9, 9, 5, 4, 2, 0, 0, false));
        var mirrored = new Rig(sprite);
        mirrored.Screen.Open();
        mirrored.Screen.Frame(new FlightFrame(0, 0, 9, 9, 5, 4, 2, 0, 0, true));

        Assert.Equal((0x11, 0x22), (plain.Visible.Pixels[2 * 320 + 4], plain.Visible.Pixels[2 * 320 + 5]));
        Assert.Equal((0x22, 0x11), (mirrored.Visible.Pixels[2 * 320 + 4], mirrored.Visible.Pixels[2 * 320 + 5]));
    }

    [Fact]
    public void ASpriteThatIsMissingLeavesTheRectangleAsItWas()
    {
        var rig = new Rig();
        for (var k = 0; k < rig.Working.Pixels.Length; k++)
        {
            rig.Working.Pixels[k] = (byte)(1 + k % 200);
        }
        rig.Screen.Open();

        rig.Screen.Frame(new FlightFrame(10, 10, 19, 19, 5, 12, 12, 0, 0, false));

        Assert.Equal(rig.Working.Pixels[10 * 320 + 10], rig.Visible.Pixels[10 * 320 + 10]);
    }

    [Fact]
    public void PresentIsTheHostsPresentation()
    {
        var rig = new Rig();
        rig.Screen.Present();
        rig.Screen.Present();
        Assert.Equal(2, rig.Presented);
    }
}
