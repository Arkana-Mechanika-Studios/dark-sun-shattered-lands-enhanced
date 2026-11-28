using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Inventory;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Interface;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The look click of the world (input mode 2, the cursor "Look") on a creature, through the hidden SDL path from the arena save: the left click opens the object action window of the creature
/// (overlay 162: the template 0xBCC, 0x5C by 0x4D, its hit point bar, name, class line and attack lines drawn into it, its three buttons), the window keeps that content when the interface redraws
/// the open windows over the scene (every pass of the host loop does), and a press on its body takes it away and resumes the scene, without the release of that press acting on the scene again.
/// Reported by the play-test of 2026-11-04: the window came up empty and could not be closed. The pictures go under build/runtime/2026-11-04-look (private, never committed). Without the game and
/// the save they report nothing to check.
/// </summary>
// orig: sub_25F48 exe 0x1B407 mode 2 -> sub_69971 -> sub_68C10 exe 0x5ECD0 (ActionMenu.Open: the window 0xBCC, sub_69B2C the look), sub_691F7 exe 0x5F2B7 (ActionMenu.Message: the actions 0x40 / 0x100 arm and
// 0x20 / 0x80 close on the body control 0x3B60), sub_691A0 / sub_691AF (ActionWindow.Close: sub_6BC8F closes the window, sub_27CC9 resumes the scene)
[Collection(SdlCollection.Name)]
public sealed class LookClickTests(ITestOutputHelper output)
{
    private const int Creature = 42;

    // a corpse of the arena's scenery (template 0x4AF, the menu flags 0xC0: a container to open)
    private const int ArenaCorpse = 313;
    private const int WindowWidth = 0x5C;
    private const int WindowHeight = 0x4D;
    private const int NameForeground = 0x1F;

    // the rows of the name, the class line and the attack lines (the bar above them is a gradient that uses the same colour)
    private const int TextTop = 0x10;
    private const int TextBottom = 0x30;

    private sealed class Rig : IDisposable
    {
        public required WorldWindow Window;
        public required GameSession Game;
        public required GuiSession Gui;

        public GuiInterface Ui => ((GuiWorldInterface)Window.Interface!).Interface;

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
        for (var i = 0; i < 4; i++)
        {
            game.RunFrame();
        }
        return new Rig { Window = window, Game = game, Gui = gui };
    }

    // The arena save is in combat, but the hidden rig turn machine stays on a creature AI turn: party member 0 is given the open turn (the state of the play-test: a party
    // member turn, the look cursor), and the sight and reach rules are forgiven (the creature is across the arena from the party in this save)
    private static void LookState(Rig rig, bool combat)
    {
        var world = rig.Game.World;
        world.CombatInput.ShiftState = () => 3;
        world.CombatInput.Lenient = true;
        world.Registers.SelectedActor = 0;
        world.Registers.Mode = (short)(combat ? 2 : 0);
        world.CombatState.TurnActor = combat ? 0 : 9999;
        world.Engine.Input.CursorSource = 0;
        world.Engine.Input.UpdateMode = 2;
    }

    private (int X, int Y) ScreenPointOf(Rig rig, int handle)
    {
        var world = rig.Game.World;
        world.Engine.View.CenterOn(handle, 0);
        for (var i = 0; i < 4; i++)
        {
            rig.Game.RunFrame();
        }
        var view = world.Engine.View;
        var sprite = world.Actors.SpriteOrigin(handle);
        var (width, height) = world.Actors.BitmapSize(handle);
        var point = (X: sprite.X - view.X + width / 2, Y: sprite.Y - view.Y + height / 2);
        Assert.Equal(handle, rig.Game.View.ObjectAt(world, view.X, view.Y, point.X, point.Y));
        return point;
    }

    // the scene as the host loop shows it: the world drawn, then the interface (which shows the open windows again)
    private static void Pass(Rig rig) => OriginalFrameReplayTests.DrawWorldPage(rig.Game, rig.Gui, rig.Ui);

    // the places of the text ink (the foreground colour of the window lines) inside the window; the window picture itself is dithered anew by each draw, so the content is compared by its ink
    private static List<int> Ink(Rig rig, GuiOpenWindow window)
    {
        var pixels = rig.Gui.Stack.Screen.Pixels;
        var ink = new List<int>();
        for (var y = TextTop; y < TextBottom; y++)
        {
            for (var x = 0; x < WindowWidth; x++)
            {
                if (pixels[(window.Y + y) * GuiStack.ScreenWidth + window.X + x] == NameForeground)
                {
                    ink.Add(y * WindowWidth + x);
                }
            }
        }
        return ink;
    }

