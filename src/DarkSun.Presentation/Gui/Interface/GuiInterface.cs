using DarkSun.Core.Audio;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Presentation.Gui.Inventory;

namespace DarkSun.Presentation.Gui.Interface;

/// <summary>
/// The in-game interface of a running game on the GUI stack: the interface frame and the party panels drawn over the world, the name plate, the hover highlight, the command bar, the quick
/// spell window, the object action menu, the spell and effect screens the party controls open, the combat bubbles, and the display hold the openers take. A host draws the world on the
/// stack's page, calls <see cref="Draw"/> over it, gives the messages it polls to <see cref="Handle"/> first and calls <see cref="Tick"/> in its idle pass.
/// </summary>
// orig: the scene's interface as the main loop reaches it: the panels sub_2956E (InterfaceFrame), sub_2994A / sub_299CD / sub_29BBA / sub_295F1 (InterfacePanels), sub_29908 (InterfacePanelDraw),
// sub_2962B (NamePlate), sub_28D26 (HoverHighlight) with sub_299CD / sub_29908 as its redraw (HoverRedraw); the command bar sub_6B757 exe 0x61AF7 (open) and sub_6B2B0 exe 0x61650 (message) with
// the common callbacks sub_79E43 / sub_79821 / sub_7929B (HudCallbacks); the quick spell window sub_5FFBC exe 0x5567C; the action menu sub_68C10 exe 0x5ECD0 / sub_691F7 exe 0x5F2B7; the spell
// screen sub_8F535 exe 0x88015 and the effect screen sub_866C7 exe 0x7E8A7; the combat bubbles sub_8A13E / sub_8A603; the display hold sub_2849C / sub_284BD (GuiDisplayHold); tests: GuiInterfaceTests
// DIVERGENCE: the original draws the panels and the party screens onto two pages with the scene redraw; the stack draws everything on its one page, so <see cref="Draw"/> puts the panels over the
// page each frame (the background under them is saved first, so the hover redraw can put it back) and repaints the interface windows that are open. The scene window the plate and the
// bubbles write into (the far pointer 38BB:0000) is a window of the stack's canvas kind that is not on the window list (it holds no controls and takes no input)
public sealed partial class GuiInterface
{
    /// <summary>The page the panels and the plate are drawn on: the stack's one page (the original's surface 1 is its screen).</summary>
    public const short Page = 0;

    /// <summary>The key words the scene's main callback does something for (the table of sub_79E43); other keys are the host's.</summary>
    private static readonly HashSet<int> HandledKeys =
    [
        // Escape, Alt-X, Control-C and F3
        BiosKey.Escape, BiosKey.AltX, BiosKey.ControlC, BiosKey.F3,
        // the digits 1 to 4
        BiosKey.One, BiosKey.Two, BiosKey.Three, BiosKey.Four,
        // space, the equals sign and tab
        BiosKey.Space, BiosKey.EqualsSign, BiosKey.Tab,
        // the letter pairs, upper and lower case
        BiosKey.UpperQ, BiosKey.LowerQ, BiosKey.UpperW, BiosKey.LowerW, BiosKey.UpperT, BiosKey.LowerT, BiosKey.UpperA, BiosKey.LowerA, BiosKey.UpperS, BiosKey.LowerS,
        BiosKey.UpperG, BiosKey.LowerG, BiosKey.UpperH, BiosKey.LowerH, BiosKey.UpperM, BiosKey.LowerM,
        // the other function keys and the question mark
        BiosKey.F1, BiosKey.F2, BiosKey.F4, BiosKey.F5, BiosKey.F6, BiosKey.Question,
    ];

    private const string LetterKeys = "cuvieop";

    private readonly GuiStack _stack;
    private readonly GameWorld _world;
    private readonly GuiArt _art;
    private readonly Func<GuiCharacterScreens> _screensOf;
    private readonly GuiInterfaceHost _host;
    private readonly GuiInterfaceActions _actions;
    private readonly GuiInterfaceWindows _windows;
    private readonly SoundEngine _sound;

