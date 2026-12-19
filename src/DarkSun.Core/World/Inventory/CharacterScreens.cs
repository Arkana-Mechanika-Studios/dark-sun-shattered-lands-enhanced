using System.Runtime.CompilerServices;
using DarkSun.Core.Frontend;
using DarkSun.Core.Items;
using DarkSun.Core.Objects;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World.Inventory;

/// <summary>The character screens the rewrite has.</summary>
public enum CharacterScreen : byte
{
    /// <summary>No screen is open.</summary>
    None,

    /// <summary>The statistics screen (window 0x2CEC).</summary>
    Statistics,

    /// <summary>The character inventory (window 0x34BC).</summary>
    Inventory,
}

/// <summary>The screen a party member last used, which a click on the member's portrait brings back.</summary>
// orig: the words DS:4971 + 2 * member; the switch on them at exe 0x1ACC9 and in sub_69971 treats 1, 2 and 4 and sends every other value to the spell screen
public enum RememberedScreenKind : short
{
    /// <summary>No screen is remembered; the clicks that read the word take their default branch.</summary>
    None = 0,

    /// <summary>The statistics screen.</summary>
    Statistics = 1,

    /// <summary>The character inventory.</summary>
    Inventory = 2,

    /// <summary>The Cast Spells / Use Psionics screen (also what any value but 1, 2 and 4 opens in the interface).</summary>
    Spells = 3,

    /// <summary>The effect screen.</summary>
    Effects = 4,
}

/// <summary>What a click or key on a screen did.</summary>
public enum ScreenResult
{
    /// <summary>Nothing: the control does nothing in this state.</summary>
    Ignored,

    /// <summary>The click was handled.</summary>
    Handled,

    /// <summary>The screen closed.</summary>
    Closed,

    /// <summary>The operation belongs to a part that is not ported yet (the screen cannot go on with it).</summary>
    NotPorted,

    /// <summary>The click was handled and drew what it changed itself: the screen's window is not drawn again (the shop's MORE and SELL).</summary>
    // orig: sub_758B1's MORE and SELL cases end at its common exit (overlay offset 0xF5C) without a show of the window (sub_364D8)
    Drawn,
}

/// <summary>
/// The lifecycle and the control routing of the character screens: the statistics screen and the character inventory open, close and hand over
/// to each other; clicks on the inventory's controls become calls to the inventory operations (<see cref="CharacterInventory"/>), the item
/// details and use (<see cref="ItemUse"/>) and the power engine (the portrait route of item use). The drawing is the host's.
/// </summary>
// orig: character inventory open sub_7536B exe 0x6C1AB, close sub_75780 exe 0x6C5C0, main callback sub_758B1 exe 0x6C6F1, cell callback sub_77472
// exe 0x6E2B2; statistics open sub_916D2 exe 0x8A492, close sub_9199B exe 0x8A75B, callback sub_91A24 exe 0x8A7E4, item controls sub_91B15 exe 0x8A8D5;
// the screen switch sub_5F488 (overlay 153) and the world's "open the remembered screen" chunk exe 0x1ACF9; tests: Step6ScreensTests,
// Step6ScreensReplayTests (party-character-sheet)
public sealed class CharacterScreens : IInventoryPresentation
{
    /// <summary>The statistics callback's message kind that closes the screen.</summary>
    public const int CloseMessage = 1;

    /// <summary>The GUI action words of a click: the left button and the right one.</summary>
    // orig: sub_38D14 sends 0x20 for a left release and 0x80 for a right release, the two click words sub_758B1 and sub_91B15 accept (the statistics item
    // controls open the details on both)
    public const int LeftClick = GuiPointerAction.Release;
    public const int RightClick = GuiPointerAction.RightRelease;

    /// <summary>The controls of the portraits (party members 0..3).</summary>
    // orig: sub_758B1's control table, ids 0x2C24..0x2C27
    public const int FirstPortrait = PartyStripControls.FirstPortrait;

    /// <summary>The navigation buttons: the statistics screen, the inventory, then the screens that are not ported.</summary>
    // orig: the buttons the openers press (state 4): 0x283C on the statistics screen, 0x2C28 on the inventory; 0x2C29, 0x2C2A, 0x2C2B the others
    public const int StatisticsButton = ScreenButton.Statistics;
    public const int InventoryButton = ScreenButton.Inventory;
    public const int SpellsButton = ScreenButton.Spells;
    public const int PsionicsButton = 0x2C2A;
    public const int EffectsButton = 0x2C2B;

    /// <summary>The inventory's own buttons: DROP, SPLIT, MORE, SELL, and EXIT (0x2844).</summary>
    // orig: sub_758B1's control table (0x33F4, 0x33F6, 0x33F7, 0x33F8) and its exit test (0x2844)
    public const int DropButton = 0x33F4;
    public const int SplitButton = 0x33F6;
    public const int MoreButton = 0x33F7;
    public const int SellButton = 0x33F8;
    public const int ExitButton = ScreenButton.Exit;

    private const short NoSecondary = InventoryState.NoSecondary;
    private const int PortraitLevel = 6;
    private const int FirstItemControl = 0x2BCF;
    private const int ItemControls = 3;
    // the use flag OpenDetails gets (0x20, the left-click action word)
    private const int DetailsUseFlag = 0x20;
    private const int PlainClickBelow = SpellScreenMessage.PlainClickBelow;
    private const int OverlayBase = 0;

