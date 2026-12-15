using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Presentation.Gui.Inventory;

/// <summary>
/// The openers of the character screens on the GUI stack: the character inventory (window 0x34BC) and the statistics screen (window 0x2CEC). A host calls <see cref="OpenInventory"/>,
/// <see cref="OpenStatistics"/> or <see cref="Open"/> and lets the stack's loop run; the windows' draw hooks, the controls' handles, the button states and the header labels are set here
/// as the original's openers set them, and the screens' state is the world's <see cref="CharacterScreens"/>.
/// </summary>
// orig: sub_7536B exe 0x6C1AB (the inventory opener: the window 0x34BC at (0, 0) with the callback sub_758B1, the before-controls hook sub_74F40 and the after-controls hook sub_74F5C,
// the help handle on the strip 0x2BC0 and sub_758B1's on 0x3390, the cells 0x2BD0..0x2BE9 with the handle sub_75F08 and the mask 0x10066, the states of 0x2C2C / 0x2C29 / 0x33F4 (1 unless
// the scene is suspended) and 0x2C28 (4), the help line as the idle callback, with a secondary owner the controls 0x2BEA..0x2BEF with the handle of sub_8A8E0 and the states 1 of 0x2C2C,
// 0x283C, 0x2C29, 0x2C2A and 0x2C2B; sub_364D8, sub_284FD(1)) and sub_916D2 exe 0x8A492 (the statistics opener: the colour word DS:326E = 0x2F, the backdrop sub_70E80(0x4E3C at (0x2F, 0)), the
// input mode 4, the window 0x2CEC at (0, 9) with the callback sub_91A24, the help handle on the strip and the scene buttons, the after-controls hook sub_910B0 and the before-controls
// hook sub_7BE28, the states of 0x2C2B / 0x2C29 / 0x2C2A (0), 0x283C (4), 0x2C37 / 0x2C38 (1) and their empty labels, the items' controls 0x2BCF..0x2BD1 with the handle sub_91B15 and the
// mask 0x10066); the closers are sub_75780 exe 0x6C5C0 and sub_9199B exe 0x8A75B; tests: GuiCharacterScreensTests
// DIVERGENCE: the allocations of the graph buffers and the cell map, the hold counter and the display release (sub_284BD) are the state object's or the host's; the held-item cursor chunks
// of the inventory opener (code_20A8 / code_1FA9) are what InventoryScreenDraw's cursor does; a window message that changes the screen (a navigation button, a portrait on the statistics
// screen, EXIT) is followed by the window change the original's callbacks make (sub_5F488), which this class performs after the callback returns
public sealed class GuiCharacterScreens
{
    /// <summary>The window of the character inventory.</summary>
    public const int InventoryTemplate = 0x34BC;

    /// <summary>The window of the statistics screen.</summary>
    public const int StatisticsTemplate = 0x2CEC;

    /// <summary>The y of the statistics window.</summary>
    public const int StatisticsTop = 9;

    /// <summary>The user field of the controls the help line handles: sub_78B2D exe 0x6FE3D (HudHelp.Callback).</summary>
    public const uint HelpHandle = 0x6FE3D;

    // the handles of the controls' user fields: the exe offsets of the routines (see GuiHandleTable)
    private const uint InventoryButtonsHandle = ContainerPanels.CharacterCellHandler;
    private const uint CellHandle = ContainerPanels.ContainerCellHandler;
    private const uint SecondaryCellHandle = 0x82F20;
    private const uint StatisticsItemHandle = 0x8A8D5;

    private const int CellFirst = 0x2BD0;
    private const int CellLast = 0x2BE9;
    private const int SecondaryFirst = 0x2BEA;
    private const int SecondaryLast = 0x2BEF;
    private const int StatisticsItemFirst = 0x2BCF;
    private const int StatisticsItemLast = 0x2BD1;
    private const int CellMask = 0x10066;
    private const int StripControl = 0x2BC0;
    private const int ButtonsControl = 0x3390;
    private const int FirstSceneButton = 0x27E5;
    private const int LastSceneButton = 0x27EB;
    private const int InputMode = Interface.Screens.GuiRosterScreen.InputMode;
    private const int SceneSuspended = 2;
    private const int StatisticsText = 0x2F;
    private const int StatisticsBackdrop = 0x4E3C;
    private const int StatisticsBackdropX = 0x2F;
    private const int ModifierWord = 9;

    private readonly GuiStack _stack;
    private readonly GameWorld _world;
    private readonly CreationTables _tables;
    private readonly GuiInventoryPresentation _presentation;
    private readonly GuiItemUse _itemUse;
    private GuiCharacterScreen _kind;
    /// <summary>The interface's common callbacks, the party strip's among them (set when the interface is composed).</summary>
    public IHudCallbacks? Hud { get; set; }

