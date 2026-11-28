using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Regions;
using DarkSun.Persistence;
using DarkSun.Presentation;

namespace DarkSun.Host.Headless.Playthrough;

/// <summary>
/// The world a step-7 playthrough runs on: the save loaded once over the installed game as the SDL host loads it
/// (<see cref="GameSetup"/>: the region banks, the region master script, the executable's tables), then the v2 start's seeds set once:
/// the random generator's state, the manual clock (tick, tick-pending, palette-due) and the running scene (DS:0BC9 = 1). Saved game time
/// is not touched.
/// </summary>
internal sealed class PlaythroughSession : IRegionHost
{
    private readonly string _folder;
    private readonly int _bank;

    private PlaythroughSession(EventInput input, string folder, int bank, string? saveFolder, List<string>? services = null)
    {
        (Input, _folder, _bank, SaveFolder) = (input, folder, bank, saveFolder);
        Services = services ?? [];
    }

    public PlayedGame Game { get; private set; } = null!;

    /// <summary>The answers of the event being run and the pages shown.</summary>
    public EventInput Input { get; }

    /// <summary>The manual clock and the frames of the event being run.</summary>
    public FrameClock Clock { get; private set; } = null!;

    /// <summary>The host services the scripts called (music, sound, fights...): presentation, outside the projection.</summary>
    public List<string> Services { get; }

    /// <summary>The host's direct call of the original's play-sound request (sub_41C11 exe 0x37011: sound, volume, pan); null when the host has no sound engine.</summary>
    public Action<int, int, int>? SoundPlay { get; set; }

    /// <summary>The sound settings of the game the session plays (a wired host's), or null: a save writes the preferences record (PREF/100) into the roster only when known.</summary>
    public DarkSun.Core.Audio.AudioSettings? Audio { get; set; }

    /// <summary>The private folder of the numbered saves the save and load selector lists and writes (never the game folder); null when the host has none.</summary>
    public string? SaveFolder { get; }

    /// <summary>The save and load selector as the service events drive it (set by <c>save_selector</c> / <c>load_selector</c>).</summary>
    public SaveMenu? SaveMenu { get; set; }

    /// <summary>
    /// A story scene as the recorded sessions' controlled entry runs it (Movie.Run exe 0x91D10 inside the CINE lifecycle, <see cref="DarkSun.Core.Cinematics.StoryScenes.Play"/>) over a host that has no
    /// display, with the given story-scenes host (none: the headless one). The world's own story scenes are put back afterwards.
    /// </summary>
    /// <param name="scene">the 32-bit scene / resource id</param>
    /// <param name="host">the display host that plays the scene; null for the headless one</param>
    /// <returns>whether Movie.Run played the scene to its end; the lifecycle completed either way</returns>
    public bool PlayScene(uint scene, DarkSun.Core.Cinematics.IStoryScenesHost? host = null)
    {
        var world = Game.World;
        var previous = world.Scenes;
        world.Scenes = new DarkSun.Core.Cinematics.StoryScenes(host ?? new HeadlessStoryScenesHost(_folder), world);
        try
        {
            return world.Scenes.Play(scene);
        }
        finally
        {
            world.Scenes = previous;
        }
    }

    /// <summary>The world was replaced by a load: the playthrough's wiring (waits, presentation, hooks) is rebuilt.</summary>
    public int Generation { get; private set; }

    /// <summary>Loads the save and sets the start's seeds.</summary>
    /// <param name="folder">the player's game folder (the files already verified against the request)</param>
    /// <param name="saveFolder">the private folder for numbered saves (the start's save is copied there as SAVE01.SAV when the folder is new)</param>
    public static PlaythroughSession Open(string folder, SaveGame save, int bank, uint randomState, ClockSeed clock, string? saveFolder = null)
    {
        var input = new EventInput();
        var session = new PlaythroughSession(input, folder, bank, saveFolder);
        session.Game = session.Load(save);
        session.Prepare(clock.Tick, clock.TickPending, clock.PaletteDue, randomState);
        return session;
    }

    /// <summary>
    /// A playthrough over a game another host has already loaded and wired (the SDL game's session): the start's seeds are set on it as <see cref="Open"/> sets them, but the scene
    /// is not opened again (that host opened it) and none of its devices are replaced.
    /// </summary>
    /// <param name="game">the host's loaded game</param>
    /// <param name="input">the answers the host's windows take (it was given to them before the game was made)</param>
    /// <param name="services">the list the host's script world logs to</param>
    public static PlaythroughSession Over(PlayedGame game, EventInput input, string folder, int bank, uint randomState, ClockSeed clock, List<string> services, string? saveFolder = null)
    {
        var session = new PlaythroughSession(input, folder, bank, saveFolder, services) { Game = game };
        session.Prepare(clock.Tick, clock.TickPending, clock.PaletteDue, randomState, openScene: false);
        return session;
    }