    /// <summary>The screens' state of a world.</summary>
    public CharacterScreens(GameWorld world)
    {
        World = world ?? throw new ArgumentNullException(nameof(world));
        Cells = new InventoryCells(world);
        world.Inventory.Presentation = this;
    }

    /// <summary>The world the screens belong to.</summary>
    public GameWorld World { get; }

    /// <summary>The character inventory's cell map.</summary>
    public InventoryCells Cells { get; }

    /// <summary>Which screen is open.</summary>
    // orig: the window pointers 40DE:0000 (statistics) and 3B6A:003C (inventory)
    public CharacterScreen Open { get; private set; }

    /// <summary>The actor whose screen is shown.</summary>
    // orig: 3931:025B
    public short Actor => World.Inventory.State.SelectedActor;

    /// <summary>The actor whose character and combat records the screens last made active, -1 before any.</summary>
    // orig: DS:119C / DS:11A0 (far pointers into the character and combat pools by the direct party index; not cleared when a screen closes)
    public short ActiveActor { get; internal set; } = -1;

    /// <summary>Whether a character screen's modal loop is running (the word DS:11DA); every screen sets it false to end the loop. Not a dialog object.</summary>
    // orig: DS:11DA (1 after the opener, cleared by the statistics callback's close message); UNCERTAIN: which call of the opener sets it (the GUI
    // loop's entry sub_284BD / the window creation) was not traced
    public bool ModalLoopRunning { get => State.CharacterDialog != 0; set => State.CharacterDialog = (short)(value ? 1 : 0); }

    /// <summary>The name <see cref="ModalLoopRunning"/> had; the title screen, the hosts and the tests still use it.</summary>
    public bool Dialog { get => ModalLoopRunning; set => ModalLoopRunning = value; }

    /// <summary>The actor whose screen was left last; <see cref="RememberedScreen"/> holds the screen each actor had.</summary>
    // orig: DS:4970 and the words DS:4971 + 2 * actor
    public short RememberedActor { get; set; }

    /// <summary>The screen each of the four party members had last (the statistics, the inventory or one of the spell screens).</summary>
    // orig: the executable's initial data holds 0 in DS:4970..4978 (file offset 0x4D2D0: DS:0 is file offset 0x48960, as DS:1671 at 303057 shows), and the save has no block for them,
    // so every member starts with no screen remembered: the first click on the Dark Sun icon takes the default branch of sub_5F488 (the Cast Spells / Use Psionics screen) and the class
    // window's return (sub_8DE77) opens the statistics screen (native sweeps/windows/cr16-wind17502-w5: the statistics window after the class window closed)
    public RememberedScreenKind[] RememberedScreen { get; } = [RememberedScreenKind.None, RememberedScreenKind.None, RememberedScreenKind.None, RememberedScreenKind.None];

    /// <summary>Whether a click on a portrait is running (the word DS:1A59, which the original calls the refresh word); not a request to refresh.</summary>
    // orig: DS:1A59 (0 at the statistics opener; 1 around a portrait click)
    public bool PortraitClickRunning { get; set; }

    /// <summary>The name <see cref="PortraitClickRunning"/> had; the hosts and the tests still use it.</summary>
    public bool Refresh { get => PortraitClickRunning; set => PortraitClickRunning = value; }

    /// <summary>A portrait is awaited as the target of an item's power.</summary>
    // orig: DS:4AF7, with the pending descriptor DS:4AF5
    public bool PortraitTargetPending { get => State.PortraitTarget != 0; set => State.PortraitTarget = (short)(value ? 1 : 0); }

    /// <summary>The power descriptor waiting for its portrait.</summary>
    public int PendingDescriptor { get => State.PendingDescriptor; set => State.PendingDescriptor = (short)value; }

    /// <summary>The item details window is open.</summary>
    // orig: the window pointer 40DF:0000
    public bool DetailsOpen { get; set; }

    /// <summary>The item (pool index) whose details are open, or -1.</summary>
    // orig: DS:33BC
    public int DetailsItem { get => State.DetailsItem; private set => State.DetailsItem = (short)value; }

    /// <summary>The cell under the mouse, or -1.</summary>
    public int HoverCell { get; set; } = -1;

    /// <summary>The item pool indices the statistics screen shows as hoverable items (the three controls 0x2BCF..0x2BD1), -1 for none.</summary>
    // orig: D_9CEC (the items), D_9CE6 (the texts), cleared by sub_91F93
    public int[] StatisticsItems { get; } = [-1, -1, -1];

    /// <summary>
    /// The host's route to individual creation (<c>CharacterCreation</c>): called with the party slot and whether an existing character is edited (a slot with a
    /// character) or a new one made (an empty slot). Null: no creation screen is wired and the click does nothing.
    /// </summary>
    // orig: sub_79821 exe 0x70B31 (overlay 176) calls 422E:003E (sub_6F48F, new) or 422E:0048 (sub_702D1, edit) with 3931:025B = the slot
    public Action<int, bool>? CreationRequested { get; set; }

    /// <summary>The message the last action left for the player (the original's message window text), or null.</summary>
    public string? Message { get; private set; }

    /// <summary>
    /// Whether the last left click on a cell went through the cell operation's end (a pick up, a placement, an exchange or a merge), after which the cursor and the
    /// cells' frames follow what the cursor holds; false for a refused placement and for a click that did nothing.
    /// </summary>
    // orig: sub_77472 exe 0x6E2B2: the operations end at link 0509 / 0783 (the cell redrawn, the cursor and the frames, sub_284FD(1)); a refused placement
    // (link 00FE) shows bitmap 6 and ends at link 081C, the exchange alone
    public bool CellOperated { get; private set; }

