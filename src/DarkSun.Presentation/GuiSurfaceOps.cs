using DarkSun.Core.Frontend;

namespace DarkSun.Presentation;

/// <summary>
/// The surface operations the software cursor and the text highlight use, over the resident surface table and the pixels behind it.
/// </summary>
/// <param name="surfaces">the surface table</param>
/// <param name="canvases">the pixels of the surfaces</param>
// the routines it stands for: gfx_create_sub sub_1C02D exe 0x1142D (GraphicsSurfaces.CreateSub), gfx_surface_create sub_1BFA8 exe 0x113A8 (GraphicsSurfaces.Create),
// gfx_delete_surface sub_1C0C5 exe 0x114C5 (GraphicsSurfaces.Delete) and sub_1DBAE exe 0x12FAE (SurfaceCanvases.CopyPixels); tests: GuiSurfaceOpsTests
public sealed class GuiSurfaceOps(GraphicsSurfaces surfaces, SurfaceCanvases canvases) : IGuiSurfaceOps
{
    /// <inheritdoc />
    // C: the handle is a word (0xFFFF is -1 for the cursor's cells); the corners are signed words
    public short CreateSubSurface(int parent, int left, int top, int right, int bottom) =>
        (short)surfaces.CreateSub((ushort)parent, (short)left, (short)top, (short)right, (short)bottom);

    /// <inheritdoc />
    public short CreateSurface(int left, int top, int right, int bottom) =>
        (short)surfaces.Create((short)left, (short)top, (short)right, (short)bottom);

    /// <inheritdoc />
    public void DeleteSurface(int handle) => surfaces.Delete((ushort)handle);

    /// <inheritdoc />
    public void CopyPixels(int source, int destination) => canvases.CopyPixels((short)source, (short)destination);
}
