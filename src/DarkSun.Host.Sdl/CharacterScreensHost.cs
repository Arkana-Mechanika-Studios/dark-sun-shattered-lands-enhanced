using DarkSun.Content;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Persistence;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Inventory;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The character screens on the GUI session: the hot keys that open them from the world, the statistics screen and the character inventory (with its pouch and pack panels) as
/// windows of the session's stack (<see cref="GuiCharacterScreens"/>, windows 0x2CEC and 0x34BC), and the routing of the mouse and the keys to them as the input queue's driver records,
/// run through the stack's poll and dispatcher.
/// </summary>
// orig: the manual's hot keys (V: View Character, I: View Inventory); the screens' windows, hooks and callbacks are GuiCharacterScreens' (sub_7536B, sub_916D2, sub_758B1, sub_91A24) over
// the Core's CharacterScreens
// DIVERGENCE: the screens are drawn by the stack onto its page, over the frozen world the page holds (as the original's windows are drawn over the scene); this host keeps the page the
// stack left and puts it back onto the page of the world window after that clears and redraws the world (Draw). On the inventory the keys 1 to 4, V and Escape are the
// host's (Key: native sweeps/screens/cr16-screen-screen-keys-s1 replays equal for 2, V and Escape), the others the window's (sub_758B1's key case); on the
// statistics screen of a composed interface the window takes them, as sub_91A24 does (GuiCharacterScreens.StatisticsMessage; cr16-screen-statistics-keys-s1,
// cr16-screen-statistics-key-e-s1), and E is the effect screen's letter there, not the creation's editing. The individual creation is the stack's too (CreationWindow: its windows on the stack,
// the input reaching them through the queue and the poll), drawn on an indexed canvas over the page while it is open
internal sealed class CharacterScreensHost
{
    private const int PassLimit = 64;

    private readonly GameSession _session;
    private readonly GuiArt _art;
    private readonly GuiSession _gui;
    private CreationTables? _tables;
    private GuiCharacterScreens? _stackScreens;
    private int _stackRegion = -1;
    private CreationWindow? _creation;
    private bool _wasOpen;
    private byte[]? _pixels;
    private bool[]? _covered;

    /// <summary>The screens over a game and the GUI session whose stack shows them.</summary>
    /// <param name="session">the running game</param>
    /// <param name="art">the game's GUI art (the creation screen's)</param>
    /// <param name="gui">the GUI session (its stack's page shows the screens and its input queue takes their input)</param>
    public CharacterScreensHost(GameSession session, GuiArt art, GuiSession gui)
    {
        _session = session;
        _art = art;
        _gui = gui;
        Screens = session.World.Screens;
        Screens.CreationRequested = BeginCreation;
    }

    public CharacterScreens Screens { get; }

    /// <summary>The party's characters (the saved-character file in the save folder, the new member's object and equipment), in the world and at the title alike; the creation uses them. None: the game folder's read-only services.</summary>
    internal PartyCharacters? Party { get; set; }

    /// <summary>The interface's opener of a member's remembered screen (the spell and psionic screen or the effect screen after a creation), or null.</summary>
    internal Action<short>? OpenRemembered { get; set; }

    private short _pendingRemembered = -1;

    /// <summary>A finished creation returns to the member's spell or effect screen: it opens once the creation screen is gone; false without an opener.</summary>
    // orig: the end of sub_6FCEC: sub_8F535 (3) or sub_866C7 (4) after the creation window and its resources are freed
    internal bool DeferRememberedScreen(int slot)
    {
        if (OpenRemembered is null)
        {
            return false;
        }
        _pendingRemembered = (short)slot;
        return true;
    }

    /// <summary>The slot of the character the creation is editing, or -1 (a new one, or no creation open).</summary>
    internal int EditSlot => _creation?.Creation.EditSlot ?? -1;

    /// <summary>The host's creation screen once it has been opened, or null.</summary>
    internal CreationWindow? Creation => _creation;

    /// <summary>The stack's openers over the game's current region, made when first asked and again when the party has changed region (the in-game interface forwards to them).</summary>
    internal GuiCharacterScreens Characters => Open();

