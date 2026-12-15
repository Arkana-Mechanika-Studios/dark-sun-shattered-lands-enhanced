using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Presentation.Gui.Inventory;
using DarkSun.Presentation.Gui.Interface.Screens;

namespace DarkSun.Presentation.Gui.Interface;

// The composition of the party controls the interface opens: the spell and effect screens, the common callbacks, the popup menus, the command bar, the quick spell window and the action menu.
public sealed partial class GuiInterface
{
    /// <summary>The value of the user field of the command bar's list buttons: the exe offset of the hover callback (CommandBarWindow.Hover).</summary>
    // orig: the far pointer 420D:0034 the opener stores with sub_3B1F6 in the controls 0x27D9..0x27E3 and 0x27E5..0x27EB
    public const uint BarListButton = 0x61CBD;

    /// <summary>The user field of the effect screen's list buttons: sub_86AB7 exe 0x7EC97 (EffectScreen.ButtonCallback).</summary>
    public const uint EffectListButton = 0x7EC97;

    private const int MenuX = 0x5C, MenuY = 0x47;

    private SpellScreenOpener? _spellOpener;
    private EffectScreenOpener? _effectOpener;
    private ActionMenu? _actionMenu;
    private QuickSpellWindow? _quickSpells;
    private PopupWindows? _popups;
    private CommandBarServices? _barServices;
    private SpellScreenMessage? _spellMessage;
    private MessageWindow? _messages;
    private GuiOptionsScreen? _options;
    private GuiRosterScreen? _roster;
    private GuiClassScreen? _classes;
    private GuiPickerScreens? _pickers;

    /// <summary>The interface's common callbacks (sub_79E43, sub_79821, sub_7929B).</summary>
    public HudCallbacks Hud { get; private set; } = null!;

    /// <summary>The button menu popup the callbacks run.</summary>
    public ButtonMenu Buttons { get; private set; } = null!;

    /// <summary>
    /// The free memory the button menu's popup opener asks for (in bytes), or null for the host's own answer, which is plenty. Under 0x2D20 bytes the popup takes its smaller window
    /// (WIND 14001), under 0x840 the original's fatal exit.
    /// </summary>
    // orig: sub_115E5 (the far heap left less a paragraph, rounded down to paragraphs), asked twice by sub_5F6F0 (ButtonMenu.OpenPopup); the host has no DOS heap (replaced.csv),
    // so a replay that recorded a low-memory answer sets it here (the recorder (not published) FREE_MEMORY)
    public Func<uint>? PopupFreeMemory { get; set; }

    /// <summary>
    /// The services the party screens' openers take: the stack's, with the party mode word the interface holds and a cursor selection that ends the display hold of the opener that is running.
    /// </summary>
    // orig: every opener ends with sub_6C103(0x11771) (the default cursor) and sub_284BD(1); the Core's openers call SelectCursor at that point, so the release that follows it is made there
    // (the modal ones, the quick spell window and the button menu, run their loop after it)
    public ScreenOpenServices Services { get; private set; } = null!;

    /// <summary>The window of the spell and psionic screen, or null.</summary>
    public GuiOpenWindow? SpellWindow => _spellOpener?.GuiWindow;

    /// <summary>The window of the effect screen, or null.</summary>
    public GuiOpenWindow? EffectWindow => _effectOpener?.GuiWindow;

    /// <summary>The window of the options screen, or null.</summary>
    public GuiOpenWindow? OptionsWindow => _options?.GuiWindow;

    /// <summary>The window of the roster, or null.</summary>
    public GuiOpenWindow? RosterWindow => _roster?.GuiWindow;

    /// <summary>The options screen.</summary>
    public GuiOptionsScreen Options => _options ?? throw new InvalidOperationException("The options screen is not composed.");

    /// <summary>The window of the object action menu, or null.</summary>
    public GuiOpenWindow? ActionWindow => _world.ActionWindow.Window is null ? null : _actionMenu?.GuiWindow;

    /// <summary>The window of the quick spell window, or null.</summary>
    public GuiOpenWindow? QuickSpellsWindow => _popups?.GameMenu;

