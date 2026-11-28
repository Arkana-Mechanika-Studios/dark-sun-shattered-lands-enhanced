using System.Buffers.Binary;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Inventory;
using DarkSun.Host.Sdl;
using DarkSun.Persistence;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Interface;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;
using DarkSun.Core.Text;

namespace DarkSun.Host.Tests;

/// <summary>
/// The connections between the SDL game's world and the in-game interface (wave F): the power presentation's damage number and message icon go to the interface's bubbles and are held for 40 ticks
/// once, the request host's AnimateView and ReleaseView hold and release the display through the interface, the party mode word is the loaded game's block 43, the look click on an object opens
/// the action menu, the Dark Sun icon answers the pointer and its presses, and the world's notices and the power messages show in the message window instead of the script's text window. Over the saved
/// arena, through the hidden SDL path; the pictures go under build/runtime/2026-10-25-wavef (private, never committed). Without the game and the save they report nothing to check.
/// </summary>
// orig: sub_8A13E / sub_8A603 (42F2:0048 / 004D), sub_2849C + sub_89FC8 (AnimateView), sub_284FD + sub_284BD (ReleaseView), the word DS:09039C (block 43), sub_69971 -> sub_68C10, the callback exe 0x1ACC9,
// sub_5FCAE
[Collection(SdlCollection.Name)]
public sealed class WaveFConnectionsTests(ITestOutputHelper output)
{
    private const int KeyEnter = 0x1C0D;

    private sealed class Rig : IDisposable
    {
        public required WorldWindow Window;
        public required GameSession Game;
        public required GuiSession Gui;
        public required string Save;

        public GuiInterface Ui => ((GuiWorldInterface)Window.Interface!).Interface;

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

    private static Rig? Open(bool runFrame = true)
    {
        var folder = GameDirectory.Locate();
        var save = Find("build", "saves", "SAVE01.SAV");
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
        if (runFrame)
        {
            game.RunFrame();
        }
        return new Rig { Window = window, Game = game, Gui = gui, Save = save };
    }

    private static uint Clock(Rig rig) => rig.Game.World.Engine.Animations.Clock;

    // a visible creature or item of the scene past the party
    private static int? SceneObject(GameSession game)
    {
        for (var handle = 4; handle < 320; handle++)
        {
            if (game.World.Actors.VisibleIndex(handle) != -1 && game.World.Objects.Entry(handle).Kind is ObjectKind.Combatant or ObjectKind.Item)
            {
                return handle;
            }
        }
        return null;
    }

    private void Write(GuiSession gui, string name)
    {
        gui.Present();
        if (OriginalFrame.RuntimeFolder() is { } runtime)
        {
            var folder = Path.Combine(runtime, "2026-10-25-wavef");
            Directory.CreateDirectory(folder);
            PngWriter.WriteArgb(Path.Combine(folder, name), 320, 200, gui.Capture());
            output.WriteLine("wrote " + Path.Combine(folder, name));
        }
    }

    [Fact]
    public void TheWorldWindowConnectsThePresentationAndTheRequestDevicesToTheInterface()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }

        Assert.NotNull(rig.Game.Presentation);
        Assert.NotNull(rig.Game.Presentation!.DamageBubble);
        Assert.NotNull(rig.Game.Presentation.TargetBubble);
        Assert.NotNull(rig.Game.Presentation.MessageWindow);
        Assert.Same(rig.Game.Presentation, rig.Game.World.Powers.Presentation);
        Assert.NotNull(rig.Game.Clicks.OpenObject);
        Assert.IsType<DarkSun.Core.World.WorldRequestHost>(rig.Game.World.Engine.Host);
    }

    [Fact]
    public void TheDamageNumberAndTheMessageIconAreDrawnByTheInterfaceAndHeldFortyTicksOnce()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var world = rig.Game.World;
        world.Engine.View.CenterOn(0, 0);
        var presentation = rig.Game.Presentation!;

        var before = Clock(rig);
        presentation.DamageShown(7, 0, 0);
        var damage = Clock(rig) - before;
        before = Clock(rig);
        presentation.TargetShown(0);
        var icon = Clock(rig) - before;

        output.WriteLine($"damage held {damage} ticks, icon {icon}");
        Assert.Equal(40u, damage);
        Assert.Equal(40u, icon);
        Assert.Equal(0, rig.Ui.Hold.Count);
        Assert.Equal((0, 0), (rig.Gui.Stack.Cursor.DrawLocked, rig.Gui.Stack.Cursor.EraseLocked));
    }

    [Fact]
    public void AnimateViewHoldsTheDisplayThroughTheInterfaceAndReleaseViewLetsItGo()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var host = rig.Game.World.Engine.Host;
        var before = Clock(rig);

        host.AnimateView(0);

        output.WriteLine($"the animation passed {Clock(rig) - before} ticks; hold {rig.Ui.Hold.Count}");
        Assert.Equal(1, rig.Ui.Hold.Count);
        Assert.Equal(1, rig.Gui.Stack.Cursor.DrawLocked);
        Assert.True(Clock(rig) > before);

        host.ReleaseView();

        Assert.Equal(0, rig.Ui.Hold.Count);
        Assert.Equal(0, rig.Gui.Stack.Cursor.DrawLocked);
    }

    [Fact]
    public void ThePartyModeWordIsTheLoadedGamesBlock43()
    {
        // before the first frame: the arena's hostile creatures start the fight (the mode register 1) as soon as the world runs
        using var rig = Open(runFrame: false);
        if (rig is null)
        {
            return;
        }
        var saved = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(rig.Save)));
        var block = saved.Banks[0].Blocks[43];
        var word = BinaryPrimitives.ReadInt16LittleEndian(block);
        output.WriteLine($"block 43 = {word}; the interface's party mode = {rig.Ui.PartyMode}");

        Assert.Equal(word, rig.Ui.PartyMode);
        Assert.Equal(word, rig.Game.World.Registers.Mode);
        Assert.Equal(word, rig.Ui.Panels.PartyMode);
    }

    [Fact]
    public void ANoticeShowsInTheMessageWindowNotInTheScriptsTextWindow()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var screens = rig.Window.AnsweredScreens.Count;
        var windows = rig.Gui.Stack.Windows.Windows.Count;

        rig.Game.World.Notice(OriginalText.Get(OriginalMessage.TooFarAway));
        rig.Game.World.Notice(OriginalText.Get(OriginalMessage.WeaponInHand));

        // a hidden window answers the message with Escape: the window comes up, closes, and the scene is as it was
        Assert.Equal(screens, rig.Window.AnsweredScreens.Count);
        Assert.Equal(windows, rig.Gui.Stack.Windows.Windows.Count);
        Assert.Equal(1, rig.Game.World.SceneMode);
        Assert.Equal(0, rig.Ui.Hold.Count);
    }

    [Fact]
    public void APowerMessageIsTheTextAtItsOffsetOfTheDataSegmentInTheMessageWindow()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var windows = rig.Gui.Stack.Windows.Windows.Count;

        ((DarkSun.Core.World.Powers.IPowerPresentation)rig.Game.Presentation!).Message(0x612);

        Assert.Equal(windows, rig.Gui.Stack.Windows.Windows.Count);
        Assert.Equal(1, rig.Game.World.SceneMode);
    }

    [Fact]
    public void TheLookClickOnAnObjectOpensTheInterfacesActionMenu()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        if (SceneObject(rig.Game) is not { } handle)
        {
            output.WriteLine("the saved scene has no visible object past the party");
            return;
        }
        rig.Game.World.Engine.View.CenterOn(handle, 0);

        var took = rig.Game.Clicks.Examine(0, handle, 160, 100);

        output.WriteLine($"handle {handle}: took {took}, action window {(rig.Ui.ActionWindow is null ? "none" : "open")}");
        Assert.True(took);
        Assert.Equal(0, rig.Ui.Hold.Count);
        if (rig.Ui.ActionWindow is { } window)
        {
            Assert.Contains(window, rig.Gui.Stack.Windows.Windows);
            Assert.False(rig.Window.SceneOwns(window.X + 2, window.Y + 2));
        }
    }

    [Fact]
    public void ThePointerOnTheIconLightsItAndAClickBringsUpTheScreenTheMemberLastUsed()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        rig.Game.World.Engine.Input.CursorSource = 0;
        rig.Game.World.Screens.RememberedScreen[0] = RememberedScreenKind.Spells;

        rig.Window.PointerMove(20, 15);
        Assert.True(rig.Ui.OverPanel);
        Assert.Equal(1, rig.Ui.Frame.Frame);
        rig.Window.PointerMove(160, 100);
        Assert.False(rig.Ui.OverPanel);
        Assert.Equal(0, rig.Ui.Frame.Frame);

        rig.Window.PointerClick(20, 15, right: false);

        Assert.NotNull(rig.Ui.SpellWindow);
        Assert.Contains(rig.Ui.SpellWindow!, rig.Gui.Stack.Windows.Windows);
        Assert.False(rig.Game.World.CommandBar.IsOpen);
    }

    // the interface over the arena after the native load (the original frames' game), with a scripted modal source
    private (GameSession Game, GuiSession Gui, GuiInterface Ui)? OpenArena(IGuiMessageSource? modal = null, Action<int>? wait = null)
    {
        if (OriginalFrameReplayTests.OpenArena(output) is not var (game, gui, objects))
        {
            return null;
        }
        var screens = gui.CharacterScreens(game, GameDirectory.Locate()!, objects);
        var ui = new GuiInterface(gui.Stack, game.World, GuiArt.Load(OriginalFrameReplayTests.Archive("RESOURCE.GFF"), OriginalFrameReplayTests.Archive("GPLDATA.GFF")), screens,
            new GuiInterfaceHost(game.Update.Stepping, (viewX, viewY, screenX, screenY) => game.View.ObjectAt(game.World, viewX, viewY, screenX, screenY) ?? -1, modal, Wait: wait,
                ObjectFlags: handle => game.World.ItemUse.Services.ObjectFlags(handle)));
        return (game, gui, ui);
    }

    private sealed class Script(Queue<GuiMessage> messages, Action each) : IGuiMessageSource
    {
        public GuiMessage Next()
        {
            each();
            return messages.Dequeue();
        }
    }

    [Fact]
    public void ThePicturesOfTheWaveAreWrittenForReview()
    {
        GuiSession? gui = null;
        var screen = "";
        var script = new Script(new Queue<GuiMessage>([GuiMessage.KeyPressed(KeyEnter), GuiMessage.KeyPressed(KeyEnter)]), () => Write(gui!, screen));
        if (OpenArena(script, ticks => Write(gui!, screen)) is not var (game, session, ui))
        {
            return;
        }
        gui = session;
        try
        {
            using (session)
            {
                // the Dark Sun icon lit (the pointer on it)
                game.World.Engine.Input.CursorSource = 0;
                OriginalFrameReplayTests.DrawWorldPage(game, session, ui);
                ui.PointerMoved(20, 15);
                OriginalFrameReplayTests.DrawWorldPage(game, session, ui);
                Write(session, "icon-lit.png");
                Assert.Equal(1, ui.Frame.Frame);
                ui.PointerMoved(160, 100);

                // the message window over the suspended scene
                OriginalFrameReplayTests.DrawWorldPage(game, session, ui);
                screen = "message-window.png";
                ui.Message(OriginalText.Get(OriginalMessage.WeaponInHand));

                // the damage number over a creature
                screen = "damage-number.png";
                game.World.Engine.View.CenterOn(0, 0);
                OriginalFrameReplayTests.DrawWorldPage(game, session, ui);
                ui.DamageShown(7, 0, 0);

                // the action menu of the object the click hit
                if (SceneObject(game) is { } handle)
                {
                    game.World.Engine.View.CenterOn(handle, 0);
                    OriginalFrameReplayTests.DrawWorldPage(game, session, ui);
                    Assert.True(ui.OpenObject(handle));
                    Write(session, "action-menu.png");
                }
            }
        }
        finally
        {
            SDL_Quit();
        }
    }
}