    /// <summary>The window of the open screen on the stack, or null.</summary>
    public GuiOpenWindow? Window => _stackScreens?.Window;

    /// <summary>What the last input did, for the title bar and the snapshot's report.</summary>
    public string Status { get; private set; } = "";

    /// <summary>A screen is open: it takes the input and is drawn in place of the world.</summary>
    public bool Active
    {
        get
        {
            Sync();
            return Screens.Open != CharacterScreen.None || _creation is { Active: true };
        }
    }

    /// <summary>The individual-creation screen is open (its windows are on the stack; the SDL events reach them as the queue's records like any other screen's).</summary>
    public bool CreationActive => _creation is { Active: true };

    /// <summary>Opens the six-cell container of an owner (a driving aid: the original opens it from the inventory's right-click on a pouch or chest).</summary>
    public void OpenContainer(short owner)
    {
        var opened = _session.Guard("container", () => _session.World.Containers.Open(owner));
        Status = opened ? "container open" : "the container could not open";
        Settled();
    }

    /// <summary>
    /// Paints what lies behind the screens on the stack's page before a screen's window is built from the rules' state (the title's fill); none: the page is left as it is (the world
    /// window draws the world under the screens itself).
    /// </summary>
    internal Action? Behind { get; set; }

    /// <summary>The portrait callback of the statistics screen at the title, where no interface is composed (<see cref="GuiCharacterScreens.TitlePortraits"/>), or null.</summary>
    internal Func<IHudCallbacks?>? TitlePortraits { get; set; }

    /// <summary>Draws the scene (the world and the interface) on the stack's page (the world window's); none: the page is left as it is.</summary>
    internal Action? SceneRepaint { get; set; }

    /// <summary>A key in the world: V opens the statistics screen of the selected party member, I the inventory.</summary>
    /// <returns>whether the key was taken</returns>
    public bool WorldKey(int symbol)
    {
        var screen = symbol switch
        {
            'v' => CharacterScreen.Statistics,
            'i' => CharacterScreen.Inventory,
            _ => CharacterScreen.None,
        };
        if (screen == CharacterScreen.None)
        {
            return false;
        }
        var actor = _session.World.Registers.SelectedActor;
        var opened = false;
        _session.Guard("screens", () => opened = Open() is { } screens && screens.OpenFromWorld(screen, actor));
        if (opened)
        {
            Settled();
        }
        Status = opened ? $"{screen} of {actor}" : "the screens cannot open now";
        return true;
    }

    /// <summary>A key while a screen is open.</summary>
    public void Key(int symbol)
    {
        if (_creation is { Active: true })
        {
            _creation.Key(symbol);
            Status = _creation.Status;
            Sync();
            return;
        }
        Sync();
        var screens = _stackScreens;
        if (screens is null || screens.Window is null)
        {
            return;
        }
        if (Screens.Open == CharacterScreen.Statistics && screens.Hud is not null)
        {
            // orig: the statistics callback sub_91A24 takes the keys itself (GuiCharacterScreens.StatisticsMessage: v nothing, the others the HUD's main callback); the
            // message reaches it through the dispatch that follows (WorldWindow.Drain)
            return;
        }
        switch (symbol)
        {
            case SdlKeyEscape when screens.CloseOverlay():
                Status = "closed";
                break;
            case SdlKeyEscape when _session.World.Containers.IsOpen:
                _session.World.Containers.Close();
                Status = "closed";
                break;
            case SdlKeyEscape:
                screens.Press(CharacterScreens.ExitButton);
                Status = "back to the world";
                break;
            case >= '1' and <= '4':
                screens.Press(CharacterScreens.FirstPortrait + symbol - '1');
                Status = $"member {symbol - '1'}";
                break;
            case 'v':
                screens.Press(CharacterScreens.StatisticsButton);
                Status = "statistics";
                break;
            // the title's statistics screen (no interface composed) only: with one, E is the HUD's effect-screen letter (StatisticsMessage)
            case 'e' when Screens.Open == CharacterScreen.Statistics:
                BeginCreation(Screens.Actor, true);
                break;
            case 'i' when Screens.Open != CharacterScreen.Inventory:
                screens.Press(CharacterScreens.InventoryButton);
                Status = "inventory";
                break;
            // the inventory of a composed interface has had the other keys from the dispatch already (GuiCharacterScreens.InventoryMessage, sub_758B1's key case)
            case not SdlKeyEscape when Screens.Open == CharacterScreen.Inventory && screens.Hud is not null:
                break;
            default:
                if (SaveMenuWindow.Word(symbol) is { } word)
                {
                    _gui.Input.KeyWord(word);
                }
                break;
        }
        Pump();
    }