    /// <summary>What the last operation that is not ported yet was (a stub's text), or null.</summary>
    public string? Notice { get; private set; }

    private InventoryState State => World.Inventory.State;

    // ---- what the inventory operations show: the message is kept, the drawing is the host's every frame

    /// <inheritdoc />
    void IInventoryPresentation.Message(string text) => Message = text;

    /// <inheritdoc />
    void IInventoryPresentation.DrawCellFrame(int cell, int bitmap)
    {
    }

    /// <inheritdoc />
    void IInventoryPresentation.DrawCellItem(int cell)
    {
    }

    /// <inheritdoc />
    void IInventoryPresentation.DrawPortraits(int actor)
    {
    }

    // ---- opening and closing

    /// <summary>
    /// Opens the statistics screen of an actor: the selected actor and the active character and combat records are set, the scene is suspended and the
    /// window comes up; its formatter collects the actor's graph for the equipment lines.
    /// </summary>
    // orig: sub_916D2 exe 0x8A492 (character far, combat far, actor): 3931:025B = actor, DS:119C / 11A0 = the records, DS:1A59 = 0, sub_27B2A (the scene
    // suspended: DS:0BC9 1 -> 2, the world and the animations off, the input mode saved and 0), the window 0x2CEC, DS:4C2B = 2, the controls and callbacks;
    // the formatter sub_910B0 (0x89E70) gathers the owner's graph three times (the case's three graph_gather returns of 7 entries)
    // DIVERGENCE: the windows, the formatting and the draws are the host's; DS:326E (a colour word) and DS:4C2B are not modelled
    // UNCERTAIN: DS:11DA is taken as set here
    public void OpenStatistics(short actor)
    {
        State.SelectedActor = actor;
        ActiveActor = actor;
        PortraitClickRunning = false;
        World.SuspendScene();
        ModalLoopRunning = true;
        Open = CharacterScreen.Statistics;
        DetailsOpen = false;
        Array.Fill(StatisticsItems, -1);
        for (var pass = 0; pass < 3; pass++)
        {
            World.Contents.Gather(actor);
        }
    }

    /// <summary>
    /// Closes the statistics screen: its item details close first; the remembered actor and screen are updated, the callbacks are removed and the window
    /// is freed. The scene stays suspended: the screen that follows, or the world's resume, belongs to the caller.
    /// </summary>
    // orig: sub_9199B exe 0x8A75B: sub_92316 if the details are open, DS:4970 = actor, DS:4971 + 2 * actor = 1, sub_35742(0), DS:326E = 0x34, the window
    // freed and 40DE:0000 / DS:11A4 cleared, sub_2932F (the redraw); no world resume
    public void CloseStatistics()
    {
        if (Open != CharacterScreen.Statistics)
        {
            return;
        }
        CloseDetails();
        RememberedActor = Actor;
        RememberedScreen[Actor & 3] = RememberedScreenKind.Statistics;
        Open = CharacterScreen.None;
    }

    /// <summary>The statistics window's callback: message kind 1 closes the screen and clears the loop word, and returns -1.</summary>
    // orig: sub_91A24 exe 0x8A7E4: word 0 = 1 reaches sub_9199B, clears DS:11DA and returns 0xFFFF (the case's controlled packet [1, 0 ...])
    public int StatisticsCallback(ReadOnlySpan<ushort> message)
    {
        if (message.Length > 0 && message[0] == CloseMessage)
        {
            CloseStatistics();
            ModalLoopRunning = false;
            return -1;
        }
        return 0;
    }

    /// <summary>
    /// Opens the character inventory of an actor with an optional secondary owner (9999 for none). A secondary owner that is not a creature's record is
    /// forgotten.
    /// </summary>
    // orig: sub_7536B exe 0x6C1AB (party actor, secondary owner): a secondary owner below 9999 first ends the open dialogs (sub_856F5), 3931:025B, DS:119C /
    // 11A0 and DS:179C are set, the scene is suspended, the four graph buffers, the 96-byte cell map and the window 0x34BC are made, the cells are rebuilt
    // (sub_769CB), a secondary owner whose catalog kind is 2 gets its six cells (sub_8AE3A) and DS:11B2 = 1, any other is 9999 again; DS:4AF7 = 0
    public void OpenInventory(short actor, short secondary = NoSecondary)
    {
        if ((ushort)secondary < NoSecondary)
        {
            World.EndDialogs();
        }
        State.SelectedActor = actor;
        ActiveActor = actor;
        State.SecondaryOwner = secondary;
        // orig: exe 0x6C3DF: a secondary owner below 0x270F (unsigned) gets the 80-node graph buffer DS:542E (the graph allocation of 0x50 nodes of 0xA bytes), whatever its kind; sub_75780 frees
        // it and stores the null the free returns. The cell callback draws the stats panel (which disables SELL) only while DS:542E is null (exe 0x6D1F0)
        // the buffer is a zero-filled allocation (farcalloc): a counterpart that is not a creature leaves it empty, so its cells name node 0 of it, item 0
        World.ItemHover.SecondaryGraph = (ushort)secondary < NoSecondary ? World.SecondaryCells.Graph : null;
        if ((ushort)secondary < NoSecondary)
        {
            Array.Clear(World.SecondaryCells.Graph);
            // orig: exe 0x6C407: DS:542A = the combat record of the counterpart's catalog index, before its kind is tested
            World.SecondaryCells.OwnerCombatant = World.Objects.Entry(secondary).Index;
        }
        World.SuspendScene();
        Open = CharacterScreen.Inventory;
        ModalLoopRunning = true;
        DetailsOpen = false;
        if ((ushort)secondary < NoSecondary)
        {
            if (World.Objects.Entry(secondary).Kind == ObjectKind.Combatant)
            {
                World.TextWait = true;
            }
            else
            {
                State.SecondaryOwner = NoSecondary;
            }
        }
        // orig: the four graph buffers are made anew by each open (sub_7536B): the recording shows the graphs of the members not shown empty, whatever an earlier screen built in them
        foreach (var graph in State.CharacterGraphs)
        {
            Array.Clear(graph);
        }
        PortraitTargetPending = false;
        State.ActiveRecordsSet = true;
        State.CellMapPresent = true;
        // orig: sub_76642(actor): the actor selected, its portraits drawn, the open container closed, its cells rebuilt and drawn (an item's icon
        // is set when its cell is drawn)
        World.Inventory.SelectActor(actor);
        RebuildCells(actor);
        if (State.SecondaryOwner < NoSecondary)
        {
            // orig: sub_7536B sets DS:542A to the secondary owner's combat record and numbers its items into the six cells (sub_8AE3A: the display numbers of its item records)
            var cells = World.SecondaryCells;
            cells.Renumber(cells.OwnerCombatant, State.SecondaryOwner);
            World.Inventory.DrawSecondaryItems();
        }
    }

