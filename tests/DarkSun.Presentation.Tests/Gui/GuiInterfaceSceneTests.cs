using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Interface;
using DarkSun.Presentation.Gui.Inventory;
using Xunit.Abstractions;
using DarkSun.Core.Text;

namespace DarkSun.Presentation.Tests.Gui;

/// <summary>
/// What the scene's clicks reach in the in-game interface: the party mode word (the world's mode register), the Dark Sun icon (the frame panel's enter, leave and presses), the look click on an
/// object (sub_69971 and the action menu) and the message window. Over the saved party SAVE01.SAV; without the game and the save they report nothing to check.
/// </summary>
public sealed class GuiInterfaceSceneTests(ITestOutputHelper output)
{
    private const int KeyEnter = 0x1C0D;

    private static GuiInterface Interface(InventoryRig rig, IGuiMessageSource? modal = null)
    {
        rig.World.SceneMode = 1;
        var screens = new GuiCharacterScreens(rig.Stack, rig.World, CreationTables.FromExecutable(File.ReadAllBytes(Path.Combine(rig.Folder, "DSUN.EXE"))));
        return new GuiInterface(rig.Stack, rig.World, GuiArt.Load(rig.Game.Resource, rig.Game.Shared), screens,
            new GuiInterfaceHost(rig.Game.Update.Stepping, (_, _, _, _) => -1, modal));
    }

    private sealed class Script(Queue<GuiMessage> messages, Action? each = null) : IGuiMessageSource
    {
        public GuiMessage Next()
        {
            each?.Invoke();
            return messages.Dequeue();
        }
    }

    [Fact]
    public void ThePartyModeWordIsTheWorldsModeRegisterAndThePanelsFollowIt()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        output.WriteLine($"mode register of the saved game: {rig.World.Registers.Mode}");

        rig.World.Registers.Mode = 2;