    /// <summary>The mouse moved.</summary>
    public void Move(int x, int y)
    {
        if (_creation is { Active: true })
        {
            _creation.Move(x, y);
            return;
        }
        if (Screens.Open != CharacterScreen.None)
        {
            _gui.Input.Move(x, y);
            Pump();
        }
    }

    /// <summary>A button went down or up (the creation screen's; the stack's screens take the press and the release with the click).</summary>
    public void Button(bool down) => _creation?.Button(down);

    /// <summary>A click at a screen point: the driver records of a press and a release, run through the stack's poll.</summary>
    public void Click(int x, int y, bool right)
    {
        if (_creation is { Active: true })
        {
            _creation.Click(x, y, right);
            Status = _creation.Status;
            Sync();
            return;
        }
        Sync();
        if (Screens.Open == CharacterScreen.None)
        {
            return;
        }
        var button = right ? ButtonRight : ButtonLeft;
        var input = _gui.Input;
        input.Move(x, y);
        Pump();
        input.Button(button, true, x, y);
        Pump();
        input.Button(button, false, x, y);
        Pump();
        Status = $"{(right ? "right" : "left")} click ({x}, {y}){(Screens.Notice is { Length: > 0 } notice ? ": " + notice : "")}";
    }

    /// <summary>One idle pass of the stack's loop (the help line, the highlight blink) while a screen is open.</summary>
    public void Tick()
    {
        Sync();
        if (_creation is { Active: true } || Screens.Open == CharacterScreen.None)
        {
            return;
        }
        Pump(idle: true);
    }

    /// <summary>
    /// Opens the individual-creation screen for a party slot (the statistics screen's route: an empty slot's portrait makes a new character, the E key edits the
    /// slot's own).
    /// </summary>
    // C: a right click on the statistics screen's portraits reaches the original's menu in between ([InactiveCharacter]: NEW / ADD / CANCEL, a member's EDIT, sub_79821,
    // HudCallbacks.Portrait; at the title through TitlePortraits) and this is its NEW or EDIT; at the title an empty slot's left click is NEW
    public void BeginCreation(int slot, bool edit)
    {
        try
        {
            // the session's game folder (the launcher's choice): the lookup of the tools (DSUN_GAME, dsun.local.json) finds nothing on a player's machine
            _creation ??= new CreationWindow(_gui.Stack, _session.World, _session.Folder, Party);   // the session's one stack: its page and input queue
            _creation.Begin(slot, edit);
            Status = _creation.Status;
        }
        catch (Exception x) when (x is InvalidOperationException or IOException)
        {
            Status = $"the creation screen cannot open: {x.Message}";
            // the status line is not shown to the player: the log (and a problem report) must say why the click did nothing
            Console.Error.WriteLine(Status);
        }
    }

