using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The window of the party screen that is up (the spell and psionic screen's window): the controls it holds and the corner it has on the screen, and the
/// helpers that find a control's rectangle and draw a bitmap relative to the window's corner.
/// </summary>
// orig: overlay 191: sub_8943D exe 0x8191D (matched C), sub_89479 exe 0x81959 (matched C), sub_894DA exe 0x819BA (matched C); overlay 198: sub_90BDC exe 0x896BC
// (matched C); the window is DS:11A4, the active window; the spell screen's own pointer 40BC:0000 names the same window while the screen is up (sub_8F535 stores
// one result in both and sub_8F9D3 clears both together); tests: ScreenWindowTests
public sealed class ScreenWindow(GameWorld world)
{
    /// <summary>The control of the first list icon (0x2BCD); the icon controls follow.</summary>
    public const int FirstListControl = ScreenIds.FirstListControl;

    /// <summary>The draw mode that places a bitmap at the point asked for.</summary>
    public const byte AtPoint = 0;

    /// <summary>The draw mode that places a bitmap one pixel right of and below the point asked for (the shadow offset of an icon inside its frame).</summary>
    public const byte OnePixelIn = 1;

    /// <summary>The world whose party presentation draws.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The controls of the window, or null while there is none.</summary>
    // orig: the window record DS:11A4 / 40BC:0000 points at
    public GuiControls? Controls { get; set; }

    /// <summary>The window's left edge on the screen (the word at +150 of the window record).</summary>
    public int Left { get; set; }

    /// <summary>The window's top edge on the screen (the word at +152 of the window record).</summary>
    public int Top { get; set; }

    /// <summary>The frame set the screen draws its frames from, or null while none is loaded.</summary>
    // orig: the far pointer 3931:002F, loaded by the screen's opener with sub_7BD24(8) and released by its closer
    // DUPLICATE: QuickSpellPanel.FramesLoaded is the same cell for the quick-spell panel, whose draws are made by number
    public IPieceBitmap? Frames { get; set; }

    private IPartyPresentation Presentation => World.PartyPresentation;

    /// <summary>The rectangle of the control a window holds at <paramref name="baseControl"/> + <paramref name="control"/>.</summary>
    /// <param name="window">The window's controls; none gives the rectangle of a control the window does not have.</param>
    /// <param name="control">The offset from the base (a list icon's index).</param>
    /// <param name="baseControl">The base control id.</param>
    /// <returns>The control's rectangle relative to the window; all zeros when the window has no such control.</returns>
    // orig: sub_8943D exe 0x8191D (matched C; a0 the destination, a4 the window, a8 and a10 the two parts of the id): sub_3B0F1 (GuiControls.GetRectangle,
    // exe 0x304F1) with the id (unsigned) a8 + a10 into a local eight-byte rectangle, which is copied to the destination
    // C: the id is the 16-bit sum, read as unsigned
    // DIVERGENCE: the rectangle is returned, not copied through a pointer; a null window gives the zero rectangle (the original would read through a null pointer)
    public static GuiRectangle ControlRectangle(GuiControls? window, int control, int baseControl)
    {
        var rectangle = default(GuiRectangle);
        window?.GetRectangle((ushort)(control + baseControl), out rectangle);
        return rectangle;
    }

    /// <summary>Reads a control's rectangle into a local that a failed query leaves as it was.</summary>
    /// <param name="window">The window's controls; none gives a failed query.</param>
    /// <param name="control">The control.</param>
    /// <param name="rectangle">The caller's local: set to the control's rectangle when the window has the control, else left alone.</param>
    /// <returns>0 when the control was found, -1 when it was not.</returns>
    // orig: sub_3B0F1 (GuiControls.GetRectangle) called with the address of a local of the caller's, as the party screens' draws do: a control the window
    // does not have answers nonzero and writes nothing, so the local keeps what an earlier query left (or whatever the stack held)
    // DIVERGENCE: a local that no query has set is the zero rectangle
    public static int QueryRectangle(GuiControls? window, int control, ref GuiRectangle rectangle)
    {
        if (window is null || window.GetRectangle(control, out var found) != 0)
        {
            return -1;
        }
        rectangle = found;
        return 0;
    }

    /// <summary>
    /// Draws a bitmap relative to the window's corner and presents it: mode 0 at the corner plus (x, y), mode 1 one pixel further right and down. Any other mode
    /// draws nothing.
    /// </summary>
    /// <param name="mode">The draw mode, <see cref="AtPoint"/> or <see cref="OnePixelIn"/>.</param>
    /// <param name="bitmap">The bitmap, as the host holds it; none draws nothing.</param>
    /// <param name="x">The point's offset from the window's left edge.</param>
    /// <param name="y">The point's offset from the window's top edge.</param>
    /// <param name="frame">The bitmap's frame.</param>
    // orig: sub_89479 exe 0x81959 (matched C; a0 a byte, a2 the bitmap far pointer, a6 x, a8 y, a10 the frame): the switch on the mode byte calls sub_78AC0 (1, x +
    // window[+150] (+ 1), y + window[+152] (+ 1), 0, bitmap, frame); sub_78AC0 is the checked draw followed by the screen flush (replaced.csv)
    // C: the sums are 16-bit words
    public void DrawPresented(byte mode, object? bitmap, int x, int y, int frame) => Draw(mode, bitmap, x, y, frame, present: true);

    /// <summary>
    /// Draws a bitmap relative to the window's corner without presenting it: mode 0 at the corner plus (x, y), mode 1 one pixel further right and down. Any
    /// other mode draws nothing.
    /// </summary>
    /// <param name="mode">The draw mode, <see cref="AtPoint"/> or <see cref="OnePixelIn"/>.</param>
    /// <param name="bitmap">The bitmap, as the host holds it; none draws nothing.</param>
    /// <param name="x">The point's offset from the window's left edge.</param>
    /// <param name="y">The point's offset from the window's top edge.</param>
    /// <param name="frame">The bitmap's frame.</param>
    // orig: sub_894DA exe 0x819BA (matched C): the same as sub_89479 (exe 0x81959) with gfx_draw_bitmap_checked (exe 0x22620, the blit alone) in place of sub_78AC0
    public void DrawQuietly(byte mode, object? bitmap, int x, int y, int frame) => Draw(mode, bitmap, x, y, frame, present: false);

    /// <summary>
    /// Draws a bitmap at a list icon's place: the icon's control gives the point (its left and top corner in the spell screen's window), and the draw is
    /// <see cref="DrawPresented"/> or <see cref="DrawQuietly"/>.
    /// </summary>
    /// <param name="mode">The draw mode, <see cref="AtPoint"/> or <see cref="OnePixelIn"/>.</param>
    /// <param name="bitmap">The bitmap, as the host holds it.</param>
    /// <param name="index">The icon's index; its control is 0x2BCD + index.</param>
    /// <param name="frame">The bitmap's frame.</param>
    /// <param name="present">Whether the draw is presented at once.</param>
    // orig: sub_90BDC exe 0x896BC (matched C; a0 the mode, a2 the bitmap, a6 the index, a8 the frame, a10 the flag): sub_8943D of the window 40BC:0000, the index and
    // 0x2BCD gives the rectangle; its left and top (two words) are the point; a non-zero flag calls sub_89479 with the mode, the bitmap, the point and the frame,
    // a zero flag sub_894DA with the same
    // C: the point is the rectangle's first two words (left, top), taken as the 16-bit words they are
    // DIVERGENCE: with no window the rectangle is zeros and the icon is drawn at the window's corner
    public void DrawListIcon(byte mode, object? bitmap, int index, int frame, bool present)
    {
        var rectangle = ControlRectangle(Controls, index, FirstListControl);
        Draw(mode, bitmap, rectangle.Left, rectangle.Top, frame, present);
    }

    // the shared body of the two draws: the window's corner plus the point, and one more pixel each way in mode 1
    private void Draw(byte mode, object? bitmap, int x, int y, int frame, bool present)
    {
        var shift = mode switch
        {
            AtPoint => 0,
            OnePixelIn => 1,
            _ => -1,
        };
        if (shift < 0)
        {
            return;
        }
        Presentation.DrawBitmap(bitmap, unchecked((short)(x + Left + shift)), unchecked((short)(y + Top + shift)), frame, present);
    }
}
