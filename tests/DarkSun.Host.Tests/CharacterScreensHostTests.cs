using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Inventory;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The statistics screen and the character inventory of a saved party run through the character screens host on a GUI session in a hidden SDL window: the hot keys open the stack's
/// windows, the clicks and keys are driver records through the session's input queue, the page is put back onto the world window's page. Without the game and a saved game they report
/// nothing to check.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class CharacterScreensHostTests(ITestOutputHelper output)
{
    private sealed class NoText : IScriptText
    {
        public void Print(ReadOnlySpan<byte> text, int mode) { }
        public void PrintValue(int value, int mode) { }
        public void NewLine() { }
        public void Continue() { }
        public int YesNo() => 0;
        public void ShowPicture(int picture) { }
        public void ClearPicture() { }
        public void MenuLine(int line, ReadOnlySpan<byte> text) { }
        public int MenuChoice() => 1;
    }

    private sealed class Rig : IDisposable
    {
        public required string Folder;
        public required GameSession Game;
        public required GuiSession Session;
        public required GuiArt Art;
        public required CharacterScreensHost Host;

        public void Dispose()
        {
            Session.Dispose();
            SDL_Quit();
        }

        /// <summary>The screen as the world window composes it: the page cleared, the world's colour drawn, then the host's screen over it.</summary>
        public uint[] Compose()
        {
            var page = Session.Stack.Screen;
            Array.Clear(page.Pixels);
            Array.Clear(page.Covered);
            Host.Draw(page);
            Session.UsePalette(Game.View.Palette);
            Session.Present();
            return (uint[])Session.Capture().Clone();
        }
    }

    private static string? Find(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine([dir.FullName, .. parts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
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
        var game = GameSession.Open(folder, save, new NoText(), PlayCommand.MakeView, _ => { });
        var session = new GuiSession(folder, visible: false);
        return new Rig { Folder = folder, Game = game, Session = session, Art = art, Host = new CharacterScreensHost(game, art, session) };
    }

    private static int Differences(IReadOnlyList<uint> a, IReadOnlyList<uint> b) => Enumerable.Range(0, a.Count).Count(i => a[i] != b[i]);

    // The statistics pin moved when the experience line lost its label's last character (sub_6EC37's terminator one byte early: CreationSheet.Labelled, inventory-creation-v1-23)
    // Pins moved once after merging the framereplay part: GuiStack.OpenWindow now draws a button again when its state changes after the window shows (button_set_state sub_3A8EA), so the
    // dimmed buttons of the opener (the spell, psionic and effect buttons on the statistics screen, the DROP and money buttons) show their state
    // Pins moved by the cursor work: the page kept under the screen (Settled) held the arrow at the corner, the stale pixels of the nested cursor draws (the pointer was never moved, so the arrow
    // belonged there only as the page's own picture); the kept page is the picture alone now, the cursor drawn over it by the stack as it always was
    // Pins moved by the screen witness (the x4 recordings, 2026-11-25): the screens are drawn with the cursor off the page (GuiStack.WithoutCursor), the statistics opener ends with the arrow
    // (sub_6C103(0x11771)); the packets sweeps/screens/cr16-screen-*-x4 compare both screens with the original's displayed page
    // the pixel pins: the screens of SAVE01's party's first member as the host puts them on the world window's page (cleared, so nothing of a world shows), the ARGB words' hash
    // Moved by issue #13 (2026-12-17): the stack now starts with the captions' ink entry 0xFE that the start-up sub_6AA78 stores (DS:3C02), so the DROP and SPLIT labels are in their ink
    // (104 pixels, black before because this rig builds no text window, which set the entry in the game)
    private const string InventoryPin = "58FD52D7FC371B04652C0C5DD91405CBB8B19946FCC72932F88984431A73FC8B";
    private const string StatisticsPin = "78B3DD71C7A41AAF1ED92CDE4A05E25BC60C70FFD56B99EA055FEE1E28643523";

    private static string Hash(uint[] pixels) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes<uint>(pixels)));

    [Fact]
    public void TheScreensArePinnedPixelForPixel()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        // These pins replace the comparisons with the old CharacterScreenRenderer stand-in (inventory 35542 and statistics 56728 pixels of 64000 differed from it, in the 320 x 200
        // frame: the party strip, header, stats panel and texts are the original's own routines' where the stand-in had its own art and words; the statistics' left 47 columns are the
        // world's, which the stand-in painted over); the original has no capture of either window
        var found = new List<string>();
        foreach (var (key, name, pin) in new[] { ('i', "inventory", InventoryPin), ('v', "statistics", StatisticsPin) })
        {
            Assert.True(rig.Host.WorldKey(key));
            var shown = rig.Compose();
            Save(name, shown);
            found.Add($"{name}: {Hash(shown)}");
            output.WriteLine(found[^1]);
            Assert.Equal(pin, Hash(shown));
            rig.Host.Key(SdlKeyEscape);
            rig.Compose();
        }
    }

    [Fact]
    public void TheHotKeysOpenTheStacksWindowsAndEscapeLeavesThem()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var (host, world) = (rig.Host, rig.Game.World);
        Assert.False(host.Active);
        Assert.True(host.WorldKey('i'));
        Assert.True(host.Active);
        Assert.Equal(CharacterScreen.Inventory, host.Screens.Open);
        Assert.Equal(0x34BC, (int)host.Window!.Id);
        var inventory = rig.Compose();
        Assert.Contains(inventory, pixel => pixel != 0xFF000000u);

        // V switches to the statistics window through the window's own message path
        host.Key('v');
        Assert.Equal(CharacterScreen.Statistics, host.Screens.Open);
        Assert.Equal(0x2CEC, (int)host.Window!.Id);
        Assert.NotEqual(inventory, rig.Compose());

        // Escape closes the screen and the world resumes
        host.Key(SdlKeyEscape);
        Assert.False(host.Active);
        Assert.Null(host.Window);
        Assert.Equal(1, world.SceneMode);
    }

    private static void Save(string name, uint[] pixels)
    {
        if (Find("CONTRIBUTING.md") is { } root)
        {
            var runtime = Path.Combine(Path.GetDirectoryName(root)!, "build", "runtime", "2026-10-24-s5screens");
            Directory.CreateDirectory(runtime);
            PngWriter.WriteArgb(Path.Combine(runtime, $"{name}.png"), 320, 200, pixels);
        }
    }

    private static (int X, int Y) Centre(GuiOpenWindow window, int control)
    {
        var record = window.Controls.Find(GuiControlTag.Apfm, control) ?? window.Controls.Button(control) ?? throw new InvalidOperationException($"no control {control:X}");
        return (window.X + record.Left + record.Width / 2, window.Y + record.Top + record.Height / 2);
    }

    [Fact]
    public void ThePortraitsTheNavigationButtonsAndTheCellsWorkByTheMouse()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var (host, world) = (rig.Host, rig.Game.World);
        Assert.True(host.WorldKey('i'));
        Assert.Equal(0, host.Screens.Actor);

        // a portrait: the next member's inventory (the window is built again for him)
        var (x, y) = Centre(host.Window!, CharacterScreens.FirstPortrait + 1);
        host.Click(x, y, false);
        Assert.Equal(1, host.Screens.Actor);
        Assert.Equal(CharacterScreen.Inventory, host.Screens.Open);
        (x, y) = Centre(host.Window!, CharacterScreens.FirstPortrait);
        host.Click(x, y, false);
        Assert.Equal(0, host.Screens.Actor);

        // a cell with an item: a click picks it up, a second click on the same cell puts it back
        var cells = host.Screens.Cells;
        var control = Enumerable.Range(0x2BD0, 0x1A).First(c => cells.ItemAt(InventoryCells.CellOfControl(c)) >= 0);
        (x, y) = Centre(host.Window!, control);
        Assert.Equal(-1, world.Inventory.State.HeldNode);
        host.Click(x, y, false);
        Assert.NotEqual(-1, world.Inventory.State.HeldNode);
        host.Click(x, y, false);
        Assert.Equal(-1, world.Inventory.State.HeldNode);

        // a right click on the item: its details open as the window 0x3C8E on the stack, Escape closes them and leaves the inventory open
        var inventory = rig.Compose();
        host.Click(x, y, true);
        Assert.True(world.ItemUse.DetailsOpen);
        Assert.Equal(0x3C8E, (int)rig.Session.Stack.Windows.Active!.Id);
        var details = rig.Compose();
        Assert.NotEqual(inventory, details);
        Save("inventory-details", details);
        host.Key(SdlKeyEscape);
        Assert.False(world.ItemUse.DetailsOpen);
        Assert.Equal(0x34BC, (int)rig.Session.Stack.Windows.Active!.Id);
        Assert.NotEqual(details, rig.Compose());

        // the statistics button: the other screen, by the window's own callback
        (x, y) = Centre(host.Window!, CharacterScreens.StatisticsButton);
        host.Click(x, y, false);
        Assert.Equal(CharacterScreen.Statistics, host.Screens.Open);
        Assert.Equal(0x2CEC, (int)host.Window!.Id);
        (x, y) = Centre(host.Window!, CharacterScreens.InventoryButton);
        host.Click(x, y, false);
        Assert.Equal(CharacterScreen.Inventory, host.Screens.Open);
    }

    [Fact]
    public void TheSixCellContainerIsAWindowOverTheInventoryAndEscapeClosesIt()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var (host, world) = (rig.Host, rig.Game.World);
        Assert.True(host.WorldKey('i'));
        var inventory = rig.Compose();
        host.OpenContainer(0);
        Assert.True(world.Containers.IsOpen);
        Assert.Equal(0x34BD, (int)rig.Session.Stack.Windows.Active!.Id);
        var container = rig.Compose();
        Assert.NotEqual(inventory, container);
        Save("inventory-container", container);
        // a click on a cell goes to the container's cell handler (the window's controls hold its handle)
        var (x, y) = Centre(rig.Session.Stack.Windows.Active!, 0x2BCD);
        host.Click(x, y, false);
        host.Key(SdlKeyEscape);
        Assert.False(world.Containers.IsOpen);
        Assert.Equal(CharacterScreen.Inventory, host.Screens.Open);
        Assert.Equal(0x34BC, (int)rig.Session.Stack.Windows.Active!.Id);
    }

    // orig: sub_6529C places the window by the UI actor (DS:4979) when it is in the view, else at (0x59, 0x36); sub_659CC gives an item of icon word 0 its icon (sub_7B837)
    [Fact]
    public void TheContainerWindowStandsByTheUiActorAndItsItemsGetTheirIcons()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var (host, world) = (rig.Host, rig.Game.World);
        Assert.True(host.WorldKey('i'));
        rig.Compose();
        host.OpenContainer(0);
        var window = rig.Session.Stack.Windows.Active!;
        var actor = world.Engine.Input.CursorSource;
        var view = world.Engine.View;
        var (cx, cy) = world.Actors.CachedPosition(actor);
        var inside = cx > (ushort)view.X && (ushort)(view.X + 0x140) > cx && cy > (ushort)view.Y && (ushort)(view.Y + 0xC8) > cy;
        var (sx, sy) = world.Actors.SpriteOrigin(actor);
        var (hw, hh) = world.Actors.BitmapSize(actor);
        var expected = inside
            ? (DarkSun.Core.Frontend.PopupPlacement.Horizontal((short)(sx - view.X), hw, 0x8C), DarkSun.Core.Frontend.PopupPlacement.Vertical((short)(sy - view.Y), hh, 0x5A))
            : (0x59, 0x36);
        output.WriteLine($"actor {actor} {(inside ? "in view" : "out of view")}: window at ({window.X}, {window.Y})");
        Assert.Equal(expected, (window.X, window.Y));

        var state = world.Inventory.State;
        var contents = world.Contents.Gather(state.SixCellOwner, state.SixCellGraph);
        var items = state.SixCellNodes.Where(n => n >= 0 && n < contents.Count).Select(n => contents[n].Index).ToList();
        foreach (var item in items)
        {
            DarkSun.Core.World.Combat.CombatRecords.SetWord(world.CombatRecords.Item(item), DarkSun.Core.World.Combat.CombatRecords.ItemIcon, 0);
        }
        // the window's draw only reads the words: sub_659CC, which fills them, is called by the rebuild sub_65B79, not by the window's drawing
        rig.Session.Stack.Manager.ShowWindow(window);
        foreach (var item in items)
        {
            Assert.Equal(0, DarkSun.Core.World.Combat.CombatRecords.Word(world.CombatRecords.Item(item), DarkSun.Core.World.Combat.CombatRecords.ItemIcon));
        }
        world.Containers.Rebuild();
        foreach (var item in items)
        {
            Assert.Equal(world.Containers.ItemIcon(item), DarkSun.Core.World.Combat.CombatRecords.Word(world.CombatRecords.Item(item), DarkSun.Core.World.Combat.CombatRecords.ItemIcon));
        }
        output.WriteLine($"{items.Count} items in the six cells");
    }

    /// <summary>A developer's look (DSUN_SHOW=1): the world window in a visible SDL window, the inventory and the statistics screen opened by the hot keys and shown through the real loop's Present.</summary>
    [Fact]
    public void TheScreensInAVisibleWorldWindowForADeveloper()
    {
        var folder = GameDirectory.Locate();
        var save = TestInputs.Save("SAVE01.SAV");
        if (Environment.GetEnvironmentVariable("DSUN_SHOW") != "1" || folder is null || save is null || !SDL_Init(InitVideo))
        {
            return;
        }
        try
        {
            PlayCommand.SetFolder(folder);
            var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
            var shared = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
            var textArt = TextWindowArt.Load(resource, shared);
            var art = GuiArt.Load(resource, shared, GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "SEGOBJEX.GFF"))), resource);
            using var window = new WorldWindow(textArt, visible: true);
            var game = GameSession.Open(folder, save, window.Text, PlayCommand.MakeView, _ => { });
            window.Attach(game, art);
            foreach (var key in new[] { 'i', 'v' })
            {
                Assert.True(window.Key(key));
                for (var frame = 0; frame < 60; frame++)
                {
                    window.Screens!.Tick();
                    window.Present();
                    SDL_Delay(16);
                }
                var shown = window.Capture();
                Assert.Contains(shown, pixel => pixel != 0xFF000000u);
                Save("visible-" + key, shown);
                window.Screens!.Key(SdlKeyEscape);
                // the loop's next frames draw the world again before another screen opens
                for (var frame = 0; frame < 3; frame++)
                {
                    window.Present();
                    SDL_Delay(16);
                }
            }
        }
        finally
        {
            SDL_Quit();
        }
    }

    [Fact]
    public void AClickOnTheExitButtonIsADriverRecordPairThatLeavesTheScreen()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var host = rig.Host;
        foreach (var key in new[] { 'i', 'v' })
        {
            Assert.True(host.WorldKey(key));
            var window = host.Window!;
            var exit = window.Controls.Button(CharacterScreens.ExitButton);
            Assert.NotNull(exit);
            var (x, y) = (window.X + exit!.Left + exit.Width / 2, window.Y + exit.Top + exit.Height / 2);
            output.WriteLine($"window ({window.X}, {window.Y}) exit rect {exit.Left},{exit.Top},{exit.Width},{exit.Height} flags {exit.Flags:X} status {exit.Status:X}");
            host.Click(x, y, false);
            output.WriteLine($"pointer {rig.Session.Input.Pointer} queue empty {rig.Session.Stack.Input.IsEmpty} dropped {rig.Session.Input.Dropped}");
            output.WriteLine($"{key}: exit at ({x}, {y}): {host.Status}; open {host.Screens.Open}");
            Assert.False(host.Active);
            Assert.Equal(1, rig.Game.World.SceneMode);
        }
    }
}