    /// <summary>
    /// The portrait callback of the statistics screen where no interface is composed (the title's Create Characters), made when first asked, or null; with <see cref="Hud"/> set it is not
    /// asked. Only the portraits' right clicks reach it: the title's keys and the strip stay the host's.
    /// </summary>
    // orig: sub_91A24 exe 0x8A7E4 sends the four portraits to 4272:003E (sub_79821) at the title as in the world: the overlay's callbacks are there whether or not a scene ran
    public Func<IHudCallbacks?>? TitlePortraits { get; set; }
    private InventoryCellCallback? _cells;
    private ContainerPanels? _panels;

    /// <summary>The openers over a stack and a world; the world's inventory is given the stack's presentation.</summary>
    /// <param name="stack">the GUI stack, made with the executable's data (<see cref="GuiStackOptions.Parts"/>)</param>
    /// <param name="world">the world whose screens open</param>
    /// <param name="tables">the executable's character creation tables (the statistics screen's experience line and scratch character)</param>
    /// <param name="objects">the object archives of the loaded game (SEGOBJEX.GFF, then the region's) when the stack was made without them: the kit is then given the world's interface data and these</param>
    public GuiCharacterScreens(GuiStack stack, GameWorld world, CreationTables tables, IReadOnlyList<DarkSun.Content.Gff.GffArchive>? objects = null)
    {
        _stack = stack ?? throw new ArgumentNullException(nameof(stack));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _tables = tables ?? throw new ArgumentNullException(nameof(tables));
        if (objects is not null || stack.Inventory.Parts is null)
        {
            stack.Inventory.UseGameData(world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables)."), objects ?? stack.Inventory.Objects);
        }
        // the world's screens install themselves as the inventory's presentation when first used; touch them first so that the stack's presentation is the one that stays
        // the party screens' lower row presses the selected member 3781:0369 (spell and effect openers through the stack's ScreenOpenServices.ModeButton)
        stack.SelectedMember = () => world.Registers.SelectedActor;
        _ = world.Screens;
        _presentation = new GuiInventoryPresentation(stack.Inventory, world);
        world.Inventory.Presentation = _presentation;
        _itemUse = new GuiItemUse(this, stack, world, _presentation);
        world.ItemUse.Presentation = _itemUse;
        world.ItemUse.Screens = _itemUse;
        var handles = stack.Inventory.Handles;
        handles.Register(HelpHandle, message => world.HudHelp.Callback(Words(message)));
        handles.Register(InventoryButtonsHandle, InventoryMessage);
        handles.Register(CellHandle, message => _cells?.Message(message) ?? 0);
        handles.Register(SecondaryCellHandle, message => world.SecondaryCells.CellEvent(message));
        handles.Register(StatisticsItemHandle, StatisticsItem);
        _ = stack.Inventory.Details(world);
    }

    /// <summary>The window of the screen that is open, or null.</summary>
    public GuiOpenWindow? Window { get; private set; }

    /// <summary>Which screen the window shows.</summary>
    public CharacterScreen Screen => Window is null ? CharacterScreen.None : _kind == GuiCharacterScreen.Inventory ? CharacterScreen.Inventory : CharacterScreen.Statistics;

    /// <summary>The six-cell container's window, or null.</summary>
    public GuiOpenWindow? ContainerWindow => _itemUse.Container;

    /// <summary>The item description or the item details window over the screen are open.</summary>
    public bool OverlayOpen => _itemUse.Description is not null || _itemUse.Details is not null;

    /// <summary>Closes the window over the screen: the item description first, then the item details.</summary>
    /// <returns>whether one was open</returns>
    public bool CloseOverlay()
    {
        if (_itemUse.Description is not null)
        {
            _itemUse.CloseDescription();
            return true;
        }
        if (_itemUse.Details is not null)
        {
            _world.Screens.CloseDetails();
            _world.ItemUse.CloseDetails();
            _itemUse.CloseDetailsWindow();
            return true;
        }
        return false;
    }

    /// <summary>Opens a screen for an actor (the hot keys of the world, the Game Menu entries).</summary>
    public GuiOpenWindow Open(CharacterScreen screen, short actor, short secondary = InventoryState.NoSecondary) =>
        screen == CharacterScreen.Inventory ? OpenInventory(actor, secondary) : OpenStatistics(actor);

    /// <summary>Opens a screen for an actor from the world's hot key when the world is in a state for it (<see cref="CharacterScreens.CanOpenFromWorld"/>).</summary>
    /// <returns>false when the world cannot open it now</returns>
    // orig: the manual's hot keys (V, I); the open itself is sub_916D2 / sub_7536B
    public bool OpenFromWorld(CharacterScreen screen, short actor)
    {
        if (!_world.Screens.CanOpenFromWorld(actor))
        {
            return false;
        }
        Open(screen, actor);
        return true;
    }

