using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Interface;
using DarkSun.Presentation.Gui.Inventory;
using Xunit.Abstractions;

namespace DarkSun.Presentation.Tests.Gui;

/// <summary>
/// The in-game interface on the GUI stack (<see cref="GuiInterface"/>) over the saved party SAVE01.SAV: the frame and the plate it draws, the background it keeps under them, the keys and the
/// click it takes, the command bar and the screens it opens through the common callbacks, and the display hold around the openers. Without the game and the save they report nothing to check.
/// The pixel comparison with the original's frames is the host test OriginalFrameReplayTests.
/// </summary>
public sealed class GuiInterfaceTests(ITestOutputHelper output)
{
    private const int KeyTab = 0x0F09;
    private const int KeyE = 0x1265;
    private const int KeyC = 0x2E63;
    private const int KeyUp = 0x4800;
    private const int KeyF1 = 0x3B00;
    private const int KeyF2 = 0x3C00;

    private static GuiInterface Interface(InventoryRig rig, GuiInterfaceActions? actions = null, IGuiMessageSource? modal = null, Action<int>? wait = null)
    {
        rig.World.SceneMode = 1;
        var screens = new GuiCharacterScreens(rig.Stack, rig.World, CreationTables.FromExecutable(File.ReadAllBytes(Path.Combine(rig.Folder, "DSUN.EXE"))));
        return new GuiInterface(rig.Stack, rig.World, GuiArt.Load(rig.Game.Resource, rig.Game.Shared), screens,
            new GuiInterfaceHost(rig.Game.Update.Stepping, (_, _, _, _) => -1, modal, actions, Wait: wait));
    }

    // the page filled with a pattern, as the world's pixels
    private static void FillPage(GuiStack stack)
    {
        var page = stack.Screen;
        for (var i = 0; i < page.Pixels.Length; i++)
        {
            page.Pixels[i] = (byte)(1 + i % 97);
            page.Covered[i] = true;
        }
    }

