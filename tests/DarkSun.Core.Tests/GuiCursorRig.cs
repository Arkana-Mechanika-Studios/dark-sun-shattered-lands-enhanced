using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The surfaces and handlers behind a software cursor under test: every call is recorded as text, handles are numbered from 2, and bitmaps are named by strings.</summary>
internal sealed class CursorRig : IGuiCursorSurfaces<string>, IGuiCursorHandlers
{
    private short _next = 2;

    public List<string> Calls { get; } = [];

    /// <summary>The size of each bitmap by name, for every frame; a bitmap not listed has no frame.</summary>
    public Dictionary<string, (int Width, int Height)> Sizes { get; } = new() { ["arrow"] = (8, 10), ["default"] = (6, 7), ["other"] = (4, 5) };

    /// <summary>When set, the next surfaces that are made fail with -1.</summary>
    public bool Full { get; set; }

    /// <summary>Whether the remembered control has an erase handler.</summary>
    public bool HasEraseHandler { get; set; } = true;

    public short CreateSubSurface(int parent, int left, int top, int right, int bottom)
    {
        Calls.Add($"sub {parent} {left},{top},{right},{bottom}");
        return Full ? (short)-1 : _next++;
    }

    public short CreateSurface(int left, int top, int right, int bottom)
    {
        Calls.Add($"make {left},{top},{right},{bottom}");
        return Full ? (short)-1 : _next++;
    }

    public void DeleteSurface(int handle) => Calls.Add($"delete {handle}");

    public void CopyPixels(int source, int destination) => Calls.Add($"copy {source}>{destination}");

    public void DrawBitmap(int surface, int x, int y, int flags, string bitmap, uint frame) => Calls.Add($"bitmap {surface} {x},{y} {flags} {bitmap}#{frame}");

    public int BitmapWidth(string bitmap, uint frame) => Sizes.TryGetValue(bitmap, out var size) ? size.Width : -1;

    public int BitmapHeight(string bitmap, uint frame) => Sizes.TryGetValue(bitmap, out var size) ? size.Height : -1;

    public void XorPixel(int surface, int x, int y, int value) => Calls.Add($"pixel {surface} {x},{y} {value}");

    public void XorLine(int surface, int x1, int y1, int x2, int y2, int value) => Calls.Add($"line {surface} {x1},{y1}-{x2},{y2} {value}");

    public void Draw(GuiControlRecord? control, int page, int x, int y) => Calls.Add($"control-draw {control?.Id} {page} {x},{y}");

    public bool Erase(GuiControlRecord? control)
    {
        Calls.Add($"control-erase {control?.Id}");
        return HasEraseHandler;
    }

    public (GuiCursor<string> Cursor, GuiPointerState Pointer) Cursor()
    {
        var colors = new GuiColors();
        colors.Set(1, 0x0F0F);
        colors.Set(8, 0x00FF);
        var pointer = new GuiPointerState();
        var cursor = new GuiCursor<string>(this, this, pointer, colors) { Bitmap = "arrow", DefaultBitmap = "default", Page = 1 };
        return (cursor, pointer);
    }
}
