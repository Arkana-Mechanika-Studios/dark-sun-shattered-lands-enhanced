using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The inventory window's small routines (overlays 158 and 175) over <see cref="PartsWorld"/>: the frames of the cells while an item is held, and the
/// pack and pouch panels. Expectations are worked out from the named assembly of sub_76EE9, sub_76FE8 and sub_6652D and the matched C of its helpers.
/// </summary>
public sealed class InventoryPartsWindowTests
{
    private sealed class Pictures(List<string> log) : IPieceBitmapSource
    {
        public IPieceBitmap? Read(int index) => new Picture(index, log);

        private sealed class Picture(int index, List<string> log) : IPieceBitmap
        {
            public int Width(int frame) => 10;

            public int Height(int frame) => 10;

            public void Draw(int x, int y, int frame) => log.Add($"picture {index} {x} {y}");
        }
    }

    private static GuiControls Window()
    {
        var controls = new List<GuiControlRecord>
        {
            new("APFM", 0x2BD1, 40, 60, 18, 18),                       // cell 5
            new("APFM", 0x2BD2, 70, 90, 18, 18),                       // cell 6
        };
        for (var i = 0; i < 12; i++)
        {
            controls.Add(new GuiControlRecord("APFM", ContainerPanels.PackFirstControl + i, 0, 0, 18, 18));
        }
        return new GuiControls(controls);
    }

    private static PartsWorld Party()
    {
        var w = new PartsWorld();
        w.World.Inventory.State.SelectedActor = 0;
        return w;
    }

    // a pack in cell 18 (position byte 14) of member 0: item 0 of template 2, flagged as a container of the given class
    private static PartsWorld WithContainer(int classNibble)
    {
        var w = Party();
        w.Describe(0, 100, 2, 14);
        w.Template(2)[15] = 8;
        w.Template(2)[8] = (byte)classNibble;
        w.Pack(0, 0);
        w.World.Inventory.Rebuild(0);
        w.Host.Log.Clear();
        return w;
    }

    [Fact]
    public void WhileAnItemIsHeldEveryCellGetsTheSelectionFrameOrThePlainOne()
    {
        var w = Party();
        w.Describe(1, 101, 3, 0);
        w.Hold(1);
        w.Characters[18] = 1;                                         // the character's class flags: the template's word at +16 decides
        w.Template(3)[16] = 1;
        w.World.CellFrames.MarkLegalCells();
        var state = w.World.Inventory.State;
        Assert.Equal(0, state.HeldNode);
        var frames = w.Host.Log.Where(l => l.StartsWith("frame ", StringComparison.Ordinal)).ToList();
        Assert.Equal(26, frames.Count);                               // cells 4..29
        Assert.All(frames, f => Assert.Equal("4", f.Split(' ')[2]));    // a class mask that fits: every cell accepts
        Assert.Equal("frame 4 4", frames[0]);
        Assert.Equal("frame 29 4", frames[^1]);
    }

    [Fact]
    public void ACellThatRefusesTheHeldItemGetsThePlainFrame()
    {
        var w = Party();
        w.Describe(1, 101, 3, 0);
        w.Hold(1);
        w.Characters[16] = 0;                                         // an inactive character refuses everything
        w.World.CellFrames.MarkLegalCells();
        var frames = w.Host.Log.Where(l => l.StartsWith("frame ", StringComparison.Ordinal)).ToList();
        Assert.Equal(26, frames.Count);
        Assert.All(frames, f => Assert.Equal("5", f.Split(' ')[2]));
    }

    [Fact]
    public void AnOpenPackAddsItsSixCellsAfterTheOthers()
    {
        var w = Party();
        w.Describe(1, 101, 3, 0);
        w.Hold(1);
        w.Characters[16] = 0;
        w.World.Inventory.State.PackOpen = true;
        w.World.CellFrames.MarkLegalCells();
        var frames = w.Host.Log.Where(l => l.StartsWith("frame ", StringComparison.Ordinal)).Select(l => int.Parse(l.Split(' ')[1])).ToList();
        Assert.Equal(32, frames.Count);
        Assert.Equal([36, 37, 38, 39, 40, 41], frames[26..]);
    }

