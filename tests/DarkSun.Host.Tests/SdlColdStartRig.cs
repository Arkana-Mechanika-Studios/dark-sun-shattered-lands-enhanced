using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;
using DarkSun.Host.Headless.Playthrough;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;

namespace DarkSun.Host.Tests;

/// <summary>
/// The wired SDL game booted cold, as `_main` does for a player with no save (oracle/contracts/playthrough/cr12-stage1, schema dsun.cr12-new-game-frontend.v1,
/// <c>start_extension cold-new-game.v1</c>): <see cref="GameSession.NewGame"/> (every table empty, region 42, MAS 99), a hidden <see cref="GuiSession"/>, the title (<see cref="StackTitle"/>
/// with the statistics screen and creation of <see cref="CharacterScreensHost"/>), and after the title's Start the world window and the save selector. It receives only the
/// recording's events: <c>new_game_boundary</c> (a scene returned, the title is ready) and <c>service</c> events (the original's controlled callbacks with their numeric message words),
/// each delivered to the callback the product's own window would call. It is the sibling of <see cref="SdlPlaythroughRig"/> (which opens a numbered save and cannot start cold);
/// later recorded-session stages (arena, travel, save and load) continue on the same instance after <see cref="Run"/> has returned.
/// </summary>
/// <remarks>
/// What this borrows from the recording (listed so that none of it is mistaken for the product's): the path prefix "C:\" of the save names, the random state and the clock of the manual start (applied at the
/// <c>title-ready</c> boundary, as the recorder suspended the world timer there), the message words of the service events, and the save folder (a private folder, never the player's).
/// What it does not play: the story scenes (the boundary events are the native movie returns; a hidden session plays none and the movie counters are native observations).
/// </remarks>
internal sealed class SdlColdStartRig : IDisposable
{
    private readonly string _folder;
    private readonly GuiArt _art;
    private readonly TextWindowArt _textArt;
    private readonly string _saveFolder;
    private WorldWindow? _window;
    private SaveMenuWindow? _save;

    private SdlColdStartRig(string folder, GuiArt art, TextWindowArt textArt, GuiSession gui, GameSession session, AppCommand.ForwardingText text, string saveFolder)
    {
        (_folder, _art, _textArt, Gui, Session, Text, _saveFolder) = (folder, art, textArt, gui, session, text, saveFolder);
        Title = new StackTitle(gui, session, art, saveFolder);
    }

    public GuiSession Gui { get; }
    public GameSession Session { get; }
    public AppCommand.ForwardingText Text { get; }

    /// <summary>The title and the screens behind it.</summary>
    public StackTitle Title { get; }

    /// <summary>The statistics screen and creation of the title.</summary>
    public CharacterScreensHost Screens => Title.Screens;

    /// <summary>The world window once the title's Start has made one (null before).</summary>
    public WorldWindow? Window => _window;

    /// <summary>The save selector once the recording opened it (null before).</summary>
    public SaveMenuWindow? Save => _save;

    /// <summary>The title window was opened (the original never clears its pointer: DS:3C7F keeps the stale address after the window is freed).</summary>
    public bool TitleOpened { get; private set; }

    /// <summary>Events run so far.</summary>
    public int EventsRun { get; private set; }

