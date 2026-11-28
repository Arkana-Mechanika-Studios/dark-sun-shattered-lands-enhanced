using DarkSun.Content.Graphics;
using DarkSun.Core.Cinematics;

namespace DarkSun.Presentation;

/// <summary>
/// The two interface panels the world view carries: the frame panel at (10, 10) and, once a party is in play, the name plate at (215, 4). Each panel is
/// drawn over the view, so the original keeps a copy of the view under it in an off-screen surface; this class saves that copy and puts it back, whole or
/// clipped to a changed rectangle of the view.
/// </summary>
/// <param name="surfaces">the surface table the panels' surfaces and the page sub-surfaces are made in</param>
/// <param name="copy">the pixel copy between surfaces (<see cref="SurfaceCanvases"/>)</param>
// orig: the panel group of seg_191f: sub_2994A exe 0x1ED4A, sub_299CD exe 0x1EDCD, sub_29BBA exe 0x1EFBA, sub_295F1 exe 0x1E9F1 (matched); tests: InterfacePanelsTests
// The drawing of the frame panel's picture (sub_2956E) is InterfaceFrame, the name plate (sub_2962B) is NamePlate and the redraw over both (sub_29908) is InterfacePanelDraw.
public sealed class InterfacePanels(GraphicsSurfaces surfaces, ISurfaceCopy copy)
{
    private const short None = -1;
    private const short FrameLeft = 0xA;
    private const short FrameTop = 0xA;
    private const short FrameRight = 0x26;
    private const short FrameBottom = 0x1A;
    private const short PlateLeft = 0xD7;
    private const short PlateTop = 4;
    private const short PlateRight = 0x13B;
    private const short PlateBottom = 0x26;
    private const short ScreenRight = Screen320.Width - 1;
    private const short ScreenBottom = Screen320.Height - 1;

    /// <summary>The surface that holds the view under the frame panel (a word at DS:1170); -1 for none.</summary>
    // orig: word DS:1170 (state_4356_1170), the destination of the save and the source of the restore
    // UNCERTAIN: the host makes the surface (GuiInterface creates it as a 28 x 16 surface); its corners are taken to start at (0, 0) as the restore's sub-surface rectangle implies
    public short FrameBackground { get; set; } = None;

    /// <summary>The surface that holds the view under the name plate (a word at DS:1172); -1 for none.</summary>
    // orig: word DS:1172 (state_4356_1172), the destination of the save and the source of the restores
    public short PlateBackground { get; set; } = None;

    /// <summary>The party mode word: with 0 or 1 there is no name plate, with any other value there is.</summary>
    // orig: the word _mechanic_item_09039c (file offset 0x3CBF9, save block 43)
    // UNCERTAIN: only its being 0 or 1 is known from these routines; its meaning is not
    public short PartyMode
    {
        get => PartyModeSource?.Invoke() ?? _partyMode;
        set => _partyMode = value;
    }

    /// <summary>Where the party mode word is read from when the game keeps it elsewhere (the world's mode register); none uses the property's own value.</summary>
    // orig: the word DS:09039C is the world's mode register (save block 43, register slot 0x20: 0 outside combat, 1 when it starts, 2 and up while it runs)
    public Func<short>? PartyModeSource { get; set; }

    private short _partyMode;

    /// <summary>Whether the name plate was drawn over the view since it was last restored: 1 after a plate was drawn, back to 0 by the restore.</summary>
    // orig: word DS:0D60 (state_4356_0D60), set to 1 by the plate drawing (sub_2962B, NamePlate) and tested and cleared by the plate restore
    public short PlateDrawn { get; set; }

    private bool HasPlate => PartyMode != 0 && PartyMode != 1;

    /// <summary>The width of a text in pixels: the sum of its glyphs' widths up to the terminating zero, 0 for no text.</summary>
    /// <param name="font">the active font</param>
    /// <param name="text">the text; an empty span stands for a null pointer</param>
    // orig: sub_295F1 exe 0x1E9F1 matched (the sum of gfx_glyph_width over the bytes up to the zero; Font.Width is that routine)
    // UNVERIFIED: no original case; the sum is Font.TextWidth, the same loop as sub_38529 and sub_3855D
    public static int TextWidth(Font font, ReadOnlySpan<byte> text)
    {
        ArgumentNullException.ThrowIfNull(font);
        return font.TextWidth(text);
    }

    /// <summary>
    /// Saves the view under the panels: the frame panel's rectangle of the page is copied into <see cref="FrameBackground"/> and, with a name plate, the
    /// plate's rectangle into <see cref="PlateBackground"/>.
    /// </summary>
    /// <param name="page">the surface that shows the view</param>
    // orig: sub_2994A exe 0x1ED4A matched: a sub-surface of the page at (10, 10)-(38, 26), copied to DS:1170 and released; with a plate (the party mode not 0 or 1)
    // another at (215, 4)-(315, 38), copied to DS:1172; a sub-surface that cannot be made ends the routine
    public void SaveBackground(short page)
    {
        var area = Sub(page, FrameLeft, FrameTop, FrameRight, FrameBottom);
        if (area == None)
        {
            return;
        }
        copy.Copy(area, FrameBackground);
        surfaces.Release(area);
        if (!HasPlate)
        {
            return;
        }
        if ((area = Sub(page, PlateLeft, PlateTop, PlateRight, PlateBottom)) == None)
        {
            return;
        }
        copy.Copy(area, PlateBackground);
        surfaces.Release(area);
    }

