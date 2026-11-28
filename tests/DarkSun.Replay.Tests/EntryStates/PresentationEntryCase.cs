using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The address -> C# field map of the Presentation entry states (the recorded function entries): the drawing context's cells (the clip record DS:A2DE, the origin DS:A370 / A372, the
/// text cursor DS:A374 / A376, the glyph clip DS:A368, the active font far pointer DS:A378, the draw surface DS:A37C, the pending flag DS:A2DC), the display exchange's cells
/// (the redraw word DS:38D2, the pages DS:3CD0 / 3CD2, the enable word DS:3CD4, the flipping word DS:3C4A) and the display hold DS:0BB8. Every read goes through the observed
/// ranges (<see cref="EntryRam.Read"/> refuses the rest); the surfaces' pixel memory (VGA) is not observed, so no state here compares pixels.
/// </summary>
internal sealed class PresentationEntryCase(EntryState state)
{
    public EntryState State { get; } = state;

    public EntryRam Entry => State.Entry;

    /// <summary>The cells shared with the World loader (arguments, typed words, far pointers).</summary>
    public WorldEntryCase Cells { get; } = new(state);

    public static int Ds(int offset) => WorldRam.Ds(offset);

    public int Word(int offset) => Cells.Word(Ds(offset), $"DS:{offset:X4}");

    public short Signed(int offset) => Cells.Signed(Ds(offset), $"DS:{offset:X4}");

    /// <summary>The AX the original returned.</summary>
    public int ReturnedWord => Cells.ReturnedWord;

    /// <summary>The cursor rig, the pages and the redraw, flipping and enable words of the exchange as the entry state holds them.</summary>
    public GuiCursor<string> Cursor(NoCallRig rig) => new(rig, rig, new GuiPointerState(), new GuiColors())
    {
        ShownPage = Signed(0x3CD0),
        WorkPage = Signed(0x3CD2),
        PageFlipping = Signed(0x3C4A),
        RedrawPending = Signed(0x38D2),
        DrawLocked = Signed(0x3C46),
        EraseLocked = Signed(0x3C48),
    };

    /// <summary>The active font: the far pointer DS:A378 leads to the FONT resource, which fills the rest of its segment.</summary>
    public (int At, byte[] Bytes) FontResource()
    {
        var at = Cells.Pointer(Ds(0xA378), "the active font pointer DS:A378");
        return (at, Entry.Read(at, 0x10000 - (at & 0xF), "the font resource"));
    }

    /// <summary>A zero-terminated text at a linear address (at most 255 bytes).</summary>
    public byte[] Text(int at, string what)
    {
        var text = new List<byte>();
        for (var i = 0; i < 255; i++)
        {
            var next = Entry.Read(at + i, 1, what)[0];
            if (next == 0)
            {
                break;
            }
            text.Add(next);
        }
        return [.. text];
    }

    /// <summary>The clip record DS:A2DE: the count, the bounds and the sixteen rectangles from +0x0A (each four words, left top right bottom).</summary>
    public GuiRegion ClipRegion()
    {
        var region = new GuiRegion();
        var slots = new GuiRectangle[GuiRegion.Capacity];
        for (var slot = 0; slot < slots.Length; slot++)
        {
            slots[slot] = Rectangle(0xA2E8 + 8 * slot);
        }
        region.Restore((ushort)Word(0xA2DE), slots);
        region.Bounds = Rectangle(0xA2E0);
        return region;
    }

    public GuiRectangle Rectangle(int offset) => new(Signed(offset), Signed(offset + 2), Signed(offset + 4), Signed(offset + 6));

    /// <summary>A rectangle as the four words of its cell.</summary>
    public static byte[] RectangleBytes(GuiRectangle r) => [.. new[] { r.Left, r.Top, r.Right, r.Bottom }.SelectMany(v => BitConverter.GetBytes((short)v))];
}

/// <summary>A cursor rig that logs every surface and handler call: a replay that expects the early return asserts the log is empty.</summary>
internal sealed class NoCallRig : IGuiCursorSurfaces<string>, IGuiCursorHandlers
{
    private short _next = 10;

    public List<string> Calls { get; } = [];

    public short CreateSubSurface(int parent, int left, int top, int right, int bottom)
    {
        Calls.Add($"sub {parent} {left},{top},{right},{bottom}");
        return _next++;
    }

    public short CreateSurface(int left, int top, int right, int bottom)
    {
        Calls.Add($"create {left},{top},{right},{bottom}");
        return _next++;
    }

    public void DeleteSurface(int handle) => Calls.Add($"delete {handle}");

    public void CopyPixels(int source, int destination) => Calls.Add($"copy {source}>{destination}");

    public void DrawBitmap(int surface, int x, int y, int flags, string bitmap, uint frame) => Calls.Add($"bitmap {surface} {x},{y}");

    public int BitmapWidth(string bitmap, uint frame) => 8;

    public int BitmapHeight(string bitmap, uint frame) => 10;

    public void XorPixel(int surface, int x, int y, int value) => Calls.Add($"xorpixel {surface} {x},{y}");

    public void XorLine(int surface, int x1, int y1, int x2, int y2, int value) => Calls.Add($"xorline {surface}");

    public void Draw(GuiControlRecord? control, int page, int x, int y) => Calls.Add($"handler draw {page}");

    public bool Erase(GuiControlRecord? control)
    {
        Calls.Add("handler erase");
        return true;
    }
}
