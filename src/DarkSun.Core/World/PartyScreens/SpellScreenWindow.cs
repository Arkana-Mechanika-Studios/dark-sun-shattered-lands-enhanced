using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The window of the party's spell and psionic screen (overlay 198) as far as its closing and the group picture's button go: the picture of the member's class group is a
/// button that shows a hint, and a press on it starts the turning of undead.
/// </summary>
// orig: overlay 198: sub_8F9D3 exe 0x884B3 (matched C) and sub_90A02 exe 0x894E2 (mechanical asm); the window is 40BC:0000 (also DS:11A4 while the screen is up;
// ScreenWindow.Controls holds the pointer), the member 3931:025B, the frame set 3931:002F (ScreenWindow.Frames), the group picture DS:30F4 and its ICON chunk DS:9CDE
// (SpellScreenState); tests: SpellScreenWindowTests
public sealed class SpellScreenWindow(GameWorld world)
{
    /// <summary>The action word the button sends when the pointer has been over it long enough to arm the press (0x40).</summary>
    public const int Armed = GuiPointerAction.Press;

    /// <summary>The descriptor of the power a press on the group picture starts (0xBE).</summary>
    // UNCERTAIN: the name "turn undead" is the text DS:3262 the hint shows; the power's own name is not read
    public const int TurnUndead = 0xBE;


    // the interface text colour word DS:326E the closer puts back
    private const int DefaultTextColor = 0x34;

    // the data-segment words and texts
    private const int GroupPictureIndexCell = 0x30F8;
    private const int HintText = 0x3262;

    // the frames of the frame set the picture is drawn with: the hover look, the plain look and the pressed look
    private const int HoverFrame = 4;
    private const int PlainFrame = 5;
    private const int PressedFrame = 5;

    // the mode of the item-use context a press sets (255, none)
    private const int NoMode = 0xFF;

    // the interface bitmap's resource and the offsets the description of the group is found from: the ICON chunk of the group less its first plus the description's first
    private const int FirstGroupIcon = 0xBE4;
    private const int FirstGroupDescription = 0xC5;

    // the description line of the hint
    private const int DescriptionControl = HudText.DescriptionControl;
    private const int ClearedLineControl = 0x2C35;

    /// <summary>The world whose screen it is.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The screen's window as a canvas (the hint line and the redraw are made through it), or null while there is none.</summary>
    // orig: DS:11A4 while the screen is up
    public IWindowCanvas? Window { get; set; }

    /// <summary>The GUI dispatcher whose idle callback the screen had set; none means the idle callback is not held.</summary>
    public GuiDispatcher? Dispatcher { get; set; }

    /// <summary>Whether the group picture has been armed by the pointer resting on it, so that a press starts the turning.</summary>
    // orig: the word DS:9CDC, which is also the last word of the list DS:9B86..DS:9CDD (SpellScreenState.Entries[0xAB]): one cell, not two. The action menu's press on its body
    // (sub_691F7 exe 0x5F2B7, event 5 action 0x40) sets it and closes the menu, so it reads 1 after the close (native sweeps/windows/cr16-wind03020-w3, the list word 171)
    public bool GroupPictureArmed
    {
        get => world.SpellScreenState.Entries[ArmedEntry] != 0;
        set => world.SpellScreenState.Entries[ArmedEntry] = (short)(value ? 1 : 0);
    }

    // DS:9CDC less the list's start DS:9B86, in words
    private const int ArmedEntry = (0x9CDC - 0x9B86) / 2;

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    private IPartyPresentation Presentation => World.PartyPresentation;

    private IWindowCanvas Screen => Window ?? throw new InvalidOperationException("The spell screen's window is not open (DS:11A4 is null).");

    /// <summary>
    /// Closes the spell and psionic screen: the item details are closed when open, the member and the screen are remembered, the idle callback and the two power hints are
    /// cleared, the group picture and the frame set are given up, the window is taken away and the picking word is cleared.
    /// </summary>
    // orig: sub_8F9D3 exe 0x884B3 (matched C)
    // sub_92316 when 40DF:0000 is set; DS:4970 = 3931:025B; DS:4971 + 2 * 3931:025B = 3; sub_35742 (0) (GuiDispatcher.SetIdleCallback);
    // the far pointers DS:4AED and DS:4AF1 cleared; the picture DS:30F4 freed (sub_3FB3C) and cleared when set; the frame set 3931:002F likewise; DS:326E = 0x34; when
    // 40BC:0000 is set sub_6BC8F (window, 1), 40BC:0000 and DS:11A4 cleared; DS:4AF7 = 0
    // DIVERGENCE: the memory of the picture and of the frame set is the runtime's (replaced.csv sub_3FB3C), so they are only forgotten; DS:326E (the interface text colour
    // word) is the window canvases' (IWindowCanvas.SetMode) and is not held; DS:11A4 is not held by the rewrite's screens
    public void Close()
    {
        if (World.ItemUse.DetailsOpen)
        {
            World.ItemUse.CloseDetails();
        }
        var screens = World.Screens;
        screens.RememberedActor = World.Inventory.State.SelectedActor;
        screens.RememberedScreen[World.Inventory.State.SelectedActor & 3] = RememberedScreenKind.Spells;
        Dispatcher?.SetIdleCallback(null);
        World.HudHelp.FirstPowerHelp = null;
        World.HudHelp.SecondPowerHelp = null;
        World.SpellScreenState.GroupIcon = null;
        World.ScreenWindow.Frames = null;
        if (World.ScreenWindow.Controls is not null)
        {
            Presentation.CloseSpellWindow();
            World.ScreenWindow.Controls = null;
            Window = null;
        }
        World.Inventory.State.PortraitTarget = 0;
    }

