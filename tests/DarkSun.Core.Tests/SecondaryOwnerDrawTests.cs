using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using static DarkSun.Core.Tests.Step6ScontainerTests;

namespace DarkSun.Core.Tests;

/// <summary>
/// The redraw of one of the secondary owner's six cells and the price label under it (overlay 193, sub_8B111 and sub_8B51B, matched C), over the chest of the
/// container tests: the chest (item 4) holds items 5 and 6. The original has no captured case for them.
/// </summary>
public sealed class SecondaryOwnerDrawTests
{
    private const int DataSegment = 297312;
    private const int Left = 40;
    private const int Top = 60;

    private sealed class DrawLog : IInventoryPresentation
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

        public DrawLog Cells { get; } = new();

        public PartsCanvas Hud { get; } = new();

        public SecondaryOwnerCells Secondary => W.World.SecondaryCells;

        // the chest holds items 5 and 6, numbered into cells 0 and 1 (item 4 is the chest itself, cell 0)
        public Rig(bool hudOpen = true)
        {
            BinaryPrimitives.WriteInt16LittleEndian(W.Item(4), -50);
            BinaryPrimitives.WriteInt16LittleEndian(W.Item(5), -100);
            BinaryPrimitives.WriteInt16LittleEndian(W.Item(6), -101);
            BinaryPrimitives.WriteInt16LittleEndian(W.Combat.AsSpan(58 + 6), -5);
            var state = W.World.Inventory.State;
            state.SecondaryOwner = ChestHandle;
            state.HeldOwner = Held;
            state.HeldNode = -1;
            W.World.Inventory.Presentation = Cells;
            Secondary.OwnerCombatant = 1;
            // the controls of the six cells: 18 by 18 pixels in a row of 20
            Secondary.Window = new GuiControls(Enumerable.Range(0, SecondaryOwnerCells.Cells)
                .Select(i => new GuiControlRecord("APFM", InventoryCells.ControlOfCell(SecondaryOwnerCells.FirstDisplayCell + i), Left + 20 * i, Top, 18, 18)));
            if (hudOpen)
            {
                W.World.HudText.Window = Hud;
            }
            var exe = new byte[DataSegment + 0x3600];
            Encoding.Latin1.GetBytes("%d$").CopyTo(exe, DataSegment + 0x2EF8);
            Encoding.Latin1.GetBytes("%C%C%C%s").CopyTo(exe, DataSegment + 0x2EFC);
            W.World.InterfaceData = PartsData.FromExecutable(exe);
            Secondary.Renumber(1, ChestHandle);
        }

        // the price of an item: its value word, its quantity byte and whether its template counts a stack
        public void Price(int item, int value, int count, bool counted, int template = 2)
        {
            BinaryPrimitives.WriteInt16LittleEndian(W.Item(item)[6..], (short)value);
            W.Item(item)[2] = (byte)count;
            BinaryPrimitives.WriteInt16LittleEndian(W.Item(item)[10..], (short)template);
            W.Templates[template * 20 + 15] = (byte)(counted ? 2 : 0);
        }
    }

    [Fact]
    public void AStackedItemsPriceIsItsValueTimesItsQuantity()
    {
        var rig = new Rig();
        rig.Price(5, 25, 3, counted: true);

        rig.Secondary.DrawPriceLabel(SecondaryOwnerCells.FirstDisplayCell + 1);

        // the label is centred 9 right of the control's left edge (60): the text "75$" is 24 wide, so it starts at 60 + 9 - 12; its line is the control's bottom
        Assert.Equal([$"format {Left + 20 + 9 - 12},{Top + 17} %C%C%C%s [0,255,254,45,20,17,75$]"], rig.Hud.Log);
    }

    [Fact]
    public void AnItemWhoseTemplateDoesNotCountAStackIsPricedByItsValueAlone()
    {
        var rig = new Rig();
        rig.Price(5, 25, 3, counted: false);

        rig.Secondary.DrawPriceLabel(SecondaryOwnerCells.FirstDisplayCell + 1);

        Assert.Equal([$"format {Left + 20 + 9 - 12},{Top + 17} %C%C%C%s [0,255,254,45,20,17,25$]"], rig.Hud.Log);
    }

    [Fact]
    public void TheProductIsASixteenBitWordReadSigned()
    {
        var rig = new Rig();
        rig.Price(6, 300, 200, counted: true);

        rig.Secondary.DrawPriceLabel(SecondaryOwnerCells.FirstDisplayCell + 2);

        // 60000 does not fit a signed word: -5536; the text "-5536$" is 48 wide, so it starts at 40 + 40 + 9 - 24
        Assert.Equal([$"format {Left + 40 + 9 - 24},{Top + 17} %C%C%C%s [0,255,254,45,20,17,-5536$]"], rig.Hud.Log);
    }

    [Fact]
    public void ANumberOutsideTheSixCellsDrawsNothing()
    {
        var rig = new Rig();
        rig.Price(5, 25, 3, counted: true);

        rig.Secondary.DrawPriceLabel(SecondaryOwnerCells.FirstDisplayCell - 1);
        rig.Secondary.DrawPriceLabel(SecondaryOwnerCells.FirstDisplayCell + SecondaryOwnerCells.Cells);

        Assert.Empty(rig.Hud.Log);
    }

    [Fact]
    public void AnEmptyCellHasNoLabel()
    {
        var rig = new Rig();

        rig.Secondary.DrawPriceLabel(SecondaryOwnerCells.FirstDisplayCell + 4);

        Assert.Empty(rig.Hud.Log);
    }

    [Fact]
    public void WithoutTheMainWindowTheLabelCannotBeDrawn()
    {
        var rig = new Rig(hudOpen: false);
        rig.Price(5, 25, 3, counted: true);

        Assert.Throws<InvalidOperationException>(() => rig.Secondary.DrawPriceLabel(SecondaryOwnerCells.FirstDisplayCell + 1));
    }

    [Fact]
    public void AnOccupiedCellIsRedrawnWithItsFramesItemAndPrice()
    {
        var rig = new Rig();
        rig.Price(5, 25, 3, counted: true);

        rig.Secondary.RedrawCell(1);

        Assert.Equal(["frame 31 0", "frame 31 5", "item 31"], rig.Cells.Calls);
        Assert.Single(rig.Hud.Log);
        Assert.Contains("75$", rig.Hud.Log[0], StringComparison.Ordinal);
    }

    [Fact]
    public void AnEmptyCellIsRedrawnWithItsFramesOnly()
    {
        var rig = new Rig();

        rig.Secondary.RedrawCell(5);

        Assert.Equal(["frame 35 0", "frame 35 5"], rig.Cells.Calls);
        Assert.Empty(rig.Hud.Log);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void ACellOutsideTheSixDrawsNothing(int cell)
    {
        var rig = new Rig();

        rig.Secondary.RedrawCell(cell);

        Assert.Empty(rig.Cells.Calls);
        Assert.Empty(rig.Hud.Log);
    }
}
