using DarkSun.Host.Sdl;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>Where the 320 x 200 picture lies in the window and how a window point maps back to a picture pixel, in every display mode (pure), and through SDL's event queue (a hidden window).</summary>
[Collection(SdlCollection.Name)]
public sealed class DisplayLayoutTests
{
    private static (int X, int Y, int Width, int Height) Layout(int width, int height, DisplayOptions options) => DisplayLayout.Destination(width, height, 320, 200, options);

    public static TheoryData<int, int, bool, int, bool, bool> Modes()
    {
        var data = new TheoryData<int, int, bool, int, bool, bool>();
        foreach (var (w, h) in new[] { (960, 600), (1920, 1080), (1280, 720), (800, 800), (641, 399), (2560, 1440), (320, 200), (200, 120) })
        {
            foreach (var aspect in new[] { false, true })
            {
                foreach (var integer in new[] { false, true })
                {
                    foreach (var scale in new[] { 0, 2, 4 })
                    {
                        data.Add(w, h, aspect, scale, integer, false);
                    }
                }
            }
        }
        return data;
    }

    [Fact]
    public void TheDefaultWindowIsFilledExactly()
    {
        Assert.Equal((0, 0, 960, 600), Layout(960, 600, DisplayOptions.Default));
        Assert.Equal((960, 600), DisplayLayout.OpeningSize(320, 200, DisplayOptions.Default));
    }

    [Fact]
    public void FitKeepsTheAspectAndCentresWithBars()
    {
        Assert.Equal((96, 0, 1728, 1080), Layout(1920, 1080, DisplayOptions.Default));
        Assert.Equal((0, 150, 800, 500), Layout(800, 800, DisplayOptions.Default));
    }

    [Fact]
    public void IntegerScalingUsesWholeFactors()
    {
        var integer = DisplayOptions.Default with { IntegerScaling = true };

        Assert.Equal((160, 40, 1600, 1000), Layout(1920, 1080, integer));
        Assert.Equal((159, 99, 960, 600), Layout(1279, 799, integer));
        // a window smaller than one picture still shows all of it (fractional)
        Assert.Equal((0, 20, 200, 125), Layout(200, 165, integer));
    }

    [Fact]
    public void AFixedScaleIsAtMostThatBigAndShrinksToTheWindow()
    {
        Assert.Equal((640, 340, 640, 400), Layout(1920, 1080, DisplayOptions.Default with { Scale = 2 }));
        Assert.Equal((0, 0, 640, 400), Layout(640, 400, DisplayOptions.Default with { Scale = 4 }));
        Assert.Equal((1280, 800), DisplayLayout.OpeningSize(320, 200, DisplayOptions.Default with { Scale = 4 }));
    }