    /// <summary>Closes the inventory: the dialog wait ends, the remembered actor and screen are set, the details close, the graphs and the window are freed.</summary>
    // orig: sub_75780 exe 0x6C5C0: DS:11B2 = 0, DS:4970 = actor, DS:4971 + 2 * actor = 2, sub_35742(0), the details closed (sub_53260), the cell map, the graphs and
    // the window freed, DS:4AF7 = 0, sub_52795, sub_2932F; no world resume
    public void CloseInventory()
    {
        if (Open != CharacterScreen.Inventory)
        {
            return;
        }
        World.TextWait = false;
        RememberedActor = Actor;
        RememberedScreen[Actor & 3] = RememberedScreenKind.Inventory;
        // orig: sub_75780 tests the window pointer DS:40DF, not the screen's own flag: the details a cell's right press opened (InventoryCellCallback, through
        // ItemUse.OpenDetails) close too. Native sweeps/screens/cr16-screen-inventory-containers-k2: no details window after the EXIT
        if (World.ItemUse.DetailsWindowHeld)
        {
            DetailsOpen = false;
            DetailsItem = -1;
            Operate(CloseDetailsAnswer ?? World.ItemUse.CloseDetails);
        }
        else
        {
            CloseDetails();
        }
        PortraitTargetPending = false;
        // orig: sub_75780 never writes DS:179C: the secondary owner stays as the opener left it (the regional replay's trade-close keeps 47)
        State.CellMapPresent = false;
        // orig: exe 0x6C606: DS:542E freed and set to the null the free returns
        World.ItemHover.SecondaryGraph = null;
        Open = CharacterScreen.None;
    }

    /// <summary>Closes the screen that is open (neither resumes the world).</summary>
    public void Close()
    {
        switch (Open)
        {
            case CharacterScreen.Statistics:
                CloseStatistics();
                break;
            case CharacterScreen.Inventory:
                CloseInventory();
                break;
        }
    }

    /// <summary>
    /// The EXIT control (0x2844): the screen closes and the world resumes: the input mode is set to 3 when an item is held, then the scene is restored; a
    /// pending portrait power is dropped.
    /// </summary>
    // orig: sub_758B1's exit branch (overlay offset 0xEFC): sub_75780, then sub_28197(3) when the held-item word DS:17A0 is not -1; the scene's resume is the
    // caller's sub_27CC9 (GameWorld.ResumeScene)
    // orig: the resume happens within the exit's dispatch: native sweeps/screens/cr16-screen-inventory-exit-held-s1 has DS:0BC9 1, the world enabled and the input
    // mode 3 right after the EXIT click, kept through the idle frames (the mode 3 stays because sub_29C89 finds the held item, WorldRequestHost.CursorOverrideActive);
    // cr16-screen-inventory-exit-s1 is the same exit with nothing held (mode 1). Both replay equal at every event
    public void Exit()
    {
        var held = State.HeldNode != -1;
        Close();
        if (held)
        {
            World.Engine.Input.Set(3);
        }
        World.ResumeScene();
    }

    /// <summary>The screen the world shows for an actor: its remembered one. 2 is the inventory, 1 the statistics; the spell screens are not ported.</summary>
    // orig: the world's HUD callback exe 0x1ACC9 (chunk 0x1ACF9: the action 0x40 reads DS:4971 + 2 * DS:4970) and sub_5F488 (overlay 153)
    // C: nothing calls it; the interface's GuiInterface.OpenRememberedScreen opens the kinds 3 and 4 (the spell, psionic and effect screens) as the original does
    public CharacterScreen Remembered(short actor) =>
        RememberedScreen[actor & 3] == RememberedScreenKind.Inventory ? CharacterScreen.Inventory : CharacterScreen.Statistics;

