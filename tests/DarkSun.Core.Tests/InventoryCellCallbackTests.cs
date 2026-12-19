using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The callback of the character inventory's cells (sub_75F08, symbolic assembly): the hover frames and texts, the press and the right press. No original case captured it; the
/// expectations are worked out from the code.
/// </summary>
public sealed class InventoryCellCallbackTests
{
    private const int Cell = 9;
    private const int CellControl = 0x2BD0 - 4 + Cell;
    private const int NameTable = 264864;
    private const int DataSegment = 297312;

    private sealed class Rig
    {
        public Rig()
        {
            Parts = new PartsWorld();
            Parts.World.Inventory.State.SelectedActor = 0;
            var exe = PartsWorld.Executable();
            // the names of the worn cells (the table of far pointers at 3B6A:0000): the cell 5 is "AMMO"
            Encoding.Latin1.GetBytes("AMMO").CopyTo(exe, DataSegment + 0x3500);
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(NameTable + 4 * (5 - 4)), 0x3500);
            foreach (var (offset, text) in new[] { (0x1845, "POU"), (0x1849, "OTH"), (0x184D, "PAC"), (0x1853, "CARRIED") })
            {
                Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
            }
            Parts.World.Inventory.Tables = InventoryTables.FromExecutable(exe);
            Parts.World.InterfaceData = PartsData.FromExecutable(exe);
            Parts.World.PartyPresentation = Draws;
            Parts.World.ScreenWindow.Frames = new NamedBitmap("frames", 20, 20, []);
            Manager = new ManagerRig();
            Inventory = new PartsCanvas();
            Inventory.Controls = new GuiControls(Enumerable.Range(4, 44).Select(cell => new GuiControlRecord(GuiControlTag.Apfm, 0x2BCC + cell, 10 * cell, 3 * cell, 8, 8)));
            Callback = new InventoryCellCallback(Parts.World, new CellCallbackServices(Manager.Manager, Manager.Display, () => Active, () => InventoryUp ? Inventory : null,
                (resource, kind) => Log.Add($"cursor {resource:X} {kind}"), mode => Log.Add($"mode {mode}"), canvas => Log.Add("stats"), cell =>
                {
                    Log.Add($"container {cell}");
                    return Opens;
                }));
            Parts.World.SpellWindow.GroupPictureArmed = false;
        }

        public PartsWorld Parts { get; }

        public ManagerRig Manager { get; }

        public PartsCanvas Inventory { get; }

        public InventoryCellCallback Callback { get; }

        public RecordingPartyPresentation Draws { get; } = new();

        public GuiOpenWindow? Active { get; set; }

        public bool InventoryUp { get; set; } = true;

        public bool Opens { get; set; }

        public List<string> Log { get; } = [];

        public int Presents => Manager.Log.Count(entry => entry == "present");

        public string Corner => $"{10 * Cell} {3 * Cell}";

        public string Frame(int frame) => $"frame {Corner} {frame}";

        public static GuiMessage Event(int action, int control = CellControl) => GuiMessage.Of(GuiEvent.Control, control, action);

        // the club of the template 4 in the pack of the member 0, in the cell 9
        public void ClubInCell()
        {
            Parts.Describe(3, 120, 4, 0);
            Parts.NameEntry(2, "Club");
            PartsWorld.Word(Parts.Items, 3 * 21 + 18, 2);
            Parts.Pack(0, 3);
            var state = Parts.World.Inventory.State;
            var list = Parts.World.Contents.Gather(0, state.CharacterGraphs[0]);
            state.CellMap[Cell] = (short)Enumerable.Range(0, list.Count).First(i => list[i].Kind == DarkSun.Core.Objects.ObjectKind.Item);
            for (var cell = 0; cell < state.CellMap.Length; cell++)
            {
                if (cell != Cell)
                {
                    state.CellMap[cell] = -1;
                }
            }
        }

