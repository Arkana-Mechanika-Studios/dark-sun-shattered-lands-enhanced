using DarkSun.Core.Frontend;

namespace DarkSun.Core.World.Inventory;

/// <summary>
/// A GUI window as the interface routines of overlays 176 and 200 draw into it: the window's origin and controls, the two text colours, and the window
/// and text primitives they call. The host that owns the window implements it; the routines hold the rules of what is drawn where.
/// </summary>
// orig: the window object (origin at +0x96 and +0x98, the control records) and the primitives window_fill_rect exe 0x30C5C, window_format_text exe 0x30D0D,
// sub_29C30 exe 0x1F030, sub_295F1 exe 0x1E9F1 (text width), sub_3F440 exe 0x34840, sub_364D8 exe 0x2B8D8, sub_3A9CA exe 0x2FDCA, sub_29D26 exe 0x1F126 and
// sub_284FD exe 0x1D8FD, none of which is ported by this work (the gui, graphics and platform work streams own them)
// DIVERGENCE: the original passes the window as a far pointer to each primitive; here the window is the object the routine is called on or given
public interface IWindowCanvas
{
    /// <summary>The left edge of the window on the screen (the word at +0x96 of the window object).</summary>
    int Left { get; }

    /// <summary>The top edge of the window on the screen (the word at +0x98).</summary>
    int Top { get; }

    /// <summary>The window's control records (find_control, button states, rectangles).</summary>
    GuiControls Controls { get; }

    /// <summary>The ten GUI colours (global to the interface, set by the interface mode).</summary>
    // orig: the words DS:A1BF..A1D1, set by sub_356B8 exe 0x2AAB8 (GuiColors.Set)
    GuiColors Colors { get; }

    /// <summary>The ordinary text colour of the interface mode in force (the word DS:326E, set by <see cref="SetMode"/>).</summary>
    int TextColor { get; }

    /// <summary>The shade (background) colour of the interface mode in force (the word DS:3270).</summary>
    int ShadeColor { get; }

    /// <summary>Where the pointer is, in screen coordinates.</summary>
    // orig: sub_411AE exe 0x365AE (the mouse position, written to two words)
    (int X, int Y) PointerPosition();

    /// <summary>Sets the interface mode: the ten GUI colours and the font remap of the mode (0..6).</summary>
    // orig: sub_29D26 exe 0x1F126
    void SetMode(int mode);

    /// <summary>Sets the ordinary text colour of the interface mode in force without changing the mode, so <see cref="TextColor"/> answers it from then on.</summary>
    // orig: a routine's direct store to the word DS:326E (sub_786F3 exe 0x6F533 stores 0x2F); the next SetMode overwrites it
    // DIVERGENCE: a host window that keeps the colour overrides this; the default fails loudly rather than dropping the store
    void SetTextColor(int color) => throw new NotSupportedException("The window does not take a text colour of its own.");

    /// <summary>Fills a rectangle given in window coordinates (corners included) with a colour.</summary>
    // orig: window_fill_rect exe 0x30C5C: the window's origin is added to the four coordinates
    void FillRectangle(int left, int top, int right, int bottom, int color);

    /// <summary>
    /// Draws a formatted text at a point of the window. The format's <c>%C</c> takes two arguments (a font colour to replace and the colour to put in
    /// its place), <c>%s</c> a text, <c>%d</c>, <c>%u</c> and the other conversions a number.
    /// </summary>
    // orig: window_format_text exe 0x30D0D (matched): the arguments are those of the call, in order
    void FormatText(int x, int y, string format, params object[] arguments);

    /// <summary>The format sub_29C30 draws its text with: three colour remaps and the text.</summary>
    // orig: the string at DS:0D8F
    public const string ColouredTextFormat = "%C%C%C%s";

    /// <summary>Draws a text at a point of the window in a foreground and a background colour.</summary>
    // orig: sub_29C30 exe 0x1F030 (a0 window, a4 text, a8 x, a10 y, a12 foreground, a14 background; matched, seg_191f): window_format_text(window, x, y, DS:0D8F,
    // 0, 0xFE00FF, foreground, 0x14, background, text); the arguments are read in the order of the format, "%C" taking two each: the font colour 0 becomes
    // 0xFF (the dword's low word), 0xFE becomes the foreground and 0x14 the background, then the text is written
    // C: the dword 0xFE00FF is two words on the stack, the low word 0x00FF first, then the high word 0x00FE
    // DIVERGENCE: the window is the object this is called on, as for FormatText; a host may override it with a drawing of its own
    void DrawText(string text, int x, int y, int foreground, int background) =>
        FormatText(x, y, ColouredTextFormat, 0, 0xFF, 0xFE, foreground, 0x14, background, text);

    /// <summary>The width in pixels a text takes in the interface font.</summary>
    // orig: sub_295F1 exe 0x1E9F1
    int TextWidth(string text);

    /// <summary>Shows a rectangle of the screen (corners in screen coordinates) that was drawn into the window.</summary>
    // orig: sub_3F440 exe 0x34840 (the dirty-region accumulation of the display exchange)
    void Present(int left, int top, int right, int bottom);

    /// <summary>Draws the window again: its frame and all its controls.</summary>
    // orig: sub_364D8 exe 0x2B8D8
    void Redraw();

    /// <summary>Sets the text of a control (a button's label or a text line).</summary>
    // orig: sub_3A9CA exe 0x2FDCA
    void SetControlText(int control, string text);

    /// <summary>Sets the text of a text-box control.</summary>
    // orig: sub_3D896 exe 0x32C96
    void SetTextBox(int control, string text);

    /// <summary>Flushes what was drawn to the display.</summary>
    // orig: sub_284FD exe 0x1D8FD with 0 (replaced by the host's present, replaced.csv)
    void Refresh();
}
