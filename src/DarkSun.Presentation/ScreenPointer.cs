namespace DarkSun.Presentation;

/// <summary>Where the mouse is, for hover frames and the held item's icon.</summary>
public readonly record struct ScreenPointer(int X, int Y, bool Down)
{
    public static readonly ScreenPointer None = new(-1, -1, false);
}