    /// <summary>
    /// Builds the window of the screen the world's state says is open when none is built (the state was opened by the rules, as the title's Create does), without opening the state again.
    /// </summary>
    /// <returns>whether a window was built</returns>
    public bool Adopt()
    {
        var screens = _world.Screens;
        if (Window is not null || screens.Open == CharacterScreen.None)
        {
            return false;
        }
        if (screens.Open == CharacterScreen.Inventory)
        {
            BuildInventory(screens.Actor, _world.Inventory.State.SecondaryOwner, false);
        }
        else
        {
            BuildStatistics(screens.Actor, false);
        }
        return true;
    }

    /// <summary>Builds the open screen's window again from the world's state (the character changed under it).</summary>
    public void Refresh()
    {
        CloseWindow();
        Adopt();
    }

    /// <summary>
    /// A control pressed as the window's message path takes it (a host's hot key standing for the control): the callback of the open window runs and the window change it calls for follows.
    /// </summary>
    /// <param name="control">the control id (a portrait, a navigation button or EXIT)</param>
    /// <param name="action">the click's action word (<see cref="CharacterScreens.LeftClick"/> or <see cref="CharacterScreens.RightClick"/>)</param>
    // orig: sub_758B1 exe 0x6C6F1 (the inventory's callback) and sub_91A24 exe 0x8A7E4 (the statistics')
    // orig: both callbacks take keys as type-6 messages (native sweeps/screens/cr16-screen-screen-keys-s1): the statistics screen's go to its own callback here
    // (StatisticsMessage: V nothing, the others the HUD's main callback). DIVERGENCE: on the inventory Escape, 1 to 4 and V are the host's (CharacterScreensHost.Key presses
    // the control here; the other keys InventoryKey); recorded equal for 2 (a portrait), V (the statistics) and Escape (the exit) on the inventory; 1, 3, 4 and I there are not recorded
    public void Press(int control, int action = CharacterScreens.LeftClick)
    {
        if (Window is null)
        {
            return;
        }
        var message = GuiMessage.Of(GuiEvent.Control, control, action, 2, 14, 0, 0, 0, 0, 0);
        if (_kind == GuiCharacterScreen.Inventory)
        {
            InventoryMessage(message);
        }
        else if (control == CharacterScreens.ExitButton)
        {
            StatisticsMessage(message);
        }
        else
        {
            StatisticsMessage(message);
        }
    }

    /// <summary>
    /// Opens the character inventory of a party member with an optional secondary owner (9999 for none): the state, the window with its hooks, handles and button states, and the first
    /// draw of the whole screen.
    /// </summary>
    /// <param name="actor">the party slot</param>
    /// <param name="secondary">the object handle of the secondary owner, or 9999</param>
    /// <returns>the window</returns>
    // orig: sub_7536B exe 0x6C1AB (see the class): 3931:025B and the records, the scene suspended, the input mode 4, the window, the hooks, the handles, the cells' handle and mask, sub_76642
    // (selects the actor: portraits, rebuild, cells), the secondary owner's six cells, the states, sub_364D8 (the window shows: the background, the controls, the screen draw), sub_284FD(1)
    public GuiOpenWindow OpenInventory(short actor, short secondary = InventoryState.NoSecondary)
    {
        CloseWindow();
        return BuildInventory(actor, secondary, true);
    }

    /// <summary>The creation whose scratch records the statistics draw loads (the host's creation window's); null: the screen keeps a creation of its own.</summary>
    public Func<CharacterCreation?>? CreationSource { get; set; }

    /// <summary>Opens the statistics screen of a party member: the state, the window with its hooks, handles and button states, and the first draw.</summary>
    /// <param name="actor">the party slot</param>
    /// <returns>the window</returns>
    // orig: sub_916D2 exe 0x8A492 (see the class)
    public GuiOpenWindow OpenStatistics(short actor)
    {
        CloseWindow();
        return BuildStatistics(actor, true);
    }

    /// <summary>Closes the open screen's window and its state, without resuming the world.</summary>
    // orig: sub_75780 exe 0x6C5C0 and sub_9199B exe 0x8A75B (the state: CharacterScreens.Close), the window freed
    public void Close()
    {
        _world.Screens.Close();
        CloseWindow();
    }

