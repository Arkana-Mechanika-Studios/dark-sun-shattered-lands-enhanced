using DarkSun.Content.Graphics;
using DarkSun.Core.Cinematics;

namespace DarkSun.Presentation;

/// <summary>
/// The scratch surface that keeps the screen under a combat number or message: the 64 x 64 area at a point is copied into it before the text is drawn and copied back after,
/// and the cached picture of the digits goes with it when the presentation ends.
/// </summary>
/// <param name="surfaces">the surface table the scratch surface and the area sub-surfaces are made in</param>
/// <param name="copy">the pixel copy between surfaces (<see cref="SurfaceCanvases"/>)</param>
// orig: the combat overlay's background group: sub_8A037 exe 0x82597 (save), sub_8A0AC exe 0x8260C (restore), sub_8A106 exe 0x82666 (release), overlay 192 (matched); tests: CombatBackgroundTests
public sealed class CombatBackground(GraphicsSurfaces surfaces, ISurfaceCopy copy)
{
    private const short None = -1;
    private const short Size = 0x3F;
    private const short ScreenRight = Screen320.Width - 1;
    private const short ScreenBottom = Screen320.Height - 1;

    /// <summary>The scratch surface (a word at DS:2ECA); -1 for none.</summary>
    // orig: word DS:2ECA (state_4356_2ECA), made by the first save, freed by the release
    public short Scratch { get; private set; } = None;

    /// <summary>The cached picture of the digits the combat numbers are drawn with (a far pointer at DS:2EC6); null for none.</summary>
    // orig: far pointer DS:2EC6 (mechanic_item_N_512929, the name a hash, not the address), loaded by the number drawing (sub_8A13E, not ported yet) and freed by the release
    // UNCERTAIN: the picture is taken to be a bitmap resource of the GUI (the kind the other callers of the free sub_3FB3C hold); the routines that load it are not ported
    public Bitmap? Numbers { get; set; }

    /// <summary>Copies the area at a point of a surface into the scratch surface, making that first if there is none.</summary>
    /// <param name="surface">the surface to take the area from</param>
    /// <param name="x">the area's left</param>
    /// <param name="y">the area's top</param>
    // orig: sub_8A037 exe 0x82597 matched (surface, x, y): while DS:2ECA is -1 it is made (sub_1BFA8 0, 0, 63, 63) and a failure ends the routine; the area is (x, y) to (x + 64, y + 64) with the right
    // edge clamped to 319 when it reaches 320 and the bottom to 199 when it reaches 200; a sub-surface of it (sub_1C02D) is copied (sub_2D163) into the scratch surface and released; a sub-surface
    // that cannot be made ends the routine
    // C: the corners are 16-bit words compared signed
    // UNVERIFIED: no original case; ported from the matched C
    public void Save(short surface, short x, short y)
    {
        if (Scratch == None && (Scratch = (short)surfaces.Create(0, 0, Size, Size)) == None)
        {
            return;
        }
        var area = Area(surface, x, y);
        if (area == None)
        {
            return;
        }
        copy.Copy(area, Scratch);
        surfaces.Release(area);
    }

    /// <summary>Copies the scratch surface back onto the area at a point of a surface; nothing happens without a scratch surface.</summary>
    /// <param name="surface">the surface to put the area back on</param>
    /// <param name="x">the area's left</param>
    /// <param name="y">the area's top</param>
    // orig: sub_8A0AC exe 0x8260C matched (surface, x, y): without DS:2ECA nothing happens; the same area as the save is made as a sub-surface, the scratch surface is copied onto it and it is released
    // UNVERIFIED: no original case; ported from the matched C
    public void Restore(short surface, short x, short y)
    {
        if (Scratch == None)
        {
            return;
        }
        var area = Area(surface, x, y);
        if (area == None)
        {
            return;
        }
        copy.Copy(Scratch, area);
        surfaces.Release(area);
    }

    /// <summary>Ends the presentation: the cached digits are freed and the scratch surface is released.</summary>
    // orig: sub_8A106 exe 0x82666 matched (): DS:2EC6, if set, becomes the answer of the free sub_3FB3C (0); DS:2ECA, unless -1, is released (sub_2D205) and set to -1
    // differential present-v1-1: 64 of 64 equal
    public void Release()
    {
        Numbers = null;
        if (Scratch != None)
        {
            surfaces.Release(Scratch);
            Scratch = None;
        }
    }

    // the sub-surface of the 64 x 64 area as the C int: -1 for FFFF (see GraphicsSurfaces.CreateSub)
    private short Area(short surface, short x, short y)
    {
        var right = (short)(x + 0x40);
        var bottom = (short)(y + 0x40);
        if (right >= ScreenRight + 1)
        {
            right = ScreenRight;
        }
        if (bottom >= ScreenBottom + 1)
        {
            bottom = ScreenBottom;
        }
        return (short)surfaces.CreateSub((ushort)surface, x, y, right, bottom);
    }
}
