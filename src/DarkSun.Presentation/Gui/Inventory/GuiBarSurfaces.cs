using DarkSun.Core.World.Inventory;

namespace DarkSun.Presentation.Gui.Inventory;

/// <summary>The sub-surfaces the slider bar clips its fill with, over the stack's surface table.</summary>
/// <param name="kit">the kit whose page the screen surface names</param>
// orig: sub_1C02D exe 0x1142D (GraphicsSurfaces.CreateSub), gfx_draw_bitmap_checked sub_2D220 exe 0x22620 and gfx_release_surface sub_2D205 exe 0x22605 for SliderBar sub_7B256;
// tests: GuiInventoryCanvasTests
// DIVERGENCE: the bar names the screen as surface 1 (SliderBar.Screen), the original's numbering; the stack's screen is its cursor's page (surface 0), so the parent 1 is that page. Any other
// parent is taken as it is
public sealed class GuiBarSurfaces(GuiInventoryKit kit) : IBarSurfaces
{
    private readonly GuiInventoryKit _kit = kit ?? throw new ArgumentNullException(nameof(kit));

    /// <inheritdoc />
    public int CreateSubSurface(int parent, int left, int top, int right, int bottom) =>
        _kit.Stack.Drawing.CreateSubSurface(parent == SliderBar.Screen ? _kit.Page : parent, left, top, right, bottom);

    /// <inheritdoc />
    public void DrawBitmap(int surface, int x, int y, IPieceBitmap bitmap, int frame)
    {
        if (bitmap is GuiPieceBitmap piece && (uint)frame < (uint)piece.Frames)
        {
            _kit.Stack.Drawing.DrawBitmap(surface, x, y, 0, piece.Bitmap, (uint)frame);
        }
    }

    /// <inheritdoc />
    public void ReleaseSurface(int surface) => _kit.Stack.Drawing.DeleteSurface(surface);
}