    private GuiOpenWindow BuildInventory(short actor, short secondary, bool openState)
    {
        var kit = _stack.Inventory;
        var world = _world;
        _stack.SetInputMode(InputMode);
        var window = _stack.OpenWindow(InventoryTemplate, 0, 0, InventoryMessage) ?? throw new InvalidOperationException("The inventory window could not be opened.");
        (Window, _kind) = (window, GuiCharacterScreen.Inventory);
        _stack.ScreenWindowChanged?.Invoke(window);
        var canvas = kit.Canvas(window);
        var controls = canvas.Controls;
        var pieces = kit.Pieces;
        var resources = kit.Resources;
        var money = new MoneyBar(world, resources);
        world.HudText.Window = canvas;
        world.SecondaryCells.Window = controls;
        world.SecondaryCells.Money = money;
        var panels = _panels = new ContainerPanels(world, pieces) { Window = controls };
        var portraits = new PartyPortraits(world, pieces) { Window = controls };
        _presentation.Window = canvas;
        _presentation.Portraits = portraits;
        var stats = new InventoryStatsPanel(world, pieces);
        var draw = new InventoryScreenDraw(world, new InventoryScreenParts(resources, money, stats, portraits, panels, new PortraitBox(pieces), () => world.Registers.SelectedActor,
            (resource, kind) => _stack.CursorImages.Select(resource, kind)));
        var background = new WindowPictures(world, pieces);
        window.BeforeControlsCallback = _ => background.DrawScreenBackground();
        window.AfterControlsCallback = shown => draw.Draw(kit.Canvas(shown));
        _cells = new InventoryCellCallback(world, new CellCallbackServices(_stack.Manager, _stack.Display, () => _stack.Windows.Active, () => Window is null ? null : canvas,
            (resource, kind) => _stack.CursorImages.Select(resource, kind), _stack.SetInputMode, panel => stats.Draw(panel), cell => panels.Open(cell)));
        controls.SetUserData(StripControl, HelpHandle);
        controls.SetUserData(ButtonsControl, InventoryButtonsHandle);
        for (var control = CellFirst; control <= CellLast; control++)
        {
            GuiControls.SetControlData(controls, control, CellHandle, CellMask);
        }
        if (openState)
        {
            world.Screens.OpenInventory(actor, secondary);
        }
        if (world.SceneMode != SceneSuspended)
        {
            foreach (var control in new[] { 0x2C2C, 0x2C29, 0x33F4 })
            {
                controls.SetState(control, GuiButtonState.Disable);
            }
        }
        controls.SetState(CharacterScreens.InventoryButton, GuiButtonState.Press);
        _stack.Dispatcher.SetIdleCallback(message => world.HudHelp.Callback(Words(message)));
        // orig: sub_7536B exe 0x6C462: the six cells' handler and the disabled buttons follow the counterpart argument below 0x270F, also one that is not a creature
        // (whose DS:179C the opener sets back to 0x270F before)
        if ((ushort)secondary < InventoryState.NoSecondary)
        {
            for (var control = SecondaryFirst; control <= SecondaryLast; control++)
            {
                GuiControls.SetControlData(controls, control, SecondaryCellHandle, CellMask);
            }
            foreach (var control in new[] { 0x2C2C, CharacterScreens.StatisticsButton, 0x2C29, 0x2C2A, 0x2C2B })
            {
                controls.SetState(control, GuiButtonState.Disable);
            }
        }
        world.Screens.PortraitTargetPending = false;
        Show(window);
        return window;
    }

