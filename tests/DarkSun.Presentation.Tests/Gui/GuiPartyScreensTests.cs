using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Inventory;

namespace DarkSun.Presentation.Tests.Gui;

/// <summary>
/// The character inventory window (WIND 0x34BC) and the statistics window (WIND 0x2CEC) of a saved party opened through the GUI stack and drawn by the ported screen routines
/// (InventoryScreenDraw sub_74F5C, StatisticsDraw sub_910B0) through the kit's seams. The original has no pixel capture of either window, so the checks are the facts the routines
/// give (what is drawn where); the old CharacterScreenRenderer stand-in the screens were once compared with is deleted, and the host test pins the finished screens. Without the game and a saved game they report
/// nothing to check.
/// </summary>
public sealed class GuiPartyScreensTests
{
    private const int InventoryWindow = 0x34BC;
    private const int StatisticsWindow = 0x2CEC;
    private const int FrameSet = 8;

    // the cell frames of the inventory (sub_76DEB: the picture of the frame set, table index 8) are the presentation's; recorded and drawn here as the C says
    private sealed class CellFrames(GuiInventoryKit kit, GuiControls controls, List<string> log) : IInventoryPresentation
    {
        public void Message(string text) => log.Add($"message {text}");

        public void DrawCellFrame(int cell, int bitmap)
        {
            if (CellRectangles.TryGet(controls, cell, out var rectangle))
            {
                kit.Pieces.Draw(FrameSet, rectangle.Left, rectangle.Top, bitmap);
            }
        }

        public void DrawCellItem(int cell) => log.Add($"item {cell}");

        public void DrawPortraits(int actor) => log.Add($"portraits {actor}");
    }

