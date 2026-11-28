using DarkSun.Core.Frontend;

namespace DarkSun.Core.World.Inventory;

/// <summary>Where the cells of the inventory window lie.</summary>
public static class CellRectangles
{
    /// <summary>The first cell that has a control (cells 0..3 are the portraits).</summary>
    public const int FirstCell = 4;

    /// <summary>The cell whose control's left edge the window's pictures are placed from.</summary>
    public const int LeftCell = 6;

    /// <summary>The cell whose control's top edge the window's pictures are placed from.</summary>
    public const int TopCell = 5;

    /// <summary>The rectangle of the control of a cell of the inventory window.</summary>
    /// <param name="window">the inventory window (3B6A:003C)</param>
    /// <param name="cell">the cell: 4 and above have a control, 0x2BCC + cell</param>
    /// <param name="rectangle">left, top, right and bottom as the control keeps them (zeros when the window has no such control)</param>
    /// <returns>false for a cell below 4, which writes nothing; otherwise true</returns>
    // orig: sub_7869C exe 0x6F4DC (matched): sub_3B0F1 over the control 0x2BCC + cell, the four words written to the caller's four output words
    // in the order left, top, right, bottom (this method returns them together); the original lets the output words keep what they held for a cell
    // below 4 (a signed compare)
    public static bool TryGet(GuiControls window, int cell, out GuiRectangle rectangle)
    {
        ArgumentNullException.ThrowIfNull(window);
        rectangle = default;
        if ((short)cell < FirstCell)
        {
            return false;
        }
        window.GetRectangle(InventoryCells.ControlOfCell(cell), out rectangle);
        return true;
    }

    /// <summary>The point the inventory window's pictures (the portraits, the container markers) are placed from.</summary>
    /// <param name="window">the inventory window (3B6A:003C)</param>
    /// <returns>the left edge of cell 6's control and the top edge of cell 5's (zeros for a control the window lacks)</returns>
    // orig: the two sub_7869C calls (6 for the left, 5 for the top; the other output words are scratch) that open sub_7669A, sub_766EF, sub_6683D
    // and sub_6678B
    public static (int Left, int Top) PanelCorner(GuiControls window)
    {
        TryGet(window, LeftCell, out var left);
        TryGet(window, TopCell, out var top);
        return (left.Left, top.Top);
    }
}
