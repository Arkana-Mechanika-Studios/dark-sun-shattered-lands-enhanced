using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using static DarkSun.Core.Tests.Step6ScontainerTests;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// The secondary owner's panel (overlay 193): its redraw (sub_8B01D, matched C), a press on a cell, the purchase (sub_8B159), the SELL button (sub_8B630) and the cells' pointer
/// events (sub_8A8E0), from the original's symbolic assembly, over the chest of the container tests: the chest (item 4) holds items 5 and 6 in the cells 0, 1 and 2. The original
/// has no captured case for them.
/// </summary>
public sealed class SecondaryOwnerPanelTests
{
    private const int DataSegment = 297312;
    private const int Left = 40;
    private const int Top = 60;
    private const int First = SecondaryOwnerCells.FirstDisplayCell;

    private sealed class InventoryLog : IInventoryPresentation
    {
        public List<string> Calls { get; } = [];

        public void Message(string text) => Calls.Add($"message {text}");

        public void DrawCellFrame(int cell, int bitmap) => Calls.Add($"frame {cell} {bitmap}");

        public void DrawCellItem(int cell) => Calls.Add($"item {cell}");

        public void DrawPortraits(int actor) => Calls.Add($"portraits {actor}");
    }

    private sealed class Rig
    {
        public World_ W { get; } = new();

        public InventoryLog Inventory { get; } = new();

        public RecordingPartyPresentation Draws { get; } = new();

        public RecordingMenuHost Menus { get; } = new();

        public PartsCanvas Hud { get; } = new();

        public ManagerRig Manager { get; } = new();

        public NamedBitmap Frames { get; }

        public SecondaryOwnerCells Secondary => W.World.SecondaryCells;

        public Rig()
        {
            BinaryPrimitives.WriteInt16LittleEndian(W.Item(4), -50);
            BinaryPrimitives.WriteInt16LittleEndian(W.Item(5), -100);
            BinaryPrimitives.WriteInt16LittleEndian(W.Item(6), -101);
            BinaryPrimitives.WriteInt16LittleEndian(W.Combat.AsSpan(58 + 6), -5);
            var world = W.World;
            var state = world.Inventory.State;
            state.SecondaryOwner = ChestHandle;
            state.HeldOwner = Held;
            state.HeldNode = -1;
            state.Currency = 100;
            world.Inventory.Presentation = Inventory;
            world.PartyPresentation = Draws;
            world.CombatHost = Menus;
            world.HudText.Window = Hud;
            world.PartyGui = Manager.Manager;
            Frames = new NamedBitmap("frames", 18, 18, []);
            world.ScreenWindow.Frames = Frames;
            Secondary.OwnerCombatant = 1;
            // the window of the inventory: the paging and SELL buttons and the six cells, 18 by 18 pixels in a row of 20
            var controls = new List<GuiControlRecord>
            {
                new("BUTN", SecondaryOwnerCells.PageButton, 0, 0, 8, 8),
                new("BUTN", SecondaryOwnerCells.SellButton, 10, 0, 8, 8),
            };
            controls.AddRange(Enumerable.Range(0, SecondaryOwnerCells.Cells)
                .Select(i => new GuiControlRecord("APFM", InventoryCells.ControlOfCell(First + i), Left + 20 * i, Top, 18, 18)));
            Secondary.Window = Manager.AddWindow(0, 0, 320, 200, 8, [.. controls]).Controls;
            var exe = new byte[DataSegment + 0x3600];
            foreach (var (offset, text) in new[]
            {
                (0x2EF8, "%d$"), (0x2EFC, "%C%C%C%s"), (0x2ED8, "NO DEAL!"), (0x2EE1, "SOLD!"), (0x2EE7, OriginalText.Get(OriginalMessage.NotEnoughMoney)), (0x2ED2, "STORE"),
                (0x2F05, OriginalText.Get(OriginalMessage.CannotSell)), (0x2F1A, OriginalText.Get(OriginalMessage.OfferFormat)), (0x2F2C, "TAKE IT"), (0x2F34, "LEAVE IT"), (0x1888, "%d$"), (0x188E, "%C%C%C%s"),
            })
            {
                Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
            }
            world.InterfaceData = PartsData.FromExecutable(exe);
            Secondary.Renumber(1, ChestHandle);
            Inventory.Calls.Clear();
        }

        // the price of an item: its value word, its quantity word and whether its template counts a stack
        public void Price(int item, int value, int count, bool counted, int template = 2)
        {
            BinaryPrimitives.WriteInt16LittleEndian(W.Item(item)[6..], (short)value);
            BinaryPrimitives.WriteInt16LittleEndian(W.Item(item)[2..], (short)count);
            BinaryPrimitives.WriteInt16LittleEndian(W.Item(item)[10..], (short)template);
            W.Templates[template * 20 + 15] = (byte)(counted ? 2 : 0);
        }