    private void ComposeServices()
    {
        var stack = _stack;
        Services = stack.Screens with
        {
            // a window an opener makes is the one that has the keyboard, as the newest window is the active one in the original (sub_6BCD2 makes the window the active one)
            OpenWindow = (template, x, y, callback) =>
            {
                var window = stack.OpenWindow(template, x, y, callback);
                if (window is not null)
                {
                    stack.KeyTarget.Window = window;
                }
                return window;
            },
            PartyMode = () => Panels.PartyMode,
            SelectCursor = (resource, kind) =>
            {
                stack.CursorImages.Select(resource, kind);
                if (Hold.Count != 0)
                {
                    Hold.Release(true);
                }
            },
        };
    }

    // the popup of the button menu is built at its place with the menu's own callback, which answers the hotkeys and the escape key the modal wait polls (the original registers it with sub_79C49)
    // orig: sub_5F861 (sub_6BC5D at DS:4941 / DS:493F, then sub_79C49 with the menu callback sub_5FB98, which GuiModal.Run polls the keys through)
    private int PlacePopup(GuiOpenWindow? window, int x, int y)
    {
        var result = _stack.Opener.Place(window, x, y);
        if (result == 0)
        {
            GuiWindowCallbacks.SetMessageCallback(window, _world.PopupMenu.Callback);
        }
        return result;
    }

    // the popup windows and the button menu the callbacks and the command bar run
    private void ComposeMenus()
    {
        var stack = _stack;
        _popups = new PopupWindows(_world, stack.Manager, stack.Dispatcher, stack.Display, stack.SetInputMode);
        var popups = _popups;
        stack.ScreenWindowChanged = window => popups.ActiveScreenWindow = window;
        Buttons = new ButtonMenu(new ButtonMenuServices(_world, _popups, _world.PopupMenu, stack.Manager, stack.Services, stack.Dispatcher, stack.Input, _host.Modal ?? stack.MessageSource,
            stack.Resources, PlacePopup, (resource, kind) => stack.CursorImages.Select(resource, kind), PartyPresentation, stack.SetInputMode,
            () => PopupFreeMemory?.Invoke() ?? uint.MaxValue));
        // orig: the party overlays call sub_5F861 (ButtonMenu.Run) at (0x5C, 0x47) with cancel allowed for the class window's element, the pickers' exit and the secondary owner's offer
        _world.ButtonMenuHost = (title, options) => Buttons.Run(MenuX, MenuY, title, 1, [.. options.Take(3), .. Enumerable.Repeat<string?>(null, Math.Max(0, 3 - options.Count))]);
        _world.PlacedButtonMenuHost = (x, y, title, options) => Buttons.Run(x, y, title, 1, [.. options.Take(3), .. Enumerable.Repeat<string?>(null, Math.Max(0, 3 - options.Count))]);
        _messages = new MessageWindow(_world, Services, _popups, Poll) { Hold = Hold.Hold, Release = () => Hold.Release(true) };
    }

    // the interface's common callbacks over the screens of the stack and the host's screens
    private void ComposeHud()
    {
        var world = _world;
        var stack = _stack;
        var actions = _actions;
        Action flush = () => stack.Input.FlushInput();
        var @do = new HudActions(
            slot => Hold.Around(() => _spellOpener!.Open(slot)), slot => Hold.Around(() => _effectOpener!.Open(slot)), OpenClasses,
            slot => actions.CreateCharacter?.Invoke(slot), slot => actions.EditCharacter?.Invoke(slot), OpenRoster, RosterComplete, RemoveMember, OpenCommandBar, flag => actions.Title?.Invoke(flag), () => actions.SaveGame?.Invoke(), () => actions.LoadGame?.Invoke(),
            OpenOptions, () => actions.Stop?.Invoke(), ForceLevels, slot => Highlight.Update(slot), FreeMemory,
            () => (stack.Cursor.MouseX, stack.Cursor.MouseY), message => CharacterScreens.StatisticsMessage(message), message => _spellMessage!.Message(message), message => world.EffectScreen.Message(message, Hud, flush),
            message => CharacterScreens.InventoryMessage(message));
        Hud = new HudCallbacks(world, new HudServices(Services, () => stack.Windows.Active, (x, y, title, cancel, labels) => Buttons.Run(x, y, title, cancel, labels), Audio, world.Engine.Music, _sound,
            @do));
        CharacterScreens.Hud = Hud;
    }

