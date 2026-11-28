using DarkSun.Core.Frontend;

namespace DarkSun.Presentation;

/// <summary>
/// The pass every clipped drawing primitive of the 0x3E9xx family makes: the target rectangle is tested against the clip list's bounds, and for each clip
/// rectangle it touches the draw surface's four corners are set to that rectangle and the primitive draws, so nothing lands outside the clip list.
/// </summary>
// orig: the loop that sub_3E9B4, sub_3EAFD, sub_3EC46, sub_3ED8F and sub_3F28C each repeat in their bodies (only ClippedBitmapDraw, sub_3ED8F, is ported so far)
// the loop: sub_3F669 (GuiRectangles.Overlap) against the bounds at DS:A2E0, then for each rectangle below the count at DS:A2DE (an unsigned compare) sub_3F669 against the
// rectangle at DS:A2E8 + 8 * slot, sub_1DA3F, sub_1DA71, sub_1DA58 and sub_1DA8A (GraphicsSurfaces.SetLeft, SetTop, SetRight, SetBottom) on the surface DS:A37C
// (matched C of sub_3ED8F; read against its disassembly); tests: ClippedBitmapDrawTests
// DIVERGENCE: a draw surface that is not a slot of the table (the cell holds -1 after a failed initialisation) throws, as the surface getters do; the original
// writes the corners through a wild index.
public static class ClipPass
{
    /// <summary>Runs a primitive once for each clip rectangle the target touches, with the draw surface clipped to that rectangle.</summary>
    /// <param name="context">the drawing context: its clip list and draw surface</param>
    /// <param name="surfaces">the surface table whose corners the pass sets</param>
    /// <param name="target">the rectangle the primitive covers, already shifted by the origin</param>
    /// <param name="draw">the primitive's drawing, which reads the draw surface's corners</param>
    public static void Run(DrawContext context, GraphicsSurfaces surfaces, GuiRectangle target, Action draw) =>
        Run(context, surfaces, rectangle => GuiRectangles.Overlap(rectangle, target), draw);

    /// <summary>The same pass with the touch test of the primitive: the clip list's bounds and then each clip rectangle are tested with it.</summary>
    /// <param name="context">the drawing context: its clip list and draw surface</param>
    /// <param name="surfaces">the surface table whose corners the pass sets</param>
    /// <param name="touches">whether the primitive's target touches a rectangle (a rectangle against the target, or a point inside it)</param>
    /// <param name="draw">the primitive's drawing, which reads the draw surface's corners</param>
    // orig: sub_3F28C exe 0x3468C tests a point with sub_3BE19 (GuiRectangles.Contains) where the others test a rectangle with sub_3F669; the loop is the same
    public static void Run(DrawContext context, GraphicsSurfaces surfaces, Func<GuiRectangle, bool> touches, Action draw)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(surfaces);
        ArgumentNullException.ThrowIfNull(touches);
        ArgumentNullException.ThrowIfNull(draw);
        var region = context.ClipRegion;
        if (!touches(region.Bounds))
        {
            return;
        }
        for (var slot = 0; slot < region.Count; slot++)
        {
            var clip = region[slot];
            if (!touches(clip))
            {
                continue;
            }
            var surface = (ushort)context.DrawSurface;
            surfaces.SetLeft(surface, (short)clip.Left);
            surfaces.SetTop(surface, (short)clip.Top);
            surfaces.SetRight(surface, (short)clip.Right);
            surfaces.SetBottom(surface, (short)clip.Bottom);
            draw();
        }
    }
}
