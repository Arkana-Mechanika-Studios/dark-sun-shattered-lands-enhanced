using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;

namespace DarkSun.Presentation;

/// <summary>
/// The state the drawing primitives of the 0x3E86B family share: the offset added to every primitive's coordinates, the surface they draw into, and the image
/// the display exchange has pending. The primitives themselves are the renderer's; this holds the cells they read and the rules that change them.
/// </summary>
// orig: the cells DS:A372 / DS:A370 (origin), DS:A37C (draw surface), DS:3CD2 with its copy at DS:246305 (pending image) and DS:A2DC (pending flag), written by
// sub_3E909, sub_3E927 and sub_3F36C; the initialiser sub_3E86B exe 0x33C6B (Initialise) and the clip region copies sub_3E8C5 exe 0x33CC5, sub_3E8E7 exe 0x33CE7,
// sub_3E94B exe 0x33D4B and sub_3E983 exe 0x33D83 (LoadClip, StoreClip, Save, Restore); tests: DrawContextTests
public sealed class DrawContext(GraphicsSurfaces surfaces) : IGuiDrawContext
{
    private const short FirstReleasableHandle = 2;

    /// <summary>The x offset added to every primitive's coordinates.</summary>
    // orig: DS:A372
    public short OriginX { get; private set; }

    /// <summary>The y offset added to every primitive's coordinates.</summary>
    // orig: DS:A370
    public short OriginY { get; private set; }

    /// <summary>The surface the primitives draw into; 0 and 1 are the two screen pages, which are never released.</summary>
    // orig: DS:A37C (every 0x3E9xx primitive passes it as the target)
    // UNCERTAIN: "draw surface" is read from how the primitives use it; the cell is initialised by sub_3E86B from a surface created with sub_1C02D.
    public short DrawSurface { get; set; }

    /// <summary>The image the display exchange has pending (a surface handle or a small constant).</summary>
    // orig: DS:3CD2; sub_3F3B7 compares it with DS:3CD0 and hands it to sub_39AF0
    // UNCERTAIN: the name; only the writes of sub_3F36C and sub_3E86B and the reads of sub_3F3B7 and sub_3EF20 were traced.
    public short PendingImage { get; private set; }

    /// <summary>The copy of <see cref="PendingImage"/> the exchange keeps in another cell.</summary>
    // orig: DS:246305
    // UNCERTAIN: no reader traced yet.
    public short PendingImageCopy { get; private set; }

    /// <summary>The word the exchange stores with the pending image; sub_3F3B7 tests it for zero.</summary>
    // orig: DS:A2DC
    // UNCERTAIN: the name.
    public short PendingFlag { get; private set; }

    /// <summary>The font the text primitives measure and draw with.</summary>
    // orig: DS:A378 (far pointer); sub_3E86B exe 0x33C6B (DrawContext.Initialise at start-up) loads it from the resident font pointer
    // UNCERTAIN: that the resident font is the GUI font FONT/100 (UiFont); the cell is read as the font base by sub_3F040, sub_3F08C, sub_3F0A4 and sub_3EF20.
    // DIVERGENCE: the original dereferences the pointer without a check; the members below throw InvalidOperationException while no font is set.
    public UiFont? ActiveFont { get; set; }

    /// <summary>The advance of a zero-terminated text in the active font: the sum of its characters' glyph widths, a 16-bit sum.</summary>
    /// <param name="text">the text; counting stops at the first zero byte or at the end of the span</param>
    // orig: sub_3F040 exe 0x34440 matched; tests: DrawContextTests
    // UNVERIFIED: no original case; ported from the matched C.
    // C: each character is a signed byte (the source reads a plain char), so 0x80 and above index below the glyph table as UiFont.GlyphWidth does; the sum is an int
    // (a 16-bit word) and wraps there.
    public short TextWidth(ReadOnlySpan<byte> text)
    {
        var font = RequireFont();
        short width = 0;
        foreach (var character in text)
        {
            if (character == 0)
            {
                break;
            }
            width = (short)(width + font.GlyphWidth((sbyte)character));
        }
        return width;
    }

