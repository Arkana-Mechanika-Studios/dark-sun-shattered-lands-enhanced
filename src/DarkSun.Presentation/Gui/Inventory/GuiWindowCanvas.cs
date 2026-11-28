using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Presentation.Gui.Inventory;

/// <summary>
/// The interface text colour and shade the party screens read and store: the two words of the data segment that every window of the interface shares.
/// </summary>
// orig: the words DS:326E (the text colour, stored by sub_74F5C, sub_786F3, sub_86440, sub_8F280, sub_8F9D3, sub_916D2 and sub_9199B) and DS:3270 (the shade colour, never stored by the
// routines read); their initial values are the executable's data bytes 34 00 and 11 00 (297312 + 0x326E)
// DIVERGENCE: the original's words are globals; the stack holds them in one object that every window canvas of the stack reads
public sealed class InterfaceColours
{
    /// <summary>The initial value of DS:326E.</summary>
    public const int InitialText = 0x34;

    /// <summary>The initial value of DS:3270.</summary>
    public const int InitialShade = 0x11;

    /// <summary>The ordinary text colour (DS:326E).</summary>
    public int Text { get; set; } = InitialText;

    /// <summary>The shade (background) colour (DS:3270).</summary>
    public int Shade { get; set; } = InitialShade;
}

/// <summary>
/// A GUI window of the stack as the interface routines of overlays 176 and 200 draw into it: the window's origin and controls, the interface colours, and the window and text
/// primitives they call, each one the ported routine of the original over the stack's painters.
/// </summary>
/// <param name="kit">the kit the canvas belongs to (the stack, the colours and the page)</param>
/// <param name="window">the open window</param>
// orig: window_fill_rect sub_3B85C exe 0x30C5C (GuiWindowDrawing.FillRect), window_format_text sub_3B90D exe 0x30D0D (GuiWindowText.Write), sub_295F1 exe 0x1E9F1 (the text width, the
// UI font), sub_3F440 exe 0x34840 (DisplayDirtyRegion.Present), sub_364D8 exe 0x2B8D8 (GuiManager.ShowWindow), sub_3A9CA exe 0x2FDCA (GuiOpenWindow.SetButtonLabel), sub_3D896 exe 0x32C96
// (GuiManager.SetEditText), sub_29D26 exe 0x1F126 (GuiStack.SetInputMode), sub_411AE exe 0x365AE (the mouse position) and sub_284FD exe 0x1D8FD (the display exchange); tests: GuiInventoryCanvasTests
// DIVERGENCE: the routines take the current drawing surface (DS:3CD2) as a word; the stack draws on the page of its cursor (surface 0, which is also the shown page), where the interface
// routines' constant "surface 1" names the screen of the original. The original's two interface colour words are the kit's shared InterfaceColours
public sealed class GuiWindowCanvas(GuiInventoryKit kit, GuiOpenWindow window) : IWindowCanvas
{
    private readonly GuiInventoryKit _kit = kit ?? throw new ArgumentNullException(nameof(kit));

    /// <summary>The open window the canvas draws in.</summary>
    public GuiOpenWindow Window { get; } = window ?? throw new ArgumentNullException(nameof(window));

    private GuiStack Stack => _kit.Stack;

    /// <inheritdoc />
    public int Left => Window.X;

    /// <inheritdoc />
    public int Top => Window.Y;

    /// <inheritdoc />
    public GuiControls Controls => Window.Controls;

    /// <inheritdoc />
    public GuiColors Colors => Stack.Colors;

    /// <inheritdoc />
    public int TextColor => _kit.Colours.Text;

    /// <inheritdoc />
    public int ShadeColor => _kit.Colours.Shade;

    /// <inheritdoc />
    // orig: sub_411AE exe 0x365AE: the mouse position
    public (int X, int Y) PointerPosition() => (Stack.Cursor.MouseX, Stack.Cursor.MouseY);

    /// <inheritdoc />
    public void SetMode(int mode) => Stack.SetInputMode(mode);

    /// <inheritdoc />
    // orig: a routine's direct store to DS:326E
    public void SetTextColor(int color) => _kit.Colours.Text = (short)color;

    /// <inheritdoc />
    public void FillRectangle(int left, int top, int right, int bottom, int color) =>
        GuiWindowDrawing.FillRect(Window, _kit.Page, left, top, right, bottom, color, Stack.Drawing);

    /// <inheritdoc />
    public void FormatText(int x, int y, string format, params object[] arguments) =>
        GuiWindowText.Write(Window, x, y, format, Stack.Text, arguments);

    /// <inheritdoc />
    public int TextWidth(string text) => Stack.Text.TextWidth(Encoding.Latin1.GetBytes(text));

    /// <inheritdoc />
    public void Present(int left, int top, int right, int bottom) => Stack.Dirty.Present(left, top, right, bottom);

    /// <inheritdoc />
    public void Redraw() => Stack.Manager.ShowWindow(Window);

    /// <inheritdoc />
    // orig: sub_3A9CA button_set_label with the button draw services of the stack (as ScreenOpening.Label does)
    public void SetControlText(int control, string text) =>
        Window.SetButtonLabel(control, text, Stack.Services.Draw, Stack.Services.Interaction.Target as GuiControlRecord, Stack.Services.Errors);

    /// <inheritdoc />
    // DIVERGENCE: a text longer than the box's capacity less its terminator is cut to fit (the statistics screen's name box of 16 bytes is given [InactiveCharacter], 18 characters, for a slot
    // with no character; the original's load runs past the box into the heap's neighbouring bytes, where the text array here ends)
    // orig: what the box shows is the same: in the screen witness of oracle/contracts/sweeps/creations/creation-halfling-cleric-x2 (title-create, the statistics
    // screen of the empty slot 0) every pixel of the box that differs is a glyph pixel in another ink (original 0x2F, C# 0xFE), so the glyphs drawn are the same ones; the ink is open
    public void SetTextBox(int control, string text)
    {
        var bytes = Encoding.Latin1.GetBytes(text);
        if (Window.FindEbox(control, Stack.Errors) is { } box && bytes.Length >= box.Text.Capacity)
        {
            bytes = bytes[..Math.Max(0, box.Text.Capacity - 1)];
        }
        Stack.Manager.SetEditText(Window, control, bytes);
    }

    /// <inheritdoc />
    public void Refresh() => _kit.Refresh(false);
}
