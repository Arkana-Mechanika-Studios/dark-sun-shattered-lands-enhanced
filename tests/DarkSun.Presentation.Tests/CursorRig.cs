using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Tests;

/// <summary>The cursor's surfaces and handlers for the drawing primitive tests: it logs the surface calls the dirty rectangle makes and measures every bitmap 8 x 10.</summary>
internal sealed class CursorRig : IGuiCursorSurfaces<string>, IGuiCursorHandlers
{
    private short _next = 10;

    public List<string> Calls { get; } = [];

    public short CreateSubSurface(int parent, int left, int top, int right, int bottom)
    {
        Calls.Add($"sub {parent} {left},{top},{right},{bottom}");
        return _next++;
    }

    public short CreateSurface(int left, int top, int right, int bottom) => _next++;

    public void DeleteSurface(int handle) => Calls.Add($"delete {handle}");

    public void CopyPixels(int source, int destination) => Calls.Add($"copy {source}>{destination}");

    public void DrawBitmap(int surface, int x, int y, int flags, string bitmap, uint frame)
    {
    }

    public int BitmapWidth(string bitmap, uint frame) => 8;

    public int BitmapHeight(string bitmap, uint frame) => 10;

    public void XorPixel(int surface, int x, int y, int value)
    {
    }

    public void XorLine(int surface, int x1, int y1, int x2, int y2, int value)
    {
    }

    public void Draw(GuiControlRecord? control, int page, int x, int y)
    {
    }

    public bool Erase(GuiControlRecord? control) => true;
}
