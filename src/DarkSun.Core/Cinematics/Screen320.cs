namespace DarkSun.Core.Cinematics;

/// <summary>The VGA mode 13h screen the movie, transition, GUI and world code draw on: 320 by 200, the last column and row are 0x13F and 0xC7.</summary>
public static class Screen320
{
    /// <summary>The screen's width in pixels.</summary>
    // orig: the screen width the effects clamp to
    public const int Width = 0x140;

    /// <summary>The screen's height in pixels.</summary>
    public const int Height = 0xC8;

    /// <summary>The last column.</summary>
    public const int LastColumn = 0x13F;

    /// <summary>The last row.</summary>
    public const int LastRow = 0xC7;
}
