using DarkSun.Core.Frontend;
using DarkSun.Core.Items;
using DarkSun.Core.Objects;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

// The secondary owner's panel beside the character inventory (overlay 193): its redraw, a click on one of its cells (the purchase) and the SELL button.
public sealed partial class SecondaryOwnerCells
{
    /// <summary>The control of the SELL button.</summary>
    public const int SellButton = 0x33F8;

    /// <summary>The control of the first cell (the cell's display number is 0x2BCC less than its control's id).</summary>
    public const int ControlBase = 0x2BCC;

    /// <summary>The money bar the purchase and the sale write the party's money into; the host sets it.</summary>
    // the money bar of sub_76BD2 (MoneyBar.Draw)
    public MoneyBar? Money { get; set; }

    // the panel's pictures: the interface bitmap 2 at (0xE9, 4) and the BMP resource 0x2EE0 at (0xFC, 0xB)
    private const int PanelBitmap = 2;
    private const int PanelX = 0xE9;
    private const int PanelY = 4;
    private const int ArtResource = 0x2EE0;
    private const int ArtX = 0xFC;
    private const int ArtY = 0xB;
    private const int NormalDraw = 0;

    // the frames of the frame set: the one over a cell while the cursor holds an item
    private const int HeldFrame = 6;

    // the texts of the data segment
    private const int NoDeal = 0x2ED8;
    private const int Sold = 0x2EE1;
    private const int NotEnough = 0x2EE7;
    private const int CouldNotSell = 0x2F05;
    private const int OfferFormat = 0x2F1A;
    private const int TakeIt = 0x2F2C;
    private const int LeaveIt = 0x2F34;

    // the answer of the offer's menu that takes the offer
    private const int TakenAnswer = 1;

    // the item record's icon word, and the two meanings the sentinel 9999 (ObjectStore.NoObject) has here: "no icon drawn yet" in an icon word,
    // "not for sale" in a value word
    private const int IconField = CombatRecords.ItemIcon;
    private const int NoIcon = ObjectStore.NoObject;
    private const int Unsellable = ObjectStore.NoObject;
    private const int HeldInputMode = 3;

    private ItemTrade Trade => World.ItemTrade;

    private IPartyPresentation Presentation => World.PartyPresentation;

    /// <summary>
    /// Draws the panel again: the panel's bitmap, the paging and SELL buttons, the art bitmap, the current portrait of the text window and the six cells, then the display
    /// is refreshed.
    /// </summary>
    // orig: sub_8B01D exe 0x8365D (matched C)
    // the display hold (replaced); sub_7BC93 (2, 0xE9, 4, 0) (the interface bitmap, IPartyPresentation); sub_3A5F6 (GuiControls.DrawButton,
    // mode 0) over sub_357AE (GuiControls.Find, the tag "BUTN") for the controls 0x33F7 and 0x33F8; the BMP resource 0x2EE0 (vm_resource_read) drawn at (0xFC, 0xB) with
    // gfx_draw_bitmap_checked and freed when it was read; sub_85F7F (DS:1F0F) draws the text window's portrait; sub_8B111 for the cells 0 to 5; sub_284FD (0)
    // DIVERGENCE: the display hold counter (DS:0BB8) is the host's; the buttons are drawn only when the party screens have a GUI manager (PartyGui); the memory of the bitmap is
    // the runtime's
    public void RedrawPanel()
    {
        Presentation.DrawInterfaceBitmap(PanelBitmap, PanelX, PanelY, NormalDraw);
        var gui = World.PartyGui;
        gui?.DrawButton(InventoryWindow, PageButton, NormalDraw);
        gui?.DrawButton(InventoryWindow, SellButton, NormalDraw);
        if (Presentation.LoadBitmap(ArtResource) is { } art)
        {
            Presentation.DrawBitmap(art, ArtX, ArtY, NormalDraw, present: false);
        }
        Presentation.DrawTextWindowPortrait();
        for (var cell = 0; cell < Cells; cell++)
        {
            RedrawCell(cell);
        }
        Hud.Refresh();
    }