    /// <summary>Opens a screen for an actor from the world (the hot keys V and I, the Game Menu entries).</summary>
    /// <returns>false when the world is not in a state to open it (a dialog or another screen is open, or the actor is not a party member)</returns>
    // orig: the manual's hot keys (V: View Character, I: View Inventory); the open itself is sub_916D2 with the actor's records or sub_7536B(actor, 9999)
    // DIVERGENCE: the original's key table is in an overlay thunk (42FE:0020) that was not traced; the gate (a running scene, no open window) is the
    // rewrite's
    public bool OpenFromWorld(short actor, CharacterScreen screen)
    {
        if (!CanOpenFromWorld(actor))
        {
            return false;
        }
        Show(screen, actor);
        return true;
    }

    /// <summary>Whether the world is in a state to open a screen for an actor from a hot key (the gate of <see cref="OpenFromWorld"/>, for a host that opens the window itself).</summary>
    public bool CanOpenFromWorld(short actor) =>
        Open == CharacterScreen.None && World.SceneMode == 1 && !World.TextWait && actor is >= 0 and <= 3 && World.Objects.Entry(actor).Kind == ObjectKind.Combatant;

    /// <summary>Opens a screen for an actor.</summary>
    public void Show(CharacterScreen screen, short actor)
    {
        if (screen == CharacterScreen.Inventory)
        {
            OpenInventory(actor);
        }
        else
        {
            OpenStatistics(actor);
        }
    }

    /// <summary>
    /// Goes from the open screen to another for the same actor (the navigation buttons): the open screen closes, without resuming the world, and the other
    /// opens.
    /// </summary>
    /// <returns>false for a screen that is not ported (the spell, psionic and effect screens), which leaves the open one as it is</returns>
    // orig: sub_5F488 exe 0x54978 (overlay 153): sub_35742(0), the old window freed, sub_7BA9D, sub_29325, then the opener chosen by DS:4971 + 2 * actor
    public bool Switch(CharacterScreen target)
    {
        if (Open == CharacterScreen.None || target == CharacterScreen.None)
        {
            return false;
        }
        if (target == Open)
        {
            return true;
        }
        var actor = Actor;
        Close();
        Show(target, actor);
        return true;
    }

    /// <summary>Shows another party member on the open screen (a click on a portrait, or the keys 1 to 4).</summary>
    // orig: the statistics screen's portrait controls (sub_91A24 / sub_36BD7's redraw) and sub_758B1's portrait branch for the inventory
    // orig: the statistics callback sub_91A24 hands a member's portrait to the HUD's sub_79821 (4272:003E) with the message; it selects the member
    // (3931:025B) and the screen stays the statistics one, also when that member's remembered screen is the inventory: sub_916D2 is not entered again.
    // The rewrite reopens the statistics screen for the member, which leaves the same state: native sweeps/screens/cr16-screen-statistics-portrait-s1
    // (B's inventory, A's statistics, B's portrait) replays equal at every event
    public ScreenResult SelectMember(int member)
    {
        if (World.Objects.Entry(member).Kind != ObjectKind.Combatant)
        {
            // orig: sub_79821 exe 0x70B31 (overlay 176): a slot with no character (the record's +0x10 word 0) offers NEW, which opens the creation screen for the slot
            // (422E:003E, sub_6F48F); the offer and its menu ([InactiveCharacter], NEW / ADD / CANCEL) are the host's: the hook is CreationRequested
            if (Open == CharacterScreen.Statistics && CreationRequested is { } request)
            {
                request(member, false);
                return ScreenResult.Handled;
            }

            return ScreenResult.Ignored;
        }
        switch (Open)
        {
            case CharacterScreen.Statistics when member != Actor:
                CloseStatistics();
                OpenStatistics((short)member);
                return ScreenResult.Handled;
            case CharacterScreen.Inventory:
                return Portrait(member, 0);
            default:
                return ScreenResult.Ignored;
        }
    }

    // ---- the main window's controls

    /// <summary>A click on a navigation button: 0x283C the statistics, 0x2C28 the inventory, the others are not ported.</summary>
    public ScreenResult NavigationButton(int control) => control switch
    {
        StatisticsButton => Switch(CharacterScreen.Statistics) ? ScreenResult.Handled : ScreenResult.Ignored,
        InventoryButton => Switch(CharacterScreen.Inventory) ? ScreenResult.Handled : ScreenResult.Ignored,
        SpellsButton or PsionicsButton or EffectsButton => ScreenResult.NotPorted,
        _ => ScreenResult.Ignored,
    };

    /// <summary>
    /// The main callback of the inventory window for a control: the portraits, the exit button, and the inventory's own buttons. The cells go through
    /// <see cref="CellClick"/>.
    /// </summary>
    /// <param name="control">the control id (word 1 of the message)</param>
    /// <param name="action">the action word (2 of the message): <see cref="LeftClick"/> or <see cref="RightClick"/></param>
    /// <param name="modifier">the key modifier word (word 9)</param>
    // orig: sub_758B1 exe 0x6C6F1: the control table at overlay offset 0xF70 (0x2C24..0x2C27 the portraits, 0x2C28, 0x33F4 DROP, 0x33F6 SPLIT, 0x33F7 MORE,
    // 0x33F8 SELL), the exit 0x2844; an open item details window closes first (sub_92316) for the controls that are not the portraits
    public ScreenResult Control(int control, int action, int modifier)
    {
        if (Open != CharacterScreen.Inventory)
        {
            return ScreenResult.Ignored;
        }
        if (action is not (LeftClick or RightClick))
        {
            return ScreenResult.Ignored;
        }
        switch (control)
        {
            case ExitButton:
                Exit();
                return ScreenResult.Closed;
            case >= FirstPortrait and <= FirstPortrait + 3:
                return Portrait(control - FirstPortrait, modifier);
            case DropButton or SplitButton or MoreButton or SellButton:
                return CloseDetailsFirst(() => Button(control));
            case StatisticsButton or InventoryButton or SpellsButton or PsionicsButton or EffectsButton:
                return NavigationButton(control);
            default:
                return ScreenResult.Ignored;
        }
    }