    /// <summary>The height of the active font: the word at +2 of the font.</summary>
    // orig: sub_3F08C exe 0x3448C matched; tests: DrawContextTests
    // UNVERIFIED: no original case; ported from the matched C.
    // C: the original answers the word as a signed int.
    public short FontHeight => (short)RequireFont().Height;

    /// <summary>Sets the colour a character of the active font is plotted with; a colour of 0 is not plotted. The original answers 0 and callers ignore it.</summary>
    // the active font's colour entry is written by UiFont.SetColor, which is the port of sub_3F0A4; tests: DrawContextTests
    // UNVERIFIED: no original case; ported from the matched C.
    public void SetFontColor(int character, byte color) => RequireFont().SetColor(character, color);

    /// <summary>The clip list the primitives draw through: up to sixteen rectangles, each primitive clipped to every one of them in turn.</summary>
    // orig: the 138-byte region record the matched C of sub_3E86B exe 0x33C6B names mechanic_item_N_ae1995 (its rectangles are D_a2e8.. from +0x0A); cleared by
    // sub_3E86B, copied in by sub_3E8C5 exe 0x33CC5 and out by sub_3E8E7 exe 0x33CE7
    // UNCERTAIN: the data-segment address of the record (about DS:A2DE) is read from the rectangle symbols, not traced.
    public GuiRegion ClipRegion { get; } = new();

    /// <summary>The column the next glyph of a text is drawn at: the text cursor, which each glyph moves on by its width.</summary>
    // orig: DS:A376 (state_4356_A376), written by sub_3F0C4 exe 0x344C4 and sub_3EF20 exe 0x34320 (ClippedText)
    public short TextX { get; set; }

    /// <summary>The row the glyphs of a text are drawn at.</summary>
    // orig: DS:A374 (state_4356_A374), written by sub_3F0C4 exe 0x344C4 (ClippedText)
    public short TextY { get; set; }

    /// <summary>The clip rectangle the glyphs are cut to: the one clip rectangle the text is being drawn through.</summary>
    // orig: the rectangle at DS:A368 (mechanic_item_N_38b3af), set by sub_3F0C4 from each clip rectangle in turn and read by sub_3EF20 (ClippedText)
    public GuiRectangle GlyphClip { get; set; }

    /// <summary>The image the display exchange showed last; sub_3F3B7 does nothing while it equals <see cref="PendingImage"/>.</summary>
    // orig: DS:3CD0; written by sub_3E86B (zero), read by sub_3F3B7 and handed to sub_3F5F8
    // UNCERTAIN: the name; only the zero store of the initialiser and the reads of sub_3F3B7 were traced.
    public short ShownImage { get; private set; }

    /// <summary>
    /// Initialises the drawing context: a sub-surface of screen page 0 (a 2 x 2 window at the corner) becomes the draw surface, the shown and pending images
    /// are 0, the active font is the resident font, the clip list is emptied and the origin is (0, 0).
    /// </summary>
    /// <param name="residentFont">the font the original keeps in the far pointer cell it copies into the active font cell</param>
    /// <returns>0, or -1 when no surface could be made</returns>
    // orig: sub_3E86B exe 0x33C6B matched (sub_1C02D(0, 0L, 0x10001L) = GraphicsSurfaces.CreateSub(0, 0, 0, 1, 1); the clip list clear is sub_3D95E = GuiRegion.Clear);
    // tests: DrawContextTests
    // C: the surface handle is stored into the draw cell before it is compared with -1, so a failed creation leaves -1 there and touches nothing else. The
    // two long arguments are the words left, top (0L) and right, bottom (0x10001L, one each).
    public int Initialise(UiFont? residentFont)
    {
        DrawSurface = (short)surfaces.CreateSub(0, 0, 0, 1, 1);
        if (DrawSurface == -1)
        {
            return -1;
        }
        ShownImage = 0;
        PendingImage = 0;
        ActiveFont = residentFont;
        ClipRegion.Clear();
        OriginX = 0;
        OriginY = 0;
        return 0;
    }