    /// <summary>
    /// A press on a cell. With an item held the cell is only marked ("NO DEAL!"). Otherwise an occupied cell is bought: its value (times the quantity for a stack) is taken
    /// from the party's money and the item goes to the cursor, or [NotEnoughMoney] is shown. Then the owner is numbered again, the panel drawn again and the cursor and the
    /// legal cells set for what is held.
    /// </summary>
    /// <param name="message">The cell control's message: the control in word 1.</param>
    // orig: sub_8B159 exe 0x83799 (mechanical asm)
    // the cell is the control less 0x2BCC less 0x1E: the cell's rectangle (4265:0039, CellRectangles.TryGet); the display hold;
    // sub_8B01D; with DS:17A0 not -1: the message DS:2ED8 (4265:0070), the frame set's frame 6 drawn at the rectangle's left and top (gfx_draw_bitmap_checked, not shown) and,
    // for an occupied cell, sub_8B111; the function ends there. Otherwise an occupied cell's item (the word +4 of its node in DS:542E) has its value (word +6) times 1, or
    // times its quantity byte (+2) when the byte +15 of its template has bit 2: the product is the low 16 bits (imul bx, movzx), compared with the money 3781:0357 as a signed
    // dword (jg): when it is greater the message DS:2EE7, else it is subtracted from the money, the money bar is drawn (4265:006B), the message DS:2EE1 shown and
    // sub_8B362 (Select) runs for the cell. The common end: sub_8AE3A (the owner DS:542A, DS:179C), sub_8B01D, the display hold, then the cursor as for a held item
    // (<see cref="RefreshCursor"/>), sub_284FD (1) and sub_284BD (0)
    // C: the cell is a signed word; the product is 16 bits and read as unsigned (it is compared as a dword with the money)
    // DIVERGENCE: a cell outside 0 to 5 does nothing (the original reads words of the data segment before or after the cell words); the display hold counter is the host's
    public void PressCell(GuiMessage message)
    {
        var number = (short)(message.ControlId - ControlBase);
        var cell = number - FirstDisplayCell;
        if ((uint)cell >= Cells)
        {
            return;
        }
        CellRectangles.TryGet(InventoryWindow, number, out var rectangle);
        RedrawPanel();
        if (State.HeldNode != -1)
        {
            World.Inventory.Presentation.Message(Data.Text(NoDeal));
            Presentation.DrawBitmap(World.ScreenWindow.Frames, rectangle.Left, rectangle.Top, HeldFrame, present: false);
            if (CellNodes[cell] != Empty)
            {
                RedrawCell(cell);
            }
            return;
        }
        if (CellNodes[cell] != Empty)
        {
            var item = Records.Item(ObjectGraphs.Node(Graph, CellNodes[cell]).Index);
            var value = CombatRecords.Word(item, ItemValue);
            var quantity = (Records.Template(CombatRecords.Word(item, CombatRecords.ItemType))[CombatRecords.TypeFlags2] & ItemTemplateFlags.Quantity) != 0
                ? item[CombatRecords.ItemCount]
                : 1;
            var cost = PurchaseCost((ushort)value, quantity, World.Fixed);
            if (cost > (long)(int)State.Currency)
            {
                World.Inventory.Presentation.Message(Data.Text(NotEnough));
            }
            else
            {
                State.Currency = unchecked(State.Currency - cost);
                Money?.Draw(Hud);
                World.Inventory.Presentation.Message(Data.Text(Sold));
                Select(cell);
            }
        }
        Renumber(OwnerCombatant, State.SecondaryOwner);
        RedrawPanel();
        RefreshCursor();
        Hud.Refresh();
    }