        // a held item the member's classes accept (every cell takes it) or refuse
        public void Hold(bool accepted)
        {
            Parts.Describe(1, 101, 3, 0);
            Parts.Hold(1);
            Parts.Characters[18] = (byte)(accepted ? 1 : 0);
            Parts.Template(3)[16] = 1;
            Parts.World.Contents.Gather(PartsWorld.Held, Parts.World.Inventory.State.HeldGraph);
            Parts.World.Inventory.State.HeldNode = 0;
            Parts.Host.Log.Clear();
        }
    }

    private static Rig Empty()
    {
        var rig = new Rig();
        Array.Fill(rig.Parts.World.Inventory.State.CellMap, (short)-1);
        return rig;
    }

    // ---- entering

    [Fact]
    public void EnteringAnEmptyWornCellDrawsTheHoverFrameAndTellsTheCellsName()
    {
        var rig = Empty();

        Assert.Equal(0, rig.Callback.Message(Rig.Event(GuiPointerAction.Enter, 0x2BCC + 5)));

        Assert.Contains($"frame {50} {15} {InventoryCellCallback.HoverFrame}", rig.Draws.Calls);
        Assert.Contains("inventory message AMMO", rig.Parts.Host.Log);
    }

    [Theory]
    [InlineData(0x12, "CARRIED")]
    [InlineData(0x1E, "CARRIED")]
    [InlineData(0x1F, "PAC")]
    [InlineData(0x23, "PAC")]
    [InlineData(0x24, "OTH")]
    [InlineData(0x29, "OTH")]
    [InlineData(0x2A, "POU")]
    [InlineData(0x2F, "POU")]
    public void AnEmptyCellOfTheOtherRangesHasItsOwnText(int cell, string text)
    {
        var rig = Empty();

        rig.Callback.Message(Rig.Event(GuiPointerAction.Enter, 0x2BCC + cell));

        Assert.Contains($"inventory message {text}", rig.Parts.Host.Log);
    }

    [Fact]
    public void EnteringACellWithAnItemDescribesTheItem()
    {
        var rig = new Rig();
        rig.ClubInCell();

        rig.Callback.Message(Rig.Event(GuiPointerAction.Enter));

        Assert.Contains("inventory message Wooden Club", rig.Parts.Host.Log);
        Assert.Contains(rig.Frame(InventoryCellCallback.HoverFrame), rig.Draws.Calls);
    }

    [Fact]
    public void AHeldItemTheCellWouldTakeGivesTheAcceptingHoverFrameAndOneItRefusesTheOrdinaryOne()
    {
        var rig = Empty();
        rig.Hold(accepted: true);
        rig.Callback.Message(Rig.Event(GuiPointerAction.Enter));
        Assert.Contains(rig.Frame(InventoryCellCallback.HoverAcceptFrame), rig.Draws.Calls);

        var refused = Empty();
        refused.Hold(accepted: false);
        refused.Parts.Characters[16] = 0;
        refused.Callback.Message(Rig.Event(GuiPointerAction.Enter));
        Assert.Contains(refused.Frame(InventoryCellCallback.HoverFrame), refused.Draws.Calls);
    }

    [Fact]
    public void TheItemDetailsOverTheCellsCornerSuppressTheFrameButNotTheText()
    {
        var rig = new Rig();
        rig.ClubInCell();
        rig.Parts.World.ItemUse.OpenDetails(3, 85, 20, 0);                         // a window from (85, 20): the cell's corner (90, 27) is inside it

        rig.Callback.Message(Rig.Event(GuiPointerAction.Enter));

        Assert.DoesNotContain(rig.Frame(InventoryCellCallback.HoverFrame), rig.Draws.Calls);
        Assert.Contains("inventory message Wooden Club", rig.Parts.Host.Log);
    }

    [Fact]
    public void DetailsFarFromTheCellDoNotSuppressTheFrame()
    {
        var rig = new Rig();
        rig.ClubInCell();
        rig.Parts.World.ItemUse.OpenDetails(3, 200, 150, 0);

        rig.Callback.Message(Rig.Event(GuiPointerAction.Enter));

        Assert.Contains(rig.Frame(InventoryCellCallback.HoverFrame), rig.Draws.Calls);
    }

    // ---- leaving

    [Fact]
    public void LeavingRestoresTheOrdinaryFrame()
    {
        var rig = new Rig();
        rig.ClubInCell();

        rig.Callback.Message(Rig.Event(GuiPointerAction.Leave));

        Assert.Equal([rig.Frame(InventoryCellCallback.LeaveFrame)], rig.Draws.Calls);
    }

    [Fact]
    public void LeavingWithAHeldItemTheCellTakesGivesTheSelectionFrame()
    {
        var rig = Empty();
        rig.Hold(accepted: true);

        rig.Callback.Message(Rig.Event(GuiPointerAction.Leave));

        Assert.Equal([rig.Frame(InventoryCellCallback.LeaveAcceptFrame)], rig.Draws.Calls);
    }

    [Fact]
    public void LeavingACellUnderTheDetailsDoesNothing()
    {
        var rig = new Rig();
        rig.ClubInCell();
        rig.Parts.World.ItemUse.OpenDetails(3, 85, 20, 0);

        rig.Callback.Message(Rig.Event(GuiPointerAction.Leave));

        Assert.Empty(rig.Draws.Calls);
    }

    // ---- arming and pressing

    [Fact]
    public void TheArmingActionArmsTheCell()
    {
        var rig = new Rig();

        rig.Callback.Message(Rig.Event(GuiPointerAction.Press));

        Assert.True(rig.Parts.World.SpellWindow.GroupPictureArmed);
    }

    [Fact]
    public void APressOnACellThatIsNotArmedDoesNothing()
    {
        var rig = new Rig();
        rig.ClubInCell();
        var presents = rig.Presents;

        rig.Callback.Message(Rig.Event(GuiPointerAction.Release));

        Assert.Equal(presents, rig.Presents);
        Assert.Empty(rig.Draws.Calls);
    }

    [Fact]
    public void AnArmedPressBlitsThePressedFrameClicksTheCellAndRedrawsTheStatsPanel()
    {
        var rig = new Rig();
        rig.ClubInCell();
        rig.Parts.World.SpellWindow.GroupPictureArmed = true;
        var presents = rig.Presents;

        rig.Callback.Message(Rig.Event(GuiPointerAction.Release));

        Assert.Equal($"draw frames {10 * Cell} {3 * Cell} {InventoryCellCallback.PressedFrame} quiet", rig.Draws.Calls[0]);
        Assert.Contains("stats", rig.Log);
        Assert.True(rig.Presents >= presents + 2);
    }

    [Fact]
    public void APressWithoutTheInventoryWindowEndsAfterTheClick()
    {
        var rig = new Rig();
        rig.ClubInCell();
        rig.InventoryUp = false;
        rig.Parts.World.SpellWindow.GroupPictureArmed = true;

        rig.Callback.Message(Rig.Event(GuiPointerAction.Release));

        Assert.DoesNotContain("stats", rig.Log);
    }

    [Fact]
    public void APressWhileASecondaryOwnerIsOpenLeavesTheStatsPanel()
    {
        var rig = new Rig();
        rig.ClubInCell();
        rig.Parts.World.ItemHover.SecondaryGraph = new byte[InventoryState.GraphBytes];
        rig.Parts.World.SpellWindow.GroupPictureArmed = true;

        rig.Callback.Message(Rig.Event(GuiPointerAction.Release));

        Assert.DoesNotContain("stats", rig.Log);
    }

    // orig: sub_77472 exe 0x6E2B2, link 07D5..081C: after the pick up the cursor is the held item's icon (sub_6C103(icon, 0)) and the cells get the frames of the
    // legal cells (sub_76EE9: bitmap 4 or 5 each)
    [Fact]
    public void PickingUpAnItemMakesItsIconTheCursorAndFramesTheCellsThatTakeItAtOnce()
    {
        var rig = new Rig();
        rig.Parts.World.Screens.OpenInventory(0);
        rig.Parts.World.Inventory.Presentation = rig.Parts.Host;
        rig.ClubInCell();
        rig.Parts.Items[3 * 21 + 12] = 0x34;
        rig.Parts.Items[3 * 21 + 13] = 0;
        var screens = rig.Parts.World.Screens;
        screens.Cells.Build(0);
        var cell = Enumerable.Range(4, 26).First(c => screens.Cells.ItemAt(c) >= 0);
        rig.Parts.Host.Log.Clear();
        rig.Log.Clear();
        rig.Parts.World.SpellWindow.GroupPictureArmed = true;

        rig.Callback.Message(Rig.Event(GuiPointerAction.Release, InventoryCells.ControlOfCell(cell)));

        Assert.True(rig.Parts.World.Screens.CellOperated);
        Assert.NotEqual(-1, rig.Parts.World.Inventory.State.HeldNode);
        Assert.Contains("cursor 34 0", rig.Log);
        Assert.Contains(rig.Parts.Host.Log, entry => entry.StartsWith("frame 4 ", StringComparison.Ordinal));
        Assert.Contains(rig.Parts.Host.Log, entry => entry.StartsWith("frame 29 ", StringComparison.Ordinal));
    }

    // orig: sub_77472 exe 0x6E2B2, link 00FE: a refused placement shows bitmap 6 and ends at link 081C, with neither the cursor nor the frames changed
    [Fact]
    public void ARefusedPlacementLeavesTheCursorAndTheFrames()
    {
        var rig = Empty();
        rig.Parts.World.Screens.OpenInventory(0);
        rig.Parts.World.Inventory.Presentation = rig.Parts.Host;
        Array.Fill(rig.Parts.World.Inventory.State.CellMap, (short)-1);
        rig.Hold(accepted: false);
        rig.Log.Clear();
        rig.Parts.World.SpellWindow.GroupPictureArmed = true;

        rig.Callback.Message(Rig.Event(GuiPointerAction.Release));

        Assert.Equal("That item cannot go there.", rig.Parts.World.Screens.Message);
        Assert.False(rig.Parts.World.Screens.CellOperated);
        Assert.DoesNotContain(rig.Log, entry => entry.StartsWith("cursor", StringComparison.Ordinal));
        Assert.DoesNotContain(rig.Parts.Host.Log, entry => entry.StartsWith("frame ", StringComparison.Ordinal));
    }

    // ---- the right press

    [Fact]
    public void ARightPressOnAnEmptyWornCellOpensNothingAndPutsTheSceneModeBack()
    {
        var rig = Empty();

        rig.Callback.Message(Rig.Event(GuiPointerAction.RightRelease, 0x2BCC + 5));

        Assert.Equal(["container 5", "mode 4"], rig.Log);
        Assert.Contains($"draw frames {50} {15} {InventoryCellCallback.PressedFrame} quiet", rig.Draws.Calls);
        Assert.Contains($"draw frames {50} {15} {5 + 5} quiet", rig.Draws.Calls);        // the frame of an empty worn cell is its number plus 5
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public void ARightPressOnAnItemOpensItsDetailsAndOffersUseOnlyForAMatchingClassMask(int memberMask, int offered)
    {
        var rig = new Rig();
        rig.ClubInCell();
        rig.Parts.World.SceneMode = 2;
        rig.Parts.Characters[18] = (byte)memberMask;
        rig.Parts.Template(4)[16] = 1;

        rig.Callback.Message(Rig.Event(GuiPointerAction.RightRelease));

        Assert.Contains("container 9", rig.Log);
        Assert.True(rig.Parts.World.ItemUse.DetailsOpen);
        Assert.Equal((10 * Cell, 3 * Cell), rig.Parts.World.ItemUse.DetailsPosition);
        Assert.Equal(offered, rig.Parts.World.ItemUse.DetailsUse);
        Assert.Equal("mode 4", rig.Log[^1]);
    }

    [Fact]
    public void AContainerThatOpensSkipsTheDetails()
    {
        var rig = new Rig();
        rig.ClubInCell();
        rig.Opens = true;

        rig.Callback.Message(Rig.Event(GuiPointerAction.RightRelease));

        Assert.False(rig.Parts.World.ItemUse.DetailsOpen);
        Assert.Equal("mode 4", rig.Log[^1]);
    }

    [Fact]
    public void ARightPressWithAHeldItemSelectsItsIconAsTheCursor()
    {
        var rig = new Rig();
        rig.ClubInCell();
        rig.Hold(accepted: true);
        rig.Parts.Items[1 * 21 + 12] = 0x34;
        rig.Parts.Items[1 * 21 + 13] = 0;

        rig.Callback.Message(Rig.Event(GuiPointerAction.RightRelease));

        Assert.Contains("cursor 34 0", rig.Log);
    }
}