    /// <summary>The interface over a stack and a world.</summary>
    /// <param name="stack">the GUI stack, made with the executable's data</param>
    /// <param name="world">the world whose party and scene the interface works on</param>
    /// <param name="art">RESOURCE.GFF's pictures (the frame, the plate and the bubbles) over the player's game</param>
    /// <param name="screens">the character screens of the stack, whose message callbacks the common callbacks forward to</param>
    /// <param name="host">what the host gives the interface</param>
    public GuiInterface(GuiStack stack, GameWorld world, GuiArt art, GuiCharacterScreens screens, GuiInterfaceHost host)
        : this(stack, world, art, ScreensOf(screens), host)
    {
    }

    /// <summary>The interface over a stack and a world whose character screens may be made again (a host that makes them per region).</summary>
    /// <param name="stack">the GUI stack, made with the executable's data</param>
    /// <param name="world">the world whose party and scene the interface works on</param>
    /// <param name="art">RESOURCE.GFF's pictures (the frame, the plate and the bubbles) over the player's game</param>
    /// <param name="screens">the character screens of the stack as they are now; asked each time a callback forwards a message to them</param>
    /// <param name="host">what the host gives the interface</param>
    public GuiInterface(GuiStack stack, GameWorld world, GuiArt art, Func<GuiCharacterScreens> screens, GuiInterfaceHost host)
    {
        _stack = stack ?? throw new ArgumentNullException(nameof(stack));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _art = art ?? throw new ArgumentNullException(nameof(art));
        _screensOf = screens ?? throw new ArgumentNullException(nameof(screens));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _actions = host.Actions ?? new GuiInterfaceActions();
        _ = world.Screens;
        Hold = new GuiDisplayHold<GuiBitmap>(stack.Cursor);
        Frame = new InterfaceFrame(stack.Canvases, art);
        Panels = new InterfacePanels(stack.Surfaces, stack.Canvases)
        {
            // the saved views under the frame panel (29 x 17) and the plate (101 x 35), kept for the hover redraw
            FrameBackground = (short)stack.Surfaces.Create(0, 0, 28, 16),
            PlateBackground = (short)stack.Surfaces.Create(0, 0, 100, 34),
            // the party mode word is the world's mode register (save block 43), so a loaded game, the title and the combat start set it for the panels too
            PartyModeSource = () => world.Registers.Mode,
        };
        // orig: region_open_scene sub_277F3 exe 0x1CBF3 (exe 0x1CC7C): with no scene open (DS:0BC9 = 0) it opens WIND 3001 at (0, 0) with the callback 1587:0B6E through the stub
        // sub_5214E (the window opener sub_6BCD2) into 38BB:0000, the window the plate and the bubbles write into; the window's definition is the scene window's (its full-screen body)
        // DIVERGENCE: the definition is read once, when the interface is composed, and the window is not put on the manager's list at each scene opening: the scene's clicks reach
        // the world through the host (WorldWindow), and the window has no controls the rewrite draws
        SceneWindow = stack.Inventory.Canvas(stack.Resources.Read(SceneTemplate) ?? new GuiOpenWindow(new GuiControls([])));
        Plate = new NamePlate(world.EffectScreen, stack.Surfaces, stack.Canvases, art, Panels, () => world.Engine.Input.CursorSource) { Window = SceneWindow };
        PanelDraw = new InterfacePanelDraw(Frame, Plate, Panels);
        HoverRedraw = new HoverRedraw(Panels, PanelDraw, host.RedrawView ?? ((_, _) => 0), Page);
        Highlight = new HoverHighlight(world, host.Stepping, host.ObjectAt, () => (stack.Cursor.MouseX, stack.Cursor.MouseY), HoverRedraw);
        Bubbles = new CombatBubbles(world, stack.Surfaces, stack.Canvases, new CombatBackground(stack.Surfaces, stack.Canvases), art, () => stack.Display.Present(),
            host.Wait ?? (_ => stack.Display.Present()), Page) { Window = SceneWindow };
        var music = world.Engine.Music;
        _sound = host.Sound ?? new SoundEngine(new SoundTable(), new SilentSoundDevice(), music.Driver);
        Audio = host.Audio ?? new AudioSettings(_sound, music);
        _windows = new GuiInterfaceWindows(() => _classes?.GuiWindow, () => _pickers?.Window, () => _spellOpener?.GuiWindow, () => _effectOpener?.GuiWindow,
            () => _spellOpener?.Forget(), () => _effectOpener?.Forget());
        // orig: closing the command bar (sub_6B8E7 exe 0x61C87, matched) draws no frame: the interface frame keeps the picture the bar's opener drew (frame 1, 191F:037E(1, 1, 0)),
        // which the panel redraw (sub_29908) draws again; the screen witness of oracle/contracts/sweeps/windows/cr16-wind10500-x2 shows frame 1 after the close and in the idle frames
        PartyPresentation = new GuiPartyPresentation(stack, world, _windows);
        world.PartyPresentation = PartyPresentation;
        ComposeServices();
        ComposeMenus();
        ComposeHud();
        ComposeScreens();
        ComposePopups();
    }

