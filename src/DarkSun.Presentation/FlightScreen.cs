using DarkSun.Content.Graphics;
using DarkSun.Core.World;

namespace DarkSun.Presentation;

/// <summary>
/// The screen of an object's flight over the map: the object's sprite is drawn on the working page (page 1) inside a changed rectangle, the rectangle is copied to the visible
/// page (page 0), and the working page gets back what was under the sprite from a scratch surface.
/// </summary>
/// <param name="surfaces">the surface table the scratch surface and the windows are made in</param>
/// <param name="canvases">the pixels behind the surfaces (the visible page 0 and the working page 1 attached)</param>
/// <param name="sprite">the picture of an actor at a frame (<see cref="WorldRenderer.Sprite"/>)</param>
/// <param name="present">the host's presentation of the working page</param>
// orig: the surface part of sub_89975 (ObjectFlight): sub_1BFA8, sub_1C02D, sub_1DA3F / sub_1DA71 / sub_1DA58 / sub_1DA8A, sub_2D163, the sprite blit sub_30A0C and
// sub_2D205 (GraphicsSurfaces, SurfaceCanvases); sub_284FD (1) is the host's; tests: FlightScreenTests
public sealed class FlightScreen(GraphicsSurfaces surfaces, SurfaceCanvases canvases, Func<int, int, IndexedImage?> sprite, Action present) : IFlightScreen
{
    private const short None = -1;
    private const short ScratchSize = 0x40;
    private const short WorkingPage = 1;
    private const ushort VisiblePage = 0;

    private short _scratch = None;
    private short _visible = None;
    private short _working = None;

    /// <summary>The scratch surface (the word at bp-24h of the flight), or -1.</summary>
    public short Scratch => _scratch;

    /// <summary>The window onto the visible page, or -1.</summary>
    public short Visible => _visible;

    /// <summary>The window onto the working page, or -1.</summary>
    public short Working => _working;

    /// <inheritdoc />
    public void Present() => present();

    /// <inheritdoc />
    // C: the corners of a window are 0, 0, 0, 0 at first, inside any parent that holds the pixel (0, 0); a failure leaves the handles made so far to the release
    public bool Open()
    {
        _scratch = (short)surfaces.Create(0, 0, ScratchSize, ScratchSize);
        if (_scratch == None)
        {
            return false;
        }
        _visible = (short)surfaces.CreateSub(VisiblePage, 0, 0, 0, 0);
        if (_visible == None)
        {
            return false;
        }
        _working = (short)surfaces.CreateSub((ushort)WorkingPage, 0, 0, 0, 0);
        return _working != None;
    }

    /// <inheritdoc />
    // orig: the rectangle goes to the visible page's window and then the working page's (left, top, right, bottom each); the working window is copied to the scratch surface;
    // the sprite is drawn on page 1 (sub_30A0C) at the object's place less the view; the working window is copied to the visible one, and the scratch surface back onto the working one
    // DIVERGENCE: the sprite is the actor's picture at the frame (the bitmap cache slot of sub_30A0C is not used)
    public void Frame(FlightFrame frame)
    {
        foreach (var window in new[] { (ushort)_visible, (ushort)_working })
        {
            surfaces.SetLeft(window, (short)frame.Left);
            surfaces.SetTop(window, (short)frame.Top);
            surfaces.SetRight(window, (short)frame.Right);
            surfaces.SetBottom(window, (short)frame.Bottom);
        }
        canvases.Copy(_working, _scratch);
        canvases.DrawChecked(WorkingPage, frame.X, frame.Y, sprite(frame.Actor, frame.BitmapFrame), frame.Mirrored);
        canvases.Copy(_working, _visible);
        canvases.Copy(_scratch, _working);
    }

    /// <inheritdoc />
    public void Close()
    {
        foreach (var handle in new[] { _scratch, _visible, _working })
        {
            if (handle != None)
            {
                surfaces.Release(handle);
            }
        }
        (_scratch, _visible, _working) = (None, None, None);
    }
}
