using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// What the party controls draw and take away: the interface bitmaps of the popup windows, the quick-spell panel's frames and icons, and the command bar.
/// The rules never read the screen back; every member has a default that shows nothing, so a host wires the ones it draws.
/// </summary>
// replaces (replaced.csv, the gap audit's verdicts): sub_7BC93 exe 0x72FA3 (interface bitmap by number: GuiArt.Image + IndexedCanvas.Draw), sub_78AC0 exe 0x6FDD0
// (draw a bitmap frame: IndexedCanvas.Draw and the display present), vm_resource_read exe 0x29EA4 (the ICON chunks: GameResources.Read), sub_6BC8F exe 0x6213F (close a
// window: the typed host windows), gfx_draw_bitmap_checked exe 0x22620 (the blit alone: IndexedCanvas.Draw)
public interface IPartyPresentation
{
    /// <summary>Draws interface bitmap number <paramref name="number"/> with its corner at a screen point.</summary>
    /// <param name="number">The original's interface bitmap number (below 46).</param>
    /// <param name="x">The left edge.</param>
    /// <param name="y">The top edge.</param>
    /// <param name="mode">The draw mode word (0 in every call the party code makes).</param>
    // replaces sub_7BC93 (number, x, y, mode): the popup frame is number 0xD, the message window's is 0xE
    void DrawInterfaceBitmap(int number, int x, int y, int mode)
    {
    }

    /// <summary>Draws one frame of the quick-spell panel's frame set (the bitmap set the panel loads with sub_7BD24(8)) with its corner at a screen point.</summary>
    /// <param name="x">The left edge.</param>
    /// <param name="y">The top edge.</param>
    /// <param name="frame">The frame: 2 the empty slot, 6 the dimming over a power that cannot be used now.</param>
    // replaces sub_78AC0 (1, x, y, 0, 3931:002F, frame) as sub_6088F calls it
    // UNCERTAIN: the frame numbers are the original's; 5 and 7 (the hover and press looks) are drawn by the panel's callback, which is not ported
    void DrawSlotFrame(int x, int y, int frame)
    {
    }

    /// <summary>Draws the icon of a spell or psionic power inside a slot; nothing is drawn when the game has no such icon.</summary>
    /// <param name="icon">The ICON chunk id (0x5208 + spell, 0xBB8 + psionic power, 0x2B5F for an empty or unknown entry).</param>
    /// <param name="x">The left edge of the icon (one pixel inside the frame).</param>
    /// <param name="y">The top edge of the icon.</param>
    // replaces vm_resource_read ('ICON' = 0x4E4F4349, id), then sub_78AC0 (1, x, y, 0, bitmap, 0) when the chunk was read, then the buffer is freed
    void DrawIcon(int icon, int x, int y)
    {
    }

    /// <summary>Draws one frame of a bitmap the host holds with its corner at a screen point, and shows it at once when the draw is presented.</summary>
    /// <param name="bitmap">The bitmap, as the host loaded it (a far pointer in the original); none draws nothing.</param>
    /// <param name="x">The left edge.</param>
    /// <param name="y">The top edge.</param>
    /// <param name="frame">The bitmap's frame.</param>
    /// <param name="present">Whether the screen is refreshed over the bitmap's rectangle after the draw.</param>
    // replaces sub_78AC0 (1, x, y, 0, bitmap, frame) when presented (the checked draw and the flush), and gfx_draw_bitmap_checked (1, x, y, 0, bitmap, frame) exe
    // 0x22620 when not, as sub_89479 and sub_894DA call them
    void DrawBitmap(object? bitmap, int x, int y, int frame, bool present)
    {
    }

    /// <summary>The command bar window is taken away.</summary>
    // replaces sub_6BC8F (window, 1) as sub_6B8E7 calls it
    void CloseCommandBar()
    {
    }