    [Fact]
    public void TheFourByThreeAspectShowsTwoHundredRowsAsTwoHundredForty()
    {
        var aspect = DisplayOptions.Default with { AspectCorrect = true };

        Assert.Equal((240, 0, 1440, 1080), Layout(1920, 1080, aspect));
        Assert.Equal((960, 720), DisplayLayout.OpeningSize(320, 200, aspect with { Scale = 3 }));
        var (_, _, width, height) = Layout(1600, 1200, aspect);
        Assert.Equal(4 * height, 3 * width);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void EveryPictureCellIsHitAtItsCentreAndEveryWindowPointMapsInside(int windowWidth, int windowHeight, bool aspect, int scale, bool integer, bool linear)
    {
        var options = new DisplayOptions(false, scale, integer, linear, aspect);
        var dest = Layout(windowWidth, windowHeight, options);

        Assert.InRange(dest.X, 0, windowWidth);
        Assert.InRange(dest.Y, 0, windowHeight);
        Assert.True(dest.X + dest.Width <= windowWidth && dest.Y + dest.Height <= windowHeight);
        // 1. the middle of each picture pixel (as drawn) maps back to that pixel, when a pixel is at least two window pixels wide and high (a smaller one may hold no window pixel's middle)
        if (dest.Width >= 640 && dest.Height >= 400)
        {
            for (var gy = 0; gy < 200; gy++)
            {
                var wy = dest.Y + (int)Math.Floor((gy + 0.5) * dest.Height / 200);
                for (var gx = 0; gx < 320; gx++)
                {
                    var wx = dest.X + (int)Math.Floor((gx + 0.5) * dest.Width / 320);
                    Assert.Equal((gx, gy), DisplayLayout.ToSource(wx, wy, dest, 320, 200));
                }
            }
        }
        // 2. every window point, bars included, maps to a pixel inside the picture, and the mapping never goes backwards
        var lastX = 0;
        for (var wx = 0; wx < windowWidth; wx++)
        {
            var (gx, _) = DisplayLayout.ToSource(wx, dest.Y, dest, 320, 200);
            Assert.InRange(gx, lastX, 319);
            lastX = gx;
        }
        var lastY = 0;
        for (var wy = 0; wy < windowHeight; wy++)
        {
            var (_, gy) = DisplayLayout.ToSource(dest.X, wy, dest, 320, 200);
            Assert.InRange(gy, lastY, 199);
            lastY = gy;
        }
        // 3. the corners of the picture and the far bars
        Assert.Equal((0, 0), DisplayLayout.ToSource(dest.X, dest.Y, dest, 320, 200));
        var far = DisplayLayout.ToSource(dest.X + dest.Width - 1, dest.Y + dest.Height - 1, dest, 320, 200);
        Assert.True(far.X >= 319 - 320 / dest.Width && far.Y >= 199 - 200 / dest.Height, $"far corner {far}");           // the last picture pixel, or the one before it when the picture is shown smaller than it is
        Assert.Equal(dest.Width >= 320 ? 319 : far.X, far.X);
        Assert.Equal((0, 0), DisplayLayout.ToSource(-50, -50, dest, 320, 200));
        Assert.Equal((319, 199), DisplayLayout.ToSource(windowWidth + 50, windowHeight + 50, dest, 320, 200));
    }

    private static void Drain()
    {
        // the window events SDL queued itself (a resize, a show) come first
        while (SDL_PollEvent(out _))
        {
        }
    }

    private static bool Video()
    {
        try
        {
            return SDL_Init(InitVideo);
        }
        catch (DllNotFoundException)
        {
            return false; // no SDL3 library on this machine
        }
    }

    /// <summary>Pushes a mouse event at a window point through SDL's queue, as the system's events travel, and reads it back.</summary>
    private static (int X, int Y) Through(uint type, int windowX, int windowY)
    {
        var e = new SdlEvent();
        if (type == EventMouseMotion)
        {
            e.Motion = new SdlMouseMotionEvent { Type = type, X = windowX, Y = windowY };
        }
        else
        {
            e.Button = new SdlMouseButtonEvent { Type = type, Button = ButtonLeft, X = windowX, Y = windowY };
        }
        Drain();
        Assert.True(SDL_PushEvent(ref e));
        Assert.True(SDL_PollEvent(out var read));
        Assert.Equal(type, read.Type);
        // the filter writes whole picture pixels into the event's float fields
        return type == EventMouseMotion ? ((int)read.Motion.X, (int)read.Motion.Y) : ((int)read.Button.X, (int)read.Button.Y);
    }

    [Theory]
    [InlineData(1920, 1080, false, 0, false)]
    [InlineData(1920, 1080, true, 0, false)]
    [InlineData(1920, 1080, false, 0, true)]
    [InlineData(1000, 1000, true, 3, true)]
    [InlineData(960, 600, false, 0, false)]
    public void TheMouseReachesTheGameInPictureCoordinatesWhateverTheWindowShowsThroughTheEventQueue(int windowWidth, int windowHeight, bool aspect, int scale, bool integer)
    {
        if (!Video())
        {
            return;
        }
        try
        {
            var options = new DisplayOptions(false, scale, integer, false, aspect);
            using var display = new SdlDisplay(320, 200, false, options);
            SDL_SetWindowSize(display.Window, windowWidth, windowHeight);
            display.Show(new uint[320 * 200]);
            SDL_GetWindowSize(display.Window, out var actualWidth, out var actualHeight);
            var dest = DisplayLayout.Destination(actualWidth, actualHeight, 320, 200, options);

            foreach (var (gx, gy) in new[] { (0, 0), (1, 1), (160, 100), (319, 199), (57, 143), (300, 7) })
            {
                var wx = dest.X + (int)Math.Floor((gx + 0.5) * dest.Width / 320);
                var wy = dest.Y + (int)Math.Floor((gy + 0.5) * dest.Height / 200);
                Assert.Equal((gx, gy), Through(EventMouseMotion, wx, wy));
                Assert.Equal((gx, gy), Through(EventMouseButtonDown, wx, wy));
                Assert.Equal((gx, gy), Through(EventMouseButtonUp, wx, wy));
            }
            // the bars: the nearest edge of the picture
            Assert.Equal((0, 0), Through(EventMouseMotion, 0, 0));
            Assert.Equal((319, 199), Through(EventMouseMotion, actualWidth - 1, actualHeight - 1));
        }
        finally
        {
            SDL_Quit();
        }
    }

    [Fact]
    public void AltEnterIsTakenByTheDisplayAndPlainEnterReachesTheGame()
    {
        if (!Video())
        {
            return;
        }
        try
        {
            using var display = new SdlDisplay(320, 200, false);
            // SDL_SCANCODE_RETURN is 40
            var alt = new SdlEvent { Keyboard = new SdlKeyboardEvent { Type = EventKeyDown, Down = 1, Scancode = 40, Key = SdlKeyReturn, Mod = 0x0100 } };
            var plain = new SdlEvent { Keyboard = new SdlKeyboardEvent { Type = EventKeyDown, Down = 1, Scancode = 40, Key = SdlKeyReturn, Mod = 0 } };

            Drain();
            Assert.False(SDL_PushEvent(ref alt));          // filtered: it never reaches the queue
            Assert.False(SDL_PollEvent(out _));
            Assert.True(SDL_PushEvent(ref plain));
            Assert.True(SDL_PollEvent(out var read));
            Assert.Equal(SdlKeyReturn, read.Keyboard.Symbol);
        }
        finally
        {
            SDL_Quit();
        }
    }
}