        public static GuiMessage Cell(int cell, int action = 0) => GuiMessage.Of(GuiNotifications.NotifyEvent, InventoryCells.ControlOfCell(First + cell), action);

        public string FrameCall(int cell, int frame, bool shown) => $"draw frames {Left + 20 * cell} {Top} {frame} {(shown ? "shown" : "quiet")}";

        public int Presents => Manager.Log.Count(c => c == "present");
    }

    // ---- the redraw (sub_8B01D)

    [Fact]
    public void ThePanelIsDrawnFromItsBitmapsButtonsPortraitAndCellsAndRefreshed()
    {
        var rig = new Rig();
        rig.Draws.Bitmaps[0x2EE0] = new NamedBitmap("art", 10, 10, []);

        rig.Secondary.RedrawPanel();

        Assert.Equal(["bitmap 2 233 4 0", "load bitmap 2EE0", "draw art 252 11 0 quiet", "portrait"], rig.Draws.Calls);
        // the buttons 0x33F7 and 0x33F8 of the window are drawn once each; the occupied cells 0..2 draw their items and the empty ones do not
        Assert.Equal(2, rig.Manager.Log.Count(c => c == "save"));
        Assert.Equal(["item 30", "item 31", "item 32"], rig.Inventory.Calls.Where(c => c.StartsWith("item", StringComparison.Ordinal)));
        Assert.Equal("refresh", rig.Hud.Log[^1]);
    }

    [Fact]
    public void WithoutTheArtBitmapOnlyThePanelBitmapIsDrawn()
    {
        var rig = new Rig();

        rig.Secondary.RedrawPanel();

        Assert.Equal(["bitmap 2 233 4 0", "load bitmap 2EE0", "portrait"], rig.Draws.Calls);
    }

    [Fact]
    public void WithoutAGuiManagerTheButtonsAreNotDrawn()
    {
        var rig = new Rig();
        rig.W.World.PartyGui = null;

        rig.Secondary.RedrawPanel();

        Assert.Equal(0, rig.Manager.Log.Count(c => c == "save"));
        Assert.Equal("refresh", rig.Hud.Log[^1]);
    }