    private GuiOpenWindow BuildStatistics(short actor, bool openState)
    {
        var kit = _stack.Inventory;
        var world = _world;
        if (openState)
        {
            world.Screens.OpenStatistics(actor);
        }
        kit.Colours.Text = StatisticsText;
        kit.DrawPicture(StatisticsBackdrop, 0, StatisticsBackdropX, 0);
        _stack.SetInputMode(InputMode);
        var window = _stack.OpenWindow(StatisticsTemplate, 0, StatisticsTop, StatisticsMessage) ?? throw new InvalidOperationException("The statistics window could not be opened.");
        (Window, _kind) = (window, GuiCharacterScreen.Statistics);
        _stack.ScreenWindowChanged?.Invoke(window);
        var canvas = kit.Canvas(window);
        var controls = canvas.Controls;
        var pieces = kit.Pieces;
        world.HudText.Window = canvas;
        _presentation.Window = null;
        // the inventory's portrait strip belongs to the inventory window; a draw request on the statistics screen must not paint it (it is the closed window's)
        _presentation.Portraits = null;
        controls.SetUserData(StripControl, HelpHandle);
        for (var control = world.SceneMode == SceneSuspended ? FirstSceneButton : FirstSceneButton + 1; control <= LastSceneButton; control++)
        {
            controls.SetUserData(control, HelpHandle);
        }
        // orig: the statistics draw loads the member into the creation's one scratch (sub_70948 into 38D4:0048), the same records the creation window works on
        var creation = CreationSource?.Invoke() ?? new CharacterCreation(world, _tables);
        // the lower row's pressed button is the selected member 3781:0369 (World.Registers.SelectedActor; sweeps/fights/gpl154-ai-x4 shows member 3's pressed on its statistics screen)
        var draw = new StatisticsDraw(world, new StatisticsDrawParts(new PartyPanel(world, new PortraitBox(pieces)), new StatisticsLines(world, pieces) { Window = canvas },
            new SheetClasses(world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).")), new DamageLine(world),
            new ExperienceLine(_tables) { ModeSource = () => world.Mode }, creation.LoadScratch, () => creation.Scratch, () => world.Registers.SelectedActor, kit.DrawPicture));
        window.AfterControlsCallback = shown => draw.Draw(kit.Canvas(shown));
        window.BeforeControlsCallback = shown => pieces.DrawWindowBackground(shown.X, shown.Y);
        foreach (var (control, state) in new[] { (0x2C2B, 0), (0x2C29, 0), (0x2C2A, 0), (CharacterScreens.StatisticsButton, GuiButtonState.Press), (0x2C37, GuiButtonState.Disable), (0x2C38, GuiButtonState.Disable) })
        {
            controls.SetState(control, state);
        }
        canvas.SetControlText(0x2C37, string.Empty);
        canvas.SetControlText(0x2C38, string.Empty);
        if (world.SceneMode != SceneSuspended)
        {
            controls.SetState(0x2C2C, GuiButtonState.Disable);
            controls.SetState(0x2C29, GuiButtonState.Disable);
        }
        for (var control = StatisticsItemFirst; control <= StatisticsItemLast; control++)
        {
            GuiControls.SetControlData(controls, control, StatisticsItemHandle, CellMask);
        }
        _stack.Dispatcher.SetIdleCallback(message => world.HudHelp.Callback(Words(message)));
        Show(window);
        // orig: sub_916D2 ends with sub_284FD(1), sub_6C103(0x11771) (the arrow: the window opener chose the wait cursor) and sub_284BD(1); the screen witness of
        // oracle/contracts/sweeps/screens/cr16-screen-statistics-portrait-x4 shows the arrow on the statistics screen
        _stack.CursorImages.Select(GuiCursorResource.Default, 1);
        return window;
    }

    private void CloseWindow()
    {
        _itemUse.CloseDescription();
        _itemUse.CloseDetailsWindow();
        if (_itemUse.Container is not null)
        {
            _world.Containers.Close();
            _itemUse.CloseContainerWindow();
        }
        if (Window is { } window)
        {
            var inventory = _kind == GuiCharacterScreen.Inventory;
            Window = null;
            // orig: sub_75780 and sub_9199B both call sub_35742(0): the help line's idle callback goes with the screen. Kept, it ran on the next pointer move after a later
            // close of the command bar had cleared DS:11A4 (a fight after the statistics screen closed: GitHub issue #10)
            _stack.Dispatcher.SetIdleCallback(null);
            _stack.ScreenWindowChanged?.Invoke(null);
            _presentation.Window = null;
            _presentation.Portraits = null;
            _stack.Inventory.Colours.Text = InterfaceColours.InitialText;
            _stack.Manager.CloseWindow(window);
            if (inventory && SceneRepaint is { } repaint)
            {
                // orig: sub_75780 closes the inventory with sub_52149(window, 1), i.e. sub_6BC8F(window, 1): the hide sub_367C6 first, whose RepaintRegion draws again the windows
                // under it, among them the scene's full-screen window (WIND 3001, the world and the interface), then the close sub_368F1. The rewrite's scene window is not on the
                // manager's list (GuiInterface), so the host draws the scene there. The screen witness of oracle/contracts/sweeps/screens/cr16-screen-statistics-keys-x4
                // shows the world around the statistics screen opened from the inventory
                _stack.WithoutCursor(repaint);
            }
        }
    }

    /// <summary>Draws the scene (the world and the interface) on the stack's page where a closed screen was; none: nothing (the scene window of a host that has one).</summary>
    public Action? SceneRepaint { get; set; }

    // sub_364D8 (the window shows: background, controls, the screen's draw) and the display exchange sub_284FD(1)
    // DIVERGENCE: drawn with the cursor off the page (GuiStack.WithoutCursor): the screen's paint hooks draw under the cursor and choose its picture (InventoryScreenDraw), and on the one page the
    // nested erase would put back the pixels saved before the screen was drawn. The screen witness of oracle/contracts/sweeps/screens/cr16-screen-inventory-exit-x3 shows the
    // inventory's own pixels around the pointer in the opening frame
    private void Show(GuiOpenWindow window)
    {
        _stack.Display.Enabled = 1;
        _stack.WithoutCursor(() => _stack.Manager.ShowWindow(window));
        _stack.Display.Present();
    }