    [Fact]
    public void AnOpenPouchUsesCellsFortyTwoAndTheResetDrawsThePlainFrameEverywhere()
    {
        var w = Party();
        w.World.Inventory.State.PouchOpen = true;
        w.World.CellFrames.ResetFrames();
        var frames = w.Host.Log.Where(l => l.StartsWith("frame ", StringComparison.Ordinal)).ToList();
        Assert.Equal(32, frames.Count);
        Assert.All(frames, f => Assert.Equal("5", f.Split(' ')[2]));
        Assert.Equal("frame 42 5", frames[26]);
        Assert.Equal("frame 47 5", frames[^1]);
    }

    [Fact]
    public void ThePackTakesPrecedenceWhenBothAreOpen()
    {
        var w = Party();
        w.World.Inventory.State.PackOpen = true;
        w.World.Inventory.State.PouchOpen = true;
        w.World.CellFrames.ResetFrames();
        Assert.Contains("frame 36 5", w.Host.Log);
        Assert.DoesNotContain("frame 42 5", w.Host.Log);
    }

    [Fact]
    public void ResettingWithNothingOpenDrawsOnlyTheTwentySixOwnCells()
    {
        var w = Party();
        w.World.CellFrames.ResetFrames();
        Assert.Equal(26, w.Host.Log.Count(l => l.StartsWith("frame ", StringComparison.Ordinal)));
    }

    [Fact]
    public void AnEmptyCellOpensNothing()
    {
        var w = WithContainer(5);
        var log = new List<string>();
        var panels = new ContainerPanels(w.World, new PieceBitmaps(new Pictures(log))) { Window = Window() };
        Assert.False(panels.Open(20));
        Assert.Empty(log);
        Assert.False(w.World.Inventory.State.PackOpen);
    }

    [Fact]
    public void AnItemThatIsNoContainerOpensNothing()
    {
        var w = WithContainer(5);
        w.Template(2)[15] = 7;                                        // flag 8 clear
        var panels = new ContainerPanels(w.World, new PieceBitmaps(new Pictures([]))) { Window = Window() };
        Assert.False(panels.Open(18));
        Assert.False(w.World.Inventory.State.PackOpen);
    }

    [Fact]
    public void AClassNibbleOfFiveMakesAPackOfCellsThirtySixToFortyOne()
    {
        var w = WithContainer(5);
        var log = new List<string>();
        var window = Window();
        var panels = new ContainerPanels(w.World, new PieceBitmaps(new Pictures(log))) { Window = window };
        Assert.True(panels.Open(18));
        var state = w.World.Inventory.State;
        Assert.True(state.PackOpen);
        Assert.False(state.PouchOpen);
        Assert.Equal(18, state.PackCell);
        Assert.Equal(0, state.ContainerParent);
        // the markers: the opening picture, then the one that stays, at the left of cell 6's control and the top of cell 5's, 0x12 further
        Assert.Equal(["picture 7 88 78", "picture 6 88 78"], log);
        for (var i = 0; i < 6; i++)
        {
            var own = window.Find("APFM", ContainerPanels.PackFirstControl + i)!;
            Assert.Equal(ContainerPanels.ContainerCellHandler, own.UserData);
            Assert.Equal(0x66, own.Status);
            var other = window.Find("APFM", ContainerPanels.PouchFirstControl + i)!;
            Assert.Equal(ContainerPanels.CharacterCellHandler, other.UserData);
            Assert.Equal(0xA0, other.Status);
        }
        var frames = w.Host.Log.Where(l => l.StartsWith("frame ", StringComparison.Ordinal)).ToList();
        Assert.Contains("frame 36 0", frames);
        Assert.Contains("frame 36 5", frames);
        Assert.Contains("frame 41 5", frames);
    }

    [Fact]
    public void TheCellControlCallbackOpensTheContainerOfItsCell()
    {
        var w = WithContainer(5);
        var panels = new ContainerPanels(w.World, new PieceBitmaps(new Pictures([]))) { Window = Window() };
        panels.OpenFromControl([1, 0x2BDE, 0x20]);                    // the control 0x2BD0 + 14 stands for cell 18
        var state = w.World.Inventory.State;
        Assert.True(state.PackOpen);
        Assert.Equal(18, state.PackCell);
        panels.OpenFromControl([1, 0x2BD0 + 20, 0x20]);               // cell 24 is empty: nothing happens
        Assert.Equal(18, state.PackCell);
    }