    private ScreenResult CloseDetailsFirst(Func<ScreenResult> then)
    {
        CloseDetails();
        return then();
    }

    private ScreenResult Button(int control)
    {
        switch (control)
        {
            case SplitButton:
                return Split();
            case MoreButton:
                // orig: sub_758B1 overlay offset 0xEA9: DS:2ED0 (the page) + 1, sub_8AE3A (DS:542A, DS:179C) through 4300:002A and sub_8B01D through 4300:0025
                {
                    var cells = World.SecondaryCells;
                    cells.Page++;
                    cells.Renumber(cells.OwnerCombatant, State.SecondaryOwner);
                    cells.RedrawPanel();
                    return ScreenResult.Drawn;
                }
            case SellButton:
                // orig: sub_758B1 overlay offset 0xEC6: with an item held (sub_7BEE0) sub_8B630 through 4300:0020, else nothing
                if (World.ItemTrade.HasHeldItem)
                {
                    World.SecondaryCells.Sell();
                }
                return ScreenResult.Drawn;
            default:
                // orig: sub_758B1 overlay offset 0xE38 (DROP): with DS:17A0 -1 only the display exchange; else the held item onto the ground at the member's place
                // (4281:004D, sub_7C458, out of the scene), the arrow cursor sub_6C103(0x11771), the plain frames sub_76FE8 and sub_284FD(1), ending at the common
                // exit 0xF5C without a show of the window. Was "not ported" until 2026-12-18: DROP did nothing
                if (State.HeldNode != -1)
                {
                    World.ItemTrade.DropFromInventory(State.SelectedActor);
                    World.CellFrames.ResetFrames();
                }
                return ScreenResult.Drawn;
        }
    }

    /// <summary>
    /// A click on a portrait: with a power waiting for its target (and no modifier) the power is cast on that member and the item use finalizes; otherwise
    /// the member's inventory is shown.
    /// </summary>
    // orig: sub_758B1 exe 0x6C6F1 (overlay offset 0xB3B): DS:4AF7 clear, the cursor sub_6C103(0x11771), the dispatcher sub_7F9F5(actor, target, DS:4AF5, 6, 0, 0, 0, 0,
    // repeat, 1, 0) and sub_7ADE4(1); else the selected actor becomes the target's, DS:4971 + 2 * target = 2, and the cells are rebuilt
    // (overlay offset 0xC1E..0xC8F): with an item held (sub_7BEE0), another member whose character record (DS:1661 + 0x47 * member) word +0x10 is set and a modified
    // click (word 9 >= 8): 4281:0061 (sub_7C549, the member's free storage position) -1 shows DS:1837 (sub_5FCAE), else 4281:006B (sub_7C5F0) gives the item; when
    // nothing is held any more, the empty cursor (code_20A8, InventoryScreenDraw's)
    public ScreenResult Portrait(int member, int modifier)
    {
        if (PortraitTargetPending && modifier < PlainClickBelow)
        {
            PortraitTargetPending = false;
            var actor = Actor;
            World.Powers.Cast(new CastRequest(actor, member, PendingDescriptor, PortraitLevel, OverlayBase, OverlayBase, OverlayBase, OverlayBase, null, 1, 0));
            World.ItemUse.Finalize(1);
            return ScreenResult.Handled;
        }
        if (member == Actor && modifier < PlainClickBelow)
        {
            return ScreenResult.Ignored;
        }
        if (World.ItemTrade.HasHeldItem && member != Actor
            && CombatRecords.Word(World.CombatRecords.Character(member), CombatRecords.CharacterExternalId) != 0 && modifier >= PlainClickBelow)
        {
            if (World.Inventory.FreeStoragePosition(member) == -1)
            {
                World.Notice(OriginalText.Get(OriginalMessage.BackpackFull));
            }
            else
            {
                World.ItemTrade.GiveHeldToMember(member);
            }
            return ScreenResult.Handled;
        }
        if (World.Objects.Entry(member).Kind != ObjectKind.Combatant)
        {
            return ScreenResult.Ignored;
        }
        CloseDetails();
        RememberedScreen[member & 3] = RememberedScreenKind.Inventory;
        // orig: with no secondary owner (DS:179C 9999) the branch then calls the HUD's portrait handler 4272:003E (sub_79821), whose sub_79042 (HudText.SelectPortrait) releases the old
        // portrait, presses the member's, draws the window again and puts the member's name in the description line 0x2C06; the screen witness of
        // oracle/contracts/sweeps/screens/cr16-screen-screen-keys-x4 (the key 2 on the inventory) shows them
        if (World.Inventory.State.SecondaryOwner == InventoryState.NoSecondary && World.HudText.Window is not null)
        {
            World.HudText.SelectPortrait(FirstPortrait + member);
        }
        PortraitClickRunning = true;
        var result = Operate(() => World.Inventory.SelectActor((short)member));
        Cells.Build((short)member);
        PortraitClickRunning = false;
        return result;
    }

