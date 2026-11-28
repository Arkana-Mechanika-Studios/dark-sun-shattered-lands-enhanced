using DarkSun.Core.Frontend;
using DarkSun.Core.Items;
using DarkSun.Core.Objects;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

// The drawing of the secondary owner's six cells (overlay 193): a cell's redraw and the price label under it.
public sealed partial class SecondaryOwnerCells
{
    /// <summary>The display number of the first of the six cells (the inventory window draws cells 0x1E to 0x23 for the secondary owner).</summary>
    public const int FirstDisplayCell = 0x1E;

    // the price label: the format of the number (DS:2EF8, "%d$") and of its line (DS:2EFC, "%C%C%C%s"), the colours and the offsets from the cell's control
    private const int PriceFormat = 0x2EF8;
    private const int LineFormat = 0x2EFC;
    private const int PriceColor = 0x2D;
    private const int PriceShade = 0x11;
    private const int LabelOffset = 9;

    // the item record's value word (+6), the template's flag byte (+15, bit 2: the price is for one of a stack) and the stack's quantity byte (+2)
    private const int ItemValue = CombatRecords.ItemValue;

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    private IWindowCanvas Hud => World.HudText.Window ?? throw new InvalidOperationException("The main window is not set (DS:11A4 is null).");

    private GuiControls InventoryWindow => Window ?? throw new InvalidOperationException("The inventory window is not open (3B6A:003C is null).");

    /// <summary>
    /// Draws one of the six cells again: its frame, its secondary frame and, when the cell shows an item, the item and its price label.
    /// </summary>
    /// <param name="cell">The cell, 0 to 5.</param>
    // orig: sub_8B111 exe 0x83751 (matched C; a0 the cell): the overlay-175 stub 007A (sub_76DEB, CharacterInventory.DrawCell) and sub_76E9E
    // (CharacterInventory.DrawSecondaryFrame) for the cell's display number (cell + 0x1E); when the cell's word at DS:9408 + 2 * cell is not -1, the stub 0075
    // (sub_7702F, CharacterInventory.DrawCellItem) and sub_8B51B (DrawPriceLabel) for the same number. The statement "if (cell != 6)" in front of them has
    // no effect
    // C: the cell is a signed word; a cell outside 0 to 5 reads a word of the data segment before or after the cell words
    // DIVERGENCE: a cell outside 0 to 5 draws nothing. The cell word is compared with -1 as a word; the item drawn for the display number is whatever
    // CharacterInventory.DrawCellItem does for a number above 29 (it has no six-cell branch yet: the item's icon word is not set here, as sub_7702F does)
    public void RedrawCell(int cell)
    {
        if ((uint)cell >= Cells)
        {
            return;
        }
        var number = cell + FirstDisplayCell;
        var inventory = World.Inventory;
        inventory.DrawCell(number);
        inventory.DrawSecondaryFrame(number);
        if (CellNodes[cell] != Empty)
        {
            inventory.DrawCellItem(number);
            DrawPriceLabel(number);
        }
    }

    /// <summary>
    /// Writes the price under a cell: the item's value, multiplied by its quantity when its template counts a stack, with a dollar sign, centred on the point
    /// nine pixels right of the cell control's left edge and at the control's bottom edge, in the main window. A number outside the six cells draws nothing.
    /// </summary>
    /// <param name="cell">The cell's display number, 0x1E to 0x23.</param>
    // orig: sub_8B51B exe 0x83B5B (matched C; a0 the cell): the cell control's rectangle by the overlay-175 stub 0039 (sub_7869C, CellRectangles.TryGet, called with
    // the addresses of three locals, the second shared by the top and the right edge: the left edge is v2, the bottom edge v4); a number below 0x1E or from
    // 0x24 on ends the function; v2 += 9; the value is the word +6 of the item record the cell's graph row (DS:542E, the word +4 of the row) names, times the
    // quantity byte +2 when bit 2 of the template's byte +15 (the template is the word +10 of the record) is set; sub_2D532 formats it with "%d$" (DS:2EF8);
    // v2 -= sub_295F1 (the text's width) / 2; window_format_text of the main window DS:11A4 at (v2, v4) with the format "%C%C%C%s" (DS:2EFC) and the colours
    // 0, 0xFF, 0xFE, 0x2D, 0x14, 0x11
    // C: the value is a register int: the product is a 16-bit word, read signed; the width is halved as a C division (towards zero)
    // DIVERGENCE: a cell word outside the collected graph (it is -1 for an empty cell, which the caller never asks about) draws nothing; the original reads
    // beyond the graph. The rectangle is zeros when the inventory window lacks the cell's control (the original keeps the stack's words)
    public void DrawPriceLabel(int cell)
    {
        CellRectangles.TryGet(InventoryWindow, cell, out var rectangle);
        if (cell < FirstDisplayCell || cell >= FirstDisplayCell + Cells)
        {
            return;
        }
        var node = CellNodes[cell - FirstDisplayCell];
        if ((uint)node >= ObjectGraphs.Entries)
        {
            return;
        }
        var item = Records.Item(ObjectGraphs.Node(Graph, node).Index);
        var value = CombatRecords.Word(item, ItemValue);
        if ((Records.Template(CombatRecords.Word(item, CombatRecords.ItemType))[CombatRecords.TypeFlags2] & ItemTemplateFlags.Quantity) != 0)
        {
            value = (short)(value * item[CombatRecords.ItemCount]);
        }
        var text = PrintfFormatter.Format(Data.Text(PriceFormat), (int)value);
        var hud = Hud;
        hud.FormatText(rectangle.Left + LabelOffset - hud.TextWidth(text) / 2, rectangle.Bottom, Data.Text(LineFormat), 0, GuiColor.Transparent, GuiColor.Font, PriceColor,
            GuiColor.FontShade, PriceShade, text);
    }
}