    // sub_8F535 and sub_866C7 with the handlers their windows are given: the message callbacks (4319:003E and 42D6:002F), the screens' draw (4319:0052 and 42D6:0043) after the controls, the window
    // background (4272:00A2) before them, and the list buttons' handles (4319:0043 and 42D6:0034)
    private void ComposeScreens()
    {
        var kit = _stack.Inventory;
        var world = _world;
        var pieces = kit.Pieces;
        var panel = new PartyPanel(world, new PortraitBox(pieces));
        var services = Services;
        world.EffectScreen.Dispatcher = _stack.Dispatcher;
        var effectDraw = new EffectScreenDraw(world, panel, kit.DrawPicture);
        kit.Handles.Register(EffectListButton, message => world.EffectScreen.ButtonCallback(Words(message)));
        _effectOpener = new EffectScreenOpener(world.EffectScreen, services, new ScreenHandles(
            message => world.EffectScreen.Message(message, Hud, () => _stack.Input.FlushInput()),
            window => effectDraw.Draw(kit.Canvas(window)),
            window => pieces.DrawWindowBackground(window.X, window.Y),
            EffectListButton));
        _options = new GuiOptionsScreen(_stack, world, services, Audio, _sound, () => Hud, OpenCommandBar);
        _pickers = new GuiPickerScreens(_stack, world, services, Poll);
        if (_host.Characters is { } characters)
        {
            _roster = new GuiRosterScreen(_stack, world, characters, (x, y, title, cancel, labels) => Buttons.Run(x, y, title, cancel, labels), () => OpenRememberedScreen(world.Screens.RememberedActor));
            _classes = new GuiClassScreen(_stack, world, characters, services, Poll, slot => Hold.Around(() => _spellOpener!.Open(slot)), slot => Hold.Around(() => _effectOpener!.Open(slot)),
                slot => OpenCharacterScreen(CharacterScreen.Statistics, slot), slot => OpenCharacterScreen(CharacterScreen.Inventory, slot));
        }
        var spellDraw = new SpellScreenDraw(world, panel, kit.DrawPicture);
        var listButton = new SpellListButton(world, services, () => _spellOpener?.GuiWindow);
        kit.Handles.Register(SpellListButton.Handle, listButton.Message);
        _spellMessage = new SpellScreenMessage(world, services, () => _spellOpener?.GuiWindow, Hud);
        _spellOpener = new SpellScreenOpener(world, services, new ScreenHandles(
            _spellMessage.Message,
            window => spellDraw.Draw(kit.Canvas(window)),
            window => pieces.DrawWindowBackground(window.X, window.Y),
            SpellListButton.Handle));
    }

    // the command bar, the quick spell window and the action menu
    private void ComposePopups()
    {
        var world = _world;
        var stack = _stack;
        var kit = stack.Inventory;
        kit.Handles.Register(BarListButton, world.CommandBar.Hover);
        _barServices = new CommandBarServices(Services,
            new ScreenHandles(message => world.CommandBar.Message(message, _barServices!), _ => 0, shown => kit.Pieces.DrawWindowFrame(shown.X, shown.Y), BarListButton),
            (_, number, both) => Frame.Draw(Page, (short)number, (short)both), (x, y, title, cancel, labels) => Buttons.Run(x, y, title, cancel, labels), (message, closer) => Hud.Main(message, closer),
            slot => Hold.Around(() => _spellOpener!.Open(slot)), slot => Hold.Around(() => _effectOpener!.Open(slot)), OpenOptions, () => _actions.LoadGame?.Invoke(),
            () => _actions.SaveGame?.Invoke(), () => _actions.Stop?.Invoke(), slot => Highlight.Update(slot));
        _quickSpells = new QuickSpellWindow(world, Services, _popups!, Poll, _spellOpener!);
        kit.Handles.Register(QuickSpellWindow.Handle, _quickSpells.Callback);
        var windowPictures = new WindowPictures(world, kit.Pieces);
        var details = new ItemDetailsPanel(world, new GuiItemDetailsHost(kit, world)) { Pieces = kit.Pieces };
        var look = new CreatureLook(world, new SliderBar(kit.Resources, kit.Bars));
        _actionMenu = new ActionMenu(world, new ActionMenuServices(Services, _host.ObjectFlags ?? (handle => 0), _host.Look ?? ((_, _) => { }), _host.Talk ?? ((_, _) => { }),
            _host.CenterOn ?? ((_, _) => { }), window => windowPictures.DrawActionFirst(window.X, window.Y), window => windowPictures.DrawActionSecond(window.X, window.Y),
            (canvas, handle) => look.Draw(canvas, handle), (canvas, item) => details.DrawPanel(canvas, item)));
        kit.Handles.Register(ActionMenu.Handle, _actionMenu.Message);
        // orig: sub_691AF exe 0x5F26F closes the window it holds with sub_6BC8F (window, 1) (GuiManager.CloseWindow): the window leaves the stack and the display shows what was under it
        world.ActionWindow.Closed = _ =>
        {
            if (_actionMenu.GuiWindow is { } gui)
            {
                stack.Manager.CloseWindow(gui);
            }
        };
    }