    [Fact]
    public void TheManagerDrawsAButtonOfAWindowByItsIdAndAnswersMinusOneForAMissingOne()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Manager.Manager.DrawButton(rig.Secondary.Window!, SecondaryOwnerCells.SellButton, 0));
        Assert.Equal(-1, rig.Manager.Manager.DrawButton(rig.Secondary.Window!, 0x1234, 0));
    }

    // ---- a press on a cell (sub_8B159)

    [Fact]
    public void AHeldItemMakesAPressOnlyAMessageAndAFrame()
    {
        var rig = new Rig();
        rig.W.World.Inventory.State.HeldNode = 0;

        rig.Secondary.PressCell(Rig.Cell(1));

        Assert.Contains("message NO DEAL!", rig.Inventory.Calls);
        Assert.Contains(rig.FrameCall(1, 6, shown: false), rig.Draws.Calls);
        // the panel was drawn once, the occupied cell once more, and nothing was bought or refreshed again
        Assert.Equal(1, rig.Hud.Log.Count(c => c == "refresh"));
        Assert.Equal(100u, rig.W.World.Inventory.State.Currency);
        Assert.Equal(ObjectKind.None, rig.W.Store.Entry(Held).Kind);
    }

    [Fact]
    public void AHeldItemOnAnEmptyCellDrawsNoCellAgain()
    {
        var rig = new Rig();
        rig.W.World.Inventory.State.HeldNode = 0;

        rig.Secondary.PressCell(Rig.Cell(4));

        Assert.Contains(rig.FrameCall(4, 6, shown: false), rig.Draws.Calls);
        Assert.Equal(3, rig.Inventory.Calls.Count(c => c.StartsWith("item", StringComparison.Ordinal)));
    }

    [Fact]
    public void AnAffordableItemIsPaidForPutInTheCursorAndTheCellsAreNumberedAgain()
    {
        var rig = new Rig();
        rig.Price(5, 25, 3, counted: true);
        rig.Secondary.Money = new MoneyBar(rig.W.World, new NoBitmaps());

        rig.Secondary.PressCell(Rig.Cell(1));

        var state = rig.W.World.Inventory.State;
        Assert.Equal(25u, state.Currency);
        Assert.Equal((ObjectKind.Item, 5), rig.W.Store.Entry(Held));
        Assert.Equal(0, state.HeldNode);
        Assert.Contains("message SOLD!", rig.Inventory.Calls);
        Assert.Contains(rig.Hud.Log, l => l.Contains("25$", StringComparison.Ordinal));
        Assert.Equal([0, 1, -1, -1, -1, -1], rig.Secondary.CellNodes);
        // the cursor is the held item's: its prompt is set with the flag 0, the panel was drawn twice and the display refreshed
        Assert.Contains(rig.W.Host.Log, l => l.StartsWith("prompt", StringComparison.Ordinal) && l.EndsWith(" 0", StringComparison.Ordinal));
        Assert.Equal(2, rig.Draws.Calls.Count(c => c == "portrait"));
        Assert.Equal("refresh", rig.Hud.Log[^1]);
    }

    [Fact]
    public void AnItemTheMoneyDoesNotCoverIsNotBought()
    {
        var rig = new Rig();
        rig.Price(5, 25, 3, counted: true);
        rig.W.World.Inventory.State.Currency = 74;

        rig.Secondary.PressCell(Rig.Cell(1));

        Assert.Equal(74u, rig.W.World.Inventory.State.Currency);
        Assert.Contains(("message " + OriginalText.Get(OriginalMessage.NotEnoughMoney)), rig.Inventory.Calls);
        Assert.Equal(ObjectKind.None, rig.W.Store.Entry(Held).Kind);
        Assert.Equal(-1, rig.W.World.Inventory.State.HeldNode);
        Assert.Contains("prompt 1771 1", rig.W.Host.Log);
    }

    [Fact]
    public void TheCostIsTheLowSixteenBitsOfTheProductReadUnsigned()
    {
        var rig = new Rig();
        // 300 * 200 = 60000 does not fit a signed word, but the price is compared as the unsigned word 60000
        rig.Price(6, 300, 200, counted: true);
        rig.W.World.Inventory.State.Currency = 59999;

        rig.Secondary.PressCell(Rig.Cell(2));

        Assert.Contains(("message " + OriginalText.Get(OriginalMessage.NotEnoughMoney)), rig.Inventory.Calls);
        rig.Inventory.Calls.Clear();
        rig.W.World.Inventory.State.Currency = 60000;

        rig.Secondary.PressCell(Rig.Cell(2));

        Assert.Equal(0u, rig.W.World.Inventory.State.Currency);
        Assert.Contains("message SOLD!", rig.Inventory.Calls);
    }

    [Fact]
    public void ANegativeMoneyBuysNothing()
    {
        var rig = new Rig();
        rig.Price(5, 0, 1, counted: false);
        rig.W.World.Inventory.State.Currency = 0xFFFFFFF0;

        rig.Secondary.PressCell(Rig.Cell(1));

        // the compare is a signed dword: the price 0 is greater than the money -16
        Assert.Contains(("message " + OriginalText.Get(OriginalMessage.NotEnoughMoney)), rig.Inventory.Calls);
    }

    [Fact]
    public void AnEmptyCellOnlyNumbersAndDrawsAgain()
    {
        var rig = new Rig();

        rig.Secondary.PressCell(Rig.Cell(4));

        Assert.DoesNotContain("message SOLD!", rig.Inventory.Calls);
        Assert.Equal(100u, rig.W.World.Inventory.State.Currency);
        Assert.Equal([0, 1, 2, -1, -1, -1], rig.Secondary.CellNodes);
        Assert.Contains("prompt 1771 1", rig.W.Host.Log);
    }

    [Fact]
    public void AControlOutsideTheSixCellsDoesNothing()
    {
        var rig = new Rig();

        rig.Secondary.PressCell(GuiMessage.Of(GuiNotifications.NotifyEvent, 0x1234));

        Assert.Empty(rig.Draws.Calls);
        Assert.Empty(rig.Hud.Log);
    }

    // ---- the SELL button (sub_8B630)

    private static Rig WithItemInHand(int value = 25, int count = 3, bool counted = true)
    {
        var rig = new Rig();
        rig.Price(5, value, count, counted);
        rig.Secondary.Select(1);
        rig.W.Host.Log.Clear();
        rig.Inventory.Calls.Clear();
        rig.Hud.Log.Clear();
        rig.Draws.Calls.Clear();
        return rig;
    }

    [Fact]
    public void AnAcceptedOfferSellsTheHeldItemForItsPriceTimesItsQuantity()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var rig = WithItemInHand();
        rig.Menus.Answers.Enqueue(1);
        rig.Secondary.Money = new MoneyBar(rig.W.World, new NoBitmaps());

        rig.Secondary.Sell();

        var state = rig.W.World.Inventory.State;
        Assert.Equal(["menu 'I'll give you 25$' [TAKE IT|LEAVE IT]"], rig.Menus.Calls);
        Assert.Equal(175u, state.Currency);
        Assert.Equal(-1, state.HeldNode);
        Assert.Equal(ObjectKind.None, rig.W.Store.Entry(Held).Kind);
        Assert.Contains("message SOLD!", rig.Inventory.Calls);
        Assert.Contains(rig.Hud.Log, l => l.Contains("175$", StringComparison.Ordinal));
        // the cursor goes back to the default (the sale's own prompts first)
        Assert.Equal(["prompt 1771 1", "prompt 1773 0", "prompt 1771 1"], rig.W.Host.Log);
        Assert.Equal("refresh", rig.Hud.Log[^1]);
    }

    [Fact]
    public void AnItemWhoseTemplateDoesNotCountAStackSellsForItsValueAlone()
    {
        var rig = WithItemInHand(counted: false);
        rig.Menus.Answers.Enqueue(1);

        rig.Secondary.Sell();

        Assert.Equal(125u, rig.W.World.Inventory.State.Currency);
    }

    [Fact]
    public void ADeclinedOrCancelledOfferSellsNothingAndKeepsTheItemInTheCursor()
    {
        foreach (var answer in new[] { 2, 0 })
        {
            var rig = WithItemInHand();
            rig.Menus.Answers.Enqueue(answer);

            rig.Secondary.Sell();

            var state = rig.W.World.Inventory.State;
            Assert.Equal(100u, state.Currency);
            Assert.Equal(0, state.HeldNode);
            Assert.Equal((ObjectKind.Item, 5), rig.W.Store.Entry(Held));
            Assert.DoesNotContain(rig.Inventory.Calls, c => c == "message SOLD!");
            Assert.Contains(rig.W.Host.Log, l => l.StartsWith("prompt", StringComparison.Ordinal) && l.EndsWith(" 0", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void AnItemWithNoValueIsNotOfferedForSale()
    {

        var rig = WithItemInHand(value: 0x270F);

        rig.Secondary.Sell();

        Assert.Single(rig.Menus.Calls);
        Assert.Equal(("message " + OriginalText.Get(OriginalMessage.CannotSell)), rig.Menus.Calls[0]);
        Assert.Equal(100u, rig.W.World.Inventory.State.Currency);
        Assert.Equal(0, rig.W.World.Inventory.State.HeldNode);
    }

    [Fact]
    public void WithNothingInTheCursorNothingIsSold()
    {

        var rig = new Rig();

        rig.Secondary.Sell();

        Assert.Equal([("message " + OriginalText.Get(OriginalMessage.CannotSell))], rig.Menus.Calls);
        Assert.Contains("prompt 1771 1", rig.W.Host.Log);
    }

    // ---- the pointer events of the cells (sub_8A8E0)

    [Fact]
    public void ThePointerEnteringAnAffordableCellDrawsTheAffordableFrameAndDescribesTheItem()
    {
        var rig = new Rig();
        rig.Price(5, 25, 3, counted: true);

        Assert.Equal(0, rig.Secondary.CellEvent(Rig.Cell(1, GuiPointerAction.Enter)));

        Assert.Equal([rig.FrameCall(1, 8, shown: true)], rig.Draws.Calls);
        Assert.Contains(rig.Inventory.Calls, c => c.StartsWith("message", StringComparison.Ordinal));
    }

    [Fact]
    public void AValueAboveTheMoneyDrawsTheOtherFrame()
    {
        var rig = new Rig();
        rig.Price(5, 25, 3, counted: true);
        rig.W.World.Inventory.State.Currency = 24;

        rig.Secondary.CellEvent(Rig.Cell(1, GuiPointerAction.Enter));

        Assert.Equal([rig.FrameCall(1, 7, shown: true)], rig.Draws.Calls);
    }

    [Fact]
    public void AnEmptyCellDrawsTheOtherFrameAndSaysStore()
    {
        var rig = new Rig();

        rig.Secondary.CellEvent(Rig.Cell(4, GuiPointerAction.Enter));

        Assert.Equal([rig.FrameCall(4, 7, shown: true)], rig.Draws.Calls);
        Assert.Equal(["message STORE"], rig.Inventory.Calls);
    }

    [Fact]
    public void AnOpenDetailsWindowOverACornerOfTheCellKeepsTheFrameAway()
    {
        var rig = new Rig();
        rig.W.Describe(3, 120, 1, 4, 14);
        // the window covers x from the cell's left edge less 5 and y from its top less 5, 0x92 by 0x43: the cell's top left corner is inside it
        rig.W.World.ItemUse.OpenDetails(3, Left + 20 - 5, Top - 5, 0);

        rig.Secondary.CellEvent(Rig.Cell(1, GuiPointerAction.Enter));
        rig.Secondary.CellEvent(Rig.Cell(1, GuiPointerAction.Leave));

        Assert.Empty(rig.Draws.Calls);
    }

    [Fact]
    public void ADetailsWindowAwayFromTheCellLeavesTheFrame()
    {
        var rig = new Rig();
        rig.W.Describe(3, 120, 1, 4, 14);
        rig.W.World.ItemUse.OpenDetails(3, Left + 20 + 0x92 + 2, Top, 0);

        rig.Secondary.CellEvent(Rig.Cell(1, GuiPointerAction.Leave));

        Assert.Equal([rig.FrameCall(1, 5, shown: true)], rig.Draws.Calls);
    }

    [Fact]
    public void ThePointerLeavingDrawsThePlainFrameAndDescribesAHeldItem()
    {
        var rig = WithItemInHand();

        Assert.Equal(0, rig.Secondary.CellEvent(Rig.Cell(2, GuiPointerAction.Leave)));

        Assert.Equal([rig.FrameCall(2, 5, shown: true)], rig.Draws.Calls);
        Assert.Contains(rig.Inventory.Calls, c => c.StartsWith("message", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePointerLeavingWithNothingHeldDescribesNothing()
    {
        var rig = new Rig();

        rig.Secondary.CellEvent(Rig.Cell(2, GuiPointerAction.Leave));

        Assert.Empty(rig.Inventory.Calls);
    }

    [Fact]
    public void APressDrawsThePressedFrameAndTheItemThenBuys()
    {
        var rig = new Rig();
        rig.Price(5, 25, 3, counted: true);
        rig.W.Describe(3, 120, 1, 4, 14);
        rig.W.World.ItemUse.OpenDetails(3, 0, 0, 0);

        Assert.Equal(0, rig.Secondary.CellEvent(Rig.Cell(1, GuiPointerAction.Release)));

        Assert.False(rig.W.World.ItemUse.DetailsOpen);
        Assert.Equal(rig.FrameCall(1, 3, shown: false), rig.Draws.Calls.First(c => c.StartsWith("draw frames", StringComparison.Ordinal)));
        Assert.Contains("item 31", rig.Inventory.Calls);
        Assert.Equal(25u, rig.W.World.Inventory.State.Currency);
        Assert.Equal((ObjectKind.Item, 5), rig.W.Store.Entry(Held));
        Assert.Contains("redraw", rig.Hud.Log);
    }

    [Fact]
    public void ARightPressShowsTheItemsDetailsBesideTheCell()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Secondary.CellEvent(Rig.Cell(1, GuiPointerAction.RightRelease)));

        var use = rig.W.World.ItemUse;
        Assert.True(use.DetailsOpen);
        Assert.Equal(5, use.DetailsItem);
        // the details go 0x12 right of the cell's left edge (the screen has room) and are centred on the cell's top: 60 + 9 - 33
        Assert.Equal((Left + 20 + 0x12, Top + 9 - 33), use.DetailsPosition);
        Assert.Contains(rig.FrameCall(1, 3, shown: false), rig.Draws.Calls);
        Assert.Contains("item 31", rig.Inventory.Calls);
    }

    [Fact]
    public void ARightPressOnAnEmptyCellOpensNothing()
    {
        var rig = new Rig();

        rig.Secondary.CellEvent(Rig.Cell(4, GuiPointerAction.RightRelease));

        Assert.False(rig.W.World.ItemUse.DetailsOpen);
        Assert.Equal([rig.FrameCall(4, 3, shown: false)], rig.Draws.Calls);
    }

    [Fact]
    public void AnotherActionOrAControlOutsideTheCellsDoesNothing()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Secondary.CellEvent(Rig.Cell(1, 1)));
        Assert.Equal(0, rig.Secondary.CellEvent(GuiMessage.Of(GuiNotifications.NotifyEvent, 0x1234, GuiPointerAction.Enter)));

        Assert.Empty(rig.Draws.Calls);
        Assert.Empty(rig.Inventory.Calls);
    }

    private sealed class NoBitmaps : IPieceBitmapResources
    {
        public IPieceBitmap? Read(int resourceId, bool firstFrameOnly) => null;

        public int ObjectBitmap(int objectId) => -1;
    }
}