    /// <summary>
    /// Puts the screen onto a canvas: the page the stack left (or the creation screen while that is open). The world window clears its page and draws the frozen world first, so
    /// the screen's pixels are what this puts back.
    /// </summary>
    public void Draw(IndexedCanvas canvas)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (_creation is { Active: true })
        {
            _creation.Draw(canvas);
            return;
        }
        Sync();
        if (Screens.Open == CharacterScreen.None || _pixels is null || _covered is null || canvas.Pixels.Length != _pixels.Length)
        {
            return;
        }
        Array.Copy(_pixels, canvas.Pixels, _pixels.Length);
        Array.Copy(_covered, canvas.Covered, _covered.Length);
    }

    // the stack's openers over the game's current region (the items' bitmaps are read from the region's archive), made again when the party has changed region
    private GuiCharacterScreens Open()
    {
        var world = _session.World;
        if (_stackScreens is null || _stackRegion != world.Region)
        {
            _tables ??= CreationTables.FromExecutable(GameFiles.ReadExecutable(_session.Folder));
            _gui.Attach(world);
            // the interface's common callbacks (the HUD's, set when the interface is composed) stay with the screens made again for another region
            var hud = _stackScreens?.Hud;
            _stackScreens = new GuiCharacterScreens(_gui.Stack, world, _tables, _session.ObjectArchives)
            {
                CreationSource = () => _creation?.Creation, Hud = hud, TitlePortraits = TitlePortraits, SceneRepaint = SceneRepaint,
            };
            _stackRegion = world.Region;
        }
        return _stackScreens;
    }

    // the state the rules hold and the window the stack shows agree: a screen opened by the rules (the title's Create) gets its window; a screen the rules closed loses it; a screen that
    // ended resumes the world (the original's closers do not; the caller does)
    private void Sync()
    {
        var open = Screens.Open != CharacterScreen.None;
        var creating = _creation is { Active: true };
        if (open && !creating && _stackScreens?.Window is null)
        {
            AdoptOpened();
        }
        else if (!open && _stackScreens?.Window is not null)
        {
            _stackScreens.Close();
            Settled();
        }
        // orig: the callers resume the scene after the closer (the EXIT of sub_7929B: sub_27CC9 unless DS:0BC9 is 0), not those that hand it to another window: the PARTY button
        // (sub_7929B's case 0x2C2C) and Tab (sub_79E43) run the closer and then open the command bar (sub_6B757), whose suspension (sub_27B2A) holds until the bar's own exits resume it.
        // A window left on the stack has the scene. Resumed under the bar, the scene's input mode 1 came back (sub_2816C: DS:497E the arrow's), so the bar's own sub_29C89(0) (the
        // pointer entering it, sub_6B91D) chose the wait cursor 0x177A, which the suspension had named already in the original: the hourglass stayed over the bar (GitHub issue #15)
        if (_wasOpen && !open && !creating && _gui.Stack.Windows.Windows.Count == 0)
        {
            _session.World.ResumeScene();
        }
        _wasOpen = open || creating;
        if (_pendingRemembered >= 0 && !creating && OpenRemembered is { } remembered)
        {
            var slot = _pendingRemembered;
            _pendingRemembered = -1;
            _session.Guard("screens", () => remembered(slot));
        }
    }

    /// <summary>
    /// A screen the rules opened inside a message's dispatch (the HUD main callback's letter keys from a window of the interface) gets its stack window at once, as the original's opener
    /// builds and activates it there; closing and resuming stay with the frame's synchronisation.
    /// </summary>
    // orig: sub_79E43 exe 0x71153, the 0x62A case: the closer runs, then the opener (the statistics screen's sub_916D2) makes its window the active one; native
    // screens/cr16-screen-options-about-c1: V on the options window's credits page leaves the statistics window active (event key-v) and RETURN closes it
    internal void AdoptOpened()
    {
        if (Screens.Open == CharacterScreen.None || _creation is { Active: true } || _stackScreens?.Window is not null)
        {
            return;
        }
        _session.Guard("screens", () =>
        {
            // the statistics window draws its frame picture only: the screen it follows (creation fills the whole page) stays around it unless what is behind is painted first
            Behind?.Invoke();
            if (Open().Adopt())
            {
                Settled();
            }
        });
    }

    // the stack's loop for the input that was queued: one message at a time, each followed by the display exchange; then the page is kept
    private void Pump(bool idle = false)
    {
        var stack = _gui.Stack;
        if (idle && stack.Input.IsEmpty)
        {
            _session.Guard("screens", () => stack.Step());
        }
        for (var pass = 0; pass < PassLimit && !stack.Input.IsEmpty; pass++)
        {
            _session.Guard("screens", () => stack.Step());
        }
        Sync();
        Settled();
    }

    // keeps the stack's page (without its software cursor) for Draw
    private void Settled()
    {
        var stack = _gui.Stack;
        stack.Cursor.EraseIfPagesAgree();
        var page = stack.Screen;
        _pixels = (byte[])page.Pixels.Clone();
        _covered = (bool[])page.Covered.Clone();
        stack.Cursor.DrawIfPagesAgree();
    }
}