    private void Write(Rig rig, string name)
    {
        rig.Gui.Present();
        if (OriginalFrame.RuntimeFolder() is { } runtime)
        {
            var folder = Path.Combine(runtime, "2026-11-04-look");
            Directory.CreateDirectory(folder);
            PngWriter.WriteArgb(Path.Combine(folder, name), 320, 200, rig.Gui.Capture());
            output.WriteLine("wrote " + Path.Combine(folder, name));
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ALookClickOnACreatureOpensItsWindowWithItsContentAndAPressOnItClosesIt(bool combat, bool rightPress)
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var world = rig.Game.World;
        var tag = (combat ? "combat" : "exploration") + (rightPress ? "-right" : "");
        var at = ScreenPointOf(rig, Creature);
        LookState(rig, combat);
        var stack = rig.Gui.Stack;

        // the look click, as the SDL loop delivers it
        rig.Window.PointerClick(at.X, at.Y, right: false);
        var gui = rig.Ui.ActionWindow;
        output.WriteLine($"{tag}: window {(gui is null ? "none" : $"{gui.X},{gui.Y}")}, scene mode {world.SceneMode}, input mode {world.Engine.Input.UpdateMode}");
        Assert.NotNull(gui);
        Assert.Contains(gui, stack.Windows.Windows);
        Assert.NotNull(world.ActionWindow.Window);
        Assert.Equal(Creature, world.ActionWindow.Target);
        Assert.Equal(2, world.SceneMode);
        var opened = Ink(rig, gui);
        Assert.True(opened.Count > 0, "the text of the creature is drawn into the window");

        // every pass of the host loop redraws the scene and shows the open windows again: the content stays
        Pass(rig);
        Write(rig, $"look-{tag}.png");
        Assert.Equal(opened, Ink(rig, gui));

        // the pointer over the window and a press on its body; the creature under the pointer would be looked at again by a release that reached the scene
        world.CombatInput.HitTest = (_, _) => Creature;
        var (x, y) = (gui.X + 40, gui.Y + 30);
        rig.Window.PointerMove(x, y);
        Pass(rig);
        Assert.NotNull(world.ActionWindow.Window);
        rig.Window.PointerPress(x, y, rightPress);
        Assert.Null(world.ActionWindow.Window);
        Assert.DoesNotContain(gui, stack.Windows.Windows);
        Assert.Equal(1, world.SceneMode);
        rig.Window.PointerRelease(x, y, rightPress);
        Assert.Null(world.ActionWindow.Window);
        Assert.Equal(1, world.SceneMode);
        Pass(rig);
        Write(rig, $"look-{tag}-closed.png");
    }

    [Fact]
    public void ALookClickOnAPartyMemberBringsUpItsRememberedScreenNotTheActionWindow()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var world = rig.Game.World;
        LookState(rig, combat: false);
        world.Screens.RememberedScreen[2] = RememberedScreenKind.Effects;

        Assert.True(rig.Ui.OpenObject(2));

        Assert.Null(rig.Ui.ActionWindow);
        Assert.NotNull(rig.Ui.EffectWindow);
        Assert.Contains(rig.Ui.EffectWindow!, rig.Gui.Stack.Windows.Windows);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheCreatureWindowEnablesOnlyTheButtonsItsMenuFlagsOfferAndNeverTheCaption(bool combat)
    {
        // orig: sub_68C10 sets the states of 0x3BCC / 0x3BCA / 0x3BCB to 0 when the menu flag 1 / 4 / 0x10 is set, else 1 (a look-only creature has every button inert), and the state 1 of 0x3BC8
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var world = rig.Game.World;
        var at = ScreenPointOf(rig, Creature);
        LookState(rig, combat);
        var menu = (int)world.ObjectMenu.For(Creature);
        rig.Window.PointerClick(at.X, at.Y, right: false);
        var gui = rig.Ui.ActionWindow;
        Assert.NotNull(gui);
        output.WriteLine($"menu flags {menu:X}");
        bool Inert(int id) => (gui.Controls.Button(id) ?? throw new InvalidOperationException($"no button {id:X}")).Status is var status && (status & 2) != 0;
        Assert.Equal((menu & 1) == 0, Inert(DarkSun.Core.World.Inventory.ActionMenu.CreatureTake));
        Assert.Equal((menu & 4) == 0, Inert(DarkSun.Core.World.Inventory.ActionMenu.CreatureTalk));
        Assert.Equal((menu & 0x10) == 0, Inert(DarkSun.Core.World.Inventory.ActionMenu.CreatureUse));
        // the creature window has no description button: the original's state call on 0x3BC8 finds no control and changes nothing
        Assert.Null(gui.Controls.Button(DarkSun.Core.World.Inventory.ActionMenu.ItemCaption));
    }

    [Fact]
    public void ALookClickOnACorpseOfTheSceneryOpensItsContainerWhichIsDrawnAndAClickOnItCloses()
    {
        // orig: sub_68C10 with the menu flag 0x40 alone opens the container (41D5:0057, sub_6529C exe 0x5AFDC), which gives its exit area 0x3391 the window's callback
        // sub_65DD8 (sub_3B1F6(window, 0x3391, 41D5:0052)): a press on the window arms the close and the release closes it, and the scene resumes (sub_65E7D).
        // Reported by the play-test of 2026-11-20: the arena's corpse opened an unseen window that took every click, and the party could not move again
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var world = rig.Game.World;
        var at = ScreenPointOf(rig, ArenaCorpse);
        LookState(rig, combat: false);
        var stack = rig.Gui.Stack;

        rig.Window.PointerClick(at.X, at.Y, right: false);
        Assert.True(world.Containers.IsOpen);
        Assert.Equal(2, world.SceneMode);
        var gui = Assert.Single(stack.Windows.Windows);

        // every pass of the host loop draws the world, then the interface shows the container again
        Pass(rig);
        var shown = Area(rig, gui);
        rig.Window.PointerMove(gui.X + 8, gui.Y + 8);
        rig.Window.PointerPress(gui.X + 8, gui.Y + 8, right: false);
        rig.Window.PointerRelease(gui.X + 8, gui.Y + 8, right: false);
        Assert.False(world.Containers.IsOpen);
        Assert.Empty(stack.Windows.Windows);
        Assert.Equal(1, world.SceneMode);
        Pass(rig);
        Assert.NotEqual(shown, Area(rig, gui));
    }

    // the pixels of the screen under a window
    private static byte[] Area(Rig rig, GuiOpenWindow window)
    {
        var pixels = rig.Gui.Stack.Screen.Pixels;
        var area = new List<byte>();
        for (var y = window.Y; y < window.Y + 40; y++)
        {
            for (var x = window.X; x < window.X + 40; x++)
            {
                area.Add(pixels[y * GuiStack.ScreenWidth + x]);
            }
        }
        return [.. area];
    }

    [Fact]
    public void ThePointerPassingOverTheLookWindowLeavesNoTraceOnTheScreen()
    {
        // every frame the host takes the pointer off, draws the world and the interface (which shows the look window again and draws the creature into it) and puts the pointer back. The
        // window's show used to draw the pointer in the middle, saving the bare window under it, and the pointer's last draw brought those stale pixels back over the creature's text.
        // Reported by the play-test of 2026-11-20 (pointer artifacts over the look window)
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var at = ScreenPointOf(rig, Creature);
        LookState(rig, combat: false);
        rig.Window.PointerClick(at.X, at.Y, right: false);
        var gui = rig.Ui.ActionWindow;
        Assert.NotNull(gui);
        var away = (X: 5, Y: 150);
        rig.Window.PointerMove(away.X, away.Y);
        var before = rig.Window.Capture();
        for (var y = gui.Y - 8; y < gui.Y + WindowHeight + 8; y += 7)
        {
            for (var x = gui.X - 8; x < gui.X + WindowWidth + 8; x += 9)
            {
                rig.Window.PointerMove(x, y);
                rig.Window.Capture();
            }
        }
        rig.Window.PointerMove(away.X, away.Y);
        var after = rig.Window.Capture();
        var differing = before.Where((pixel, i) => pixel != after[i]).Count();
        Assert.Equal(0, differing);
    }
}