    // sub_758B1: the portraits, the exit button, the inventory's own buttons and the navigation buttons
    public int InventoryMessage(GuiMessage message)
    {
        if (message[0] == GuiEvent.Key)
        {
            InventoryKey(message);
            return 0;
        }
        if (message[0] == GuiEvent.Control && Hud is { } hud && !InventoryOwnControl(message.ControlId))
        {
            // orig: sub_758B1 exe 0x6C6F1, the control case: an open details window closes first (sub_92316, for a control other than 0), then a control that is not in the
            // table at overlay offset 0xF70 (the four portraits, 0x2C28, 0x33F4, 0x33F6, 0x33F7, 0x33F8) goes to the party strip's callback 4272:0043 (sub_7929B, HudCallbacks.Strip)
            // with the inventory's closer 4265:0048 (sub_75780): the SPELLS and EFFECTS buttons, the PARTY button that brings up the command bar, the leader row, the
            // computer-control toggles and the name box. The rewrite had them reach the rules, which ignore them (GitHub issue #12: the bottom buttons did nothing)
            // DIVERGENCE: the EXIT 0x2844 and the statistics button 0x283C, which reach the strip too, stay with the rules (CharacterScreens.Control: the exit's held-item
            // input mode and the screen switch), recorded equal (cr16-screen-inventory-exit-s1, cr16-screen-screen-keys-s1)
            _world.Screens.CloseDetails();
            hud.Strip(message, CloseInventoryScreen);
            // a screen the strip opened through the rules gets its window here
            Adopt();
            return 0;
        }
        var plainPortrait = message.ControlId is >= CharacterScreens.FirstPortrait and <= CharacterScreens.FirstPortrait + 3 && message[ModifierWord] < SpellScreenMessage.PlainClickBelow
            && _world.Inventory.State.SecondaryOwner == InventoryState.NoSecondary && _world.HudText.Window is not null;
        var result = _world.Screens.Control(message.ControlId, ButtonAction(message), message[ModifierWord]);
        Follow(result);
        if (plainPortrait && result == ScreenResult.Handled && _world.Screens.Open == CharacterScreen.Inventory && Window is not null)
        {
            // orig: sub_758B1's portrait branch: the HUD's sub_79821 drew the window (sub_79042: sub_364D8) and then put the member's name in the description line 0x2C06, which stays:
            // the window is shown again (sub_364D8) only for a click with word 9 >= 8. The rewrite shows the window again after every handled control (Follow), which paints over the line
            // DIVERGENCE: the line is drawn again after that show (its sum DS:5435 forgotten first) instead of the show being left out; the screen witness of
            // oracle/contracts/sweeps/screens/cr16-screen-screen-keys-x4 (the key 2 on the inventory) shows the name there
            _world.HudText.DescriptionSum = 0;
            _world.HudText.DescribeMember(_world.Inventory.State.SelectedActor);
        }
        return 0;
    }

    // the keys sub_758B1 passes on while a secondary owner's cells are up (the table at overlay offset 0xF94, all to the HUD's main callback)
    private static readonly int[] SecondaryOwnerKeys =
        [BiosKey.Escape, BiosKey.One, BiosKey.One + 0x0101, BiosKey.One + 0x0202, BiosKey.Four, BiosKey.UpperS, BiosKey.LowerS, BiosKey.AltX, BiosKey.ControlC, BiosKey.F3];

    // sub_758B1's key case (type 6)
    // orig: sub_758B1 exe 0x6C6F1, the jump table at overlay offset 0xFBC (type 6 at 0x99A): i or I does nothing; an open details window (40DF:0000) is closed (sub_92316) and the key
    // goes no further; with no secondary owner (DS:179C 0x270F) the key goes by value to the HUD's main callback 4272:0020 (sub_79E43, HudCallbacks.Main) with the inventory's closer
    // 4265:0048 (sub_75780); with one, only the ten keys of the table at 0xF94 go there (Escape then also runs the exit's tail at 0xEFC when 3B6A:003C is set). The rewrite left the
    // keys to the host, which knew only 1 to 4, V and Escape (GitHub issue #12: Tab, the F-keys and the other letters did nothing on the inventory)
    // DIVERGENCE: Escape, 1 to 4 and V stay the host's presses (CharacterScreensHost.Key: the item description, the container window and the exit's held-item input mode),
    // recorded equal (cr16-screen-screen-keys-s1, cr16-screen-inventory-exit-s1); at the title (no interface composed) the keys stay the host's too
    private void InventoryKey(GuiMessage message)
    {
        var key = message.KeyWord;
        if (Hud is not { } keys || HostInventoryKey(key) || ((key | 0x20) & 0xFF) == 'i')
        {
            return;
        }
        if (_itemUse.Details is not null)
        {
            _world.Screens.CloseDetails();
            _world.ItemUse.CloseDetails();
            _itemUse.CloseDetailsWindow();
            return;
        }
        if (_world.Inventory.State.SecondaryOwner != InventoryState.NoSecondary && Array.IndexOf(SecondaryOwnerKeys, key) < 0)
        {
            return;
        }
        keys.Main(message, CloseInventoryScreen);
        // a letter's screen is opened by the rules (as sub_916D2 or sub_7536B is called): its window is built here
        Adopt();
    }

