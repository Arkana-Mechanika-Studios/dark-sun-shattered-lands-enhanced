namespace DarkSun.Presentation;

/// <summary>The VGA palette registers and the vertical retrace, as the screen fades use them.</summary>
public interface IFadePalette
{
    /// <summary>The three six-bit components of a palette colour.</summary>
    // orig: sub_1C2CF exe 0x116CF (near CS:2ACF, the pointer-argument read of a DAC entry; the cinematics' ReadPaletteEntry is its twin sub_1C2A7)
    (byte Red, byte Green, byte Blue) Read(int index);

    /// <summary>Sets a palette colour.</summary>
    // orig: sub_1C28C exe 0x1168C (near CS:2A8C)
    void Write(int index, byte red, byte green, byte blue);

    /// <summary>Waits for the vertical retrace (the pace of the fade).</summary>
    // orig: gfx_wait_retrace_near (near CS)
    void WaitRetrace();
}

/// <summary>
/// The two palette fades of the screen pages: every colour a surface's rectangle uses is ramped to one colour (fade out) or from it (fade in), a
/// step a retrace, the largest colour distance in steps.
/// </summary>
/// <param name="surfaces">the surface table, which gives each handle its rectangle</param>
/// <param name="canvases">the pixels of the roots (the copy of the fade in)</param>
/// <param name="painter">the pixel reads</param>
/// <param name="palette">the palette registers</param>
// orig: sub_1E7EB exe 0x13BEB and sub_1E409 exe 0x13809 (matching/assembly/mechanical/seg_0980, symbolic assembly); their callers are the story scenes
// sub_60FBE (StoryScenes), the front-end screen preparation sub_2849C / sub_277F3 and the overlay 156 screens; tests: ScreenFadesTests
// DIVERGENCE: the original collects the colours by reading the planes of the surface's backing store in groups of four pixels; here the pixels of the rectangle are
// read one by one (the two agree for a rectangle whose left corner is a multiple of four, the screen pages and their windows at such columns)
public sealed class ScreenFades(GraphicsSurfaces surfaces, SurfaceCanvases canvases, SurfacePainter painter, IFadePalette palette)
{
    /// <summary>
    /// Fades every colour the rectangle of a surface uses to one palette colour (the screens are faded to black with colour 0), one step a retrace, until every
    /// component has reached it.
    /// </summary>
    /// <param name="surface">the surface whose colours are faded</param>
    /// <param name="colour">the palette index whose colour is the target</param>
    // orig: sub_1E7EB exe 0x13BEB asm (surface, colour; the callers pass the long 0L, so colour 0): the target is read first, the surface is selected and the colours its
    // rectangle uses collected (none: return at once, nothing waited for); one retrace wait, then each used colour's components are read, ascending, with a retrace
    // wait before every colour whose list position has bit 4 clear (counting down from the last); the distance of each component to the target sets its direction
    // and step count, the largest is the number of passes; each pass adds the distance to a counter that starts at half the largest and, when the counter passes the
    // largest, subtracts it and moves the component one step; then one retrace wait and every used colour is written
    // C: components are the DAC's six bits; a pass count of 0 (every colour already at the target) writes nothing at all
    // differential present-v1-2: 128 of 128 equal (the palette and the log of DAC writes; sub-surfaces at a column that is a multiple of four)
    public void FadeToColour(short surface, ushort colour)
    {
        var target = palette.Read((byte)colour);
        var used = Used(surface);
        if (used.Count == 0)
        {
            return;
        }
        palette.WaitRetrace();
        var current = ReadColours(used);
        Ramp(used, current, Repeat(target, used.Count));
    }