    private static Func<GuiCharacterScreens> ScreensOf(GuiCharacterScreens screens)
    {
        ArgumentNullException.ThrowIfNull(screens);
        return () => screens;
    }

    private GuiCharacterScreens CharacterScreens => _screensOf();

    /// <summary>The party mode word: with 0 or 1 there is no name plate, with any other value the plate of the active member is drawn.</summary>
    // orig: the word DS:09039C (save block 43, file offset 0x3CBF9): the world's mode register (WorldRegisters.Mode, register slot 0x20, which SavedWorld.ReadRegisters fills from block 43 when
    // a game loads and which the combat sets: 0 outside combat, 1 at its start, 2 and up while it runs), so the name plate shows while a fight runs; the old UNCERTAIN about its meaning is
    // settled by the save table (block 43's owner 0x3CBF9 is the register's cell)
    public short PartyMode
    {
        get => _world.Registers.Mode;
        set => _world.Registers.Mode = value;
    }

    /// <summary>The display hold the openers take.</summary>
    public GuiDisplayHold<GuiBitmap> Hold { get; }

    /// <summary>The interface frame picture.</summary>
    public InterfaceFrame Frame { get; }

    /// <summary>The panels and the views saved under them.</summary>
    public InterfacePanels Panels { get; }

    /// <summary>The party member's name plate.</summary>
    public NamePlate Plate { get; }

    /// <summary>The panels drawn together.</summary>
    public InterfacePanelDraw PanelDraw { get; }

    /// <summary>The host side of the hover highlight.</summary>
    public HoverRedraw HoverRedraw { get; }

    /// <summary>The highlight of the actor under the pointer.</summary>
    public HoverHighlight Highlight { get; }

    /// <summary>The pictures of the damage number and the message icon over the field.</summary>
    public CombatBubbles Bubbles { get; }

    /// <summary>The WIND template of the scene window (sub_277F3: 0xBB9).</summary>
    public const int SceneTemplate = 3001;

    /// <summary>The window the plate and the bubbles write into (the far pointer 38BB:0000).</summary>
    public IWindowCanvas SceneWindow { get; }

    /// <summary>The audio toggles the keys change.</summary>
    public AudioSettings Audio { get; }

    /// <summary>What the party controls draw and close on the stack.</summary>
    public GuiPartyPresentation PartyPresentation { get; }