    /// <summary>
    /// Puts the saved view back under the part of the panels that a changed rectangle of the view touches. The rectangle is given by the view's offset:
    /// the panels sit at their screen position minus the offset.
    /// </summary>
    /// <param name="page">the surface that shows the view</param>
    /// <param name="x">the view offset on x</param>
    /// <param name="y">the view offset on y</param>
    // orig: sub_299CD exe 0x1EDCD matched: for each panel the rectangle (panel corner - offset) is cut from the page and the matching rectangle from the saved
    // surface (the part lost to the left of or above the page is skipped there), both are made as sub-surfaces, the saved one is copied to the page and both are released
    // C: everything is a 16-bit int. A corner past the page's right or bottom edge (an offset below -281 or -145) does not clamp the frame panel's right and bottom
    // to the page's edge but to 0, which the original passes on as a rectangle all the same.
    // The release at the end runs on the handles of the last attempt, including the ones the frame panel's block released already; releasing a free slot
    // does nothing, so this is harmless unless the plate's block took the same slots again, in which case it releases them once.
    public void RestoreBackground(short page, short x, short y)
    {
        short pageArea = None, backgroundArea = None;
        RestoreBoth(page, x, y, ref pageArea, ref backgroundArea);
        if (pageArea != None)
        {
            surfaces.Release(pageArea);
        }
        if (backgroundArea != None)
        {
            surfaces.Release(backgroundArea);
        }
    }

    private void RestoreBoth(short page, short x, short y, ref short pageArea, ref short backgroundArea)
    {
        var left = (short)(FrameLeft - x);
        short savedLeft = 0;
        if (left < 0)
        {
            savedLeft = (short)(0 - left);
            left = 0;
        }
        var top = (short)(FrameTop - y);
        short savedTop = 0;
        if (top < 0)
        {
            savedTop = (short)(0 - top);
            top = 0;
        }
        var right = (short)(FrameRight - x);
        short savedRight = 0x1B;
        if (right > ScreenRight)
        {
            savedRight = (short)(0x1C - right + ScreenRight);
            right = 0;
        }
        var bottom = (short)(FrameBottom - y);
        short savedBottom = 0xF;
        if (bottom > ScreenBottom)
        {
            savedBottom = (short)(0x10 - bottom + ScreenBottom);
            bottom = 0;
        }
        if (!(bottom < 0 || right < 0))
        {
            if ((pageArea = Sub(page, left, top, right, bottom)) == None || (backgroundArea = Sub(FrameBackground, savedLeft, savedTop, savedRight, savedBottom)) == None)
            {
                return;
            }
            copy.Copy(backgroundArea, pageArea);
            surfaces.Release(pageArea);
            surfaces.Release(backgroundArea);
        }
        if (!HasPlate)
        {
            return;
        }
        left = (short)(PlateLeft - x);
        savedLeft = 0;
        if (left < 0)
        {
            savedLeft = (short)(0 - left);
            left = 0;
        }
        top = (short)(PlateTop - y);
        savedTop = 0;
        if (top < 0)
        {
            savedTop = (short)(0 - top);
            top = 0;
        }
        right = (short)(PlateRight - x);
        savedRight = 0x63;
        if (right > ScreenRight)
        {
            savedRight = (short)(0x64 - right + ScreenRight);
            right = ScreenRight;
        }
        bottom = (short)(PlateBottom - y);
        savedBottom = 0x21;
        if (bottom > ScreenBottom)
        {
            savedBottom = (short)(0x22 - bottom + ScreenBottom);
            bottom = ScreenBottom;
        }
        if (bottom < 0 || right < 0 || (pageArea = Sub(page, left, top, right, bottom)) == None || (backgroundArea = Sub(PlateBackground, savedLeft, savedTop, savedRight, savedBottom)) == None)
        {
            return;
        }
        copy.Copy(backgroundArea, pageArea);
    }

    /// <summary>Puts the saved view back under the name plate on both pages, once after the plate was drawn.</summary>
    // orig: sub_29BBA exe 0x1EFBA matched: only while DS:0D60 is 1, which it clears; a sub-surface of page 0 and one of page 1 at (215, 4)-(315, 38) get DS:1172 copied
    // onto them and are released; a sub-surface that cannot be made ends the routine
    public void RestorePlate()
    {
        if (PlateDrawn != 1)
        {
            return;
        }
        PlateDrawn = 0;
        for (short page = 0; page <= 1; page++)
        {
            var area = Sub(page, PlateLeft, PlateTop, PlateRight, PlateBottom);
            if (area == None)
            {
                return;
            }
            copy.Copy(PlateBackground, area);
            surfaces.Release(area);
        }
    }

    // the sub-surface creation as the C int: -1 for FFFF (see GraphicsSurfaces.CreateSub)
    private short Sub(short parent, short left, short top, short right, short bottom) =>
        (short)surfaces.CreateSub((ushort)parent, left, top, right, bottom);
}