    /// <summary>Boots the game cold over the player's folder; the saves the recording writes go to <paramref name="saveFolder"/>.</summary>
    /// <param name="pointer">where the original's mouse was (a packet's screen witness), set before the title's GUI starts and reads it; null: the hidden session's own place</param>
    public static SdlColdStartRig Open(string saveFolder, (int X, int Y)? pointer = null)
    {
        var folder = GameDirectory.Locate()!;
        PlayCommand.SetFolder(folder);
        GffArchive Read(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, name)));
        var shared = Read("GPLDATA.GFF");
        var resource = Read("RESOURCE.GFF");
        var objects = Read("SEGOBJEX.GFF");
        var art = GuiArt.Load(resource, shared, objects, resource);
        var textArt = TextWindowArt.Load(resource, shared);
        Directory.CreateDirectory(saveFolder);
        // orig: `_main` boot: the world as the new game leaves it, then the title
        var text = new AppCommand.ForwardingText();
        var session = GameSession.NewGame(folder, text, PlayCommand.MakeView, _ => { });
        var gui = new GuiSession(folder, visible: false);
        if (pointer is var (pointerX, pointerY))
        {
            gui.Input.Place(pointerX, pointerY);
        }
        return new SdlColdStartRig(folder, art, textArt, gui, session, text, saveFolder);
    }

    /// <summary>Runs one event of the recording (its <c>event</c> object) on the wired game.</summary>
    public void Run(JsonObject e)
    {
        var world = Session.World;
        switch ((string)e["type"]!)
        {
            case "new_game_boundary":
                if ((string)e["boundary"]! == "title-ready")
                {
                    // the manual start: the native world timer is suspended at the title; its clock and generator are the explicit seeds
                    world.Random.State = ManualRandom;
                    world.Engine.Animations.Clock = ManualClock;
                    Title.Open();
                    TitleOpened = true;
                }
                // the other boundaries (a scene returned, the clock suspended) change nothing the projection holds
                break;
            case "service":
                Service((string)e["service"]!, Words(e));
                break;
            default:
                throw new NotSupportedException($"event type {(string)e["type"]!}");
        }
        EventsRun++;
    }

    /// <summary>The manual start's seeds (replay.json manual_clock_start): set at the title-ready boundary.</summary>
    public uint ManualRandom { get; set; } = 23558;
    public uint ManualClock { get; set; } = 1260;

    private static ushort[] Words(JsonObject e) => e["arguments"]?.AsArray().Select(a => (ushort)(int)a!).ToArray() ?? [];

    private void Service(string service, ushort[] words)
    {
        var screens = Title.Screens;
        switch (service)
        {
            case "title_message":
                // orig: the title's callback sub_80180 (Create opens the statistics screen, Start opens the scene)
                var wasStarted = Title.Started;
                Session.Guard("title", () => Title.Title.Callback(new GuiMessage(words)));
                Title.Settle();
                if (!wasStarted && Title.Started)
                {
                    BeginWorld();
                }
                break;
            case "statistics_close":
                // orig: the window closer sub_9199B (exe 0x8A75B), not the callback: the dialog flag stays set and the screen that follows is the caller's
                Session.World.Screens.CloseStatistics();
                _ = screens.Active;   // the host's loop syncs the stack's window with the rules each pass: the closed screen's window goes
                break;
            case "creation_open":
                // orig: the statistics screen's empty portrait (the host's NEW) opens creation for the slot
                screens.BeginCreation(words[0], edit: false);
                break;
            case "creation_message":
                // orig: the creation window's callback sub_6FA5E
                screens.Creation!.Creation.Callback(words);
                _ = screens.Active;
                break;
            case "statistics_message":
                // orig: the statistics window's callback sub_91A24 (the exit control closes it and the title opens again)
                _ = screens.Active;
                screens.Characters.StatisticsMessage(new GuiMessage(words));
                Title.Settle();
                break;
            case "save_selector":
                // orig: sub_7CE1D exe 0x7452D over the running game
                // the recorder's DOS drive is the path prefix the original put before the file names ("C:\SAVE01.SAV"); the folder is the rig's private one
                _save = new SaveMenuWindow(Gui.Stack, _saveFolder, pathPrefix: "C:\\");
                if (!_save.Open(Session, load: false))
                {
                    throw new InvalidOperationException(_save.Status);
                }
                break;
            case "save_message":
                // orig: the selector's callback sub_7D1BA
                _save!.Menu!.Callback(new GuiMessage(words));
                break;
            default:
                throw new NotSupportedException($"service {service}");
        }
    }

    // the title's Start ended the title: the world window over the session, connected as the real game connects it
    // orig: AppCommand.Play (the window, the text target, WorldWindow.Attach, the encounters)
    private void BeginWorld()
    {
        _window = new WorldWindow(_textArt, visible: false, Gui);
        Text.Target = _window.Text;
        _window.Attach(Session, _art);
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(_folder, "RESOURCE.GFF")));
        PlayCommand.ConnectEncounters(Session, resource);
    }

    public void Dispose()
    {
        _window?.Dispose();
        Gui.Dispose();
    }
}