    /// <summary>The SPLIT button: with a held stackable item of more than one, it is split into the first free pack cell.</summary>
    // orig: sub_758B1 (overlay offset 0xD81): the held item (3B6A:0044) must be a valid template with flag +15 & 2 and quantity above 1, a free cell (the helper at
    // 0x3945) must exist, then the cells are rebuilt and the split is placed (sub_78885 through the cell helper 0x20EF(cell + 4))
    // DIVERGENCE: the order of the split and the placement inside the helper is sinv's (CharacterInventory.Split)
    public ScreenResult Split()
    {
        if (State.HeldNode == -1 || HeldItem() is not { } item || !IsStackable(item) || Cells.Quantity(item) <= 1)
        {
            return ScreenResult.Ignored;
        }
        return Operate(() =>
        {
            var position = World.Inventory.Split();
            RebuildCells(Actor);
            if (position != -1)
            {
                World.Inventory.Place(position + InventoryCells.FirstWorn);
                RebuildCells(Actor);
            }
        });
    }

    // ---- the cells

    /// <summary>
    /// A click on a cell. With an empty cursor a click picks up the cell's item; with an item held it is placed into an empty cell (after the validator), or
    /// exchanged with the cell's item; a right click opens the item's details.
    /// </summary>
    // orig: sub_77472 exe 0x6E2B2: cell = control - 0x2BD0 + 4; an empty map word (-1) with an empty cursor does nothing; the pick up is sub_77C9A, the validator
    // sub_78112 (message flag 1) gates a placement, the placement sub_77D5B, the exchange sub_77EBC; the currency items (external ids 1384..1389, 1399) a pick up or a
    // placement absorbs, and the use-with script (sub_13D0F) when the object flags have 0x20, are the item operations' (sinv, scontainer)
    // UNCERTAIN: the order of the branches inside sub_77472 beyond the oracle's description (STEP6_ORACLE "Inventory and character-screen operations")
    public ScreenResult CellClick(int control, int action, int modifier)
    {
        CellOperated = false;
        if (Open != CharacterScreen.Inventory || !InventoryCells.IsCellControl(control))
        {
            return ScreenResult.Ignored;
        }
        var cell = InventoryCells.CellOfControl(control);
        var item = Cells.ItemAt(cell);
        if (action == RightClick)
        {
            if (item < 0)
            {
                return ScreenResult.Ignored;
            }
            // DIVERGENCE: the details window is shown even while scontainer's opener (ItemUse.OpenDetails) is a stub, so that the item's information can be seen
            DetailsOpen = true;
            DetailsItem = item;
            return Operate(() => World.ItemUse.OpenDetails(item, 0, 0, DetailsUseFlag));
        }
        if (action != LeftClick)
        {
            return ScreenResult.Ignored;
        }
        if (State.HeldNode == -1)
        {
            if (item < 0)
            {
                return ScreenResult.Ignored;
            }
            return Operate(() =>
            {
                World.Inventory.Pickup(cell);
                RebuildCells(Actor);
                CellOperated = true;
            });
        }
        var held = HeldItem() ?? -1;
        return Operate(() =>
        {
            if (World.Inventory.Validate(held, cell, 1) == 0)
            {
                Message = "That item cannot go there.";
                return;
            }
            if (item < 0)
            {
                World.Inventory.Place(cell);
            }
            else
            {
                // orig: sub_77472 link 019B..01FB: the cell's item goes under the item scripts' scratch handle 3972:000C (kind byte 1, then the
                // pool index of the actor graph's node, 3B6A-relative +4) before anything else, and stays there after the exchange (native
                // screens/cr16-screen-inventory-cells-c1: catalog[0x20A] = item 21 from the exchange click on)
                World.Objects.SetEntry(World.ItemUse.ScratchHandle, ObjectKind.Item, item);
                // DIVERGENCE: with no secondary owner (DS:179C 9999) and flag 0x20 on the held object or the scratch handle (039D:08AA), link
                // 01FE..0308 runs the use-with script (sub_13D0F) instead; that branch is not reproduced here
                if (!MergeHeld(item))
                {
                    World.Inventory.Exchange(cell);
                }
            }
            RebuildCells(Actor);
            CellOperated = true;
        });
    }

    /// <summary>The held stack joins the cell's stack of the same item: the quantities add and the held graph is freed.</summary>
    // orig: sub_77472 link 030B..0457: same item id (word +0), both templates below 9999 with the template flag +15 & 2; the held quantity (word +2) is
    // added to the cell item's, the held graph freed (sub_2BD34 on DS:179E) and DS:17A0 set to -1; otherwise link 045A exchanges (sub_77EBC)
    private bool MergeHeld(int item)
    {
        if (HeldItem() is not { } held)
        {
            return false;
        }
        var records = new CombatRecords(World.Objects);
        var target = records.Item(item);
        if (CombatRecords.Word(target, CombatRecords.ItemId) != CombatRecords.Word(records.Item(held), CombatRecords.ItemId)
            || !IsStackable(item) || !IsStackable(held))
        {
            return false;
        }
        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(target[CombatRecords.ItemCount..],
            (short)(CombatRecords.Word(target, CombatRecords.ItemCount) + CombatRecords.Word(records.Item(held), CombatRecords.ItemCount)));
        World.Contents.Graphs.Free(State.HeldOwner);
        State.HeldNode = -1;
        return true;
    }

