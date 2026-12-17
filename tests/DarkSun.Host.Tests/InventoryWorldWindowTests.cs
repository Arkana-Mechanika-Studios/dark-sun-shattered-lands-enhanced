using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The inventory of a saved party opened from the command bar of the world window (a hidden SDL window, the interface composed as the game composes it), driven by the window's own pointer
/// and key paths and the loop's idle steps. Without the game and a saved game they report nothing to check.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class InventoryWorldWindowTests(ITestOutputHelper output)
{
    private const ushort KeyTab = 0x0F09;
    private const int PartyButton = 0x2C2C;

    private sealed class Rig : IDisposable
    {
        public required GuiSession Gui;
        public required WorldWindow Window;
        public required GameSession Game;

        public GuiStack Stack => Gui.Stack;

        public GameWorld World => Game.World;

        public GuiOpenWindow Inventory => Window.Screens!.Characters.Window ?? throw new InvalidOperationException("The inventory is not open.");

        // one pass of the window's loop without the pacing: the world's idle step, the screens' idle pass (the page kept for the next frame) and the frame composed
        public void Frame()
        {
            Window.IdleStep();
            Window.Screens!.Tick();
            Window.Capture();
        }

        public void Move(int x, int y)
        {
            Window.PointerMove(x, y);
            Frame();
        }

        public void Click(int x, int y)
        {
            Window.PointerClick(x, y, false);
            Frame();
        }

        public void Dispose()
        {
            Window.Dispose();
            Gui.Dispose();
            SDL_Quit();
        }
    }

    private static Rig? Open()
    {
        var folder = GameDirectory.Locate();
        var save = TestInputs.Save("SAVE01.SAV");
        if (folder is null || save is null || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")) || !File.Exists(Path.Combine(folder, "DSUN.EXE")) || !SDL_Init(InitVideo))
        {
            return null;
        }
        PlayCommand.SetFolder(folder);
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
        var shared = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
        var art = GuiArt.Load(resource, shared, GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "SEGOBJEX.GFF"))), resource);
        var gui = new GuiSession(folder, visible: false);
        var window = new WorldWindow(TextWindowArt.Load(resource, shared), visible: false, gui);
        var game = GameSession.Open(folder, save, window.Text, PlayCommand.MakeView, _ => { });
        window.Attach(game, art);
        return new Rig { Gui = gui, Window = window, Game = game };
    }

    private static (int X, int Y) Centre(GuiOpenWindow window, int control)
    {
        var record = window.Controls.Find(GuiControlTag.Apfm, control) ?? window.Controls.Button(control) ?? throw new InvalidOperationException($"no control {control:X}");
        return (window.X + record.Left + record.Width / 2, window.Y + record.Top + record.Height / 2);
    }

    // Tab brings up the command bar (sub_79E43), its INVENTORY button the selected member's inventory (sub_6B757's case, sub_7536B)
    private static void OpenInventoryFromTheBar(Rig rig)
    {
        rig.Move(160, 100);
        Assert.True(rig.Window.KeyWordPressed(KeyTab));
        Assert.True(rig.World.CommandBar.IsOpen);
        var (x, y) = Centre(rig.World.CommandBar.GuiWindow!, ScreenButton.Inventory);
        rig.Click(x, y);
        Assert.Equal(CharacterScreen.Inventory, rig.World.Screens.Open);
    }

    // GitHub issue #15: with an item in hand, the hover frames (sub_75F08: frames 7 and 8 of 3931:002F through sub_78AC0) of the cells the pointer had left kept pieces of their rectangle
    // where the held item's cursor had stood: the frame was drawn over the cursor on the stack's one page, and the cursor's next erase put back the pixels it had saved before the
    // frame. The original draws the frame on the work page and carries it to the shown page with the cursor drawn into the copy (sub_3F440), so nothing of it stays behind
    [Fact]
    public void TheHoverFramesOfTheCellsAHeldItemPassedOverLeaveNothingBehind()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var (world, stack) = (rig.World, rig.Stack);
        OpenInventoryFromTheBar(rig);
        var inventory = rig.Inventory;
        var state = world.Inventory.State;
        var occupied = Enumerable.Range(0x2BD0, 0x1A).Where(control => state.CellMap[InventoryCells.CellOfControl(control)] != -1).ToList();
        Assert.True(occupied.Count >= 3, "SAVE01's first member has items in three cells");

        // the first item in hand, and the screen drawn again by its INVENTORY button (the window's draw sub_74F5C): the cursor is the item's icon and the cells that would take it
        // have the selection frame
        var (x, y) = Centre(inventory, occupied[0]);
        rig.Click(x, y);
        Assert.NotEqual(-1, state.HeldNode);
        (x, y) = Centre(inventory, CharacterScreens.InventoryButton);
        rig.Click(x, y);
        Assert.Equal(world.Containers.HeldIcon(), stack.CursorImages.Resource);

        // the pointer crosses the other items' cells from right to left and from bottom to top, so that the cursor stands over the frames of the cells it has just left
        foreach (var control in occupied.Skip(1).Reverse())
        {
            (x, y) = Centre(inventory, control);
            for (var step = 12; step >= -12; step -= 3)
            {
                rig.Move(x + step, y + step / 2);
            }
        }
        var (awayX, awayY) = (inventory.X + 4, inventory.Y + 4);
        rig.Move(awayX, awayY);

        // the frames drawn again with the cursor off the page change nothing: every cell has the frame of the held item's legal cells and no piece of a hover frame
        var left = stack.Screen.Pixels.ToArray();
        stack.WithoutCursor(world.CellFrames.MarkLegalCells);
        var redrawn = stack.Screen.Pixels;
        var differing = Enumerable.Range(0, left.Length).Where(i => left[i] != redrawn[i]).ToList();
        output.WriteLine($"{differing.Count} pixels differ: {string.Join(" ", differing.Take(20).Select(i => $"({i % 320}, {i / 320}) {left[i]:X2} for {redrawn[i]:X2}"))}");
        Assert.Empty(differing);
    }

    // GitHub issue #15: the PARTY button of the inventory (sub_7929B, case 0x2C2C) runs the inventory's closer and opens the command bar (sub_6B757), whose suspension holds until the
    // bar's own exits resume the scene; the host resumed the scene once the inventory had closed, so the bar's entering (sub_6B91D: sub_29C89(0)) chose the wait cursor 0x177A and the
    // hourglass stayed over the bar
    [Fact]
    public void ThePartyButtonLeavesTheSceneSuspendedUnderTheCommandBarAndTheArrowOverIt()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var (world, stack) = (rig.World, rig.Stack);
        OpenInventoryFromTheBar(rig);
        var (x, y) = Centre(rig.Inventory, PartyButton);
        rig.Click(x, y);

        Assert.Equal(CharacterScreen.None, world.Screens.Open);
        Assert.True(world.CommandBar.IsOpen);
        Assert.Equal(SceneModes.Suspended, world.SceneMode);
        var bar = world.CommandBar.GuiWindow!;
        (x, y) = Centre(bar, ScreenButton.Inventory);
        rig.Move(x, y);
        rig.Move(x + 20, y + 20);
        Assert.Equal(SceneModes.Suspended, world.SceneMode);
        Assert.Equal(GuiCursorResource.Default, stack.CursorImages.Resource);
    }

    // the EXIT button leaves the screens for the scene, which runs again (sub_7929B, case 0x2844: the closer, then sub_27CC9)
    [Fact]
    public void TheExitButtonResumesTheScene()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        OpenInventoryFromTheBar(rig);
        var (x, y) = Centre(rig.Inventory, CharacterScreens.ExitButton);
        rig.Click(x, y);

        Assert.Equal(CharacterScreen.None, rig.World.Screens.Open);
        Assert.False(rig.World.CommandBar.IsOpen);
        Assert.Equal(SceneModes.Running, rig.World.SceneMode);
    }
}