    [Fact]
    public void AnyOtherClassMakesAPouchOfCellsFortyTwoToFortySeven()
    {
        var w = WithContainer(3);
        var log = new List<string>();
        var window = Window();
        var panels = new ContainerPanels(w.World, new PieceBitmaps(new Pictures(log))) { Window = window };
        Assert.True(panels.Open(18));
        var state = w.World.Inventory.State;
        Assert.True(state.PouchOpen);
        Assert.False(state.PackOpen);
        Assert.Equal(18, state.PouchCell);
        Assert.Equal(["picture 5 88 78", "picture 4 88 78"], log);
        Assert.Equal(ContainerPanels.ContainerCellHandler, window.Find("APFM", ContainerPanels.PouchFirstControl)!.UserData);
        Assert.Equal(ContainerPanels.CharacterCellHandler, window.Find("APFM", ContainerPanels.PackFirstControl)!.UserData);
        Assert.Contains("frame 42 5", w.Host.Log);
    }

    [Fact]
    public void OpeningACloseClosesWhatWasOpenFirst()
    {
        var w = WithContainer(5);
        var window = Window();
        window.SetUserData(ContainerPanels.PouchFirstControl, 77);
        w.World.Inventory.State.PouchOpen = true;
        var panels = new ContainerPanels(w.World, new PieceBitmaps(new Pictures([]))) { Window = window };
        Assert.True(panels.Open(18));
        Assert.False(w.World.Inventory.State.PouchOpen);
        Assert.True(w.World.Inventory.State.PackOpen);
        Assert.Equal(ContainerPanels.CharacterCellHandler, window.Find("APFM", ContainerPanels.PouchFirstControl)!.UserData);   // zeroed, then set again
    }

    [Fact]
    public void ClosingAPanelClearsItsStateWordAndTheUserFieldsOfItsControls()
    {
        var w = Party();
        var window = Window();
        for (var i = 0; i < 12; i++)
        {
            window.SetUserData(ContainerPanels.PackFirstControl + i, 9);
        }
        var state = w.World.Inventory.State;
        state.PackOpen = true;
        state.PouchOpen = true;
        var panels = new ContainerPanels(w.World, new PieceBitmaps(new Pictures([]))) { Window = window };
        panels.ClosePack();
        Assert.False(state.PackOpen);
        Assert.True(state.PouchOpen);
        Assert.All(Enumerable.Range(0, 6), i => Assert.Equal(0u, window.Find("APFM", ContainerPanels.PackFirstControl + i)!.UserData));
        Assert.All(Enumerable.Range(0, 6), i => Assert.Equal(9u, window.Find("APFM", ContainerPanels.PouchFirstControl + i)!.UserData));
        panels.ClosePouch();
        Assert.False(state.PouchOpen);
        Assert.All(Enumerable.Range(0, 6), i => Assert.Equal(0u, window.Find("APFM", ContainerPanels.PouchFirstControl + i)!.UserData));
    }

    [Fact]
    public void ClosingBothClearsBothAndAClosedWindowIsAnError()
    {
        var w = Party();
        var state = w.World.Inventory.State;
        state.PackOpen = true;
        state.PouchOpen = true;
        var panels = new ContainerPanels(w.World, new PieceBitmaps(new Pictures([]))) { Window = Window() };
        panels.CloseBoth();
        Assert.False(state.PackOpen);
        Assert.False(state.PouchOpen);
        Assert.Throws<InvalidOperationException>(() => new ContainerPanels(w.World, new PieceBitmaps(new Pictures([]))).CloseBoth());
    }

    [Fact]
    public void TheSixCellRebuildCallbackRebuildsAndAnswersZero()
    {
        var w = Party();
        var panels = new ContainerPanels(w.World, new PieceBitmaps(new Pictures([])));
        w.World.Inventory.State.SixCellOwner = PartsWorld.PackBase;
        w.Describe(2, 102, 3, 1);
        w.Pack(0, 2);
        w.World.Inventory.State.SixCellOwner = PartsWorld.PackBase;
        Assert.Equal(0, panels.RebuildSixCell());
    }
}