    /// <summary>Whether a key on the inventory is one the host presses as a control (Escape, 1 to 4, V) rather than the window's key case.</summary>
    public static bool HostInventoryKey(int key) =>
        key == BiosKey.Escape || (key & 0xFF) is >= '1' and <= '4' or 'v' or 'V';

    // the controls sub_758B1 handles itself (the table at overlay offset 0xF70) and the two the rules keep (see InventoryMessage); 0 is no control
    private static bool InventoryOwnControl(int control) =>
        control is 0 or (>= CharacterScreens.FirstPortrait and <= CharacterScreens.FirstPortrait + 3) or CharacterScreens.InventoryButton or CharacterScreens.DropButton
            or CharacterScreens.SplitButton or CharacterScreens.MoreButton or CharacterScreens.SellButton or CharacterScreens.ExitButton or CharacterScreens.StatisticsButton
            or ButtonsControl or (>= CellFirst and <= CellLast) or (>= SecondaryFirst and <= SecondaryLast);

    // the statistics screen's closer 431F:002A (sub_9199B): the screen's state and its window
    private void CloseStatisticsScreen()
    {
        _world.Screens.CloseStatistics();
        CloseWindow();
    }

    // the inventory's closer 4265:0048 (sub_75780): the screen's state and its window
    private void CloseInventoryScreen()
    {
        _world.Screens.CloseInventory();
        CloseWindow();
    }

    // the action word of a button's activation: the poll's word 2 is the check state of a toggle button (0 or 1), not an action, so an activation is the left click the Core's rules take
    // DIVERGENCE: the Core's rules read the action from word 2 as the cells' notifications give it (0x20, 0x80); a button's message from the poll carries none
    private static int ButtonAction(GuiMessage message) => message[2] is CharacterScreens.LeftClick or CharacterScreens.RightClick ? message[2] : CharacterScreens.LeftClick;

