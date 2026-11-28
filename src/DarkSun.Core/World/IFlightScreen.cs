namespace DarkSun.Core.World;

/// <summary>
/// What the flight of an object over the map needs of the screen: a scratch surface and two windows onto the same rectangle of the visible and the working page,
/// a frame drawn through them (the object's sprite put on the working page, the rectangle shown on the visible one and the working page put back), and the
/// presentation of the page.
/// </summary>
// orig: the surface calls of sub_89975: sub_1BFA8 (a 65 x 65 scratch surface), sub_1C02D (a sub-surface of page 0 and one of page 1), the corner setters
// sub_1DA3F / sub_1DA71 / sub_1DA58 / sub_1DA8A, the pixel copy sub_2D163, the actor sprite sub_30A0C (surface 1, x, y, slot, frame, mirror, actor), the
// release sub_2D205 and the presentation sub_284FD (1); the Presentation layer's FlightScreen is the implementation over GraphicsSurfaces and SurfaceCanvases
public interface IFlightScreen
{
    /// <summary>Presents the working page and releases the hold on the display.</summary>
    // orig: sub_284FD(1) (replaced by the host's present, docs/source-map/replaced.csv)
    void Present();

    /// <summary>
    /// Makes the scratch surface and the two windows, in that order; returns false when one cannot be made (what was made stays until <see cref="Close"/>).
    /// </summary>
    // orig: sub_1BFA8(0, 0, 0x40, 0x40), sub_1C02D(0, 0, 0, 0, 0) and sub_1C02D(1, 0, 0, 0, 0); each answer of -1 ends the flight
    bool Open();

    /// <summary>Shows one frame of the flight.</summary>
    void Frame(FlightFrame frame);

    /// <summary>Releases the scratch surface and the windows that were made.</summary>
    // orig: sub_2D205 of each handle that is not -1, the scratch surface first
    void Close();
}

/// <summary>One frame of a flight: the rectangle on the screen that changed and the object's sprite.</summary>
/// <param name="Left">the rectangle's left, in screen pixels</param>
/// <param name="Top">the rectangle's top</param>
/// <param name="Right">the rectangle's right (included)</param>
/// <param name="Bottom">the rectangle's bottom (included)</param>
/// <param name="Actor">the object's actor</param>
/// <param name="X">the sprite's left on the screen</param>
/// <param name="Y">the sprite's top on the screen</param>
/// <param name="Slot">the actor's bitmap cache slot (the word +0x0F of its record)</param>
/// <param name="BitmapFrame">the frame of the sprite (the byte +0x11)</param>
/// <param name="Mirrored">whether the sprite is drawn mirrored (the visible record's flag 0x80)</param>
public readonly record struct FlightFrame(int Left, int Top, int Right, int Bottom, int Actor, int X, int Y, int Slot, int BitmapFrame, bool Mirrored);

/// <summary>A screen that shows nothing.</summary>
// DIVERGENCE: the default of a world without a display
public sealed class NullFlightScreen : IFlightScreen
{
    public static NullFlightScreen Instance { get; } = new();

    public void Present()
    {
    }

    public bool Open() => true;

    public void Frame(FlightFrame frame)
    {
    }

    public void Close()
    {
    }
}
