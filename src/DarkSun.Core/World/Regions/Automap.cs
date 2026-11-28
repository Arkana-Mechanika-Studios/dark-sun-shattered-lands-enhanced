using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Regions;

/// <summary>A creature's dot on the map window, in screen pixels, and whether it is a party member's (white) or not (red).</summary>
public readonly record struct AutomapMarker(int X, int Y, bool Party);

/// <summary>What the automap needs from the screen and the mouse: showing and hiding its window, and where the mouse is.</summary>
// DIVERGENCE: the world starts with a host that shows nothing and a mouse at (0, 0); the SDL host draws the window
public interface IAutomapHost
{
    /// <summary>Draws the map window over the scene: the frame, the region's map bitmap and the creatures' dots.</summary>
    // orig: sub_86094 exe 0x7E204 after the window is made: BMP 0x2713 at (27, 10), BMP 0x4E98 + region at (67, 30), sub_1C2F4 per dot
    void Show(int region, IReadOnlyList<AutomapMarker> markers);

    /// <summary>Takes the map window away.</summary>
    // orig: sub_862A2 exe 0x7E412 (sub_6BC8F on the window, sub_39A8E)
    void Hide();

    /// <summary>The mouse position in screen pixels.</summary>
    // orig: sub_411AE exe 0x3100E (the mouse device)
    (int X, int Y) MousePosition();
}

/// <summary>A host that shows nothing; the mouse stays at the corner.</summary>
public sealed class NullAutomapHost : IAutomapHost
{
    public static NullAutomapHost Instance { get; } = new();

    public void Show(int region, IReadOnlyList<AutomapMarker> markers)
    {
    }

    public void Hide()
    {
    }

    public (int X, int Y) MousePosition() => (0, 0);
}

/// <summary>
/// The automap: the region map window, its click that pans the camera, and its close (the maintainers' notes (not published), part "rmap").
/// The window is a modal dialog of the scene: opening suspends it (the animation is released, the world is disabled, the input mode saved and
/// cleared), closing resumes it. A click on the map closes it and moves the view there.
/// </summary>
// orig: open sub_86094 exe 0x7E204, callback sub_86020 exe 0x7E190, click sub_86239 exe 0x7E3A9, close sub_862A2 exe 0x7E412; tests: TravelRmapTests,
// TravelRmapReplayTests
public sealed class Automap(GameWorld world)
{
    // the map window's frame: a pixel of the map is 11 map pixels; the map bitmap is drawn at (67, 30) and 187 x 140 pixels of it are clickable
    private const int MapLeft = 0x43;
    private const int MapTop = 0x1E;
    private const int MapRight = 0xFD;
    private const int MapBottom = 0xA9;
    private const int Scale = 11;

    private const int MapControl = 0x833;

    /// <summary>The world whose region the map shows.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The screen and the mouse; none until the host supplies them.</summary>
    public IAutomapHost Host { get; set; } = NullAutomapHost.Instance;

    /// <summary>Whether the map window is open.</summary>
    // orig: the window pointer DS:11A4 / 17B570 is not null
    public bool IsOpen { get; private set; }

    /// <summary>Opens the map window.</summary>
    // orig: sub_86094 exe 0x7E204 (matched, ovl_186): sub_27B2A (the scene suspended: SuspendScene), the hold counter DS:0BB8, the window
    // sub_6BCD2(0xBBC, 0, callback) and its callback sub_79C49, the two bitmaps and the dots, sub_284FD, the cursor sub_6C103(0x11771)
    // DIVERGENCE: the window object, the hold counter and the bitmaps are the host's
    public void Open()
    {
        World.SuspendScene();
        IsOpen = true;
        Host.Show(World.Region, Markers());
        World.Engine.Host.SetCursor(GuiCursorResource.Default, true);
    }

    /// <summary>
    /// The creatures' dots: for every handle whose catalog entry is a creature, a party member only when it is the selected one (and handles
    /// beyond the party always), at its cached position over 11 and the map's corner; white below handle 4, red from there.
    /// </summary>
    // orig: the loop of sub_86094 over the 320 catalog entries (the kind byte of 3972:0C36 + 3 * handle equal to 2), sub_1C2F4(1, x, y, colour)
    // UNCERTAIN: the colour index is passed as 0xF (white) and 0xF0; the SDL host maps them through the region's palette
    public IReadOnlyList<AutomapMarker> Markers()
    {
        var markers = new List<AutomapMarker>();
        for (var handle = 0; handle < ObjectStore.ActorHandles; handle++)
        {
            if (World.Objects.Entry(handle).Kind != ObjectKind.Combatant)
            {
                continue;
            }
            if (handle <= PartyRoster.FirstNonPartyHandle && World.Registers.SelectedActor != handle)
            {
                continue;
            }
            var (x, y) = World.Actors.CachedPosition(handle);
            markers.Add(new AutomapMarker(x / Scale + MapLeft, y / Scale + MapTop, handle < PartyRoster.Size));
        }
        return markers;
    }

    /// <summary>
    /// The window's callback with the twelve words the GUI hands it: event 2 on control 0x833 is the click on the map, event 6 on Escape, Enter or
    /// Space closes it, event 1 closes it and answers -1; every other event does nothing. Returns the callback's answer.
    /// </summary>
    // orig: sub_86020 exe 0x7E190 (named symbolic assembly, ovl_186): the jump table at 0x68 sends event 1 to the close and the -1, 2 to the control
    // test, 6 to the key test, 3 to 5 and others to the common exit, which calls sub_29325 (sub_3FCAD, the heap check: not modelled) and returns 0
    public int Callback(ReadOnlySpan<short> packet)
    {
        if (packet.Length <= GuiMessage.KeyWordIndex)
        {
            throw new ArgumentException("The callback receives twelve words.", nameof(packet));
        }
        switch (packet[0])
        {
            case GuiEvent.Close:
                Close();
                // orig: DS:11DA = 0 (the GUI's busy word) then AX = -1
                return -1;
            case GuiEvent.Control when packet[1] == MapControl:
                var (x, y) = Host.MousePosition();
                Click(x, y);
                break;
            case GuiEvent.Key when (ushort)packet[GuiMessage.KeyWordIndex] is BiosKey.Escape or BiosKey.Enter or BiosKey.Space:
                Close();
                break;
        }
        return 0;
    }

    /// <summary>A click on the map at a screen point: the map closes and, when the point is on the map, the camera moves there.</summary>
    // orig: sub_86239 exe 0x7E3A9 (matched, ovl_186): the mouse position from sub_411AE, the close, then for a point inside (0x43..0xFD,
    // 0x1E..0xA9) the camera service sub_29471((x - 0x43) * 11, (y - 0x1E) * 11, 1)
    // C: the callback passes its packet to the click, which ignores it and reads the mouse device itself
    public void Click(int screenX, int screenY)
    {
        Close();
        if (screenX < MapLeft || screenX > MapRight || screenY < MapTop || screenY > MapBottom)
        {
            return;
        }
        World.Engine.View.SetCamera((screenX - MapLeft) * Scale, (screenY - MapTop) * Scale, 1);
    }

    /// <summary>Closes the map window and resumes the scene.</summary>
    // orig: sub_862A2 exe 0x7E412 (matched, ovl_186): the window, when there is one, is taken away (DS:11A4 = 0, sub_6BC8F); sub_27CC9 resumes the
    // scene (ResumeScene), sub_39A8E
    public void Close()
    {
        if (IsOpen)
        {
            IsOpen = false;
            Host.Hide();
        }
        World.ResumeScene();
    }
}
