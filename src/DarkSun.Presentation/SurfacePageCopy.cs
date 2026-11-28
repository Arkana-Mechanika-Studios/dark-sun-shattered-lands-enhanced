namespace DarkSun.Presentation;

/// <summary>
/// The copy of a whole screen page: the first 16,000 bytes of one root surface's storage onto another's, all four planes at once, which for two pages of the
/// screen's size (320 x 200, 80 bytes a row) is every pixel of the page.
/// </summary>
/// <param name="surfaces">the surface table, which gives each handle's root and the root's width</param>
/// <param name="canvases">the pixels of the roots</param>
// orig: sub_24A90 exe 0x19E90 asm (segment 149E) and sub_3F5F8 exe 0x349F8 asm (segment 2F5F): two copies of one routine, so one implementation; the page restore of
// the screens (a saved copy of the page put back) and the display exchange; tests: SurfacePageCopyTests
public sealed class SurfacePageCopy(GraphicsSurfaces surfaces, SurfaceCanvases canvases)
{
    /// <summary>The bytes the original copies: 320 x 200 pixels at four pixels a byte.</summary>
    public const int Bytes = 0x3E80;

    private const int Planes = 4;

    /// <summary>
    /// Copies the first <see cref="Bytes"/> bytes of the source's root storage onto the destination's. A byte is a group of four pixels (one in each plane) of one
    /// row, the row being as many bytes as the root's width in groups of four; roots of different widths therefore receive the bytes in the order of their own
    /// rows. Whatever lies outside a root's canvas is left alone.
    /// </summary>
    /// <param name="source">the surface copied from (any surface: its root's storage is used)</param>
    /// <param name="destination">the surface copied onto</param>
    // orig: sub_24A90 exe 0x19E90 asm; sub_3F5F8 exe 0x349F8 asm: the destination is selected first and its backing base becomes the target segment, then the source
    // and its base the source segment; write mode 1 (latch copy) and the map mask 0xF for 0x3E80 byte copies from offset 0 to offset 0, then the mode restored. The
    // two selections leave the source's cells as the last selection
    // UNVERIFIED: no original case; ported from the symbolic assembly.
    // DIVERGENCE: the copy is of the roots' storage from its first byte, as the original's, but the group of four pixels starts at the root's left corner here;
    // a root whose left corner is not a multiple of four is shifted in the original. A root smaller than 0x3E80 bytes reads and writes its neighbours in the
    // original (the surface arena); here only the root's own pixels move.
    public void Copy(short source, short destination)
    {
        surfaces.Select((ushort)destination);
        var target = surfaces.Backing;
        surfaces.Select((ushort)source);
        var origin = surfaces.Backing;
        if (origin.Pitch == 0 || target.Pitch == 0)
        {
            return;
        }
        var (fromCanvas, toCanvas) = (canvases.Canvas((ushort)source), canvases.Canvas((ushort)destination));
        for (var at = 0; at < Bytes; at++)
        {
            var fromRow = Math.DivRem(at, origin.Pitch, out var fromColumn);
            var toRow = Math.DivRem(at, target.Pitch, out var toColumn);
            for (var plane = 0; plane < Planes; plane++)
            {
                var (sx, dx) = (fromColumn * Planes + plane, toColumn * Planes + plane);
                if (sx >= fromCanvas.Width || fromRow >= fromCanvas.Height || dx >= toCanvas.Width || toRow >= toCanvas.Height)
                {
                    continue;
                }
                var (s, d) = (fromRow * fromCanvas.Width + sx, toRow * toCanvas.Width + dx);
                toCanvas.Pixels[d] = fromCanvas.Pixels[s];
                toCanvas.Covered[d] = fromCanvas.Covered[s];
            }
        }
    }
}
