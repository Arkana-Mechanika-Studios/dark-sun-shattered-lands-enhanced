using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Presentation.Gui.Inventory;

/// <summary>
/// What the inventory operations show on the GUI stack: the refusal and hint lines in the description bar, the frames of the cells, the items in the cells and the portraits of the
/// selected member, drawn into the inventory window the screen's opener sets.
/// </summary>
/// <param name="kit">the kit of the stack</param>
/// <param name="world">the world whose inventory draws</param>
// orig: sub_772D1 exe 0x6E111 (the message: sub_7914D on the description control 0x2C06), sub_76DEB exe 0x6DC2B / sub_76E53 exe 0x6DC93 / sub_76E9E exe 0x6DCDE (the cell frames: the picture of
// the frame set, table index 8, at the cell control's left and top), sub_7702F exe 0x6DE6F (DrawCellItem below), sub_7669A exe 0x6D4DA and sub_766EF exe 0x6D52F (the portraits);
// tests: GuiCharacterScreensTests
// C: the message is also kept as CharacterScreens keeps it; the kept copy reaches only the host's status string
public sealed class GuiInventoryPresentation(GuiInventoryKit kit, GameWorld world) : IInventoryPresentation
{
    /// <summary>The picture of the interface table the cell frames are the frames of.</summary>
    public const int FrameSet = 8;

    /// <summary>The size of the box a cell's item icon is centred in.</summary>
    private const int BoxSize = 16;

    private const int DescriptionControl = HudText.DescriptionControl;

    private readonly GuiInventoryKit _kit = kit ?? throw new ArgumentNullException(nameof(kit));
    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The inventory window's canvas (3B6A:003C), set by the screen's opener; nothing is drawn while there is none.</summary>
    public GuiWindowCanvas? Window { get; set; }

    /// <summary>The portrait pictures of the selected member.</summary>
    public PartyPortraits? Portraits { get; set; }

    private IInventoryPresentation Screens => _world.Screens;

    /// <inheritdoc />
    public void Message(string text)
    {
        Screens.Message(text);
        if (Window is { } canvas)
        {
            _world.HudText.DrawDescription(canvas, DescriptionControl, text);
        }
    }

    /// <inheritdoc />
    public void DrawCellFrame(int cell, int bitmap)
    {
        if (Window is { } canvas && CellRectangles.TryGet(canvas.Controls, cell, out var rectangle))
        {
            // DIVERGENCE: drawn with the cursor off the page while it lies there (GuiStack.UnderCursor): a click's cell and legal-cell frames are drawn where the cursor stands (GitHub issue #15)
            _kit.Stack.UnderCursor(() => _kit.Pieces.Draw(FrameSet, rectangle.Left, rectangle.Top, bitmap));
        }
    }

    /// <summary>
    /// Draws the item of an occupied cell: the BMP its icon word names, centred in the 16 by 16 box a pixel inside the cell's corner when it fits, else clipped to that box at the corner.
    /// </summary>
    // orig: sub_7702F exe 0x6DE6F: sub_7869C(cell) gives the cell control's left and top (the other two edge words go to a scratch word); the icon word is made (CharacterInventory.CellIcon:
    // sub_7B837 when it is 0); vm_resource_read('BMP ', icon) (nothing is drawn when it reads nothing); gfx_bitmap_width / gfx_bitmap_height of frame 0; a bitmap of 16 by 16 or less is
    // drawn at (left + (16 - width) / 2 + 1, top + (16 - height) / 2 + 1) frame 0 with gfx_draw_bitmap_checked on surface 1; a larger one goes through a sub-surface of
    // (left + 1, top + 1, left + 16, top + 16) (sub_1C02D; none made: nothing is drawn and the routine ends) at (left + 1, top + 1), the surface freed (sub_2D205); DS:38D2 = 1 and the
    // bitmap freed (sub_3FB3C)
    // C: the centring is done in 16-bit words on the non-negative remainders of a bitmap of 16 or less
    // DIVERGENCE: the bitmap is not freed (the decoded picture is garbage collected); the page is the stack's one page, drawn with the cursor off it while it lies there
    // (GuiStack.UnderCursor: a click's item is drawn where the cursor stands, GitHub issue #15)
    public void DrawCellItem(int cell)
    {
        if (Window is not { } canvas)
        {
            return;
        }
        CellRectangles.TryGet(canvas.Controls, cell, out var rectangle);
        var icon = _world.Inventory.CellIcon(cell);
        if (cell < CellRectangles.FirstCell || icon == 0 || _kit.Resources.ReadBitmap(icon, false) is not { } picture)
        {
            return;
        }
        var (width, height) = (picture.Width(0), picture.Height(0));
        var (left, top) = ((short)rectangle.Left, (short)rectangle.Top);
        var drawing = _kit.Stack.Drawing;
        if (width <= BoxSize && height <= BoxSize)
        {
            _kit.Stack.UnderCursor(() => drawing.DrawBitmap(_kit.Page, (short)(left + ((BoxSize - width) >> 1) + 1), (short)(top + ((BoxSize - height) >> 1) + 1), 0, picture.Bitmap, 0));
        }
        else
        {
            var surface = drawing.CreateSubSurface(_kit.Page, left + 1, top + 1, left + BoxSize, top + BoxSize);
            if (surface < 0)
            {
                return;
            }
            _kit.Stack.UnderCursor(() => drawing.DrawBitmap(surface, left + 1, top + 1, 0, picture.Bitmap, 0));
            drawing.DeleteSurface(surface);
        }
        _kit.Stack.Cursor.RedrawPending = 1;
    }

    /// <inheritdoc />
    public void DrawPortraits(int actor)
    {
        if (Portraits is { } portraits)
        {
            portraits.DrawFrame();
            portraits.DrawPortrait();
        }
    }
}