    /// <summary>
    /// Opens the command bar over the scene with its callbacks: the hold, the opener (sub_6B757) and the display exchange. A bar that is up already is left alone.
    /// </summary>
    // orig: sub_6B757 exe 0x61AF7 (the native service the hud frame was captured after), with the display hold of the opener around it
    // DIVERGENCE: the original opens a second bar if asked twice; the host's key and click go through the same call, and one bar at a time is what the player sees
    public void OpenCommandBar()
    {
        if (_world.CommandBar.IsOpen)
        {
            return;
        }
        Hold.Around(() => _world.CommandBar.Open(_barServices ?? throw new InvalidOperationException("The command bar is not composed.")));
        _stack.Display.Present();
    }

    /// <summary>Opens the spell and psionic screen of a party slot with the display hold of the openers around it (the command bar's SPELL button, the portrait menu).</summary>
    /// <param name="slot">the party slot</param>
    // orig: sub_8F535 (exe 0x88015) with the display hold of the openers around it
    public void OpenSpellScreen(short slot) => Hold.Around(() => _spellOpener!.Open(slot));

    /// <summary>Opens the options window with the display hold of the openers around it (the P key, the command bar's OPTIONS button); the host's own options screen replaces it when it gives one.</summary>
    // orig: sub_870F0 (far 42DB:0048 from the callbacks that name it)
    public void OpenOptions()
    {
        if (_actions.Options is { } host)
        {
            host();
            return;
        }
        Hold.Around(() => Options.Open());
    }

    /// <summary>The roster of saved characters, or null when the host gave no character file.</summary>
    public GuiRosterScreen? Roster => _roster;

    /// <summary>The class selection window of the party, or null when the host gave no character rules.</summary>
    public GuiClassScreen? Classes => _classes;

    /// <summary>The spell and power pickers the party's gaining of levels runs.</summary>
    public GuiPickerScreens Pickers => _pickers ?? throw new InvalidOperationException("The pickers are not composed.");

    /// <summary>Opens the roster to add a character to a party slot (the portrait menu's ADD and NEW with a complete roster); the host's own roster replaces it when it gives one.</summary>
    /// <param name="slot">the party slot</param>
    // orig: sub_5E7C7 (far 41AE:0020) with the display hold of the openers around it
    public void OpenRoster(int slot)
    {
        if (_actions.AddFromRoster is { } host)
        {
            host(slot);
        }
        else if (_roster is { } roster)
        {
            Hold.Around(() => roster.Open(slot));
        }
    }

    /// <summary>Opens the class selection of a party member.</summary>
    /// <param name="slot">the party slot</param>
    // orig: sub_8DE77 (far 430A:0039) with the display hold of the openers around it
    public void OpenClasses(short slot)
    {
        if (_actions.Classes is { } host)
        {
            host(slot);
        }
        else if (_classes is { } classes)
        {
            Hold.Around(() => classes.Open(slot));
        }
    }

    // the roster is complete: every one of its nineteen places holds a character (no file: not complete, so a new character is offered)
    private bool RosterComplete() => _actions.RosterComplete?.Invoke() ?? _roster?.Complete() ?? false;

    // the selected member leaves the party (the roster's file keeps the character)
    private void RemoveMember()
    {
        if (_actions.RemoveMember is { } host)
        {
            host();
        }
        else
        {
            _roster?.Removal.Remove(false);
        }
    }