        Assert.Equal(2, ui.PartyMode);
        Assert.Equal(2, ui.Panels.PartyMode);
        Assert.Equal(2, ui.Services.PartyMode());
        ui.PartyMode = 0;
        Assert.Equal(0, rig.World.Registers.Mode);
        Assert.Equal(0, ui.Panels.PartyMode);
        Assert.Equal(0, ui.Services.PartyMode());
    }

    [Fact]
    public void TheIconLightsWhileThePointerIsOnTheFrameAndGoesOutWhenItLeaves()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        rig.World.Engine.Input.CursorSource = 0;

        ui.PointerMoved(20, 15);
        Assert.True(ui.OverPanel);
        Assert.Equal(1, ui.Frame.Frame);
        ui.PointerMoved(22, 16);
        Assert.Equal(1, ui.Frame.Frame);
        ui.PointerMoved(160, 100);

        Assert.False(ui.OverPanel);
        Assert.Equal(0, ui.Frame.Frame);
    }

    [Fact]
    public void TheIconIsDeadWhileTheActiveActorIsNotAPartyMember()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        rig.World.Engine.Input.CursorSource = 7;

        ui.PointerMoved(20, 15);

        Assert.False(ui.OverPanel);
        Assert.False(ui.Press(20, 15, false));
        Assert.False(ui.Press(20, 15, true));
        Assert.Null(ui.SpellWindow);
    }

    // orig: sub_27B2A (the suspension the command bar's opener sub_6B757 makes) clears the user field of the scene window's control 0x3E9, the panel's callback 1587:0059, and sub_27CC9
    // gives it back; a control without one gets no notification (sub_39220). Issue #13: the pointer crossing the icon while the bar was up applied the input modes 1 and 0 and left the
    // wait cursor 0x177A over the bar, which the bar's own sub_29C89(0) did not take back (DS:497E already named it)
    [Fact]
    public void ThePointerCrossingTheIconWhileTheCommandBarIsUpLeavesTheDefaultCursor()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        // the input modes choose the cursor through the stack's selector, as the game's host does (SdlRequestDevices.SetCursor)
        rig.World.Engine.Host = new CursorHost(rig.Stack);
        var input = rig.World.Engine.Input;
        input.CursorSource = 0;
        input.Set(1);
        ui.OpenCommandBar();
        Assert.Equal(SceneModes.Suspended, rig.World.SceneMode);
        Assert.Equal(GuiCursorResource.Default, rig.Stack.CursorImages.Resource);
        var frame = ui.Frame.Frame;

        ui.PointerMoved(20, 15);
        ui.PointerMoved(160, 100);
        // the pointer enters the bar's own control: its hover callback applies the input mode 0 (sub_6B91D)
        rig.World.CommandBar.Hover(GuiMessage.Of(0, CommandBarWindow.BarControl, GuiPointerAction.Enter));

        Assert.Equal(GuiCursorResource.Default, rig.Stack.CursorImages.Resource);
        Assert.Equal(frame, ui.Frame.Frame);
        Assert.Equal(0, input.UpdateMode);
    }

    // the request host of the game as far as the cursor goes: the input mode's cursor is selected on the stack
    private sealed class CursorHost(GuiStack stack) : IRequestHost
    {
        public bool CursorOverrideActive() => false;
        public int CursorOverrideResource() => 0;
        public void ReleaseOverlayBuffer() { }
        public void SetCursor(int resource, bool service) => stack.CursorImages.Select(resource, service ? 1 : 0);
        public short LoadAnimation(int resource) => NullRequestHost.Instance.LoadAnimation(resource);
        public ushort AnimationSelector(int slot, int entry) => 0;
        public int ResolveItemTemplate(int actor) => NullRequestHost.Instance.ResolveItemTemplate(actor);
        public int CreateView(int template, int x, int y) => -1;
        public void RedrawView() { }
        public void AnimateView(int actor) { }
        public void ReleaseView() { }
        public int CreateReplacement(int template, int x, int y, int z, int visibleClass, int flags) => NullRequestHost.Instance.CreateReplacement(template, x, y, z, visibleClass, flags);
    }

    [Fact]
    public void APressOnTheIconWhileTheCommandBarIsUpIsNotTakenAndTheIconWorksAgainOnceTheBarIsGone()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        rig.World.Engine.Input.CursorSource = 0;
        rig.World.Screens.RememberedActor = 0;
        rig.World.Screens.RememberedScreen[0] = RememberedScreenKind.Inventory;
        ui.OpenCommandBar();

        Assert.False(ui.Press(20, 15, false));
        Assert.False(ui.Press(20, 15, true));
        Assert.Equal(CharacterScreen.None, rig.World.Screens.Open);
        Assert.Null(ui.QuickSpellsWindow);
        Assert.Null(ui.SpellWindow);

        // the bar's EXIT closes it and resumes the scene (sub_6B2B0): the panel has its callback again
        var bar = rig.World.CommandBar.GuiWindow!;
        bar.MessageCallback!(GuiMessage.ControlPressed(CommandBarWindow.ExitButton));
        Assert.Equal(SceneModes.Running, rig.World.SceneMode);
        ui.PointerMoved(160, 100);
        ui.PointerMoved(20, 15);
        Assert.Equal(1, ui.Frame.Frame);
        Assert.True(ui.Press(20, 15, false));
        Assert.Equal(CharacterScreen.Inventory, rig.World.Screens.Open);
    }

    [Fact]
    public void ALeftPressOnTheIconBringsUpTheScreenTheMemberLastUsed()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        rig.World.Engine.Input.CursorSource = 0;
        rig.World.Screens.RememberedActor = 0;
        rig.World.Screens.RememberedScreen[0] = RememberedScreenKind.Inventory;

        Assert.False(ui.Press(160, 100, false));
        Assert.True(ui.Press(20, 15, false));

        Assert.Equal(CharacterScreen.Inventory, rig.World.Screens.Open);
        Assert.Equal(0, ui.Hold.Count);
        Assert.Equal(1, ui.Frame.Frame);
    }

    [Fact]
    public void ARightPressOnTheIconOpensTheQuickSpellWindowOrTheSpellScreenInstead()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig, new Script(new Queue<GuiMessage>([GuiMessage.KeyPressed(KeyEnter)])));
        rig.World.Engine.Input.CursorSource = 0;
        rig.World.CombatHost = new Silent();

        Assert.True(ui.Press(20, 15, true));

        // a member with no powers used lately is given the spell and psionic screen and a notice (QuickSpellWindow.Open)
        Assert.NotNull(ui.SpellWindow ?? ui.QuickSpellsWindow);
        Assert.Equal(0, ui.Hold.Count);
    }

    [Fact]
    public void ARememberedEffectScreenOpensTheEffectScreenForTheMember()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        rig.World.Screens.RememberedScreen[1] = RememberedScreenKind.Effects;

        ui.OpenRememberedScreen(1);

        Assert.NotNull(ui.EffectWindow);
        Assert.Equal(0, ui.Hold.Count);
    }

    // a visible creature or item of the scene past the party
    private static int? SceneObject(InventoryRig rig)
    {
        for (var handle = 4; handle < 320; handle++)
        {
            if (rig.World.Actors.VisibleIndex(handle) != -1 && rig.World.Objects.Entry(handle).Kind is ObjectKind.Combatant or ObjectKind.Item)
            {
                return handle;
            }
        }
        return null;
    }

    [Fact]
    public void TheLookClickOnAnObjectOpensItsActionMenuThroughTheStackAndReleasesTheDisplay()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        if (SceneObject(rig) is not { } handle)
        {
            output.WriteLine("the saved scene has no visible object past the party");
            return;
        }
        // the click hit an object on the screen: the view is on it
        rig.World.Engine.View.CenterOn(handle, 0);
        output.WriteLine($"handle {handle}, kind {rig.World.Objects.Entry(handle).Kind}, flags {rig.World.ObjectMenu.For(handle):X}");

        Assert.True(ui.OpenObject(handle));

        output.WriteLine($"action window {(ui.ActionWindow is null ? "none" : "open")}, scene mode {rig.World.SceneMode}");
        Assert.Equal(0, ui.Hold.Count);
        if (ui.ActionWindow is { } window)
        {
            Assert.Contains(window, rig.Stack.Windows.Windows);
        }
    }

    // orig: sub_69971: an object whose catalog kind is still 0 (its records not read yet) is instantiated first (gpldisk_ictrl_check), then its kind decides
    [Fact]
    public void TheLookClickOnAnObjectWithNoRecordsYetReadsThemFirst()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        if (SceneObject(rig) is not { } handle)
        {
            output.WriteLine("the saved scene has no visible object past the party");
            return;
        }
        rig.World.Engine.View.CenterOn(handle, 0);
        var (kind, index) = rig.World.Objects.Entry(handle);
        rig.World.Objects.SetEntry(handle, ObjectKind.None, index);
        var read = new List<int>();
        var instantiate = rig.World.ItemTrade.Instantiate;
        rig.World.ItemTrade.Instantiate = (h, resource, priority) =>
        {
            read.Add(h);
            rig.World.Objects.SetEntry(h, kind, index);
            return 0;
        };

        Assert.True(ui.OpenObject(handle));
        Assert.Equal([handle], read);
        rig.World.ItemTrade.Instantiate = instantiate;
    }

    [Fact]
    public void ALookClickOnAPartyMemberBringsUpItsRememberedScreenAndOneOnNothingIsNotTaken()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var ui = Interface(rig);
        rig.World.Screens.RememberedScreen[2] = RememberedScreenKind.Effects;

        Assert.True(ui.OpenObject(2));
        Assert.NotNull(ui.EffectWindow);
        Assert.False(ui.OpenObject(0x7FFF));
        Assert.False(ui.OpenObject(-1));
    }

    [Fact]
    public void TheMessageWindowComesUpOverTheSuspendedSceneUntilAKeyAndTheSceneIsResumed()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var during = (Windows: -1, Scene: -1);
        var script = new Script(new Queue<GuiMessage>([GuiMessage.KeyPressed(KeyEnter)]), () => during = (rig.Stack.Windows.Windows.Count, rig.World.SceneMode));
        var ui = Interface(rig, script);
        var before = rig.Stack.Windows.Windows.Count;

        ui.Message(OriginalText.Get(OriginalMessage.WeaponInHand));

        output.WriteLine($"windows {before} -> {during.Windows} -> {rig.Stack.Windows.Windows.Count}, scene {during.Scene}");
        Assert.Equal(before + 1, during.Windows);
        Assert.Equal(2, during.Scene);
        Assert.Equal(before, rig.Stack.Windows.Windows.Count);
        Assert.Equal(1, rig.World.SceneMode);
        Assert.Equal(0, ui.Hold.Count);
    }

    [Fact]
    public void TheMessageOfAnOffsetIsTheTextOfTheExecutablesDataSegment()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var script = new Script(new Queue<GuiMessage>([GuiMessage.KeyPressed(KeyEnter)]));
        var ui = Interface(rig, script);
        var text = rig.World.InterfaceData!.Text(0x612);
        output.WriteLine($"DS:0612 = \"{text}\"");

        ui.Message(0x612);

        Assert.NotEmpty(text);
        Assert.Equal(1, rig.World.SceneMode);
    }

    private sealed class Silent : DarkSun.Core.World.Combat.ICombatHost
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

        public void Message(string text)
        {
        }

        public void Sound(int id)
        {
        }

        public void Music(int id)
        {
        }
    }
}
