using System.Text;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Presentation.Gui.Interface.Screens;

/// <summary>
/// The roster of saved characters on the GUI stack (window 0xBD0 at (0, 10)): the Core's roster, its window handler, the add and the removal composed over the host's saved-character file, with the
/// window's controls (the ten row buttons, the name field, the scroll arrows, ADD, EXIT and DELETE) drawn by the stack.
/// </summary>
// orig: overlay 153: the opener sub_5E7C7 (RosterWindow.Open), the handler sub_5EA68 (RosterWindow.Handle), the list sub_5E908, the add sub_5F142, the delete sub_5F5D1, the
// removal of a member sub_5F38C exe 0x5487C (PartyRemoval) and the screen switch sub_5F488 exe 0x54978; the window primitives are IRosterScreen's (sub_3A8EA, sub_3A9CA, sub_3D896, sub_364D8, sub_7BC93,
// sub_3AB5C, sub_36C07, the button menu sub_5F861); tests: GuiRosterScreenTests
// DIVERGENCE: the hold of a batch of control changes (the counter DS:0BB8) is the display's one present at the refresh; the roster suspends the scene while its window is up (the original's idle pass does not
// run the world under a window)
public sealed class GuiRosterScreen : IRosterScreen
{
    /// <summary>The window template and its place.</summary>
    // orig: the operands of sub_6BCD2 in sub_5E7C7 (0xBD0, the long 0xA0000)
    public const int Template = 0xBD0;
    public const int WindowX = 0;
    public const int WindowY = 10;

    /// <summary>The input mode the window is opened in.</summary>
    public const int InputMode = 4;

    private readonly GuiStack _stack;
    private readonly GameWorld _world;
    private readonly Func<int, int, string, int, string?[], int> _menu;
    private readonly Action _leave;
    private readonly ISavedCharacterFile _file;

    /// <summary>The roster over a stack, a world and the host's saved-character file.</summary>
    /// <param name="stack">the GUI stack the window is on</param>
    /// <param name="world">the world whose party the roster adds to and removes from</param>
    /// <param name="characters">the host's character file and rules</param>
    /// <param name="menu">the button menu (x, y, title, cancel allowed, labels) the delete and the party menus use</param>
    /// <param name="leave">brings back the screen the member was last on once the roster is left</param>
    public GuiRosterScreen(GuiStack stack, GameWorld world, GuiInterfaceCharacters characters, Func<int, int, string, int, string?[], int> menu, Action leave)
    {
        _stack = stack ?? throw new ArgumentNullException(nameof(stack));
        _world = world ?? throw new ArgumentNullException(nameof(world));
        ArgumentNullException.ThrowIfNull(characters);
        _menu = menu ?? throw new ArgumentNullException(nameof(menu));
        _leave = leave ?? throw new ArgumentNullException(nameof(leave));
        _file = characters.File;
        var spells = new SlotSpellChunks(world, characters.Chunks);
        Roster = new Core.Frontend.CharacterRoster(world, this, characters.File);
        Add = new RosterMemberAdd(world, Roster, this, characters.File, spells);
        if (characters.Placement is { } placement)
        {
            Add.Create = placement.Create;
            Add.PartyPlace = placement.PartyPlace;
        }
        Window = new RosterWindow(world, Roster, this, Add);
        Removal = new PartyRemoval(world, Roster, this, new CharacterExport(world, characters.File, characters.Chunks, spells));
    }

    /// <summary>The roster's list and selection.</summary>
    public Core.Frontend.CharacterRoster Roster { get; }

    /// <summary>The roster window's opener and handler.</summary>
    public RosterWindow Window { get; }

    /// <summary>The add of the selected character to the party.</summary>
    public RosterMemberAdd Add { get; }

    /// <summary>The removal of a member from the party.</summary>
    public PartyRemoval Removal { get; }

    /// <summary>The roster's window on the stack, or null.</summary>
    public GuiOpenWindow? GuiWindow { get; private set; }

    /// <summary>Whether every one of the nineteen places of the character file holds a character.</summary>
    // orig: sub_71268 (Characters.CharacterRoster.IsComplete) between sub_71419 and sub_71455
    public bool Complete()
    {
        _file.Open();
        try
        {
            var count = 0;
            for (var chunk = 1; chunk <= DarkSun.Core.Characters.CharacterRoster.Capacity; chunk++)
            {
                if (_file.ReadId(chunk) is { } id && id != 0)
                {
                    count++;
                }
            }
            return count == DarkSun.Core.Characters.CharacterRoster.Capacity;
        }
        finally
        {
            _file.Close();
        }
    }

    /// <summary>Opens the roster for a party slot (its ADD takes the chosen character into that slot).</summary>
    /// <param name="slot">the party slot</param>
    // orig: sub_5E7C7
    public void Open(int slot) => Window.Open(slot);

    // ---- IRosterScreen

    void IRosterScreen.OpenWindow()
    {
        _world.SuspendScene();
        _stack.SetInputMode(InputMode);
        GuiWindow = _stack.OpenWindow(Template, WindowX, WindowY, Window.Handle);
        _stack.KeyTarget.Window = GuiWindow;
    }

    void IRosterScreen.ControlState(int control, int state) => GuiWindow?.Controls.SetState(control, state);

    void IRosterScreen.ButtonText(int control, string text) =>
        GuiWindow?.SetButtonLabel(control, text, _stack.Services.Draw, _stack.Interaction.Target as GuiControlRecord, _stack.Errors);

    void IRosterScreen.SetNameField(string text)
    {
        if (GuiWindow is { } window)
        {
            _stack.Manager.SetEditText(window, Core.Frontend.CharacterRoster.NameField, Encoding.Latin1.GetBytes(text));
        }
    }

    // orig: the counter DS:0BB8 incremented before a run of changes and the refresh sub_284FD that ends it: the page is presented once at the refresh
    void IRosterScreen.Hold()
    {
    }

    void IRosterScreen.Refresh(int force) => _stack.Display.Present();

    void IRosterScreen.DrawBitmap(int bitmap, int x, int y) => _stack.Inventory.Pieces.Draw(bitmap, x, y, 0);

    void IRosterScreen.Delay(int frames) => _stack.Delay(frames);

    void IRosterScreen.RedrawWindow()
    {
        if (GuiWindow is { } window)
        {
            _stack.Manager.ShowWindow(window);
        }
    }

    void IRosterScreen.SetControlIcon(int control, int icon) =>
        GuiWindow?.SetButtonIcon(control, icon, _stack.Resources, _stack.Services.Draw, null, _stack.Errors);

    void IRosterScreen.SetPaintCallback()
    {
        if (GuiWindow is { } window)
        {
            GuiWindowCallbacks.SetBeforeControlsCallback(window, shown => Roster.Paint(shown.X, shown.Y));
        }
    }

    int IRosterScreen.ButtonMenu(int x, int y, bool cancelAllowed, string title, string[] labels) => _menu(x, y, title, cancelAllowed ? 1 : 0, labels);

    // orig: sub_5F488: the window is freed (sub_6BC8F) and the screen the member was last on opens
    void IRosterScreen.Leave()
    {
        if (GuiWindow is { } window)
        {
            GuiWindow = null;
            _stack.Manager.CloseWindow(window);
        }
        _world.ResumeScene();
        _leave();
    }
}
