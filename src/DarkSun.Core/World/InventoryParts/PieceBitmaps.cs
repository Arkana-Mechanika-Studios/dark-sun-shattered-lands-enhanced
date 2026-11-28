namespace DarkSun.Core.World.Inventory;

/// <summary>A decoded bitmap of the interface's table of 46 pictures, as far as the drawing routines of overlay 176 use it.</summary>
// orig: the bitmap buffers sub_7BD24 returns; gfx_bitmap_width / gfx_bitmap_height (frame), gfx_draw_bitmap_checked(1, x, y, 0, bitmap, frame)
public interface IPieceBitmap
{
    /// <summary>The width of a frame in pixels.</summary>
    int Width(int frame);

    /// <summary>The height of a frame in pixels.</summary>
    int Height(int frame);

    /// <summary>Draws a frame on the screen surface (surface 1) with its top left corner at a point.</summary>
    void Draw(int x, int y, int frame);

    /// <summary>
    /// Draws a frame with its top left corner at a point through a sub-surface of the screen that holds the box from (left, top) to (right, bottom), so the
    /// picture shows only inside the box; when the sub-surface cannot be had the frame is drawn on the screen as <see cref="Draw"/> does.
    /// </summary>
    // orig: sub_1C02D(1, left, top, right, bottom), gfx_draw_bitmap_checked on that surface and sub_2D205, as the portrait box (<see cref="PortraitBox"/>) makes them
    // DIVERGENCE: a bitmap that does not clip (this default) draws the whole picture, as the original does when the sub-surface fails
    void DrawClipped(int x, int y, int frame, int left, int top, int right, int bottom) => Draw(x, y, frame);
}

/// <summary>Where the interface's table bitmaps come from.</summary>
// orig: the scratch file whose 47 offsets sit at DS:543D (mechanic_item 4c2405) and whose name is at DS:4C2F, built by sub_7BAB7 from three
// groups of BMP resources: indices 0..17 the ids of the word table at DS:1A5B, 18..31 the ids 20000 + n, 32..45 the ids sub_31735(300 + n) finds
// DIVERGENCE: the original copies the decoded resources into that file once and reads one back per use (sub_235F8); a host answers from the resources
public interface IPieceBitmapSource
{
    /// <summary>The bitmap of a table index (0..45), or null when it cannot be had (the allocation or the read failed).</summary>
    IPieceBitmap? Read(int index);
}

/// <summary>
/// The interface's table of pictures (window backgrounds and decorations, the container markers, portraits' frames): loading one by its index,
/// drawing one at a point or centred on it, and the two window callbacks that draw a background and a frame.
/// </summary>
// orig: overlay 176 sub_7BC93 exe 0x72FA3, sub_7BD24 exe 0x73034, sub_7BDAA exe 0x730BA, sub_7BE28 exe 0x73138, sub_7BE47 exe 0x73157
// (sub_7bc93_run.c, matched); tests: PieceBitmapsTests
public sealed class PieceBitmaps(IPieceBitmapSource source)
{
    /// <summary>How many pictures the table holds.</summary>
    // orig: the guard `index < 0x2E` of sub_7BC93 and sub_7BD24 (the table of offsets has one more word, the end of the last picture)
    public const int Count = 46;

    /// <summary>The picture a window callback draws as the window's background.</summary>
    public const int WindowBackground = 0;

    /// <summary>The picture set of the button and cell frames the party screens draw (the character, spell, effect and statistics screens and the pickers).</summary>
    public const int ScreenFrames = 8;

    /// <summary>The picture a window callback draws as the window's frame.</summary>
    public const int WindowFrame = 12;

    private readonly IPieceBitmapSource _source = source ?? throw new ArgumentNullException(nameof(source));

    /// <summary>Loads a picture by its table index.</summary>
    /// <returns>the bitmap, or null for an index of 46 or more or a failed read</returns>
    // orig: sub_7BD24 exe 0x73034 (matched): unsigned index below 0x2E; the size is the difference of two offsets, the buffer is allocated and filled
    // from the file, freed again on a failed read
    // C: the index is an unsigned 16-bit word, so a negative index is far above the table
    public IPieceBitmap? Load(int index) => (ushort)index < Count ? _source.Read((ushort)index) : null;

    /// <summary>Draws a picture with its top left corner at a point.</summary>
    // orig: sub_7BC93 exe 0x72FA3 (matched): sub_7BD24's work, then gfx_draw_bitmap_checked(1, x, y, 0, bitmap, frame)
    // DIVERGENCE: when the read fails the original leaks the buffer; nothing is left to free here
    public void Draw(int index, int x, int y, int frame)
    {
        Load(index)?.Draw(x, y, frame);
    }

    /// <summary>Draws a picture centred on a point.</summary>
    // orig: sub_7BDAA exe 0x730BA (matched): the frame's width and height halved (C division, towards zero) and taken off the point
    public void DrawCentred(int index, int x, int y, int frame)
    {
        if (Load(index) is not { } bitmap)
        {
            return;
        }
        var width = (short)bitmap.Width(frame);
        var height = (short)bitmap.Height(frame);
        bitmap.Draw((short)(x - width / 2), (short)(y - height / 2), frame);
    }

    /// <summary>The window callback that draws the background picture at the window's origin.</summary>
    /// <param name="left">the word at +150 of the window object</param>
    /// <param name="top">the word at +152 of the window object</param>
    /// <returns>0</returns>
    // orig: sub_7BE28 exe 0x73138 (matched)
    // UNCERTAIN: the two words at +150 and +152 of the window object are taken to be its origin
    public int DrawWindowBackground(int left, int top)
    {
        Draw(WindowBackground, left, top, 0);
        return 0;
    }

    /// <summary>The window callback that draws the frame picture at the window's origin.</summary>
    /// <returns>0</returns>
    // orig: sub_7BE47 exe 0x73157 (matched); the same words as <see cref="DrawWindowBackground"/>
    public int DrawWindowFrame(int left, int top)
    {
        Draw(WindowFrame, left, top, 0);
        return 0;
    }
}