    // sub_91A24: the close message; the portraits and the navigation buttons switch the screen
    public int StatisticsMessage(GuiMessage message)
    {
        if (message[0] == GuiEvent.Close || (message[0] == GuiEvent.Control && message.ControlId == CharacterScreens.ExitButton))
        {
            // the close message (word 0 = 1) is sub_91A24's own and clears the dialog word DS:11DA; the exit control reaches sub_7929B's case 0x2844 instead, which leaves it set
            // (recorded-session stage 3 shows DS:11DA still 1 after the click on the exit button)
            int answer;
            if (message[0] == GuiEvent.Close)
            {
                answer = _world.Screens.StatisticsCallback(GuiMessage.CloseRequest().ToArray());
            }
            else
            {
                _world.Screens.CloseStatistics();
                answer = -1;
            }
            CloseWindow();
            if (message[0] == GuiEvent.Control)
            {
                ReviveMembers();
            }
            _world.ResumeScene();
            return answer;
        }
        if (message[0] == GuiEvent.Key && Hud is { } keys)
        {
            // orig: sub_91A24 exe 0x8A7E4, type 6: a key other than v or V goes by value to the HUD's main callback 4272:0020 (sub_79E43, HudCallbacks.Main) with the
            // window's closer 431F:002A; v does nothing. Native sweeps/screens/cr16-screen-statistics-key-e-s1: E closes the screen and leaves the scene
            // suspended (the effect screen's letter), cr16-screen-screen-keys-s1: 1 becomes the portrait control 0x2C24 and I opens the inventory
            if (((message.KeyWord | 0x20) & 0xFF) != 'v')
            {
                keys.Main(message, CloseStatisticsScreen);
                // a letter's screen is opened by the rules (CharacterScreens.OpenInventory, as sub_7536B is called): its window is built here
                Adopt();
            }
            return 0;
        }
        var control = message.ControlId;
        if (control is >= CharacterScreens.FirstPortrait and <= CharacterScreens.FirstPortrait + 3)
        {
            var member = control - CharacterScreens.FirstPortrait;
            var empty = _world.Objects.Entry(member).Kind != Core.Objects.ObjectKind.Combatant;
            var right = message[ModifierWord] >= SpellScreenMessage.PlainClickBelow;
            var hud = empty ? Hud : null;
            if (right)
            {
                hud ??= Hud ?? TitlePortraits?.Invoke();
            }
            if (hud is not null)
            {
                // orig: the statistics screen's portraits go to 4272:003E (sub_79821, HudCallbacks.Portrait): an empty slot's right click offers NEW, ADD and CANCEL ([InactiveCharacter]),
                // a member's NAME or EDIT, REMOVE and CLASSES or CANCEL, and an answer that opens another screen closes this one first
                // DIVERGENCE: a member's left click stays the rewrite's reopen of the screen for the member (below), and at the title (no interface composed) an empty slot's left click
                // opens the creation (CharacterScreens.SelectMember's CreationRequested) where the original only selects the portrait. A member's right click shows the member first
                // (the reopen), so the menu's selection (HudText.SelectPortrait) finds it selected
                if (!empty && member != _world.Screens.Actor)
                {
                    Follow(_world.Screens.SelectMember(member));
                }
                hud.Portrait(message, CloseStatisticsScreen);
            }
            else
            {
                var shown = _world.Screens.Actor;
                Follow(_world.Screens.SelectMember(member));
                if (member != shown && _world.Screens.Open == CharacterScreen.Statistics)
                {
                    // orig: sub_79821's sub_79042 (HudText.SelectPortrait) ends with the member's name in the description line 0x2C06 and the display exchanged; the rewrite's reopen of the
                    // statistics screen for the member (CharacterScreens.SelectMember) draws the window, so only that tail is left. The screen witness of
                    // oracle/contracts/sweeps/screens/cr16-screen-statistics-portrait-x4 shows the name there after B's portrait
                    _world.HudText.DescribeMember((short)member);
                }
            }
        }
        else if (control is CharacterScreens.StatisticsButton or CharacterScreens.InventoryButton)
        {
            Follow(_world.Screens.NavigationButton(control));
        }
        else if (message[0] == GuiEvent.Control && Hud is { } hud)
        {
            // orig: sub_91A24 exe 0x8A7E4: a control message that is not one of the four portraits (the jump table at overlay offset 0xA30) goes to the party strip's callback 4272:0043 (sub_7929B
            // exe 0x705AB) with the statistics window's closer: the computer-control toggles 0x2C31..0x2C34 set or clear bit 0x20 of the combat byte +0x21 there. The closer
            // 431F:002A is the whole close sub_9199B (the screen's state and its window): the window alone left the rules' screen open, so the host built the statistics
            // window again over the command bar or the spell or effect screen the strip had opened (GitHub issue #12: the PARTY, SPELLS and EFFECTS buttons)
            hud.Strip(message, CloseStatisticsScreen);
            // the strip's screen buttons open their screen through the rules (CharacterScreens.OpenInventory or OpenStatistics, as sub_7536B and sub_916D2 are called): its window is built here
            Adopt();
        }
        return 0;
    }

    // the status of a member that is there (a template word) but is not in condition (0) is put back to 1
    // orig: the exit buttons' loop of sub_7929B exe 0x705AB (case 0x2844), which the statistics callback sub_91A24 reaches for the exit control (HudCallbacks.ReviveMembers)
    private void ReviveMembers()
    {
        var records = _world.CombatRecords;
        for (var member = 0; member < 4; member++)
        {
            var combat = records.Combatant(member);
            if (CombatRecords.Word(combat, 6) != 0 && (sbyte)combat[0x1C] == 0)
            {
                combat[0x1C] = 1;
            }
        }
    }

    // sub_91B15: a click on one of the statistics screen's three item controls
    private int StatisticsItem(GuiMessage message)
    {
        _world.Screens.StatisticsItem(message.ControlId, message[2], Window?.Controls);
        return 0;
    }

    // the window a state change calls for: the screen closed (the exit), another screen or another member (sub_5F488: the old window freed, the opener of the new screen), or the
    // same screen drawn again. The state is already the new screen's (CharacterScreens.Switch and SelectMember opened it), so the window is built without the state's opening
    private void Follow(ScreenResult result)
    {
        var screens = _world.Screens;
        if (screens.Open == CharacterScreen.None)
        {
            CloseWindow();
        }
        else if (result == ScreenResult.Handled)
        {
            var same = Screen == screens.Open && Window is not null;
            if (same && screens.Open == CharacterScreen.Inventory)
            {
                // drawn with the cursor off the page, as Show
                _stack.WithoutCursor(() => _stack.Manager.ShowWindow(Window!));
                return;
            }
            CloseWindow();
            if (screens.Open == CharacterScreen.Inventory)
            {
                BuildInventory(screens.Actor, _world.Inventory.State.SecondaryOwner, false);
            }
            else
            {
                BuildStatistics(screens.Actor, false);
            }
        }
    }

    private static short[] Words(GuiMessage message) => [.. message.ToArray().Select(word => (short)word)];

    private enum GuiCharacterScreen : byte
    {
        Inventory,
        Statistics,
    }
}