    /// <summary>
    /// Draws the interface onto the stack's page over the world just drawn there: the view under the panels is saved, the frame (and the plate) are drawn, and the interface windows that are
    /// open (the command bar, the action menu, the quick spell window, the party screens it opened and a container opened from the world) are painted again.
    /// </summary>
    /// <param name="stack">the session's stack (the one the interface was made on)</param>
    // orig: sub_29908 over the scene redraw (the saves sub_2994A, the draws sub_2956E and sub_2962B), then the windows' own redraw sub_364D8
    public void Draw(GuiStack stack)
    {
        ArgumentNullException.ThrowIfNull(stack);
        Panels.SaveBackground(Page);
        PanelDraw.Draw(Page, 0);
        foreach (var window in OpenWindows())
        {
            _stack.Manager.ShowWindow(window);
            if (_world.HudText.DescriptionWindow is GuiWindowCanvas described && ReferenceEquals(described.Window, window))
            {
                // the description line the window's routines drew stays on the page as the original's did (the command bar's button names, the USE screen's help)
                _world.HudText.RedrawDescription();
            }
            if (ReferenceEquals(window, _actionMenu?.GuiWindow))
            {
                // the action window's contents are drawn into it once the window is shown (a creature's look, an item's panel)
                _actionMenu!.Redraw();
            }
        }
    }

    /// <summary>
    /// Takes a message the host polled before it routes it. A key the scene's main callback has a case for goes to it (the screens' keys, the portraits, the options, the menus and notices, Tab for
    /// the command bar); a control message of an interface window goes to the callback of that window's screen. The answer says whether the interface took the message.
    /// </summary>
    /// <param name="message">the polled message</param>
    /// <returns>true when the message was the interface's</returns>
    // orig: the main window's callback sub_79E43 exe 0x71153 (keys); the controls of the party screens' windows reach their own callbacks through the dispatcher, which the host runs for any message
    // not taken here
    public bool Handle(GuiMessage message)
    {
        if (message.Event == GuiEvent.Key && _stack.Windows.Active is { } active
            && (OpenWindows().Append(_classes?.GuiWindow).Contains(active) || CharacterScreenWindowIs(active)))
        {
            // a key no shortcut of the window matched goes to the window that has the screen: the poll cleared the key target, the original's global handler reached the active window's closer
            _stack.KeyTarget.Window = active;
            return false;
        }
        if (message.Event != GuiEvent.Key || !TakesKey(message.KeyWord) || _stack.Windows.Active is not null)
        {
            return false;
        }
        Hud.Main(message, null);
        return true;
    }

    // the character screens' windows take the keys too: the statistics callback sub_91A24 and the inventory's sub_758B1 have a key case (native
    // sweeps/screens/cr16-screen-screen-keys-s1 and cr16-screen-statistics-key-e-s1: every key reaches them as a type-6 message)
    private bool CharacterScreenWindowIs(GuiOpenWindow window) =>
        CharacterScreens.Screen is CharacterScreen.Statistics or CharacterScreen.Inventory && ReferenceEquals(CharacterScreens.Window, window);

    /// <summary>Whether a screen point lies on the interface (the frame panel, the plate while there is one), not on the world view.</summary>
    /// <param name="x">the screen x</param>
    /// <param name="y">the screen y</param>
    // orig: the rectangles of the panel group: the frame panel (10, 10)-(38, 26) of sub_2994A and the plate (215, 4)-(315, 38) of sub_29BBA while the party mode word is neither 0 nor 1
    public bool Covers(int x, int y) => Inside(x, y, FrameLeft, FrameTop, FrameRight, FrameBottom) || (HasPlate && Inside(x, y, PlateLeft, PlateTop, PlateRight, PlateBottom));

    /// <summary>
    /// A press of the left button at a screen point the interface covers: the frame panel (the Dark Sun icon) brings up the screen the party member last used (<see cref="Press"/>); a
    /// press on the name plate is the interface's too and does nothing.
    /// </summary>
    /// <param name="x">the screen x</param>
    /// <param name="y">the screen y</param>
    /// <returns>true when the interface took the click</returns>
    // orig: the callback of the frame panel, exe 0x1ACC9 (see Press); the command bar is the Tab key's (sub_79E43's case 0xF09) and the strip's party button
    public bool Click(int x, int y)
    {
        if (!Covers(x, y))
        {
            return false;
        }
        if (_stack.Windows.Active is null)
        {
            Press(x, y, false);
        }
        return true;
    }

