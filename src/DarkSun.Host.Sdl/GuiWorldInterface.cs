using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;
using DarkSun.Persistence;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Interface;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The in-game interface of the GUI stack (<see cref="GuiInterface"/>) as the world window's hook (<see cref="IWorldInterface"/>), made over a running game and the session whose stack
/// the world is drawn on.
/// </summary>
// orig: the scene's interface as the main loop reaches it (see GuiInterface); the host's screens the interface's callbacks open are the save and load selectors (the original's F1 and F2, its quit menu and the command bar's menus)
// DIVERGENCE: the options window, the roster, the class window and the pickers are the stack's (Presentation/Gui/Interface/Screens); the creation and the editing of a member are the host's creation screen
// (CharacterScreensHost.BeginCreation); the character file is a copy of the game's CHARSAVE.GFF in the save folder (SavedCharacterFile); the title action (the screens' Escape at the title mode) is not connected (Title(0) fires only at scene mode 0, which the world interface never runs); the quit menu's Stop word is the save selector's (SaveMenuWindow.Stopped)
internal sealed class GuiWorldInterface(GuiInterface ui) : IWorldInterface
{
    /// <summary>The interface.</summary>
    public GuiInterface Interface { get; } = ui;

    /// <summary>Makes the interface over a game and its session, with the host's save and load screens.</summary>
    /// <param name="window">the world window, whose selectors the callbacks open</param>
    /// <param name="session">the running game</param>
    /// <param name="art">the game's GUI art</param>
    /// <param name="gui">the GUI session the world is drawn on</param>
    /// <param name="screens">the character screens of the game (the stack's openers as they are now, and the host's creation)</param>
    public static GuiWorldInterface Create(WorldWindow window, GameSession session, GuiArt art, GuiSession gui, CharacterScreensHost screens)
    {
        // the character screens first: they give the stack's inventory kit the game's interface data the interface's pictures are read through
        _ = screens.Characters;
        var characters = Characters(session, screens);
        var modal = new ModalShot();
        // orig: the action menu's calls into the scripts: the capability flags 039D:08AA (sub_1427A), Look 039D:02F3, Talk 039D:021F, and the view centred on an object (Viewport.CenterOn)
        var host = new GuiInterfaceHost(session.Update.Stepping, (viewX, viewY, screenX, screenY) => session.FindObject(viewX, viewY, screenX, screenY) ?? -1,
            new SessionMessages(gui, () => modal.Shot(gui)), new GuiInterfaceActions(SaveGame: () => window.SaveMenu?.Open(session, load: false), LoadGame: () => window.SaveMenu?.Open(session, load: true),
                Stop: () => { if (window.SaveMenu is { } menu) { menu.Stopped = true; } },
                CreateCharacter: slot => screens.BeginCreation(slot, false), EditCharacter: slot => screens.BeginCreation(slot, true)),
            Wait: window.HoldTicks, Sound: session.Sound?.Engine, Audio: session.Sound?.Settings, ObjectFlags: handle => session.World.ItemUse.Services.ObjectFlags(handle),
            Look: (actor, handle) => session.Guard("look", () => session.Events.Look(actor, handle)), Talk: (actor, handle) => session.Guard("talk", () => session.Events.Talk(actor, handle)),
            CenterOn: (actor, redraw) => session.World.Engine.View.CenterOn(actor, redraw), Characters: characters);
        var ui = new GuiInterface(gui.Stack, session.World, art, () => screens.Characters, host);
        screens.OpenRemembered = ui.OpenRememberedScreen;
        return new GuiWorldInterface(ui) { _modal = modal };
    }

    private ModalShot _modal = new();

    /// <summary>A driving aid of the hidden snapshots: the path the screen is written to the first time a modal window waits for input (the class window and the menus answer Escape at once in a hidden window).</summary>
    public string? ModalSnapshot { get => _modal.Path; set => _modal.Path = value; }

    private sealed class ModalShot
    {
        public string? Path { get; set; }

