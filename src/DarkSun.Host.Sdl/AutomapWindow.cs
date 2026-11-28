using DarkSun.Core.Frontend;
using DarkSun.Core.World.Regions;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The automap on the world window: the map picture of the region over the frozen world with a dot per creature, the mouse and the keys that reach its
/// callback. The window is the Core's <see cref="Automap"/>; this is its screen and mouse.
/// </summary>
// orig: sub_86094 exe 0x7E204 draws BMP 10003 (the frame) at (27, 10), BMP 0x4E98 + region (the map, 11 map pixels to the pixel) at (67, 30) and a pixel
// per creature (sub_1C2F4, colour 0xF for the party, 0xF0 for the others); its control 0x833 answers a click (sub_86239), Escape, Enter and Space close it
// (sub_86020)
// DIVERGENCE: the map is drawn on the GUI session's page (Paint) only; the indexed-canvas drawing is retired with the world window's own canvas.
// C: the opener is the HUD's key 'o' (sub_79E43, HudCallbacks.Main.cs); the world window's own key handler takes 'o' too when no interface is there
internal sealed class AutomapWindow : IAutomapHost
{
    private const int FrameBitmap = 10003;
    private const int FrameLeft = 27;
    private const int FrameTop = 10;
    private const int MapBitmapBase = 0x4E98;
    private const int MapLeft = 0x43;
    private const int MapTop = 0x1E;
    private const byte PartyColour = 0x0F;
    private const byte OtherColour = 0xF0;

    private const short MapControl = 0x833;

    private readonly GameSession _session;
    private IReadOnlyList<AutomapMarker>? _markers;
    private int _region;
    private (int X, int Y) _mouse;

    public AutomapWindow(GuiArt art, GameSession session)
    {
        _ = art;
        _session = session;
        session.World.Automap.Host = this;
    }

    /// <summary>The map is open: it takes the input and is drawn over the world.</summary>
    public bool Active => _session.World.Automap.IsOpen;

    /// <summary>What the last input did.</summary>
    public string Status { get; private set; } = "";

    /// <summary>Opens the map.</summary>
    public void Open()
    {
        _session.Guard("automap", _session.World.Automap.Open);
        Status = "map";
    }

    public void Show(int region, IReadOnlyList<AutomapMarker> markers) => (_region, _markers) = (region, markers);

    public void Hide() => _markers = null;

    public (int X, int Y) MousePosition() => _mouse;

    /// <summary>The mouse moved.</summary>
    public void Move(int x, int y) => _mouse = (x, y);

    /// <summary>A click: the original's control spans the window, so the callback gets the button event wherever it lands.</summary>
    public void Click(int x, int y)
    {
        _mouse = (x, y);
        var view = _session.World.Engine.View;
        var before = (view.X, view.Y);
        Callback(GuiEvent.Control, MapControl, 0);
        Status = before == (view.X, view.Y) ? "map closed" : $"map click: the view is at ({view.X}, {view.Y})";
    }

    /// <summary>A key: Escape, Enter and Space close the map.</summary>
    public void Key(int symbol)
    {
        var code = symbol switch
        {
            SdlKeyEscape => BiosKey.Escape,
            SdlKeyReturn => BiosKey.Enter,
            SdlKeySpace => BiosKey.Space,
            _ => 0,
        };
        if (code != 0)
        {
            Callback(GuiEvent.Key, 0, code);
            Status = "map closed";
        }
    }

    private void Callback(short kind, short control, int key)
    {
        var packet = new short[GuiMessage.Words];
        (packet[0], packet[1], packet[GuiMessage.KeyWordIndex]) = (kind, control, (short)key);
        _session.Guard("automap", () => _session.World.Automap.Callback(packet));
    }

    /// <summary>Draws the map on the GUI stack's page (the screen surface, over what the world drew there): the frame, the region's map and a dot per creature.</summary>
    // orig: sub_86094 exe 0x7E204: the two bitmaps by the stack's bitmap draw and a pixel per creature (sub_1C2F4) on the screen surface
    public void Paint(GuiStack stack)
    {
        ArgumentNullException.ThrowIfNull(stack);
        if (_markers is null)
        {
            return;
        }
        foreach (var (id, x, y) in new[] { (FrameBitmap, FrameLeft, FrameTop), (MapBitmapBase + _region, MapLeft, MapTop) })
        {
            if (stack.Resources.LoadGuiBitmap("BMP ", (uint)id) is { } bitmap)
            {
                stack.Drawing.DrawBitmap(0, x, y, 0, bitmap, 0);
            }
        }
        foreach (var marker in _markers)
        {
            stack.Drawing.FillRect(0, marker.X, marker.Y, marker.X, marker.Y, marker.Party ? PartyColour : OtherColour);
        }
    }
}