    /// <summary>
    /// The SELL button. With no value on the held item ([CannotSell]) nothing is sold; otherwise the offer (the value of one item, even for a stack: see OfferShown; shown
    /// as "I'll give you n$") is put to the player and, when taken, the item is destroyed and its price added to the party's money. The cursor is set again either way.
    /// </summary>
    // orig: sub_8B630 exe 0x83C70 (mechanical asm)
    // the held item described (4265:002F with cell 0, ItemHover.Describe); the item is the pool index at the word +4 of the node
    // DS:17A0 of the held graph (3B6A:0040); its value (word +6) of 0x270F is the message DS:2F05 (sub_5FCAE, GameWorld.Notice) and the end; else [OfferFormat] (DS:2F1A)
    // of the value goes into a 0x52-byte buffer (sub_2D532) and sub_5F861 (x 0x5C, y 0x47, the buffer as the title, cancel allowed, the labels DS:2F2C and DS:2F34 and a
    // null third) asks: the answer 1 sells; 2 and any other do not. Selling: the prompt 0x1771 (sub_6C103), 4265:00A2 (CellFrames.ResetFrames), the price (the value, or the
    // value times the quantity WORD (+2) of the item when the byte +15 of its template has bit 2: both factors zero-extended, a 32-bit product) added to the money 3781:0357,
    // sub_2BD34 (ObjectGraphs.Free) of DS:179E, DS:17A0 = -1, the money bar (4265:006B), the message DS:2EE1, the cursor sub_6C103 (sub_7BEF3 (0), 0). The common end: the
    // cursor as for a held item (<see cref="RefreshCursor"/>) and sub_284FD (1)
    // C: the value and the quantity are zero-extended words; their product is a dword and the money wraps
    // DIVERGENCE: with nothing held (DS:17A0 = -1) the original describes and reads the item through a node before the held graph; here nothing is described and the item
    // counts as one with no value
    // DIVERGENCE: the offer is the world's button menu (GameWorld.AskButtons: the host's popup, else ICombatHost.Menu, "sub_5F861"; sub_5F861 itself is not ported: its place (x 0x5C, y 0x47) and the cancel button are
    // the host's); the notice is GameWorld.Notice; without a money bar the bar is not drawn
    public void Sell()
    {
        var held = State.HeldNode != -1;
        if (held)
        {
            World.ItemHover.Describe(ItemHover.HeldCell);
        }
        var item = held ? Records.Item(ObjectGraphs.Node(State.HeldGraph, State.HeldNode).Index) : default;
        var value = held ? (ushort)CombatRecords.Word(item, ItemValue) : Unsellable;
        if (value == Unsellable)
        {
            World.Notice(Data.Text(CouldNotSell));
        }
        else
        {
            var count = (ushort)CombatRecords.Word(item, CombatRecords.ItemCount);
            var counted = (Records.Template(CombatRecords.Word(item, CombatRecords.ItemType))[CombatRecords.TypeFlags2] & ItemTemplateFlags.Quantity) != 0;
            var offer = PrintfFormatter.Format(Data.Text(OfferFormat), (long)OfferShown((ushort)value, count, counted, World.Fixed));
            if (World.AskButtons(offer, [Data.Text(TakeIt), Data.Text(LeaveIt)]) == TakenAnswer)
            {
                World.ItemUse.Presentation.SetPrompt(GuiCursorResource.Default, 1);
                World.CellFrames.ResetFrames();
                State.Currency = unchecked(State.Currency + SalePrice((ushort)value, count, counted));
                World.Contents.Graphs.Free(State.HeldOwner);
                State.HeldNode = -1;
                Money?.Draw(Hud);
                World.Inventory.Presentation.Message(Data.Text(Sold));
                World.ItemUse.Presentation.SetPrompt(World.Containers.HeldIcon(), 0);
            }
        }
        RefreshCursor();
        Hud.Refresh();
    }

    /// <summary>What selling pays: the value, times the quantity for a counted (stacked) item, as a 32-bit product.</summary>
    internal static uint SalePrice(ushort value, ushort count, bool counted) => counted ? (uint)value * count : value;

    /// <summary>What buying an item of a cell costs: its value, times the quantity for a stack.</summary>
    // C: the price step of PressCell
    // BUG: the product is kept in 16 bits, so a stack worth more than 65,535 costs only what is left over 65,536
    internal static uint PurchaseCost(ushort value, int quantity, bool fixedMode) =>
        // FIX(shop-stack-buy-16bit): the product is a 32-bit one, as the sale's is (a price past 32767 is still printed as the price format prints a word)
        fixedMode ? (uint)value * (uint)quantity : (ushort)(value * quantity);

    /// <summary>The amount the offer shows.</summary>
    // C: the offer step of Sell
    // BUG: the offer shows the value of one item, while taking it pays for the whole stack
    internal static uint OfferShown(ushort value, ushort count, bool counted, bool fixedMode) =>
        // FIX(shop-stack-sell-offer): the offer shows what taking it pays (a total past 32767 is printed as the offer's format prints a word)
        fixedMode ? SalePrice(value, count, counted) : value;

    // the cursor after a trade: with an item held its icon is the cursor (stored in the item when it still has the unknown icon), the input control mode 3 is applied and the
    // cells that would take it are marked; with nothing held the default cursor is set and the frames are plain
    // the common end of sub_8B159 and sub_8B630: sub_7BEE0 (ItemTrade.HasHeldItem); the item pool index at 3B6A:0044; its icon word (+12) of 0x270F becomes sub_7B837
    // (ContainerInventory.ItemIcon); sub_6C103 (sub_7BEF3 (0), 0) and sub_29C89 (3) and 4265:00A7 (CellFrames.MarkLegalCells); else sub_6C103 (0x1771, 1) and 4265:00A2
    // (CellFrames.ResetFrames)
    private void RefreshCursor()
    {
        if (Trade.HasHeldItem)
        {
            var item = ObjectGraphs.Node(State.HeldGraph, 0).Index;
            var record = Records.Item(item);
            if (CombatRecords.Word(record, IconField) == NoIcon)
            {
                CombatRecords.SetWord(record, IconField, (short)World.Containers.ItemIcon(item));
            }
            World.ItemUse.Presentation.SetPrompt(World.Containers.HeldIcon(), 0);
            World.Engine.Input.Apply(HeldInputMode);
            World.CellFrames.MarkLegalCells();
        }
        else
        {
            World.ItemUse.Presentation.SetPrompt(GuiCursorResource.Default, 1);
            World.CellFrames.ResetFrames();
        }
    }
}
