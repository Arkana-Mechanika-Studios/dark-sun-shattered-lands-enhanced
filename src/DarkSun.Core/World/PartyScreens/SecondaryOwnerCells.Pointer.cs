using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

// The pointer events of the secondary owner's six cells (overlay 193): the hover frame and description, the press and the item details.
public sealed partial class SecondaryOwnerCells
{
    // the frames of the frame set a cell is drawn with: affordable, not affordable (or empty), plain and pressed
    private const int AffordableFrame = 8;
    private const int UnaffordableFrame = 7;
    private const int PlainFrame = 5;
    private const int PressedFrame = 3;

    // the item details window's size (the corner is the window's position); the popup offset and sizes the details are placed with
    private const int DetailsWidth = 0x92;
    private const int DetailsHeight = 0x43;
    private const int DetailsOffset = 0x12;
    private const int DetailsPopupWidth = 0x6F;
    private const int DetailsPopupHeight = 0x43;

    // the empty cell's description
    private const int StoreText = 0x2ED2;

    /// <summary>
    /// The pointer callback of a secondary cell. The pointer entering draws a frame over the cell (the affordable one when the item's value does not exceed the party's money,
    /// the other when it does or the cell is empty; none while the open item details window covers a corner of the cell) and describes the item ("STORE" for an empty cell).
    /// Leaving draws the plain frame (unless the details cover a corner) after describing the held item. A press closes the details, draws the pressed frame and the cell's item
    /// and then buys through <see cref="PressCell"/>. The right button shows the cell's item details beside the cell.
    /// </summary>
    /// <param name="message">The cell control's message: the control in word 1 and the action in word 2 (<see cref="GuiPointerAction.Enter"/>, <see cref="GuiPointerAction.Leave"/>,
    /// <see cref="GuiPointerAction.Release"/>, <see cref="GuiPointerAction.RightRelease"/>).</param>
    /// <returns>0.</returns>
    // orig: sub_8A8E0 exe 0x82F20 (mechanical asm; the jump table behind the action table at overlay offset 0x54A read from the executable)
    // the cell's rectangle by 4265:0039
    // (CellRectangles.TryGet: left, top, right, bottom); the details window (40DF:0000) covers x from its word +0x96 to +0x92 further and y from its word +0x98 to +0x43
    // further. Enter (2): without details open, or when none of the rectangle's four corners (left top, left bottom, right top, right bottom, in that order) lies inside the
    // window, the frame 7 (an empty cell, or a value above the money as a signed dword) or 8 is drawn at the left and top (sub_78AC0, shown); then an occupied cell is
    // described (4265:002F, ItemHover.Describe of its display number) and an empty one gets the message DS:2ED2. Leave (4): a held item is described (4265:002F with 0); then
    // the same corner test and the frame 5 (sub_78AC0). Press (0x20): the display hold; the details are closed (sub_92316) and the window DS:11A4 drawn again (sub_364D8) when
    // open; sub_2932F; the frame 3 (gfx_draw_bitmap_checked); an occupied cell's item (4265:0075, CharacterInventory.DrawCellItem); sub_284FD (1); the message goes to sub_8B159
    // (<see cref="PressCell"/>). Right press (0x80): the item (the word +4 of the cell's node in DS:542E); the same close and frame 3 and item; sub_284FD (1); an occupied cell is
    // redrawn (sub_8B111), the details are opened (sub_91FC0) for the item at x = sub_6C296 (the left, 0x12, 0x6F) and y = sub_6C2B7 (the top, 0x12, 0x43), use flag 0;
    // sub_284FD (1)
    // C: the coordinates are signed words and compared with jg and jl; the money is a signed dword
    // DIVERGENCE: the details window's corner is the position OpenDetails was asked for (ItemUse.DetailsPosition); the presentation may have moved the window, which the rules
    // do not see. The display hold counter and sub_2932F (replaced.csv) are the host's. A cell outside 0 to 5 does nothing (the original reads words of the data segment)
    public int CellEvent(GuiMessage message)
    {
        var number = (short)(message.ControlId - ControlBase);
        var cell = number - FirstDisplayCell;
        if ((uint)cell >= Cells)
        {
            return 0;
        }
        CellRectangles.TryGet(InventoryWindow, number, out var rectangle);
        var details = World.ItemUse;
        var frames = World.ScreenWindow.Frames;
        var occupied = CellNodes[cell] != Empty;
        switch (message[2])
        {
            case GuiPointerAction.Enter:
                if (!details.DetailsOpen || !Covers(rectangle))
                {
                    var affordable = occupied && (short)CombatRecords.Word(Records.Item(ObjectGraphs.Node(Graph, CellNodes[cell]).Index), ItemValue) <= (int)State.Currency;
                    Presentation.DrawBitmap(frames, rectangle.Left, rectangle.Top, affordable ? AffordableFrame : UnaffordableFrame, present: true);
                }
                if (occupied)
                {
                    Describe(number);
                }
                else
                {
                    World.Inventory.Presentation.Message(Data.Text(StoreText));
                }
                return 0;
            case GuiPointerAction.Leave:
                if (State.HeldNode != -1)
                {
                    World.ItemHover.Describe(ItemHover.HeldCell);
                }
                if (!details.DetailsOpen || !Covers(rectangle))
                {
                    Presentation.DrawBitmap(frames, rectangle.Left, rectangle.Top, PlainFrame, present: true);
                }
                return 0;
            case GuiPointerAction.Release:
                ShowPressed(rectangle, number, occupied);
                PressCell(message);
                return 0;
            case GuiPointerAction.RightRelease:
                var item = occupied ? ObjectGraphs.Node(Graph, CellNodes[cell]).Index : 0;
                ShowPressed(rectangle, number, occupied);
                if (occupied)
                {
                    RedrawCell(cell);
                    var x = PopupPlacement.Horizontal(rectangle.Left, DetailsOffset, DetailsPopupWidth);
                    var y = PopupPlacement.Vertical(rectangle.Top, DetailsOffset, DetailsPopupHeight);
                    details.OpenDetails(item, x, y, 0);
                }
                Hud.Refresh();
                return 0;
            default:
                return 0;
        }
    }