    // the testing key that gives every member a level (needs the creation tables)
    private void ForceLevels()
    {
        if (_actions.ForceLevels is { } host)
        {
            host();
        }
        else if (_world.CreationData is not null)
        {
            _world.LevelUp.ForceLevels();
        }
    }

    /// <summary>Holds the display for a drawing that must not show the cursor: the cursor is taken off the page (the host's <c>IRequestHost.AnimateView</c> and the other callers of the lock).</summary>
    // orig: sub_2849C exe 0x1D89C
    public void HoldDisplay() => Hold.Hold();

    /// <summary>Lets the display go: the exchange is made and the cursor drawn again (the host's <c>IRequestHost.ReleaseView</c>).</summary>
    // orig: sub_284FD(1) exe 0x1D8FD then sub_284BD(0) exe 0x1D8BD, as the world's ReleaseView names them
    // DIVERGENCE: a release with nothing held (a presentation that never took the hold: the effect trail, which is not drawn here) makes the exchange but does not draw the cursor again, which
    // would draw it over itself on the one page
    public void ReleaseDisplay()
    {
        _stack.Display.Enabled = 1;
        _stack.Display.Present();
        if (Hold.Count != 0)
        {
            Hold.Release(false);
        }
    }

    /// <summary>
    /// Puts a message up in the message window over the scene and returns when the player has dismissed it (the world's notices, the power messages): the stack's window 0x2905 with the message
    /// frame, the line on its description control and the scene suspended while it is up.
    /// </summary>
    /// <param name="text">the message</param>
    // orig: sub_5FCAE exe 0x5536E (MessageWindow.Show)
    public void Message(string text) => _messages!.Show(text);

    /// <summary>Puts up the message whose text is at an offset of the executable's data segment (the power messages' <c>Message(int)</c>).</summary>
    /// <param name="offset">the data segment offset of the text</param>
    // orig: sub_5FCAE (the far pointer DS:offset)
    public void Message(int offset) => Message(_world.InterfaceData?.Text(offset) ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables)."));

    /// <summary>Shows the one-shot busy line with the text at an offset of the executable's data segment (nothing without the interface data).</summary>
    /// <param name="offset">the data segment offset of the text</param>
    // orig: sub_60B17 (BusyLine.Show) with a far pointer into DGROUP, as the region change sub_729F7 calls it with DS:14B3
    public void ShowBusyLine(int offset)
    {
        if (_world.InterfaceData?.Text(offset) is { } text)
        {
            new BusyLine(_world, Services, _popups!).Show(text);
        }
    }

    /// <summary>Opens the quick spell window of a party member and runs it until it is closed.</summary>
    /// <param name="member">the party slot</param>
    // orig: sub_5FFBC exe 0x5567C
    public void OpenQuickSpells(int member) => Hold.Around(() => _quickSpells!.Open(member));

    /// <summary>Opens the object action menu for an object at a position (the click on an object of the scene).</summary>
    /// <param name="handle">the object handle</param>
    /// <param name="x">the window's left edge</param>
    /// <param name="y">the window's top edge</param>
    // orig: sub_68C10 exe 0x5ECD0
    public void OpenActionMenu(int handle, int x, int y) => Hold.Around(() => _actionMenu!.Open(handle, x, y));

    /// <summary>Opens a character screen for a party member with the display hold of the openers around it.</summary>
    /// <param name="screen">the inventory or the statistics screen</param>
    /// <param name="actor">the party slot</param>
    // orig: sub_7536B exe 0x6C1AB and sub_916D2 exe 0x8A492
    public void OpenCharacterScreen(CharacterScreen screen, short actor) => Hold.Around(() => CharacterScreens.Open(screen, actor));

    // the modal wait of the popup windows: the host's message source when it has one (it pumps its events), else the stack's poll
    private int Poll(GuiOpenWindow? filter, out GuiMessage message)
    {
        if (_host.Modal is { } source)
        {
            message = source.Next();
            return 0;
        }
        return _stack.Poll.Poll(filter, out message);
    }

    // the free memory the memory key shows: what the runtime has not taken
    private static long FreeMemory() => Math.Max(0, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes - GC.GetTotalMemory(false));

    private static short[] Words(GuiMessage message) => [.. message.ToArray().Select(word => (short)word)];
}