    private static int Changed(GuiStack stack, byte[] before, int left, int top, int right, int bottom)
    {
        var count = 0;
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                if (stack.Screen.Pixels[y * 320 + x] != before[y * 320 + x])
                {
                    count++;
                }
            }
        }
        return count;
    }

    [Fact]
    public void TheFramePictureIsDrawnAtTenTenAndNowhereElse()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        FillPage(rig.Stack);
        var before = (byte[])rig.Stack.Screen.Pixels.Clone();

        ui.Draw(rig.Stack);

        var inside = Changed(rig.Stack, before, 10, 10, 38, 26);
        var all = Changed(rig.Stack, before, 0, 0, 319, 199);
        output.WriteLine($"{inside} pixels changed in the frame rectangle, {all} on the page");
        Assert.True(inside > 0);
        Assert.Equal(inside, all);
        Assert.Equal(0, ui.Frame.Frame);
    }

    [Fact]
    public void TheViewUnderThePanelIsKeptAndTheHoverRedrawPutsItBack()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        FillPage(rig.Stack);
        var world = (byte[])rig.Stack.Screen.Pixels.Clone();
        ui.Draw(rig.Stack);

        ui.HoverRedraw.RestorePanels();

        Assert.Equal(0, Changed(rig.Stack, world, 10, 10, 38, 26));
        ui.HoverRedraw.DrawPanels();
        Assert.True(Changed(rig.Stack, world, 10, 10, 38, 26) > 0);
    }

    [Fact]
    public void TheNamePlateIsDrawnOnlyWithAPartyModeOtherThanZeroAndOne()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        FillPage(rig.Stack);
        var before = (byte[])rig.Stack.Screen.Pixels.Clone();
        foreach (short mode in new short[] { 0, 1 })
        {
            ui.PartyMode = mode;
            ui.Draw(rig.Stack);
            Assert.Equal(0, Changed(rig.Stack, before, 215, 4, 315, 38));
            Assert.False(ui.Covers(250, 20));
        }

        ui.PartyMode = 2;
        ui.Draw(rig.Stack);

        var plate = Changed(rig.Stack, before, 215, 4, 315, 38);
        output.WriteLine($"{plate} pixels changed under the plate");
        Assert.True(plate > 0);
        Assert.True(ui.Covers(250, 20));
        Assert.Equal(1, ui.Panels.PlateDrawn);
    }

    [Fact]
    public void TheNamePlateOfTheNoObjectActorIsThePictureAloneAndTheInterfaceStillDraws()
    {
        // the crash of the play-test 2026-11-04: the fight ended with the active actor DS:4979 at 9999 and a text window redrew the world with the interface on it
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        FillPage(rig.Stack);
        var before = (byte[])rig.Stack.Screen.Pixels.Clone();
        ui.PartyMode = 2;
        rig.World.Engine.Input.CursorSource = 9999;

        ui.Draw(rig.Stack);

        Assert.True(Changed(rig.Stack, before, 215, 4, 315, 38) > 0);
        Assert.Equal(1, ui.Panels.PlateDrawn);
    }

    [Fact]
    public void TheInterfaceCoversTheFramePanelOnly()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);

        Assert.True(ui.Covers(10, 10));
        Assert.True(ui.Covers(38, 26));
        Assert.False(ui.Covers(39, 26));
        Assert.False(ui.Covers(10, 27));
        Assert.False(ui.Covers(160, 100));
    }

    [Fact]
    public void TabOpensTheCommandBarAndTheKeysItDoesNotKnowAreLeftAlone()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);

        Assert.False(ui.Handle(GuiMessage.KeyPressed(KeyUp)));
        Assert.False(ui.Handle(GuiMessage.ControlPressed(0x27D9)));
        Assert.False(rig.World.CommandBar.IsOpen);

        Assert.True(ui.Handle(GuiMessage.KeyPressed(KeyTab)));

        Assert.True(rig.World.CommandBar.IsOpen);
        Assert.NotNull(rig.World.CommandBar.GuiWindow);
        Assert.Contains(rig.World.CommandBar.GuiWindow!, rig.Stack.Windows.Windows);
        Assert.Equal(1, ui.Frame.Frame);
        Assert.Equal(0, ui.Hold.Count);
        Assert.Equal((0, 0), (rig.Stack.Cursor.DrawLocked, rig.Stack.Cursor.EraseLocked));
    }

    [Fact]
    public void AKeyIsLeftToTheWindowThatHasTheScreen()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        ui.OpenCommandBar();

        Assert.False(ui.Handle(GuiMessage.KeyPressed(KeyE)));
    }

    // orig: closing the bar (sub_6B8E7, matched) draws no frame, so the interface frame keeps frame 1 the opener drew; the screen witness of
    // oracle/contracts/sweeps/windows/cr16-wind10500-x2 shows frame 1 after the close and in the idle frames that follow
    [Fact]
    public void TheCommandBarOpensOnceAndClosesKeepingItsFrame()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);

        ui.OpenCommandBar();
        var window = rig.World.CommandBar.GuiWindow;
        ui.OpenCommandBar();

        Assert.Same(window, rig.World.CommandBar.GuiWindow);
        Assert.Single(rig.Stack.Windows.Windows, w => ReferenceEquals(w, window));
        Assert.Equal(-1, window!.MessageCallback!(GuiMessage.CloseRequest()));
        Assert.False(rig.World.CommandBar.IsOpen);
        Assert.DoesNotContain(window, rig.Stack.Windows.Windows);
        Assert.Equal(1, ui.Frame.Frame);
    }

    [Fact]
    public void AClickOnTheFrameBringsUpTheScreenTheMemberLastUsedAndOneElsewhereIsNotTaken()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);

        Assert.False(ui.Click(160, 100));
        Assert.Null(ui.SpellWindow);
        Assert.True(ui.Click(20, 15));

        // the remembered screen of a member nobody has opened a screen for is the spell and psionic screen (the manual's first click on the Dark Sun icon)
        Assert.NotNull(ui.SpellWindow);
        Assert.False(rig.World.CommandBar.IsOpen);
    }

    // GitHub issue #14: the USE screen opened from the Dark Sun icon while a corpse's six cells were open was drawn under the container, which the interface's draw made the top
    // window. The original's windows keep the list's order: the screen opened later stays over the container (sub_8F535 does not close it)
    [Fact]
    public void AScreenOpenedOverTheContainerStaysOverItWhenTheInterfaceDraws()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        rig.World.Containers.Open(0);
        // the container's window, 0x34BD (sub_6529C)
        var container = rig.Stack.Windows.Windows.SingleOrDefault(window => window.Id == 0x34BD);
        Assert.NotNull(container);

        // the Dark Sun icon takes no press while the container suspends the scene (sub_27B2A, issue #13); the screen is opened directly, as any other route would
        Assert.False(ui.Press(20, 15, false));
        ui.OpenRememberedScreen((short)(rig.World.Screens.RememberedActor & 0xFF));
        var spell = ui.SpellWindow;
        Assert.NotNull(spell);
        Assert.True(rig.World.Containers.IsOpen);

        for (var pass = 0; pass < 2; pass++)
        {
            ui.Draw(rig.Stack);
            var windows = rig.Stack.Windows.Windows;
            Assert.True(windows.IndexOf(spell!) < windows.IndexOf(container!), "the USE screen is above the container");
        }
        // the container's corner, inside the USE screen, shows the screen's pixels: drawing the screen alone again changes nothing there
        var before = rig.Stack.Screen.Pixels.ToArray();
        rig.Stack.Manager.ShowWindow(spell);
        Assert.Equal(0, Changed(rig.Stack, before, container!.X + 2, container.Y + 2, container.X + 2, container.Y + 2));
    }

    [Fact]
    public void TheEffectKeyOpensTheEffectScreenForTheSelectedMember()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);

        Assert.True(ui.Handle(GuiMessage.KeyPressed(KeyE)));

        Assert.NotNull(ui.EffectWindow);
        Assert.Contains(ui.EffectWindow!, rig.Stack.Windows.Windows);
        Assert.Equal(2, rig.World.SceneMode);
        Assert.Equal(0, ui.Hold.Count);
    }

    [Fact]
    public void TheSpellKeyOpensTheSpellScreen()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);

        Assert.True(ui.Handle(GuiMessage.KeyPressed(KeyC)));

        Assert.NotNull(ui.SpellWindow);
        Assert.Contains(ui.SpellWindow!, rig.Stack.Windows.Windows);
    }

    [Fact]
    public void TheHostsScreensAreCalledByTheCallbacksThatOpenThem()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var log = new List<string>();
        var ui = Interface(rig, new GuiInterfaceActions(SaveGame: () => log.Add("save"), LoadGame: () => log.Add("load"), Options: () => log.Add("options")));

        Assert.True(ui.Handle(GuiMessage.KeyPressed(KeyF2)));
        Assert.True(ui.Handle(GuiMessage.KeyPressed(KeyF1)));

        Assert.Equal(["load", "save"], log);
    }

    [Fact]
    public void ATickOnARunningSceneLooksUnderThePointerWithoutHarm()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        rig.World.WorldEnabled = true;

        ui.Tick();
        ui.Tick();

        Assert.Equal(-1, ui.Highlight.Hovered);
    }

    // a handle of the saved scene that the action menu has something to offer for: a visible creature or item with menu flags
    private static int? OfferedHandle(InventoryRig rig)
    {
        for (var handle = 0; handle < 320; handle++)
        {
            if (rig.World.Actors.VisibleIndex(handle) != -1 && rig.World.ObjectMenu.For(handle) != 0 && rig.World.Objects.Entry(handle).Kind is DarkSun.Core.Objects.ObjectKind.Combatant or DarkSun.Core.Objects.ObjectKind.Item)
            {
                return handle;
            }
        }
        return null;
    }

    [Fact]
    public void TheActionMenuOpensForAnObjectOfTheSceneThroughItsWindowAndHandle()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        if (OfferedHandle(rig) is not { } handle)
        {
            output.WriteLine("the saved scene has no object with a menu");
            return;
        }
        output.WriteLine($"handle {handle}, flags {rig.World.ObjectMenu.For(handle):X}");

        ui.OpenActionMenu(handle, 120, 60);

        output.WriteLine($"action window {(ui.ActionWindow is null ? "none" : "open")}, scene mode {rig.World.SceneMode}, hold {ui.Hold.Count}");
        Assert.Equal(0, ui.Hold.Count);
        Assert.Equal((0, 0), (rig.Stack.Cursor.DrawLocked, rig.Stack.Cursor.EraseLocked));
        if (ui.ActionWindow is { } window)
        {
            Assert.Contains(window, rig.Stack.Windows.Windows);
            Assert.NotNull(rig.Stack.Inventory.Handles.Find(ActionMenu.Handle));
        }
    }

    [Fact]
    public void TheQuickSpellWindowOfAMemberWithNoPowersGivesTheSpellScreen()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        var notices = new List<string>();
        rig.World.CombatHost = new Notices(notices);

        ui.OpenQuickSpells(0);

        output.WriteLine($"notices {string.Join(" | ", notices)}; spell window {(ui.SpellWindow is null ? "none" : "open")}; quick {(ui.QuickSpellsWindow is null ? "none" : "open")}");
        Assert.Equal(0, ui.Hold.Count);
        Assert.NotNull(ui.SpellWindow ?? ui.QuickSpellsWindow);
    }

    // the messages of a modal wait: each is given to the callback, and the first call looks at the interface first
    private sealed class Script(Queue<GuiMessage> messages, Action first) : IGuiMessageSource
    {
        private Action? _first = first;

        public GuiMessage Next()
        {
            _first?.Invoke();
            _first = null;
            return messages.Dequeue();
        }
    }

    [Fact]
    public void TheQuickSpellWindowRunsItsLoopOnTheHostsMessagesAndTheCursorIsFreeBeforeIt()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        // the member's first history word: the spell index + 1
        rig.World.ItemUse.SetMemoryByte(DarkSun.Core.World.Powers.SpellMemory.CounterAt, 1);
        GuiInterface? ui = null;
        var seen = (Window: false, Hold: -1, Locked: -1, Listed: false);
        var script = new Script(new Queue<GuiMessage>([GuiMessage.ControlPressed(0x2BCD)]), () =>
        {
            seen = (ui!.QuickSpellsWindow is not null, ui.Hold.Count, rig.Stack.Cursor.DrawLocked, rig.Stack.Windows.Windows.Contains(ui.QuickSpellsWindow!));
            rig.Stack.KeyTarget.Window = ui.QuickSpellsWindow;   // the poll's resolution of the click to the window under it
        });
        ui = Interface(rig, modal: script);

        ui.OpenQuickSpells(0);

        output.WriteLine($"during the loop: window {seen.Window}, listed {seen.Listed}, hold {seen.Hold}, draw lock {seen.Locked}");
        Assert.True(seen.Window);
        Assert.True(seen.Listed);
        Assert.Equal(0, seen.Hold);
        Assert.Equal(0, seen.Locked);
        Assert.Null(ui.QuickSpellsWindow);
    }

    [Fact]
    public void TheDamageNumberIsShownOverTheCreatureForTheWaitAndTheScreenIsPutBack()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        byte[]? during = null;
        var ticks = new List<int>();
        var ui = Interface(rig, wait: tick =>
        {
            ticks.Add(tick);
            during = (byte[])rig.Stack.Screen.Pixels.Clone();
        });
        rig.World.Engine.View.CenterOn(0, 0);
        // a frame of the host: the cursor off the page, the world drawn, the cursor on again
        rig.Stack.Cursor.Erase();
        FillPage(rig.Stack);
        var before = (byte[])rig.Stack.Screen.Pixels.Clone();
        rig.Stack.Cursor.Draw();

        ui.DamageShown(12, 0, 0x41);

        rig.Stack.Cursor.Erase();
        Assert.Equal(0, ui.Hold.Count);
        Assert.Equal(0, Changed(rig.Stack, before, 0, 0, 319, 199));
        Assert.NotNull(during);
        Assert.Equal([CombatBubbles.ShownTicks], ticks);
        var shown = 0;
        for (var i = 0; i < before.Length; i++)
        {
            if (during![i] != before[i])
            {
                shown++;
            }
        }
        output.WriteLine($"{shown} pixels of the number's picture and the cursor's place while it waited");
        Assert.True(shown > 0);
    }

    [Fact]
    public void TheMessageIconOfAMembersTurnIsShownAtItsPlaceForTheWaitAndTheScreenIsPutBack()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        byte[]? during = null;
        var ui = Interface(rig, wait: _ => during = (byte[])rig.Stack.Screen.Pixels.Clone());
        rig.Stack.Cursor.Erase();
        FillPage(rig.Stack);
        var before = (byte[])rig.Stack.Screen.Pixels.Clone();
        rig.Stack.Cursor.Draw();

        ui.TargetShown(1);

        rig.Stack.Cursor.Erase();
        Assert.Equal(0, ui.Hold.Count);
        Assert.Equal(0, Changed(rig.Stack, before, 0, 0, 319, 199));
        Assert.NotNull(during);
        Assert.True(during!.Where((pixel, i) => pixel != before[i]).Count() > 0);
    }

    private sealed class Notices(List<string> log) : DarkSun.Core.World.Combat.ICombatHost
    {
        public void Pump()
        {
        }

        public void Redraw()
        {
        }

        public void CenterOn(int actor)
        {
        }

        public int Menu(string title, IReadOnlyList<string> options) => 0;

        public void Message(string text) => log.Add(text);

        public void Sound(int id)
        {
        }

        public void Music(int id)
        {
        }
    }
}