        public void Shot(GuiSession gui)
        {
            if (Path is { } path)
            {
                Path = null;
                Console.WriteLine($"modal wait: windows [{string.Join(", ", gui.Stack.Windows.Windows.Select(w => $"{w.Body.Id}@{w.X},{w.Y}"))}]");
                PngWriter.WriteScreen(path, gui.Stack.RenderArgb());
            }
        }
    }

    /// <summary>The party's characters of a game: the player's copy of CHARSAVE.GFF in the save folder (seeded from the game's, which is only read), the services of the creation screen and the rules of the roster and the class window.</summary>
    // orig: CHARSAVE.GFF in the game folder (sub_71419 / sub_71455); the creation tables of DSUN.EXE
    // DIVERGENCE: the file is the rewrite's own copy (the installed game is never written); a game folder without DSUN.EXE gives no characters
    internal static GuiInterfaceCharacters? Characters(GameSession session, CharacterScreensHost screens, string? saveFolder = null)
    {
        if (GameFiles.TryReadExecutable(session.Folder) is not { } executable)
        {
            return null;
        }
        var tables = CreationTables.FromExecutable(executable);
        var seed = Path.Combine(session.Folder, "CHARSAVE.GFF");
        var file = new SavedCharacterFile(session.World, Path.Combine(saveFolder ?? SaveMenuWindow.DefaultFolder(), "CHARSAVE.GFF"), seed);
        var party = new PartyCharacters(session.World, tables, file, GameFiles.TryOpen(session.Folder, "RESOURCE.GFF"), () => screens.EditSlot);
        screens.Party = party;
        party.SpellScreen = party.EffectScreen = screens.DeferRememberedScreen;
        return new GuiInterfaceCharacters(file, file, tables, party.ClassAdder, party.Placement);
    }


    /// <inheritdoc />
    public void Draw(GuiStack stack) => Interface.Draw(stack);

    /// <inheritdoc />
    public bool Handle(GuiMessage message) => Interface.Handle(message);

    /// <inheritdoc />
    public bool Covers(int x, int y) => Interface.Covers(x, y);

    /// <inheritdoc />
    public void Tick() => Interface.Tick();

    /// <inheritdoc />
    public void PointerMoved(int x, int y) => Interface.PointerMoved(x, y);

    /// <inheritdoc />
    public bool Press(int x, int y, bool right) => Interface.Press(x, y, right);

    /// <inheritdoc />
    public bool OpenObject(int handle) => Interface.OpenObject(handle);

    /// <inheritdoc />
    public void Message(string text) => Interface.Message(text);

    /// <summary>A press of the left button the scene's mouse handler gives the interface before it walks the party.</summary>
    /// <returns>true when the interface took it</returns>
    public bool Click(int x, int y) => Interface.Click(x, y);

    /// <summary>The modal wait of the interface's popup menus and quick spell window: the SDL events are pumped and the stack polled until a message that is not idle comes.</summary>
    // orig: the message part of the modal poll sub_35B4C exe 0x2AF4C waiting on the queue (the same wait as StackGameOver)
    // DIVERGENCE: a hidden window has no input and answers Escape, which the menus take as cancel
    internal sealed class SessionMessages(GuiSession session, Action hiddenWait) : IGuiMessageSource
    {
        private const int IdleMilliseconds = 10;

        public GuiMessage Next()
        {
            if (!session.Visible)
            {
                hiddenWait();
                return session.HiddenModalAnswer?.Invoke() ?? GuiMessage.KeyPressed(BiosKey.Escape);
            }
            while (true)
            {
                if (!session.Pump())
                {
                    throw new OperationCanceledException("The window was closed.");
                }
                session.Stack.Poll.Poll(null, out var message);
                session.Stack.Display.Present();
                session.Present();
                if (message.Event != GuiPoll.Idle)
                {
                    return message;
                }
                SDL_Delay(IdleMilliseconds);
            }
        }
    }
}