    /// <summary>
    /// Fades in what was drawn on a surface: the colours its rectangle uses go to the colour of the top-left pixel of the destination (black), the picture is copied
    /// onto the destination, and the colours are ramped back to what they were.
    /// </summary>
    /// <param name="source">the surface holding the picture, whose colours are faded</param>
    /// <param name="destination">the surface the picture is copied onto; its top-left pixel's colour is the one faded from</param>
    // orig: sub_1E409 exe 0x13809 asm (the callers pass the long 1L, so source 1 and destination 0): the colour of the top-left pixel of the destination (sub_1C418,
    // SurfacePainter.GetPixel) is read from the palette; the used colours of the source are collected (none: return before anything is copied); one retrace wait; each
    // colour's components are read and the colour is set to the target at once; the copy sub_1DBAE (source, destination) (SurfaceCanvases.CopyPixels); then the ramp of
    // FadeToColour runs the other way, from the target up to the saved components
    // differential present-v1-2: 128 of 128 equal (the palette and the log of DAC writes; sub-surfaces at a column that is a multiple of four)
    public void FadeIn(short source, short destination)
    {
        surfaces.Select((ushort)destination);
        var corner = painter.GetPixel(destination, surfaces.Active.Left, surfaces.Active.Top);
        var target = palette.Read((byte)corner);
        var used = Used(source);
        if (used.Count == 0)
        {
            return;
        }
        palette.WaitRetrace();
        var original = ReadColours(used, target);
        canvases.CopyPixels(source, destination);
        Ramp(used, Repeat(target, used.Count), original);
    }

    // the colours the surface's rectangle holds, ascending: the used-flag table of the original, scanned over the rectangle (width from the corners, rows to the bottom)
    private List<byte> Used(short surface)
    {
        surfaces.Select((ushort)surface);
        var view = surfaces.Active;
        var flags = new bool[256];
        for (var y = view.Top; y <= view.Bottom; y++)
        {
            for (var x = view.Left; x <= view.Right; x++)
            {
                var colour = painter.GetPixel(surface, x, y);
                if (colour < 256)
                {
                    flags[colour] = true;
                }
            }
        }
        var used = new List<byte>();
        for (var colour = 0; colour < 256; colour++)
        {
            if (flags[colour])
            {
                used.Add((byte)colour);
            }
        }
        return used;
    }

    // the components of the used colours in the original's order (the last list position first, which is the lowest colour), each read after a retrace wait when the
    // position's bit 4 is clear; with a clearing colour each is set to it as soon as it is read
    private byte[] ReadColours(List<byte> used, (byte Red, byte Green, byte Blue)? clearTo = null)
    {
        var components = new byte[used.Count * 3];
        for (var position = used.Count - 1; position >= 0; position--)
        {
            if ((position & 0x10) == 0)
            {
                palette.WaitRetrace();
            }
            var record = used.Count - 1 - position;
            var (red, green, blue) = palette.Read(used[record]);
            (components[record * 3], components[record * 3 + 1], components[record * 3 + 2]) = (red, green, blue);
            if (clearTo is var (r, g, b))
            {
                palette.Write(used[record], r, g, b);
            }
        }
        return components;
    }

    private static byte[] Repeat((byte Red, byte Green, byte Blue) colour, int count)
    {
        var components = new byte[count * 3];
        for (var record = 0; record < count; record++)
        {
            (components[record * 3], components[record * 3 + 1], components[record * 3 + 2]) = colour;
        }
        return components;
    }

    // moves every component of `moving` to the one of `goal`, the largest distance in passes: the distance adds to a counter (started at half the largest) and
    // when the counter passes the largest it is reduced by it and the component takes one step; each pass waits for the retrace and writes every used colour
    private void Ramp(List<byte> used, byte[] moving, byte[] goal)
    {
        var steps = new int[moving.Length];
        var distance = new int[moving.Length];
        var largest = 0;
        for (var k = 0; k < moving.Length; k++)
        {
            steps[k] = moving[k] >= goal[k] ? -1 : 1;
            distance[k] = Math.Abs(moving[k] - goal[k]);
            largest = Math.Max(largest, distance[k]);
        }
        var counter = new int[moving.Length];
        Array.Fill(counter, largest >> 1);
        for (var pass = 0; pass < largest; pass++)
        {
            for (var k = 0; k < moving.Length; k++)
            {
                var next = counter[k] + distance[k];
                if (next > largest)
                {
                    next -= largest;
                    moving[k] = (byte)(moving[k] + steps[k]);
                }
                counter[k] = next;
            }
            palette.WaitRetrace();
            for (var record = 0; record < used.Count; record++)
            {
                palette.Write(used[record], moving[record * 3], moving[record * 3 + 1], moving[record * 3 + 2]);
            }
        }
    }
}
