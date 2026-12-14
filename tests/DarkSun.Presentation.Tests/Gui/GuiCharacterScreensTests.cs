using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Inventory;
using Xunit.Abstractions;

namespace DarkSun.Presentation.Tests.Gui;

/// <summary>
/// The character-screen openers of the GUI stack (<see cref="GuiCharacterScreens"/>) on the saved party SAVE01.SAV: the inventory window shows the first member's items in the cells
/// (DrawCellItem sub_7702F through <see cref="GuiInventoryPresentation"/>), the controls' handles resolve through the stack's notification table, and the statistics screen opens
/// with its states. Without the game and the save they report nothing to check.
/// </summary>
public sealed class GuiCharacterScreensTests(ITestOutputHelper output)
{
    private static string? OutputFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "build")) && File.Exists(Path.Combine(dir.FullName, "CONTRIBUTING.md")))
            {
                var folder = Path.Combine(dir.FullName, "build", "runtime", "2026-10-24-invpres");
                Directory.CreateDirectory(folder);
                return folder;
            }
        }
        return null;
    }

    private static void Save(InventoryRig rig, string name)
    {
        if (OutputFolder() is { } folder)
        {
            PngWriter.WriteArgb(Path.Combine(folder, name), 320, 200, rig.Stack.RenderArgb());
        }
    }

    // the screens open from a running scene (mode 1), which they suspend (mode 2): the scene mode decides which of the lower buttons the openers hide
    private static GuiCharacterScreens Screens(InventoryRig rig)
    {
        rig.World.SceneMode = 1;
        return new(rig.Stack, rig.World, CreationTables.FromExecutable(File.ReadAllBytes(Path.Combine(rig.Folder, "DSUN.EXE"))));
    }

    // the occupied cells of the selected member that have a control (4..29), by the cell map
    private static int[] OccupiedCells(InventoryRig rig) =>
        [.. Enumerable.Range(4, 26).Where(cell => rig.World.Inventory.State.CellMap[cell] != -1)];

    // a stand-in presentation that draws the frames only (what the stack drew before the item draw was ported), to see which pixels are the items'
    private sealed class FramesOnly(GuiInventoryPresentation inner) : IInventoryPresentation
    {
        public void Message(string text) => inner.Message(text);

        public void DrawCellFrame(int cell, int bitmap) => inner.DrawCellFrame(cell, bitmap);

        public void DrawCellItem(int cell)
        {
        }

        public void DrawPortraits(int actor) => inner.DrawPortraits(actor);
    }

    [Fact]
    public void TheInventoryOpenerShowsTheFirstMembersItemsInTheCells()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var opener = Screens(rig);
        var window = opener.OpenInventory(0);
        var screen = rig.Stack.Screen;
        Save(rig, "inventory-items.png");
        var withItems = (byte[])screen.Pixels.Clone();
        Assert.Equal(window, opener.Window);
        Assert.Equal(CharacterScreen.Inventory, rig.World.Screens.Open);
        Assert.Equal(window, rig.Stack.Windows.Active);

        // the same screen opened again with the frames only (a second rig of the same save): the pixels that differ lie in the occupied cells' 16 by 16 boxes and nowhere else
        var occupied = OccupiedCells(rig);
        Assert.NotEmpty(occupied);
        var inventory = rig.World.Inventory;
        var other = InventoryRig.Open()!;
        var plain = Screens(other);
        other.World.Inventory.Presentation = new FramesOnly((GuiInventoryPresentation)other.World.Inventory.Presentation);
        plain.OpenInventory(0);
        Save(other, "inventory-frames.png");
        var framesOnly = other.Stack.Screen.Pixels;
        var canvas = rig.Stack.Inventory.Canvas(window);
        var boxes = new HashSet<int>();
        var differing = 0;
        foreach (var cell in occupied)
        {
            CellRectangles.TryGet(canvas.Controls, cell, out var rectangle);
            var changed = 0;
            for (var y = rectangle.Top; y <= rectangle.Top + 17; y++)
            {
                for (var x = rectangle.Left; x <= rectangle.Left + 17; x++)
                {
                    var at = y * 320 + x;
                    if (withItems[at] != framesOnly[at])
                    {
                        changed++;
                        boxes.Add(at);
                    }
                }
            }
            output.WriteLine($"cell {cell}: icon word {inventory.CellIcon(cell)}, {changed} pixels are the item's");
            Assert.True(changed > 0, $"cell {cell} shows no item");
            differing += changed;
        }
        var others = Enumerable.Range(0, withItems.Length).Where(at => withItems[at] != framesOnly[at] && !boxes.Contains(at)).ToArray();
        output.WriteLine($"{others.Length} other differing pixels" + (others.Length == 0 ? "" : $", x {others.Min(at => at % 320)}..{others.Max(at => at % 320)}, y {others.Min(at => at / 320)}..{others.Max(at => at / 320)}"));
        Assert.Empty(others);
        output.WriteLine($"{occupied.Length} occupied cells, {differing} item pixels");
    }

    [Fact]
    public void AnEmptyCellHasNoIconAndAnOccupiedOneGetsItsDefinitionsIcon()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var opener = Screens(rig);
        opener.OpenInventory(0);
        var inventory = rig.World.Inventory;
        var map = inventory.State.CellMap;
        foreach (var cell in Enumerable.Range(4, 26))
        {
            var icon = inventory.CellIcon(cell);
            Assert.Equal(map[cell] == -1, icon == 0 && map[cell] == -1);
            if (map[cell] != -1)
            {
                Assert.NotEqual(0, icon);
            }
        }
        Assert.Equal(0, inventory.CellIcon(3));
        Assert.Equal(0, inventory.CellIcon(48));
    }

    [Fact]
    public void TheControlsHandlesResolveThroughTheStacksNotificationTable()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var opener = Screens(rig);
        var window = opener.OpenInventory(0);
        var handlers = rig.Stack.Manager.NotificationHandlers!;
        var cell = window.Controls.Find(GuiControlTag.Apfm, 0x2BD0)!;
        Assert.NotEqual(0u, cell.UserData);
        Assert.NotNull(handlers(cell));
        Assert.NotNull(handlers(window.Controls.Find(GuiControlTag.Apfm, 0x2BC0)!));

        // the details window's art control holds the handle of sub_92390; the table resolves it to the world's details callback
        var shown = new ItemDescription(rig.World, rig.Stack.Inventory.Details(rig.World));
        shown.Show(5);
        var description = Assert.IsType<GuiWindowCanvas>(shown.Window);
        var art = description.Controls.Find(GuiControlTag.Apfm, 0x3B60)!;
        Assert.Equal(GuiItemDetailsHost.DetailsHandle, art.UserData);
        Assert.NotNull(handlers(art));
        Assert.Null(handlers(art with { UserData = 0x12345 }));
    }

    [Fact]
    public void TheStatisticsOpenerSetsTheStatesAndDrawsTheSheet()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var opener = Screens(rig);
        var window = opener.OpenStatistics(0);
        Save(rig, "statistics-opener.png");
        Assert.Equal((0, 9), (window.X, window.Y));
        Assert.Equal(CharacterScreen.Statistics, rig.World.Screens.Open);
        Assert.Equal(CharacterScreen.Statistics, opener.Screen);
        Assert.NotNull(rig.Stack.Manager.NotificationHandlers!(window.Controls.Find(GuiControlTag.Apfm, 0x2BCF)!));
        opener.Close();
        Assert.Equal(CharacterScreen.None, rig.World.Screens.Open);
        Assert.Null(opener.Window);
    }

    // GitHub issue #10: the help line's idle callback stayed after the screen closed and ran with the main window cleared (DS:11A4 null) once a fight closed the command bar
    [Fact]
    public void ClosingAScreenRemovesTheHelpLinesIdleCallback()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var opener = Screens(rig);
        foreach (var open in new Func<GuiOpenWindow>[] { () => opener.OpenStatistics(0), () => opener.OpenInventory(0) })
        {
            open();
            Assert.NotNull(rig.Stack.Dispatcher.IdleCallback);
            opener.Close();
            Assert.Null(rig.Stack.Dispatcher.IdleCallback);
            rig.World.HudText.Window = null;
            Assert.Equal(0, rig.Stack.Dispatcher.Dispatch(GuiMessage.Of(GuiEvent.Idle, 0, 0)));
        }
    }

    [Fact]
    public void TheNavigationButtonsMoveBetweenTheTwoScreens()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var opener = Screens(rig);
        rig.Stack.KeyTarget.Window = opener.OpenStatistics(0);
        rig.Stack.Dispatcher.Dispatch(GuiMessage.Of(GuiEvent.Control, CharacterScreens.InventoryButton, CharacterScreens.LeftClick));
        output.WriteLine($"open {rig.World.Screens.Open}, window {opener.Screen}");
        Save(rig, "navigated-inventory.png");
        Assert.Equal(CharacterScreen.Inventory, rig.World.Screens.Open);
        Assert.Equal(CharacterScreen.Inventory, opener.Screen);
    }
}
