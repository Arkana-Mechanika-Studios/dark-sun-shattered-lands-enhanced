using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The world window's input through the session's input queue and the stack's poll (wave E, worldinput): a click over an open GUI window or the text window no longer walks the party,
/// the scene takes the mouse only where no window does, the keys no window claimed are the world's hot keys, the pointer shows the cursor of the input mode, and the interface hooks
/// (<see cref="IWorldInterface"/>) see the frame's draw, the polled messages and the points they cover. Without the game and a saved game they report nothing to check.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class WorldWindowInputTests(ITestOutputHelper output)
{
    private sealed class FakeInterface : IWorldInterface
    {
        public int Draws;
        public int Ticks;
        public List<int> Seen { get; } = [];
        public bool TakeKeys;
        public (int Left, int Top, int Right, int Bottom)? Cover;

        public void Draw(GuiStack stack) => Draws++;

        public bool Handle(GuiMessage message)
        {
            Seen.Add(message.Event);
            return TakeKeys && message.Event == 6;
        }

        public bool Covers(int x, int y) => Cover is { } c && x >= c.Left && x < c.Right && y >= c.Top && y < c.Bottom;

        public void Tick() => Ticks++;
    }

    private sealed class Rig : IDisposable
    {
        public required WorldWindow Window;
        public required GameSession Game;
        public required GuiSession Gui;

        public void Dispose()
        {
            Window.Dispose();
            Gui.Dispose();
            SDL_Quit();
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
        if (folder is null || save is null || !SDL_Init(InitVideo))
        {
            return null;
        }
        PlayCommand.SetFolder(folder);
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
        var shared = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
        var textArt = TextWindowArt.Load(resource, shared);
        var art = GuiArt.Load(resource, shared, GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "SEGOBJEX.GFF"))), resource);
        var gui = new GuiSession(folder, visible: false);
        var window = new WorldWindow(textArt, visible: false, gui);
        var game = GameSession.Open(folder, save, window.Text, PlayCommand.MakeView, _ => { });
        window.Attach(game, art);
        game.RunFrame();
        return new Rig { Window = window, Game = game, Gui = gui };
    }

    [Theory]
    [InlineData(0x011B, SdlKeyEscape)]
    [InlineData(0x1C0D, SdlKeyReturn)]
    [InlineData(0x2E63, 'c')]
    [InlineData(0x2E43, 'c')]
    [InlineData(0x0231, '1')]
    [InlineData(0x4800, SdlKeyUp)]
    [InlineData(0x5000, SdlKeyDown)]
    [InlineData(0x4B00, SdlKeyLeft)]
    [InlineData(0x4D00, SdlKeyRight)]
    [InlineData(0x3F00, 0)]
    [InlineData(0x4300, 0)]
    [InlineData(0x5200, 0)]
    public void ABiosKeyWordIsReadBackAsTheKeyItCameFrom(int word, int symbol) => Assert.Equal(symbol, WorldWindow.KeySymbol((ushort)word));

    [Fact]
    public void AClickOverAnOpenWindowDoesNotWalkAndAClickElsewhereDoes()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var (window, session) = (rig.Window, rig.Game);
        Assert.NotNull(window.SaveMenu);
        Assert.True(window.SaveMenu!.Open(session, load: true));
        var open = window.SaveMenu.Window!;
        var inside = (X: open.X + 4, Y: open.Y + 4);
        Assert.False(window.SceneOwns(inside.X, inside.Y));
        window.PointerClick(inside.X, inside.Y, right: false);
        Assert.Equal("", window.Status);
        window.SaveMenu.Key(SdlKeyEscape);
        Assert.False(window.SaveMenu.Active);

        // with the window gone the same point is the scene's: the left button is the walk command, the right the next input mode
        Assert.True(window.SceneOwns(inside.X, inside.Y));
        window.PointerClick(inside.X, inside.Y, right: false);
        Assert.NotEqual("", window.Status);
        output.WriteLine($"left click on the scene: {window.Status}");
        var mode = session.World.Engine.Input.UpdateMode;
        window.PointerClick(inside.X, inside.Y, right: true);
        output.WriteLine($"right click on the scene: {window.Status} (was mode {mode})");
        Assert.NotEqual(mode, session.World.Engine.Input.UpdateMode);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheObjectAndAttackModesActOnThePressNotTheRelease(int mode)
    {
        // orig: the view control's handler exe 0x1BCC3 answers the press (notification 0x40); the release (0x20) only clears DS:0BBF
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var (window, session) = (rig.Window, rig.Game);
        session.World.Engine.Input.UpdateMode = (short)mode;
        window.PointerPress(100, 100, right: false);
        Assert.NotEqual("", window.Status);
        var afterPress = window.Status;
        window.PointerRelease(100, 100, right: false);
        Assert.Equal(afterPress, window.Status);
    }

    [Fact]
    public void TheSceneTakesNeitherTheMouseUnderTheInterfaceNorOverAnOverlay()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var window = rig.Window;
        var hooks = new FakeInterface { Cover = (0, 150, 320, 200) };
        window.Interface = hooks;
        Assert.False(window.SceneOwns(100, 170));
        window.PointerClick(100, 170, right: false);
        Assert.Equal("", window.Status);
        Assert.True(window.SceneOwns(100, 100));

        // the automap has the screen: a click is the map's, not a walk
        Assert.True(window.Key('m'));
        Assert.False(window.Automap!.Active);
        Assert.True(window.Key('o'));                                // the original's map key (sub_79E43); 'm' is nothing
        Assert.True(window.Automap!.Active);
        Assert.False(window.SceneOwns(100, 100));
        window.PointerClick(120, 80, right: false);
        Assert.False(window.Automap.Active);
        Assert.Equal("", window.Status);
    }

    [Fact]
    public void TheKeysNoWindowClaimedAreTheWorldsAndTheInterfaceSeesEveryMessageFirst()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var window = rig.Window;
        var view = rig.Game.World.Engine.View;
        var hooks = new FakeInterface();
        window.Interface = hooks;
        var before = view.X;
        Assert.True(window.KeyWordPressed(0x4D00));
        Assert.Contains(6, hooks.Seen);
        Assert.Equal(before + 16, view.X);

        // a message the interface takes is not routed to the world
        hooks.TakeKeys = true;
        window.KeyWordPressed(0x4D00);
        Assert.Equal(before + 16, view.X);

        // Escape quits when nothing took it
        hooks.TakeKeys = false;
        Assert.False(window.KeyWordPressed(0x011B));
    }

    [Fact]
    public void ThePointerShowsTheCursorOfTheInputModeOverTheWorld()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var (window, session) = (rig.Window, rig.Game);
        var selector = rig.Gui.Stack.CursorImages;
        session.World.Engine.Input.UpdateMode = 2;
        window.PointerMove(150, 90);
        Assert.Contains(selector.Resource, new short[] { HoverCursor.LookAt, HoverCursor.LookNothing });
        session.World.Engine.Input.UpdateMode = 1;
        window.PointerMove(152, 92);
        Assert.Contains(selector.Resource, new short[] { HoverCursor.Default, HoverCursor.Blocked });
        session.World.Engine.Input.UpdateMode = 4;
        window.PointerMove(154, 94);
        Assert.Contains((int)selector.Resource, new[] { HoverCursor.InReach, HoverCursor.Self, HoverCursor.InRange, HoverCursor.OutOfReach });
        var (x, y) = rig.Gui.Input.Pointer;
        Assert.Equal((154, 94), (x, y));
        Assert.Equal((short)x, rig.Gui.Stack.Cursor.X);
    }

    [Fact]
    public void TheInterfaceDrawsAfterTheWorldAndIsTickedEachFrame()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var hooks = new FakeInterface();
        rig.Window.Interface = hooks;
        rig.Window.Present();
        rig.Window.Capture();
        Assert.True(hooks.Draws >= 1);
        // the interface's pass (the hover highlight sub_28D26(0x270F)) is the idle pump's, before the active-actor update (WorldUpdate.HoverPump): the step after the frame leaves it alone
        // in the modes other than 5, and the frame's pump reaches it (in combat only in mode 1: the world here is not in combat, so the pump is called as the frame calls it)
        rig.Window.IdleStep();
        Assert.Equal(0, hooks.Ticks);
        Assert.NotNull(rig.Window.Session.Update.HoverPump);
        rig.Window.Session.Update.HoverPump!();
        Assert.Equal(1, hooks.Ticks);
    }

    // GitHub issue #12: the PARTY button of the statistics screen and of the inventory brings up the command bar alone. The statistics screen's strip closer took its window down
    // but left the rules' screen open, so the host built the statistics window again and drew it over the command bar, which took the clicks unseen; the inventory's lower row
    // did nothing. orig: sub_91A24 and sub_758B1 give the strip sub_7929B the whole closer (sub_9199B, sub_75780)
    [Theory]
    [InlineData(0x2F76)]
    [InlineData(0x1769)]
    public void TheCharacterScreensPartyButtonLeavesTheCommandBarAloneOnTheStack(int key)
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var (window, world, stack) = (rig.Window, rig.Game.World, rig.Gui.Stack);
        Assert.True(window.KeyWordPressed((ushort)key));
        var screen = window.Screens!.Window;
        Assert.NotNull(screen);
        var party = screen!.Controls.Button(0x2C2C)!;

        window.PointerClick(screen.X + party.Left + party.Width / 2, screen.Y + party.Top + party.Height / 2, right: false);

        Assert.False(window.Screens.Active);
        Assert.True(world.CommandBar.IsOpen);
        Assert.Equal([world.CommandBar.GuiWindow!], stack.Windows.Windows);
    }

    // GitHub issue #12: on the inventory only 1 to 4, V and Escape did anything. orig: sub_758B1's key case gives the other keys (but I) to the HUD's main callback with the
    // inventory's closer: Tab closes the screen and brings up the command bar, as on the statistics screen
    [Fact]
    public void TheInventoryGivesTabToTheMainCallbackAndIgnoresI()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var (window, world, stack) = (rig.Window, rig.Game.World, rig.Gui.Stack);
        Assert.True(window.KeyWordPressed(0x1769));
        Assert.Equal(CharacterScreen.Inventory, world.Screens.Open);
        var inventory = window.Screens!.Window;

        Assert.True(window.KeyWordPressed(0x1769));
        Assert.Equal(CharacterScreen.Inventory, world.Screens.Open);
        Assert.Same(inventory, window.Screens.Window);

        Assert.True(window.KeyWordPressed(0x0F09));
        Assert.False(window.Screens.Active);
        Assert.True(world.CommandBar.IsOpen);
        Assert.Equal([world.CommandBar.GuiWindow!], stack.Windows.Windows);
    }
}