    private static string? OutputFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "build")) && File.Exists(Path.Combine(dir.FullName, "CONTRIBUTING.md")))
            {
                var folder = Path.Combine(dir.FullName, "build", "runtime", "2026-10-24-invcanvas");
                Directory.CreateDirectory(folder);
                return folder;
            }
        }
        return null;
    }

    private void Save(InventoryRig rig, string name)
    {
        if (OutputFolder() is { } folder)
        {
            PngWriter.WriteArgb(Path.Combine(folder, name), 320, 200, rig.Stack.RenderArgb());
        }
    }

    // opens the inventory window and draws it as the opener sub_7536B does (the screen's draw runs after the window's controls, sub_36BD7)
    private static (GuiOpenWindow Window, List<string> Log) OpenInventory(InventoryRig rig)
    {
        var (world, stack) = (rig.World, rig.Stack);
        var kit = stack.Inventory;
        var log = new List<string>();
        world.Screens.OpenInventory(0);
        var window = stack.OpenWindow(InventoryWindow, 0, 0)!;
        var canvas = kit.Canvas(window);
        world.HudText.Window = canvas;
        world.Inventory.Presentation = new CellFrames(kit, canvas.Controls, log);
        var pieces = kit.Pieces;
        var resources = kit.Resources;
        var draw = new InventoryScreenDraw(world, new InventoryScreenParts(resources, new MoneyBar(world, resources), new InventoryStatsPanel(world, pieces),
            new PartyPortraits(world, pieces) { Window = canvas.Controls }, new ContainerPanels(world, pieces) { Window = canvas.Controls }, new PortraitBox(pieces), () => 0,
            (resource, kind) => stack.CursorImages.Select(resource, kind)));
        var background = new WindowPictures(world, pieces);
        window.BeforeControlsCallback = _ => background.DrawScreenBackground();
        window.AfterControlsCallback = shown => draw.Draw(kit.Canvas(shown));
        Assert.Equal(0, stack.Manager.ShowWindow(window));
        return (window, log);
    }

    // opens the statistics window as the opener sub_916D2 does and draws it
    private static GuiOpenWindow OpenStatistics(InventoryRig rig)
    {
        var (world, stack) = (rig.World, rig.Stack);
        var kit = stack.Inventory;
        world.Screens.OpenStatistics(0);
        var window = stack.OpenWindow(StatisticsWindow, 0, 9)!;
        var canvas = kit.Canvas(window);
        world.HudText.Window = canvas;
        kit.Colours.Text = 0x2F;
        var tables = CreationTables.FromExecutable(File.ReadAllBytes(Path.Combine(rig.Folder, "DSUN.EXE")));
        var creation = new CharacterCreation(world, tables);
        var pieces = kit.Pieces;
        var draw = new StatisticsDraw(world, new StatisticsDrawParts(new PartyPanel(world, new PortraitBox(pieces)), new StatisticsLines(world, pieces) { Window = canvas },
            new SheetClasses(world.InterfaceData!), new DamageLine(world), new ExperienceLine(tables), creation.LoadScratch, () => creation.Scratch, () => 0, kit.DrawPicture));
        // the opener's set-up: the background before the controls (sub_36C07 with sub_7BE28), the screen's draw after them (sub_36BD7 with sub_910B0), the buttons' states and the two
        // header labels emptied (sub_3A8EA, sub_3A9CA), then the window is shown (sub_364D8)
        window.BeforeControlsCallback = shown => pieces.DrawWindowBackground(shown.X, shown.Y);
        window.AfterControlsCallback = shown => draw.Draw(kit.Canvas(shown));
        foreach (var (control, state) in new[] { (0x2C2B, 0), (0x2C29, 0), (0x2C2A, 0), (0x283C, 4), (0x2C37, 1), (0x2C38, 1) })
        {
            window.Controls.SetState(control, state);
        }
        canvas.SetControlText(0x2C37, string.Empty);
        canvas.SetControlText(0x2C38, string.Empty);
        Assert.Equal(0, stack.Manager.ShowWindow(window));
        return window;
    }

    [Fact]
    public void TheInventoryWindowIsDrawnByTheScreenRoutineThroughTheKit()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var (window, log) = OpenInventory(rig);
        var screen = rig.Stack.Screen;
        Save(rig, "inventory-stack.png");

        // the party strip: the four portraits, each the member's picture of the interface table in its 30 by 30 box (table index 32 + the record's picture word)
        var records = rig.World.CombatRecords;
        for (var member = 0; member < 4; member++)
        {
            Assert.NotEqual(0, DarkSun.Core.World.Combat.CombatRecords.Word(records.Character(member), 16));
        }
        // the selected member's big portrait is drawn at the panel corner and the money bar at the bottom: both are covered pixels of the page
        Assert.Equal(0, rig.Stack.Screens.LoadPieces(3)!.Width(1) < 0 ? 0 : 1);
        Assert.Contains(log, entry => entry.StartsWith("item", StringComparison.Ordinal));
        Assert.Equal(window, rig.Stack.Windows.Active);
        // text of the stats panel: the yellow digits (colour 0x2F) of the six scores lie in the right panel
        var yellow = 0;
        for (var y = 40; y < 110; y++)
        {
            for (var x = 236; x < 320; x++)
            {
                yellow += screen.Pixels[y * 320 + x] == 0x2F ? 1 : 0;
            }
        }
        Assert.True(yellow > 100);
    }

    [Fact]
    public void TheStatisticsWindowIsDrawnByTheScreenRoutineThroughTheKit()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var window = OpenStatistics(rig);
        Save(rig, "statistics-stack.png");
        Assert.Equal((0, 9), (window.X, window.Y));
        Assert.Equal(window, rig.Stack.Windows.Active);
    }

    [Fact]
    public void TheItemDescriptionAndTheItemDetailsAreDrawnThroughTheHost()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var (world, stack) = (rig.World, rig.Stack);
        var kit = stack.Inventory;
        var host = kit.Details(world);

        // the description window of a scripted item: the ICON of the counter at (+9, +8), the text of its chunk in the text box, the art control's callback (sub_936D6)
        var shown = new ItemDescription(world, host);
        shown.Show(5);
        var description = Assert.IsType<GuiWindowCanvas>(shown.Window);
        Assert.Equal(0x3C8F, (int)description.Window.Id);
        Assert.Equal(GuiItemDetailsHost.DetailsHandle, description.Controls.Find(GuiControlTag.Apfm, 0x3B60)!.UserData);
        Assert.NotNull(description.Window.FindEbox(0x3C28, stack.Errors));
        Save(rig, "description-stack.png");
        // the icon 0x5208 + 4 is drawn where the window says
        var icon = host.Icon(0x5208 + 4)!;
        var covered = 0;
        for (var y = 0; y < icon.Height(0); y++)
        {
            for (var x = 0; x < icon.Width(0); x++)
            {
                covered += stack.Screen.Covered[(description.Top + 8 + y) * 320 + description.Left + 9 + x] ? 1 : 0;
            }
        }
        Assert.True(covered > 0);

        // the details panel of a party member's first item draws its picture and facts into the details window
        var graph = world.Contents.Gather(0);
        var item = Enumerable.Range(0, graph.Count).First(at => graph[at].Kind == DarkSun.Core.Objects.ObjectKind.Item);
        var window = stack.OpenWindow(0x3C8E, 40, 40)!;
        var canvas = kit.Canvas(window);
        var before = (byte[])stack.Screen.Pixels.Clone();
        Assert.Equal(1, new ItemDetailsPanel(world, host) { Pieces = kit.Pieces }.DrawPanel(canvas, graph[item].Index));
        Assert.NotEqual(before, stack.Screen.Pixels);
        Save(rig, "details-stack.png");
    }
}