    /// <summary>
    /// The group picture's button. The pointer entering it draws its hover frame and shows [TurnUndead] on the description line; leaving draws the plain frame and clears the
    /// hint line; neither happens while the item details are open. The armed action arms the button. A press on an armed button draws the pressed frame, sets the cursor to
    /// the group's icon, closes the screen, leaves the world resumed with the display refreshed and begins the targeting of the turning of undead; an unarmed press does nothing.
    /// The right button shows the group's description and arms the button.
    /// </summary>
    /// <param name="message">The button's message: the control in word 1 and the action in word 2 (<see cref="GuiPointerAction.Enter"/>, <see cref="GuiPointerAction.Leave"/>,
    /// <see cref="GuiPointerAction.Release"/>, <see cref="Armed"/> or <see cref="GuiPointerAction.RightRelease"/>).</param>
    /// <returns>0.</returns>
    // orig: sub_90A02 exe 0x894E2 (mechanical asm; the action table 2, 4, 0x20, 0x40, 0x80 at overlay offset 0x1948 and the jump table behind it read from the executable)
    // enter and leave (unless 40DF:0000 is set): sub_90BDC (ScreenWindow.DrawListIcon: mode 0, the frame set, the list index DS:30F8 (0x22), the frame 4 or 5, shown); enter
    // then sub_7914D (HudText.DrawDescription, DS:11A4, the control 0x2C06, the text DS:3262), leave sub_6BB32 (CommandBarWindow.ClearHelp, DS:11A4, 0x2C35). Press, when
    // DS:9CDC is set: sub_90BDC with the control less 0x2BCD as the index, the frame 5, not shown; sub_6C103 (DS:9CDE, 1); sub_29325; in combat (377E:0019) sub_63876
    // (CombatState.GrantActions, DS:4979, 0); sub_8F9D3; DS:4AF9 = DS:9CDE; sub_27CC9 (ResumeScene); sub_39A8E (GuiManager.RefreshDisplay); sub_24A90 (0, 1); sub_7AD16
    // (ItemUse.SetContext, the member, mode 0xFFFF (255), index 0xBE); sub_89636 (the member, 0xBE) the caster level; 42FE:0025 (Targeting.Begin, the member, DS:9CDE, 0xBE, 0, the level).
    // The action 0x40 sets DS:9CDC. The right button closes the details (sub_92316, sub_364D8 of DS:11A4) when open, writes the text DS:3262 on the description line,
    // shows the description of the counter DS:9CDE + 0xC5 - 0xBE4 (sub_936D6) and sets DS:9CDC
    // C: the button's list index is the control less 0x2BCD; the press draws with it, the hover with the word DS:30F8
    // DIVERGENCE: sub_29325 (exe 0x1E725) flushes the keyboard queue (sub_3FCAD) and sub_24A90 is a VGA page copy (the host's per-frame redraw, as replaced.csv sub_7BA9D):
    // neither is made; the display refresh needs the GUI manager (PartyGui)
    public int GroupPictureEvent(GuiMessage message)
    {
        var screen = Screen;
        var state = World.SpellScreenState;
        var frames = World.ScreenWindow.Frames;
        switch (message[2])
        {
            case GuiPointerAction.Enter:
                if (!World.ItemUse.DetailsOpen)
                {
                    World.ScreenWindow.DrawListIcon(0, frames, Data.Word(GroupPictureIndexCell), HoverFrame, present: true);
                    World.HudText.DrawDescription(screen, DescriptionControl, Data.Text(HintText));
                }
                return 0;
            case GuiPointerAction.Leave:
                if (!World.ItemUse.DetailsOpen)
                {
                    World.ScreenWindow.DrawListIcon(0, frames, Data.Word(GroupPictureIndexCell), PlainFrame, present: true);
                    World.CommandBar.ClearHelp(screen, ClearedLineControl);
                }
                return 0;
            case GuiPointerAction.Release:
                if (!GroupPictureArmed)
                {
                    return 0;
                }
                World.ScreenWindow.DrawListIcon(0, frames, message.ControlId - ScreenWindow.FirstListControl, PressedFrame, present: false);
                World.ItemUse.Presentation.SetPrompt(state.GroupIconId, 1);
                var actor = World.Inventory.State.SelectedActor;
                if (World.Registers.Mode != 0)
                {
                    World.CombatState.GrantActions(World.Engine.Input.CursorSource, 0);
                }
                Close();
                World.Inventory.State.ActivePrompt = (ushort)state.GroupIconId;
                World.ResumeScene();
                World.PartyGui?.RefreshDisplay();
                World.ItemUse.SetContext((byte)actor, NoMode, TurnUndead);
                World.Targeting.Begin(actor, state.GroupIconId, TurnUndead, 0, (byte)new PowerEffects(World).CasterLevel(actor, TurnUndead));
                return 0;
            case Armed:
                GroupPictureArmed = true;
                return 0;
            case GuiPointerAction.RightRelease:
                if (World.ItemUse.DetailsOpen)
                {
                    World.ItemUse.CloseDetails();
                    screen.Redraw();
                }
                World.HudText.DrawDescription(screen, DescriptionControl, Data.Text(HintText));
                (World.ItemDescriptionWindow ?? throw new InvalidOperationException("The item description window is not set (ItemDescriptionWindow).")).Show(
                    state.GroupIconId + FirstGroupDescription - FirstGroupIcon);
                GroupPictureArmed = true;
                return 0;
            default:
                return 0;
        }
    }
}