    private PlayedGame Load(SaveGame save)
    {
        var game = GameSetup.Load(_folder, save.Banks[_bank], save, new TextWindow(Input), new LoggedScriptWorld(Services.Add), this);
        // a created creature's arrival runs the region's move-tile event (the event registers, the first matching trigger), as the original's actor creation does
        // orig: sub_2E48A exe 0x2388A calling sub_13BA1 exe 0x8FA1 (the SDL play command installs the same ScriptArrivalEvents)
        if (game.World.Creation is { } creation)
        {
            creation.Arrival = new ScriptArrivalEvents(game.Events, new AwarenessArrivalEvents(game.World, NoArrivalEvents.Instance));
        }
        return game;
    }

    // the scene is running (DS:0BC9 = 1) at the natural scene boundary the native runs start from; the manual clock is seeded
    private void Prepare(uint tick, bool tickPending, bool paletteDue, uint randomState, bool openScene = true)
    {
        var world = Game.World;
        // the native load opens the scene (region_open_scene sub_277F3 exe 0x1CBF3: the combatants placed, the bitmap slots, the party's tile events), then the run
        // is at its first scene boundary (DS:0BC9 = 1) where the generator is seeded once for the scripts' RandomNumber and the world's own users (frames, combat)
        if (openScene)
        {
            Game.OpenScene();
        }
        world.SceneMode = 1;
        // orig: sub_64340 exe 0x59D20 ends a lost fight with sub_862E9 exe 0x7E459: the scene is suspended (the animation
        // resources given up), the window WIND3004 waits for a click on its button (the native run takes it at once: the events' game_over_ack), the scene resumes and is redrawn
        world.Flow.Links.GameOver = () => new GameOver(world).Run();
        world.Random.State = randomState;
        world.Engine.Animations.Clock = tick;
        Game.Update.TickPending = tickPending;
        Game.Update.PaletteDue = paletteDue;
        Clock = new FrameClock(Game.Update, world);
        Input.Frames = Clock;
        Input.Variables = Game.Machine.Memory.Variables;
        Generation++;
    }

    /// <summary>
    /// The numbered save the load selector chose becomes the running game, in place: bank 0 is read over the live world's memory (<see cref="RegionBanks.RestoreGame"/>), the
    /// region's bitmap sizes are the new region's, and the scene is closed before and built again after the restore (RegionTransition.Scene). What the
    /// save does not hold stays: the combat tables, the input and screen state, the script machine's last run, the random generator and the manual clock.
    /// </summary>
    // orig: save_copy_from_disk exe 0x69218 restoring bank 0 into the running game (the maintainers' notes (not published): the clock stays 3144 across the load), the scene
    // rebuilt around it (sub_27F55) by region_open_scene sub_277F3
    public void LoadInPlace(SaveGame save)
    {
        var world = Game.World;
        if (world.Regions.Banks is not RegionBanks banks)
        {
            throw new ScriptUnsupportedException("The load needs the running game's region banks.");
        }
        // orig: sub_27F55(DS:117C, 0, 1) closes the scene, the restore and the repair run, sub_27F55(DS:117C, 0, 0) builds it again (RegionTransition.Scene)
        world.Regions.Scene(world.Region, 0, 1, 0);
        if (!banks.RestoreGame(world, save))
        {
            throw new ScriptUnsupportedException("The saved game has no bank 0.");
        }
        if (Game.RegionArchive(world.Region) is GffArchive archive)
        {
            world.BitmapSizes = Game.SizesFor(archive);
        }
        world.Regions.Scene(world.Region, 0, 0, 0);
    }

    // ---- the region host: the display work of the transition is not reproduced; the world reads back the new region's bitmap sizes

    void IRegionHost.SuspendScene(int region)
    {
    }

    void IRegionHost.RebuildScene(int region, bool fresh)
    {
        if (Game.RegionArchive(region) is GffArchive archive)
        {
            Game.World.BitmapSizes = Game.SizesFor(archive);
        }
    }

    void IRegionHost.Waiting()
    {
    }

    void IRegionHost.GuestLeaves(int selected) => Services.Add($"guest {selected} leaves");

    void IRegionHost.Message(string text) => Services.Add("message " + text);
}