    /// <summary>Loads the context's clip list from a caller's region; nothing happens when the region is missing.</summary>
    /// <returns>0 always</returns>
    // orig: sub_3E8C5 exe 0x33CC5 matched: sub_3D9D1(list, the context's region) = GuiRegion.Copy; tests: DrawContextTests
    public int LoadClip(GuiRegion? list)
    {
        GuiRegion.Copy(list, ClipRegion);
        return 0;
    }

    /// <summary>Copies the context's clip list out to a caller's region; nothing happens when the region is missing.</summary>
    /// <returns>0 always</returns>
    // orig: sub_3E8E7 exe 0x33CE7 matched: sub_3D9D1(the context's region, list) = GuiRegion.Copy; tests: DrawContextTests
    public int StoreClip(GuiRegion? list)
    {
        GuiRegion.Copy(ClipRegion, list);
        return 0;
    }

    /// <summary>Saves the context into a window's record: the clip list, then the origin.</summary>
    /// <returns>0 always</returns>
    // orig: sub_3E94B exe 0x33D4B matched: sub_3E8E7(window), then sub_3E927 into the words at +0x8A and +0x8C; tests: DrawContextTests
    // DIVERGENCE: a missing record throws; the original would store the origin through a null pointer plus 0x8A (into the data segment).
    public int Save(SavedDrawContext window)
    {
        ArgumentNullException.ThrowIfNull(window);
        StoreClip(window.Clip);
        (window.OriginX, window.OriginY) = GetOrigin();
        return 0;
    }

    /// <summary>Restores the context from a window's record: the clip list, then the origin.</summary>
    /// <returns>0 always</returns>
    // orig: sub_3E983 exe 0x33D83 matched: sub_3E8C5(window), then sub_3E909 with the words at +138 and +140; tests: DrawContextTests
    // DIVERGENCE: a missing record throws; the original would read the origin words from the data segment.
    public int Restore(SavedDrawContext window)
    {
        ArgumentNullException.ThrowIfNull(window);
        LoadClip(window.Clip);
        SetOrigin(window.OriginX, window.OriginY);
        return 0;
    }

    private UiFont RequireFont() => ActiveFont ?? throw new InvalidOperationException("No active font is set.");

    /// <summary>Sets the offset added to every primitive's coordinates; the original answers 0 and callers ignore it.</summary>
    // orig: sub_3E909 exe 0x33D09 matched (a0 into DS:A372, a2 into DS:A370)
    public void SetOrigin(int x, int y)
    {
        OriginX = (short)x;
        OriginY = (short)y;
    }

    /// <summary>Reads the offset back; the original writes the two words through far pointers and answers 0.</summary>
    // orig: sub_3E927 exe 0x33D27 matched (DS:A372 to the first pointer, DS:A370 to the second)
    public (short X, short Y) GetOrigin() => (OriginX, OriginY);

    /// <summary>
    /// Replaces the pending exchange state: the surface in the draw cell and the image in the pending cell are released first when their handles are above 1
    /// (the two screen pages stay), then the three arguments are stored.
    /// </summary>
    /// <param name="image">stored in both the pending-image cell and its copy</param>
    /// <param name="surface">stored as the draw surface</param>
    /// <param name="flag">stored in the pending-flag cell</param>
    // orig: sub_3F36C exe 0x3476C matched; the release is gfx_delete_surface (sub_1C0C5 exe 0x114C5)
    // C: the "above 1" tests are signed word compares, so a negative handle is never released; the draw surface is released before the pending image.
    public void SetPending(short image, short surface, short flag)
    {
        if (DrawSurface >= FirstReleasableHandle)
        {
            surfaces.Delete((ushort)DrawSurface);
        }
        if (PendingImage >= FirstReleasableHandle)
        {
            surfaces.Delete((ushort)PendingImage);
        }
        DrawSurface = surface;
        PendingImage = image;
        PendingImageCopy = image;
        PendingFlag = flag;
    }
}
