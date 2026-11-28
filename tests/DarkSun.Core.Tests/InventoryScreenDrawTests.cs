using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>
/// The redraw of the whole character inventory screen (sub_74F5C, matched C) over <see cref="PartsWorld"/>, a window that logs what is drawn and pictures that log where they go.
/// The expectations are worked out from the C and the disassembly; the original has no captured case for it.
/// </summary>
public sealed class InventoryScreenDrawTests
{
    private const int DataSegment = ExecutableRig.DataSegment;

    private sealed class Resources(List<string> log, bool present = true) : IPieceBitmapResources
    {
        public IPieceBitmap? Read(int resourceId, bool firstFrameOnly) => present ? new PartsBitmap($"bmp{resourceId:X}", 20, 10, log) : null;

        public int ObjectBitmap(int objectId) => -1;
    }

    private sealed class Pictures(List<string> log) : IPieceBitmapSource
    {
        public IPieceBitmap? Read(int index) => new PartsBitmap($"picture {index}", 10, 10, log);
    }

    private sealed class Presentation(List<string> log) : IPartyPresentation
    {
        public void DrawInterfaceBitmap(int number, int x, int y, int mode) => log.Add($"interface {number} {x},{y}");
    }

    private static byte[] Executable()
    {
        var exe = PartsWorld.Executable();
        Array.Copy(SheetExecutable.Bytes(), DataSegment + 0xE00, exe, DataSegment + 0xE00, 0x600);
        Encoding.Latin1.GetBytes("%C%C%C%d").CopyTo(exe, DataSegment + 0x1A43);
        Encoding.Latin1.GetBytes("%C%C%CPSI:").CopyTo(exe, DataSegment + 0x1A4C);
        Encoding.Latin1.GetBytes("Fine").CopyTo(exe, DataSegment + 0x3500);
        BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + 0x11DC + 4), 0x3500);
        return exe;
    }

    private sealed class Rig
    {
        public Rig(bool barsPresent = true)
        {
            World = new PartsWorld();
            World.World.InterfaceData = PartsData.FromExecutable(Executable());
            World.World.PartyPresentation = new Presentation(Log);
            World.World.EffectScreen.KindFlags = new EffectKindFlags(new byte[EffectKindFlags.Size]);
            var records = new List<GuiControlRecord>();
            foreach (var id in Enumerable.Range(0x2C24, 4).Concat(Enumerable.Range(0x2C2D, 4)).Concat(Enumerable.Range(0x2C31, 4)))
            {
                records.Add(new GuiControlRecord("BUTN", id, 0, 0, 5, 5));
            }
            foreach (var cell in Enumerable.Range(4, 44))
            {
                records.Add(new GuiControlRecord("APFM", InventoryCells.ControlOfCell(cell), 10 * cell, 20, 8, 8));
            }
            Canvas = new PartsCanvas { Log = Log, Controls = new GuiControls(records) { StateChanged = (id, state) => Log.Add($"state {id:X} {state}") } };
            World.World.HudText.Window = Canvas;
            var pieces = new PieceBitmaps(new Pictures(Log));
            Frame = new PartyPortraits(World.World, pieces) { Window = Canvas.Controls };
            Panels = new ContainerPanels(World.World, pieces) { Window = Canvas.Controls };
            var resources = new Resources(Log, barsPresent);
            Draw = new InventoryScreenDraw(World.World, new InventoryScreenParts(resources, new MoneyBar(World.World, resources), new InventoryStatsPanel(World.World, pieces), Frame, Panels,
                new PortraitBox(pieces), () => 2, (resource, kind) => Log.Add($"cursor {resource:X} {kind}")));
            World.World.Screens.Refresh = false;
            World.World.Inventory.Presentation = new Spy(Log);
            World.Name(0, "Rikus");
            World.Name(1, "Tithian");
        }

        public PartsWorld World { get; }

        public List<string> Log { get; } = [];

        public PartsCanvas Canvas { get; }

        public PartyPortraits Frame { get; }

        public ContainerPanels Panels { get; }

        public InventoryScreenDraw Draw { get; }

        public int Index(string entry) => Log.IndexOf(entry);

        public void NoCharacter(int member) => PartsWorld.Word(World.Characters, member * 71 + 16, 0);
    }

    private sealed class Spy(List<string> log) : IInventoryPresentation
    {
        public void Message(string text) => log.Add($"message {text}");

        public void DrawCellFrame(int cell, int bitmap) => log.Add($"frame {cell} {bitmap}");

        public void DrawCellItem(int cell) => log.Add($"item {cell}");

        public void DrawPortraits(int actor) => log.Add($"portraits {actor}");
    }

    [Fact]
    public void TheColoursAreSetFirstAndTheStatsPanelFollowsWhileThereIsNoSecondaryOwner()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Draw.Draw(rig.Canvas));

        Assert.Equal("mode 4", rig.Log[0]);
        Assert.Contains("draw picture 2 233,4 frame 0", rig.Log);
        Assert.DoesNotContain("interface 2 233,4", rig.Log);
    }

    [Fact]
    public void ASecondaryOwnerDrawsItsPanelInsteadOfTheStats()
    {
        var rig = new Rig();
        rig.World.World.Inventory.State.SecondaryOwner = 5;

        rig.Draw.Draw(rig.Canvas);

        Assert.Contains("interface 2 233,4", rig.Log);
        Assert.DoesNotContain("draw picture 2 233,4 frame 0", rig.Log);
    }

    [Fact]
    public void TheBarsAreDrawnAtTheirPlacesAndTheMoneyFollows()
    {
        var rig = new Rig();

        rig.Draw.Draw(rig.Canvas);

        var first = rig.Index("draw bmp32C8 53,3 frame 1");
        var second = rig.Index("draw bmp32C8 46,161 frame 3");
        Assert.True(first >= 0 && second > first);
        Assert.Contains(rig.Log, entry => entry.StartsWith("format 60,185 ", StringComparison.Ordinal));
    }

    [Fact]
    public void WithTheRefreshWordSetOnlyTheFirstBarIsDrawnAndNeitherTheColoursNorTheMoneyNorThePortraits()
    {
        var rig = new Rig();
        rig.World.World.Screens.Refresh = true;

        rig.Draw.Draw(rig.Canvas);

        Assert.Contains("draw bmp32C8 53,3 frame 1", rig.Log);
        Assert.DoesNotContain("draw bmp32C8 46,161 frame 3", rig.Log);
        Assert.DoesNotContain(rig.Log, entry => entry.StartsWith("format 60,185 ", StringComparison.Ordinal));
        Assert.NotEqual("mode 4", rig.Log[0]);
        Assert.DoesNotContain(rig.Log, entry => entry.StartsWith("draw picture 3", StringComparison.Ordinal) && entry.Contains(" 13,", StringComparison.Ordinal));
    }

    [Fact]
    public void ABarThatCannotBeReadDrawsNothingOfIt()
    {
        var rig = new Rig(barsPresent: false);

        rig.Draw.Draw(rig.Canvas);

        Assert.DoesNotContain(rig.Log, entry => entry.StartsWith("draw bmp32C8", StringComparison.Ordinal));
    }

    [Fact]
    public void TheNameOfTheActiveActorGoesToTheBoxAndTheHeaderInCapitals()
    {
        var rig = new Rig();
        rig.World.World.Screens.OpenInventory(1);
        rig.World.World.Inventory.State.SelectedActor = 1;
        rig.Log.Clear();

        rig.Draw.Draw(rig.Canvas);

        Assert.Contains("textbox FA3 'Tithian'", rig.Log);
        Assert.Contains("control 2C36 'TITHIAN'", rig.Log);
    }

    [Fact]
    public void ASelectedMemberWithoutACharacterShowsTheInactiveText()
    {
        var rig = new Rig();
        rig.NoCharacter(3);
        rig.World.World.Inventory.State.SelectedActor = 3;

        rig.Draw.Draw(rig.Canvas);

        Assert.Contains("textbox FA3 'refusal 181E'", rig.Log);
    }

    [Fact]
    public void EachMemberWithACharacterGetsItsColourPortraitHitPointsAndStatus()
    {
        var rig = new Rig();
        rig.NoCharacter(2);
        rig.NoCharacter(3);
        rig.World.World.Inventory.State.SelectedActor = 1;
        PartsWorld.Word(rig.World.Combat, 1 * 58 + 24, 3);
        PartsWorld.Word(rig.World.Combat, 1 * 58, 12);
        PartsWorld.Word(rig.World.Characters, 1 * 71 + 8, 30);
        rig.World.Combat[1 * 58 + 28] = 1;

        rig.Draw.Draw(rig.Canvas);

        // the portrait of member 1 in the 30 by 30 box at (0xD, 0x30 + 6): the picture 3 + 0x20 = 35, 10 by 10, stands on the box's bottom in its middle
        Assert.Contains("draw picture 35 24,75 frame 0", rig.Log);
        Assert.Contains("draw picture 32 24,27 frame 0", rig.Log);
        // the hit points are centred on 0x1B (the text is 40 wide) at y = 0x30 * member + 0x26 and the status in its field of 50 at (1, 0x30 * member + 0x2C)
        Assert.Contains("format 7,86 %C%C%C%s [0,255,254,47,20,18,12/30]", rig.Log);
        Assert.Contains("text 10,92 47/18 'Fine'", rig.Log);
        // the text colour was 0x2F for the selected member and 0x34 for the others at the time they were drawn
        Assert.Contains("format 15,38 %C%C%C%s [0,255,254,52,20,18,0/0]", rig.Log);
        Assert.Contains("text 26,44 52/18 ''", rig.Log);                        // status 0 is the first entry of the table, the empty text
    }

    [Fact]
    public void AMemberWithoutACharacterHidesItsControlsAndTheOthersAreMarkedByTheirFlag()
    {
        var rig = new Rig();
        rig.NoCharacter(2);
        rig.World.Combat[0 * 58 + CombatRecords.Flags] = 0x20;

        rig.Draw.Draw(rig.Canvas);

        Assert.Contains("state 2C31 4", rig.Log);
        Assert.DoesNotContain("state 2C32 4", rig.Log);
        var hidden = rig.Index("state 2C26 1");
        Assert.True(hidden >= 0);
        Assert.Equal(["state 2C26 1", "state 2C26 0", "state 2C2F 1", "state 2C33 1"], rig.Log.Skip(hidden).Take(4));
    }

    [Fact]
    public void TheSelectedPortraitAndTheModeButtonAreSetToThePressedLook()
    {
        var rig = new Rig();
        rig.World.World.Inventory.State.SelectedActor = 1;

        rig.Draw.Draw(rig.Canvas);

        Assert.Contains("state 2C25 4", rig.Log);
        Assert.Contains("state 2C2F 4", rig.Log);
    }

    [Fact]
    public void WithNoContainerOpenThePortraitOfTheSelectedMemberIsDrawnAfterItsFrame()
    {
        var rig = new Rig();
        rig.World.World.Inventory.State.SelectedActor = 0;
        PartsWorld.Word(rig.World.Combat, 24, 5);

        rig.Draw.Draw(rig.Canvas);

        var frame = rig.Log.FindIndex(entry => entry == "draw picture 3 " + (10 * 6 + 18) + "," + (20 + 18) + " frame 0");
        var portrait = rig.Log.FindIndex(entry => entry.StartsWith("draw picture 23 ", StringComparison.Ordinal));
        Assert.True(frame >= 0 && portrait > frame);
    }

    [Fact]
    public void AnOpenPackDrawsItsMarkerAndItsSixCellsInsteadOfThePortrait()
    {
        var rig = new Rig();
        rig.World.World.Inventory.State.PackOpen = true;
        rig.World.World.Inventory.State.CellMap[38] = 7;
        PartsWorld.Word(rig.World.Combat, 24, 5);

        rig.Draw.Draw(rig.Canvas);

        Assert.Contains("draw picture 6 78,38 frame 0", rig.Log);
        foreach (var cell in Enumerable.Range(36, 6))
        {
            Assert.Contains($"frame {cell} 0", rig.Log);
        }
        Assert.DoesNotContain(rig.Log, entry => entry.StartsWith("draw picture 23 ", StringComparison.Ordinal));
    }

    [Fact]
    public void AnOpenPouchDrawsItsMarkerAndCells42To47()
    {
        var rig = new Rig();
        rig.World.World.Inventory.State.PouchOpen = true;

        rig.Draw.Draw(rig.Canvas);

        Assert.Contains("draw picture 4 78,38 frame 0", rig.Log);
        foreach (var cell in Enumerable.Range(42, 6))
        {
            Assert.Contains($"frame {cell} 0", rig.Log);
        }
        Assert.DoesNotContain(rig.Log, entry => entry == "frame 36 0");
    }

    [Fact]
    public void TheCellsAreRefreshedAndWithoutAHeldItemTheCursorIsThePointer()
    {
        var rig = new Rig();

        rig.Draw.Draw(rig.Canvas);

        Assert.Contains("frame 4 5", rig.Log);
        Assert.Equal(["mode 4", "cursor 1771 1", "refresh"], rig.Log.TakeLast(3));
    }

    [Fact]
    public void AHeldItemMakesTheCursorItsIconAfterTheLegalCellsAreMarked()
    {
        var rig = new Rig();
        rig.World.Hold(10);
        rig.World.Describe(10, 77, 1, 0);
        rig.World.World.Inventory.State.HeldNode = 0;
        PartsWorld.Word(rig.World.Items, 10 * 21 + 12, 0x270F);

        rig.Draw.Draw(rig.Canvas);

        // without a resource source the icon of the definition is 0, and 0 is what the item then holds
        Assert.Equal(0, BinaryPrimitives.ReadInt16LittleEndian(rig.World.Item(10)[12..]));
        Assert.Contains("cursor 0 0", rig.Log);
        Assert.DoesNotContain("cursor 1771 1", rig.Log);
    }
}