    /// <summary>One idle pass: the hover highlight looks under the pointer while the scene runs and no window has the screen.</summary>
    // orig: the idle pump 0x1CA61's call sub_28D26(0x270F)
    public void Tick()
    {
        if (_world.SceneMode == SceneRunning && _world.WorldEnabled && _stack.Windows.Active is null)
        {
            Highlight.Update(HoverHighlight.UnderPointer);
        }
    }

    /// <summary>The damage number over a creature, held for 40 ticks (the power presentation's <c>DamageShown</c>).</summary>
    /// <param name="damage">the number</param>
    /// <param name="target">the creature</param>
    /// <param name="mask">the kind of number</param>
    // orig: 42F2:0048, sub_8A13E exe 0x8269E, with the display hold the function takes itself (sub_2849C ... sub_284BD)
    public void DamageShown(short damage, short target, ushort mask) => Hold.Around(() => Bubbles.Number(damage, target, mask));

    /// <summary>The combat message icon of a party member's turn, held for 40 ticks (the power presentation's <c>TargetShown</c>).</summary>
    /// <param name="slot">the party slot</param>
    // orig: 42F2:004D, sub_8A603 exe 0x82B63
    public void TargetShown(short slot) => Hold.Around(() => Bubbles.Icon(slot));

    private const short SceneRunning = 1;
    private const int FrameLeft = 0xA, FrameTop = 0xA, FrameRight = 0x26, FrameBottom = 0x1A;
    private const int PlateLeft = 0xD7, PlateTop = 4, PlateRight = 0x13B, PlateBottom = 0x26;

    private bool HasPlate => Panels.PartyMode != 0 && Panels.PartyMode != 1;

    private static bool Inside(int x, int y, int left, int top, int right, int bottom) => x >= left && x <= right && y >= top && y <= bottom;

    private static bool TakesKey(int key) => HandledKeys.Contains(key) || ((key & 0xFF) != 0 && LetterKeys.Contains(char.ToLowerInvariant((char)(key & 0xFF))));

    /// <summary>The stack's page as it stands, as 0xAARRGGBB words (a driving aid's report: what the player sees between two frames of the host).</summary>
    public uint[] RenderPage() => _stack.RenderArgb();

    /// <summary>The windows of the stack that are open (the interface's and the screens'), bottom to top (a driving aid's report).</summary>
    public IReadOnlyList<GuiOpenWindow> OpenWindowList() => [.. _stack.Windows.Windows];

    // the interface windows that are open, bottom to top in the stack's own order (the list's head is the top window: a new window is put there, GuiWindowList.Build)
    // orig: the original draws its windows again in the list's order (the redraw chain sub_36F13), so a window opened later stays over one opened before it. A fixed order here,
    // with Draw's ShowWindow moving each window to the head, drew the six-cell container over the USE screen opened on it from the Dark Sun icon and made the container the top
    // window (GitHub issue #14)
    private List<GuiOpenWindow> OpenWindows()
    {
        GuiOpenWindow?[] interfaceWindows = [_world.CommandBar.IsOpen ? _world.CommandBar.GuiWindow : null, _spellOpener?.GuiWindow, _effectOpener?.GuiWindow, _options?.GuiWindow,
            _roster?.GuiWindow, _pickers?.Window, _actionMenu?.GuiWindow, _world.Containers.IsOpen ? CharacterScreens.ContainerWindow : null];
        var list = _stack.Windows.Windows;
        var open = new List<GuiOpenWindow>();
        for (var index = list.Count - 1; index >= 0; index--)
        {
            if (Array.IndexOf(interfaceWindows, list[index]) >= 0)
            {
                open.Add(list[index]);
            }
        }
        return open;
    }
}
