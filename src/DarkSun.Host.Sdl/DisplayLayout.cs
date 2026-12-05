namespace DarkSun.Host.Sdl;

/// <summary>How the picture is shown in the window (the launcher's display settings).</summary>
/// <param name="Fullscreen">a borderless window at the desktop's size</param>
/// <param name="Scale">0 = fit the window; N = at most N times the picture's size (smaller when the window cannot hold it)</param>
/// <param name="IntegerScaling">whole-number scale factors only (when the window holds at least one picture)</param>
/// <param name="Linear">linear filtering when the picture is enlarged (else nearest, hard pixels)</param>
/// <param name="AspectCorrect">the original's 4:3 pixel aspect: the 320 x 200 picture is shown as 320 x 240 (non-square pixels); off = square pixels</param>
// DIVERGENCE: not in the original (DOS mode 13h fills the monitor; the 4:3 shape and the pixel stretch were the monitor's)
internal readonly record struct DisplayOptions(bool Fullscreen, int Scale, bool IntegerScaling, bool Linear, bool AspectCorrect)
{
    /// <summary>Today's behaviour: a resizable window opening at 3 times the picture, the picture fitted to it with square pixels and hard edges.</summary>
    public static DisplayOptions Default => new(false, 0, false, false, false);

    /// <summary>The scale a fitted window (<see cref="Scale"/> 0) opens at instead of 3 (0 = 3); the launcher opens at its picture's own size and still fits the window.</summary>
    public int OpeningScaleOverride { get; init; }

    /// <summary>The scale factor the window opens at: the chosen one, else the override, else 3.</summary>
    public int OpeningScale => Scale > 0 ? Scale : OpeningScaleOverride > 0 ? OpeningScaleOverride : 3;
}

/// <summary>Where the picture lies in the window and how a window point maps back to a picture pixel (pure, no SDL).</summary>
internal static class DisplayLayout
{
    /// <summary>The rectangle of the window (a pixel offset and size) the picture is drawn into, centred, the rest of the window black.</summary>
    public static (int X, int Y, int Width, int Height) Destination(int windowWidth, int windowHeight, int sourceWidth, int sourceHeight, DisplayOptions options)
    {
        if (windowWidth <= 0 || windowHeight <= 0 || sourceWidth <= 0 || sourceHeight <= 0)
        {
            return (0, 0, Math.Max(1, windowWidth), Math.Max(1, windowHeight));
        }
        var shownHeight = options.AspectCorrect ? sourceHeight * 6.0 / 5.0 : sourceHeight;
        var factor = Math.Min(windowWidth / (double)sourceWidth, windowHeight / shownHeight);
        if (options.Scale > 0)
        {
            factor = Math.Min(factor, options.Scale);
        }
        if (options.IntegerScaling && factor >= 1)
        {
            factor = Math.Floor(factor + 1e-9);
        }
        var width = Math.Clamp((int)Math.Round(sourceWidth * factor), 1, windowWidth);
        var height = Math.Clamp((int)Math.Round(shownHeight * factor), 1, windowHeight);
        return ((windowWidth - width) / 2, (windowHeight - height) / 2, width, height);
    }

    /// <summary>
    /// The picture pixel under a window point. A point in the black bars maps to the nearest edge pixel (the game gets a position inside the screen, as the DOS mouse driver's limits give).
    /// </summary>
    public static (int X, int Y) ToSource(int windowX, int windowY, (int X, int Y, int Width, int Height) destination, int sourceWidth, int sourceHeight)
    {
        var x = (int)Math.Floor((windowX - destination.X) * (double)sourceWidth / destination.Width);
        var y = (int)Math.Floor((windowY - destination.Y) * (double)sourceHeight / destination.Height);
        return (Math.Clamp(x, 0, sourceWidth - 1), Math.Clamp(y, 0, sourceHeight - 1));
    }

    /// <summary>The window size a window opens with: the opening scale times the picture, with the aspect shape.</summary>
    public static (int Width, int Height) OpeningSize(int sourceWidth, int sourceHeight, DisplayOptions options)
    {
        var scale = options.OpeningScale;
        var height = options.AspectCorrect ? sourceHeight * 6 / 5 : sourceHeight;
        return (sourceWidth * scale, height * scale);
    }
}