    /// <summary>Reads an ICON chunk as a bitmap.</summary>
    /// <param name="icon">The ICON chunk id (0x5208 + spell, 0xBB8 + psionic power, 0x2B5F for an empty or unknown entry, or a text id the screen names).</param>
    /// <returns>The bitmap the host holds, or none when the game has no such chunk.</returns>
    // replaces vm_resource_read ('ICON' = 0x4E4F4349, id, &pointer) exe 0x29EA4 with the buffer it fills; the buffer's release (sub_3FB3C exe 0x34F3C) is the host's
    IPieceBitmap? LoadIcon(int icon) => null;

    /// <summary>Reads a BMP chunk as a bitmap.</summary>
    /// <param name="id">The BMP chunk id.</param>
    /// <returns>The bitmap the host holds, or none when the read failed.</returns>
    // replaces vm_resource_read ('BMP ' = 0x20504D42, id, &pointer) exe 0x29EA4 as the statistics screen's item lines call it
    IPieceBitmap? LoadBitmap(int id) => null;

    /// <summary>
    /// Draws a bitmap's first frame with its corner at a screen point, clipped to a rectangle of the screen: a sub-surface is made over the rectangle, the bitmap
    /// is drawn into it and the sub-surface is released.
    /// </summary>
    /// <param name="bitmap">The bitmap, as the host loaded it.</param>
    /// <param name="x">The left edge of the bitmap.</param>
    /// <param name="y">The top edge of the bitmap.</param>
    /// <param name="clipLeft">The left edge of the rectangle drawn into.</param>
    /// <param name="clipTop">The top edge.</param>
    /// <param name="clipRight">The right edge (inclusive).</param>
    /// <param name="clipBottom">The bottom edge (inclusive).</param>
    /// <returns>False when the sub-surface could not be made (nothing was drawn); the default draws nothing and answers true.</returns>
    // replaces sub_1C02D exe 0x1142D (GraphicsSurfaces.CreateSub, surface 1, answers -1 on failure), gfx_draw_bitmap_checked exe 0x22620 into the sub-surface and
    // sub_2D205 exe 0x22605 (GraphicsSurfaces.Release)
    bool DrawBitmapClipped(IPieceBitmap bitmap, int x, int y, int clipLeft, int clipTop, int clipRight, int clipBottom) => true;

    /// <summary>The class selection window of the class picker is taken away.</summary>
    // replaces sub_6BC8F (window 40B0:0004, 1) as sub_8E3CF calls it
    void CloseClassWindow()
    {
    }

    /// <summary>The window of the spell and power pickers (40B0:0000) is taken away.</summary>
    // replaces sub_6BC8F (window 40B0:0000, 1) as sub_8D3FA calls it
    void ClosePickerWindow()
    {
    }

    /// <summary>The spell and psionic screen's window (40BC:0000) is taken away.</summary>
    // replaces sub_6BC8F (window 40BC:0000, 1) as sub_8F9D3 calls it
    void CloseSpellWindow()
    {
    }

    /// <summary>The effect screen's window (DS:1FE8) is taken away.</summary>
    // replaces sub_6BC8F (window DS:1FE8, 0) as sub_8698A calls it
    void CloseEffectWindow()
    {
    }

    /// <summary>The host waits a number of ticks (the video retrace the original loops over).</summary>
    /// <param name="ticks">The number of ticks the original asks for.</param>
    // replaces sub_70F38 exe 0x67948 (replaced.csv: host frame pacing), as the pickers call it with 100
    void Delay(int ticks)
    {
    }

    /// <summary>Draws the portrait the text window currently has into the window it belongs to.</summary>
    // the host's side of sub_85F7F exe 0x7DEDF (PortraitPlacement.Where, which lives in the presentation layer: the portrait's place and frame), called with the current
    // portrait number (the word DS:1F0F, which the text window sets and the rules do not hold) as sub_8B01D calls it
    void DrawTextWindowPortrait()
    {
    }
}

/// <summary>The presentation that shows nothing.</summary>
public sealed class NullPartyPresentation : IPartyPresentation
{
    /// <summary>The one instance.</summary>
    public static NullPartyPresentation Instance { get; } = new();
}