    /// <summary>
    /// The pointer on one of the statistics screen's three weapon lines (0x2BCF..0x2BD1): entering a line shows its weapon's name in the description line (or
    /// "no missile weapon" for the first line and "no weapon in hand" for the others when the line is empty), leaving it clears the description, and a click
    /// opens the weapon's details.
    /// </summary>
    /// <param name="control">The control.</param>
    /// <param name="action">The pointer action.</param>
    /// <param name="statistics">The statistics window's controls, whose rectangle of the line places the details window; none places it at (0, 0).</param>
    // orig: sub_91B15 exe 0x8A8D5: the line is control - 0x2BCF (0..2, else nothing); word 2 of 2 (the pointer enters) gives sub_7914D(the main window, 0x2C06,
    // the name record D_9CE6[line] of the name pool, or DS:33AA for line 0 and DS:3398 for the others when it is -1); 4 (it leaves) the text DS:32A3; 32 / 128
    // reads the line's rectangle in the statistics window 40DE:0000 (sub_3B0F1), holds the display (DS:0BB8), closes any open details (sub_92316) and opens
    // the details of D_9CEC[line] (sub_91FC0: the item, the rectangle's left and top, 1) when it is not -1, then the display exchange sub_284FD(1)
    // (checked by the generated-input differential, contracts/differential/callbacks-v1; it found the details opened at (0, 0) and the leave text taken as empty)
    // The hover part was missing until 2026-11-21 (the source map said the host shows it; no host did)
    // DIVERGENCE: the display hold and exchange are the host's (GuiInteraction); the screen guard stands for the callback being the statistics window's only
    public ScreenResult StatisticsItem(int control, int action, GuiControls? statistics = null)
    {
        var index = control - FirstItemControl;
        if (Open != CharacterScreen.Statistics || index is < 0 or >= ItemControls)
        {
            return ScreenResult.Ignored;
        }
        if (action is GuiPointerAction.Enter or GuiPointerAction.Leave)
        {
            World.Inventory.Presentation.Message(action == GuiPointerAction.Enter ? StatisticsLineText(index) : InterfaceData.Text(StatisticsLeaveText));
            return ScreenResult.Ignored;
        }
        if (action is not (LeftClick or RightClick))
        {
            return ScreenResult.Ignored;
        }
        var corner = default(GuiRectangle);
        statistics?.GetRectangle(control, out corner);
        CloseDetails();
        if (StatisticsItems[index] == -1)
        {
            return ScreenResult.Ignored;
        }
        DetailsOpen = true;
        DetailsItem = StatisticsItems[index];
        return Operate(() => (OpenDetailsAnswer ?? World.ItemUse.OpenDetails)(StatisticsItems[index], corner.Left, corner.Top, 1));
    }

    // the details' close and open StatisticsItem makes, answered at the boundary by the generated-input differential (contracts/differential/callbacks-v1);
    // null: ItemUse.CloseDetails and ItemUse.OpenDetails
    internal Action? CloseDetailsAnswer { get; set; }

    internal Action<int, int, int, int>? OpenDetailsAnswer { get; set; }

    private PartsData InterfaceData => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    // the description of a statistics weapon line: the name the line drawer stored for it (StatisticsHover.Texts, a record of the name pool), or the
    // original's text for an empty line (DS:33AA for the missile line 0, DS:3398 for the hand lines)
    private string StatisticsLineText(int line)
    {
        var name = World.StatisticsHover.Texts[line];
        if (name != StatisticsHover.Empty)
        {
            return GameText.CString(new CombatRecords(World.Objects).Name(name));
        }
        return InterfaceData.Text(line == 0 ? NoMissileWeaponText : NoWeaponInHandText);
    }

    // the text the description line shows when the pointer leaves a weapon line (DS:32A3)
    private const int StatisticsLeaveText = 0x32A3;
    private const int NoMissileWeaponText = 0x33AA;
    private const int NoWeaponInHandText = 0x3398;

    /// <summary>The item the cursor holds (the pool index of the held graph's first item), or null.</summary>
    // orig: the held graph 3B6A:0040: the first row's pool index at +4 (3B6A:0044)
    public int? HeldItem() =>
        State.HeldNode == -1 ? null : System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(State.HeldGraph.AsSpan(4));

    private bool IsStackable(int item)
    {
        var records = new CombatRecords(World.Objects);
        var template = (ushort)CombatRecords.Word(records.Item(item), CombatRecords.ItemType);
        return template < ObjectStore.NoObject && (records.Template(template)[CombatRecords.TypeFlags2] & ItemTemplateFlags.Quantity) != 0;
    }

    private void RebuildCells(short actor)
    {
        Cells.Build(actor);
    }

    // the operations of sinv and scontainer are stubs until their parts land: a stub's NotImplementedException is reported as "not ported"
    private ScreenResult Operate(Action action)
    {
        try
        {
            action();
            return ScreenResult.Handled;
        }
        catch (NotImplementedException x)
        {
            Notice = x.Message;
            return ScreenResult.NotPorted;
        }
    }

    /// <summary>Closes the item details window when it is open.</summary>
    // orig: sub_92316 exe 0x8B236 / sub_53260
    public void CloseDetails()
    {
        if (!DetailsOpen)
        {
            return;
        }
        DetailsOpen = false;
        DetailsItem = -1;
        Operate(CloseDetailsAnswer ?? World.ItemUse.CloseDetails);
    }
}