    // describes the item of a cell through ItemHover (4265:002F, sub_772EA)
    // DUPLICATE: ItemHover keeps its own copy of the owner's graph (DS:542E) and of the cell words (DS:9408), which this type holds too; they are the same cells, so the
    // description is given what this type has
    private void Describe(int number)
    {
        var hover = World.ItemHover;
        hover.SecondaryGraph = Graph;
        CellNodes.CopyTo(hover.SecondaryNodes, 0);
        hover.Describe(number);
    }

    // the common start of a press and a right press: the details are closed (and the window drawn again), the pressed frame is drawn and the cell's item over it, and the
    // display is refreshed
    private void ShowPressed(GuiRectangle rectangle, int number, bool occupied)
    {
        if (World.ItemUse.DetailsOpen)
        {
            World.ItemUse.CloseDetails();
            Hud.Redraw();
        }
        Presentation.DrawBitmap(World.ScreenWindow.Frames, rectangle.Left, rectangle.Top, PressedFrame, present: false);
        if (occupied)
        {
            World.Inventory.DrawCellItem(number);
        }
        Hud.Refresh();
    }

    // whether the open details window covers one of the rectangle's corners: a corner is inside when x lies from the window's left to 0x92 further and y from its top to 0x43
    // further (signed words)
    private bool Covers(GuiRectangle rectangle)
    {
        var (left, top) = World.ItemUse.DetailsPosition;
        bool Inside(int x, int y) => (short)left <= (short)x && (short)(left + DetailsWidth) >= (short)x && (short)top <= (short)y && (short)(top + DetailsHeight) >= (short)y;
        return Inside(rectangle.Left, rectangle.Top) || Inside(rectangle.Left, rectangle.Bottom) || Inside(rectangle.Right, rectangle.Top)
            || Inside(rectangle.Right, rectangle.Bottom);
    }
}
