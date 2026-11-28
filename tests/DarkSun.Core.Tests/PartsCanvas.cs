using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>A window that logs what the interface routines draw into it; text is eight pixels wide a character.</summary>
internal sealed class PartsCanvas : IWindowCanvas
{
    public List<string> Log { get; init; } = [];

    public int Left { get; set; } = 100;

    public int Top { get; set; } = 50;

    public GuiControls Controls { get; set; } = new([]);

    public GuiColors Colors { get; } = new();

    public int TextColor { get; set; } = 0x11;

    public int ShadeColor { get; set; } = 0x12;

    public (int X, int Y) Pointer { get; set; }

    public (int X, int Y) PointerPosition() => Pointer;

    public void SetMode(int mode) => Log.Add($"mode {mode}");

    public void SetTextColor(int color) => TextColor = color;

    public void FillRectangle(int left, int top, int right, int bottom, int color) => Log.Add($"fill {left},{top},{right},{bottom} {color}");

    public void FormatText(int x, int y, string format, params object[] arguments) =>
        Log.Add($"format {x},{y} {format} [{string.Join(",", arguments)}]");

    public void DrawText(string text, int x, int y, int foreground, int background) => Log.Add($"text {x},{y} {foreground}/{background} '{text}'");

    public int TextWidth(string text) => text.Length * 8;

    public void Present(int left, int top, int right, int bottom) => Log.Add($"present {left},{top},{right},{bottom}");

    public void Redraw() => Log.Add("redraw");

    public void SetControlText(int control, string text) => Log.Add($"control {control:X} '{text}'");

    public void SetTextBox(int control, string text) => Log.Add($"textbox {control:X} '{text}'");

    public void Refresh() => Log.Add("refresh");
}

/// <summary>A bitmap that logs where it is drawn.</summary>
internal sealed class PartsBitmap(string name, int width, int height, List<string> log) : IPieceBitmap
{
    public int Width(int frame) => width;

    public int Height(int frame) => height;

    public void Draw(int x, int y, int frame) => log.Add($"draw {name} {x},{y} frame {frame}");
}
